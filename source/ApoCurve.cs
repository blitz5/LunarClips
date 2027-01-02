using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;

namespace Sovereign
{
    // What a set does to the sound, worked out the way Equalizer APO's engine does it: one click goes in, and what comes out
    // is measured. This is Sovereign's own code; it runs in the helper process (PluginHost.cs), plugins and all.

    /// <summary>What the editor wants to know: which file, for which device, and which channel.</summary>
    class ApoAsk
    {
        public string File, Plugins, Channel;
        public ApoDevice Device;
        public List<string> Channels;
        public int Frames;
        public double? Volume;                            // tests: how loud Windows is set, in dB, instead of this PC's
        public List<string> Skip = new List<string>();    // plugins that hung or crashed the last time
        public Action<string, bool> Busy = (path, tell) => { };      // which plugin is at work, in case it never comes back; null: none
        public Func<bool> Stop = () => false;             // nobody wants the answer any more
    }

    /// <summary>The curve and the numbers next to it.</summary>
    class ApoAnswer
    {
        public string Wrong;
        public float[] Gain;                              // dB, from 0 Hz up to half the sample rate
        public int Rate;
        public double Peak, Late, Init, Cpu;              // dB, samples, ms, % of one core
        public List<string> Left = new List<string>();    // what isn't in the curve
    }

    static class ApoCurve
    {
        public static ApoAnswer Of(ApoAsk q)
        {
            int frames = 1;
            while (frames < q.Frames) frames *= 2;
            var a = new ApoAnswer { Rate = q.Device.Rate > 0 ? q.Device.Rate : 48000 };
            var clock = Stopwatch.StartNew();
            using (var s = new ApoSound(q, a.Rate, frames))
            {
                s.Load(q.File);
                a.Init = clock.Elapsed.TotalMilliseconds;
                a.Left = s.Left;
                if (q.Stop()) return null;
                int which = Math.Max(0, q.Channels.IndexOf(q.Channel ?? ""));
                for (int i = 0; i < q.Channels.Count; i++) s.Channel(i)[0] = 1;
                var got = new float[frames];
                float[] d = s.Channel(which);
                int first = -1;
                long done = 0, late = 0;
                double busy = 0;
                while (done < 10L * a.Rate)
                {
                    if (q.Stop()) return null;
                    clock.Restart();
                    s.Run();
                    busy += clock.Elapsed.TotalMilliseconds;
                    done += frames;
                    if (first >= 0) { Array.Copy(d, 0, got, frames - first, first); break; }
                    for (int i = 0; i < frames; i++) if (Math.Abs(d[i]) > 1e-5f) { first = i; break; }
                    if (first >= 0) { late += first; Array.Copy(d, first, got, 0, frames - first); if (first == 0) break; }
                    else late += frames;
                    s.Silence();
                }
                a.Cpu = done == 0 ? 0 : busy / (done * 1000.0 / a.Rate) * 100;
                a.Gain = new float[frames / 2];
                if (first < 0) { a.Peak = double.NegativeInfinity; for (int i = 0; i < a.Gain.Length; i++) a.Gain[i] = float.NegativeInfinity; return a; }
                a.Late = late;
                var re = new double[frames]; var im = new double[frames];
                for (int i = 0; i < frames; i++) re[i] = got[i];
                Fft.Run(re, im);
                double top = 0;
                for (int i = 0; i < a.Gain.Length; i++)
                {
                    double p = re[i] * re[i] + im[i] * im[i];
                    if (p > top) top = p;
                    a.Gain[i] = (float)(10 * Math.Log10(p));
                }
                a.Peak = 10 * Math.Log10(top);
            }
            return a;
        }
    }

