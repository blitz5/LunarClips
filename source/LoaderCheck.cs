using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Sovereign
{
    static partial class SelfCheck
    {
        static T Over<T>(DependencyObject o) where T : DependencyObject
        {
            while (o != null && !(o is T)) o = System.Windows.Media.VisualTreeHelper.GetParent(o);
            return (T)o;
        }

        /// <summary>The startup window, off the screen: how long it takes, picking one of the two apps, signing in and your pictures;
        /// then the menu by the clock.</summary>
        static void Loader(Core core)
        {
            var S = core.S;
            string name = S.ProfileName, accent = S.Accent, colour = S.ProfileColor, picture = S.ProfileAvatar, banner = S.ProfileBanner;
            bool remember = S.RememberMe, signed = S.SignedIn;
            int alive = LoaderWindow.AliveFor;
            string folder = Path.Combine(dir, "profile");
            Directory.CreateDirectory(folder);
            Ui(() => { LoaderWindow.StoreFolder = folder; LoaderWindow.AliveFor = 300; });
            try
            {
                Func<LoaderWindow> open = () => { LoaderWindow w = null; Ui(() => { w = new LoaderWindow(core) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, ShowActivated = false, ShowInTaskbar = false }; w.Show(); }); return w; };
                Func<Func<bool>, int, bool> wait = (ok, ms) => { var sw = Stopwatch.StartNew(); bool yes = false; while (!yes && sw.ElapsedMilliseconds < ms) { Ui(() => yes = ok()); if (!yes) Thread.Sleep(15); } return yes; };
                Action<Func<System.Windows.Controls.Button>> press = b => Ui(() => b().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
                Func<LoadStep[]> four = () => new[] { new LoadStep("one", () => "one is done"), new LoadStep("two", () => "two is done"), new LoadStep("three", () => "three is done"), new LoadStep("four", () => "four is done") };
                // what sticks out of the box, if anything
                Func<LoaderWindow, bool, string> sticks = (w, scrolls) =>
                {
                    var box = (FrameworkElement)w.Content;
                    box.UpdateLayout();
                    return string.Concat(Under<FrameworkElement>(box).Where(t => t.IsVisible && (t is SharpText || t is System.Windows.Controls.Button || t is TextBox) && !(scrolls && Over<ScrollViewer>(t) != null)).Where(t => { var r = t.TransformToAncestor(box).TransformBounds(new Rect(t.RenderSize)); return r.Left < 10 || r.Right > box.ActualWidth - 10 || r.Top < 8 || r.Bottom > box.ActualHeight - 10; })
                        .Select(t => ", not " + (t is SharpText ? ((SharpText)t).Text : t.GetType().Name + " " + System.Windows.Automation.AutomationProperties.GetName(t))));
                };
                Func<LoaderWindow, string> inside = w => sticks(w, false);
                int opened = 0;
                string at = null;
                Action<string> finished = p => { opened++; at = p; };

                Check(News.All[0].Number == Core.Version, "\"What's new\" starts with this version: " + News.All[0].Number);
                Check(News.All.All(v => v.Lines.Length > 0 && v.Lines.All(l => l.Length == 2 && (l[0] == "Added" || l[0] == "Fixed" || l[0] == "Removed"))), "every line in it says if something was added, fixed or removed");

                // signed in: ready quickly, then it waits for you to pick an app
                Ui(() => { S.ProfileName = "Test User"; S.ProfileAvatar = S.ProfileBanner = ""; S.RememberMe = true; S.SignedIn = true; });
                var a = open();
                bool gone = false;
                Ui(() => a.Closed += (s, e) => gone = true);
                var clock = Stopwatch.StartNew();
                Ui(() => a.Run(four(), () => false, finished));
                bool there = wait(() => a.Waits, 6000);
                long took = clock.ElapsedMilliseconds;
                Check(there && took < 1700, "it's ready after " + took + " ms");
                string told1 = Ui2(() => string.Join(" / ", a.Said) + " / " + a.Heading + " / " + a.Status);
                Check(told1 == "one is done / two is done / three is done / four is done / welcome back, Test User / ready / pick one", "it shows what each step found: " + told1);
                Check(wait(() => a.Settled, 6000) && opened == 0, "then it waits for you to pick an app, and after a while nothing in it moves");
                string keys = Ui2(() => string.Join(" | ", new[] { a.SovereignKey, a.EnhancementsKey }.Select(x => x.IsVisible + " " + string.Join(", ", Under<SharpText>(x).Select(t => t.Text)) + ": " + x.ToolTip)));
                Check(keys == "True sovereign: Clips, overlays and music | True enhancements: Mouse, keyboard, macros and microphone", "there are two: " + keys);
                Check(Ui2(() => inside(a)) == "", "everything is inside the box" + Ui2(() => inside(a)));
                press(() => a.SovereignKey);
                Check(wait(() => gone, 2000) && opened == 1 && at == null, "Sovereign opens Sovereign, and the startup window closes");

                opened = 0;
                var n1 = open();
                Ui(() => n1.Run(four(), () => false, finished));
                wait(() => n1.Waits, 4000);
                press(() => n1.EnhancementsKey); press(() => n1.SovereignKey);
                Check(wait(() => opened == 1, 2000) && at == MainWindow.TweaksApp, "Enhancements opens the other one, and a second click changes nothing any more");

                // picked before it's ready: it opens by itself, and you can change your mind
                opened = 0;
                var early = open();
                Ui(() => early.Run(four(), () => false, finished));
                Func<string> lit = () => Ui2(() => early.Under + " " + (early.SovereignKey.BorderBrush == early.EnhancementsKey.BorderBrush ? "none" : ((System.Windows.Media.SolidColorBrush)early.SovereignKey.BorderBrush).Color.R > 150 ? "left" : "right"));
                string before = lit();
                press(() => early.EnhancementsKey);
                string first = lit();
                press(() => early.SovereignKey);
                string second = lit();
                Check(before == "build " + Core.Version + " none" && first == "opening enhancements right" && second == "opening sovereign left" && opened == 0, "one clicked while it loads lights up: " + before + " / " + first + " / " + second);
                Check(wait(() => opened == 1, 4000) && at == null, "and the last one you clicked opens as soon as it's ready");

                // the gear: settings in the loader itself
                bool voice = S.WelcomeVoice, windows = S.StartWithWindows, updates = S.AutoUpdate;
                string themeWas = S.Theme, styleWas = S.StyleColour, languageWas = S.Language, firstWas = S.OpenFirst;
                int menuWas = S.MenuScale, smallWas = S.WindowScale;
                try
                {
                    opened = 0;
                    Ui(() => { S.RememberMe = true; S.Theme = "dark"; S.StyleColour = ""; S.Language = "en"; S.OpenFirst = "ask"; S.MenuScale = 0; S.WindowScale = 100; core.UseLook(); });
                    var g = open();
                    Func<string, ButtonBase> named = text => Under<ButtonBase>(g.Options).First(x => System.Windows.Automation.AutomationProperties.GetName(x) == text);
                    Action<string> tick = text => Ui(() => { var t = (ToggleButton)named(text); t.IsChecked = t.IsChecked != true; t.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); });
                    Action<string> click = text => Ui(() => named(text).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
                    Ui(() => g.Run(four(), () => false, finished));
                    press(() => g.EnhancementsKey); press(() => g.Gear);
                    Check(Ui2(() => g.InSettings && g.Heading == "settings" && g.Options.IsVisible && !g.SovereignKey.IsVisible), "the gear shows the settings in the same box");
                    Check(wait(() => g.Said.Contains("four is done"), 4000), "it goes on loading behind them");
                    Thread.Sleep(500);
                    Check(opened == 0 && Ui2(() => g.InSettings), "and an app you picked before doesn't open while you're in there");
                    Check(Ui2(() => inside(g)) == "", "they all fit in the box" + Ui2(() => inside(g)));
                    Func<string> texts = () => Ui2(() => { g.UpdateLayout(); return string.Join("|", Under<SharpText>(g.Options).Select(t => t.Text).Where(t => t.Length > 1)); });
                    string all = texts();
                    Check(all == "language|english|menu scale|auto|windows scale|100%|style|dark|colour|open first|ask me|welcome voice|start with windows|remember me|automatic updates|back|about", "what's there: " + all);
                    Check(Ui2(() => ((ToggleButton)named("welcome voice")).IsChecked == S.WelcomeVoice && ((ToggleButton)named("start with windows")).IsChecked == S.StartWithWindows && ((ToggleButton)named("automatic updates")).IsChecked == S.AutoUpdate), "the boxes show what's on");

                    // every language, and the words that don't fit
                    string cut = "", went = "";
                    for (int i = 1; i < Lang.All.Length; i++)
                    {
                        click("language, more");
                        went += Ui2(() => S.Language == Lang.All[i][0] && Lang.Now == S.Language && Lang.T("language") != "language") ? "" : " " + Lang.All[i][0];
                        cut += Ui2(() => inside(g) + string.Concat(Under<SharpText>(g.Options).Where(t => t.IsVisible && t.Cut).Select(t => " " + S.Language + ": " + Lang.T(t.Text))));
                        press(() => g.AboutKey);
                        cut += Ui2(() => string.Concat(Under<ButtonBase>(g.Options).SelectMany(b => Under<SharpText>(b)).Where(t => t.Cut).Select(t => " " + S.Language + ": " + Lang.T(t.Text))));
                        click("back");
                    }
                    Check(went == "" && Ui2(() => !named("language, more").IsEnabled), "all " + Lang.All.Length + " languages can be picked" + went);
                    Check(cut == "", "and their words fit" + cut);
                    for (int i = 1; i < Lang.All.Length; i++) click("language, less");
                    Check(S.Language == "en" && Ui2(() => Lang.T("language")) == "language" && texts() == all, "and back to English");

                    // how big: the box round the same middle, the letters made that big
                    Func<Point> place = () => Ui2(() => new Point(g.Left + g.Width / 2, g.Top + g.Height / 2));
                    Point centre = place(); double wide = Ui2(() => g.Width);
                    string sizes = "";
                    foreach (int step in new[] { 110, 125, 150, 175, 200 }) { click("windows scale, more"); sizes += S.WindowScale == step && Ui2(() => Math.Abs(g.Width - wide * step / 100) < 1.5) && Ui2(() => inside(g)) == "" ? "" : " " + step; }
                    Check(sizes == "" && (place() - centre).Length < 4, "windows scale makes it bigger, everything still inside, in the same place" + sizes + ", " + (place() - centre));
                    for (int i = 0; i < 7; i++) if (Ui2(() => named("windows scale, less").IsEnabled)) click("windows scale, less");
                    Check(S.WindowScale == 75 && Ui2(() => inside(g)) == "" && Ui2(() => Math.Abs(g.Width - wide * 0.75)) < 1.5, "and smaller");
                    click("windows scale, more"); click("windows scale, more");
                    Check(S.WindowScale == 100 && Ui2(() => g.Width) == wide, "back to 100% it's as it was");
                    click("menu scale, more"); int menu = S.MenuScale; click("menu scale, less");
                    Check(menu == 75 && S.MenuScale == 0, "menu scale goes from auto to 75% and back");

                    // style
                    Func<string> tint = () => Ui2(() => ((System.Windows.Media.SolidColorBrush)g.Resources["Tint"]).Color.ToString());
                    string plain = tint();
                    click("Sky blue");
                    Check(S.StyleColour == "#5AB4FF" && tint() == "#FF5AB4FF" && Ui2(() => Themes.AccentHex) == "#5AB4FF" && S.Accent == accent, "a colour changes the app and this window, not your overlays");
                    click("White");
                    Check(S.StyleColour == "" && tint() == plain && Ui2(() => Themes.AccentHex) == "#F4F4F6", "and white is back to normal");
                    click("style, more"); bool light = Ui2(() => Themes.Light); click("style, less");
                    Check(light && S.Theme == "dark" && !Ui2(() => Themes.Light), "light and dark");

                    tick("welcome voice"); tick("remember me"); tick("start with windows"); tick("automatic updates");
                    Check(S.WelcomeVoice != voice && !S.RememberMe && S.StartWithWindows != windows && S.AutoUpdate != updates, "each box switches its own setting");
                    tick("remember me"); tick("welcome voice"); tick("start with windows"); tick("automatic updates");
                    Check(S.RememberMe && S.WelcomeVoice == voice && S.StartWithWindows == windows && S.AutoUpdate == updates, "and back");

                    press(() => g.AboutKey);
                    string about = texts();
                    Check(Ui2(() => g.InAbout && g.Heading == "about") && about.StartsWith("what's new in " + Core.Version + "|") && about.Contains("|" + News.All[0].Lines[0][1] + "|") && about.EndsWith("|back|check for updates") && Ui2(() => sticks(g, true)) == "", "about has the version and what's new: " + about + Ui2(() => sticks(g, true)));
                    click("back");
                    Check(Ui2(() => !g.InAbout && g.InSettings) && texts() == all, "back: the settings again");
                    click("back");
                    Check(wait(() => opened == 1, 2000) && at == MainWindow.TweaksApp, "back once more: the app you had picked opens");

                    opened = 0;
                    var g2 = g = open();
                    Ui(() => g2.Run(four(), () => false, finished));
                    press(() => g2.Gear); click("back");
                    bool same = Ui2(() => !g2.InSettings && g2.Heading == "starting up" && g2.SovereignKey.IsVisible);
                    Check(same && wait(() => g2.Waits, 4000) && opened == 0 && Ui2(() => g2.Heading) == "ready", "without one picked, back shows the two apps again");
                    press(() => g2.Gear);
                    Check(Ui2(() => !g2.Waits && g2.Heading == "settings") && opened == 0, "the gear works when it's ready too");
                    click("open first, more"); click("open first, more");
                    Check(S.OpenFirst == "enhancements" && opened == 0, "open first: Enhancements");
                    click("back");
                    Check(wait(() => opened == 1, 3000) && at == MainWindow.TweaksApp, "then that one opens");

                    // one of the two by itself
                    opened = 0;
                    var h = open();
                    Ui(() => h.Run(four(), () => false, finished));
                    Check(Ui2(() => h.Under) == "opening enhancements" && wait(() => opened == 1, 6000) && at == MainWindow.TweaksApp, "the next time it opens by itself");
                    opened = 0;
                    var h2 = open();
                    Ui(() => h2.Run(four(), () => false, finished));
                    press(() => h2.SovereignKey);
                    Check(wait(() => opened == 1, 6000) && at == null, "unless you click the other one");
                    opened = 0;
                    var h3 = open();
                    Ui(() => h3.Run(four(), () => false, finished));
                    press(() => h3.Gear);
                    Thread.Sleep(1900);
                    Check(opened == 0 && Ui2(() => h3.InSettings), "or open the gear");
                    Ui(() => h3.Close());
                }
                finally { Ui(() => { S.WelcomeVoice = voice; S.StartWithWindows = windows; S.AutoUpdate = updates; S.RememberMe = true; S.Theme = themeWas; S.StyleColour = styleWas; S.Language = languageWas; S.OpenFirst = firstWas; S.MenuScale = menuWas; S.WindowScale = smallWas; core.UseLook(); }); }

                // a step that fails says why, the rest still runs, and it waits so you can read it, even with one picked
                opened = 0;
                const string longest = "Sovereign couldn't unpack its recording tools. Check there is free space on your C: drive.";
                var b1 = open();
                var bad = four();
                bad[1] = new LoadStep("two", () => { throw new Exception(longest); });
                Ui(() => b1.Run(bad, () => false, finished));
                press(() => b1.SovereignKey);
                bool told = wait(() => b1.Waits, 4000);
                Thread.Sleep(300);
                string shows = Ui2(() => string.Join("|", Under<SharpText>((DependencyObject)b1.Content).Where(t => t.IsVisible && t.Text == longest).Select(t => t.ActualHeight > 25 && t.ActualHeight <= 50 ? "fits" : "height " + t.ActualHeight)));
                Check(told && opened == 0 && Ui2(() => b1.Trouble) == longest && shows == "fits" && Ui2(() => b1.Heading) == "something went wrong" && b1.Said.Contains("four is done"), "a step that fails says why in full and waits for you to read it, and the rest still runs (" + shows + ")");
                press(() => b1.SovereignKey); press(() => b1.SovereignKey);
                Check(wait(() => opened > 0, 2000), "and the app still opens");
                Thread.Sleep(300);
                Check(opened == 1, "pressing it twice opens it once");

                // signing in
                opened = 0;
                Ui(() => S.SignedIn = false);
                var c = open();
                Ui(() => c.Run(four(), () => !core.SignedIn, finished));
                Check(Ui2(() => !c.SovereignKey.IsVisible && !c.EnhancementsKey.IsVisible && !c.Gear.IsVisible), "signed out, the two apps and the settings aren't there while it loads");
                bool asks = wait(() => c.AtLogin, 4000);
                Check(asks && opened == 0 && Ui2(() => c.NameField.Text + ", " + c.Says) == "Test User, sign in to continue", "then it asks, with your name filled in");
                Check(Ui2(() => !c.Waits && !c.SovereignKey.IsVisible && !c.EnhancementsKey.IsVisible), "and still without the two apps");
                Check(wait(() => c.Settled, 6000), "nothing moves while it waits for you to sign in");
                Check(Ui2(() => inside(c)) == "", "that is all inside the box too" + Ui2(() => inside(c)));
                Ui(() => c.NameField.Text = "   ");
                press(() => c.Enter);
                Thread.Sleep(300);
                Check(opened == 0 && !core.SignedIn && Ui2(() => c.Says) == "type a name first", "no name: it says so and stays");
                Ui(() => { c.NameField.Text = "  New Name "; c.Remember.IsChecked = false; });
                Check(Ui2(() => c.Says) == "sign in to continue", "typing takes that message away");
                press(() => c.Enter); press(() => c.Enter);
                Check(wait(() => c.Waits, 2000) && c.Said.Last() == "welcome back, New Name" && Ui2(() => c.SovereignKey.IsVisible) && opened == 0, "with a name, you can pick an app");
                press(() => c.EnhancementsKey);
                Check(wait(() => opened == 1, 2000) && at == MainWindow.TweaksApp, "and that one opens");
                Check(S.ProfileName == "New Name" && !S.RememberMe && S.SignedIn, "it keeps the name and \"remember me\"");
                Check(S.Accent == accent && S.ProfileColor == colour && S.ProfileAvatar == "" && S.ProfileBanner == "", "your overlays' colour and your pictures stay as they are");
                string saved = File.Exists(AppSettings.SaveTo) ? File.ReadAllText(AppSettings.SaveTo) : "";
                Check(saved.Contains("ProfileName=New Name") && saved.Contains("SignedIn=True"), "and it's saved");

                // the first time, with the longest name there can be
                opened = 0;
                Ui(() => { S.ProfileName = ""; S.SignedIn = false; });
                var d = open();
                Ui(() => d.ShowLogin(finished));
                Check(Ui2(() => d.Says) == "pick a name to start", "the first time, it asks for a name");
                Ui(() => d.NameField.Text = new string('W', 32));
                press(() => d.Enter);
                Thread.Sleep(300);
                string outside = Ui2(() => inside(d));
                Check(outside == "" && d.Said.Last() == "welcome, " + new string('W', 32), "the longest name there can be stays inside the box" + outside);
                Ui(() => d.Close());
                Check(opened == 0, "and closing it there opens nothing");

                // your pictures (chosen in Settings): a private copy, and only that one goes when you take it away
                string png = Path.Combine(dir, "my banner.png"), junk = Path.Combine(dir, "junk.png");
                Ui(() =>
                {
                    var dv = new System.Windows.Media.DrawingVisual();
                    using (var dc = dv.RenderOpen()) dc.DrawRectangle(System.Windows.Media.Brushes.SlateGray, null, new Rect(0, 0, 600, 150));
                    var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(600, 150, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    rtb.Render(dv);
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                    using (var fs = File.Create(png)) enc.Save(fs);
                });
                File.WriteAllText(junk, "not a picture");
                string pick = junk, why = "";
                LoaderWindow.Picker = () => pick;
                string none = Ui2(() => LoaderWindow.PickPicture(null, "banner", w => why = w));
                Check(none == null && why.StartsWith("Couldn't open"), "a file that isn't a picture is refused: " + why);
                pick = png;
                string kept = Ui2(() => LoaderWindow.PickPicture(null, "banner", w => why = w));
                Check(Path.GetDirectoryName(kept) == folder && Path.GetFileName(kept).StartsWith("banner") && File.Exists(kept) && File.Exists(png), "a banner is kept as a copy");
                LoaderWindow.Forget(kept); LoaderWindow.Forget(png);
                Check(!File.Exists(kept) && File.Exists(png), "a banner you remove is gone, your own file isn't");
                string news = Ui2(() => { var l = LoaderWindow.NewsList(2); l.Measure(new Size(600, 4000)); l.Arrange(new Rect(l.DesiredSize)); l.UpdateLayout(); return string.Join("|", Under<TextBlock>(l).Select(t => t.Text)); });
                Check(news.StartsWith(Core.Version + "|" + News.All[0].Date + "|" + News.All[0].Lines[0][0] + "|" + News.All[0].Lines[0][1]) && news.Contains(News.All[1].Number) && !news.Contains("|" + News.All[2].Number + "|"), "Settings has what's new, newest first");

                // the menu by the clock: its rows, without opening it over your screen
                TrayMenu tm = null;
                var did = new List<string>();
                string keySave = S.HotkeySaveReplay, keyRecord = S.HotkeyRecord;
                try
                {
                    Ui(() =>
                    {
                        S.HotkeySaveReplay = "Ctrl+Alt+Z"; S.HotkeyRecord = "";
                        tm = new TrayMenu(core) { Instead = did.Add };
                        tm.Content = null;
                        tm.Pane.Measure(new Size(600, 900)); tm.Pane.Arrange(new Rect(tm.Pane.DesiredSize)); tm.Pane.UpdateLayout();
                    });
                    Func<List<System.Windows.Controls.Button>> buttons = () => Under<System.Windows.Controls.Button>(tm.Pane).ToList();
                    Ui(() => { foreach (var b in buttons()) b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); });
                    string heard = string.Join(", ", did), wanted = "Save clip, Start recording, Take screenshot, Instant replay " + (S.ReplayEnabled ? "off" : "on") + ", Open Sovereign, Open Enhancements, Open clips folder, Quit Sovereign";
                    Check(heard == wanted, "the menu by the clock: every row does its own thing (" + heard + ")");
                    string shownKeys = Ui2(() => string.Join("|", buttons().Take(2).Select(b => string.Join("+", Under<System.Windows.Controls.TextBlock>(b).Select(t => t.Text).Where(t => t.Length > 0 && t[0] < '\uE000')))));
                    Check(shownKeys == "Save clip+Ctrl+Alt+Z|Start recording", "it shows each hotkey as keys, and nothing where there is none (" + shownKeys + ")");
                    string state = Ui2(() => { tm.Refresh(); return string.Join("", Under<System.Windows.Controls.TextBlock>(tm.Pane).Where(t => t.Text == core.StatusText()).Select(t => t.Text)); });
                    Check(state == core.StatusText() && did.Count == 8, "the line at the top says what Sovereign is doing, and following it clicks nothing (" + state + ")");
                }
                finally { Ui(() => { S.HotkeySaveReplay = keySave; S.HotkeyRecord = keyRecord; if (tm != null) tm.Close(); }); }
                var screen = new Rect(0, 0, 1920, 1032);
                var menuSize = new Size(304, 400);
                Func<double, double, Rect> put = (x, y) => { var p = TrayMenu.Spot(new Point(x, y), menuSize, screen); return new Rect(p.X + 18, p.Y + 18, menuSize.Width - 36, menuSize.Height - 36); };
                var corner = put(1700, 1060); var middle = put(600, 800); var top = put(5, 3);
                Check(new[] { corner, middle, top }.All(r => screen.Contains(r)) && corner.Bottom == 1024 && corner.Right == 1700 && middle.Left == 600 && middle.Bottom == 800, "it opens above the taskbar and always fits on the screen (" + corner + ")");

                // and for real, on a made-up screen far to the left: it opens where it should, comes into view, and Esc closes it
                TrayMenu real = null;
                bool shut = false;
                Ui(() => { real = new TrayMenu(core) { Instead = did.Add }; real.Closed += (s, e) => shut = true; real.OpenAt(new System.Drawing.Point(-28100, 1060), new System.Drawing.Rectangle(-30000, 0, 1920, 1032), false); });
                bool seen = wait(() => real.Opacity == 1, 2000);
                string where = Ui2(() => { var r = new Rect(real.Left + 18, real.Top + 18, real.ActualWidth - 36, real.ActualHeight - 36); var src = PresentationSource.FromVisual(real).CompositionTarget.TransformToDevice; r.Scale(src.M11, src.M22); return new Rect(-30000, 0, 1920, 1032).Contains(r) && r.Right > -28500 && r.Bottom > 1000 ? "in the corner" : r.ToString(); });
                Ui(() => real.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(real), 0, System.Windows.Input.Key.Escape) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent }));
                Check(seen && where == "in the corner" && wait(() => shut, 1000), "opened by a right-click at the clock it comes up " + where + ", and Esc closes it");

                // closed half-way: nothing opens afterwards
                opened = 0;
                var half = open();
                Ui(() => half.Run(four(), () => false, finished));
                press(() => half.SovereignKey);
                Thread.Sleep(250);
                Ui(() => half.Close());
                Thread.Sleep(1500);
                Check(opened == 0, "closed while it loads: nothing opens after that");

                // what the real steps cost on this computer
                clock.Restart(); int n = Displays.List().Count; long t1 = clock.ElapsedMilliseconds;
                clock.Restart(); int clips = core.Lib.Scan().Count; long t2 = clock.ElapsedMilliseconds;
                Say("  the real steps here: " + n + " display(s) in " + t1 + " ms, " + (clips > 0 ? "your clips" : "no clips") + " in " + t2 + " ms");
            }
            finally
            {
                LoaderWindow.Picker = null; LoaderWindow.StoreFolder = null; LoaderWindow.AliveFor = alive;
                Ui(() => { S.ProfileName = name; S.Accent = accent; S.ProfileColor = colour; S.ProfileAvatar = picture; S.ProfileBanner = banner; S.RememberMe = remember; S.SignedIn = signed; });
            }
        }

        static T Ui2<T>(Func<T> f) { T v = default(T); Ui(() => v = f()); return v; }
    }
}
