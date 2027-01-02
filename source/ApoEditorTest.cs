using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Sovereign
{
    // Self-test for the editor on the Mic sets page: on made-up files, with a plugin that only exists for the test.
    static partial class SelfCheck
    {
        static void MicEditorTest(Core core)
        {
            string at = Path.Combine(dir, "editor"), folder = Path.Combine(at, "config"), plugins = Path.Combine(at, "VSTPlugins");
            Directory.CreateDirectory(folder); Directory.CreateDirectory(plugins);
            var made = ApoDevice.Made;
            ApoDevice.Made = MadeUpDevices(null);
            try
            {
                EditorFiles(folder);
                EditorLines();
                EditorKept(at, folder, plugins);
                EditorCurve(folder, plugins);
                EditorRows(folder, plugins);
                EditorPlugins(at, folder, plugins);
            }
            finally { PluginHost.Stop(); PluginHost.Live = false; PluginHost.Patience = 30000; ApoDevice.Made = made; }
        }

        static bool Within(double a, double b, double by = 0.06) { return Math.Abs(a - b) <= by; }

        // ------------------------------------------------------------ files
        static void EditorFiles(string folder)
        {
            string path = Path.Combine(folder, "letters.txt");
            byte[] raw = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("# caf\u00e9 \u2665\r\nPreamp: 1 dB\n\r\n")).Concat(Encoding.Default.GetBytes("# na\u00efve\r\nlast")).ToArray();
            File.WriteAllBytes(path, raw);
            var f = ApoFile.Open(path);
            Check(string.Join("|", f.Lines) == "# caf\u00e9 \u2665|Preamp: 1 dB||# na\u00efve|last" && f.Title == "letters.txt" && !f.Changed, "a set file is read line by line, whichever letters and line ends it has: " + string.Join("|", f.Lines));
            Check(f.Save() == null && File.ReadAllBytes(path).SequenceEqual(new UTF8Encoding(false).GetBytes("# caf\u00e9 \u2665\r\nPreamp: 1 dB\r\n\r\n# na\u00efve\r\nlast")), "and written the way Equalizer APO's editor does");

            object knob = new object(), other = new object();
            Action<string, object> turn = (s, same) => { f.Lines[1] = s; f.Step(same); };
            turn("Preamp: 2 dB", knob); turn("Preamp: 3 dB", knob); turn("Preamp: 4 dB", knob);
            turn("Preamp: 5 dB", other);
            f.Undo(); bool one = f.Lines[1] == "Preamp: 4 dB";
            f.Undo(); bool two = f.Lines[1] == "Preamp: 1 dB" && !f.CanUndo;
            f.Redo(); f.Redo();
            Check(one && two && f.Lines[1] == "Preamp: 5 dB" && !f.CanRedo && f.Changed, "turning a knob is one step back, the next thing another, and both come back");
            f.Undo(); turn("Preamp: 9 dB", null);
            Check(!f.CanRedo, "after something new there's nothing to do again");

            f.Save();
            Check(!f.ChangedOutside(), "what it wrote itself doesn't count as changed by someone else");
            File.WriteAllText(path, "Preamp: 7 dB\r\n");
            bool saw = f.ChangedOutside();
            f.TakeOver();
            Check(saw && f.Lines[0] == "Preamp: 7 dB" && !f.Changed && !f.ChangedOutside(), "another program wrote it: that's seen and taken over");
            f.Undo();
            Check(f.Lines.Count == 5 && f.Lines[1] == "Preamp: 9 dB", "and one step back is what was here before");
            f.Save();

            using (var hold = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var soon = new System.Threading.Timer(o => hold.Dispose(), null, 150, Timeout.Infinite);
                f.Lines[1] = "Preamp: 8 dB";
                Check(f.Save() == null && File.ReadAllText(path).Contains("8 dB"), "while the engine reads the file, saving waits a moment");
                soon.Dispose();
            }
            File.SetAttributes(path, FileAttributes.ReadOnly);
            f.Lines[1] = "Preamp: 6 dB";
            string wrong = f.Save();
            File.SetAttributes(path, FileAttributes.Normal);
            Check(wrong != null && File.ReadAllText(path).Contains("8 dB"), "a file Windows keeps locked says so and stays whole: " + wrong);
            Check(f.SaveAs(Path.Combine(folder, "nowhere", "x.txt")) != null && f.At == path && f.Title == "letters.txt", "a place that isn't there: it keeps its old name");
        }

        // ------------------------------------------------------------ what a line says
        static void EditorLines()
        {
            string nums = string.Join(" ", new[] { 0.1 + 0.2, 20, -3, 1234567, 0.00001, 7.25, 44100, 0.70710678, double.NaN }.Select(ApoLine.Num));
            Check(nums == "0.3 20 -3 1.23457e+06 1e-05 7.25 44100 0.707107 0", "numbers are written the way the editor does: " + nums);
            var l = ApoLine.Of("# Preamp: 20 dB");
            Check(!l.On && l.Command == "Preamp" && l.Value == " 20 dB" && ApoLine.Text(false, "Preamp", "20 dB") == "# Preamp: 20 dB" && ApoLine.Of("only words").Command == "", "a # in front of a command is a switched-off line");
            bool samples;
            Check(ApoLine.Preamp("-3,5 dB") == -3.5 && ApoLine.Preamp("loud") == null && ApoLine.Delay("5 ms", out samples) == 5 && !samples && ApoLine.Delay("100 samples", out samples) == 100 && samples && ApoLine.Delay("5 apples", out samples) == null, "loudness and delay are read");

            string line = "Library \"C:\\My plugs\\a b.dll\" \"Two Words\" 0.5 \"say \"\"hi\"\"\" 1 Plain 0.25";
            var p = ApoPlugin.Of(" " + line);
            Check(p.Library == "C:\\My plugs\\a b.dll" && p.Knobs.Count == 3 && p.Knobs[1].Key == "say \"hi\"" && p.ToString() == line, "a plugin's line comes out the way it went in: " + p);
            Check(ApoPlugin.Of("Library X.dll ChunkData \"AAEC\"").ToString() == "Library X.dll ChunkData \"AAEC\"", "also with its settings as one block");
            Check(ApoPlugin.Short("C:\\E\\VSTPlugins\\sub\\a.dll", "C:\\E\\VSTPlugins") == "sub\\a.dll" && ApoPlugin.Short("C:\\E\\config\\a.dll", "C:\\E\\VSTPlugins\\") == "..\\config\\a.dll" && ApoPlugin.Short("D:\\a.dll", "C:\\E\\VSTPlugins") == "D:\\a.dll" && ApoPlugin.FullPath("sub\\a.dll", "C:\\E\\VSTPlugins") == "C:\\E\\VSTPlugins\\sub\\a.dll", "files in the plugins folder get their short name");

            Func<string, string> band = s => { var b = ApoBand.Of("Filter 3", s); return b == null ? "-" : b.Shape + " " + ApoLine.Num(b.Freq) + " " + ApoLine.Num(b.Gain) + " " + ApoLine.Num(b.Width) + (b.IsWidth ? " wide" : "") + (b.Corner ? " corner" : ""); };
            var want = new[]
            {
                "ON PK Fc 100 Hz Gain 3 dB Q 1.5", "Peaking 100 3 1.5", "ON PK Fc 2.000 Hz Gain -3,5 dB Q 2", "Peaking 2000 -3.5 2", "ON PK Fc 50 Hz Gain 1 dB BW Oct 0.5", "Peaking 50 1 0.5 wide", "ON PK Fc 50 Hz Gain 1 dB", "-",
                "ON LP Fc 900 Hz", "LowPass 900 0 0.707107", "ON HPQ Fc 90 Hz Q 1", "HighPass 90 0 1", "ON LSC 12 dB Fc 90 Hz Gain 4 dB", "LowShelf 90 4 1 wide", "ON HS 6 dB Fc 90 Hz Gain 4 dB", "HighShelf 90 4 0.5 wide corner",
                "ON LS Fc 90 Hz Gain 4 dB", "LowShelf 90 4 0.9 wide", "ON NO Fc 50 Hz", "Notch 50 0 30", "ON None", "-", "OFF PK Fc 100 Hz Gain 3 dB Q 1", "-"
            };
            var bad = Enumerable.Range(0, want.Length / 2).Where(i => band(" " + want[i * 2]) != want[i * 2 + 1]).Select(i => want[i * 2] + " is read as " + band(" " + want[i * 2])).ToList();
            Check(bad.Count == 0, "every kind of filter is understood" + (bad.Count == 0 ? "" : ": " + string.Join("; ", bad)));

            var sums = new ApoSum();
            sums["sampleRate"] = 48000.0; sums["name"] = "Studio Mic";
            Func<string, string> sum = s => { try { return ApoSum.Said(sums.Of(s)); } catch (ApoSum.Wrong) { return "?"; } };
            string got = string.Join(" ", new[] { "2 + 3 * 4", "(2 + 3) * 4", "-2 ^ 2", "f = 440 * 2", "f / 4", "sampleRate == 48000 and f > 1", "1 > 2 ? 5 : 6", "max(1, 7, 3)", "regexSearch(\"St[a-z]+\", name)", "nothing + 1", "2 +", "(1" }.Select(sum));
            Check(got == "14 20 -4 880 220 true 6 7 Studio ? ? ?", "sums in a set are worked out: " + got);
        }

        // ------------------------------------------------------------ what stays when you close it
        static void EditorKept(string at, string folder, string plugins)
        {
            File.WriteAllText(Path.Combine(folder, "config.txt"), "Include: one.txt");
            File.WriteAllText(Path.Combine(folder, "one.txt"), "Preamp: 1 dB");
            File.WriteAllText(Path.Combine(folder, "two.txt"), "Preamp: 2 dB");
            string outside = Path.Combine(at, "elsewhere.txt");
            File.WriteAllText(outside, "Preamp: 3 dB");
            var s = new ApoSession(folder, plugins, "");
            Check(s.Files.Count == 1 && s.Now.Title == "config.txt" && s.Instant && s.Panel, "the first time config.txt is open");
            s.Open(Path.Combine(folder, "one.txt")); s.Open(Path.Combine(folder, "TWO.txt")); s.Open(Path.Combine(folder, "one.txt")); s.Open(outside);
            s.Close(s.Files[0]);
            Check(string.Join(" ", s.Files.Select(f => f.Title.ToLower())) == "one.txt two.txt elsewhere.txt" && s.Now.At == outside, "a file that's open already isn't opened twice");
            s.Files[1].Lines[0] = "Preamp: 22 dB"; s.Files[1].Step(null);
            s.Fresh().Lines.Add("# not saved yet \u2665"); s.Now.Step(null);
            s.Now = s.Files[0];
            s.Instant = false; s.Auto = true; s.ZoomX = 3.5; s.AtY = 12; s.Layout = 0x3F; s.Device = "default"; s.Channel = "LFE"; s.Frames = 4096;
            string plain = s.ToString(), full = s.ToString(true);

            var again = new ApoSession(folder, plugins, plain);
            Check(again.Files.Count == 3 && again.Now.Title == "one.txt" && !again.Files.Any(f => f.Changed) && again.ToString() == plain && !again.Instant && again.Auto && again.ZoomX == 3.5 && again.Layout == 0x3F && again.Frames == 4096, "your open files and how it's laid out are there again next time");
            // Equalizer APO was built in meanwhile: the sets are in another folder now
            string moved = Path.Combine(at, "moved");
            Directory.CreateDirectory(moved);
            foreach (string f in Directory.GetFiles(folder)) File.Copy(f, Path.Combine(moved, Path.GetFileName(f)), true);
            again = new ApoSession(moved, plugins, full);
            Check(again.Files.Count == 4 && again.Files[0].At == Path.Combine(moved, "one.txt") && again.Files[2].At == outside && again.Now == again.Files[0] && again.Recent.All(r => r.StartsWith(moved) || r == outside), "when the sets move to another folder, the open files move along");
            Check(again.Files[1].Changed && again.Files[1].Lines[0] == "Preamp: 22 dB" && File.ReadAllText(again.Files[1].At) == "Preamp: 2 dB" && again.Files[3].At == null && again.Files[3].Lines[0] == "# not saved yet \u2665", "and what wasn't saved yet is still there, and still not saved");
            again.Files[1].Undo();
            Check(again.Files[1].Lines[0] == "Preamp: 2 dB", "one step back is the saved file");

            File.Delete(Path.Combine(moved, "one.txt"));
            again = new ApoSession(moved, plugins, full.Replace("frames=4096", "frames=5").Replace("zoomx=3.5", "zoomx=9999") + "|draft=%%|nonsense|=|x=y");
            Check(again.Files.Count == 3 && again.Now != null && again.Frames == 128 && again.ZoomX == 30, "a file that's gone is left out, and nonsense is put right");
            for (int i = 0; i < 14; i++) again.Remember("C:\\" + i + ".txt");
            Check(again.Recent.Count == 10 && again.Recent[0] == "C:\\13.txt", "ten files used last are remembered");
            while (again.Files.Count > 0) again.Close(again.Files[0]);
            Check(again.Now == null, "every file can be closed");

            string key = @"Software\SovereignTest\zoom" + Process.GetCurrentProcess().Id;
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(key))
            {
                string nothing = ApoSession.TheirZoom(k);
                using (var z = k.CreateSubKey(@"Software\EqualizerAPO\Configuration Editor\analysis")) { z.SetValue("zoomX", "2"); z.SetValue("zoomY", "0.8869736180875035"); z.SetValue("scrollX", "182"); z.SetValue("scrollY", "172"); }
                again = new ApoSession(folder, plugins, "open=" + outside + ApoSession.TheirZoom(k));
                Check(nothing == "" && again.ZoomX == 2 && Within(again.ZoomY, 0.887, 0.0001) && again.AtX == 182 && again.AtY == 172 && again.Files.Count == 1, "the first time, the graph is zoomed the way Equalizer APO's editor was");
            }
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, false);

            var d = MadeUpDevices(null);
            Check(d[2].Matches("Studio") && d[2].Matches("nothing; mic studio") && d[2].Matches(" all ") && !d[2].Matches("desk") && d[2].Matches("Mic " + d[2].Guid) && !d[2].Matches("0003"), "\"Device:\" lines find the mic they mean");
            Check(string.Join(" ", ApoDevice.Names(8, 0x63F)) == "L R C LFE RL RR SL SR" && string.Join(" ", ApoDevice.Names(3, 0)) == "1 2 3" && ApoDevice.Find("SL", ApoDevice.Names(6, 0x3F)) == 4 && ApoDevice.Find("2", ApoDevice.Names(2, 3)) == 1 && ApoDevice.Find("X", ApoDevice.Names(2, 3)) == -1, "channels have the names Equalizer APO gives them");
        }

        // ------------------------------------------------------------ the graph
        static void EditorCurve(string folder, string plugins)
        {
            string file = Path.Combine(folder, "curve.txt");
            var mic = MadeUpDevices(null)[2];
            double? volume = 0;
            Func<string, string, ApoAnswer> run = (set, channel) =>
            {
                File.WriteAllText(file, set.Replace("|", "\r\n"));
                return ApoCurve.Of(new ApoAsk { File = file, Plugins = plugins, Device = mic, Channels = new List<string> { "L", "R" }, Channel = channel, Frames = 65536, Volume = volume });
            };
            Func<ApoAnswer, double, double> at = (a, hz) => a.Gain[(int)Math.Round(hz * 65536 / a.Rate)];
            var bad = new List<string>();
            // a set, then frequency and loudness in turn
            Action<string, double[]> is_ = (set, want) =>
            {
                var a = run(set, "L");
                for (int i = 0; i < want.Length; i += 2) if (!Within(at(a, want[i]), want[i + 1], Math.Abs(want[i + 1]) > 20 ? 0.7 : 0.08)) bad.Add(set + ": " + at(a, want[i]).ToString("0.00") + " dB at " + want[i] + " Hz, not " + want[i + 1]);
                if (a.Left.Count > 0) bad.Add(set + ": without " + string.Join(", ", a.Left));
            };
            is_("# nothing", new double[] { 20, 0, 1000, 0, 20000, 0 });
            is_("Preamp: -6 dB", new double[] { 20, -6, 20000, -6 });
            is_("Filter: ON PK Fc 1000 Hz Gain 6 dB Q 1", new double[] { 20, 0, 1000, 6, 23000, 0 });
            is_("Filter: ON PK Fc 1000 Hz Gain -6 dB BW Oct 1", new double[] { 1000, -6, 707, -3 });
            is_("Filter: ON LP Fc 1000 Hz", new double[] { 50, 0, 1000, -3.01, 4000, -24.5 });
            is_("Filter: ON HP Fc 1000 Hz", new double[] { 250, -24.1, 1000, -3.01, 20000, 0 });
            is_("Filter: ON BP Fc 1000 Hz Q 2", new double[] { 1000, 0 });
            is_("Filter: ON AP Fc 1000 Hz Q 2", new double[] { 100, 0, 1000, 0, 10000, 0 });
            is_("Filter: ON LSC Fc 1000 Hz Gain 6 dB", new double[] { 20, 6, 1000, 3, 20000, 0 });
            is_("Filter: ON HSC 12 dB Fc 1000 Hz Gain -6 dB", new double[] { 20, 0, 1000, -3, 20000, -6 });
            is_("Filter: ON LS 6 dB Fc 1000 Hz Gain 6 dB|Filter: ON PK Fc 50 Hz Gain 2 dB Q 8", new double[] { 50, 8 });
            is_("Filter: ON IIR Order 1 Coefficients 1 0 2 0", new double[] { 1000, -6.02 });
            is_("GraphicEQ: 100 -10; 1000 0; 10000 -20", new double[] { 50, -10, 100, -10, 1000, 0, 10000, -20, 18000, -20 });
            is_("Channel: R|Preamp: -10 dB|Channel: all|Preamp: -1 dB", new double[] { 1000, -1 });
            is_("Channel: R|Preamp: -10 dB|Channel: all|Copy: L=R R=L", new double[] { 1000, -10 });
            is_("Copy: MINE=0.5*L|Copy: L=MINE+-6dB*MINE", new double[] { 1000, -6.02 + 20 * Math.Log10(1 + Math.Pow(10, -0.3)) });
            is_("Device: Desk Speakers|Preamp: -10 dB|Device: all|Preamp: -1 dB", new double[] { 1000, -1 });
            is_("Device: Studio|Preamp: -10 dB", new double[] { 1000, -10 });
            is_("Stage: post-mix|Preamp: -10 dB|Stage: post-mix capture|Preamp: -1 dB", new double[] { 1000, -1 });
            is_("If: sampleRate == 44100|Preamp: -4 dB|ElseIf: sampleRate == 48000|Preamp: -8 dB|Else:|Preamp: -16 dB|EndIf:|Eval: g = -2|Preamp: `g * 3` dB", new double[] { 1000, -14 });
            File.WriteAllText(Path.Combine(folder, "inner.txt"), "Channel: L\r\nPreamp: -5 dB\r\nStage: post-mix\r\n");
            is_("Include: inner.txt|Preamp: -1 dB", new double[] { 1000, -6 });
            File.WriteAllText(Path.Combine(folder, "curve.txt"), "");
            is_("LoudnessCorrection: State 1 ReferenceLevel 0 ReferenceOffset 0 Attenuation 1.0", new double[] { 50, 0, 1000, 0 });
            Check(bad.Count == 0, "the graph shows what each kind of line does" + (bad.Count == 0 ? "" : ": " + string.Join("; ", bad)));

            volume = -20;
            var q = run("LoudnessCorrection: State 1 ReferenceLevel 0 ReferenceOffset 0 Attenuation 1.0", "L");
            Check(at(q, 30) > at(q, 1000) + 5 && at(q, 16000) > at(q, 1000) + 1, "with Windows quieter, loudness correction gives bass and treble more: " + at(q, 30).ToString("0.0") + " / " + at(q, 1000).ToString("0.0") + " / " + at(q, 16000).ToString("0.0"));
            var n = run("Filter: ON NO Fc 1000 Hz", "L");
            Check(n.Gain.Min() < -25 && Within(at(n, 100), 0), "a notch takes one tone out");
            double right = at(run("Channel: R|Preamp: -10 dB", "R"), 1000), top = run("Preamp: 4 dB", "L").Peak;
            Check(Within(right, -10) && Within(top, 4), "each channel has its own curve, and the highest point is the peak: " + right + " " + top);
            Check(run("Delay: 10 ms", "L").Late == 480 && run("Delay: 100 samples", "L").Late == 100 && run("# nothing", "L").Late == 0, "a delay is counted");
            Check(double.IsNegativeInfinity(run("Copy: L=0.0", "L").Peak), "silence is silence");

            Action<string, int, float[]> wave = (name, rate, w) =>
            {
                using (var f = new BinaryWriter(File.Create(Path.Combine(folder, name))))
                {
                    f.Write(Encoding.ASCII.GetBytes("RIFF")); f.Write(36 + w.Length * 2); f.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); f.Write(16); f.Write((short)1); f.Write((short)1); f.Write(rate); f.Write(rate * 2); f.Write((short)2); f.Write((short)16);
                    f.Write(Encoding.ASCII.GetBytes("data")); f.Write(w.Length * 2); foreach (float x in w) f.Write((short)(x * 32768));
                }
            };
            wave("room.wav", 48000, new[] { 0, 0, 0.5f, 0 }); wave("other.wav", 44100, new[] { 0.5f, 0 });
            var room = run("Convolution: room.wav", "L");
            Check(Within(at(room, 1000), -6.02) && Within(at(room, 15000), -6.02) && room.Late == 2, "a recorded room is used: " + at(room, 1000) + " " + at(room, 15000) + " " + room.Late);
            string left = string.Join("; ", run("Convolution: other.wav|Convolution: gone.wav|Convolution: inner.txt|Include: gone.txt|VSTPlugin: Library Gone.dll|Preamp: -2 dB", "L").Left);
            Check(left == "other.wav (made for 44100 Hz); gone.wav (not found); inner.txt (only .wav files); gone.txt (not found); Gone (not found)", "what can't be in the graph is named: " + left);
            Check(Within(at(run("Include: curve.txt|# |Preamp: -0.01 dB", "L"), 1000), -1.01, 0.05), "a file that includes itself ends");
            File.WriteAllText(file, "Preamp: 1 dB");
            Check(ApoCurve.Of(new ApoAsk { File = file, Plugins = plugins, Device = mic, Channels = new List<string> { "L" }, Channel = "L", Frames = 1024, Stop = () => true }) == null, "a graph nobody waits for any more is given up");
        }

        // ------------------------------------------------------------ the page
        static List<MenuItem> MenuOf(ApoEditor ed, string name)
        {
            var top = ed.menu.Items.Cast<MenuItem>().First(m => ((string)m.Header).Replace("_", "") == name);
            top.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, top));
            return top.Items.OfType<MenuItem>().ToList();
        }
        static void Pick(MenuItem m) { if (m.IsCheckable) m.IsChecked = !m.IsChecked; m.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, m)); }
        static void Pick(ApoEditor ed, string menu, string item) { var m = MenuOf(ed, menu).First(x => (string)x.Header == item); if (!m.IsEnabled) throw new Exception(item + " can't be picked"); Pick(m); }
        static Window Aside(UIElement content)
        {
            var w = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Left = -9000, Top = -9000, Width = 1300, Height = 900, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false, Content = content };
            w.Show(); w.UpdateLayout();
            return w;
        }

        static void EditorRows(string folder, string plugins)
        {
            string main = Path.Combine(folder, "main.txt"), other = Path.Combine(folder, "other.txt");
            File.WriteAllText(Path.Combine(plugins, "Have.dll"), "not a plugin");
            File.WriteAllText(other, "Preamp: -1 dB");
            string bands = "GraphicEQ: " + string.Join("; ", ApoLine.Bands15.Select(b => b + " 0"));
            var all = new[]
            {
                "# My own words", "Preamp: 3 dB", "Filter: ON PK Fc 100 Hz Gain 0 dB Q 10", "Delay: 5 ms", "Channel: L", "Copy: L=R", bands, "Include: other.txt", "Stage: capture", "Device: all", "Convolution: room.wav",
                "LoudnessCorrection: State 1 ReferenceLevel 0 ReferenceOffset 0 Attenuation 1.0", "VSTPlugin: Library Have.dll", "Nonsense: 5", ""
            };
            File.WriteAllText(main, string.Join("\n", all));
            byte[] came = File.ReadAllBytes(main);
            var s = new ApoSession(folder, plugins, "open=" + main);
            ApoEditor ed = null; Window w = null; int kept = 0; string wrong = null, asked = null; bool yes = true;
            Ui(() =>
            {
                ed = new ApoEditor(s, "") { Keep = () => kept++, Wrong = (a, b) => wrong = a + ": " + b, Ask = (a, b, c, d, act) => { asked = a; if (yes) act(); } };
                w = Aside(ed);
            });
            Func<int, ApoRow> row = i => ed.Rows.ElementAt(i);
            Func<string> lines = () => string.Join("|", s.Now.Lines);
            Func<string> disk = () => { ed.SaveNow(); return File.ReadAllText(s.Now.At).Replace("\r\n", "|"); };
            try
            {
                Ui(() =>
                {
                    string plain = string.Join(",", ed.Rows.Where(r => r.Body == null).Select(r => r.At));
                    Check(ed.Rows.Count() == all.Length && plain == "0,13,14" && ed.Rows.Select(r => r.Text).SequenceEqual(all), "every line is a row, and only words it doesn't know stay words: " + plain);
                    ed.SaveNow();
                    Check(File.ReadAllBytes(main).SequenceEqual(came), "opening a set changes nothing in it");

                    // ---- knobs and numbers
                    var dial = Under<ApoDial>(row(1)).First(); var spin = Under<ApoSpin>(row(1)).First();
                    for (int v = 30; v >= -50; v -= 5) dial.Set(v);
                    Check(s.Now.Lines[1] == "Preamp: -5 dB" && Within(spin.Value, -5, 1e-9) && disk().Contains("|Preamp: -5 dB|"), "turning the knob changes the number, the line and the file: " + s.Now.Lines[1]);
                    Pick(ed, "Edit", "Undo");
                    Check(s.Now.Lines[1] == "Preamp: 3 dB" && disk().Contains("|Preamp: 3 dB|") && Under<ApoSpin>(row(1)).First().Value == 3, "and it's one step back");
                    Under<ApoSpin>(row(1)).First().Set(7.25);
                    Check(s.Now.Lines[1] == "Preamp: 7.25 dB" && Under<ApoDial>(row(1)).First().Value == 72, "the number turns the knob");
                    row(1).Power.Press();
                    bool off = s.Now.Lines[1] == "# Preamp: 7.25 dB" && !row(1).Body.IsEnabled && disk().Contains("|# Preamp: 7.25 dB|");
                    row(1).Power.Press();
                    Check(off && s.Now.Lines[1] == "Preamp: 7.25 dB" && row(1).Body.IsEnabled, "the power button switches a line off and on");

                    // ---- a filter, and every kind it can become
                    var type = Under<ApoCombo>(row(2)).First(c => System.Windows.Automation.AutomationProperties.GetName(c) == "Filter");
                    var became = new List<string>();
                    for (int i = 1; i < 8; i++) { type.SelectedIndex = i; w.UpdateLayout(); became.Add(s.Now.Lines[2].Substring(8)); if (ApoBand.Of("Filter", s.Now.Lines[2].Substring(7)) == null || (int)ApoBand.Of("Filter", s.Now.Lines[2].Substring(7)).Shape != i) Check(false, "a filter became something else: " + s.Now.Lines[2]); }
                    type.SelectedIndex = 0;
                    Check(s.Now.Lines[2] == "Filter: ON PK Fc 100 Hz Gain 0 dB Q 10" && became[0] == "ON LP Fc 100 Hz" && became[3].StartsWith("ON LS") && became.Distinct().Count() == 7, "a filter can become every other kind and back: " + string.Join("; ", became));
                    var knobs = Under<ApoSpin>(row(2)).ToList();
                    knobs[0].Set(2500); knobs[1].Set(-4.5); knobs[2].Set(1.41);
                    Check(s.Now.Lines[2] == "Filter: ON PK Fc 2500 Hz Gain -4.5 dB Q 1.41", "its three numbers: " + s.Now.Lines[2]);
                    var wide = Under<ApoCombo>(row(2)).First(c => System.Windows.Automation.AutomationProperties.GetName(c) == "Kind of width");
                    wide.SelectedIndex = 1;
                    Check(s.Now.Lines[2].StartsWith("Filter: ON PK Fc 2500 Hz Gain -4.5 dB BW Oct 1.00") && Within(ApoBand.QOfOctaves(ApoBand.OctavesOfQ(1.41)), 1.41, 1e-9), "as octaves it stays just as wide: " + s.Now.Lines[2]);

                    var ms = Under<ApoCombo>(row(3)).First();
                    ms.SelectedIndex = 1;
                    Check(s.Now.Lines[3] == "Delay: 5 samples", "a delay in samples: " + s.Now.Lines[3]);
                    Under<ApoTiles>(row(4)).First().Press("R");
                    Check(s.Now.Lines[4] == "Channel: L R", "a channel more: " + s.Now.Lines[4]);

                    // ---- as text
                    row(0).EditText(true); w.UpdateLayout();
                    row(0).Raw.Text = "Preamp: 1 dB";
                    row(0).EditText(false); w.UpdateLayout();
                    Check(s.Now.Lines[0] == "Preamp: 1 dB" && row(0).Body != null && Under<ApoDial>(row(0)).Any(), "a line typed as text gets its knob right away");

                    // ---- adding, removing, copying, moving
                    int had = s.Now.Lines.Count;
                    var adds = ApoEditor.Adds.Where(a => a.Contains("|")).Select(a => a.Split('|')[1]).ToList();
                    var menu = ed.AddMenu(ed, line => ed.Insert(s.Now.Lines.Count, new[] { line }));
                    var items = menu.Items.OfType<MenuItem>().SelectMany(m => m.Items.Count > 0 ? m.Items.OfType<MenuItem>() : new[] { m }).ToList();
                    foreach (var m in items) Pick(m);
                    w.UpdateLayout();
                    string odd = string.Join("; ", ed.Rows.Skip(had).Where(r => r.Body == null && r.Text != "# ").Select(r => r.Text));
                    Check(items.Count == adds.Count && s.Now.Lines.Skip(had).SequenceEqual(adds) && odd == "", "everything in the + list can be added and has its own row (" + adds.Count + " kinds)" + (odd == "" ? "" : ": not " + odd));
                    for (int i = 0; i < adds.Count; i++) Pick(ed, "Edit", "Undo");
                    Check(s.Now.Lines.Count == had && ed.Rows.Count() == had, "and taken back one by one");

                    string before = lines();
                    ed.picked.Clear(); ed.picked.Add(row(1)); ed.picked.Add(row(3)); ed.Mark();
                    string a1 = s.Now.Lines[1], a3 = s.Now.Lines[3];
                    Pick(ed, "Edit", "Copy");
                    ed.picked.Clear(); ed.picked.Add(row(8));
                    Pick(ed, "Edit", "Paste");
                    Check(s.Now.Lines[9] == a1 && s.Now.Lines[10] == a3 && s.Now.Lines.Count == had + 2 && ed.picked.Count == 2, "copied lines go in below the one that's picked");
                    Pick(ed, "Edit", "Delete");
                    Check(lines() == before && ed.picked.Count == 0, "and are deleted again");
                    ed.picked.Add(row(1)); ed.picked.Add(row(2)); ed.Mark();
                    string two = s.Now.Lines[1] + "|" + s.Now.Lines[2];
                    ed.MoveTo(5);
                    Check(s.Now.Lines[3] + "|" + s.Now.Lines[4] == two && s.Now.Lines.Count == had && ed.Rows.Select(r => r.Text).SequenceEqual(s.Now.Lines) && ed.Rows.Select(r => r.At).SequenceEqual(Enumerable.Range(0, had)), "pulled rows land where you drop them");
                    Pick(ed, "Edit", "Undo");
                    Pick(ed, "Edit", "Select all");
                    bool every = ed.picked.Count == had;
                    Pick(ed, "Edit", "Cut");
                    bool none = s.Now.Lines.Count == 0 && !ed.Rows.Any();
                    Pick(ed, "Edit", "Paste");
                    Check(every && none && lines() == before, "all of it cut out and put back is the same");
                    Click(row(0).MinusBtn);
                    Check(s.Now.Lines.Count == had - 1, "the minus takes its line out");
                    Pick(ed, "Edit", "Undo");

                    // ---- another program writes the file
                    ed.SaveNow();
                    File.WriteAllText(main, "Preamp: 1 dB\r\nPreamp: -12 dB\r\n");
                    ed.LookOutside();
                    Check(lines() == "Preamp: 1 dB|Preamp: -12 dB|" && ed.Rows.Count() == 3, "a change from outside is there without opening it again");

                    // ---- files and tabs
                    File.WriteAllText(main, "Include: other.txt\r\nPreamp: 0 dB");
                    ed.LookOutside(); w.UpdateLayout();
                    Click(Under<Button>(row(0)).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Open file in editor"));
                    Func<string> tabs = () => string.Join(" ", Part<StackPanel>(ed, "tabs").Children.OfType<ApoTabHead>().Select(t => System.Windows.Automation.AutomationProperties.GetName(t) + (Under<TextBlock>(t).Concat(t.Children.OfType<TextBlock>()).First().Text.EndsWith("*") ? "*" : "") + (t.File == s.Now ? "!" : "")));
                    w.UpdateLayout();
                    Check(tabs() == "main.txt other.txt!" && lines() == "Preamp: -1 dB", "the arrow on an Include row opens that file: " + tabs());
                    Click(ed.instant); ed.instant.IsChecked = false; s.Instant = false;
                    Under<ApoSpin>(row(0)).First().Set(-2);
                    bool star = tabs() == "main.txt other.txt*!" && File.ReadAllText(other) == "Preamp: -1 dB";
                    Pick(ed, "File", "Save");
                    Check(star && tabs() == "main.txt other.txt!" && File.ReadAllText(other) == "Preamp: -2 dB", "without Instant mode a star says it isn't saved, and Save saves it");
                    Under<ApoSpin>(row(0)).First().Set(-3);
                    yes = false; ed.Close(s.Now); bool stays = s.Files.Count == 2 && asked == "Close without saving?";
                    yes = true; ed.Close(s.Now);
                    Check(stays && tabs() == "main.txt!" && File.ReadAllText(other) == "Preamp: -2 dB", "closing one that isn't saved asks first");
                    Pick(ed, "File", "New"); ed.Insert(0, new[] { "Preamp: 5 dB" });
                    Check(tabs() == "main.txt Unsaved*!" && ed.Rows.Count() == 1, "a new one starts empty: " + tabs());
                    ed.Close(s.Now);
                    ed.Open(Path.Combine(folder, "not there.txt"));
                    Check(wrong != null && wrong.StartsWith("That file didn't open") && tabs() == "main.txt!", "a file that isn't there says so");

                    // ---- the two lists above
                    string devices = string.Join("; ", ed.device.Items.Cast<ComboBoxItem>().Select(i => (string)i.Content));
                    Check(devices == "Default (Headset Earphone - Wireless Headset); Playback devices:; Capture devices:; Microphone - Studio Mic" && ed.Device.Name == "Studio Mic", "the device list: " + devices);
                    Check(string.Join("; ", ed.layout.Items.Cast<ComboBoxItem>().Select(i => (string)i.Content)) == "From device (Stereo); Mono; Stereo; Quadraphonic; Surround; 5.1; 5.1 Surround; 7.1 Surround" && ed.layout.SelectedIndex == 0, "the channel list has all eight");
                    ed.layout.SelectedIndex = 5;
                    string six = string.Join(" ", ed.channel.Items.Cast<ComboBoxItem>().Select(i => (string)i.Content));
                    Check(six == "L R C LFE RL RR" && s.Layout == 0x3F, "with 5.1 there are six: " + six);
                    ed.device.SelectedIndex = 0;
                    Check(!ed.Device.Capture && s.Device == "default" && ed.layout.SelectedIndex == 0, "another device brings its own channels");

                    // ---- View, and back to how it was
                    int saves = kept;
                    Pick(ed, "View", "Toolbar"); Pick(ed, "View", "Analysis panel"); w.UpdateLayout();
                    bool gone = !Part<FrameworkElement>(ed, "bar").IsVisible && !ed.plot.IsVisible && !s.Bar && !s.Panel && kept > saves;
                    Pick(ed, "Settings", "Reset how this page looks"); w.UpdateLayout();
                    Check(gone && Part<FrameworkElement>(ed, "bar").IsVisible && ed.plot.IsVisible && s.Instant && ed.instant.IsChecked == true && ed.Device.Name == "Studio Mic", "parts of the page can be hidden, and Reset brings them back");
                    ed.Show(new ApoAnswer { Rate = 48000, Gain = new float[512], Peak = -31.9, Late = 454, Init = 83, Cpu = 2.5, Left = { "Gone (not found)" } });
                    Check(ed.peak.Text == "-31.9 dB" && ed.late.Text == "9.5 ms (454 s.)" && ed.start.Text == "83.0 ms" && ed.cpu.Text == "2.5 % (one core)" && ed.left.Text == "Not in the graph: Gone (not found)", "the four numbers under the graph");

                    // ---- a page this small still keeps room for the lines
                    w.Width = 660; w.Height = 560; s.High = 800; w.UpdateLayout();
                    Check(ed.scroll.ActualHeight >= 60 && ed.device.TranslatePoint(new Point(0, 0), ed).X > 0 && ed.layout.TranslatePoint(new Point(ed.layout.ActualWidth, 0), ed).X <= ed.ActualWidth, "in a small window the lines, both lists and the graph still fit");
                    w.Close();
                });
            }
            finally { Ui(() => { if (w.IsVisible) w.Close(); }); }
            Check(!PluginHost.Live && PluginHost.Started == 0, "no plugin was started for any of this");
        }

        // ------------------------------------------------------------ plugins
        /// <summary>
        /// A plugin for the tests. Its .dll is a few lines of glue (made by a tool that comes with Windows' .NET) that call Make in
        /// whichever process loads it, so the helper really loads a file, and it can behave badly on purpose.
        /// </summary>
        class Pretend
        {
            public static int Alive;
            static readonly List<Pretend> all = new List<Pretend>();      // Windows calls into them, so they mustn't be tidied away
            readonly string kind;
            readonly Vst.HostCall host;
            readonly Vst.Dispatch dispatch; readonly Vst.Work work, add; readonly Vst.SetKnob set; readonly Vst.GetKnob get;
            readonly IntPtr at, rect, block;
            readonly float[] knobs = { 0.5f, 0.25f };
            int idle;
            public static string Said = "";

            public Pretend(IntPtr h, string kind)
            {
                this.kind = kind;
                host = (Vst.HostCall)Marshal.GetDelegateForFunctionPointer(h, typeof(Vst.HostCall));
                dispatch = Do; add = (e, i, o, n) => Run(i, o, n, true); work = (e, i, o, n) => Run(i, o, n, false); set = (e, i, v) => knobs[i] = v; get = (e, i) => knobs[i];
                at = Marshal.AllocHGlobal(200); rect = Marshal.AllocHGlobal(8); block = Marshal.AllocHGlobal(8);
                for (int i = 0; i < 200; i++) Marshal.WriteByte(at, i, 0);
                Marshal.WriteInt32(at, 0, 0x56737450);
                Action<int, Delegate> put = (o, d) => Marshal.WriteIntPtr(at, o, Marshal.GetFunctionPointerForDelegate(d));
                put(8, dispatch); put(16, add); put(24, set); put(32, get);
                if (kind != "Adds") put(120, work);
                int flags = (kind == "Adds" ? 0 : 16) | (kind == "Block" ? 32 : 0) | (kind == "Blind" ? 0 : 1);
                foreach (var x in new[] { 44, 2, 48, 2, 52, 2, 56, flags }.Select((v, i) => new { v, i }).GroupBy(x => x.i / 2)) Marshal.WriteInt32(at, x.First().v, x.Last().v);
                foreach (var x in new[] { 0, 0, 120, 200 }.Select((v, i) => new { v, i })) Marshal.WriteInt16(rect, x.i * 2, (short)x.v);
                all.Add(this);
                Alive++;
            }
            /// <summary>What the .dll calls: its one function, the way every plugin of this kind has it.</summary>
            static IntPtr Make(IntPtr host, string kind)
            {
                if (kind == "Dies") { Process.GetCurrentProcess().Kill(); Thread.Sleep(Timeout.Infinite); }
                if (kind == "Stuck") Thread.Sleep(Timeout.Infinite);
                return new Pretend(host, kind).at;
            }
            void Run(IntPtr ins, IntPtr outs, int n, bool adds)
            {
                var x = new float[n]; var y = new float[n];
                for (int c = 0; c < 2; c++)
                {
                    Marshal.Copy(Marshal.ReadIntPtr(ins, c * 8), x, 0, n); Marshal.Copy(Marshal.ReadIntPtr(outs, c * 8), y, 0, n);
                    for (int i = 0; i < n; i++) y[i] = x[i] * knobs[0] + (adds ? y[i] : 0);
                    Marshal.Copy(y, 0, Marshal.ReadIntPtr(outs, c * 8), n);
                }
            }
            IntPtr Do(IntPtr effect, int op, int index, IntPtr value, IntPtr data, float opt)
            {
                Action<string> text = s => { var b = Encoding.ASCII.GetBytes(s + "\0"); Marshal.Copy(b, 0, data, b.Length); };
                switch (op)
                {
                    case 1: Alive--; break;
                    case 8: text(index == 0 ? "Volume" : "Two Words"); break;
                    case 45: text("Pretend " + kind); return new IntPtr(1);
                    case 13: Marshal.WriteIntPtr(data, rect); return new IntPtr(1);
                    case 19:      // its panel is open: after a moment someone turns a knob
                        if (++idle == 5) { knobs[0] = 0.75f; host(at, 0, 0, IntPtr.Zero, IntPtr.Zero, 0.75f); }
                        break;
                    case 23: Marshal.Copy(knobs.SelectMany(BitConverter.GetBytes).ToArray(), 0, block, 8); Marshal.WriteIntPtr(data, block); return new IntPtr(8);
                    case 24: if (value.ToInt64() == 8) { var b = new byte[8]; Marshal.Copy(data, b, 0, 8); knobs[0] = BitConverter.ToSingle(b, 0); knobs[1] = BitConverter.ToSingle(b, 4); } break;
                    case 71:
                        IntPtr p = Marshal.AllocHGlobal(256);
                        for (int i = 0; i < 256; i++) Marshal.WriteByte(p, i, 0);
                        host(at, 33, 0, IntPtr.Zero, p, 0);
                        Said = Marshal.PtrToStringAnsi(p) + " " + host(at, 1, 0, IntPtr.Zero, IntPtr.Zero, 0) + " " + host(at, 16, 0, IntPtr.Zero, IntPtr.Zero, 0) + " " + host(at, 4, 0, IntPtr.Zero, IntPtr.Zero, 0) + host(at, 4, 1, IntPtr.Zero, IntPtr.Zero, 0);
                        Marshal.FreeHGlobal(p);
                        break;
                }
                return IntPtr.Zero;
            }
        }
        static IntPtr MakePretend(IntPtr host, string kind) { return (IntPtr)typeof(Pretend).GetMethod("Make", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).Invoke(null, new object[] { host, kind }); }

        /// <summary>The glue .dll for one kind of pretend plugin.</summary>
        static bool PretendFile(string path, string kind)
        {
            string tool = Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "ilasm.exe"), il = Path.ChangeExtension(path, ".il");
            if (!File.Exists(tool)) return false;
            File.WriteAllText(il, (@"
.assembly extern mscorlib { .publickeytoken = (B7 7A 5C 56 19 34 E0 89) .ver 4:0:0:0 }
.assembly '#' { }
.module '#.dll'
.corflags 0
.vtfixup [1] int64 fromunmanaged at VT_01
.data VT_01 = int64(0)
.class public abstract sealed P extends [mscorlib]System.Object
{
  .method public static native int Main(native int host) cil managed
  {
    .vtentry 1 : 1
    .export [1] as VSTPluginMain
    .maxstack 8
    call class [mscorlib]System.Reflection.Assembly [mscorlib]System.Reflection.Assembly::GetEntryAssembly()
    ldstr 'Sovereign.SelfCheck'
    callvirt instance class [mscorlib]System.Type [mscorlib]System.Reflection.Assembly::GetType(string)
    ldstr 'MakePretend'
    ldc.i4 40
    callvirt instance class [mscorlib]System.Reflection.MethodInfo [mscorlib]System.Type::GetMethod(string, valuetype [mscorlib]System.Reflection.BindingFlags)
    ldnull
    ldc.i4.2
    newarr [mscorlib]System.Object
    dup
    ldc.i4.0
    ldarg.0
    box [mscorlib]System.IntPtr
    stelem.ref
    dup
    ldc.i4.1
    ldstr '#'
    stelem.ref
    callvirt instance object [mscorlib]System.Reflection.MethodBase::Invoke(object, object[])
    unbox.any [mscorlib]System.IntPtr
    ret
  }
}").Replace("ldstr '", "ldstr \"").Replace("'\r\n    ", "\"\r\n    ").Replace("'\n    ", "\"\n    ").Replace("#", kind));
            using (var p = Process.Start(new ProcessStartInfo(tool, "/nologo /quiet /dll /pe64 /x64 \"/out=" + path + "\" \"" + il + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
            {
                string says = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0) Say("  " + says);
                return p.ExitCode == 0 && File.Exists(path);
            }
        }

        static bool Until(Func<bool> yes, int ms) { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < ms) { if (yes()) return true; Thread.Sleep(20); } return yes(); }

        static void EditorPlugins(string at, string folder, string plugins)
        {
            Func<string, string> dll = n => Path.Combine(plugins, n + ".dll");
            foreach (string kind in new[] { "Gain", "Adds", "Block", "Blind", "Dies", "Stuck" })
                if (!PretendFile(dll(kind), kind)) { Check(false, "the pretend plugin " + kind + " couldn't be made"); return; }

            // ---- one plugin, used directly (these behave)
            string wrong;
            foreach (string kind in new[] { "Gain", "Block" })
            {
                var v = Vst.Open(dll(kind), 2, out wrong);
                if (v == null) { Check(false, kind + " didn't open: " + wrong + " " + Vst.Why); return; }
                var p = new ApoPlugin { Library = kind + ".dll" };
                v.Get(p);
                string first = p.ToString();
                var to = ApoPlugin.Of(kind == "Gain" ? "Library Gain.dll \"Two Words\" 0.5 Volume 0.125" : "Library Block.dll ChunkData \"" + Convert.ToBase64String(new[] { 0.125f, 0.5f }.SelectMany(BitConverter.GetBytes).ToArray()) + "\"");
                string want = to.ToString();
                v.Set(to); v.Get(to);
                Check(v.Name == "Pretend " + kind && v.Ins == 2 && v.Outs == 2 && v.HasPanel && to.ToString() == want && first != want, kind + (kind == "Gain" ? ": its knobs by name are set and read back in the same order" : ": its settings as one block go in and out") + ": " + want);
                v.Ready(44100, 512); v.Start(); v.Dispose(); v.Dispose();
                Check(Pretend.Said == "Equalizer APO 2400 44100 00" && Pretend.Alive == 0, "it hears what Equalizer APO would tell it, and is closed again: " + Pretend.Said);
            }
            Func<string, string> cant = path => { string what; var v = Vst.Open(path, 1, out what); if (v != null) v.Dispose(); return what; };
            string sys = Environment.GetFolderPath(Environment.SpecialFolder.System), sys32 = Environment.GetFolderPath(Environment.SpecialFolder.SystemX86);
            Check(cant("") == Vst.NoFile && cant(dll("Nope")) == Vst.Missing && cant(dll("Have")) == Vst.NotLoaded && cant(Path.Combine(sys32, "version.dll")) == Vst.Wrong64 && cant(Path.Combine(sys, "version.dll")) == Vst.NoEntry, "a file that isn't a plugin says what's wrong with it");

            // ---- in the graph
            var mic = MadeUpDevices(null)[2];
            string file = Path.Combine(folder, "plugs.txt");
            Func<string, int, ApoAsk> ask = (set, channels) =>
            {
                File.WriteAllText(file, set.Replace("|", "\r\n"));
                return new ApoAsk { File = file, Plugins = plugins, Device = mic, Channels = ApoDevice.Names(channels, channels == 2 ? 3u : 0x3Fu), Channel = "L", Frames = 4096, Volume = 0 };
            };
            Func<ApoAnswer, double> db = a => a.Gain[100];
            Check(Within(db(ApoCurve.Of(ask("VSTPlugin: Library Gain.dll Volume 0.25", 2))), -12.04) && Within(db(ApoCurve.Of(ask("VSTPlugin: Library Adds.dll Volume 0.25", 2))), -12.04) && Pretend.Alive == 0, "the sound goes through a plugin, also one of the old kind that only adds");
            Check(Within(db(ApoCurve.Of(ask("VSTPlugin: Library Gain.dll|Channel: R|VSTPlugin: Library Gain.dll|Channel: all|Copy: L=R", 2))), -12.04) && Within(db(ApoCurve.Of(ask("VSTPlugin: Library Gain.dll|Copy: L=RR", 6))), -6.02) && Pretend.Alive == 0, "on the channels it's meant for, and with six channels on all of them");

            // ---- the helper process
            PluginHost.Live = true; PluginHost.Patience = 3000;
            Func<string, string> named = path =>
            {
                string got = null;
                PluginHost.Name(path, (t, x) => got = x ?? t);
                return Until(() => got != null, 20000) ? got : "no answer";
            };
            Func<ApoAsk, ApoAnswer> draw = q => { ApoAnswer got = null; PluginHost.Curve(q, a => got = a); Until(() => got != null, 25000); return got ?? new ApoAnswer { Wrong = "no answer", Gain = new float[200] }; };
            Check(named(dll("Gain")) == "Pretend Gain" && named(dll("Have")) == Vst.NotLoaded && PluginHost.Started == 1 && Pretend.Alive == 0, "a helper reads the names, so no plugin runs inside Sovereign");
            Check(named(dll("Dies")) == Vst.Crashed && named(dll("Block")) == "Pretend Block" && PluginHost.Started == 2, "one that crashes takes only the helper with it, and the next is read by a new one");
            var clock = Stopwatch.StartNew();
            string stuck = named(dll("Stuck"));
            Check(stuck == Vst.Crashed && clock.ElapsedMilliseconds < 9000 && named(dll("Adds")) == "Pretend Adds", "one that hangs is given up after a while (" + clock.ElapsedMilliseconds / 1000.0 + " s, set to 3 here)");
            Check(named(dll("Dies")) == Vst.Crashed && PluginHost.Started == 3, "and isn't tried again each time");
            var c = draw(ask("VSTPlugin: Library Dies.dll|VSTPlugin: Library Gain.dll Volume 0.25|VSTPlugin: Library Stuck.dll", 2));
            Check(c.Wrong == null && Within(db(c), -12.04) && string.Join("; ", c.Left) == "Dies (it crashed or hung); Stuck (it crashed or hung)" && PluginHost.Started == 3, "the graph has everything but those two, and says so: " + (c.Wrong ?? string.Join("; ", c.Left)));
            PluginHost.Forgive(dll("Dies"));
            c = draw(ask("VSTPlugin: Library Dies.dll|Preamp: -3 dB", 2));
            Check(c.Wrong == null && Within(db(c), -3) && c.Left.Count == 1, "one that crashes while the graph is drawn: the graph comes without it");
            Part2<Process>(typeof(PluginHost), "helper").Kill();
            c = draw(ask("Preamp: -4 dB", 2));
            Check(c.Wrong == null && Within(db(c), -4), "a helper that's gone is replaced");
            int answers = 0; double last = 0;
            var q1 = ask("Preamp: -5 dB", 2); q1.Frames = 1048576;
            for (int i = 0; i < 6; i++) PluginHost.Curve(q1, a => { answers++; last = a.Gain[9]; });
            Until(() => answers > 0, 20000); Thread.Sleep(300);
            Check(answers == 1 && Within(last, -5), "turning a knob fast only draws the newest graph");
            PluginHost.Stop();
            Check(Part2<Process>(typeof(PluginHost), "helper") == null, "and it ends with the page");

            // ---- its own panel, out of sight
            var values = new List<string>(); string closed = null; bool ended = false; PluginPanel panel = null;
            Action<string, bool> open = (name, auto) => Ui(() =>
            {
                values.Clear(); closed = null; ended = false;
                panel = PluginPanel.Open(null, dll(name), "Library " + name + ".dll Volume 0.5 \"Two Words\" 0.25", auto);
                panel.Changed = v => values.Add(v); panel.Wrong = x => closed = x; panel.Ended = () => ended = true;
            });
            open("Gain", true);
            bool moved = Until(() => values.Contains("Library Gain.dll Volume 0.75 \"Two Words\" 0.25"), 20000);
            var process = Part<Process>(panel, "p"); int pid = process.Id;
            Ui(() => panel.Close());
            Func<int, bool> running = id => { try { using (var p = Process.GetProcessById(id)) return !p.HasExited; } catch (ArgumentException) { return false; } };
            Check(moved && ended && closed == null && Until(() => !running(pid), 6000), "a plugin's panel opens in its own process, a knob turned in it changes the line, and it ends when you close it: " + string.Join("; ", values));
            open("Gain", false);
            Until(() => Part<bool>(panel, "shown"), 20000); Thread.Sleep(700);
            bool quiet = values.Count == 0;
            Part<Process>(panel, "p").Kill();
            Check(quiet && Until(() => ended, 6000) && closed != null && closed.StartsWith("The plugin crashed"), "without \"Apply automatically\" nothing changes by itself, and a crash says so");
            open("Blind", false); bool blind = Until(() => ended, 20000) && closed == "This plugin has no panel of its own.";
            open("Dies", false); bool dies = Until(() => ended, 20000) && closed == Vst.Crashed;
            open("Stuck", false); pid = Part<Process>(panel, "p").Id; bool hangs = Until(() => ended, 20000) && closed == "The plugin didn't open its panel in time." && Until(() => !running(pid), 2000);
            Check(blind && dies && hangs, "no panel, a crash and a plugin that hangs each say what happened" + (blind && dies && hangs ? "" : ": " + blind + " " + dies + " " + hangs + " " + closed));

            // ---- from a row on the page
            File.WriteAllText(file, "VSTPlugin: Library Gain.dll Volume 0.5 \"Two Words\" 0.25\r\nVSTPlugin: Library Dies.dll\r\n# VSTPlugin: Library Block.dll");
            File.WriteAllText(Path.Combine(folder, "config.txt"), "Include: plugs.txt");
            var s = new ApoSession(folder, plugins, "open=" + file + "|auto=1");
            ApoEditor ed = null; Window w = null;
            Ui(() => { ed = new ApoEditor(s, ""); w = Aside(ed); });
            try
            {
                Func<int, string> says = i => Ui2(() => Words(ed.Rows.ElementAt(i)));
                Func<int, Button> opens = i => Under<Button>(ed.Rows.ElementAt(i)).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Open panel");
                bool names = Until(() => says(0).Contains("Pretend Gain") && says(1).Contains(Vst.Crashed) && says(2).Contains("Pretend Block"), 20000);
                Check(names && Ui2(() => opens(0).IsEnabled && !opens(1).IsEnabled), "each row shows its plugin's name or what's wrong with it: " + says(0) + " / " + says(1) + " / " + says(2));
                Check(Until(() => Ui2(() => ed.peak.Text) == "-6.0 dB", 20000) && Ui2(() => ed.left.Text) == "Not in the graph: Dies (it crashed or hung)", "the graph follows: " + Ui2(() => ed.peak.Text + " " + ed.left.Text));
                Ui(() => Click(opens(0)));
                bool changed = Until(() => Ui2(() => s.Now.Lines[0]) == "VSTPlugin: Library Gain.dll Volume 0.75 \"Two Words\" 0.25", 20000);
                bool covered = Ui2(() => Part<Border>(ed, "cover").Visibility == Visibility.Visible);
                Ui(() => Part<PluginPanel>(ed, "plugin").Close());
                Check(changed && covered && Ui2(() => Part<Border>(ed, "cover").Visibility != Visibility.Visible) && Ui2(() => { ed.SaveNow(); return File.ReadAllText(file); }).StartsWith("VSTPlugin: Library Gain.dll Volume 0.75 "), "Open panel changes the line and the file while you turn its knobs");
                Check(Until(() => Ui2(() => ed.peak.Text) == "-2.5 dB", 20000), "and the graph: " + Ui2(() => ed.peak.Text));
                Ui(() => Pick(ed, "Edit", "Undo"));
                Check(Ui2(() => s.Now.Lines[0]) == "VSTPlugin: Library Gain.dll Volume 0.5 \"Two Words\" 0.25", "one step back puts the knob back");
            }
            finally { Ui(() => w.Close()); }
        }
        static T Part2<T>(Type t, string name) { return (T)t.GetField(name, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).GetValue(null); }
    }
}
