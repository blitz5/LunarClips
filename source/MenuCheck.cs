using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Sovereign
{
    // Self-test: the menu, the bar along the top and the list beside the clips. Made-up clips in the test's own folder.
    static partial class SelfCheck
    {
        static IEnumerable<T> Under<T>(DependencyObject o) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            {
                var c = VisualTreeHelper.GetChild(o, i);
                if (c is T) yield return (T)c;
                foreach (T t in Under<T>(c)) yield return t;
            }
        }
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        static T Part<T>(object o, string name) { return (T)o.GetType().GetField(name, Any).GetValue(o); }
        static string Words(DependencyObject o) { return string.Join(" ", Under<TextBlock>(o).Where(t => t.IsVisible && t.Text.Length > 0 && (t.Text.Length > 1 || t.Text[0] < 0xE000)).Select(t => t.Text)); }
        static double Lum(string hex)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            Func<byte, double> f = b => { double v = b / 255.0; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); };
            return 0.2126 * f(c.R) + 0.7152 * f(c.G) + 0.0722 * f(c.B);
        }
        static double Contrast(string a, string b) { double x = Lum(a), y = Lum(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }

        static void MenuTest(Core core)
        {
            string d = Path.Combine(dir, "menu"), notesWas = ClipNotes.FileName, recWas = Recordings.FileName;
            var S = core.S; var eng = core.Engine;
            string clipsWas = S.ClipsFolder, keyWas = S.HotkeySaveReplay, recKeyWas = S.HotkeyRecord, groupWas = S.ClipsGroup; bool replayWas = S.ReplayEnabled, allowedWas = eng.Allowed; double limitWas = S.MaxStorageGB;
            File.Delete(AppSettings.SaveTo);
            if (Directory.Exists(d)) Directory.Delete(d, true);
            string lib = Path.Combine(d, "clips");
            var procField = typeof(Engine).GetField("proc", Any); var wantField = typeof(Engine).GetField("want", Any);
            MainWindow w = null; bool parts = false; Process stand = null;
            try
            {
                ClipNotes.FileName = Path.Combine(d, "clips.json"); Recordings.FileName = Path.Combine(d, "recordings.txt");
                S.ClipsFolder = lib; S.MaxStorageGB = 0; S.ClipsGroup = "day"; S.HotkeySaveReplay = "Ctrl+Shift+F11"; S.HotkeyRecord = "Alt+F9"; S.ReplayEnabled = false;
                int made = 0;
                Action<string, string, int> put = (game, name, minutes) =>
                {
                    string f = Path.Combine(lib, game, name); Directory.CreateDirectory(Path.GetDirectoryName(f));
                    File.WriteAllBytes(f, new byte[1000 + made++]); File.SetLastWriteTime(f, DateTime.Now.AddMinutes(-minutes));
                };
                put("Older Game", "older.mp4", 50000); put("Zebra Racing", "z1.mp4", 1); put("Zebra Racing", "z2.mp4", 2); put("Zebra Racing", "z3.mp4", 3);
                put("Middle Quest With A Really Long Name That Cannot Fit", "m1.mp4", 500); put(S.DesktopFolderName, "d1.mp4", 900); put(S.DesktopFolderName, "shot.png", 901);

                Ui(() =>
                {
                    if (core.Overlays == null) { parts = true; core.Overlays = new Overlays(core) { Live = false }; core.Crosshair = new Crosshairs(core) { Live = false }; core.Music = new MusicMonitor(core); }
                    w = new MainWindow(core) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, Width = 1160, Height = 780, ShowActivated = false, ShowInTaskbar = false };
                    w.Show();
                });
                Thread.Sleep(500);

                // ---- the menu
                Ui(() =>
                {
                    var navs = Part<Dictionary<string, RadioButton>>(w, "navs");
                    var panel = (StackPanel)navs["clips"].Parent;
                    string order = string.Join(", ", panel.Children.OfType<FrameworkElement>().Where(c => c.IsVisible).Select(c => c is TextBlock ? "[" + ((TextBlock)c).Text + "]" : Words(c)));
                    Check(order == "Clipping, Overlays, Utilities, Music, Configs", "the menu has everything in one list: " + order);
                    Check(navs["clips"].IsChecked == true && w.Current == "clipping", "Sovereign opens on Clipping, on Capture (" + w.Current + ")");
                    var sv = (ScrollViewer)panel.Parent;
                    double most = sv.ScrollableHeight;
                    w.Height = w.MinHeight; w.UpdateLayout();
                    Check(most == 0 && (sv.ScrollableHeight == 0 || sv.ComputedVerticalScrollBarVisibility == Visibility.Visible), "it all fits, and in the lowest window it " + (sv.ScrollableHeight == 0 ? "still does" : "scrolls (" + sv.ScrollableHeight.ToString("0") + " px)"));
                    w.Height = 780; w.UpdateLayout();
                });

                // ---- the bar, in every state (a stand-in for a capture that's running: nothing is recorded)
                Func<string> bar = () => { string r = ""; Ui(() => { typeof(MainWindow).GetMethod("Tick", Any).Invoke(w, null); w.UpdateLayout(); r = Words(Part<FrameworkElement>(w, "barText")) + " | " + (Part<Button>(w, "barSave").IsEnabled ? "save" : "no") + (Part<Button>(w, "barStop").IsVisible ? " stop" : "") + " | " + Words(Part<Button>(w, "barSave")) + " | " + (Part<CheckBox>(w, "barToggle").IsChecked == true ? "on" : "off"); }); return r; };
                string off = bar();
                Check(off == "Replay off | no | Save clip " + Hotkey.Pretty("Ctrl+Shift+F11") + " | off", "off: " + off);
                Ui(() => { var b = Part<Button>(w, "barSave"); Check(ToolTipService.GetShowOnDisabled(b) && ((string)b.ToolTip).StartsWith("Turn it on"), "a greyed-out Save clip says why: " + b.ToolTip); });
                S.ReplayEnabled = true; eng.Allowed = false;
                string waiting = bar();
                Check(waiting.StartsWith("Waiting for a game | no") && waiting.EndsWith("on"), "waiting: " + waiting);
                eng.Allowed = true; wantField.SetValue(eng, true);
                string starting = bar();
                Check(starting.StartsWith("Starting") && starting.Contains("| no |"), "starting: " + starting);
                stand = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"), "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
                typeof(Engine).GetField("StartedUtc", Any).SetValue(eng, DateTime.UtcNow);   // the watchdog leaves a fresh start alone
                procField.SetValue(eng, stand);
                string running = bar();
                Check(running.StartsWith("Replay on last " + MainWindow.LengthText(S.ReplaySeconds) + " | save |"), "on: " + running);
                Ui(() => Picture((FrameworkElement)w.Content, "menu-home.png"));
                eng.RecordStartUtc = DateTime.UtcNow.AddSeconds(-3725); eng.Recording = true;
                string rec = bar();
                Check(rec.StartsWith("Recording 1:02:0") && rec.Contains("| save stop |"), "recording: " + rec);
                var tight = new List<string>();
                foreach (double width in new[] { 960.0, 1160.0 })
                    foreach (bool recording in new[] { true, false })
                    {
                        eng.Recording = recording; bar();
                        double ww = width; string at = width + (recording ? " recording" : " on");
                        Ui(() =>
                        {
                            w.Width = ww; w.UpdateLayout();
                            var root = (FrameworkElement)w.Content;
                            var last = recording ? Part<Button>(w, "barStop") : Part<Button>(w, "barSave");
                            double end = last.TranslatePoint(new Point(last.ActualWidth, 0), root).X, btns = Part<Button>(w, "gearBtn").TranslatePoint(new Point(0, 0), root).X;
                            if (end > btns - 8) tight.Add(at + ": " + end.ToString("0") + " of " + btns.ToString("0"));
                            if (ww == 960) Picture(root, "menu-narrow" + (recording ? "-recording" : "") + ".png");
                        });
                    }
                Check(tight.Count == 0, "the bar fits beside the window's buttons, down to the narrowest window" + (tight.Count == 0 ? "" : ": " + string.Join("; ", tight)));
                eng.Recording = false; procField.SetValue(eng, null); wantField.SetValue(eng, false); S.HotkeySaveReplay = "";
                Check(bar().Contains("| Save clip |"), "without a hotkey the button has no key on it");
                S.HotkeySaveReplay = "Ctrl+Shift+F11";
                var bare = new List<string>();
                foreach (string p in new[] { "clips", "clipping", "clipset", "home", "overlays", "crosshair", "music", "utilities", "configs", "settings", "audio", "hotkeys" })
                {
                    string page = p;
                    Ui(() => { w.Navigate(page); w.UpdateLayout(); var l = new List<string>(); Texts(w, l); if (!Part<Button>(w, "barSave").IsVisible || !Part<FrameworkElement>(w, "barText").IsVisible || l.Contains("Something went wrong")) bare.Add(page); });
                }
                Check(bare.Count == 0, "the bar is on every page" + (bare.Count == 0 ? "" : ", not on " + string.Join(", ", bare)));

                // ---- the list beside the clips
                Func<List<RadioButton>> rows = () => Under<RadioButton>(w).Where(r => r.Style == UI.S("Side") && r.IsVisible).ToList();
                Func<string> list = () => { string r = ""; Ui(() => { w.UpdateLayout(); r = string.Join(", ", rows().Select(x => MainWindow.ShownName((string)x.Tag) + " " + Words(x).Split(' ').Last() + (x.IsChecked == true ? "*" : ""))); }); return r; };
                Func<string> head = () => { string r = ""; Ui(() => { var l = new List<string>(); Texts(w, l); r = l.FirstOrDefault(t => t.Contains(" clip") && t.Contains("\u00B7")) ?? ""; }); return r; };
                Action<string> choose = key => { Ui(() => rows().First(r => (string)r.Tag == key).IsChecked = true); Thread.Sleep(250); };
                Ui(() => w.Navigate("clips")); Thread.Sleep(700);
                string longName = "Middle Quest With A Really Long Name That Cannot Fit", rest = "Zebra Racing 3, " + longName + " 1, " + S.DesktopFolderName + " 2, Older Game 1";
                Check(list() == "All clips 7*, " + rest, "games are listed with how many clips, newest first: " + list());
                choose("Zebra Racing");
                Check(head().StartsWith("Zebra Racing") && head().Contains("3 clips") && list().Contains("Zebra Racing 3*") && !list().Contains("All clips 7*"), "picking one shows its clips: " + head());
                Ui(() => w.Reload()); Thread.Sleep(400);
                Check(head().StartsWith("Zebra Racing") && list().Contains("Zebra Racing 3*"), "and it stays picked when the page is made again");
                foreach (string f in Directory.GetFiles(Path.Combine(lib, "Zebra Racing"))) File.Delete(f);
                Ui(() => w.Reload()); Thread.Sleep(400);
                Check(list().StartsWith("All clips 4*") && !list().Contains("Zebra"), "until its last clip is gone: then all clips are back: " + list());

                // ---- a collection you make first and fill later
                string older = Path.Combine(lib, "Older Game", "older.mp4");
                Ui(() => typeof(MainWindow).GetMethod("NewCollection", Any).Invoke(w, null)); Thread.Sleep(300);
                Ui(() =>
                {
                    var o = Part<FrameworkElement>(w, "overlay");
                    Under<TextBox>(o).First().Text = "Best of";
                    Under<Button>(o).First(b => Words(b) == "Create").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Check(o.Visibility != Visibility.Visible, "the window for its name closes");
                });
                Thread.Sleep(400);
                Check(list().EndsWith("Best of 0"), "a new collection is there straight away, empty: " + list());
                choose("\u0002Best of");
                Ui(() => { var l = new List<string>(); Texts(w, l); Check(l.Contains("Nothing in here yet"), "and it says how to fill it"); Picture((FrameworkElement)w.Content, "menu-empty-collection.png"); });
                ClipNotes.FileName = ClipNotes.FileName;    // read from the file again, as after a restart
                ClipNotes.Put(older, "Best of", true);
                Ui(() => w.Reload()); Thread.Sleep(400);
                Check(list().EndsWith("Best of 1*") && head().StartsWith("Best of") && head().Contains("1 clip"), "it's kept, and a clip put in it shows: " + head());
                ClipNotes.RenameCollection("Best of", "Highlights");
                Check(ClipNotes.Made("Highlights") && !ClipNotes.Made("Best of") && ClipNotes.In(older, "Highlights"), "renamed with everything in it");
                ClipNotes.Put(older, "Highlights", false);
                Check(ClipNotes.Collections().SequenceEqual(new[] { "Highlights" }), "taking the last clip out doesn't remove one you made");
                ClipNotes.RenameCollection("Highlights", null);
                ClipNotes.Put(Path.Combine(lib, "gone.mp4"), "Only a deleted clip", true);
                Ui(() => w.Reload()); Thread.Sleep(400);
                Check(list().StartsWith("All clips 4*") && !list().Contains("Highlights") && !list().Contains("Only a deleted"), "removed, it's gone from the list: " + list());

                // ---- how it sits at both sizes
                ClipNotes.AddCollection("Funny"); Files2(lib, S);
                foreach (double width in new[] { 1160.0, 960.0 })
                {
                    double ww = width;
                    Ui(() => { w.Width = ww; w.Height = ww == 960 ? 640 : 780; w.Navigate("home"); w.Navigate("clips"); }); Thread.Sleep(900);
                    Ui(() =>
                    {
                        w.UpdateLayout();
                        var tiles = Under<TilePanel>(w).Where(t => t.IsVisible && t.Children.Count > 0).ToList();
                        int across = tiles.Max(t => t.Children.OfType<FrameworkElement>().Select(c => Math.Round(c.TranslatePoint(new Point(0, 0), t).X)).Distinct().Count());
                        Check(across >= (ww == 960 ? 2 : 3), across + " clips side by side in a window " + ww + " wide");
                        Picture((FrameworkElement)w.Content, "menu-clips-" + ww + ".png");
                    });
                }

                // ---- icons
                string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                GameIcons.Seen("Test Game", exe); GameIcons.Seen("Java Game", Path.Combine(Environment.SystemDirectory, "javaw.exe"));
                string png = Path.Combine(GameIcons.Folder, "Test Game.png");
                WaitFor(() => File.Exists(png), 5000); Thread.Sleep(200);
                int seenPx = 0, opaque = 0;
                using (var fs = File.OpenRead(png))
                {
                    var fr = new FormatConvertedBitmap(BitmapDecoder.Create(fs, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Bgra32, null, 0);
                    var px = new byte[fr.PixelWidth * fr.PixelHeight * 4]; fr.CopyPixels(px, fr.PixelWidth * 4, 0);
                    seenPx = fr.PixelWidth; for (int i = 3; i < px.Length; i += 4) if (px[i] > 200) opaque++;
                }
                Check(seenPx == 64 && opaque > 300 && opaque < 4096, "a game's icon is kept as it's played: " + seenPx + " px, see-through around it (" + opaque + " solid pixels)");
                Check(!File.Exists(Path.Combine(GameIcons.Folder, "Java Game.png")), "Java's icon isn't taken for Minecraft's");
                // a Start menu of the test's own: one shortcut with the name, one that only starts with it
                string menu = Path.Combine(d, "start"); Directory.CreateDirectory(Path.Combine(menu, "Some Maker"));
                object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                foreach (string n in new[] { @"Some Maker\Linked Game", "Other Game Settings" })
                {
                    object s = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { Path.Combine(menu, n + ".lnk") });
                    s.GetType().InvokeMember("TargetPath", BindingFlags.SetProperty, null, s, new object[] { exe });
                    s.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, s, null);
                }
                Check(GameIcons.Shortcut("Linked Game", new[] { menu }) && File.Exists(Path.Combine(GameIcons.Folder, "Linked Game.png")) && !GameIcons.Shortcut("Other Game", new[] { menu }), "or taken from its Start menu shortcut, only with the very same name");
                ImageSource got = null; FrameworkElement letter = null, pic = null;
                Ui(() => { letter = GameIcons.Tile("Nothing Like This Installed 77", 20); pic = GameIcons.Tile("Test Game", 20); GameIcons.Get("Test Game", i => got = i); });
                WaitFor(() => got != null, 5000); Thread.Sleep(1200);
                Ui(() => Check(((Border)pic).Child is Image && ((TextBlock)((Border)letter).Child).Text == "N", "it shows in the list, and a game without one gets its letter"));
                string file; int index;
                bool split = GameIcons.SplitIcon("\"C:\\Games\\a, b\\x.exe\",-3", out file, out index) && file == "C:\\Games\\a, b\\x.exe" && index == -3;
                split &= GameIcons.SplitIcon("C:\\Games\\a, b\\x.ico", out file, out index) && file == "C:\\Games\\a, b\\x.ico" && index == 0;
                Check(split && !GameIcons.SplitIcon("C:\\x.txt", out file, out index) && !GameIcons.SplitIcon(null, out file, out index), "where Windows says an icon is, is read right");

                // ---- the softer black
                Ui(() =>
                {
                    // glass lets what's behind it through: each shade of it as it looks on the window
                    Func<string, string> hex = k => ((SolidColorBrush)Application.Current.Resources[k]).Color.ToString();
                    Color back = ((SolidColorBrush)Application.Current.Resources["BgBrush"]).Color;
                    Func<string, List<string>> shades = k =>
                    {
                        var b = Application.Current.Resources[k]; var g = b as GradientBrush;
                        return (g != null ? g.GradientStops.Select(s => s.Color) : new[] { ((SolidColorBrush)b).Color }).Select(c => { double a = c.A / 255.0; Func<byte, byte, byte> mix = (x, y) => (byte)Math.Round(x * a + y * (1 - a)); return Color.FromRgb(mix(c.R, back.R), mix(c.G, back.G), mix(c.B, back.B)).ToString(); }).ToList();
                    };
                    var low = new List<string>(); string dark = S.Theme;
                    foreach (string on in new[] { "BgBrush", "SidebarBrush", "CardBrush", "CardHoverBrush", "InputBrush", "BtnBrush", "PopupBrush" })
                        foreach (var t in new[] { new { K = "TextBrush", Min = 7.0 }, new { K = "DimBrush", Min = 4.5 }, new { K = "MutedBrush", Min = 3.0 } })
                        {
                            double c = shades(on).Min(x => Contrast(hex(t.K), x));
                            if (c < t.Min) low.Add(t.K + " on " + on + " " + c.ToString("0.0", CultureInfo.InvariantCulture));
                        }
                    Check(low.Count == 0, "text is easy to read on every background (" + dark + ")" + (low.Count == 0 ? "" : ": " + string.Join(", ", low)));
                    if (dark != "light")
                    {
                        string card = shades("CardBrush").First(), page = back.ToString();   // at its lit corner
                        back = (Color)ColorConverter.ConvertFromString(card);
                        string button = shades("BtnBrush").First();
                        Check(Contrast(card, page) > 1.1 && Contrast(button, card) > 1.1, "cards stand out from the page, and buttons from cards: " + Contrast(card, page).ToString("0.00", CultureInfo.InvariantCulture) + " and " + Contrast(button, card).ToString("0.00", CultureInfo.InvariantCulture));
                    }
                });
            }
            finally
            {
                eng.Recording = false; procField.SetValue(eng, null); wantField.SetValue(eng, false); eng.Allowed = allowedWas;
                try { if (stand != null) stand.Kill(); } catch { }
                Ui(() => { if (w != null) w.Close(); if (parts) { core.Overlays = null; core.Crosshair = null; core.Music = null; } });
                ClipNotes.FileName = notesWas; Recordings.FileName = recWas;
                S.ClipsFolder = clipsWas; S.HotkeySaveReplay = keyWas; S.HotkeyRecord = recKeyWas; S.ClipsGroup = groupWas; S.ReplayEnabled = replayWas; S.MaxStorageGB = limitWas;
                try { Directory.Delete(d, true); } catch { }
            }
            Check(!File.Exists(AppSettings.SaveTo), "the switches followed all that without saving your settings");
        }

        /// <summary>A few more made-up games, so the list and the tiles have something to fill.</summary>
        static void Files2(string lib, AppSettings S)
        {
            var games = new[] { "Roblox", "Among Us", "Hades II", "Minecraft", "Rocket League" };
            for (int i = 0; i < 14; i++)
            {
                string f = Path.Combine(lib, games[i % games.Length], "clip " + i + ".mp4"); Directory.CreateDirectory(Path.GetDirectoryName(f));
                File.WriteAllBytes(f, new byte[2000]); File.SetLastWriteTime(f, DateTime.Now.AddMinutes(-i * 7));
            }
        }

        /// <summary>The Save clip button for real: a capture of this PC's screen, one press, one clip.</summary>
        static void MenuLive(Core core)
        {
            var S = core.S; var was = core.Engine;
            string buf = Path.Combine(dir, "menu-buffer"), notesWas = ClipNotes.FileName; bool toasts = S.Toasts;
            MainWindow w = null; Engine eng = null;
            try
            {
                ClipNotes.FileName = Path.Combine(dir, "menu-live.json");
                eng = LiveEngine(core, "auto", 60, buf); core.Engine = eng; S.Toasts = false;
                Thread.Sleep(5000);
                var before = new HashSet<string>(Directory.GetFiles(dir, "*.mp4", SearchOption.AllDirectories));
                Ui(() => { w = new MainWindow(core) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, ShowActivated = false, ShowInTaskbar = false }; w.Show(); });
                Thread.Sleep(1300);
                string words = "";
                Ui(() => { var b = Part<Button>(w, "barSave"); words = Words(Part<FrameworkElement>(w, "barText")); if (b.IsEnabled) b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); });
                Check(words.StartsWith("Replay on"), "the bar follows a real capture: " + words);
                string clip = null;
                WaitFor(() => (clip = Directory.GetFiles(dir, "*.mp4", SearchOption.AllDirectories).FirstOrDefault(f => !before.Contains(f) && !f.StartsWith(buf))) != null, 15000);
                Thread.Sleep(1500);
                double length = clip == null ? 0 : MediaTools.Probe(clip).Duration;
                Check(length > 3, "one press of Save clip saves one: " + length.ToString("0.0", CultureInfo.InvariantCulture) + " s");
                if (clip != null) File.Delete(clip);
            }
            finally
            {
                Ui(() => { if (w != null) w.Close(); });
                if (eng != null) eng.Stop();
                core.Engine = was; S.Toasts = toasts; ClipNotes.FileName = notesWas;
                Thread.Sleep(700);
                try { Directory.Delete(buf, true); } catch { }
            }
        }
    }
}
