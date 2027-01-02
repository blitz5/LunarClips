using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Sovereign
{
    // A set file as the Mic sets page edits it: plain text, one filter on each line, in the format Equalizer APO reads.
    // Lines this page doesn't know stay exactly as they are.

    /// <summary>One open set file: its lines, and every step back.</summary>
    class ApoFile
    {
        public string At;                                 // its full path, or null while it has never been saved
        public string Title = "";
        public List<string> Lines = new List<string>();
        public bool Changed;
        byte[] seen;                                      // what was on the disk when it was last read or written
        readonly List<string[]> back = new List<string[]>(), again = new List<string[]>();
        string[] kept;                                    // the lines as of the last step

        public ApoFile() { kept = new string[0]; }

        /// <summary>Text to lines. Each line is read as UTF-8, or as Windows' own letters if it isn't.</summary>
        internal static List<string> Split(byte[] raw)
        {
            var l = new List<string>();
            int from = 0;
            if (raw.Length > 2 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) from = 3;
            var strict = new UTF8Encoding(false, true);
            for (int i = from; i <= raw.Length; i++)
            {
                if (i < raw.Length && raw[i] != 10) continue;
                int end = i;
                while (end > from && raw[end - 1] == 13) end--;
                string s;
                try { s = strict.GetString(raw, from, end - from); }
                catch (ArgumentException) { s = Encoding.Default.GetString(raw, from, end - from); }
                l.Add(s);
                from = i + 1;
            }
            return l;
        }

        internal static byte[] Join(IEnumerable<string> lines) { return new UTF8Encoding(false).GetBytes(string.Join("\r\n", lines)); }

        static byte[] ReadShared(string path)
        {
            for (int tries = 0; ; tries++)
            {
                try
                {
                    using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        var b = new byte[f.Length];
                        int at = 0, n;
                        while (at < b.Length && (n = f.Read(b, at, b.Length - at)) > 0) at += n;
                        return b;
                    }
                }
                catch (IOException ex)
                {
                    if (tries >= 5 || ex is FileNotFoundException || ex is DirectoryNotFoundException) throw;
                    Thread.Sleep(20);                     // the engine is reading it right now
                }
            }
        }

        public static ApoFile Open(string path)
        {
            var f = new ApoFile { At = path, Title = Path.GetFileName(path) };
            f.Read();
            return f;
        }

        void Read()
        {
            seen = ReadShared(At);
            Lines = Split(seen);
            kept = Lines.ToArray();
            Changed = false;
        }

        /// <summary>Someone else changed it on the disk since (another editor, or a set switched on in Sovereign).</summary>
        public bool ChangedOutside()
        {
            if (At == null || seen == null) return false;
            try
            {
                var i = new FileInfo(At);
                return i.Exists && (i.Length != seen.Length || !ReadShared(At).SequenceEqual(seen));
            }
            catch { return false; }
        }

        /// <summary>Takes over what's on the disk now. Ctrl+Z brings back what was here.</summary>
        public void TakeOver()
        {
            var was = Lines.ToArray();
            Read();
            if (!was.SequenceEqual(Lines)) { back.Add(was); again.Clear(); }
        }

        /// <summary>Writes it. Returns what went wrong, or null.</summary>
        public string Save()
        {
            try
            {
                byte[] now = Join(Lines);
                for (int tries = 0; ; tries++)
                {
                    try
                    {
                        using (var f = new FileStream(At, FileMode.Create, FileAccess.Write, FileShare.Read)) f.Write(now, 0, now.Length);
                        break;
                    }
                    catch (IOException) { if (tries >= 25) throw; Thread.Sleep(20); }
                }
                seen = now;
                Changed = false;
                return null;
            }
            catch (UnauthorizedAccessException) { return "Windows doesn't let Sovereign write there"; }
            catch (Exception ex) { Log.Write("Set file not saved: " + ex.Message); return ex.Message; }
        }

        public string SaveAs(string path)
        {
            string was = At, title = Title;
            At = path; Title = Path.GetFileName(path);
            string wrong = Save();
            if (wrong != null) { At = was; Title = title; }
            return wrong;
        }

        // ------------------------------------------------------------ steps back
        /// <summary>Call after a change. Turning a dial is one step, not a hundred ("same" = the same thing as last time).</summary>
        public void Step(object same)
        {
            var now = Lines.ToArray();
            if (now.SequenceEqual(kept)) return;
            bool goesOn = same != null && ReferenceEquals(same, lastWhat) && back.Count > 0 && (DateTime.UtcNow - lastAt).TotalSeconds < 2;
            if (!goesOn) { back.Add(kept); if (back.Count > 200) back.RemoveAt(0); }
            lastWhat = same; lastAt = DateTime.UtcNow;
            again.Clear();
            kept = now;
            Changed = true;
        }
        object lastWhat; DateTime lastAt;

        public bool CanUndo { get { return back.Count > 0; } }
        public bool CanRedo { get { return again.Count > 0; } }
        public void Undo() { Swap(back, again); }
        public void Redo() { Swap(again, back); }
        void Swap(List<string[]> from, List<string[]> to)
        {
            if (from.Count == 0) return;
            to.Add(Lines.ToArray());
            kept = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
            Lines = kept.ToList();
            lastWhat = null;
            Changed = true;
        }
    }

    /// <summary>One line, taken apart: "# " in front of a command it knows means switched off.</summary>
    class ApoLine
    {
        public bool On = true;
        public string Command = "", Value = "";          // "" = not a command
        public static ApoLine Of(string line)
        {
            var l = new ApoLine();
            int at = line.IndexOf(':');
            if (at < 0) return l;
            string key = line.Substring(0, at).Trim();
            if (key.StartsWith("#")) { l.On = false; key = key.Substring(1).Trim(); }
            l.Command = key;
            l.Value = line.Substring(at + 1);
            return l;
        }
        public static string Text(bool on, string command, string value) { return (on ? "" : "# ") + command + ": " + value; }

        // ---- numbers the way they're written in these files
        public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>A number as the editor writes it: up to 6 digits that count, no zeros at the end.</summary>
        public static string Num(double v)
        {
            if (v == 0 || double.IsNaN(v) || double.IsInfinity(v)) return "0";
            double a = Math.Abs(v);
            if (a >= 1e6 || a < 1e-4) return v.ToString("0.#####e+00", Inv);
            int whole = (int)Math.Floor(Math.Log10(a)) + 1;
            return Math.Round(v, Math.Max(0, Math.Min(15, 6 - whole))).ToString("0.##########", Inv);
        }

        static readonly Regex Front = new Regex(@"^\s*[-+]?(\d+\.?\d*|\.\d+)([eE][-+]?\d+)?");
        /// <summary>The number a text starts with. False if it doesn't start with one.</summary>
        public static bool Number(string s, out double v)
        {
            var m = Front.Match(s ?? "");
            v = 0;
            return m.Success && double.TryParse(m.Value.Trim(), NumberStyles.Float, Inv, out v);
        }
        public static double Number(string s) { double v; Number(s, out v); return v; }

        /// <summary>Preamp: the decibels, or null.</summary>
        public static double? Preamp(string value) { double v; return Number(value.Replace(',', '.'), out v) ? v : (double?)null; }

        /// <summary>Delay: how long, and whether that's in samples instead of ms. Null if it isn't one.</summary>
        public static double? Delay(string value, out bool samples)
        {
            samples = false;
            var m = Regex.Match(value.Replace(',', '.'), @"^\s*([-+0-9.eE]+)\s*(\S+)");
            double v;
            if (!m.Success || !Number(m.Groups[1].Value, out v) || v < 0) return null;
            string unit = m.Groups[2].Value.ToLowerInvariant();
            samples = unit == "samples";
            return samples || unit == "ms" ? v : (double?)null;
        }

        /// <summary>Words apart, "like this" as one, with "" for a quote inside.</summary>
        public static List<string> Words(string s)
        {
            var l = new List<string>();
            var w = new StringBuilder();
            bool quoted = false, any = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"')
                {
                    if (quoted && i + 1 < s.Length && s[i + 1] == '"') { w.Append('"'); i++; }
                    else { quoted = !quoted; any = true; }
                }
                else if ((c == ' ' || c == '\t') && !quoted) { if (w.Length > 0 || any) l.Add(w.ToString()); w.Clear(); any = false; }
                else w.Append(c);
            }
            if (w.Length > 0 || any) l.Add(w.ToString());
            return l;
        }
        public static string Quoted(string s) { return s.IndexOf(' ') >= 0 || s.IndexOf('"') >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s; }

        public static readonly string[] Bands15 = "25 40 63 100 160 250 400 630 1000 1600 2500 4000 6300 10000 16000".Split(' ');
        public static readonly string[] Bands31 = "20 25 31.5 40 50 63 80 100 125 160 200 250 315 400 500 630 800 1000 1250 1600 2000 2500 3150 4000 5000 6300 8000 10000 12500 16000 20000".Split(' ');
    }

    /// <summary>VSTPlugin: which file, and how it's set: a block of its own data, or its knobs by name.</summary>
    class ApoPlugin
    {
        public string Library = "", Chunk = "";
        public List<KeyValuePair<string, double>> Knobs = new List<KeyValuePair<string, double>>();

        public static ApoPlugin Of(string value)
        {
            var p = new ApoPlugin();
            var w = ApoLine.Words(value.Trim());
            for (int i = 0; i + 1 < w.Count; i += 2)
                if (w[i] == "Library") p.Library = w[i + 1];
                else if (w[i] == "ChunkData") p.Chunk = w[i + 1];
                else p.Knobs.Add(new KeyValuePair<string, double>(w[i], ApoLine.Number(w[i + 1].Replace(',', '.'))));
            return p;
        }

        public override string ToString()
        {
            string s = "Library " + ApoLine.Quoted(Library);
            if (Chunk != "") return s + " ChunkData \"" + Chunk + "\"";
            foreach (var k in Knobs) s += " " + ApoLine.Quoted(k.Key) + " " + ApoLine.Num(k.Value);
            return s;
        }

        /// <summary>Where the file is: a name on its own is in the plugins folder.</summary>
        public static string FullPath(string library, string plugins)
        {
            if (library == "") return "";
            try { return Path.GetFullPath(Path.IsPathRooted(library) ? library : Path.Combine(plugins ?? "", library)); }
            catch { return library; }
        }

        /// <summary>The short name for a file in the plugins folder or the folder next to it, else the whole path.</summary>
        public static string Short(string path, string plugins)
        {
            try
            {
                string home = Path.GetFullPath(plugins).TrimEnd('\\'), up = Path.GetDirectoryName(home);
                path = Path.GetFullPath(path);
                if (path.StartsWith(home + "\\", StringComparison.OrdinalIgnoreCase)) return path.Substring(home.Length + 1);
                if (up != null && path.StartsWith(up.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return "..\\" + path.Substring(up.TrimEnd('\\').Length + 1);
            }
            catch { }
            return path;
        }
    }

    enum ApoShape { Peaking, LowPass, HighPass, BandPass, LowShelf, HighShelf, Notch, AllPass }

    /// <summary>Filter: one band of an equalizer, the way the line says it.</summary>
    class ApoBand
    {
        public ApoShape Shape;
        public double Freq = 100, Gain, Width = 10;      // Width is Q, or octaves, or a slope of 12 dB = 1
        public bool IsWidth;                              // octaves (peaking) or slope (shelves) instead of Q
        public bool Corner;                               // a shelf's frequency is where it starts, not its middle

        const string N = @"\s*([-+0-9.eE]+)";
        static readonly Regex Kind = new Regex(@"^\s*ON\s+([A-Za-z]+)"), Hz = new Regex(@"\s+Fc\s*([-+0-9.eE\u00A0]+)\s*H\s*z"), Db = new Regex(@"\s+Gain" + N + @"\s*dB"),
            Q = new Regex(@"\s+Q" + N), Octaves = new Regex(@"\s+BW\s+Oct" + N), Slope = new Regex("^" + N + @"\s*dB");
        static readonly Dictionary<string, ApoShape> Names = new Dictionary<string, ApoShape>
        {
            { "PK", ApoShape.Peaking }, { "PEQ", ApoShape.Peaking }, { "Modal", ApoShape.Peaking }, { "LP", ApoShape.LowPass }, { "LPQ", ApoShape.LowPass }, { "HP", ApoShape.HighPass }, { "HPQ", ApoShape.HighPass },
            { "BP", ApoShape.BandPass }, { "LS", ApoShape.LowShelf }, { "LSC", ApoShape.LowShelf }, { "HS", ApoShape.HighShelf }, { "HSC", ApoShape.HighShelf }, { "NO", ApoShape.Notch }, { "AP", ApoShape.AllPass }
        };
        public const double Root = 0.70710678118654757;

        public bool Shelf { get { return Shape == ApoShape.LowShelf || Shape == ApoShape.HighShelf; } }
        public bool HasGain { get { return Shelf || Shape == ApoShape.Peaking; } }
        public bool Pass { get { return Shape == ApoShape.LowPass || Shape == ApoShape.HighPass || Shape == ApoShape.BandPass; } }

        /// <summary>Reads what comes after "Filter:". Null when it isn't a band (None, IIR, something missing).</summary>
        public static ApoBand Of(string command, string value)
        {
            if (!command.StartsWith("Filter", StringComparison.Ordinal)) return null;
            string s = value.Replace(',', '.');
            var kind = Kind.Match(s);
            ApoShape shape;
            if (!kind.Success || !Names.TryGetValue(kind.Groups[1].Value, out shape)) return null;
            s = s.Substring(kind.Index + kind.Length);
            var b = new ApoBand { Shape = shape, Width = 0 };

            var m = Hz.Match(s);
            if (!m.Success) return null;
            string hz = m.Groups[1].Value.Replace("\u00A0", "");
            if (!ApoLine.Number(hz, out b.Freq)) b.Freq = -1;
            else if (hz.Length >= 5 && hz.IndexOfAny(new[] { 'e', 'E' }) < 0 && hz[hz.Length - 4] == '.') b.Freq *= 1000;     // "2.000 Hz" from Room EQ Wizard is two thousand

            m = Db.Match(s);
            if (b.HasGain) { if (!m.Success) return null; b.Gain = ApoLine.Number(m.Groups[1].Value); }
            m = Q.Match(s);
            if (m.Success) b.Width = ApoLine.Number(m.Groups[1].Value);
            m = Octaves.Match(s);
            if (m.Success && !b.Shelf) { b.Width = ApoLine.Number(m.Groups[1].Value); b.IsWidth = true; }
            m = Slope.Match(s);
            if (m.Success && b.Shelf) { b.Width = ApoLine.Number(m.Groups[1].Value); b.IsWidth = true; }

            if (b.Width == 0)
            {
                if (shape == ApoShape.Peaking || shape == ApoShape.AllPass) return null;
                b.Width = b.Pass ? Root : b.Shelf ? 0.9 : 30;
                b.IsWidth = b.Shelf;
            }
            else if (b.Shelf)
            {
                if (b.IsWidth) b.Width /= 12;
                b.Corner = !kind.Groups[1].Value.EndsWith("C");
            }
            return b;
        }

        /// <summary>How many times higher a shelf's middle is than where it starts.</summary>
        public static double CornerToMiddle(double gain, double slope) { return Math.Pow(10, Math.Abs(gain) / 80 / slope); }
        public static double SlopeOfQ(double q, double gain) { double a = Math.Pow(10, gain / 40); return 1 / ((1 / (q * q) - 2) / (a + 1 / a) + 1); }
        public static double QOfSlope(double s, double gain) { double a = Math.Pow(10, gain / 40); return 1 / Math.Sqrt((a + 1 / a) * (1 / s - 1) + 2); }
        public static double QOfOctaves(double n) { double p = Math.Pow(2, n); return Math.Sqrt(p) / (p - 1); }
        public static double OctavesOfQ(double q) { double x = 1 / (2 * q); return 2 / Math.Log(2) * Math.Log(x + Math.Sqrt(x * x + 1)); }

        /// <summary>Its five numbers (b0 b1 b2 a1 a2) at a sample rate, from the well-known Audio EQ Cookbook.</summary>
        public double[] Numbers(double rate)
        {
            double f = Freq, a = Math.Pow(10, Gain / 40);
            if (Corner && Shelf)
            {
                double up = CornerToMiddle(Gain, IsWidth ? Width : SlopeOfQ(Width, Gain));
                f = Shape == ApoShape.LowShelf ? f * up : f / up;
            }
            double w = 2 * Math.PI * f / rate, sin = Math.Sin(w), cos = Math.Cos(w), al;
            if (!IsWidth) al = sin / (2 * Width);
            else if (Shelf) al = sin / 2 * Math.Sqrt((a + 1 / a) * (1 / Width - 1) + 2);
            else al = sin * Math.Sinh(Math.Log(2) / 2 * Width * w / sin);
            double b0, b1, b2, a0, a1, a2, r = 2 * Math.Sqrt(a) * al;
            switch (Shape)
            {
                case ApoShape.LowPass: b0 = (1 - cos) / 2; b1 = 1 - cos; b2 = b0; a0 = 1 + al; a1 = -2 * cos; a2 = 1 - al; break;
                case ApoShape.HighPass: b0 = (1 + cos) / 2; b1 = -1 - cos; b2 = b0; a0 = 1 + al; a1 = -2 * cos; a2 = 1 - al; break;
                case ApoShape.BandPass: b0 = al; b1 = 0; b2 = -al; a0 = 1 + al; a1 = -2 * cos; a2 = 1 - al; break;
                case ApoShape.Notch: b0 = 1; b1 = -2 * cos; b2 = 1; a0 = 1 + al; a1 = b1; a2 = 1 - al; break;
                case ApoShape.AllPass: b0 = 1 - al; b1 = -2 * cos; b2 = 1 + al; a0 = b2; a1 = b1; a2 = b0; break;
                case ApoShape.Peaking: b0 = 1 + al * a; b1 = -2 * cos; b2 = 1 - al * a; a0 = 1 + al / a; a1 = b1; a2 = 1 - al / a; break;
                case ApoShape.LowShelf:
                    b0 = a * (a + 1 - (a - 1) * cos + r); b1 = 2 * a * (a - 1 - (a + 1) * cos); b2 = a * (a + 1 - (a - 1) * cos - r);
                    a0 = a + 1 + (a - 1) * cos + r; a1 = -2 * (a - 1 + (a + 1) * cos); a2 = a + 1 + (a - 1) * cos - r; break;
                default:
                    b0 = a * (a + 1 + (a - 1) * cos + r); b1 = -2 * a * (a - 1 + (a + 1) * cos); b2 = a * (a + 1 + (a - 1) * cos - r);
                    a0 = a + 1 - (a - 1) * cos + r; a1 = 2 * (a - 1 - (a + 1) * cos); a2 = a + 1 - (a - 1) * cos - r; break;
            }
            return new[] { b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0 };
        }
    }
}
