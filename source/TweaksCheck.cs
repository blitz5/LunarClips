using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Sovereign
{
    // Self-test: Sovereign Tweaks. Windows' settings are made-up values here; this PC's are only read, to see that they stay.
    static partial class SelfCheck
    {
        /// <summary>Mouse and keyboard settings as they are on a new Windows.</summary>
        internal static Dictionary<string, string> MadeUpInput()
        {
            return new Dictionary<string, string> { { "accel", InputTweaks.AccelOn }, { "speed", "10" }, { "scroll", "3" }, { "double", "500" }, { "delay", "1" }, { "rate", "31" }, { "popups", "510 4 62" }, { "filter", "122 1000 1000 500 0" }, { "usb", "1 11 -22 33 44" }, { "windowed", "0" }, { "menu", "400" } };
        }

        static void TweaksTest(Core core)
        {
            var S = core.S;
            string[] all = InputTweaks.Mouse.Concat(InputTweaks.Keys).ToArray();
            Func<string> now = () => string.Join("; ", all.Select(w => w + " " + InputTweaks.Read(w)));
            InputTweaks.Test = null;
            string real = now(), before = S.TweaksBefore;
            Check(all.All(w => InputTweaks.Read(w) != null), "it can read every one of Windows' settings on this PC");
            bool macros = S.MacrosOn;
            string keysOff = S.KeysOff, glow = S.TweakGlow;
            int bright = S.TweakLight;
            MainWindow t = null, main = null;
            var field = new Func<string, FieldInfo>(n => typeof(Core).GetField(n, BindingFlags.Instance | BindingFlags.NonPublic));
            object wasWin = field("win").GetValue(core), wasTweaks = field("tweaksWin").GetValue(core);
            var wasNew = core.NewWindow;
            bool parts = false;
            string theme = S.Theme, wasFolder = MicSets.TestFolder;
            try
            {
                S.TweaksBefore = "";
                Check(!InputTweaks.Set(S, "speed", InputTweaks.Number("speed", 10) == 11 ? "12" : "11") && now() == real, "a test without values of its own can't change this PC's");

                // ---- changing and putting back
                S.TweaksBefore = "";
                InputTweaks.Test = MadeUpInput();
                string fresh = now();
                Check(InputTweaks.Accel && InputTweaks.Popups && !InputTweaks.Changed(S, all), "at first nothing is changed");
                Check(InputTweaks.Set(S, "accel", InputTweaks.AccelOff) && !InputTweaks.Accel && S.TweaksBefore == "accel=6 10 1", "a change keeps how it was: " + S.TweaksBefore);
                InputTweaks.Set(S, "speed", "4"); InputTweaks.Set(S, "speed", "7");
                Check(S.TweaksBefore == "accel=6 10 1;speed=10", "and the first value stays kept, however often you change it: " + S.TweaksBefore);
                Check(InputTweaks.Changed(S, InputTweaks.Mouse) && !InputTweaks.Changed(S, InputTweaks.Keys), "each page knows if it has changes");
                string off = InputTweaks.PopupsSet(false);
                InputTweaks.Set(S, "popups", off);
                Check(off == "506 0 58" && !InputTweaks.Popups && InputTweaks.PopupsSet(true) == "510 4 62", "the pop-ups go by one flag of each, the rest stays as it is: " + off);
                Check(InputTweaks.PutBack(S, InputTweaks.Mouse) && InputTweaks.Accel && InputTweaks.Number("speed", 0) == 10 && !InputTweaks.Popups && S.TweaksBefore == "popups=510 4 62", "put back: the mouse is as it was, the keyboard keeps its change");
                Check(InputTweaks.PutBack(S, InputTweaks.Keys) && now() == fresh && S.TweaksBefore == "", "and then that too");
                InputTweaks.Set(S, "delay", "0"); InputTweaks.Set(S, "delay", "1");
                Check(!InputTweaks.Changed(S, all), "changed back by hand: there's nothing to put back");
                InputTweaks.PutBack(S, all);
                var wrong = new[] { "speed=0", "speed=21", "speed=x", "accel=1", "scroll=500", "double=5", "delay=4", "rate=32", "popups=1 2", "nothing=1", "filter=3 0 200 22", "filter=7 0 200 22 0", "filter=3 0 200 -5 0", "filter=3 0 90000 22 0", "usb=2 11 -22 33 44", "usb=0", "windowed=2", "menu=-1", "menu=9000" };
                Check(wrong.All(w => !InputTweaks.Set(S, w.Split('=')[0], w.Split('=')[1])) && now() == fresh, "values Windows doesn't have are never written");
                S.TweaksBefore = "speed=99;junk;=;accel=6 10 1;" + string.Join(";", wrong);
                InputTweaks.PutBack(S, all);
                Check(now() == fresh && S.TweaksBefore == "", "nor from a settings file someone changed");

                // ---- USB sleep and windowed games
                Check(InputTweaks.UsbAwake == false && InputTweaks.Set(S, "usb", InputTweaks.UsbSet(true)) && InputTweaks.UsbAwake == true && InputTweaks.Read("usb") == "0 11 -22 33 44", "USB stays awake, in the power plan that's in use");
                InputTweaks.Test["usb"] = "1 55 66 77 88";
                InputTweaks.Set(S, "usb", "0 55 66 77 88");
                Check(S.TweaksBefore == "usb=1 55 66 77 88", "with another power plan, the last one goes back and this one is kept: " + S.TweaksBefore);
                InputTweaks.PutBack(S, InputTweaks.Keys); InputTweaks.Test["usb"] = "1 11 -22 33 44";
                Check(InputTweaks.WithWindowed("VRROptimizeEnable=0;SwapEffectUpgradeEnable=0;", 1) == "VRROptimizeEnable=0;SwapEffectUpgradeEnable=1;" && InputTweaks.WithWindowed("SwapEffectUpgradeEnable=1;VRROptimizeEnable=0;", -1) == "VRROptimizeEnable=0;" && InputTweaks.WithWindowed(null, 1) == "SwapEffectUpgradeEnable=1;" && InputTweaks.WithWindowed("SwapEffectUpgradeEnable=1;", -1) == "", "windowed games: only its own entry changes, the others stay");
                Check(InputTweaks.WindowedIn("VRROptimizeEnable=1;SwapEffectUpgradeEnable=0;") == 0 && InputTweaks.WindowedIn("SwapEffectUpgradeEnable=1;") == 1 && InputTweaks.WindowedIn("VRROptimizeEnable=1;") == -1 && InputTweaks.WindowedIn(null) == -1, "and it's read right: on, off, or not in there");
                Check(now() == fresh && S.TweaksBefore == "", "nothing else changed by that");

                // ---- how keys repeat
                int wait, rate;
                InputTweaks.Repeat(out wait, out rate);
                Check(wait == 500 && rate == 30, "a new Windows: " + wait + " ms, then " + rate + " a second");
                Check(InputTweaks.SetRepeat(S, 250, 30) && InputTweaks.Read("delay") == "0" && InputTweaks.Read("rate") == "31" && InputTweaks.Read("filter") == "122 1000 1000 500 0", "what Windows' own setting can do goes there, and Filter Keys stays off");
                Check(InputTweaks.SetRepeat(S, 150, 50) && InputTweaks.Read("filter") == "11 0 150 20 0" && InputTweaks.Popups, "anything quicker goes through Filter Keys, with no sound, no extra wait and its pop-up as it was: " + InputTweaks.Read("filter"));
                InputTweaks.Repeat(out wait, out rate);
                Check(wait == 150 && rate == 50, "and reads back the same: " + wait + " ms, " + rate + " a second");
                var odd = new List<string>();
                for (int w0 = InputTweaks.WaitMin; w0 <= InputTweaks.WaitMax; w0 += 50)
                    for (int r0 = InputTweaks.RateMin; r0 <= InputTweaks.RateMax; r0 += 5)
                    {
                        bool ok = InputTweaks.SetRepeat(S, w0, r0);
                        InputTweaks.Repeat(out wait, out rate);
                        if (!ok || wait != w0 || rate != r0) odd.Add(w0 + "/" + r0 + " gives " + wait + "/" + rate);
                    }
                Check(odd.Count == 0, "so does every stop of both sliders" + (odd.Count == 0 ? "" : ": " + string.Join("; ", odd.Take(5))));
                InputTweaks.SetRepeat(S, 50000, 9999); InputTweaks.Repeat(out wait, out rate);
                Check(wait == InputTweaks.WaitMax && rate == InputTweaks.RateMax, "never outside of what the sliders have");
                InputTweaks.SetRepeat(S, 500, 20);
                Check((int.Parse(InputTweaks.Read("filter").Split(' ')[0]) & 1) == 0 && InputTweaks.Read("delay") == "1", "back to a usual one: Filter Keys is off again");
                Check(InputTweaks.PutBack(S, InputTweaks.Keys) && now() == fresh && S.TweaksBefore == "", "put back: all of it is as it was");

                // ---- measuring
                var hold = new HoldTimer();
                hold.Down(0x46, 1000);
                bool none0 = hold.Wait == 0 && hold.Rate == 0;
                for (int i = 0; i < 20; i++) hold.Down(0x46, 1253 + i * 33.3);
                Check(none0 && hold.Wait == 253 && Math.Round(hold.Rate) == 30, "a held key is measured: " + hold.Wait + " ms, then " + hold.Rate.ToString("0.0") + " a second");
                hold.Up(0x46); hold.Down(0x46, 5000);
                Check(hold.Wait == 0, "pressed again, it starts over");
                var hz = new List<string>();
                foreach (int per in new[] { 125, 500, 1000, 8000 })
                {
                    var rt = new RateTimer();
                    double at = 0;
                    for (int i = 0; i < per; i++) { at += 1000.0 / per; if (i % 400 > 330) at += 1000.0 / per; rt.Add(at); }       // slower now and then
                    if (rt.Hz != per) hz.Add(per + " read as " + rt.Hz);
                }
                Check(hz.Count == 0, "a mouse of 125 to 8000 Hz is measured right, also when it slows down now and then" + (hz.Count == 0 ? "" : ": " + string.Join("; ", hz)));
                var still = new RateTimer();
                for (int i = 0; i < 50; i++) still.Add(i * 400);
                Check(still.Hz == 0 && !still.Sure, "one that hardly moves isn't measured");

                // ---- keys that are off in games
                var held = new KeyGuard.HeldKeys { Off = KeyGuard.Parse("5B 5C 2E") };
                Check(held.Stop(0x5B, true, true) && held.Stop(0x5B, true, true) && held.Stop(0x5B, false, true), "the Windows key is held back in a game: pressed, repeating and let go");
                Check(!held.Stop(0x41, true, true) && !held.Stop(0x41, false, true) && !held.Stop(0x1B, true, true), "no other key is");
                Check(held.Stop(0x2E, true, true) && held.Stop(0x2E, false, true), "any other key you turned off is too");
                Check(KeyGuard.With("", 0x5C, true) == "5B 5C" && KeyGuard.With("2E 5B 5C", 0x5B, false) == "2E" && KeyGuard.With("2E", 0x14, true) == "14 2E" && KeyGuard.Parse("x 1 2E 999").Count == 1, "the list of them: both Windows keys together, and nothing but keys");
                Check(!held.Stop(0x5C, true, false) && !held.Stop(0x5C, false, true), "pressed outside a game: let go is let through too, so it can't get stuck");
                Check(held.Stop(0x5C, true, true) && held.Stop(0x5C, false, false), "and the other way round");
                KeyGuard.Follow(KeyGuard.Parse("5B"), 4);
                Check(!KeyGuard.Running, "a test never holds back keys on this PC");
                Check(new AppSettings().KeysOff == "" && new AppSettings().TweaksBefore == "", "it's off until you turn it on");
                Check(Configs.Never.Contains("KeysOff") && Configs.Never.Contains("TweaksBefore"), "and a config from someone else can't touch either");

                // ---- the window
                S.TweaksBefore = "";
                string apo = System.IO.Path.Combine(dir, "apo-tweaks");
                MicSets.TestFolder = MicSetFolder(apo);
                Ui(() => { if (core.Overlays == null) { parts = true; core.Overlays = new Overlays(core) { Live = false }; core.Crosshair = new Crosshairs(core) { Live = false }; core.Music = new MusicMonitor(core); } });
                field("win").SetValue(core, null); field("tweaksWin").SetValue(core, null);
                core.NewWindow = second => new MainWindow(core, second) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
                var show = typeof(Core).GetMethod("ShowMainWindow", BindingFlags.Instance | BindingFlags.NonPublic);
                Action<string> go = p => Ui(() => show.Invoke(core, new object[] { p }));
                go(MainWindow.TweaksApp);
                t = (MainWindow)field("tweaksWin").GetValue(core);
                Check(t != null && field("win").GetValue(core) == null && t.Tweaks && Ui2(() => t.Title) == "Sovereign Enhancements" && t.Current == "mouse", "picking Tweaks opens just that window, at Mouse");
                go(null);
                main = (MainWindow)field("win").GetValue(core);
                Check(main != null && main != t && !main.Tweaks && Ui2(() => main.Title) == "Sovereign" && main.Current == "clipping", "picking Sovereign opens the other one beside it");
                go("keys"); go("music");
                Check(t.Current == "keys" && main.Current == "music" && field("win").GetValue(core) == main && field("tweaksWin").GetValue(core) == t, "a page goes to the window it's in");

                Func<MainWindow, string[]> menu = w => Ui2(() => Part<Dictionary<string, RadioButton>>(w, "navs").Values.Where(r => r.Visibility == Visibility.Visible).Select(r => (string)r.Content).ToArray());
                Check(string.Join(", ", menu(t)) == "Mouse, Keyboard, Macros, Microphone", "Tweaks has four pages: " + string.Join(", ", menu(t)));
                Check(string.Join(", ", menu(main)) == "Clipping, Overlays, Utilities, Music, Configs", "and Sovereign has the rest: " + string.Join(", ", menu(main)));
                Check(Ui2(() => Part<object>(t, "gearBtn") == null && Part<object>(t, "barSave") == null && Part<object>(t, "searchBox") == null && Part<object>(t, "sideName") == null), "no replay bar, search, profile or Settings in it");
                Ui(() => { foreach (string p in new[] { "macros", "micsets", "mouse" }) { main.Navigate(p); if (main.Current != "home") Check(false, "Sovereign opened " + p); } });
                Ui(() => { t.Navigate("overlays"); });
                Check(t.Current == "mouse", "a page of Sovereign's isn't in Tweaks");
                Func<FrameworkElement> page = () => { t.UpdateLayout(); return (FrameworkElement)Part<ContentControl>(t, "host").Content; };
                Ui(() =>
                {
                    foreach (string p in new[] { "audio", "hotkeys", "clipset" })
                    {
                        main.Navigate(p); main.UpdateLayout();
                        string says = Words((DependencyObject)main.Content);
                        if (says.Contains("Mic set") || says.Contains("Microphone effects") || says.Contains("Stop all macros")) Check(false, "Sovereign's " + p + " page still has one of them: " + says);
                    }
                });
                var bad = new List<string>();
                foreach (string p in new[] { "mouse", "keys", "macros", "micsets" })
                    foreach (double wide in new[] { 860.0, 980.0 })
                    {
                        string where = p; double ww = wide;
                        Ui(() =>
                        {
                            t.Width = ww; t.Navigate(where);
                            var body = page();
                            string named = menu(t)[Array.FindIndex(MainWindow.TweakPages, x => x[0] == where)];
                            if (t.Sets != null && where == "micsets") { if (!t.Sets.IsVisible || t.Sets.scroll.ActualHeight < 60) bad.Add("no room for the mic set editor at " + ww); }      // it has its own menus and tabs instead of a name
                            if (!Under<TextBlock>(t).Any(x => x.IsVisible && x.Text == named.ToLowerInvariant())) bad.Add(where + " isn't called " + named + " at the top");
                            if (Under<TextBlock>(body).Any(x => x.IsVisible && x.Style == UI.S("H1"))) bad.Add(where + " has a heading of its own");
                            foreach (var x in Under<Control>(body).Where(x => x.IsVisible && !(x is ScrollViewer)))
                            {
                                double right = x.TranslatePoint(new Point(x.ActualWidth, 0), body).X;
                                if (right > body.ActualWidth + 1) bad.Add(where + " at " + ww + ": " + x.GetType().Name + " ends at " + right.ToString("0") + " of " + body.ActualWidth.ToString("0"));
                            }
                        });
                    }
                Check(bad.Count == 0, "each page has its name and fits, also in the narrowest window" + (bad.Count == 0 ? "" : ": " + string.Join("; ", bad)));

                // ---- its switches do what they say
                Func<string, Border> row = title => Under<Border>(page()).Last(b => Under<TextBlock>(b).Any(x => x.Text == title) && Under<Control>(b).Any());
                Func<string, Button> undo = says => Under<Button>(page()).FirstOrDefault(b => b.Visibility == Visibility.Visible && Words(b).EndsWith(says));
                Func<bool> back = () => undo("Put it back") != null;
                Func<string, Slider> dial = name => Under<Slider>(page()).First(s => System.Windows.Automation.AutomationProperties.GetName(s) == name);
                Func<string, Button> apply = name => Under<Button>(row(name)).First(b => Words(b) == "Apply");
                var over = Ui2(() => Part<Grid>(t, "overlay"));
                Func<Button> big = () => { t.UpdateLayout(); return Under<Button>(over).First(b => Words(b) == "Apply"); };
                Ui(() =>
                {
                    t.Navigate("mouse");
                    bool none = !back();
                    Under<CheckBox>(row("Mouse acceleration")).First().IsChecked = false;
                    Check(none && InputTweaks.Read("accel") == InputTweaks.AccelOff && back(), "acceleration off: it's off, and now you can put it back");
                    bool grey = !apply("Pointer speed").IsEnabled;
                    dial("Pointer speed").Value = 6;
                    Check(grey && InputTweaks.Number("speed", 0) == 10 && apply("Pointer speed").IsEnabled, "a slider by itself changes nothing, it only makes Apply ready");
                    dial("Pointer speed").Value = 10;
                    Check(!apply("Pointer speed").IsEnabled, "back where it was: nothing to apply");
                    dial("Pointer speed").Value = 6;
                    Click(apply("Pointer speed"));
                    Check(InputTweaks.Number("speed", 0) == 6 && !apply("Pointer speed").IsEnabled && Words(row("Pointer speed")).Contains("NOW 6 OF 20"), "Apply does, and the card says so");
                });

                // ---- the mouse in 3D
                Ui(() =>
                {
                    var m = t.Board;
                    Check(string.Join(",", m.Parts.Select(p => p.Id).OrderBy(x => x)) == "body,left,right,wheel", "the mouse has two buttons, a wheel and the rest");
                    var seen = new HashSet<string>();
                    for (double x = 0; x < m.ActualWidth; x += 5) for (double y = 0; y < m.ActualHeight; y += 5) { var p = m.At(new Point(x, y)); if (p != null) seen.Add(p.Id); }
                    Check(seen.Count == 4 && m.At(new Point(3, 3)) == null, "all four can be clicked, and beside it there's nothing: " + string.Join(", ", seen));
                    m.Clicked(m.Find("wheel"));
                    Check(over.Visibility == Visibility.Visible && Words(over).Contains("Scroll wheel") && Part<ContentControl>(t, "host").Effect != null, "clicking the wheel opens it over the page");
                    Under<Slider>(over).First().Value = 9;
                    Click(big());
                    Check(InputTweaks.Number("scroll", 0) == 9 && Words(over).Contains("Scroll speed: 9 lines"), "Apply sets it and says what it did");
                    t.CloseOverlay();
                    Check(Part<ContentControl>(t, "host").Effect == null, "closed, the page is sharp again");
                    m.Clicked(m.Find("left"));
                    Under<Slider>(over).First().Value = 300;
                    t.CloseOverlay();
                    Check(InputTweaks.Number("double", 0) == 500 && Words(row("Double-click")).Contains("NOW 500 MS") && dial("Double-click").Value == 500, "closed without Apply: nothing changed");
                    m.Clicked(m.Find("body"));
                    Under<CheckBox>(over).First().IsChecked = true;
                    Check(InputTweaks.Accel && Under<CheckBox>(row("Mouse acceleration")).First().IsChecked == true, "the switch in there is the one on the page");
                    t.CloseOverlay();
                    m.Button(0, true); bool lit = m.Find("left").Held && !m.Find("right").Held; m.Button(0, false); m.Button(1, true); m.LetGo();
                    Check(lit && m.Parts.All(p => !p.Held), "a button you press goes down on it, and up again");
                    var moving = System.Diagnostics.Stopwatch.StartNew();
                    while (moving.ElapsedMilliseconds < 260) { m.Move(1, 0); Thread.Sleep(1); }
                    Check(Words(m).Contains("Measured: ") && Words(m).Contains(" Hz, a report every "), "moving it is measured: " + Words(m));
                    m.Face(400, 200); bool round = m.Turn == 40 && m.Tilt == 88; m.Face(-38, 50);
                    Check(round, "it turns all the way round, but never upside down");
                });

                // ---- the keyboard in 3D
                Ui(() =>
                {
                    t.Navigate("keys");
                    Check(!back(), "the keyboard has nothing to put back");
                    Under<CheckBox>(row("Sticky Keys pop-up")).First().IsChecked = false;
                    Under<CheckBox>(row("Turn off the Windows key in games")).First().IsChecked = true;
                    Check(!InputTweaks.Popups && S.KeysOff == "5B 5C" && back(), "its switches count right away");
                    var k = t.Board;
                    k.UpdateLayout();
                    Check(k.Parts.Count == 87 && k.Parts.Select(p => p.Vk).Distinct().Count() == 87, "the keyboard has 87 keys, each once");
                    var seen = new HashSet<string>();
                    foreach (double turn in new[] { -30.0, 0, 30 })
                    {
                        k.Face(turn, 60); seen.Clear(); k.UpdateLayout();
                        for (double x = 0; x < k.ActualWidth; x += 4) for (double y = 0; y < k.ActualHeight; y += 4) { var p = k.At(new Point(x, y)); if (p != null) seen.Add(p.Id); }
                        if (seen.Count != 87) Check(false, "turned to " + turn + " only " + seen.Count + " keys can be clicked; not: " + string.Join(" ", k.Parts.Where(p => !seen.Contains(p.Id)).Select(p => p.Name)));
                    }
                    Check(seen.Count == 87, "every key can be clicked, however it's turned");
                    k.Face(-90, 0); bool stops = k.Turn == -38 && k.Tilt == 22; k.Face(-9, 50);
                    Check(stops, "it only turns as far as you can still read it");
                    k.Key(0xA0, true); bool left = k.Find("kA0").Held && !k.Find("kA1").Held; k.Key(0xA0, false); k.Key(0x07, true);
                    Check(left && k.Parts.All(p => !p.Held), "left Shift isn't right Shift, and a key it doesn't have does nothing");

                    k.Clicked(k.Find("k46"));
                    var numbers = Under<Slider>(over).ToList();
                    Check(Words(over).Contains("F key") && Words(over).Contains("so this sets your whole keyboard") && numbers.Count == 2, "a key opens with both numbers, and says it's for all keys");
                    numbers[0].Value = 200; numbers[1].Value = 45;
                    Check(InputTweaks.Read("filter") == "122 1000 1000 500 0", "nothing yet");
                    Click(big());
                    int w, r; InputTweaks.Repeat(out w, out r);
                    Check(w == 200 && r == 45 && Words(over).Contains("Key delay: 200 ms, Repeat speed: 45 a second"), "Apply sets both: " + w + " ms, " + r + " a second");
                    t.CloseOverlay();
                    Check(Words(row("Key delay")).Contains("NOW 200 MS") && Words(row("Repeat speed")).Contains("NOW 45 A SECOND"), "and the cards show it");

                    k.Clicked(k.Find("k2E"));
                    Under<CheckBox>(over).First().IsChecked = true;
                    t.CloseOverlay();
                    Check(S.KeysOff == "2E 5B 5C", "Del off in games: " + S.KeysOff);
                    k.Clicked(k.Find("k5C"));
                    Under<CheckBox>(over).First().IsChecked = false;
                    t.CloseOverlay();
                    Check(S.KeysOff == "2E" && Under<CheckBox>(row("Turn off the Windows key in games")).First().IsChecked == false, "the Windows key back on, on the page too");
                    string hot = S.HotkeySaveReplay;
                    S.HotkeySaveReplay = "Alt+F10";
                    k.Clicked(k.Find("k79")); bool warns = Words(over).Contains("Sovereign uses this key"); t.CloseOverlay();
                    k.Clicked(k.Find("kA4")); warns &= Words(over).Contains("Sovereign uses this key"); t.CloseOverlay();
                    k.Clicked(k.Find("k4B")); warns &= !Words(over).Contains("Sovereign uses this key"); t.CloseOverlay();
                    S.HotkeySaveReplay = hot;
                    Check(warns, "a key your clips are saved with says so before you turn it off");
                    k.Clicked(k.Find("kA0"));
                    Check(Under<CheckBox>(over).Count() == 2 && Words(over).Contains("Sticky Keys pop-up"), "Shift has the Sticky Keys switch too");
                    t.CloseOverlay();

                    k.Face(20, 40);
                    S.TweakLight = 55;
                    Click(Under<Button>(page()).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Purple"));
                    Check(S.TweakGlow == "#9B5CFF" && S.TweakLight == 55, "a colour dot changes the glow");
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    foreach (var g in MainWindow.GlowColours) foreach (double l in new[] { 0.0, 1.0 }) k.Paint(((SolidColorBrush)UI.Hex(g[1])).Color, l);
                    Say("  a new glow takes " + (clock.Elapsed.TotalMilliseconds / 18).ToString("0.0") + " ms");
                });
                Thread.Sleep(100);
                Ui(() =>
                {
                    // made-up presses, only for this window
                    Action<System.Windows.Input.Key, bool> press = (key, down) => t.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(t), 0, key) { RoutedEvent = down ? System.Windows.Input.Keyboard.PreviewKeyDownEvent : System.Windows.Input.Keyboard.PreviewKeyUpEvent });
                    press(System.Windows.Input.Key.F, true);
                    bool first = t.Board.Find("k46").Held && Words(t.Board).Contains("Hold any key");
                    Thread.Sleep(60);
                    for (int i = 0; i < 6; i++) { press(System.Windows.Input.Key.F, true); Thread.Sleep(20); }
                    string says = Words(t.Board);
                    press(System.Windows.Input.Key.F, false);
                    Check(first && says.Contains("Measured: F repeated after") && says.Contains("times a second") && !t.Board.Find("k46").Held, "a key you hold goes down and is measured, then comes up: " + says);
                    t.Board.Clicked(t.Board.Find("k46"));
                    press(System.Windows.Input.Key.Escape, true);
                    Check(over.Visibility != Visibility.Visible, "Esc closes the pop-up");
                    press(System.Windows.Input.Key.Escape, false);
                    Click(undo("Put it back"));
                });
                Thread.Sleep(100);
                Ui(() =>
                {
                    InputTweaks.Repeat(out wait, out rate);
                    Check(wait == 500 && rate == 30 && InputTweaks.Popups && !back() && Under<CheckBox>(row("Sticky Keys pop-up")).First().IsChecked == true, "Put it back does, and the page shows it");
                    Check(t.Board.Turn == 20 && t.Board.Tilt == 40, "the keyboard stays turned the way you left it (" + t.Board.Turn + ", " + t.Board.Tilt + ")");
                    t.Navigate("mouse");
                    Click(undo("Put it back"));
                });
                Check(now() == fresh && S.TweaksBefore == "", "and the mouse too");

                // ---- Optimize
                Ui(() =>
                {
                    t.Navigate("mouse");
                    page();
                    Check(Words(t.Board).Contains("0 of 4 done") && undo("Optimize") != null, "the mouse page has four things to optimize");
                    Under<CheckBox>(row("Keep USB awake")).First().IsChecked = true;
                    Check(InputTweaks.UsbAwake == true && Words(t.Board).Contains("1 of 4 done"), "done by hand, one counts right away");
                    Under<CheckBox>(row("Less delay in windowed games")).First().IsChecked = true; Under<CheckBox>(row("Menus open right away")).First().IsChecked = true;
                    Check(InputTweaks.Read("windowed") == "1" && InputTweaks.Read("menu") == "0", "so do the other switches");
                    Under<CheckBox>(row("Less delay in windowed games")).First().IsChecked = false; Under<CheckBox>(row("Menus open right away")).First().IsChecked = false;
                    Check(InputTweaks.Read("windowed") == "0" && InputTweaks.Read("menu") == "400", "and off again");
                    Click(undo("Optimize"));
                    page();
                    string says = Words(over);
                    Check(!InputTweaks.Accel && InputTweaks.UsbAwake == true && InputTweaks.Read("windowed") == "1" && InputTweaks.Read("menu") == "0", "Optimize does the rest");
                    Check(over.Visibility == Visibility.Visible && says.Contains("Mouse acceleration is off") && says.Contains("Menus open right away") && !says.Contains("USB stays awake"), "and says what it changed, not what was done already: " + says.Replace("\n", ", "));
                    Check(InputTweaks.Number("speed", 0) == 10 && InputTweaks.Number("double", 0) == 500 && InputTweaks.Number("scroll", 0) == 3, "your pointer speed, double-click and scroll speed stay yours");
                    Check(undo("Optimize") == null && Words(t.Board).Contains("Optimized: all 4 done") && Under<CheckBox>(row("Mouse acceleration")).First().IsChecked == false && Under<CheckBox>(row("Menus open right away")).First().IsChecked == true, "the page shows it");
                    t.CloseOverlay();
                    Check(Part<ContentControl>(t, "host").Effect == null, "closed, the page is sharp again");

                    t.Navigate("keys");
                    page();
                    Check(Words(t.Board).Contains("1 of 3 done") && Under<CheckBox>(row("Keep USB awake")).First().IsChecked == true, "USB is on the keyboard page too, as it's the same one");
                    Click(undo("Optimize"));
                    page();
                    int w, r; InputTweaks.Repeat(out w, out r);
                    Check(w == 200 && r == 60 && !InputTweaks.Popups && S.KeysOff == "2E" && Words(over).Contains("Held keys repeat after 200 ms, 60 times a second"), "the keyboard: " + Words(over).Replace("\n", ", "));
                    t.CloseOverlay();
                    Click(undo("Put it back"));
                    page();
                    Check(InputTweaks.Popups && InputTweaks.UsbAwake == false && Words(t.Board).Contains("0 of 3 done"), "put back on the keyboard page");
                    t.Navigate("mouse");
                    page();
                    Click(undo("Put it back"));
                    page();
                    Check(now() == fresh && S.TweaksBefore == "" && Words(t.Board).Contains("0 of 4 done"), "and on the mouse page: all of it is as it was");

                    InputTweaks.Test.Remove("usb"); InputTweaks.Test.Remove("windowed");      // a PC or a Windows that doesn't have them
                    t.Navigate("keys"); t.Navigate("mouse");
                    page();
                    Check(Words(t.Board).Contains("0 of 2 done") && !Words(page()).Contains("Keep USB awake") && !Words(page()).Contains("windowed"), "what this Windows doesn't have isn't there");
                    InputTweaks.Test["usb"] = "1 11 -22 33 44"; InputTweaks.Test["windowed"] = "0";
                    t.Navigate("keys"); t.Navigate("mouse");
                });
                Check(now() == fresh, "all back for the rest");

                Ui(() =>
                {
                    typeof(MainWindow).GetField("left", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(t, typeof(MainWindow).GetMethod("Outside", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(t, null));
                    InputTweaks.Test["speed"] = "14";
                    t.BackHere();
                    Check(dial("Pointer speed").Value == 14 && S.TweaksBefore == "", "changed in Windows' own settings meanwhile: the page shows it when you come back");
                    InputTweaks.Test["speed"] = "10";
                });

                // ---- light and dark, in both windows
                Ui(() => { t.Navigate("macros"); t.SetTheme("light"); });
                Func<MainWindow, bool> light = w => ((SolidColorBrush)w.Background).Color.R > 200;
                Check(Ui2(() => light(t) && light(main)) && t.Current == "macros" && main.Current == "clipset", "light in one window is light in the other, and both stay on their page");
                Ui(() => main.SetTheme("dark"));
                Check(Ui2(() => !light(t) && !light(main)), "and dark again");

                MakeOne(core, t);

                // ---- from one to the other
                Func<MainWindow> clipWin = () => (MainWindow)field("win").GetValue(core), moreWin = () => (MainWindow)field("tweaksWin").GetValue(core);
                Action<MainWindow> goOver = w => Ui(() => { w.SwitchBtn.IsChecked = true; w.SwitchBtn.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); });
                Func<MainWindow, Point> middle = w => Ui2(() => new Point(Math.Round(w.Left + w.Width / 2), Math.Round(w.Top + w.Height / 2)));
                Check(Ui2(() => (string)t.SwitchBtn.Content + ", " + (string)main.SwitchBtn.Content + ", " + t.SwitchBtn.IsVisible + ", " + main.SwitchBtn.IsVisible) == "Clipping, Enhancements, True, True", "each menu has a button for the other app");
                goOver(t);
                Check(clipWin() == main && moreWin() == t && Ui2(() => t.SwitchBtn.IsChecked) == false, "with both open, neither closes");
                Ui(() => { main.Close(); t.Left = -29000; t.Top = 300; });
                var place = middle(t);
                goOver(t);
                main = clipWin();
                Check(main != null && moreWin() == null && main.Current == "clipping" && middle(main) == place, "from Enhancements to Clipping: it opens in the same place, and the other one closes (" + (main == null ? "" : middle(main) + " / ") + place + ")");
                goOver(main);
                t = moreWin();
                Check(t != null && clipWin() == null && t.Current == "mouse" && middle(t) == place, "and back again");
                core.MacroRecording = true;
                goOver(t);
                main = clipWin();
                Check(main != null && moreWin() == t, "while a macro is being recorded, its window stays");
                core.MacroRecording = false;
                Ui(() => t.Navigate("macros"));

                // ---- closed half-way through a macro
                var any = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(MainWindow).GetField("macroRecorder", any).SetValue(t, new MacroRecorder());
                core.MacroRecording = true;
                Ui(() => t.Close());
                Check(!core.MacroRecording && typeof(MainWindow).GetField("macroRecorder", any).GetValue(t) == null, "closing the window while it records a macro stops that");
                Check(field("tweaksWin").GetValue(core) == null && field("win").GetValue(core) == main && core.WindowOpen, "and Sovereign's window stays");
                t = null;
            }
            finally
            {
                MicSets.TestFolder = wasFolder;
                Ui(() =>
                {
                    if (t != null) t.Close();
                    if (main != null) main.Close();
                    if (S.Theme != theme) { S.Theme = theme; Themes.Apply(theme); core.ApplyAccent(); }
                    if (parts) { core.Overlays = null; core.Crosshair = null; core.Music = null; }
                });
                field("win").SetValue(core, wasWin); field("tweaksWin").SetValue(core, wasTweaks);
                core.NewWindow = wasNew;
                S.TweaksBefore = before; S.MacrosOn = macros; S.KeysOff = keysOff; S.TweakGlow = glow; S.TweakLight = bright;
                InputTweaks.Test = null;
            }
            Check(now() == real, "this PC's own mouse and keyboard settings are as they were");
        }
    }
}
