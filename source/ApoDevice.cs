using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Win32;

namespace Sovereign
{
    /// <summary>A speaker or a microphone, the way Windows lists it, and which channels it has.</summary>
    class ApoDevice
    {
        public string Guid = "", Connection = "", Name = "";
        public bool Capture, Has = true;                  // Has: mic sets (Equalizer APO's engine) are on for it
        public int Channels = 2, Rate = 48000;
        public uint Mask = 3;
        public string Title { get { return Connection + " - " + Name; } }
        public string Full { get { return Name + " " + Connection + " " + Guid; } }

        /// <summary>Tests and pictures: made-up devices instead of this PC's.</summary>
        internal static List<ApoDevice> Made;

        public static List<ApoDevice> All()
        {
            if (Made != null) return Made.ToList();
            var l = new List<ApoDevice>();
            if (AppSettings.SaveTo != null) return l;
            foreach (bool capture in new[] { false, true })
                try
                {
                    using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (var k = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\" + (capture ? "Capture" : "Render")))
                        foreach (string id in k.GetSubKeyNames())
                            using (var d = k.OpenSubKey(id))
                            using (var p = k.OpenSubKey(id + @"\Properties"))
                            {
                                object state = d == null ? null : d.GetValue("DeviceState");
                                if (p == null || !(state is int) || ((int)state & 0xF) != 1) continue;      // unplugged, off, or gone
                                var one = new ApoDevice
                                {
                                    Guid = id, Capture = capture, Has = MicSets.OnDevice(capture, id),
                                    Connection = p.GetValue("{a45c254e-df1c-4efd-8020-67d146a850e0},2") as string ?? "", Name = p.GetValue("{b3f8fa53-0004-438e-9003-51a46e139bfc},6") as string ?? ""
                                };
                                one.Format(p.GetValue("{f19f064d-082c-4e27-bc73-6882a1bb8e4c},0") as byte[]);
                                l.Add(one);
                            }
                }
                catch (Exception ex) { Log.Write("Sound devices couldn't be read: " + ex.Message); }
            return l;
        }

        /// <summary>The format Windows runs it at: a WAVEFORMATEX behind 8 bytes of its own.</summary>
        void Format(byte[] b)
        {
            if (b == null || b.Length < 8 + 16) return;
            int channels = BitConverter.ToUInt16(b, 10), rate = BitConverter.ToInt32(b, 12);
            if (channels < 1 || channels > 32 || rate < 8000 || rate > 768000) return;
            Channels = channels;
            Rate = rate;
            Mask = BitConverter.ToUInt16(b, 8) == 0xFFFE && b.Length >= 32 ? BitConverter.ToUInt32(b, 28) : 0;
            if (Mask == 0) Mask = Usual(channels);
        }
        static uint Usual(int channels) { return channels == 1 ? 4u : channels == 2 ? 3u : channels == 4 ? 0x33u : channels == 6 ? 0x60Fu : channels == 8 ? 0x63Fu : 0u; }

        // ------------------------------------------------------------ channels
        public static readonly string[] Layouts = { "Mono", "Stereo", "Quadraphonic", "Surround", "5.1", "5.1 Surround", "7.1 Surround" };
        public static readonly uint[] LayoutMasks = { 0x4, 0x3, 0x33, 0x107, 0x3F, 0x60F, 0x63F };
        static readonly string[] Places = { "L", "R", "C", "LFE", "RL", "RR", null, null, "RC", "SL", "SR" };

        /// <summary>The names of its channels: L, R, ... and plain numbers where there's no name.</summary>
        public static List<string> Names(int count, uint mask)
        {
            var l = new List<string>();
            for (int i = 0; i < 32 && l.Count < count; i++) if ((mask & (1u << i)) != 0) l.Add(i < Places.Length && Places[i] != null ? Places[i] : (l.Count + 1).ToString());
            while (l.Count < count) l.Add((l.Count + 1).ToString());
            return l;
        }
        public static int Bits(uint mask) { int n = 0; for (; mask != 0; mask &= mask - 1) n++; return n; }

        /// <summary>Which one a name means, or -1: L, 2, or a near miss (SL where there's only RL).</summary>
        public static int Find(string name, IList<string> channels)
        {
            int n;
            if (name.Length > 0 && char.IsDigit(name[0])) return int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out n) && n >= 1 && n <= channels.Count ? n - 1 : -1;
            n = channels.IndexOf(name);
            if (n >= 0) return n;
            string other = name == "SUB" ? "LFE" : name == "SL" ? "RL" : name == "SR" ? "RR" : name == "RL" ? "SL" : name == "RR" ? "SR" : null;
            return other == null ? -1 : channels.IndexOf(other);
        }

