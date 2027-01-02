using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

using Microsoft.Win32;

namespace Sovereign
{
    /// <summary>A mic set: a text file of filters that Equalizer APO runs on the microphone.</summary>
    class MicSet
    {
        public string Name = "";
        public string File = "";     // as config.txt includes it: "jb.txt", or "Sovereign\Deep.txt" for one of ours
        public bool Ours;
    }

    /// <summary>
    /// Mic sets. Equalizer APO (a free program: someone's own, or the one MicEngine puts in Windows) changes the microphone
    /// before any app hears it, following config.txt in its folder. Switching a set only writes that text file: a few lines
    /// at the top, which name the set that's on.
    /// The lines work on microphones only ("Stage: capture"), so a loud set never reaches anyone's headphones.
    /// </summary>
    static class MicSets
    {
        public enum State { NotInstalled, NotOnThisMic, Ready }

        public const string Site = "https://sourceforge.net/projects/equalizerapo/";
        const string First = "# Sovereign: the mic set that's on (pick another one in Sovereign)";
        const string Last = "# Sovereign: end";
        const string OurFolder = "Sovereign";
        static readonly string[] NotSets = { "config.txt", "demo.txt", "example.txt", "iir_lowpass.txt", "multichannel.txt", "selective_delay.txt" };   // its own examples
        static readonly string[] Classes = { "EACD2258-FCAC-4FF4-B36D-419E924A6D79", "EC1CC9CE-FAED-4822-828A-82A81A6F018F" };   // how it's named on a device

        /// <summary>Tests, sheets and snapshots: a folder of their own instead of the real one, and how things stand there.</summary>
        internal static string TestFolder;
        internal static State TestState = State.Ready;
        internal static bool TestPlayback;

        // name, then the lines. Only plain filters, so they work without any plugins
        static readonly string[][] Made =
        {
            new[] { "Clear", "Preamp: -2 dB", "Filter: ON HPQ Fc 90 Hz Q 0.707", "Filter: ON PK Fc 280 Hz Gain -3.5 dB Q 1", "Filter: ON PK Fc 3200 Hz Gain 4 dB Q 0.9", "Filter: ON HSC Fc 9000 Hz Gain 3 dB Q 0.7" },
            new[] { "Deep", "Preamp: -4 dB", "Filter: ON HPQ Fc 45 Hz Q 0.707", "Filter: ON LSC Fc 170 Hz Gain 7 dB Q 0.7", "Filter: ON PK Fc 450 Hz Gain -3 dB Q 1", "Filter: ON PK Fc 3500 Hz Gain 2.5 dB Q 1" },
            new[] { "Bass", "Preamp: -4 dB", "Filter: ON HPQ Fc 30 Hz Q 0.707", "Filter: ON LSC Fc 130 Hz Gain 13 dB Q 0.7", "Filter: ON PK Fc 400 Hz Gain -3 dB Q 1", "Filter: ON PK Fc 3000 Hz Gain 2 dB Q 1" },
            new[] { "Soft", "Filter: ON HPQ Fc 70 Hz Q 0.707", "Filter: ON LSC Fc 220 Hz Gain 2 dB Q 0.7", "Filter: ON PK Fc 3500 Hz Gain -3 dB Q 1", "Filter: ON HSC Fc 7000 Hz Gain -4 dB Q 0.7" },
            new[] { "Radio", "Preamp: -3 dB", "Filter: ON HPQ Fc 350 Hz Q 0.9", "Filter: ON HPQ Fc 350 Hz Q 0.9", "Filter: ON LPQ Fc 3300 Hz Q 0.9", "Filter: ON LPQ Fc 3300 Hz Q 0.9", "Filter: ON PK Fc 1600 Hz Gain 5 dB Q 1" },
            new[] { "Loud", "Preamp: 12 dB", "Filter: ON HPQ Fc 80 Hz Q 0.707", "Filter: ON PK Fc 300 Hz Gain -2 dB Q 1", "Filter: ON PK Fc 3000 Hz Gain 3 dB Q 1" }
        };

        /// <summary>A few words about one of ours.</summary>
        public static string About(string name)
        {
            switch (name)
            {
                case "Clear": return "Sharper and easier to hear";
                case "Deep": return "A lower, fuller voice";
                case "Bass": return "As much low end as it takes";
                case "Soft": return "Warm, without the sharp edges";
                case "Radio": return "Like an old radio";
                case "Loud": return "Much louder than normal";
            }
            return "";
        }

        // ------------------------------------------------------------ Equalizer APO on this PC
        static string Installed(string value)
        {
            try
            {
                using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = root.OpenSubKey(@"SOFTWARE\EqualizerAPO")) return k == null ? null : k.GetValue(value) as string;
            }
            catch { return null; }
        }