    /// <summary>The Fourier transform, for lengths that are a power of two.</summary>
    static class Fft
    {
        [ThreadStatic] static double[] cosines, sines;
        /// <summary>In place. Going back is the same with re and im swapped, then divided by the length.</summary>
        public static void Run(double[] re, double[] im)
        {
            int n = re.Length;
            double[] cos = cosines, sin = sines;
            if (cos == null || cos.Length != n / 2 + 1)
            {
                cosines = cos = new double[n / 2 + 1]; sines = sin = new double[n / 2 + 1];
                for (int i = 0; i < n / 2; i++) { double w = -2 * Math.PI * i / n; cos[i] = Math.Cos(w); sin[i] = Math.Sin(w); }
            }
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
            }
            for (int half = 1, step = n / 2; half < n; half *= 2, step /= 2)
                for (int from = 0; from < n; from += half * 2)
                    for (int k = 0, w = 0; k < half; k++, w += step)
                    {
                        int a = from + k, b = a + half;
                        double x = re[b] * cos[w] - im[b] * sin[w], y = re[b] * sin[w] + im[b] * cos[w];
                        re[b] = re[a] - x; im[b] = im[a] - y;
                        re[a] += x; im[a] += y;
                    }
        }
        public static void Back(double[] re, double[] im)
        {
            Run(im, re);
            for (int i = 0; i < re.Length; i++) { re[i] /= re.Length; im[i] /= re.Length; }
        }
    }

    /// <summary>Everything a set file switches on, one step after the other, and the sound that goes through it.</summary>
    sealed class ApoSound : IDisposable
    {
        internal sealed class Buffer : IDisposable
        {
            public readonly float[] Data;
            GCHandle pin;
            public readonly IntPtr At;
            public Buffer(int n) { Data = new float[n]; pin = GCHandle.Alloc(Data, GCHandleType.Pinned); At = pin.AddrOfPinnedObject(); }
            public void Dispose() { if (pin.IsAllocated) pin.Free(); }
        }
        abstract class Part : IDisposable
        {
            public int[] On;                              // which channels it works on
            public abstract void Run(ApoSound s);
            public virtual void Dispose() { }
        }

        readonly ApoAsk q;
        readonly int rate, frames, real;
        readonly List<string> names;                      // every channel, and the ones "Copy:" made up
        readonly List<Buffer> sound = new List<Buffer>();
        readonly List<Part> parts = new List<Part>();
        public readonly List<string> Left = new List<string>();
        readonly ApoSum sums = new ApoSum();

        // where the reading is
        List<int> on;                                     // the channels picked with "Channel:"
        bool stage = true, device = true;
        int deep = -1, yes, no;                           // files in files; "If"s that are true, and false
        bool other;                                       // an "ElseIf" or "Else" may still be the one

        public ApoSound(ApoAsk q, int rate, int frames)
        {
            this.q = q; this.rate = rate; this.frames = frames;
            names = q.Channels.ToList();
            real = names.Count;
            for (int i = 0; i < real; i++) sound.Add(new Buffer(frames));
            on = Enumerable.Range(0, real).ToList();
            sums["inputChannelCount"] = sums["outputChannelCount"] = (double)real;
            sums["sampleRate"] = (double)rate;
            sums["deviceName"] = q.Device.Name; sums["connectionName"] = q.Device.Connection; sums["deviceGuid"] = q.Device.Guid;
            sums["stage"] = q.Device.Capture ? "capture" : "post-mix";
        }
        public float[] Channel(int i) { return sound[i].Data; }
        public void Silence() { foreach (var b in sound) Array.Clear(b.Data, 0, frames); }
        public void Run() { for (int i = real; i < sound.Count; i++) Array.Clear(sound[i].Data, 0, frames); foreach (var p in parts) p.Run(this); }
        public void Dispose() { foreach (var p in parts) p.Dispose(); foreach (var b in sound) b.Dispose(); }
        void Miss(string what) { if (!Left.Contains(what)) Left.Add(what); }

        // ------------------------------------------------------------ reading
        public void Load(string file)
        {
            List<string> lines;
            try { lines = ApoFile.Open(file).Lines; }
            catch (Exception) { Miss(Path.GetFileName(file) + " (not found)"); return; }
            var hadOn = on; bool hadStage = stage; int hadYes = yes;
            deep++; yes = no = 0; other = false;
            foreach (string line in lines)
            {
                int at = line.IndexOf(':');
                if (at < 0) continue;
                string command = line.Substring(0, at).Trim(), value = line.Substring(at + 1);
                if (command == "" || command[0] == '#') continue;
                try { One(file, command, value); }
                catch (ApoSum.Wrong) { Miss(command); }
            }
            deep--; yes = hadYes; no = 0; other = false; stage = hadStage; device = true; on = hadOn;
        }

        void One(string file, string command, string value)
        {
            if (command == "Device") device = q.Device.Matches(value);
            if (!device) return;
            if (Choice(command, value)) return;
            value = Filled(value);
            switch (command)
            {
                case "Eval": sums.Of(value.Trim()); return;
                case "Include":
                    string to = value.TrimStart();
                    if (deep >= 100) return;
                    Load(Path.IsPathRooted(to) ? to : Path.Combine(Path.GetDirectoryName(file), to));
                    return;
                case "Stage":
                    var words = value.ToLowerInvariant().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    stage = words.Contains(q.Device.Capture ? "capture" : "post-mix");
                    return;
            }
            if (!stage) return;
            if (command.StartsWith("Filter", StringComparison.Ordinal)) { Filter(command, value); return; }
            switch (command)
            {
                case "Channel": Pick(value); break;
                case "Preamp": double? db = ApoLine.Preamp(value); if (db != null) Add(new Louder { By = (float)Math.Pow(10, db.Value / 20) }); break;
                case "Delay":
                    bool samples;
                    double? wait = ApoLine.Delay(value, out samples);
                    if (wait != null) Add(new Later((int)Math.Min(rate * 600.0, samples ? wait.Value + 0.5 : rate * wait.Value / 1000 + 0.5), on.Count));
                    break;
                case "Copy": Copies(value); break;
                case "GraphicEQ": Graphic(value); break;
                case "Convolution": Room(file, value.Trim()); break;
                case "VSTPlugin": Plugin(value); break;
                case "LoudnessCorrection": Quiet(value); break;
            }
        }
        void Add(Part p) { p.On = on.ToArray(); parts.Add(p); }

        /// <summary>If, ElseIf, Else, EndIf. True when this line is done with.</summary>
        bool Choice(string command, string value)
        {
            switch (command)
            {
                case "If":
                    if (no > 0) { no++; return true; }
                    bool t;
                    try { t = ApoSum.True(sums.Of(value.Trim())); } catch (ApoSum.Wrong) { Miss("If"); no++; other = false; return true; }
                    if (t) yes++; else { no++; other = true; }
                    return true;
                case "ElseIf":
                    if (no == 0) { if (yes > 0) { yes--; no++; other = false; } }
                    else if (no == 1 && other && ApoSum.True(sums.Of(value.Trim()))) { no--; yes++; other = false; }
                    return true;
                case "Else":
                    if (no == 0) { if (yes > 0) { yes--; no++; other = false; } }
                    else if (no == 1 && other) { no--; yes++; other = false; }
                    return true;
                case "EndIf":
                    if (no > 0) { no--; if (no == 0) other = false; } else if (yes > 0) yes--;
                    return true;
            }
            return no > 0;
        }

        /// <summary>`sums` between backticks, worked out.</summary>
        string Filled(string s)
        {
            if (s.IndexOf('`') < 0) return s;
            var o = new StringBuilder(); var sum = new StringBuilder();
            bool inside = false;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length && s[i + 1] == '`') { (inside ? sum : o).Append('`'); i++; }
                else if (s[i] == '`') { if (inside) { o.Append(ApoSum.Said(sums.Of(sum.ToString()))); sum.Clear(); } inside = !inside; }
                else (inside ? sum : o).Append(s[i]);
            }
            return o.ToString();
        }

        void Pick(string value)
        {
            var some = new SortedSet<int>();
            foreach (string w in value.ToUpperInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (w == "ALL") for (int i = 0; i < names.Count; i++) some.Add(i);
                else { int i = ApoDevice.Find(w, names); if (i >= 0) some.Add(i); }
            on = some.ToList();
        }

        // ------------------------------------------------------------ the filters
        static readonly Regex Order = new Regex(@"Order\s+([0-9]+)"), Numbers = new Regex(@"\s+Coefficients((?: [-+0-9.eE]+)+)"), Number = new Regex("[-+0-9.eE]+");
        void Filter(string command, string value)
        {
            if (Regex.IsMatch(value, @"^\s*ON\s+IIR\b"))
            {
                Match o = Order.Match(value), c = Numbers.Match(value);
                int n;
                if (!o.Success || !c.Success || !int.TryParse(o.Groups[1].Value, out n) || n < 1) return;
                var k = c.Groups[1].Value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(ApoLine.Number).ToArray();
                if (k.Length != (n + 1) * 2 || k[n + 1] == 0) return;
                Add(new Band(k.Take(n + 1).Select(x => x / k[n + 1]).ToArray(), k.Skip(n + 2).Select(x => x / k[n + 1]).ToArray(), on.Count));
                return;
            }
            var b = ApoBand.Of(command, value);
            if (b == null) return;
            var v = b.Numbers(rate);
            Add(new Band(new[] { v[0], v[1], v[2] }, new[] { v[3], v[4] }, on.Count));
        }

        /// <summary>More bass and treble the quieter Windows is set, measured from a volume that counts as normal.</summary>
        void Quiet(string value)
        {
            var w = ApoLine.Words(value.Trim());
            Func<string, double> n = k => { int i = w.IndexOf(k); return i < 0 || i + 1 >= w.Count ? 0 : ApoLine.Number(w[i + 1]); };
            if (w.Count < 8 || n("State") == 0) return;
            double? volume = q.Volume ?? Volume();
            if (volume == null) { Miss("loudness correction"); return; }
            double normal = n("ReferenceLevel") - n("ReferenceOffset"), much = Math.Max(0, Math.Min(1, n("Attenuation"))), under = normal - volume.Value, bass, treble, less = 0;
            if (under > 0)
            {
                bass = less = under * 0.55 / 0.45 * much;             // the bass stays as loud as it was, everything else gets quieter
                under += less;
                treble = under * 0.225 * Math.Exp(-under / 100) * much;
            }
            else { bass = under * 0.55 * Math.Exp(under / 90) * much; treble = under * 0.175 * Math.Exp(under / 80) * much; }
            if (Math.Max(Math.Abs(bass), Math.Abs(treble)) < 0.2) return;
            foreach (var b in new[] { new ApoBand { Shape = ApoShape.LowShelf, Freq = 75, Gain = bass, Width = 0.52, IsWidth = true }, new ApoBand { Shape = ApoShape.HighShelf, Freq = 10000, Gain = treble, Width = 0.9, IsWidth = true } })
            {
                var v = b.Numbers(rate);
                Add(new Band(new[] { v[0], v[1], v[2] }, new[] { v[3], v[4] }, on.Count));
            }
            Add(new Louder { By = (float)Math.Pow(2, -less / 6) });
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr to);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr to);
            [PreserveSig] int GetChannelCount(out int n);
            [PreserveSig] int SetMasterVolumeLevel(float db, IntPtr who);
            [PreserveSig] int SetMasterVolumeLevelScalar(float part, IntPtr who);
            [PreserveSig] int GetMasterVolumeLevel(out float db);
        }
        /// <summary>How loud Windows is set, in dB. It's only read.</summary>
        static double? Volume()
        {
            try
            {
                IMMDevice d; object o; float db;
                var id = typeof(IAudioEndpointVolume).GUID;
                if (((IMMDeviceEnumerator)new MMDeviceEnumeratorCom()).GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out d) != 0 || d.Activate(ref id, 23, IntPtr.Zero, out o) != 0) return null;
                return ((IAudioEndpointVolume)o).GetMasterVolumeLevel(out db) == 0 ? db : (double?)null;
            }
            catch (Exception) { return null; }
        }

        sealed class Louder : Part
        {
            public float By;
            public override void Run(ApoSound s) { foreach (int c in On) { var d = s.sound[c].Data; for (int i = 0; i < d.Length; i++) d[i] *= By; } }
        }

        /// <summary>y = b0 x0 + b1 x1 ... - a1 y1 - a2 y2 ...</summary>
        sealed class Band : Part
        {
            readonly double[] b, a;
            readonly double[][] z;                        // what it remembers, for each channel
            public Band(double[] b, double[] a, int channels) { this.b = b; this.a = a; z = Enumerable.Range(0, channels).Select(i => new double[b.Length]).ToArray(); }
            public override void Run(ApoSound s)
            {
                int n = a.Length;
                for (int c = 0; c < On.Length; c++)
                {
                    var d = s.sound[On[c]].Data; var m = z[c];
                    for (int i = 0; i < d.Length; i++)
                    {
                        double x = d[i], y = b[0] * x + m[0];
                        for (int k = 0; k < n; k++) m[k] = b[k + 1] * x - a[k] * y + m[k + 1];
                        d[i] = (float)y;
                    }
                    for (int k = 0; k < n; k++) if (Math.Abs(m[k]) < 1e-30) m[k] = 0;
                }
            }
        }

        sealed class Later : Part
        {
            readonly float[][] held;
            public Later(int n, int channels) { held = Enumerable.Range(0, channels).Select(i => new float[n]).ToArray(); }
            public override void Run(ApoSound s)
            {
                for (int c = 0; c < On.Length; c++)
                {
                    float[] d = s.sound[On[c]].Data, h = held[c];
                    if (h.Length == 0) continue;
                    var all = new float[h.Length + d.Length];
                    h.CopyTo(all, 0); d.CopyTo(all, h.Length);
                    Array.Copy(all, 0, d, 0, d.Length);
                    Array.Copy(all, d.Length, h, 0, h.Length);
                }
            }
        }

        // ---- Copy
        void Copies(string value)
        {
            var p = new Mix();
            foreach (string one in value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var half = one.Split(new[] { '=' }, StringSplitOptions.RemoveEmptyEntries);
                if (half.Length != 2) continue;
                var from = new List<KeyValuePair<int, float>>();
                foreach (string term in half[1].Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var f = term.Split(new[] { '*' }, StringSplitOptions.RemoveEmptyEntries);
                    string by = "", channel = "";
                    if (f.Length == 2) { by = f[0]; channel = f[1]; }
                    else if (f.Length == 1) { if (f[0] == "0" || f[0].IndexOf('.') >= 0) by = f[0]; else channel = f[0]; }
                    double k = by == "" ? 1 : ApoLine.Number(by);
                    if (by.Length > 2 && by.EndsWith("db", StringComparison.OrdinalIgnoreCase)) k = Math.Pow(10, k / 20);
                    from.Add(new KeyValuePair<int, float>(channel == "" ? -1 : ApoDevice.Find(channel, names), (float)k));
                }
                if (from.Count == 0) continue;
                int to = ApoDevice.Find(half[0], names);
                p.To.Add(to < 0 ? half[0] : names[to]);
                p.From.Add(from);
            }
            p.Into = new int[p.To.Count];
            for (int i = 0; i < p.To.Count; i++)
            {
                int to = names.IndexOf(p.To[i]);
                if (to < 0) { to = names.Count; names.Add(p.To[i]); sound.Add(new Buffer(frames)); }      // a channel that's only inside this set
                p.Into[i] = to;
            }
            parts.Add(p);
        }
        sealed class Mix : Part
        {
            public readonly List<string> To = new List<string>();
            public readonly List<List<KeyValuePair<int, float>>> From = new List<List<KeyValuePair<int, float>>>();
            public int[] Into;
            public override void Run(ApoSound s)
            {
                var made = new Dictionary<int, float[]>();                                               // first all of it, so L=R R=L swaps them
                for (int i = 0; i < Into.Length; i++)
                {
                    var o = new float[s.frames];
                    foreach (var f in From[i])
                        if (f.Key < 0) for (int k = 0; k < o.Length; k++) o[k] += f.Value;
                        else { var d = s.sound[f.Key].Data; for (int k = 0; k < o.Length; k++) o[k] += f.Value * d[k]; }
                    made[Into[i]] = o;
                }
                foreach (var m in made) m.Value.CopyTo(s.sound[m.Key].Data, 0);
            }
        }

        // ---- filters as long as a recording
        sealed class Long : Part
        {
            readonly int n, taps;
            readonly double[][] re, im;                   // the filters, as spectrums
            readonly float[][] tail;
            public Long(float[][] filters, int frames, int channels)
            {
                taps = filters.Max(f => f.Length);
                for (n = 1; n < frames + taps; ) n *= 2;
                re = new double[filters.Length][]; im = new double[filters.Length][];
                for (int i = 0; i < filters.Length; i++)
                {
                    re[i] = new double[n]; im[i] = new double[n];
                    for (int k = 0; k < filters[i].Length; k++) re[i][k] = filters[i][k];
                    Fft.Run(re[i], im[i]);
                }
                tail = Enumerable.Range(0, channels).Select(i => new float[taps]).ToArray();
            }
            public override void Run(ApoSound s)
            {
                for (int c = 0; c < On.Length; c++)
                {
                    float[] d = s.sound[On[c]].Data, t = tail[c];
                    double[] x = new double[n], y = new double[n], fr = re[c % re.Length], fi = im[c % re.Length];
                    for (int i = 0; i < d.Length; i++) x[i] = d[i];
                    Fft.Run(x, y);
                    for (int i = 0; i < n; i++) { double r = x[i] * fr[i] - y[i] * fi[i]; y[i] = x[i] * fi[i] + y[i] * fr[i]; x[i] = r; }
                    Fft.Back(x, y);
                    for (int i = 0; i < taps; i++) x[i] += t[i];
                    for (int i = 0; i < d.Length; i++) d[i] = (float)x[i];
                    for (int i = 0; i < taps; i++) t[i] = d.Length + i < n ? (float)x[d.Length + i] : 0;
                }
            }
        }

        void Graphic(string value)
        {
            if (value.IndexOf('.') < 0) value = value.Replace(',', '.');
            var k = Number.Matches(value).Cast<Match>().Select(m => ApoLine.Number(m.Value)).ToList();
            var dots = new List<KeyValuePair<double, double>>();
            for (int i = 0; i + 1 < k.Count; i += 2) dots.Add(new KeyValuePair<double, double>(k[i], k[i + 1]));
            Add(new Long(new[] { Shape(dots.OrderBy(d => d.Key).ToList(), rate) }, frames, on.Count));
        }

        /// <summary>A filter that's this loud at these frequencies, with as little delay as there can be.</summary>
        internal static float[] Shape(List<KeyValuePair<double, double>> dots, int rate)
        {
            const int N = 16384;
            double[] re = new double[2 * N], im = new double[2 * N];
            for (int i = 0; i < N; i++) re[i] = re[2 * N - 1 - i] = Math.Max(Math.Log(1e-5), At(dots, i * (double)rate / (2 * N)) / 20 * Math.Log(10));
            Fft.Back(re, im);                             // from the logarithm of how loud it is ...
            for (int i = 1; i < N; i++) { re[i] += re[2 * N - i]; im[i] -= im[2 * N - i]; re[2 * N - i] = im[2 * N - i] = 0; }
            im[N] = -im[N];
            Fft.Run(re, im);                              // ... to the phase that goes with it
            for (int i = 0; i < 2 * N; i++) { double e = Math.Exp(re[i]), p = im[i]; re[i] = e * Math.Cos(p); im[i] = e * Math.Sin(p); }
            Fft.Back(re, im);
            var f = new float[N];
            for (int i = 0; i < N; i++) f[i] = (float)(re[i] * 0.5 * (1 + Math.Cos(Math.PI * i / N)));
            return f;
        }
        static double At(List<KeyValuePair<double, double>> dots, double hz)
        {
            if (dots.Count == 0) return 0;
            if (hz <= dots[0].Key) return dots[0].Value;
            for (int i = 1; i < dots.Count; i++)
                if (hz <= dots[i].Key)
                {
                    double a = Math.Log(Math.Max(1e-3, dots[i - 1].Key)), b = Math.Log(Math.Max(1e-3, dots[i].Key));
                    return b <= a ? dots[i].Value : dots[i - 1].Value + (dots[i].Value - dots[i - 1].Value) * (Math.Log(hz) - a) / (b - a);
                }
            return dots[dots.Count - 1].Value;
        }

        void Room(string file, string value)
        {
            string path;
            try { path = Path.IsPathRooted(value) ? value : Path.Combine(Path.GetDirectoryName(file), value); } catch (ArgumentException) { return; }
            int hz = 0;
            float[][] w = null;
            try { w = Wave(path, out hz); } catch (Exception) { }
            if (w == null) { Miss(Path.GetFileName(path) + (File.Exists(path) ? " (only .wav files)" : " (not found)")); return; }
            if (Math.Abs(hz - rate) > 1) { Miss(Path.GetFileName(path) + " (made for " + hz + " Hz)"); return; }
            Add(new Long(w, frames, on.Count));
        }
        /// <summary>A .wav file's channels, or null when it's another kind of file.</summary>
        internal static float[][] Wave(string path, out int hz)
        {
            hz = 0;
            byte[] b = File.ReadAllBytes(path);
            if (b.Length < 44 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF" || Encoding.ASCII.GetString(b, 8, 4) != "WAVE") return null;
            int kind = 0, channels = 0, bits = 0;
            for (int at = 12; at + 8 <= b.Length; )
            {
                string id = Encoding.ASCII.GetString(b, at, 4);
                int n = BitConverter.ToInt32(b, at + 4);
                if (n < 0) return null;
                at += 8;
                if (id == "fmt ")
                {
                    kind = BitConverter.ToUInt16(b, at); channels = BitConverter.ToUInt16(b, at + 2); hz = BitConverter.ToInt32(b, at + 4); bits = BitConverter.ToUInt16(b, at + 14);
                    if (kind == 0xFFFE && n >= 26) kind = BitConverter.ToUInt16(b, at + 24);
                }
                else if (id == "data")
                {
                    int one = bits / 8;
                    if (channels < 1 || !(kind == 1 && (bits == 16 || bits == 24 || bits == 32) || kind == 3 && (bits == 32 || bits == 64))) return null;
                    int count = Math.Min(n, b.Length - at) / (one * channels);
                    var o = Enumerable.Range(0, channels).Select(i => new float[count]).ToArray();
                    for (int f = 0; f < count; f++)
                        for (int c = 0; c < channels; c++)
                        {
                            int p = at + (f * channels + c) * one;
                            o[c][f] = kind == 3 ? (bits == 32 ? BitConverter.ToSingle(b, p) : (float)BitConverter.ToDouble(b, p)) : bits == 16 ? BitConverter.ToInt16(b, p) / 32768f
                                : bits == 24 ? ((b[p] << 8 | b[p + 1] << 16 | b[p + 2] << 24) >> 8) / 8388608f : BitConverter.ToInt32(b, p) / 2147483648f;
                        }
                    return count == 0 ? null : o;
                }
                at += n + (n & 1);
            }
            return null;
        }

        // ---- plugins
        void Plugin(string value)
        {
            var p = ApoPlugin.Of(value);
            string path = ApoPlugin.FullPath(p.Library, q.Plugins), name = Path.GetFileNameWithoutExtension(path);
            if (path == "" || on.Count == 0) return;
            if (q.Skip.Contains(path, StringComparer.OrdinalIgnoreCase)) { Miss(name + " (it crashed or hung)"); return; }
            if (q.Stop()) return;
            q.Busy(path, true);
            var made = new Plug(path, name);
            string wrong = made.Start(p, on, this);
            q.Busy(null, true);
            if (wrong != null) { made.Dispose(); Miss(name + (wrong == Vst.Missing ? " (not found)" : wrong == Vst.Crashed ? " (it crashed)" : " (can't be loaded)")); return; }
            Add(made);
        }

        sealed class Plug : Part
        {
            readonly string path, name;
            readonly List<Vst> all = new List<Vst>();     // one plugin for each pair of channels (or however many it takes)
            readonly List<IntPtr> ins = new List<IntPtr>(), outs = new List<IntPtr>();
            readonly List<Buffer> own = new List<Buffer>();
            int each;
            bool broken, ran;
            public Plug(string path, string name) { this.path = path; this.name = name; }

            [HandleProcessCorruptedStateExceptions, SecurityCritical]
            public string Start(ApoPlugin p, List<int> on, ApoSound s)
            {
                string wrong;
                var first = Vst.Open(path, 2, out wrong);
                if (first == null) return wrong;
                all.Add(first);
                each = Math.Max(first.Ins, first.Outs);
                if (each == 0) return Vst.NoEntry;
                while (all.Count * each < on.Count) { var v = Vst.Open(path, 2, out wrong); if (v == null) return wrong; all.Add(v); }
                try
                {
                    for (int i = 0; i < all.Count; i++)
                    {
                        all[i].Used = Math.Min(each, on.Count - i * each);
                        all[i].Ready(s.rate, s.frames);
                        all[i].Set(p);
                        all[i].Start();
                    }
                }
                catch (Exception ex) { if (ex is AccessViolationException || ex is SEHException) Vst.Hurt = true; return Vst.Crashed; }
                for (int i = 0; i < on.Count; i++) own.Add(new Buffer(s.frames));
                for (int i = 0; i < all.Count; i++)
                {
                    IntPtr a = Marshal.AllocHGlobal(IntPtr.Size * (first.Ins + 1)), b = Marshal.AllocHGlobal(IntPtr.Size * (first.Outs + 1));
                    ins.Add(a); outs.Add(b);
                    for (int c = 0; c < first.Ins; c++) Marshal.WriteIntPtr(a, c * IntPtr.Size, i * each + c < on.Count ? s.sound[on[i * each + c]].At : Spare(s.frames));
                    for (int c = 0; c < first.Outs; c++) Marshal.WriteIntPtr(b, c * IntPtr.Size, i * each + c < on.Count ? own[i * each + c].At : Spare(s.frames));
                }
                return null;
            }
            IntPtr Spare(int n) { var b = new Buffer(n); spare.Add(b); return b.At; }
            readonly List<Buffer> spare = new List<Buffer>();

            [HandleProcessCorruptedStateExceptions, SecurityCritical]
            public override void Run(ApoSound s)
            {
                if (broken) return;
                s.q.Busy(path, !ran);                     // said out loud only the first time: that takes time too
                try
                {
                    foreach (var b in own) Array.Clear(b.Data, 0, s.frames);
                    for (int i = 0; i < all.Count; i++) all[i].Run(ins[i], outs[i], s.frames);
                    s.q.Busy(null, !ran);
                    ran = true;
                }
                catch (Exception ex)
                {
                    if (ex is AccessViolationException || ex is SEHException) Vst.Hurt = true;
                    broken = true;
                    s.Miss(name + " (it crashed)");
                    return;                               // the sound goes past it
                }
                for (int i = 0; i < On.Length; i++) own[i].Data.CopyTo(s.sound[On[i]].Data, 0);
            }
            public override void Dispose()
            {
                foreach (var v in all) v.Dispose();
                foreach (var b in own.Concat(spare)) b.Dispose();
                foreach (var p in ins.Concat(outs)) Marshal.FreeHGlobal(p);
                all.Clear(); own.Clear(); spare.Clear(); ins.Clear(); outs.Clear();
            }
        }
    }

    /// <summary>The sums a set can have in it: "Eval: f = 2 * 440", "If: sampleRate == 48000" and the ones between backticks.</summary>
    class ApoSum
    {
        public class Wrong : Exception { public Wrong(string what) : base(what) { } }
        readonly Dictionary<string, object> known = new Dictionary<string, object> { { "pi", Math.PI }, { "e", Math.E }, { "true", true }, { "false", false } };
        public object this[string name] { set { known[name] = value; } }

        string s; int i; string token; object literal;    // what's being read, and the piece it's at

        public object Of(string sum)
        {
            s = sum; i = 0;
            Next();
            object v = Whole();
            if (token != "") throw new Wrong("something after the end");
            return v;
        }

        public static bool True(object v)
        {
            if (v is bool) return (bool)v;
            if (v is double) return (double)v != 0;
            throw new Wrong("not yes or no");
        }
        public static string Said(object v) { return v is double ? ApoLine.Num((double)v) : v is bool ? ((bool)v ? "true" : "false") : (string)v; }
        static double N(object v) { if (v is double) return (double)v; if (v is bool) return (bool)v ? 1 : 0; throw new Wrong("not a number"); }

        void Next()
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            literal = null;
            if (i >= s.Length) { token = ""; return; }
            char c = s[i];
            int from = i;
            if (char.IsDigit(c) || c == '.' && i + 1 < s.Length && char.IsDigit(s[i + 1]))
            {
                var m = Regex.Match(s.Substring(i), @"^(0x[0-9a-fA-F]+|(\d+\.?\d*|\.\d+)([eE][-+]?\d+)?)");
                i += m.Length; token = "number";
                literal = m.Value.StartsWith("0x") ? (double)Convert.ToInt64(m.Value.Substring(2), 16) : double.Parse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture);
            }
            else if (char.IsLetter(c) || c == '_') { while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++; token = "name"; literal = s.Substring(from, i - from); if ((string)literal == "and" || (string)literal == "or") token = (string)literal == "and" ? "&&" : "||"; }
            else if (c == '"')
            {
                var b = new StringBuilder();
                for (i++; i < s.Length && s[i] != '"'; i++) { if (s[i] == '\\' && i + 1 < s.Length) i++; b.Append(s[i]); }
                if (i >= s.Length) throw new Wrong("no end to the text");
                i++; token = "text"; literal = b.ToString();
            }
            else
            {
                string two = i + 1 < s.Length ? s.Substring(i, 2) : "";
                token = two == "==" || two == "!=" || two == "<=" || two == ">=" || two == "&&" || two == "||" ? two : c.ToString();
                i += token.Length;
            }
        }
        bool Take(string t) { if (token != t) return false; Next(); return true; }
        void Must(string t) { if (!Take(t)) throw new Wrong("no " + t); }

        object Whole()
        {
            if (token == "name")
            {
                int back = i; string name = (string)literal;
                Next();
                if (token == "=") { Next(); object v = Whole(); known[name] = v; return v; }
                i = back; token = "name"; literal = name;
            }
            object a = Or();
            if (!Take("?")) return a;
            object x = Whole(); Must(":"); object y = Whole();
            return True(a) ? x : y;
        }
        object Or() { object a = And(); while (Take("||")) { object b = And(); a = True(a) | True(b); } return a; }
        object And() { object a = Same(); while (Take("&&")) { object b = Same(); a = True(a) & True(b); } return a; }
        object Same()
        {
            object a = Plus();
            while (token == "==" || token == "!=" || token == "<" || token == ">" || token == "<=" || token == ">=")
            {
                string t = token; Next();
                object b = Plus();
                int d = a is string && b is string ? Math.Sign(string.CompareOrdinal((string)a, (string)b)) : a is string || b is string ? 2 : N(a).CompareTo(N(b));
                if (d == 2 && t != "==" && t != "!=") throw new Wrong("text and a number");
                a = t == "==" ? d == 0 : t == "!=" ? d != 0 : t == "<" ? d < 0 : t == ">" ? d > 0 : t == "<=" ? d <= 0 : d >= 0;
            }
            return a;
        }
        object Plus()
        {
            object a = Times();
            for (; ; )
                if (Take("+")) { object b = Times(); if (a is string || b is string) a = Said(a) + Said(b); else a = N(a) + N(b); }
                else if (Take("-")) a = N(a) - N(Times());
                else return a;
        }
        object Times()
        {
            object a = Sign();
            for (; ; )
                if (Take("*")) a = N(a) * N(Sign());
                else if (Take("/")) a = N(a) / N(Sign());
                else return a;
        }
        object Sign()
        {
            if (Take("-")) return -N(Sign());
            if (Take("+")) return Sign();
            if (Take("!") || token == "name" && (string)literal == "not" && Take("name")) return !True(Sign());
            object a = One();
            return Take("^") ? Math.Pow(N(a), N(Sign())) : a;
        }
        object One()
        {
            if (Take("(")) { object v = Whole(); Must(")"); return v; }
            if (token == "number" || token == "text") { object v = literal; Next(); return v; }
            if (token != "name") throw new Wrong("nothing there");
            string name = (string)literal;
            Next();
            if (!Take("(")) { object v; if (!known.TryGetValue(name, out v)) throw new Wrong("no " + name); return v; }
            var a = new List<object>();
            if (!Take(")")) { do a.Add(Whole()); while (Take(",")); Must(")"); }
            if (name == "regexSearch" && a.Count == 2) { try { return Regex.Match((string)a[1], (string)a[0]).Value; } catch (Exception) { throw new Wrong(name); } }
            var n = a.Select(N).ToArray();
            if (n.Length > 0) switch (name) { case "min": return n.Min(); case "max": return n.Max(); case "sum": return n.Sum(); }
            if (n.Length == 2) switch (name) { case "pow": return Math.Pow(n[0], n[1]); case "atan2": return Math.Atan2(n[0], n[1]); case "fmod": return Math.IEEERemainder(n[0], n[1]); }
            if (n.Length == 1)
                switch (name)
                {
                    case "sin": return Math.Sin(n[0]); case "cos": return Math.Cos(n[0]); case "tan": return Math.Tan(n[0]); case "asin": return Math.Asin(n[0]); case "acos": return Math.Acos(n[0]); case "atan": return Math.Atan(n[0]);
                    case "sinh": return Math.Sinh(n[0]); case "cosh": return Math.Cosh(n[0]); case "tanh": return Math.Tanh(n[0]); case "exp": return Math.Exp(n[0]); case "ln": case "log": return Math.Log(n[0]); case "log10": return Math.Log10(n[0]); case "log2": return Math.Log(n[0], 2);
                    case "sqrt": return Math.Sqrt(n[0]); case "cbrt": return n[0] < 0 ? -Math.Pow(-n[0], 1.0 / 3) : Math.Pow(n[0], 1.0 / 3); case "abs": return Math.Abs(n[0]); case "floor": return Math.Floor(n[0]); case "ceil": return Math.Ceiling(n[0]); case "round": case "rint": return Math.Round(n[0]); case "trunc": return Math.Truncate(n[0]);
                }
            throw new Wrong("no " + name);
        }
    }
}
