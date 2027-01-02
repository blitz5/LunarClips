using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace Sovereign
{
    // ---------------------------------------------------------------- WASAPI interop
    enum EDataFlow { eRender = 0, eCapture = 1, eAll = 2 }
    enum ERole { eConsole = 0, eMultimedia = 1, eCommunications = 2 }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(EDataFlow dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(int stgmAccess, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROPERTYKEY { public Guid fmtid; public int pid; }

    [StructLayout(LayoutKind.Sequential)]
    struct PROPVARIANT { public ushort vt; public ushort r1, r2, r3; public IntPtr p; public IntPtr p2; }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint padding);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr pFormat, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defPeriod, out long minPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }

    // ---------------------------------------------------------------- per-app audio (process loopback, Windows 10 2004+)
    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IActivateAudioInterfaceAsyncOperation
    {
        [PreserveSig] int GetActivateResult(out int activateResult, [MarshalAs(UnmanagedType.IUnknown)] out object activatedInterface);
    }

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IActivateAudioInterfaceCompletionHandler
    {
        [PreserveSig] int ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation);
    }

    [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAgileObject { }

    /// <summary>Windows hands the per-app audio client over on another thread: this waits for it. (Must be agile.)</summary>
    [ClassInterface(ClassInterfaceType.None), ComVisible(true)]
    public class AudioActivation : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public readonly ManualResetEvent Done = new ManualResetEvent(false);
        public int Result = -1;
        public object Client;
        public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation op)
        {
            try { int hr; object o; int call = op.GetActivateResult(out hr, out o); Result = call < 0 ? call : hr; Client = o; }
            catch (Exception ex) { Result = Marshal.GetHRForException(ex); }
            Done.Set();
            return 0;
        }
    }

    /// <summary>Whose sound a desktop source records: one process tree (Include) or everything but one (exclude).</summary>
    public class LoopTarget
    {
        public int Pid;
        public bool Include;
        public string Name = "";
        /// <summary>Everything except more than one app: Windows can only leave out one, so every other program is recorded by itself (AudioPipe).</summary>
        public const int Split = -1;
        public static bool Same(LoopTarget a, LoopTarget b)
        {
            if (a == null || b == null) return a == null && b == null;
            return a.Pid == b.Pid && a.Include == b.Include;
        }
    }

    /// <summary>Decides, from moment to moment, what the desktop and voice sources record: the whole output device,
    /// just the game, or everything except voice chat (Discord, TeamSpeak, Mumble).</summary>
    class AudioRouting
    {
        static readonly string[] VoiceApps = { "discord", "discordptb", "discordcanary", "teamspeak", "ts3client_win64", "ts3client_win32", "mumble", "guilded" };
        static int build = -1;
        readonly AppSettings s;
        readonly GameTracker games;

        /// <summary>Apps with a track of their own, fixed for as long as this capture runs.</summary>
        public readonly List<AppSound> Apps;
        internal Func<string, int> FindApp = exe => ProcTree.Now.Find(exe);   // the self-test swaps it

        public AudioRouting(AppSettings s, GameTracker games) { this.s = s; this.games = games; Apps = AppsOf(s); }

        public static List<AppSound> AppsOf(AppSettings s) { return Supported && s.DesktopAudio ? AppSound.Parse(s.AppSounds) : new List<AppSound>(); }

        /// <summary>The apps that must not be in the desktop sound: they have their own track, or are left out altogether.</summary>
        public List<int> LeaveOut()
        {
            var list = new List<int>();
            if (s.VoiceChat != "mix") { int v = VoicePid(); if (v != 0) list.Add(v); }
            foreach (var a in Apps) { int p = FindApp(a.Exe); if (p != 0 && !list.Contains(p)) list.Add(p); }
            return list;
        }

        /// <summary>Whether the desktop source, recording this, doesn't have that app in it.</summary>
        bool Missing(LoopTarget desk, int pid)
        {
            if (desk == null) return false;
            if (desk.Pid == LoopTarget.Split) return LeaveOut().Contains(pid);
            if (desk.Include) return desk.Pid != pid && !ProcTree.Now.Under(pid, desk.Pid);
            return desk.Pid == pid;
        }

        /// <summary>Per-app audio needs Windows 10 version 2004 (build 19041) or newer.</summary>
        public static bool Supported { get { if (build < 0) build = Native.WindowsBuild(); return build >= 19041; } }

        /// <summary>Voice chat needs a source of its own: for its own track, or to be mixed back in while only the game is recorded.</summary>
        public bool VoiceSource { get { return Supported && s.DesktopAudio && (s.VoiceChat == "track" || (s.VoiceChat == "mix" && s.AudioCapture == "game")); } }
        public bool VoiceTrack { get { return Supported && s.DesktopAudio && s.VoiceChat == "track"; } }

        /// <summary>null = the whole output device, as before.</summary>
        public LoopTarget Desktop()
        {
            if (!Supported) return null;
            if (s.AudioCapture == "game" && games != null)
            {
                int g = games.RunningGamePid;
                if (g != 0) return new LoopTarget { Pid = g, Include = true, Name = "the game only" };
            }
            var skip = LeaveOut();
            if (skip.Count == 1) return new LoopTarget { Pid = skip[0], Include = false, Name = Apps.Count == 0 ? "everything except voice chat" : "everything except " + ProcTree.Now.Exe(skip[0]) };
            if (skip.Count > 1) return new LoopTarget { Pid = LoopTarget.Split, Name = "every program except " + skip.Count };
            return null;
        }

        /// <summary>Voice chat on its own, but only while the desktop source leaves it out (otherwise it would be heard twice).</summary>
        public LoopTarget Voice()
        {
            int v = VoicePid();
            if (v == 0 || Apps.Any(a => FindApp(a.Exe) == v) || !Missing(Desktop(), v)) return null;
            return new LoopTarget { Pid = v, Include = true, Name = "voice chat" };
        }

        /// <summary>An app with its own track, while it's open.</summary>
        public LoopTarget App(string exe)
        {
            int p = FindApp(exe);
            if (p == 0 || !Missing(Desktop(), p)) return null;
            return new LoopTarget { Pid = p, Include = true, Name = exe };
        }

        /// <summary>The top process of the running voice chat app (its children play the sound), or 0.</summary>
        public static int VoicePid()
        {
            var now = ProcTree.Now;
            foreach (string app in VoiceApps) { int p = now.Find(app); if (p != 0) return p; }
            return 0;
        }
    }

    public class AudioDeviceInfo
    {
        public string Id, Name;
        public override string ToString() { return Name; }
    }

    static class AudioDevices
    {
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT pv);

        public static List<AudioDeviceInfo> List(bool capture) { return List(capture, 1); }

        /// <summary>1: the ones that are connected. 4 and 8: known, but not plugged in now.</summary>
        internal static List<AudioDeviceInfo> List(bool capture, int states)
        {
            var list = new List<AudioDeviceInfo>();
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                IMMDeviceCollection col;
                if (en.EnumAudioEndpoints(capture ? EDataFlow.eCapture : EDataFlow.eRender, states, out col) == 0)
                {
                    int n; col.GetCount(out n);
                    for (int i = 0; i < n; i++)
                    {
                        IMMDevice d;
                        if (col.Item(i, out d) != 0) continue;
                        string id; d.GetId(out id);
                        list.Add(new AudioDeviceInfo { Id = id, Name = FriendlyName(d) });
                        Marshal.ReleaseComObject(d);
                    }
                    Marshal.ReleaseComObject(col);
                }
                Marshal.ReleaseComObject(en);
            }
            catch (Exception ex) { Log.Write("Audio device list failed: " + ex.Message); }
            return list;
        }

        /// <summary>The device Windows uses by itself, or "".</summary>
        public static string DefaultId(bool capture)
        {
            string id = "";
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                IMMDevice d;
                if (en.GetDefaultAudioEndpoint(capture ? EDataFlow.eCapture : EDataFlow.eRender, ERole.eConsole, out d) == 0) { d.GetId(out id); Marshal.ReleaseComObject(d); }
                Marshal.ReleaseComObject(en);
            }
            catch (Exception ex) { Log.Write("Default audio device: " + ex.Message); }
            return id ?? "";
        }

        /// <summary>The device to record: the one you picked while it's connected. Without it: the same one in another socket (Windows
        /// takes that for a new one), then for a mic the one your microphone effects are on, then the one Windows uses. "": none.</summary>
        public static string Using(bool capture, string picked)
        {
            if (string.IsNullOrEmpty(picked)) return DefaultId(capture);
            var there = List(capture);
            if (there.Any(d => d.Id == picked)) return picked;
            return Instead(NameOf(picked), there, DefaultId(capture), id => capture && MicSets.OnDevice(true, id));
        }

        internal static string Instead(string picked, IList<AudioDeviceInfo> there, string windows, Func<string, bool> effects)
        {
            var same = picked.Length > 0 ? there.FirstOrDefault(d => Bare(d.Name) == Bare(picked)) : null;
            if (same != null) return same.Id;
            var first = there.OrderBy(d => d.Id == windows ? 0 : 1).FirstOrDefault(d => effects(d.Id));
            if (first != null) return first.Id;
            return there.Any(d => d.Id == windows) || there.Count == 0 ? windows : there[0].Id;
        }

        /// <summary>"Microphone (2- HyperX SoloCast)" in a second socket is the same one as "Microphone (HyperX SoloCast)".</summary>
        static string Bare(string name) { return Regex.Replace(name ?? "", @"\(\d+- ", "(").Trim().ToLowerInvariant(); }

        /// <summary>"Microphone (2- HyperX SoloCast)" is a HyperX SoloCast.</summary>
        internal static string Short(string name)
        {
            var m = Regex.Match(name ?? "", @"\((?:\d+- )?(.+)\)\s*$");
            return m.Success ? m.Groups[1].Value : name ?? "";
        }

        /// <summary>A device's name, also while it isn't connected. "": Windows doesn't know it any more.</summary>
        public static string NameOf(string id)
        {
            string name = "";
            if (string.IsNullOrEmpty(id)) return name;
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                IMMDevice d;
                if (en.GetDevice(id, out d) == 0) { name = FriendlyName(d); Marshal.ReleaseComObject(d); }
                Marshal.ReleaseComObject(en);
            }
            catch (Exception ex) { Log.Write("Audio device name: " + ex.Message); }
            return name;
        }

        public static string FriendlyName(IMMDevice d)
        {
            try
            {
                IPropertyStore ps;
                if (d.OpenPropertyStore(0, out ps) != 0) return "Audio device";
                var key = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
                PROPVARIANT pv;
                string name = "Audio device";
                if (ps.GetValue(ref key, out pv) == 0)
                {
                    if (pv.vt == 31 && pv.p != IntPtr.Zero) name = Marshal.PtrToStringUni(pv.p);
                    PropVariantClear(ref pv);
                }
                Marshal.ReleaseComObject(ps);
                return name;
            }
            catch { return "Audio device"; }
        }
    }

    // ---------------------------------------------------------------- one capture endpoint -> 48 kHz stereo timeline
    /// <summary>
    /// Takes steady background noise (a fan, hum, hiss) out of the mic while you talk over it. It works on short
    /// slices of sound (21 ms, half overlapping). For each pitch band it follows the quietest level of the last second
    /// or so, which is the noise between your words, and turns the band down where it's no louder than that noise.
    /// Speech comes and goes, so it stays. Both channels go through one FFT; the sound comes out 1024 samples late.
    /// </summary>
    class Denoiser
    {
        public const int N = 1024, H = N / 2, Bins = N / 2 + 1, Latency = N;
        const int SubFrames = 16, Subs = 8;   // the noise is the quietest level of the last 16 x 8 slices (1.4 s)
        public volatile int Strength;         // 0 (passes through, still late) to 100

        static readonly double[] win = new double[N], cos = new double[N / 2], sin = new double[N / 2];
        static readonly int[] rev = new int[N];
        readonly double[] inL = new double[N], inR = new double[N], accL = new double[N], accR = new double[N], outL = new double[H], outR = new double[H];
        readonly double[] re = new double[N], im = new double[N];
        readonly double[][] smooth = { new double[Bins], new double[Bins] }, cur = { new double[Bins], new double[Bins] }, kept = { new double[Bins], new double[Bins] };
        readonly double[][][] mins = { new double[Subs][], new double[Subs][] };
        int pos, frames, filled;

        static Denoiser()
        {
            int bits = 0;
            while ((1 << bits) < N) bits++;
            for (int i = 0; i < N; i++)
            {
                win[i] = Math.Sqrt(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N));   // square-root Hann: in and out, overlapping by half, adds up to 1
                int r = 0;
                for (int b = 0; b < bits; b++) if ((i & (1 << b)) != 0) r |= 1 << (bits - 1 - b);
                rev[i] = r;
            }
            for (int i = 0; i < N / 2; i++) { cos[i] = Math.Cos(2 * Math.PI * i / N); sin[i] = -Math.Sin(2 * Math.PI * i / N); }
        }

        public Denoiser()
        {
            for (int c = 0; c < 2; c++) for (int s = 0; s < Subs; s++) mins[c][s] = new double[Bins];
        }

        /// <summary>Stereo pairs in place.</summary>
        public void Process(float[] st, int count)
        {
            for (int i = 0; i < count; i++)
            {
                inL[H + pos] = st[i * 2];
                inR[H + pos] = st[i * 2 + 1];
                st[i * 2] = (float)outL[pos];
                st[i * 2 + 1] = (float)outR[pos];
                if (++pos == H) { pos = 0; Slice(); }
            }
        }

        void Slice()
        {
            for (int k = 0; k < N; k++) { re[k] = inL[k] * win[k]; im[k] = inR[k] * win[k]; }
            Fft(re, im);
            double s = Math.Max(0, Math.Min(100, Strength)) / 100.0;
            double ramp = Math.Min(1, frames / (double)(SubFrames * Subs));   // eases in while it learns the noise
            double over = 1 + 1.5 * s, floor = Math.Pow(10, -(6 + 30 * s) * ramp / 20);
            for (int k = 0; k <= N / 2; k++)
            {
                int m = (N - k) & (N - 1);
                double zr = re[k], zi = im[k], mr = re[m], mi = im[m];
                double lr = (zr + mr) / 2, li = (zi - mi) / 2, rr = (zi + mi) / 2, ri = -(zr - mr) / 2;   // the two channels' spectra
                double gl = s > 0 ? Gain(0, k, lr * lr + li * li, over, floor) : 1, gr = s > 0 ? Gain(1, k, rr * rr + ri * ri, over, floor) : 1;
                if (s <= 0) { Learn(0, k, lr * lr + li * li); Learn(1, k, rr * rr + ri * ri); }
                lr *= gl; li *= gl; rr *= gr; ri *= gr;
                re[k] = lr - ri; im[k] = li + rr;
                if (k > 0 && k < N / 2) { re[m] = lr + ri; im[m] = rr - li; }
            }
            if (++filled == SubFrames)
            {
                filled = 0;
                for (int c = 0; c < 2; c++)
                {
                    var oldest = mins[c][Subs - 1];
                    Array.Copy(mins[c], 0, mins[c], 1, Subs - 1);
                    Array.Copy(cur[c], oldest, Bins);
                    mins[c][0] = oldest;
                    Array.Copy(smooth[c], cur[c], Bins);
                }
            }
            for (int k = 0; k < N; k++) im[k] = -im[k];   // inverse: conjugate, forward, conjugate
            Fft(re, im);
            for (int k = 0; k < N; k++)
            {
                accL[k] += re[k] / N * win[k];
                accR[k] += -im[k] / N * win[k];
            }
            Array.Copy(accL, outL, H);
            Array.Copy(accR, outR, H);
            Array.Copy(accL, H, accL, 0, H); Array.Clear(accL, H, H);
            Array.Copy(accR, H, accR, 0, H); Array.Clear(accR, H, H);
            Array.Copy(inL, H, inL, 0, H);
            Array.Copy(inR, H, inR, 0, H);
            frames++;
        }

        /// <summary>Follows the band's level: smoothed, and the quietest of each stretch of slices.</summary>
        double Learn(int c, int k, double p)
        {
            double sm = smooth[c][k] = frames == 0 ? p : 0.7 * smooth[c][k] + 0.3 * p;
            if (filled == 0 || sm < cur[c][k]) cur[c][k] = sm;
            double noise = cur[c][k];
            int have = Math.Min(Subs, frames / SubFrames);
            for (int i = 0; i < have; i++) if (mins[c][i][k] < noise) noise = mins[c][i][k];
            return noise * 2.0;   // the quietest moments sit below the noise's usual level
        }

        double Gain(int c, int k, double p, double over, double floor)
        {
            double n = Math.Max(Learn(c, k, p) * over, 1e-20);
            double post = p / n;
            double prio = 0.98 * kept[c][k] / n + 0.02 * Math.Max(post - 1, 0);   // what's left of the sound is speech
            double g = prio / (1 + prio);
            if (g < floor) g = floor;
            kept[c][k] = g * g * p;
            return g;
        }

        static void Fft(double[] re, double[] im)
        {
            for (int i = 0; i < N; i++)
            {
                int j = rev[i];
                if (j > i) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
            }
            for (int size = 2; size <= N; size <<= 1)
            {
                int half = size >> 1, step = N / size;
                for (int start = 0; start < N; start += size)
                    for (int j = 0; j < half; j++)
                    {
                        double wr = cos[j * step], wi = sin[j * step];
                        int a = start + j, b = a + half;
                        double xr = re[b] * wr - im[b] * wi, xi = re[b] * wi + im[b] * wr;
                        re[b] = re[a] - xr; im[b] = im[a] - xi;
                        re[a] += xr; im[a] += xi;
                    }
            }
        }
    }

    class Resampler
    {
        readonly double step; double t; float pL, pR; float[] outBuf = new float[0];
        public Resampler(int inRate) { step = inRate / 48000.0; }
        public float[] Process(float[] st, int frames, out int outFrames)
        {
            if (Math.Abs(step - 1.0) < 1e-9) { outFrames = frames; return st; }
            int max = (int)(frames / step) + 8;
            if (outBuf.Length < max * 2) outBuf = new float[max * 2];
            int o = 0;
            for (int i = 0; i < frames; i++)
            {
                float cL = st[i * 2], cR = st[i * 2 + 1];
                while (t <= 1.0 && o < max)
                {
                    outBuf[o * 2] = pL + (cL - pL) * (float)t;
                    outBuf[o * 2 + 1] = pR + (cR - pR) * (float)t;
                    o++; t += step;
                }
                t -= 1.0; pL = cL; pR = cR;
            }
            outFrames = o;
            return outBuf;
        }
    }

    class AudioSource
    {
        public const int Rate = 48000;
        static readonly Guid IID_IAudioClient = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
        static readonly Guid IID_IAudioCaptureClient = new Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
        static readonly Guid FloatSub = new Guid("00000003-0000-0010-8000-00aa00389b71");

        [DllImport("Mmdevapi.dll", ExactSpelling = true)]
        static extern int ActivateAudioInterfaceAsync([MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath, [In] ref Guid riid, IntPtr activationParams,
            IActivateAudioInterfaceCompletionHandler completionHandler, out IActivateAudioInterfaceAsyncOperation activationOperation);

        public readonly bool Loopback;
        readonly string deviceId;
        readonly Func<float> volume;
        readonly Func<bool> muted;
        readonly object peakGate = new object();
        float peak;
        Thread thread;
        volatile bool running;
        public volatile string DeviceName = "";
        public string Label = "";
        public Func<int> Denoise;   // the mic's noise suppression, 0 to 100 (null: none)
        /// <summary>For desktop sources: which app(s) to record right now (null = the whole device). Checked every second.</summary>
        public Func<LoopTarget> Target;
        /// <summary>Records nothing while Target is null (the voice chat source).</summary>
        public bool TargetOnly;
        /// <summary>Self-test only: every packet, placement and read, as CSV lines.</summary>
        internal static volatile TextWriter Trace;
        /// <summary>How often recording one app went wrong, and when to try it again. What's recorded shares one; the
        /// visualizer has its own, so trouble there never changes what's recorded.</summary>
        public class PerApp { public int Failures; public DateTime RetryAt = DateTime.MinValue; }
        static readonly PerApp shared = new PerApp();
        public PerApp Tries = shared;
        /// <summary>Hears every packet as it comes in: left and right at 48,000 a second, and how many of them (the visualizer).</summary>
        public Action<float[], int> Heard;

        // Timeline: frame index i <-> (t0 + i/48000) seconds. Missing data is silence.
        readonly object gate = new object();
        public const int HoldSeconds = 20;   // how late the sound can be read before it's gone (8 wasn't enough when the encoder was busy)
        readonly float[] ring;
        long head, tail;
        long t0Ticks;

        public AudioSource(bool loopback, string deviceId, Func<float> volume, Func<bool> muted, int hold = HoldSeconds)
        {
            ring = new float[Rate * 2 * hold];
            Loopback = loopback;
            this.deviceId = deviceId ?? "";
            this.volume = volume;
            this.muted = muted;
        }

        int Cap { get { return ring.Length / 2; } }

        public void Start()
        {
            running = true;
            if (Label.Length == 0) Label = Loopback ? "Desktop" : "Mic";
            thread = new Thread(Run) { IsBackground = true, Name = Label + "Audio" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        public void Stop() { running = false; }

        public void Begin(long t0)
        {
            lock (gate) { t0Ticks = t0; head = tail = 0; }
        }

        /// <summary>Highest sample level since the last call (after volume, before mute).</summary>
        public float TakePeak()
        {
            lock (peakGate) { float p = peak; peak = 0; return p; }
        }

        internal void Append(float[] st, int frames, double startSec)
        {
            lock (gate)
            {
                float gn = muted() ? 0f : volume();
                if (t0Ticks == 0) return;
                long ideal = (long)Math.Round(startSec * Rate);
                long tol = Rate * 20 / 1000;
                int skip = 0;
                var tr = Trace;
                if (tr != null) tr.WriteLine(Label + ",app," + ideal + "," + tail + "," + head + "," + (ideal - tail));
                if (ideal > tail + tol)
                {
                    // the device was quiet (loopback sends nothing during silence) -> fill the gap with silence
                    if (ideal - tail > Cap) { head = tail = ideal; }
                    else
                    {
                        for (long i = tail; i < ideal; i++) { int p = (int)(i % Cap) * 2; ring[p] = 0; ring[p + 1] = 0; }
                        tail = ideal;
                    }
                }
                else if (ideal < tail - tol)
                {
                    // samples that arrive too late / clock drift -> drop the overlap
                    skip = (int)Math.Min(tail - ideal, frames);
                }
                for (int f = skip; f < frames; f++)
                {
                    int p = (int)(tail % Cap) * 2;
                    ring[p] = st[f * 2] * gn;
                    ring[p + 1] = st[f * 2 + 1] * gn;
                    tail++;
                }
                if (tail - head > Cap) head = tail - Cap;
            }
        }

        /// <summary>Copy frames [from, from+n) of the timeline into dst (stereo). Gaps are silence. Returns how many of
        /// them were already overwritten: read too late, after the reader fell more than the whole buffer behind.</summary>
        public int ReadAt(long from, int n, float[] dst)
        {
            lock (gate)
            {
                int lost = head > from ? (int)Math.Min(head - from, n) : 0;
                var tr = Trace;
                if (tr != null) tr.WriteLine(Label + ",read," + from + "," + n + "," + head + "," + tail + "," + (t0Ticks == 0 ? 0 : (Stopwatch.GetTimestamp() - t0Ticks) * Rate / Stopwatch.Frequency));
                for (int f = 0; f < n; f++)
                {
                    long i = from + f;
                    if (i >= head && i < tail)
                    {
                        int p = (int)(i % Cap) * 2;
                        dst[f * 2] = ring[p]; dst[f * 2 + 1] = ring[p + 1];
                    }
                    else { dst[f * 2] = 0; dst[f * 2 + 1] = 0; }
                }
                long end = from + n;
                if (head < end) head = end;
                if (tail < head) tail = head;
                return lost;
            }
        }

        void Run()
        {
            int failures = 0;
            while (running)
            {
                try { CaptureLoop(); failures = 0; }
                catch (Exception ex)
                {
                    if (failures++ < 3) Log.Write(Label + " audio: " + ex.Message);
                }
                // a normal return is a switch (new default device, the game opened or closed): reconnect at once
                if (running) Thread.Sleep(failures == 0 ? 50 : Math.Min(5000, 500 * (failures + 1)));
            }
        }

        static void Check(int hr, string what)
        {
            if (hr < 0) throw new Exception(what + " failed (0x" + hr.ToString("X8") + ")");
        }

        void CaptureLoop()
        {
            LoopTarget tgt = Target != null ? Target() : null;
            if (!running) return;
            if (tgt != null && tgt.Pid == LoopTarget.Split)
            {
                // AudioPipe records the programs one by one meanwhile
                DeviceName = tgt.Name;
                while (running) { Thread.Sleep(500); LoopTarget now = Target(); if (!LoopTarget.Same(now, tgt)) return; }
                return;
            }
            if (tgt != null && DateTime.UtcNow >= Tries.RetryAt)
            {
                try { CaptureProcess(tgt); Tries.Failures = 0; return; }
                catch (Exception ex)
                {
                    // two failures in a row: record the whole device (or nothing, for voice chat) for a minute, then try again
                    if (++Tries.Failures >= 2) { Tries.RetryAt = DateTime.UtcNow.AddSeconds(60); Tries.Failures = 0; Log.Write(Label + " audio: per-app capture failed (" + ex.Message + "), using the whole device for now"); }
                    throw;
                }
            }
            if (TargetOnly)
            {
                DeviceName = "";
                var idle = Stopwatch.StartNew();
                while (running && idle.ElapsedMilliseconds < 1500) Thread.Sleep(100);
                return;
            }
            CaptureDevice();
        }

        /// <summary>Records one app (and its child processes), or everything except one, through Windows' process loopback.</summary>
        void CaptureProcess(LoopTarget tgt)
        {
            IntPtr prm = Marshal.AllocHGlobal(12), pv = Marshal.AllocHGlobal(24), wf = IntPtr.Zero;
            IAudioClient client = null;
            IAudioCaptureClient cap = null;
            IActivateAudioInterfaceAsyncOperation op = null;
            var act = new AudioActivation();
            var evt = new AutoResetEvent(false);
            try
            {
                // AUDIOCLIENT_ACTIVATION_PARAMS { PROCESS_LOOPBACK, { TargetProcessId, INCLUDE / EXCLUDE target process tree } } in a VT_BLOB PROPVARIANT
                Marshal.WriteInt32(prm, 0, 1);
                Marshal.WriteInt32(prm, 4, tgt.Pid);
                Marshal.WriteInt32(prm, 8, tgt.Include ? 0 : 1);
                for (int i = 0; i < 24; i += 4) Marshal.WriteInt32(pv, i, 0);
                Marshal.WriteInt16(pv, 0, 65);
                Marshal.WriteInt32(pv, 8, 12);
                Marshal.WriteIntPtr(pv, 16, prm);
                Guid iid = IID_IAudioClient;
                Check(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", ref iid, pv, act, out op), "Per-app audio");
                if (!act.Done.WaitOne(5000)) throw new Exception("Per-app audio did not start");
                Check(act.Result, "Per-app audio");
                client = (IAudioClient)act.Client;

                // the app's sound arrives as 48 kHz stereo 16-bit (Windows converts it)
                wf = Marshal.AllocCoTaskMem(20);
                Marshal.WriteInt16(wf, 0, 1); Marshal.WriteInt16(wf, 2, 2); Marshal.WriteInt32(wf, 4, 48000); Marshal.WriteInt32(wf, 8, 192000);
                Marshal.WriteInt16(wf, 12, 4); Marshal.WriteInt16(wf, 14, 16); Marshal.WriteInt16(wf, 16, 0);
                const int flags = 0x00020000 /*LOOPBACK*/ | 0x00040000 /*EVENTCALLBACK*/ | unchecked((int)0x80000000) /*AUTOCONVERTPCM*/ | 0x08000000 /*SRC_DEFAULT_QUALITY*/;
                Check(client.Initialize(0, flags, 2000000, 0, wf, IntPtr.Zero), "Per-app audio Initialize");
                Check(client.SetEventHandle(evt.SafeWaitHandle.DangerousGetHandle()), "SetEventHandle");
                Guid iidc = IID_IAudioCaptureClient; object oc;
                Check(client.GetService(ref iidc, out oc), "GetService");
                cap = (IAudioCaptureClient)oc;
                Check(client.Start(), "Start");
                DeviceName = tgt.Name;
                Log.Write(Label + " audio: recording " + tgt.Name + " (process " + tgt.Pid + ")");
                Pump(cap, 2, 48000, 16, false, evt, null, tgt);
                client.Stop();
            }
            finally
            {
                if (cap != null) Marshal.ReleaseComObject(cap);
                if (client != null) Marshal.ReleaseComObject(client);
                if (op != null) Marshal.ReleaseComObject(op);
                if (wf != IntPtr.Zero) Marshal.FreeCoTaskMem(wf);
                Marshal.FreeHGlobal(prm);
                Marshal.FreeHGlobal(pv);
                evt.Close();
            }
        }

        void CaptureDevice()
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            IMMDevice dev = null;
            IAudioClient client = null;
            IAudioCaptureClient cap = null;
            IntPtr fmt = IntPtr.Zero;
            EDataFlow flow = Loopback ? EDataFlow.eRender : EDataFlow.eCapture;
            bool followDefault = deviceId.Length == 0;
            string use = followDefault ? "" : AudioDevices.Using(!Loopback, deviceId);
            bool instead = !followDefault && use != deviceId;
            try
            {
                if (!followDefault && (use.Length == 0 || en.GetDevice(use, out dev) != 0)) dev = null;
                if (dev == null) { Check(en.GetDefaultAudioEndpoint(flow, ERole.eConsole, out dev), "Find audio device"); followDefault = true; }
                string activeId; dev.GetId(out activeId);
                DeviceName = AudioDevices.FriendlyName(dev);

                object o; Guid iid = IID_IAudioClient;
                Check(dev.Activate(ref iid, 23, IntPtr.Zero, out o), "Activate");
                client = (IAudioClient)o;
                Check(client.GetMixFormat(out fmt), "GetMixFormat");
                int tag = (ushort)Marshal.ReadInt16(fmt, 0);
                int ch = Marshal.ReadInt16(fmt, 2);
                int rate = Marshal.ReadInt32(fmt, 4);
                int bits = Marshal.ReadInt16(fmt, 14);
                bool isFloat = tag == 3;
                if (tag == 0xFFFE)
                {
                    byte[] g = new byte[16];
                    Marshal.Copy(new IntPtr(fmt.ToInt64() + 24), g, 0, 16);
                    isFloat = new Guid(g) == FloatSub;
                }
                Check(client.Initialize(0, Loopback ? 0x00020000 : 0, 10000000, 0, fmt, IntPtr.Zero), "Initialize");
                Guid iidc = IID_IAudioCaptureClient; object oc;
                Check(client.GetService(ref iidc, out oc), "GetService");
                cap = (IAudioCaptureClient)oc;
                Check(client.Start(), "Start");
                if (instead) Log.Write(Label + " audio: the one you picked isn't connected, recording " + DeviceName);
                var defaultCheck = Stopwatch.StartNew();
                Func<bool> switched = () =>
                {
                    if ((!followDefault && !instead) || defaultCheck.ElapsedMilliseconds <= 2000) return false;
                    defaultCheck.Restart();
                    if (instead)
                    {
                        string now = AudioDevices.Using(!Loopback, deviceId);     // back again?
                        if (now.Length == 0 || now == activeId) return false;
                        Log.Write(Label + " audio: switching to " + AudioDevices.NameOf(now));
                        return true;
                    }
                    IMMDevice d2;
                    if (en.GetDefaultAudioEndpoint(flow, ERole.eConsole, out d2) != 0) return false;
                    string id2; d2.GetId(out id2);
                    Marshal.ReleaseComObject(d2);
                    if (id2 == activeId) return false;
                    Log.Write("Default audio device changed, switching");
                    return true;
                };
                Pump(cap, ch, rate, bits, isFloat, null, switched, null);
                client.Stop();
            }
            finally
            {
                if (fmt != IntPtr.Zero) Marshal.FreeCoTaskMem(fmt);
                if (cap != null) Marshal.ReleaseComObject(cap);
                if (client != null) Marshal.ReleaseComObject(client);
                if (dev != null) Marshal.ReleaseComObject(dev);
                Marshal.ReleaseComObject(en);
            }
        }

        /// <summary>Reads packets until stopped, the device changes, or what to record changes.</summary>
        void Pump(IAudioCaptureClient cap, int ch, int rate, int bits, bool isFloat, WaitHandle evt, Func<bool> switched, LoopTarget tgt)
        {
                var rs = new Resampler(rate);
                var clean = Denoise != null ? new Denoiser() : null;
                float[] raw = new float[0];
                float[] st = new float[0];
                short[] s16 = new short[0];
                int[] s32 = new int[0];
                byte[] b24 = new byte[0];
                var targetCheck = Stopwatch.StartNew();
                double freq = Stopwatch.Frequency;

                while (running)
                {
                    if (evt != null) evt.WaitOne(50); else Thread.Sleep(5);
                    uint packet;
                    int hr = cap.GetNextPacketSize(out packet);
                    if (hr < 0) throw new Exception("Device lost (0x" + hr.ToString("X8") + ")");
                    while (packet > 0 && running)
                    {
                        IntPtr data; uint frames, flags; ulong devPos, qpcPos;
                        hr = cap.GetBuffer(out data, out frames, out flags, out devPos, out qpcPos);
                        if (hr < 0) throw new Exception("GetBuffer (0x" + hr.ToString("X8") + ")");
                        int n = (int)frames;
                        if (n > 0)
                        {
                            long nowTicks = Stopwatch.GetTimestamp();
                            if (st.Length < n * 2) st = new float[n * 2];
                            bool silent = (flags & 2) != 0 || data == IntPtr.Zero;
                            if (silent) Array.Clear(st, 0, n * 2);
                            else
                            {
                                int total = n * ch;
                                if (raw.Length < total) raw = new float[total];
                                if (isFloat && bits == 32) Marshal.Copy(data, raw, 0, total);
                                else if (bits == 16)
                                {
                                    if (s16.Length < total) s16 = new short[total];
                                    Marshal.Copy(data, s16, 0, total);
                                    for (int i = 0; i < total; i++) raw[i] = s16[i] / 32768f;
                                }
                                else if (bits == 32)
                                {
                                    if (s32.Length < total) s32 = new int[total];
                                    Marshal.Copy(data, s32, 0, total);
                                    for (int i = 0; i < total; i++) raw[i] = s32[i] / 2147483648f;
                                }
                                else if (bits == 24)
                                {
                                    if (b24.Length < total * 3) b24 = new byte[total * 3];
                                    Marshal.Copy(data, b24, 0, total * 3);
                                    for (int i = 0; i < total; i++) raw[i] = ((b24[i * 3] << 8 | b24[i * 3 + 1] << 16 | b24[i * 3 + 2] << 24) >> 8) / 8388608f;
                                }
                                else Array.Clear(raw, 0, total);
                                Downmix(raw, n, ch, st);
                            }
                            int outFrames;
                            float[] res = rs.Process(st, n, out outFrames);
                            if (clean != null) { clean.Strength = Denoise(); clean.Process(res, outFrames); }
                            var heard = Heard;
                            if (heard != null) heard(res, outFrames);
                            float vol = volume(), pk = 0;
                            for (int i = 0; i < outFrames * 2; i++) { float a = Math.Abs(res[i]); if (a > pk) pk = a; }
                            pk *= vol;
                            lock (peakGate) { if (pk > peak) peak = pk; }

                            long t0;
                            lock (gate) t0 = t0Ticks;
                            if (t0 != 0)
                            {
                                double nowSec = (nowTicks - t0) / freq;
                                double startSec = nowSec - n / (double)rate;
                                double q = double.NaN;
                                if (qpcPos != 0)
                                {
                                    q = qpcPos / 1e7 - t0 / freq;   // QPC position is reported in 100 ns units
                                    if (Math.Abs(q - startSec) < 0.5) startSec = q;
                                }
                                var tr = Trace;
                                if (tr != null) tr.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0},pkt,{1:0.00000},{2:0.00000},{3},{4},{5},{6}", Label, nowSec, q, n, outFrames, flags, devPos));
                                Append(res, outFrames, clean != null ? startSec - Denoiser.Latency / (double)Rate : startSec);   // it comes out a moment late
                            }
                        }
                        cap.ReleaseBuffer(frames);
                        hr = cap.GetNextPacketSize(out packet);
                        if (hr < 0) throw new Exception("Device lost (0x" + hr.ToString("X8") + ")");
                    }
                    if (switched != null && switched()) break;
                    if (Target != null && targetCheck.ElapsedMilliseconds > 1000)
                    {
                        targetCheck.Restart();
                        LoopTarget now = Target();
                        // the game opened or closed, voice chat started or quit: reconnect to the right source
                        if (!LoopTarget.Same(now, tgt) && (now == null || DateTime.UtcNow >= Tries.RetryAt)) break;
                    }
                }
        }

        static void Downmix(float[] raw, int n, int ch, float[] st)
        {
            if (ch == 1) { for (int i = 0; i < n; i++) { st[i * 2] = raw[i]; st[i * 2 + 1] = raw[i]; } return; }
            if (ch == 2) { Array.Copy(raw, st, n * 2); return; }
            // 5.1 / 7.1: FL FR FC LFE BL BR (SL SR)
            const float k = 0.7071f;
            float norm = 1f / (1f + k + (ch >= 6 ? k : 0) + (ch >= 8 ? k : 0));
            for (int i = 0; i < n; i++)
            {
                int b = i * ch;
                float l = raw[b], r = raw[b + 1], c = ch > 2 ? raw[b + 2] : 0;
                l += k * c; r += k * c;
                if (ch >= 6) { l += k * raw[b + 4]; r += k * raw[b + 5]; }
                if (ch >= 8) { l += k * raw[b + 6]; r += k * raw[b + 7]; }
                st[i * 2] = l * norm; st[i * 2 + 1] = r * norm;
            }
        }
    }

    // ---------------------------------------------------------------- desktop + mic -> 4ch float pipe for ffmpeg
    class AudioPipe : IDisposable
    {
        const int Rate = 48000;
        static int counter;
        public readonly string PipeName;
        readonly AudioSource desk, mic, voice;
        readonly AudioSource[] apps;               // each on its own pair of channels, after voice chat
        readonly AudioRouting route;
        readonly Func<float> deskVolume; readonly Func<bool> deskMuted;
        readonly Dictionary<int, AudioSource> others = new Dictionary<int, AudioSource>();   // LoopTarget.Split: every other program, added up
        readonly Dictionary<int, DateTime> othersSeen = new Dictionary<int, DateTime>();
        internal Func<IEnumerable<int>> Playing = SoundSessions.Pids;   // the self-test swaps it
        int othersBusy;
        readonly bool voiceTrack;
        readonly NamedPipeServerStream pipe;
        readonly double offsetSec;
        Thread thread;
        volatile bool running;

        public AudioPipe(AppSettings s, AudioRouting route)
        {
            PipeName = "Sovereign_audio_" + Process.GetCurrentProcess().Id + "_" + Interlocked.Increment(ref counter);
            if (s.DesktopAudio) desk = new AudioSource(true, s.DesktopDevice, () => s.DesktopVolume / 100f, () => s.DesktopMuted) { Label = "Desktop", Target = route.Desktop };
            if (s.MicAudio) mic = new AudioSource(false, s.MicDevice, () => s.MicVolume / 100f, () => s.MicMuted) { Label = "Mic", Denoise = s.MicNoiseSuppression > 0 ? new Func<int>(() => s.MicNoiseSuppression) : null };
            // voice chat follows the desktop volume and mute
            if (route.VoiceSource) voice = new AudioSource(true, "", () => s.DesktopVolume / 100f, () => s.DesktopMuted) { Label = "Voice", Target = route.Voice, TargetOnly = true };
            this.route = route;
            deskVolume = () => s.DesktopVolume / 100f; deskMuted = () => s.DesktopMuted;
            apps = route.Apps.Select(x => new AudioSource(true, "", deskVolume, deskMuted) { Label = x.Name, Target = () => route.App(x.Exe), TargetOnly = true }).ToArray();
            voiceTrack = route.VoiceTrack;
            offsetSec = s.AudioOffsetMs / 1000.0;
            pipe = new NamedPipeServerStream(PipeName, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 1 << 20);
        }

        /// <summary>4: desktop + mic. Then a pair for voice chat when it has its own track, and one for each app that does.</summary>
        public int Channels { get { return 4 + (voiceTrack ? 2 : 0) + 2 * apps.Length; } }
        /// <summary>What ffmpeg calls that many channels.</summary>
        public static string Layout(int channels) { return channels == 4 ? "quad" : channels == 6 ? "5.1" : channels + "c"; }

        /// <summary>Once a second, while more than one app stays out of "everything": which programs have sound open now?</summary>
        void FollowOthers(long t0)
        {
            try
            {
                var d = route.Desktop();
                bool split = d != null && d.Pid == LoopTarget.Split;
                var want = split ? SoundSessions.Others(ProcTree.Now, Playing(), route.LeaveOut()) : new List<int>();
                var now = DateTime.UtcNow;
                lock (others)
                {
                    foreach (int pid in want)
                    {
                        othersSeen[pid] = now;
                        if (others.ContainsKey(pid) || others.Count >= 24 || !running) continue;
                        int p = pid;
                        var a = new AudioSource(true, "", deskVolume, deskMuted) { Label = "Program " + ProcTree.Now.Exe(pid), Target = () => new LoopTarget { Pid = p, Include = true, Name = "one program" }, TargetOnly = true };
                        a.Begin(t0); a.Start();
                        others[pid] = a;
                    }
                    foreach (int pid in others.Keys.ToList())
                        if (!split || (now - othersSeen[pid]).TotalSeconds > 5 || route.LeaveOut().Contains(pid)) { others[pid].Stop(); others.Remove(pid); othersSeen.Remove(pid); }
                }
            }
            catch (Exception ex) { Log.Write("Sound of other programs: " + ex.Message); }
            finally { Interlocked.Exchange(ref othersBusy, 0); }
        }
        public string FfmpegPath { get { return @"\\.\pipe\" + PipeName; } }
        /// <summary>Stopwatch time of sample 0 (0 until ffmpeg connects).</summary>
        public long StartTicks { get; private set; }
        /// <summary>When the sound began (UTC ticks), once it has. The video's clock starts at the same moment.</summary>
        public readonly long[] Begun = new long[1];
        public string DesktopName { get { return desk == null ? "" : desk.DeviceName; } }
        public string MicName { get { return mic == null ? "" : mic.DeviceName; } }
        public float TakeDesktopPeak()
        {
            if (desk == null) return -1f;
            float p = desk.TakePeak();
            lock (others) foreach (var o in others.Values) p = Math.Max(p, o.TakePeak());
            return p;
        }
        public float TakeAppPeak(int i) { return i < 0 || i >= apps.Length ? -1f : apps[i].TakePeak(); }
        public float TakeMicPeak() { return mic == null ? -1f : mic.TakePeak(); }

        public void Start()
        {
            if (desk != null) desk.Start();
            if (mic != null) mic.Start();
            if (voice != null) voice.Start();
            foreach (var a in apps) a.Start();
            running = true;
            thread = new Thread(Run) { IsBackground = true, Name = "AudioPipe" };
            thread.Start();
        }

        void Run()
        {
            try
            {
                IAsyncResult ar = pipe.BeginWaitForConnection(null, null);
                while (!ar.AsyncWaitHandle.WaitOne(200)) { if (!running) return; }
                pipe.EndWaitForConnection(ar);

                // Audio sample 0 == the moment ffmpeg connected (shifted by the user's sync offset)
                long t0 = Stopwatch.GetTimestamp() - (long)(offsetSec * Stopwatch.Frequency);
                StartTicks = t0;
                Interlocked.Exchange(ref Begun[0], DateTime.UtcNow.Ticks);
                if (desk != null) desk.Begin(t0);
                if (mic != null) mic.Begin(t0);
                if (voice != null) voice.Begin(t0);
                foreach (var a in apps) a.Begin(t0);
                int latency = Rate / 10; // keep 100 ms in hand so late packets still land in the right place
                long written = 0, lostFrames = 0;
                DateTime nextLossLog = DateTime.MinValue;
                int ch = Channels;
                float[] d = new float[Rate * 2], m = new float[Rate * 2], v = new float[Rate * 2], x = new float[Rate * 2], inter = new float[Rate * ch];
                int appsAt = voiceTrack ? 6 : 4;
                var look = new Stopwatch();
                byte[] bytes = new byte[Rate * ch * 4];
                while (running)
                {
                    Thread.Sleep(10);
                    if (apps.Length > 0 && (!look.IsRunning || look.ElapsedMilliseconds >= 1000) && Interlocked.CompareExchange(ref othersBusy, 1, 0) == 0) { look.Restart(); ThreadPool.QueueUserWorkItem(_ => FollowOthers(t0)); }
                    double now = (Stopwatch.GetTimestamp() - t0) / (double)Stopwatch.Frequency;
                    long target = (long)(now * Rate) - latency;
                    if (target <= written) continue;
                    int n = (int)Math.Min(target - written, Rate);
                    int lost = 0;
                    if (desk != null) lost = Math.Max(lost, desk.ReadAt(written, n, d)); else Array.Clear(d, 0, n * 2);
                    if (mic != null) lost = Math.Max(lost, mic.ReadAt(written, n, m)); else Array.Clear(m, 0, n * 2);
                    if (voice != null) lost = Math.Max(lost, voice.ReadAt(written, n, v)); else Array.Clear(v, 0, n * 2);
                    if (lost > 0)
                    {
                        // ffmpeg took the sound so late that the oldest of it was already overwritten: say so (now and then)
                        lostFrames += lost;
                        if (DateTime.UtcNow >= nextLossLog)
                        {
                            Log.Write("Audio: " + (lostFrames * 1000L / Rate) + " ms of sound lost, ffmpeg read it " + ((target - written) / Rate) + " s late");
                            lostFrames = 0;
                            nextLossLog = DateTime.UtcNow.AddSeconds(30);
                        }
                    }
                    lock (others)
                        foreach (var o in others.Values) { lost = Math.Max(lost, o.ReadAt(written, n, x)); for (int i = 0; i < n * 2; i++) d[i] += x[i]; }
                    for (int k = 0; k < apps.Length; k++)
                    {
                        lost = Math.Max(lost, apps[k].ReadAt(written, n, x));
                        for (int i = 0, b = appsAt + 2 * k; i < n; i++, b += ch) { inter[b] = x[i * 2]; inter[b + 1] = x[i * 2 + 1]; }
                    }
                    // voice chat "in the clip": mixed into the game and desktop sound
                    if (voice != null && !voiceTrack) for (int i = 0; i < n * 2; i++) d[i] += v[i];
                    for (int i = 0; i < n; i++)
                    {
                        int b = i * ch;
                        inter[b] = d[i * 2]; inter[b + 1] = d[i * 2 + 1];
                        inter[b + 2] = m[i * 2]; inter[b + 3] = m[i * 2 + 1];
                        if (voiceTrack) { inter[b + 4] = v[i * 2]; inter[b + 5] = v[i * 2 + 1]; }
                    }
                    Buffer.BlockCopy(inter, 0, bytes, 0, n * ch * 4);
                    // in small pieces, whole samples each: after a hold-up there's up to a second waiting (over 1 MB), and
                    // Windows can refuse one that big when it's short of memory for pipes
                    int all = n * ch * 4, piece = 16384 / (ch * 4) * (ch * 4);
                    for (int at = 0; at < all; at += piece)
                    {
                        if (TestWrite != null) TestWrite(written + at / (ch * 4));
                        pipe.Write(bytes, at, Math.Min(piece, all - at));
                    }
                    written += n;
                }
            }
            catch (Exception ex)
            {
                if (!running) return;
                Log.Write("Audio pipe closed: " + ex.Message.Trim());
                if (Gone(ex)) return;   // ffmpeg ended, so there's nobody to write to
                // Windows refused the write. It isn't tried again: part of it may have arrived, and the rest would land in the
                // wrong channels. Closing the pipe ends ffmpeg cleanly with everything up to here, and the engine starts a new
                // one at once. Left open, ffmpeg would wait for sound until the watchdog stopped it many seconds later.
                Interlocked.Exchange(ref failedTicks, DateTime.UtcNow.Ticks);
                try { pipe.Dispose(); } catch { }
            }
        }

        long failedTicks;
        /// <summary>When writing the sound failed with ffmpeg still running (UTC), or null.</summary>
        public DateTime? Failed { get { long t = Interlocked.Read(ref failedTicks); return t == 0 ? (DateTime?)null : new DateTime(t, DateTimeKind.Utc); } }
        internal static Action<long> TestWrite;   // the self-test makes a write fail with it
        /// <summary>The other end is closed (ERROR_BROKEN_PIPE, ERROR_NO_DATA, ERROR_PIPE_NOT_CONNECTED).</summary>
        bool Gone(Exception ex)
        {
            int code = System.Runtime.InteropServices.Marshal.GetHRForException(ex) & 0xFFFF;
            if (code == 109 || code == 232 || code == 233) return true;
            try { return !pipe.IsConnected; } catch { return true; }
        }

        public void Dispose()
        {
            running = false;
            try { pipe.Dispose(); } catch { }
            if (desk != null) desk.Stop();
            if (mic != null) mic.Stop();
            if (voice != null) voice.Stop();
            foreach (var a in apps) a.Stop();
            lock (others) { foreach (var o in others.Values) o.Stop(); others.Clear(); }
        }
    }
}