        /// <summary>The folder with config.txt and the sets, or null without Equalizer APO.</summary>
        public static string Folder
        {
            get
            {
                if (TestFolder != null) return TestState == State.NotInstalled ? null : TestFolder;
                if (AppSettings.SaveTo != null) return null;     // some test without a folder of its own: never the real one
                string f = Installed("ConfigPath");
                if (string.IsNullOrEmpty(f)) { f = Installed("InstallPath"); if (!string.IsNullOrEmpty(f)) f = Path.Combine(f, "config"); }
                return !string.IsNullOrEmpty(f) && Directory.Exists(f) ? f : null;
            }
        }

        /// <summary>The program that turns Equalizer APO on for a device (its name changed in 1.4), or null.</summary>
        public static string Selector
        {
            get
            {
                string f = TestFolder != null ? null : Installed("InstallPath");
                return string.IsNullOrEmpty(f) ? null : new[] { "DeviceSelector.exe", "Configurator.exe" }.Select(n => Path.Combine(f, n)).FirstOrDefault(File.Exists);
            }
        }

        internal static bool OnDevice(bool capture, string id)
        {
            int at = (id ?? "").LastIndexOf('{');
            if (at < 0) return false;
            try
            {
                using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\" + (capture ? "Capture" : "Render") + "\\" + id.Substring(at) + @"\FxProperties"))
                    return k != null && k.GetValueNames().Any(n =>
                    {
                        object v = k.GetValue(n);
                        string s = v is string[] ? string.Join(" ", (string[])v) : v as string ?? "";
                        return Classes.Any(c => s.IndexOf(c, StringComparison.OrdinalIgnoreCase) >= 0);
                    });
            }
            catch { return false; }
        }

        /// <summary>Whether a set would be heard on the microphone that's used ("" = Windows' own).</summary>
        public static State On(string picked)
        {
            if (TestFolder != null) return TestState;
            if (Folder == null) return State.NotInstalled;
            return OnDevice(true, AudioDevices.Using(true, picked)) ? State.Ready : State.NotOnThisMic;
        }

        /// <summary>It's on for headphones or speakers too: then config.txt isn't only about the mic.</summary>
        static bool Playback { get { return TestFolder != null ? TestPlayback : AudioDevices.List(false).Any(d => OnDevice(false, d.Id)); } }