        /// <summary>"Device:" lines: every word has to be somewhere in the device's name; ";" means or.</summary>
        public bool Matches(string pattern)
        {
            string me = Full.ToLowerInvariant(), named = Title.ToLowerInvariant();       // the id only counts for words with a "{"
            foreach (string one in pattern.ToLowerInvariant().Split(';'))
            {
                var words = one.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length == 0) continue;
                if (words.Length == 1 && words[0] == "all" || words.All(w => (w.IndexOf('{') >= 0 ? me : named).Contains(w))) return true;
            }
            return false;
        }
    }

    /// <summary>What the Mic sets page has open and how it's laid out. It outlives the page itself.</summary>
    class ApoSession
    {
        public readonly string Folder, Plugins;           // where config.txt and the sets are, and where the plugins are
        public readonly List<ApoFile> Files = new List<ApoFile>();
        public ApoFile Now;
        public readonly List<string> Recent = new List<string>();
        public bool Instant = true, Bar = true, Panel = true, FromNow, Auto;         // Auto: plugin panels apply what you change by themselves
        public double High = 250, ZoomX, ZoomY = 1, AtX = -1, AtY = -1;      // ZoomX 0: as wide as there's room for
        public string Device = "", Channel = "";          // the device's id, "default", or "" for the mic picked in Sovereign
        public uint Layout;                               // 0: as the device is
        public int Frames = 65536;

        public ApoSession(string folder, string plugins, string kept)
        {
            Folder = folder; Plugins = plugins;
            string now = null, was = null;
            Func<string, string> moved = p => was != null && !Same(was, folder) && p.StartsWith(was + "\\", StringComparison.OrdinalIgnoreCase) ? folder + p.Substring(was.Length) : p;
            foreach (string part in (kept ?? "").Split('|'))
            {
                int at = part.IndexOf('=');
                if (at < 0) continue;
                string k = part.Substring(0, at), v = part.Substring(at + 1);
                double n = ApoLine.Number(v);
                switch (k)
                {
                    case "folder": was = v; break;          // it moved since: the same files in the new place
                    case "open": Load(moved(v)); break;
                    case "draft": if (Files.Count > 0) Draft(Files[Files.Count - 1], v); break;
                    case "fresh": Draft(Fresh(), v); break;
                    case "now": now = moved(v); break;
                    case "recent": v = moved(v); if (!Recent.Contains(v)) Recent.Add(v); break;
                    case "instant": Instant = v != "0"; break;
                    case "bar": Bar = v != "0"; break;
                    case "panel": Panel = v != "0"; break;
                    case "auto": Auto = v == "1"; break;
                    case "fromnow": FromNow = v == "1"; break;
                    case "high": High = Math.Max(120, Math.Min(900, n)); break;
                    case "zoomx": ZoomX = n == 0 ? 0 : Math.Max(0.5, Math.Min(30, n)); break;
                    case "zoomy": ZoomY = Math.Max(0.5, Math.Min(30, n)); break;
                    case "atx": AtX = n; break;
                    case "aty": AtY = n; break;
                    case "device": Device = v; break;
                    case "channel": Channel = v; break;
                    case "layout": Layout = (uint)Math.Max(0, n); break;
                    case "frames": Frames = (int)Math.Max(128, Math.Min(8388608, n)); break;
                }
            }
            Now = Files.FirstOrDefault(f => now != null && Same(f.At, now));
            if (Files.Count == 0) Load(Path.Combine(folder, "config.txt"));
            if (Now == null) Now = Files.FirstOrDefault();
        }

        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        bool Load(string path)
        {
            try { if (!File.Exists(path)) return false; Files.Add(ApoFile.Open(path)); return true; }
            catch (Exception ex) { Log.Write("Set file not opened: " + ex.Message); return false; }
        }

        static void Draft(ApoFile f, string v)
        {
            try { f.Lines = ApoFile.Split(Convert.FromBase64String(v)); f.Step(null); }
            catch (FormatException) { }
        }

        /// <summary>Opens a file, or goes to it when it's open already. Throws what Windows says when it can't be read.</summary>
        public void Open(string path)
        {
            path = Path.GetFullPath(path);
            var f = Files.FirstOrDefault(x => Same(x.At, path));
            if (f == null) { f = ApoFile.Open(path); Files.Add(f); }
            Now = f;
            Remember(path);
        }
        /// <summary>How Equalizer APO's own editor was zoomed when it was closed, so the graph looks the same here. "" when it was never used.</summary>
        internal static string TheirZoom(Microsoft.Win32.RegistryKey at)
        {
            try
            {
                using (var k = at.OpenSubKey(@"Software\EqualizerAPO\Configuration Editor\analysis"))
                {
                    if (k == null) return "";
                    return string.Concat(new[] { "zoomX", "zoomY", "scrollX", "scrollY" }.Select(n => new { n, v = k.GetValue(n) as string }).Where(x => !string.IsNullOrEmpty(x.v)).Select(x => "|" + x.n.ToLowerInvariant().Replace("scroll", "at") + "=" + ApoLine.Num(ApoLine.Number(x.v))));
                }
            }
            catch (Exception ex) { Log.Write("Equalizer APO's zoom not read: " + ex.Message); return ""; }
        }
        public void Remember(string path)
        {
            Recent.RemoveAll(r => Same(r, path));
            Recent.Insert(0, path);
            if (Recent.Count > 10) Recent.RemoveRange(10, Recent.Count - 10);
        }
        public ApoFile Fresh()
        {
            Now = new ApoFile { Title = "Unsaved" };
            Files.Add(Now);
            return Now;
        }
        public void Close(ApoFile f)
        {
            int at = Files.IndexOf(f);
            if (at < 0) return;
            Files.RemoveAt(at);
            if (Now == f) Now = Files.Count == 0 ? null : Files[Math.Min(at, Files.Count - 1)];
        }

        static string N(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
        public override string ToString() { return ToString(false); }
        /// <summary>What's open and how it's laid out, as one line. With drafts: also what was changed and not saved yet.</summary>
        public string ToString(bool drafts)
        {
            var l = new List<string> { "folder=" + Folder };
            foreach (var f in Files)
            {
                if (f.At != null) l.Add("open=" + f.At);
                if (drafts && f.Changed) l.Add((f.At != null ? "draft=" : "fresh=") + Convert.ToBase64String(ApoFile.Join(f.Lines)));
            }
            if (Now != null && Now.At != null) l.Add("now=" + Now.At);
            l.AddRange(Recent.Select(r => "recent=" + r));
            l.AddRange(new[]
            {
                "instant=" + (Instant ? 1 : 0), "bar=" + (Bar ? 1 : 0), "panel=" + (Panel ? 1 : 0), "fromnow=" + (FromNow ? 1 : 0), "auto=" + (Auto ? 1 : 0), "high=" + N(High), "zoomx=" + N(ZoomX), "zoomy=" + N(ZoomY),
                "atx=" + N(AtX), "aty=" + N(AtY), "device=" + Device, "channel=" + Channel, "layout=" + Layout, "frames=" + Frames
            });
            return string.Join("|", l);
        }
        /// <summary>How it's laid out goes back to how it starts. The open files stay.</summary>
        public void Reset()
        {
            Instant = Bar = Panel = true; FromNow = false;
            High = 250; ZoomX = 0; ZoomY = 1; AtX = AtY = -1; Device = Channel = ""; Layout = 0; Frames = 65536;
        }
    }
}
