using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Sovereign
{
    // Self-test: Clipping's three tabs and the clip playing in the page, and the cards on the Overlays page.
    // Made-up, silent clips in the test's own folder.
    static partial class SelfCheck
    {
        static Dictionary<FieldInfo, object> KeepAll(AppSettings S) { return typeof(AppSettings).GetFields(BindingFlags.Instance | BindingFlags.Public).Where(f => !f.IsInitOnly).ToDictionary(f => f, f => f.GetValue(S)); }
        static void PutBack(AppSettings S, Dictionary<FieldInfo, object> was) { foreach (var f in was) f.Key.SetValue(S, f.Value); }
        static void Hit(MainWindow w, Key k) { w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w), 0, k) { RoutedEvent = Keyboard.PreviewKeyDownEvent }); }
        static void Click(ButtonBase b) { b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }

        static void ClippingTest(Core core)
        {
            string d = Path.Combine(dir, "clipping"), notesWas = ClipNotes.FileName, recWas = Recordings.FileName, favWas = Favorites.FileName;
            var S = core.S;
            var was = KeepAll(S);
            var binWas = Core.Recycle;
            if (Directory.Exists(d)) Directory.Delete(d, true);
            string lib = Path.Combine(d, "clips");
            MainWindow w = null; bool parts = false;
            try
            {
                ClipNotes.FileName = Path.Combine(d, "clips.json"); Recordings.FileName = Path.Combine(d, "recordings.txt"); Favorites.FileName = Path.Combine(d, "favorites.txt");
                Core.Recycle = File.Delete;
                S.ClipsFolder = lib; S.MaxStorageGB = 0; S.ClipsGroup = "day"; S.ReplayEnabled = false; S.ReplaySeconds = 30; S.MicAudio = false; S.DesktopAudio = true; S.Fps = 60; S.Container = "mp4";
                Directory.CreateDirectory(Path.Combine(lib, "Castle Quest"));
                string first = Path.Combine(lib, "Castle Quest", "one.mp4");
                string err = EdFf("-f lavfi -i \"testsrc2=s=320x180:r=30:d=6\" -c:v libx264 -preset ultrafast -pix_fmt yuv420p \"" + first + "\"");
                Check(err == "", "a made-up clip to play" + (err == "" ? "" : ": " + err));
                var names = new[] { "one", "two", "three" };
                foreach (string n in names.Skip(1)) File.Copy(first, Path.Combine(lib, "Castle Quest", n + ".mp4"));
                for (int i = 0; i < 30; i++) { string f = Path.Combine(lib, "Rocket Rush", "old " + i.ToString("00") + ".mp4"); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.Copy(first, f); File.SetLastWriteTime(f, DateTime.Now.AddHours(-3 - i)); }
                for (int i = 0; i < 3; i++) File.SetLastWriteTime(Path.Combine(lib, "Castle Quest", names[i] + ".mp4"), DateTime.Now.AddMinutes(-i));
                Ui(() =>
                {
                    if (core.Overlays == null) { parts = true; core.Overlays = new Overlays(core) { Live = false }; core.Crosshair = new Crosshairs(core) { Live = false }; core.Music = new MusicMonitor(core); }
                    w = new MainWindow(core) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, Width = 1180, Height = 760, ShowActivated = false, ShowInTaskbar = false };
                    w.Show();
                });
                Pump(0.3);
                Func<ContentControl> host = () => Part<ContentControl>(w, "host");
                Func<ContentControl> body = () => Part<ContentControl>(w, "clipBody");   // the page beside Capture, Library and Settings
                Func<Grid> play = () => Part<Grid>(w, "playHost");
                Func<string> playing = () => { string r = ""; Ui(() => r = w.Playing == null ? "nothing" : w.Playing.Name); return r; };
                Func<FrameworkElement, string, Button> tip = (o, t) => Under<Button>(o).FirstOrDefault(b => (b.ToolTip as string ?? "").StartsWith(t));
                Func<FrameworkElement> dialog = () => Part<FrameworkElement>(w, "overlay");
                Func<bool> asked = () => { bool r = false; Ui(() => r = dialog().Visibility == Visibility.Visible); return r; };
                Action<string> answer = t => { Ui(() => Click(Under<Button>(dialog()).First(b => Words(b) == t))); };
                Func<MediaElement> video = () => Under<MediaElement>(play()).FirstOrDefault();
                Func<double> at = () => { double r = -1; Ui(() => { var m = video(); if (m != null) r = m.Position.TotalSeconds; }); return r; };

                // ---- the tabs
                Ui(() =>
                {
                    var navs = Part<Dictionary<string, RadioButton>>(w, "navs");
                    navs["clips"].IsChecked = true;
                    Check(w.Current == "clipping", "Clipping opens on Capture");
                    w.UpdateLayout();
                    Func<Dictionary<string, RadioButton>> tabs = () => Part<Dictionary<string, RadioButton>>(w, "clipNavs");
                    string three = string.Join(", ", tabs().Values.Where(r => r.IsVisible).Select(Words));
                    Check(three == "Capture, Library, Settings" && tabs()["clipping"].IsChecked == true, "with Capture, Library and Settings beside it: " + three);
                    foreach (string p in new[] { "clipset", "clips", "clipping" }) { Click(tabs()[p]); w.UpdateLayout(); Check(w.Current == p && navs["clips"].IsChecked == true && tabs().Count(t => t.Value.IsChecked == true) == 1 && tabs()[p].IsChecked == true && body().Content != null, p + " is under the same entry"); }
                    w.Navigate("home"); navs["clips"].IsChecked = true;
                    Check(w.Current == "clipping", "the entry goes back to the tab you used last");
                    w.Navigate("home"); w.Navigate("clips");
                    Check(w.Current == "clips", "and what asks for your clips always gets them");
                });
                Pump(0.6);

                // ---- a clip in the page
                double scrolled = 0;
                Ui(() => { w.UpdateLayout(); var sv = Part<ScrollViewer>(w, "clipsScroll"); sv.ScrollToVerticalOffset(200); w.UpdateLayout(); scrolled = sv.VerticalOffset; w.OpenPlayer(w.PlayList[1]); });
                Pump(0.9);
                Ui(() =>
                {
                    Check(scrolled > 50 && w.Playing.Name == "two" && dialog().Visibility != Visibility.Visible && play().IsVisible && body().Visibility == Visibility.Hidden, "a clip opens in the page, not over it");
                    double top = play().TranslatePoint(new Point(0, 0), (UIElement)w.Content).Y, left = play().TranslatePoint(new Point(0, 0), (UIElement)w.Content).X;
                    Check(left > 200 && top > 40 && Part<Button>(w, "barSave").IsVisible, "with the menu and the bar still there");
                    Picture((FrameworkElement)w.Content, "clipping-player.png");
                });
                for (int i = 0; i < 20 && at() <= 0.1; i++) Pump(0.2);      // a busy PC takes longer to start it
                Check(at() > 0.1, "it plays (" + at().ToString("0.0") + " s in)");
                Ui(() => Click(tip(play(), "The next clip"))); Pump(0.3);
                Check(playing() == "three", "the arrow goes to the next one on the page: " + playing());
                Ui(() => { Hit(w, Key.PageUp); Hit(w, Key.PageUp); }); Pump(0.3);
                Check(playing() == "one", "Page Up goes back up the page: " + playing());
                Ui(() => Check(!tip(play(), "The clip before").IsEnabled, "and stops at the first"));
                Ui(() => Hit(w, Key.F));
                Ui(() => { w.UpdateLayout(); Check(play().TranslatePoint(new Point(0, 0), (UIElement)w.Content) == new Point(0, 0) && Math.Abs(play().ActualWidth - ((FrameworkElement)w.Content).ActualWidth) < 1, "F fills the window"); Hit(w, Key.PageDown); Check(w.Playing.Name == "two" && play().Margin.Top == 0, "the next clip keeps filling it"); Hit(w, Key.Escape); w.UpdateLayout(); Check(w.Playing != null && play().Margin.Top > 0, "Esc puts it back in the page"); });
                Ui(() => { w.Reload(); w.UpdateLayout(); }); Pump(0.3);
                Check(playing() == "two", "a new clip being saved doesn't close it");
                Ui(() => Hit(w, Key.Escape)); Pump(0.2);
                Ui(() => { var sv = Part<ScrollViewer>(w, "clipsScroll"); Check(w.Playing == null && !play().IsVisible && play().Children.Count == 0 && body().IsVisible && Math.Abs(sv.VerticalOffset - scrolled) < 2, "Esc again: back on the page, scrolled where you were (" + sv.VerticalOffset.ToString("0") + " of " + scrolled.ToString("0") + ")"); });

                // ---- asked something about it: no leaves it where it was, yes does it
                Ui(() => w.OpenPlayer(Library.Item(first))); Pump(1.2);
                double before = at();
                Ui(() => Click(tip(play(), "Delete"))); Pump(0.2);
                Check(asked(), "Delete asks first");
                answer("Cancel"); Pump(0.7);
                Check(playing() == "one" && File.Exists(first) && at() >= before - 0.3 && at() < before + 2, "Cancel: the clip goes on from the same place (" + before.ToString("0.0") + " s, then " + at().ToString("0.0") + " s)");
                Ui(() => Hit(w, Key.F2)); Pump(0.2);
                Ui(() => Under<TextBox>(dialog()).First().Text = "Gate held"); answer("Rename"); Pump(0.8);
                Check(playing() == "Gate held" && !File.Exists(first) && File.Exists(Path.Combine(lib, "Castle Quest", "Gate held.mp4")), "F2 renames it, and it's still open under its new name");
                Check(at() > 0.1, "and still playing");
                Ui(() => Click(tip(play(), "Delete"))); Pump(0.2); answer("Delete"); Pump(0.5);
                Ui(() => { w.UpdateLayout(); Check(w.Playing == null && !File.Exists(Path.Combine(lib, "Castle Quest", "Gate held.mp4")) && host().IsVisible && !w.PlayList.Any(c => c.Name == "Gate held"), "Delete: it's gone, and you're back at your clips"); });

                // ---- leaving the page
                Ui(() => { w.OpenPlayer(w.PlayList[0]); w.Navigate("home"); Check(w.Playing == null && host().IsVisible && w.Current == "home", "another page closes it"); });
                Ui(() => { w.UpdateLayout(); w.OpenPlayer(w.PlayList[0]); Check(w.Beside(1) != null && w.Beside(1).Path == w.PlayList[1].Path, "from Home it goes through the ones shown there"); w.ClosePlayer(); });
                Ui(() => { w.Navigate("clips"); w.OpenPlayer(w.PlayList[0]); w.RebuildShell(); Check(w.Playing == null && body().Visibility == Visibility.Visible, "changing colours or theme leaves nothing behind"); w.OpenPlayer(w.PlayList[0]); w.UpdateLayout(); Check(play().IsVisible, "and a clip still opens after it"); w.ClosePlayer(); });

                // ---- the list keeps how you left it
                Ui(() =>
                {
                    w.Navigate("clips"); w.UpdateLayout();
                    Under<TextBox>(host()).First().Text = "old 1";
                    Check(w.PlayList.Count == 10, "searching: " + w.PlayList.Count + " found");
                    w.Reload(); w.UpdateLayout();
                    Check(w.PlayList.Count == 10 && Under<TextBox>(host()).First().Text == "old 1", "a new clip doesn't clear your search");
                    w.Navigate("home"); w.Navigate("clips");
                    Check(w.PlayList.Count == 32, "opened again it starts with everything");
                });

                // ---- Capture
                Ui(() =>
                {
                    w.Navigate("clipping"); w.UpdateLayout();
                    var words = Words(host());
                    Check(new[] { "Capture settings", "Display", "Capture source", "Audio", "Buffer length", "Off", "Record" }.All(words.Contains), "Capture has the preview, what's recorded and the replay" + string.Concat(new[] { "Capture settings", "Display", "Capture source", "Audio", "Buffer length", "Off", "Record" }.Where(x => !words.Contains(x)).Select(x => ", but not " + x)));
                    var save = Under<Button>(host()).First(b => Words(b) == "Save clip");
                    Check(!save.IsEnabled && ToolTipService.GetShowOnDisabled(save) && ((string)save.ToolTip).StartsWith("Turn"), "Save clip waits for the replay, and says so");
                    var tips = Under<CheckBox>(host()).Select(c => c.ToolTip as string ?? "-").ToList();
                    var sw = Under<CheckBox>(host()).ToList();
                    sw.First(c => (c.ToolTip as string ?? "").StartsWith("Record your voice")).IsChecked = true;
                    sw.First(c => (c.ToolTip as string ?? "") == "Record what you hear").IsChecked = false;
                    Check(S.MicAudio && !S.DesktopAudio && !S.ReplayEnabled, "its switches change what's recorded, and nothing starts by itself");
                    var box = Under<ComboBox>(host()).First(c => c.Items.Count > 8);
                    box.SelectedIndex = 3;
                    Check(S.ReplaySeconds == 60, "and the list how much is kept: " + S.ReplaySeconds + " s");
                    var preview = Under<LivePreview>(host()).First();
                    Check(Math.Abs(preview.ActualWidth * 9 / 16 - preview.ActualHeight) < 2, "the preview has the shape of your screen: " + preview.ActualWidth.ToString("0") + "×" + preview.ActualHeight.ToString("0"));
                    Check(!preview.Covered(), "and runs"); w.OpenPlayer(Library.Item(Path.Combine(lib, "Castle Quest", "two.mp4"))); Check(preview.Covered(), "but not under a clip"); w.ClosePlayer();
                });
                var out1 = new List<string>();
                foreach (double width in new[] { 1500.0, 1180.0, 960.0 })
                    foreach (string p in new[] { "clipping", "clipset", "clips" })
                    {
                        double ww = width; string page = p;
                        Ui(() => { w.Width = ww; w.Height = ww == 960 ? 640 : 760; w.Navigate(page); w.UpdateLayout(); }); Pump(0.35);
                        Ui(() =>
                        {
                            w.UpdateLayout();
                            var root = (FrameworkElement)w.Content;
                            foreach (var c in Under<FrameworkElement>(host()).Where(c => c.IsVisible && (c is Button || c is ComboBox || c is CheckBox || c is Slider)))
                            {
                                double end = c.TranslatePoint(new Point(c.ActualWidth, 0), root).X;
                                if (end > root.ActualWidth - 10) out1.Add(page + " at " + ww + ": " + Words(c) + " ends at " + end.ToString("0"));
                            }
                            foreach (var t in Under<TextBlock>(host()).Where(t => t.IsVisible && t.Text.EndsWith(" sec") && t.Width == 74))
                            {
                                var row = (FrameworkElement)VisualTreeHelper.GetParent(t); var grid = (FrameworkElement)VisualTreeHelper.GetParent(row);
                                if (t.TranslatePoint(new Point(74, 0), grid).X > grid.ActualWidth + 1) out1.Add(page + " at " + ww + ": " + t.Text + " is cut off");
                            }
                            Picture(root, "clipping-" + page + "-" + ww + ".png");
                        });
                    }
                Check(out1.Count == 0, "all three fit in windows 960, 1180 and 1500 wide" + (out1.Count == 0 ? "" : ": " + string.Join("; ", out1.Take(5))));

                // ---- Settings
                Ui(() =>
                {
                    w.Width = 1180; w.Height = 760; S.ReplaySeconds = 30; S.DesktopAudio = true; w.Navigate("clipset"); w.UpdateLayout();
                    var cols = Under<ColumnsPanel>(host()).First();
                    Func<string, FrameworkElement> row = t => Under<Border>(cols).First(b => b.Child is Grid && ((Grid)b.Child).Children.Count > 0 && ((Grid)b.Child).Children[0] is StackPanel && Under<TextBlock>((Grid)b.Child).Any(x => x.Text == t));
                    Check(cols.Children.Count == 4 && cols.Children.OfType<FrameworkElement>().Select(c => c.TranslatePoint(new Point(0, 0), cols).X).Distinct().Count() == 2, "Settings has four cards in two columns (" + cols.Children.Count + ")");
                    var length = Under<ComboBox>(row("Buffer length")).First(); length.SelectedIndex++;
                    Under<CheckBox>(row("Start clipping automatically")).First().IsChecked = !S.ReplayOnlyInGames;
                    Check(S.ReplaySeconds == 45 && S.ReplayOnlyInGames != (bool)was.First(f => f.Key.Name == "ReplayOnlyInGames").Value, "they change the same settings as the full pages: " + S.ReplaySeconds + " s");
                    var fps = Under<ComboBox>(row("Frame rate")).First(); int pick = fps.SelectedIndex; fps.SelectedIndex = pick - 1;
                    Check(S.Fps < 60, "and the frame rate: " + S.Fps);
                    Check((row("Last clip").ToolTip as string ?? "").StartsWith("two"), "the last clip is the newest one: " + row("Last clip").ToolTip);
                    var out2 = Under<Button>(cols).First(b => Words(b).EndsWith("Save clip"));
                    Check(!out2.IsEnabled && (string)out2.ToolTip == "Start the replay first" && !S.ReplayEnabled, "Save clip waits for the replay here too, and nothing has started by itself");
                    w.CaptureMouse(); w.ReleaseMouseCapture();
                    Click(Under<Button>(row("Last clip")).First(b => Words(b) == "Play")); Check(w.Playing != null && w.Playing.Name == "two", "and plays from there"); w.ClosePlayer();
                    Action<string> pill = t => { w.Navigate("clipset"); w.UpdateLayout(); Under<RadioButton>(body()).First(r => Words(r).EndsWith(t)).IsChecked = true; w.UpdateLayout(); };
                    pill("Sound");
                    string sound = Words(Under<ColumnsPanel>(host()).First());
                    Check(sound.Contains("System audio") && sound.Contains("Microphone") && sound.Contains("Less noise"), "its Sound part has what's recorded");
                    pill("Shortcuts");
                    string keys = Words(Under<ColumnsPanel>(host()).First());
                    Check(keys.Contains("Save clip") && keys.Contains("Take screenshot") && !keys.Contains("macros"), "and Shortcuts has the keys");
                    foreach (var go in new[] { new[] { "Sound", "Open all sound settings", "audio" }, new[] { "General", "Open all settings", null }, new[] { "General", "Open Overlays", "overlays" } })
                    {
                        pill(go[0]);
                        Click(Under<Button>(host()).First(b => Words(b) == go[1]));
                        if (go[2] == null ? w.Current == "clipset" || !Part<Dictionary<string, RadioButton>>(w, "navs")["settings"].IsChecked.Value : w.Current != go[2]) out1.Add(go[1] + " went to " + w.Current);
                    }
                    pill("General");
                    Check(out1.Count == 0, "and the buttons open the full pages" + (out1.Count == 0 ? "" : ": " + string.Join("; ", out1)));
                });
            }
            finally
            {
                Ui(() => { if (w != null) w.Close(); if (parts) { core.Overlays = null; core.Crosshair = null; core.Music = null; } });
                ClipNotes.FileName = notesWas; Recordings.FileName = recWas; Favorites.FileName = favWas; Core.Recycle = binWas;
                PutBack(S, was);
                Pump(0.3);
                try { Directory.Delete(d, true); } catch { }
            }
        }

        static void CardsTest(Core core)
        {
            var S = core.S;
            var was = KeepAll(S);
            var ovWas = core.Overlays; var crossWas = core.Crosshair; var musicWas = core.Music;
            var scaleWas = OverlayScreen.Scale; var boundsWas = OverlayScreen.Bounds;
            string setsWas = ColorSets.Folder, sets = Path.Combine(dir, "cards-sets");
            MainWindow w = null; Overlays ov = null;
            try
            {
                Directory.CreateDirectory(sets);
                ColorSets.Folder = sets;   // never your own colour sets
                Lut.Write(Path.Combine(sets, "Test_red.cube"), 17, "Test red", (r, g, b) => new[] { Math.Min(1, r + 0.3), g * 0.7, b * 0.7 });
                Lut.Write(Path.Combine(sets, "Test_blue.cube"), 17, "Test blue", (r, g, b) => new[] { r * 0.7, g * 0.7, Math.Min(1, b + 0.3) });
                S.Accent = AppSettings.DefaultColor; S.OneColour = false; S.ColorSet = "";
                Ui(() =>
                {
                    core.ApplyAccent();
                    OverlayScreen.Scale = 1; OverlayScreen.Bounds = new Rect(0, 0, 1920, 1080);
                    S.InputOverlay = S.HandCam = S.StatsOverlay = S.KeyboardOverlay = S.WasdOverlay = S.MouseOverlay = S.SongOverlay = S.BarsOverlay = S.LyricsOverlay = false;
                    S.Covers = ""; S.LookSet = ""; S.SourceOrder = ""; S.SourceLocks = ""; S.OverlayPresets = "";
                    core.Overlays = ov = new Overlays(core) { Live = false };
                    if (core.Crosshair == null) core.Crosshair = new Crosshairs(core) { Live = false };
                    if (core.Music == null) core.Music = new MusicMonitor(core);
                    w = new MainWindow(core) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, Width = 1180, Height = 760, ShowActivated = false, ShowInTaskbar = false };
                    w.Show(); w.OpenKind("cards"); w.UpdateLayout();
                });
                Check(WaitFor(() => { bool r = false; Ui(() => r = w.CardsDrawn); return r; }, 15000), "every card has its picture");
                Func<string, MainWindow.KindCard> card = id => w.Cards.First(c => c.Kind.Id == id);
                Func<FrameworkElement> page = () => Part<ContentControl>(w, "host");
                Func<string, Button> says = t => Under<Button>(page()).FirstOrDefault(b => b.IsVisible && Words(b) == t);
                Ui(() =>
                {
                    Action<UIElement> press = on => on.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
                    Check(w.Cards.Count == OverlayKind.All.Length && w.Cards.All(c => !c.On && (c.Badge == null ? c.Switch.IsChecked == false : !c.Badge.IsVisible)) && says("Turn all on") != null && ov.Order().Count == 0, w.Cards.Count + " cards, all off to begin with");
                    Check(w.Cards.Count(c => c.Picture != null) == 5 && w.Cards.Count(c => c.Switch != null) == 3, "five of them big, the other three in a line under them");
                    foreach (var room in new[] { new Size(1180, 760), new Size(960, 640), new Size(1600, 950) })
                    {
                        w.Width = room.Width; w.Height = room.Height;
                        w.UpdateLayout();
                        var view = Under<ScrollViewer>(page()).First(s => s.IsVisible && Under<Border>(s).Contains(w.Cards[0].Box));
                        var tops = w.Cards.Select(c => Math.Round(c.Box.TranslatePoint(new Point(0, 0), view).Y)).ToList();
                        Check(view.ScrollableHeight < 1 && tops.Distinct().Count() == 3 && tops.Take(2).Distinct().Count() == 1 && tops.Skip(2).Take(3).Distinct().Count() == 1 && tops.Skip(5).Distinct().Count() == 1 && w.Cards[0].Box.ActualWidth > w.Cards[1].Box.ActualWidth * 1.9 && Math.Abs(w.Cards[0].Box.ActualWidth - w.Cards[2].Box.ActualWidth - w.Cards[3].Box.ActualWidth - 12) <= 2, "all of them fit in a window of " + room.Width + " x " + room.Height + " without scrolling, three across, the keyboard as wide as two" + (view.ScrollableHeight < 1 ? "" : " (" + Math.Round(view.ScrollableHeight) + " too many)"));
                    }
                    w.Width = 1180; w.Height = 760;
                    var lost = OverlayKind.All.SelectMany(k => k.Sorts).Where(s => Presets.Find(s[2]) == null || Presets.Find(s[2]).Group != s[0]).Select(s => s[2]).ToList();
                    var homes = Presets.Groups.Where(g => OverlayKind.All.Count(k => k.Sorts.Any(s => s[0] == g[0])) != 1).Select(g => g[0]).ToList();
                    Check(lost.Count == 0 && homes.Count == 0, "every sort of look has one card it's under, and one it starts with" + (lost.Count + homes.Count == 0 ? "" : ": " + string.Join(", ", lost.Concat(homes))));
                    var over = card("keyboard");
                    string plain = over.Line.Text;
                    w.PointAt(over, over.Foot);
                    string byFoot = over.Line.Text;
                    w.PointAt(over, over.Picture);
                    w.UpdateLayout();
                    Check(plain == "" && byFoot == "Set up" && over.Line.Text == "Show" && over.Picture.Children.OfType<Border>().All(b => b == over.Badge), "pointing at a card says what a click does beside its name, with nothing over the picture");
                    var outside = w.Cards.Where(c => c.Picture != null).Where(c => { double left = c.Picture.TranslatePoint(new Point(0, 0), c.Box).X, right = c.Box.ActualWidth - left - c.Picture.ActualWidth; return left != 2 || right != 2 || c.Box.ActualWidth % 1 != 0; }).Select(c => c.Kind.Name).ToList();
                    Check(outside.Count == 0, "and every picture stays inside its card's outline" + (outside.Count > 0 ? ", but not " + string.Join(", ", outside.ToArray()) : ""));
                    press(card("keyboard").Picture);
                    w.UpdateLayout();
                    Check(ov.Order().Count == 1 && w.KindOn("keyboard") && card("keyboard").Badge.IsVisible && card("keyboard").Line.Text == "Hide" && w.OverlayView == "cards", "a click on a picture puts it on your screen without leaving the cards");
                    press(card("clicks").Picture);
                    Check(ov.Order().Count == 2 && ov.IsOn(ov.Order()[1]), "a second leaves the first alone");
                    press(card("keyboard").Picture);
                    w.UpdateLayout();
                    Check(ov.Order().Count == 2 && !w.KindOn("keyboard") && !card("keyboard").Badge.IsVisible && card("keyboard").Line.Text == "Show", "another click hides it, and keeps it with its place and colours"); w.PointAt(over, null);
                    Click(says("Turn all off"));
                    Check(!ov.Order().Any(ov.IsOn) && ov.Order().Count == 2, "Turn all off hides them"); w.UpdateLayout(); Click(says("Turn all on"));
                    Check(ov.Order().Count == 2 && ov.Order().All(ov.IsOn) && w.Cards.Count(c => c.On) == 2, "Turn all on shows the ones you set up, and adds nothing");
                    press(card("keyboard").Box);
                    w.UpdateLayout();
                    Check(w.OverlayView == "keyboard" && w.SelectedSource == ov.Order().First(x => OverlayKind.Of(x) == "keyboard") && says("All overlays") != null, "a click on a card opens its page, with yours picked");
                    Picture((FrameworkElement)w.Content, "cards-setup.png");
                });
                Pump(0.3);
                Ui(() =>
                {
                    string id = w.SelectedSource;
                    double wide = ov.PlaceOf(id).W;
                    var size = Under<Slider>(page()).Where(s => s.IsVisible).ToList();
                    bool moved = false;
                    foreach (var s in size) { double v = s.Value; s.Value = Math.Min(s.Maximum, v + s.TickFrequency * 4); if (Math.Abs(ov.PlaceOf(id).W - wide) > 0.0001) moved = true; s.Value = v; }
                    Check(moved && Math.Abs(ov.PlaceOf(id).W - wide) < 0.002, "its size slider makes it bigger, and back");
                    var labels = size.Select(s => Under<TextBlock>(VisualTreeHelper.GetParent(s)).Last()).ToList();   // what each is at, in the pill at the end of its line
                    var cut = labels.Where(t => { var g = (FrameworkElement)VisualTreeHelper.GetParent(VisualTreeHelper.GetParent(t)); return t.ActualWidth < 5 || t.TranslatePoint(new Point(t.ActualWidth, 0), g).X > g.ActualWidth + 1; }).Select(t => t.Text).ToList();
                    Check(labels.Count > 0 && cut.Count == 0, "the numbers beside the sliders aren't cut off" + (cut.Count == 0 ? "" : ": " + string.Join(", ", cut)));
                    int n = OverlayKind.All.Length; var went = new List<string>();
                    for (int i = 0; i < n; i++) { went.Add(w.OverlayView); var next = OverlayKind.All[(Array.FindIndex(OverlayKind.All, k => k.Id == w.OverlayView) + 1) % n]; Click(Under<Button>(page()).First(b => b.IsVisible && (b.ToolTip as string) == next.Name)); w.UpdateLayout(); if (Words(page()).Contains("Something went wrong")) went.Add("broken"); }
                    Check(went.Distinct().Count() == n && w.OverlayView == went[0], "the arrows go round all " + n + " pages");
                    Hit(w, Key.Escape);
                    Check(w.OverlayView == "cards" && ov.Order().Count == 2, "Esc goes back to the cards, and looking round changed nothing");
                    // ---- nothing set up yet: the main ones, none on top of another
                    foreach (string x in ov.Order().ToList()) ov.Remove(x);
                    w.OverlaysChanged();
                    w.UpdateLayout();
                    Click(says("Turn all on"));
                    var have = ov.Order().ToList();
                    Check(have.Count == OverlayKind.Main.Length + 2 && OverlayKind.Main.All(k => w.KindOn(k.Id)) && Overlays.MusicIds.All(ov.IsOn), "with nothing set up, Turn all on puts the " + OverlayKind.Main.Length + " main ones on");
                    var at = have.Select(x => { var p = ov.PlaceOf(x); return new Rect(p.X * 1920, p.Y * 1080, p.W * 1920, p.W * 1920 * ov.AspectOf(x)); }).ToList();
                    var over = new List<string>();
                    for (int i = 0; i < at.Count; i++) for (int j = i + 1; j < at.Count; j++) { var both = Rect.Intersect(at[i], at[j]); if (!both.IsEmpty && both.Width > 4 && both.Height > 4) over.Add(ov.NameOf(have[i]) + " / " + ov.NameOf(have[j])); }
                    Check(over.Count == 0 && at.All(r => r.Left >= -1 && r.Top >= -1 && r.Right <= 1921 && r.Bottom <= 1081), "and none covers another or hangs off the screen" + (over.Count == 0 ? "" : ": " + string.Join(", ", over)));

                    // ---- more than one under a card: a click brings back what was showing, or else only the one in its picture
                    foreach (string x in w.OverlaysOf("keyboard")) ov.Remove(x);
                    foreach (string x in new[] { "w-dark", "wm-dark", "wm-light" }) if (Presets.Find(x) != null) ov.AddPreset(x);
                    var three = w.OverlaysOf("keyboard");
                    foreach (string x in three) ov.SetOn(x, false);
                    w.OverlaysChanged();
                    string shown = w.CardPick(OverlayKind.Find("keyboard"));
                    w.TurnKind("keyboard", true);
                    Check(three.Count == 3 && three.All(x => ov.IsOn(x) == (x == shown)), "with " + three.Count + " hidden under one card, a click shows only the one in its picture");
                    foreach (string x in three) ov.SetOn(x, x != "preset:w-dark");
                    w.TurnKind("keyboard", false);
                    bool none = !w.KindOn("keyboard") && w.CardPick(OverlayKind.Find("keyboard")) != "preset:w-dark";
                    w.TurnKind("keyboard", true);
                    Check(none && three.All(x => ov.IsOn(x) == (x != "preset:w-dark")), "hidden and shown again, it's the same ones as before");
                    foreach (string x in three.Where(x => x != "preset:w-dark")) ov.Remove(x);
                    ov.SetOn("preset:w-dark", true);
                    w.OpenCard(OverlayKind.Find("keyboard")); w.UpdateLayout();
                    Func<string, RadioButton> sort = s => Under<RadioButton>(page()).FirstOrDefault(r => r.IsVisible && ("sort:" + s).Equals(r.Tag));
                    Check(new[] { "wasd", "board" }.All(s => sort(s) != null) && Under<RadioButton>(page()).Count(r => r.IsVisible && r.Tag is string && ((string)r.Tag).StartsWith("sort:")) == 2 && sort("wasd").IsChecked == true, "its page has WASD and Full, and opens on yours");
                    w.Width = 960; w.Height = 640; w.UpdateLayout();
                    var tight = Under<RadioButton>(page()).Where(r => r.IsVisible && r.Tag is string && ((string)r.Tag).StartsWith("sort:")).Where(r => { var t = new TextBlock { Text = (string)r.Content, FontSize = r.FontSize, FontFamily = r.FontFamily, FontWeight = r.FontWeight }; t.Measure(new Size(999, 99)); return t.DesiredSize.Width + r.Padding.Left + r.Padding.Right > r.ActualWidth; }).Select(r => (string)r.Content).ToList();
                    Check(tight.Count == 0, "their names fit in the smallest window" + (tight.Count > 0 ? ", but not " + string.Join(", ", tight.ToArray()) : ""));
                    w.Width = 1180; w.Height = 760; w.UpdateLayout();
                    sort("wasd").IsChecked = true; int keys = w.Picker.Shown; bool first = w.Picker.Group == "wasd";
                    sort("board").IsChecked = true;
                    Check(first && keys > 0 && w.Picker.Group == "board" && w.Picker.Shown > 0 && w.OverlayView == "keyboard", "a click on the other one shows those");
                    // looks with a mouse beside the keys, or for one kind of game, aren't offered any more; one you have stays yours
                    w.OpenKind("wasd"); w.Picker.ShowAll(); w.UpdateLayout();
                    int offered = w.Picker.Shown;
                    ov.AddPreset("g-rhythm");
                    w.OpenKind("wasd"); w.Picker.ShowAll(); w.UpdateLayout();
                    Check(offered == Presets.All.Count(x => x.Group == "wasd" && !x.Old) && Presets.All.Count(x => x.Old) > 40 && w.Picker.Shown == offered + 1 && ov.IsOn("preset:g-rhythm") && OverlayKind.Of("preset:g-rhythm") == "keyboard", "the ones with a mouse or for a game are gone, except one that's on your screen (" + offered + " left)");
                    ov.Remove("preset:g-rhythm"); ov.SetOn("preset:w-dark", true);
                    w.OpenKind("board"); w.UpdateLayout();
                    Check(w.OverlayView == "keyboard" && w.Picker.Group == "board" && sort("board").IsChecked == true, "the whole keyboards are under Keyboard");
                    w.OpenKind("cards"); w.UpdateLayout();
                    // ---- the small ones
                    var cam = w.Cards.First(c => c.Kind.Id == Overlays.CamId);
                    Action flip = () => { cam.Switch.IsChecked = cam.Switch.IsChecked != true; cam.Switch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); w.UpdateLayout(); };
                    flip();
                    bool there = ov.IsOn(Overlays.CamId) && cam.Switch.IsChecked == true && w.OverlayView == "cards";
                    flip();
                    Check(there && !ov.IsOn(Overlays.CamId) && cam.Switch.IsChecked == false, "the switch on a small one shows and hides it");
                    ov.Remove(Overlays.CamId); w.OverlaysChanged(); w.UpdateLayout();

                    // ---- colours: one row of them for all your overlays, and one for each
                    Action<UIElement> press = on => { on.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent }); w.UpdateLayout(); };
                    Func<string, Border> dot = tip => Under<Border>(page()).FirstOrDefault(b => b.IsVisible && tip.Equals(b.ToolTip));
                    Func<string, bool> ringed = tip => dot(tip).BorderBrush == UI.B("TextBrush");
                    Func<string, List<string>> colours = want => ov.Order().Where(x => Overlays.PresetOf(x) != null && Overlays.PresetOf(x).HasColour && (ov.UseOf(x).Colour.Length > 0 ? ov.UseOf(x).Colour : Overlays.PresetOf(x).Colour ?? S.Accent) != want).Select(x => ov.NameOf(x)).ToList();
                    string clicks = ov.Order().First(x => OverlayKind.Of(x) == "clicks"), wasd = ov.Order().First(x => OverlayKind.Of(x) == "keyboard");
                    var places = ov.Order().Select(x => x + ov.PlaceOf(x)).ToList();
                    Check(ringed("Sky blue") && colours("#FF6B9A").Count > 2, "the colours are along the top of Overlays, yours has a ring round it");
                    press(dot("Pink"));
                    Check(S.Accent == "#FF6B9A" && core.AccentColor == Color.FromRgb(0xFF, 0x6B, 0x9A) && colours("#FF6B9A").Count == 0 && ringed("Pink") && !ringed("Sky blue") && w.OverlayView == "cards", "one click makes every overlay you have pink, the ones with a colour of their own too" + (colours("#FF6B9A").Count == 0 ? "" : ": not " + string.Join(", ", colours("#FF6B9A"))));
                    Check(ov.Order().Select(x => x + ov.PlaceOf(x)).SequenceEqual(places), "and they stay the size they were, where they were");
                    foreach (string x in w.OverlaysOf("mice")) ov.Remove(x);
                    w.TurnKind("mice", true);
                    Check(w.KindOn("mice") && colours("#FF6B9A").Count == 0, "one you add after that starts in it too");
                    w.OpenOverlay(wasd); w.UpdateLayout();
                    Check(ringed("Pink") && dot("Back to the colour it came with") == null, "an overlay's own page has the same colours");
                    press(dot("Green"));
                    Check(ov.UseOf(wasd).Colour == "#4ADE80" && ringed("Green") && S.Accent == "#FF6B9A" && ov.UseOf(clicks).Colour == "#FF6B9A", "picking one there colours only that overlay");
                    press(dot("Back to the colour it came with"));
                    Check(ov.UseOf(wasd).Colour == "" && ringed("Pink"), "and it can go back");
                    w.OpenKind(Overlays.StatsId); w.UpdateLayout();
                    Check(ringed("Pink") && Words(w).Contains("Colour, for all your overlays"), "Performance shares the colour of all of them, and says so");
                    press(dot("White"));
                    Check(S.Accent == "#FFFFFF" && colours("#FFFFFF").Count == 0 && ringed("White"), "picking it there colours all of them");

                    // ---- colour sets, on their own page
                    w.OpenKind(Overlays.LookId); w.UpdateLayout();
                    Func<string, Border> tile = called => Under<Border>(page()).FirstOrDefault(b => b.IsVisible && ("look:" + called).Equals(b.Tag));
                    Check(tile("") != null && tile("Test red") != null && tile("Test blue") != null && !ov.Order().Contains(Overlays.LookId), "your colour sets are on its page as pictures, none on");
                    press(tile("Test red"));
                    Check(S.LookSet == "Test red" && ov.IsOn(Overlays.LookId) && w.OverlayView == Overlays.LookId, "a click puts one on what you save");
                    press(tile("Test blue"));
                    Check(S.LookSet == "Test blue" && ov.IsOn(Overlays.LookId), "another click swaps it");
                    press(tile(""));
                    Check(!ov.IsOn(Overlays.LookId), "None takes it off");
                    press(tile("Test blue"));
                    var bin = Under<Border>(tile("Test blue")).First(b => "Delete it".Equals(b.ToolTip));
                    press(bin);
                    bool asked = File.Exists(Path.Combine(sets, "Test_blue.cube")) && ov.IsOn(Overlays.LookId);
                    Click(Under<Button>(w).First(b => b.IsVisible && Words(b) == "Delete"));
                    w.UpdateLayout();
                    Check(asked && !File.Exists(Path.Combine(sets, "Test_blue.cube")) && tile("Test blue") == null && tile("Test red") != null && S.LookSet == "" && !ov.Order().Contains(Overlays.LookId), "deleting one asks first, then takes it off what you save");

                    // ---- the crosshair has no tab: it's set up from Settings
                    w.Navigate("general"); w.UpdateLayout();
                    Click(says("Set it up"));
                    Check(w.Current == "crosshair" && Under<RadioButton>(w).Where(r => r.IsVisible && r.GroupName == "nav").All(r => !"Colours".Equals(r.Content) && !"Crosshair".Equals(r.Content)), "the crosshair opens from Settings, and neither it nor Colours is in the menu");
                });
                Check(WaitFor(() => { bool r = false; Ui(() => r = LookPreview.Ready(ColorSets.Find("Test red")) != null); return r; }, 5000), "a colour set's picture is made in the background");
            }
            finally
            {
                ColorSets.Folder = setsWas;
                Ui(() => { if (w != null) w.Close(); core.Overlays = ovWas; core.Crosshair = crossWas; core.Music = musicWas; OverlayScreen.Scale = scaleWas; OverlayScreen.Bounds = boundsWas; });
                PutBack(S, was);
                Ui(() => core.ApplyAccent());
            }
        }
    }
}