        // ------------------------------------------------------------ the sets
        /// <summary>Ours first, then every text file in Equalizer APO's folder.</summary>
        public static List<MicSet> List()
        {
            var l = Made.Select(m => new MicSet { Name = m[0], File = OurFolder + "\\" + m[0] + ".txt", Ours = true }).ToList();
            try
            {
                if (Folder != null)
                    l.AddRange(Directory.GetFiles(Folder, "*.txt").Select(Path.GetFileName).Where(n => !NotSets.Contains(n, StringComparer.OrdinalIgnoreCase))
                        .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).Select(n => new MicSet { Name = Path.GetFileNameWithoutExtension(n), File = n }));
            }
            catch (Exception ex) { Log.Write("Mic sets couldn't be read: " + ex.Message); }
            return l;
        }

        static readonly Regex IncludeLine = new Regex(@"^\s*Include\s*:\s*(.+?)\s*$", RegexOptions.IgnoreCase);

        static string Included(string line) { var m = IncludeLine.Match(line); return m.Success ? m.Groups[1].Value : null; }

        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        /// <summary>config.txt as lines, exactly as it's written (its encoding and line ends are kept).</summary>
        static List<string> Read(string file, out Encoding enc, out string eol)
        {
            enc = new UTF8Encoding(false); eol = "\r\n";
            if (!File.Exists(file)) return new List<string>();
            byte[] raw = File.ReadAllBytes(file);
            string text;
            bool bom = raw.Length > 2 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
            try { text = new UTF8Encoding(false, true).GetString(raw, bom ? 3 : 0, raw.Length - (bom ? 3 : 0)); enc = new UTF8Encoding(bom); }
            catch (ArgumentException) { enc = Encoding.Default; text = enc.GetString(raw); }
            if (text.IndexOf("\r\n", StringComparison.Ordinal) < 0 && text.IndexOf('\n') >= 0) eol = "\n";
            return text.Split('\n').Select(s => s.TrimEnd('\r')).ToList();
        }

        /// <summary>Takes our own lines out, and says which set they named (null: they weren't there).</summary>
        static string TakeOut(List<string> lines)
        {
            string was = null;
            int a = lines.FindIndex(s => s.Trim() == First);
            if (a < 0) return null;
            int b = lines.FindIndex(a, s => s.Trim() == Last);
            if (b < 0) return null;                     // someone changed them: leave the file as it is
            foreach (string s in lines.GetRange(a, b - a)) was = Included(s) ?? was;
            lines.RemoveRange(a, b - a + 1);
            return was;
        }

        /// <summary>The set that's on: its file, "" for none, or null when several are on at once.</summary>
        public static string Current()
        {
            try
            {
                if (Folder == null) return "";
                Encoding enc; string eol;
                var lines = Read(Path.Combine(Folder, "config.txt"), out enc, out eol);
                string ours = TakeOut(lines);
                var on = new List<string>();
                if (ours != null) on.Add(ours);
                if (!Playback) { var sets = List(); on.AddRange(lines.Select(Included).Where(f => f != null && sets.Any(s => Same(s.File, f)))); }
                return on.Count == 0 ? "" : on.Count == 1 ? on[0] : null;
            }
            catch (Exception ex) { Log.Write("Mic sets: config.txt couldn't be read: " + ex.Message); return ""; }
        }

        /// <summary>Turns a set on ("" = none), and any other one off. Returns what went wrong, or null.
        /// Nothing in config.txt is deleted: a set someone had on in it gets a # in front, the way Equalizer APO's own
        /// editor turns lines off. When it's on for headphones too, only our own lines are touched.</summary>
        public static string Use(string file)
        {
            try
            {
                string folder = Folder;
                if (folder == null) return "Equalizer APO isn't installed";
                var sets = List();
                if (file != "" && !sets.Any(s => Same(s.File, file))) return "That set is gone";
                string config = Path.Combine(folder, "config.txt"), own = Path.Combine(folder, OurFolder);
                Encoding enc; string eol;
                var lines = Read(config, out enc, out eol);
                TakeOut(lines);
                if (!Playback) lines = lines.Select(s => { string f = Included(s); return f != null && sets.Any(x => Same(x.File, f)) ? "# " + s : s; }).ToList();
                if (file != "")
                    // at the top, where nothing in the file has narrowed anything down yet; and back to how it starts after it
                    lines.InsertRange(0, new[] { First, "Stage: capture", "Include: " + file, "Stage: post-mix capture", "Channel: all", "Device: all", Last });

                Directory.CreateDirectory(own);
                string before = Path.Combine(own, "config before Sovereign.bak");
                if (File.Exists(config) && !File.Exists(before)) File.Copy(config, before);
                WriteOurs(false);      // what you changed in one of ours stays
                File.WriteAllText(config, string.Join(eol, lines), enc);     // it watches the file: heard at once
                Log.Write("Mic set: " + (file == "" ? "off" : file));
                return null;
            }
            catch (UnauthorizedAccessException) { return "Windows doesn't let Sovereign write in Equalizer APO's folder"; }
            catch (Exception ex) { Log.Write("Mic set failed: " + ex.Message); return ex.Message; }
        }

        static string OurText(string[] m) { return string.Join("\r\n", m.Skip(1)) + "\r\n"; }
        static void WriteOurs(bool all)
        {
            string own = Path.Combine(Folder, OurFolder);
            Directory.CreateDirectory(own);
            foreach (var m in Made) { string at = Path.Combine(own, m[0] + ".txt"); if (all || !File.Exists(at)) File.WriteAllText(at, OurText(m), new UTF8Encoding(false)); }
        }
        /// <summary>One of ours isn't the way it came any more.</summary>
        public static bool OursChanged
        {
            get
            {
                try { return Folder != null && Made.Any(m => { string at = Path.Combine(Folder, OurFolder, m[0] + ".txt"); return File.Exists(at) && File.ReadAllText(at).Trim() != OurText(m).Trim(); }); }
                catch { return false; }
            }
        }
        /// <summary>Ours the way they came. Returns what went wrong, or null.</summary>
        public static string PutOursBack()
        {
            try { WriteOurs(true); return null; }
            catch (UnauthorizedAccessException) { return "Windows doesn't let Sovereign write in Equalizer APO's folder"; }
            catch (Exception ex) { Log.Write("Mic sets not put back: " + ex.Message); return ex.Message; }
        }

        /// <summary>Plugins a set names that aren't in Equalizer APO's folder: without them it sounds different.</summary>
        public static List<string> Missing(string file)
        {
            var l = new List<string>();
            try
            {
                string folder = Folder;
                if (folder == null || string.IsNullOrEmpty(file)) return l;
                string plugins = Path.Combine(Path.GetDirectoryName(folder.TrimEnd('\\')), "VSTPlugins");
                foreach (string s in File.ReadAllLines(Path.Combine(folder, file)))
                {
                    var m = Regex.Match(s, "^\\s*VSTPlugin\\s*:\\s*Library\\s+(?:\"([^\"]+)\"|(.+?\\.dll)(?=\\s|$))", RegexOptions.IgnoreCase);
                    string dll = m.Success ? m.Groups[1].Value + m.Groups[2].Value : null;
                    if (dll != null && !l.Contains(dll) && !File.Exists(Path.Combine(plugins, dll))) l.Add(dll);
                }
            }
            catch { }
            return l;
        }
    }
}
