using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace Sovereign
{
    // Self-test: mic sets, on a made-up Equalizer APO folder. The real one is never opened for writing here.
    static partial class SelfCheck
    {
        /// <summary>A folder like Equalizer APO's: its config with one set on and others off, sets of someone's own, and an example.</summary>
        internal static string MicSetFolder(string at)
        {
            string folder = Path.Combine(at, "config");
            Directory.CreateDirectory(folder);
            foreach (string f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)) File.Delete(f);
            Directory.CreateDirectory(Path.Combine(at, "VSTPlugins"));
            File.WriteAllText(Path.Combine(at, "VSTPlugins", "Have.dll"), "");
            File.WriteAllText(Path.Combine(folder, "config.txt"), "# Include: Old one.txt\r\n# Preamp: 20 dB\r\nInclude: My set.txt");
            File.WriteAllText(Path.Combine(folder, "My set.txt"), "Preamp: 3 dB\r\nVSTPlugin: Library Have.dll ChunkData \"AAAA\"\r\n");
            File.WriteAllText(Path.Combine(folder, "Old one.txt"), "Preamp: 1 dB\r\nVSTPlugin: Library Gone.dll ChunkData \"AAAA\"\r\nVSTPlugin: Library \"Gone too.dll\" X 1\r\n# VSTPlugin: Library Off.dll\r\n");
            File.WriteAllText(Path.Combine(folder, "example.txt"), "Filter: ON PK Fc 50 Hz Gain -3 dB Q 10\r\n");
            MicSets.TestState = MicSets.State.Ready;
            MicSets.TestPlayback = false;
            ApoDevice.Made = MadeUpDevices(null);
            return folder;
        }

        /// <summary>For pictures of a page: "tab=Sound" opens that tab, "to=Mic set" scrolls to the row with that name.</summary>
        internal static void TurnTo(MainWindow w, string[] args)
        {
            foreach (string a in args)
            {
                w.UpdateLayout();
                if (a.StartsWith("tab=")) Under<RadioButton>((DependencyObject)w.Content).First(r => r.IsVisible && Words(r).EndsWith(a.Substring(4))).IsChecked = true;
                if (a.StartsWith("turn=") && w.Board != null) { var t = a.Substring(5).Split(','); w.Board.Face(double.Parse(t[0]), double.Parse(t[1])); }
                if (a.StartsWith("press=") && w.Board != null) foreach (string id in a.Substring(6).Split(',')) { var p = w.Board.Find(id); if (p.Vk != 0) w.Board.Key(p.Vk, true); else w.Board.Button(id == "left" ? 0 : id == "right" ? 1 : 2, true); }
                if (a.StartsWith("menu=") && w.Sets != null) LaidMenu((Grid)w.Content, w.Sets, a.Substring(5));
                if (a.StartsWith("open=") && w.Board != null) w.Board.Clicked(w.Board.Find(a.Substring(5)));
                if (a.StartsWith("apply="))      // just before the picture is taken
                {
                    string to = a.Substring(6);
                    var soon = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
                    soon.Tick += (s, e) => { soon.Stop(); var o = Part<Grid>(w, "overlay"); Under<Slider>(o).First().Value = double.Parse(to); Click(Under<Button>(o).First(b => Words(b) == "Apply")); };
                    soon.Start();
                }
                if (a.StartsWith("make="))      // the Make one pop-up, at Type text, Click or Drag
                {
                    SpotPicker.Instead = () => new[] { 500, 300 };
                    Click(Under<Button>((DependencyObject)w.Content).First(b => b.IsVisible && Words(b).EndsWith("Make one")));
                    w.UpdateLayout();
                    var o = Part<Grid>(w, "overlay");
                    Under<RadioButton>(o).First(r => Words(r) == a.Substring(5)).IsChecked = true;
                    w.UpdateLayout();
                    if (a == "make=Type text") Under<TextBox>(o).First().Text = "Hello World";
                    else Click(Under<Button>(o).First(b => Words(b).EndsWith("Pick on screen")));
                }
                if (a == "optimize")
                {
                    var soon = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
                    soon.Tick += (s, e) => { soon.Stop(); Click(Under<Button>(w.Board).First(b => Words(b).EndsWith("Optimize"))); };
                    soon.Start();
                }
                if (!a.StartsWith("to=")) continue;
                var name = Under<TextBlock>((DependencyObject)w.Content).First(t => t.Text == a.Substring(3));
                DependencyObject up = name;
                while (up != null && !(up is ScrollViewer)) up = System.Windows.Media.VisualTreeHelper.GetParent(up);
                var sv = up as ScrollViewer;
                if (sv != null) sv.ScrollToVerticalOffset(sv.VerticalOffset + name.TranslatePoint(new Point(0, 0), sv).Y - sv.ActualHeight / 2);
            }
        }

        /// <summary>The grey words at the right of a menu line.</summary>
        static string SaysOf(MenuItem i) { return i.InputGestureText; }

        static void MicPickTest(Core core)
        {
            Func<string, string, AudioDeviceInfo> dev = (id, name) => new AudioDeviceInfo { Id = id, Name = name };
            var soft = dev("a", "Made-up mixer (Virtual)"); var head = dev("b", "Microphone (Headset)"); var desk = dev("c", "Microphone (Desk mic)"); var moved = dev("d", "Microphone (2- Old mic)");
            Func<string, bool> none = id => false;
            Func<string, bool> onDesk = id => id == "c";
            Check(AudioDevices.Instead("Microphone (Old mic)", new[] { soft, head, desk, moved }, "a", onDesk) == "d", "the same mic in another socket is found again");
            Check(AudioDevices.Instead("Microphone (Old mic)", new[] { soft, head, desk }, "a", onDesk) == "c", "without it: the one your microphone effects are on");
            Check(AudioDevices.Instead("Microphone (Old mic)", new[] { soft, head, desk }, "b", id => id != "a") == "b", "on more than one: the one Windows uses, if it's one of them");
            Check(AudioDevices.Instead("Microphone (Old mic)", new[] { soft, head, desk }, "b", none) == "b" && AudioDevices.Instead("", new[] { soft, head, desk }, "b", none) == "b", "with none on: the one Windows uses");
            Check(AudioDevices.Instead("Microphone (Old mic)", new[] { head, desk }, "", none) == "b", "and if Windows has none picked, one that's connected");
            Check(AudioDevices.Instead("Microphone (Old mic)", new AudioDeviceInfo[0], "", none) == "", "no mic at all is no mic");

            // this PC's own
            var there = AudioDevices.List(true);
            string windows = AudioDevices.DefaultId(true);
            Check(AudioDevices.Using(true, "") == windows && there.All(d => AudioDevices.Using(true, d.Id) == d.Id), "one that's connected is used as picked, and \"Default\" follows Windows (" + there.Count + " connected)");
            foreach (var d in AudioDevices.List(true, 4 | 8).Take(6))
            {
                var t = System.Diagnostics.Stopwatch.StartNew();
                string use = AudioDevices.Using(true, d.Id);
                t.Stop();
                Check(there.Count == 0 ? use == windows : there.Any(x => x.Id == use), d.Name + " isn't connected > " + AudioDevices.NameOf(use) + " (" + t.ElapsedMilliseconds + " ms)");
            }
            Ui(() =>
            {
                const string gone = "{0.0.1.00000000}.{00000000-0000-0000-0000-000000000001}";
                string set = null;
                var row = MainWindow.DeviceRow("Microphone", true, gone, v => set = v);
                var box = Logical<System.Windows.Controls.ComboBox>(row);
                string shown = (string)((System.Windows.Controls.ComboBoxItem)box.SelectedItem).Content, says = UI.RowDesc(row).Text, used = AudioDevices.Short(AudioDevices.NameOf(AudioDevices.Using(true, gone)));
                Check(AudioDevices.Short("Microphone (2- Old mic)") == "Old mic" && AudioDevices.Short("Microphone (Realtek(R) Audio)") == "Realtek(R) Audio" && AudioDevices.Short("Old mic") == "Old mic", "a mic is called by its own name");
                Check(shown.EndsWith(", not connected") && says == (used.Length > 0 ? "Using " + used : "") && set == null, "the settings keep your pick and say what's used instead (" + shown + " / " + says + ")");
                box.SelectedIndex = 0;
                bool quiet = UI.RowDesc(row).Visibility != System.Windows.Visibility.Visible;
                Check(set == "" && quiet, "picking another one clears that line");
                var plain = MainWindow.DeviceRow("Microphone", true, "", v => { });
                Check(UI.RowDesc(plain).Visibility != System.Windows.Visibility.Visible && !Logical<System.Windows.Controls.ComboBox>(plain).Items.Cast<System.Windows.Controls.ComboBoxItem>().Any(i => ((string)i.Content).Contains("not connected")), "and with nothing missing there's no extra line");
            });
        }
        static T Logical<T>(System.Windows.DependencyObject at) where T : System.Windows.DependencyObject
        {
            foreach (object o in System.Windows.LogicalTreeHelper.GetChildren(at))
            {
                var d = o as System.Windows.DependencyObject;
                if (d == null) continue;
                var f = d as T ?? Logical<T>(d);
                if (f != null) return f;
            }
            return null;
        }

        static void MicSetTest(Core core)
        {
            string at = Path.Combine(dir, "apo"), folder = MicSetFolder(at), config = Path.Combine(folder, "config.txt"), untouched = File.ReadAllText(config);
            Func<string> now = () => File.ReadAllText(config).Replace("\r\n", "|");
            const string Head = "# Sovereign: the mic set that's on (pick another one in Sovereign)|Stage: capture|Include: ", Tail = "|Stage: post-mix capture|Channel: all|Device: all|# Sovereign: end|";

            Check(MicSets.Folder == folder && folder.StartsWith(dir), "the tests use a folder of their own");
            string real = MicSets.TestFolder; MicSets.TestFolder = null;
            Check(MicSets.Folder == null && MicSets.Use("Sovereign\\Deep.txt") != null, "without one they get none at all, never the real one");
            MicSets.TestFolder = real;

            var sets = MicSets.List();
            Check(string.Join(", ", sets.Select(s => s.Name)) == "Clear, Deep, Bass, Soft, Radio, Loud, My set, Old one", "ours first, then your own, without config.txt and the examples: " + string.Join(", ", sets.Select(s => s.Name)));
            Check(MicSets.Current() == "My set.txt", "it sees which one was on already: " + MicSets.Current());

            Check(MicSets.Use("Sovereign\\Deep.txt") == null && now() == Head + "Sovereign\\Deep.txt" + Tail + "# Include: Old one.txt|# Preamp: 20 dB|# Include: My set.txt", "one of ours goes on at the top, for microphones only, and yours is switched off, not deleted");
            Check(MicSets.Current() == "Sovereign\\Deep.txt" && File.ReadAllText(Path.Combine(folder, "Sovereign", "Deep.txt")).Contains("LSC Fc 170 Hz"), "and its file is there");
            Check(File.ReadAllText(Path.Combine(folder, "Sovereign", "config before Sovereign.bak")) == untouched, "config.txt as it was is kept");
            Check(MicSets.Use("Old one.txt") == null && now() == Head + "Old one.txt" + Tail + "# Include: Old one.txt|# Preamp: 20 dB|# Include: My set.txt" && MicSets.Current() == "Old one.txt", "one of yours takes its place: there's never two");
            string once = now(); MicSets.Use("Old one.txt");
            Check(now() == once, "picking it again changes nothing");
            Check(MicSets.Use("") == null && MicSets.Current() == "" && now() == "# Include: Old one.txt|# Preamp: 20 dB|# Include: My set.txt", "off takes our lines out again");
            Check(File.ReadAllText(Path.Combine(folder, "Sovereign", "config before Sovereign.bak")) == untouched, "the kept copy is still the first one");
            Check(MicSets.Use("Not there.txt") != null && now().StartsWith("# Include: Old one.txt|"), "a set that's gone isn't written");

            File.WriteAllText(config, "Include: My set.txt\r\nInclude: Old one.txt\r\nPreamp: -3 dB\r\n");
            Check(MicSets.Current() == null, "two on at once is told apart");
            MicSets.Use("My set.txt");
            Check(now() == Head + "My set.txt" + Tail + "# Include: My set.txt|# Include: Old one.txt|Preamp: -3 dB|", "then one is left, and other lines stay");

            // on for headphones as well: their settings aren't ours to switch off
            MicSets.TestPlayback = true;
            File.WriteAllText(config, "Include: My set.txt\r\n");
            Check(MicSets.Current() == "", "with headphones in it too, their lines aren't taken for a mic set");
            MicSets.Use("Sovereign\\Loud.txt");
            Check(now() == Head + "Sovereign\\Loud.txt" + Tail + "Include: My set.txt|", "and they stay on");
            MicSets.Use(""); Check(now() == "Include: My set.txt|", "also after switching it off");
            MicSets.TestPlayback = false;

            // names that aren't plain letters, in the encoding the file has
            byte[] ansi = Encoding.Default.GetBytes("# caf\u00e9\r\nPreamp: 1 dB\r\n"), wide = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("# caf\u00e9 \u2665\n")).ToArray();
            foreach (var raw in new[] { ansi, wide })
            {
                File.WriteAllBytes(config, raw);
                MicSets.Use("Sovereign\\Soft.txt"); bool changed = !File.ReadAllBytes(config).SequenceEqual(raw); MicSets.Use("");
                Check(changed && File.ReadAllBytes(config).SequenceEqual(raw), "on and off again leaves the file byte for byte the same (" + raw.Length + " bytes)");
            }
            File.Delete(config);
            Check(MicSets.Use("Sovereign\\Bass.txt") == null && MicSets.Current() == "Sovereign\\Bass.txt", "no config.txt yet: it's made");
            Check(string.Join(", ", MicSets.Missing("Old one.txt")) == "Gone.dll, Gone too.dll" && MicSets.Missing("My set.txt").Count == 0 && MicSets.Missing("Sovereign\\Bass.txt").Count == 0, "it knows which plugins a set is missing");
            foreach (var s in MicSets.List().Where(x => x.Ours))
            {
                string bad = string.Join(" / ", File.ReadAllLines(Path.Combine(folder, s.File)).Where(l => !System.Text.RegularExpressions.Regex.IsMatch(l, @"^(Preamp: -?\d+ dB|Filter: ON (HPQ|LPQ) Fc \d+ Hz Q [\d.]+|Filter: ON (PK|LSC|HSC) Fc \d+ Hz Gain -?[\d.]+ dB Q [\d.]+)$")));
                if (bad != "") Check(false, s.Name + " has a line Equalizer APO doesn't know: " + bad);
            }

            // their page in Tweaks
            MicSetFolder(at);
            MainWindow w = null;
            Ui(() => { w = new MainWindow(core, true) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -9000, Top = -9000, ShowInTaskbar = false, ShowActivated = false }; w.Show(); });
            try
            {
                Func<List<MenuItem>> sets_ = () => { w.UpdateLayout(); return MenuOf(w.Sets, "Sets").Where(i => i.Tag is string).ToList(); };
                Func<string, MenuItem> set = file => sets_().First(i => (string)i.Tag == file);
                // the one with the tick, and the tab that's in front
                Func<string> lit = () => string.Join(", ", sets_().Where(i => i.IsChecked).Select(i => (string)i.Header));
                Func<string> front = () => core.MicSession.Now == null ? "" : core.MicSession.Now.Title;
                Func<string, string> text = file => string.Join("|", core.MicSession.Files.First(f => f.Title == file).Lines);
                Ui(() =>
                {
                    w.Navigate("micsets");
                    string names = string.Join(", ", sets_().Select(i => (string)i.Header));
                    Check(names == "Off, Clear, Deep, Bass, Soft, Radio, Loud, My set, Old one", "every set is in the Sets menu: " + names);
                    Check(lit() == "My set" && string.Join(" ", core.MicSession.Files.Select(f => f.Title)) == "config.txt My set.txt" && front() == "My set.txt", "the one that's on has the tick, and is open the first time: " + lit() + " / " + front());
                    Check(MicSets.List().Where(s => s.Ours).All(s => SaysOf(set(s.File)).Length > 0) && SaysOf(set("Old one.txt")) == "2 plugins missing", "ours say what they're for, and one with missing plugins says so: " + SaysOf(set("Old one.txt")));
                    Pick(set("Sovereign\\Radio.txt"));
                    Check(MicSets.Current() == "Sovereign\\Radio.txt" && lit() == "Radio" && front() == "Radio.txt" && text("config.txt").Contains("Include: Sovereign\\Radio.txt"), "picking one switches to it and opens it, and the tab with config.txt follows");
                    Pick(set(""));
                    Check(MicSets.Current() == "" && lit() == "Off" && front() == "config.txt", "Off turns it off");
                    File.WriteAllText(config, "Include: My set.txt\r\nInclude: Old one.txt\r\n");
                    w.Reload();
                    bool two = lit() == "";
                    Pick(set("My set.txt"));
                    Check(two && lit() == "My set" && MicSets.Current() == "My set.txt", "two on at once: no tick, and picking one leaves one");

                    // ours can be changed like any other, and put back
                    Func<bool> back = () => MenuOf(w.Sets, "Sets").Any(i => ((string)i.Header).StartsWith("Put Sovereign's own sets back"));
                    bool before = back();
                    Pick(set("Sovereign\\Deep.txt"));
                    string deep = Path.Combine(folder, "Sovereign", "Deep.txt"), came = File.ReadAllText(deep);
                    w.Sets.Insert(0, new[] { "Preamp: 5 dB" }); w.Sets.SaveNow();
                    MicSets.Use("Sovereign\\Loud.txt"); MicSets.Use("Sovereign\\Deep.txt");
                    bool stays = File.ReadAllText(deep).StartsWith("Preamp: 5 dB") && back();
                    Pick(MenuOf(w.Sets, "Sets").First(i => ((string)i.Header).StartsWith("Put Sovereign's own sets back")));
                    w.UpdateLayout();
                    Click(Under<Button>(Part<Grid>(w, "overlay")).First(b => Words(b) == "Put back"));
                    Check(!before && stays && File.ReadAllText(deep) == came && !text("Deep.txt").Contains("Preamp: 5 dB") && !back(), "ours can be changed and stay that way, until you put them back");
                    Pick(set("My set.txt"));

                    // what's open stays open, also what isn't saved yet
                    w.Sets.instant.IsChecked = false; core.MicSession.Instant = false;
                    w.Sets.Insert(0, new[] { "# not saved" });
                    w.Navigate("mouse"); w.Navigate("micsets"); w.UpdateLayout();
                    Check(front() == "My set.txt" && text("My set.txt").StartsWith("# not saved|") && !File.ReadAllText(Path.Combine(folder, "My set.txt")).Contains("not saved"), "going to another page and back keeps what wasn't saved yet");
                    string kept = core.MicSession.ToString(true); int open_ = core.MicSession.Files.Count;
                    core.MicSession = null; core.S.MicEditor = kept;
                    w.Reload(); w.UpdateLayout();
                    Check(front() == "My set.txt" && core.MicSession.Files.Count == open_ && text("My set.txt").StartsWith("# not saved|"), "and so does starting Sovereign again");
                    core.MicSession = null; core.S.MicEditor = "";
                    w.Reload();
                    // something changes while you're in another window
                    var leave = typeof(MainWindow).GetField("left", Any); var outside = typeof(MainWindow).GetMethod("Outside", Any);
                    Action away = () => leave.SetValue(w, outside.Invoke(w, null));
                    Pick(set("My set.txt"));
                    var same = w.Sets;
                    away(); w.BackHere();
                    bool still = w.Sets == same;
                    away();
                    File.WriteAllText(Path.Combine(folder, "New one.txt"), "Preamp: 1 dB\r\n");
                    w.BackHere();
                    bool shown = sets_().Any(i => (string)i.Tag == "New one.txt");
                    away();
                    File.WriteAllText(config, "# Include: My set.txt\r\n");
                    w.BackHere();
                    Check(still && shown && lit() == "Off", "coming back to the window: a set you put in the folder is there, and one switched off elsewhere too");
                    foreach (var st in new[] { MicSets.State.NotInstalled, MicSets.State.NotOnThisMic })
                    {
                        MicSets.TestState = st;
                        w.Reload();
                        w.UpdateLayout();
                        bool none = st == MicSets.State.NotInstalled;
                        Check((w.Sets == null) == none && Under<Button>(Part<ContentControl>(w, "host")).Count(b => b.IsVisible && Words(b) == (none ? "Turn on" : "Turn it on")) == 1, none ? "without the mic engine there's one button: Turn on" : "with it off for this mic the editor is there, and above it a button that turns it on");
                    }
                });
                MicEnginePage(core, w);
            }
            finally { MicSets.TestState = MicSets.State.Ready; Ui(() => w.Close()); }
        }
    }
}
