using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Sovereign
{
    static partial class SelfCheck
    {
        /// <summary>Macros that type, click a spot or drag, and No delay. Every step is caught here: nothing reaches Windows.</summary>
        static void MacrosMade(Core core)
        {
            // ---- what they're made of
            const string odd = "Hi, a=b; c|d 100%\n\tżółć \U0001F600";
            var m = MainWindow.MadeMacro("text", odd, null, null, null, false);
            m.Hotkey = "F4";
            string line = Macro.FormatAll(new[] { m, new Macro { Name = "Plain", Steps = { "k+11", "w10", "k-11" } } });
            var back = Macro.ParseAll(line);
            Check(back.Count == 2 && back[0].Steps.Count == 1 && Macro.TextIn(back[0].Steps[0]) == odd && back[0].NoDelay && back[0].Hotkey == "F4" && !back[1].NoDelay && line.IndexOf('\n') < 0,
                "any text is saved and read back as it was, and can't break the list");
            Check(Macro.TextStep("") == null && Macro.TextStep("\u0007") == null && Macro.TextIn(Macro.TextStep("a\u0007\uD83Db\r\nc")) == "ab\nc" && Macro.TextIn(Macro.TextStep(new string('x', 900))).Length == 500, "signs no keyboard has are left out, and a text is at most 500 long");
            Check(Macro.ParseAll("M;;once;3;100;t%07,ta%07b,x1:2,x1,x1:2:3,x99999:1,g1:2:5,g1:2:250,x-1920:40;nodelay")[0].Steps.SequenceEqual(new[] { "tab", "x1:2", "g1:2:250", "x-1920:40" }), "a broken text, spot or drag is left out, a screen to the left is fine");
            Func<string, string, bool, string> steps = (kind, button, smooth) => { var x = MainWindow.MadeMacro(kind, "", button, new[] { 200, 400 }, new[] { 500, 400 }, smooth); return string.Join(",", x.Steps) + " " + x.Name + " " + x.Summary; };
            string one = steps("click", "left", false), two = steps("click", "right", false), dbl = steps("click", "double", false), fast = steps("drag", "", false), slow = steps("drag", "", true);
            Check(one == "x200:400,m+0,m-0 Click 200 x 400 1 click  ·  no delay" && two == "x200:400,m+1,m-1 Right click 200 x 400 1 click  ·  no delay" && dbl == "x200:400,m+0,m-0,m+0,m-0 Double click 200 x 400 2 clicks  ·  no delay", "a click, a right click and a double click at a spot (" + one + ")");
            Check(fast == "x200:400,m+0,x500:400,m-0 Drag 1 drag  ·  no delay" && slow == "x200:400,m+0,g500:400:250,m-0 Smooth drag 1 drag  ·  no delay", "a drag, fast or smooth (" + slow + ")");
            Check(MainWindow.MadeMacro("click", "", "left", null, null, false) == null && MainWindow.MadeMacro("drag", "", "", new[] { 1, 2 }, null, false) == null && MainWindow.MadeMacro("text", "", "", null, null, false) == null, "nothing is made until the text or the spots are there");
            Check(MainWindow.MadeMacro("text", "Hello World", "", null, null, false).Summary == "Types \u201CHello World\u201D  ·  no delay" && Macro.StepText("x200:400") == "Mouse to 200, 400" && Macro.StepText("g5:6:250") == "Mouse smoothly to 5, 6" && Macro.StepText("tHi%21") == "Type \u201CHi!\u201D", "they read as words");

            // a spot survives the numbers Windows wants: every pixel of a few desktops comes back as itself
            int wrong = 0;
            foreach (var d in new[] { new[] { 0, 1920 }, new[] { -1920, 4480 }, new[] { 0, 2560 }, new[] { -1080, 7680 }, new[] { 0, 1366 } })
                for (int p = d[0]; p < d[0] + d[1]; p++) if ((int)((long)MacroPlayer.Across(p, d[0], d[1]) * d[1] / 65536) + d[0] != p) wrong++;
            Check(wrong == 0 && MacroPlayer.Across(-5, 0, 1920) == 0 && MacroPlayer.Across(5000, 0, 1920) == MacroPlayer.Across(1919, 0, 1920), "a spot lands on exactly that pixel, and never off the screen (" + wrong + " wrong)");

            // ---- playing them
            var sent = new List<KeyValuePair<string, double>>();
            var clock = Stopwatch.StartNew();
            MacroPlayer.TestSend = s => { lock (sent) sent.Add(new KeyValuePair<string, double>(s, clock.Elapsed.TotalMilliseconds)); };
            var player = new MacroPlayer();
            try
            {
                Func<Macro, string> play = x =>
                {
                    lock (sent) sent.Clear();
                    player.Play(x, 0);
                    for (int i = 0; i < 400 && player.Playing; i++) Thread.Sleep(5);
                    lock (sent) return string.Join(",", sent.Select(y => y.Key));
                };
                Func<int, int, double> apart = (a, b) => sent.Count > Math.Max(a, b) ? sent[b].Value - sent[a].Value : -1;
                var rec = new Macro { NoDelay = true, Steps = "k+11,w900,k-11,w900,k+1E,w900,k-1E".Split(',').ToList() };
                string got = play(rec);
                double hold = apart(0, 1), between = apart(1, 2), all = apart(0, 3);
                Check(got == "k+11,k-11,k+1E,k-1E" && hold >= 16.9 && hold < 32 && between < 8 && all < 60, "No delay: 2.7 s of waits are gone, each key still stays down for a picture (" + hold.ToString("0.0") + " ms down, " + between.ToString("0.0") + " ms to the next key, " + all.ToString("0") + " ms in all)");
                play(MainWindow.MadeMacro("click", "", "double", new[] { 9, 9 }, null, false));
                Check(sent.Count == 5 && apart(0, 1) < 8 && apart(1, 2) >= 16.9 && apart(2, 3) >= 16.9, "a double click is two clicks a game can tell apart (" + apart(1, 2).ToString("0.0") + " and " + apart(2, 3).ToString("0.0") + " ms)");
                got = play(MainWindow.MadeMacro("drag", "", "", new[] { 200, 400 }, new[] { 500, 100 }, true));
                var moves = sent.Skip(2).Take(sent.Count - 3).Select(x => Macro.Numbers(x.Key, 2)).ToList();
                double lasts = apart(1, sent.Count - 1);
                Check(got.StartsWith("x200:400,m+0,x") && got.EndsWith("x500:100,m-0") && moves.Count >= 20 && moves.Zip(moves.Skip(1), (a, b) => b[0] > a[0] && b[1] < a[1] && b[0] - a[0] < 20).All(x => x) && lasts > 230 && lasts < 320,
                    "a smooth drag goes there in " + moves.Count + " small steps, " + lasts.ToString("0") + " ms");
                Check(play(MainWindow.MadeMacro("drag", "", "", new[] { 200, 400 }, new[] { 500, 100 }, false)) == "x200:400,m+0,x500:100,m-0" && apart(0, 3) < 40, "a fast one goes straight there (" + apart(0, 3).ToString("0") + " ms)");
                Check(play(MainWindow.MadeMacro("text", "Hello World", "", null, null, false)) == "tHello%20World", "a text goes out in one go");
                var loop = MainWindow.MadeMacro("text", "x", "", null, null, false);
                loop.Repeat = "loop";
                lock (sent) sent.Clear();
                player.Play(loop, 0); Thread.Sleep(300); player.Stop();
                Check(sent.Count >= 8 && sent.Count <= 19, "played until stopped, a text comes at most 60 times a second (" + sent.Count + " in 0.3 s)");
                var long1 = MainWindow.MadeMacro("drag", "", "", new[] { 0, 0 }, new[] { 900, 0 }, true);
                long1.Steps[2] = "g900:0:9000";
                lock (sent) sent.Clear();
                player.Play(long1, 0); Thread.Sleep(120);
                var sw = Stopwatch.StartNew(); player.Stop();
                Check(sw.ElapsedMilliseconds < 100 && sent.Last().Key == "m-0", "a drag stops at once, and lets go of the button");
            }
            finally { player.Stop(); MacroPlayer.TestSend = null; }
        }

        /// <summary>The Make one pop-up on the Macros page. w shows that page, off the screen.</summary>
        static void MakeOne(Core core, MainWindow w)
        {
            var S = core.S;
            string keep = S.Macros;
            bool on = S.MacrosOn;
            try
            {
                Func<string, ButtonBase> named = text => Under<ButtonBase>(w).FirstOrDefault(b => b.IsVisible && Under<TextBlock>(b).Any(t => t.Text == text));
                Action<string> click = text => Ui(() => { var b = named(text); if (b is ToggleButton) ((ToggleButton)b).IsChecked = true; else b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); w.UpdateLayout(); });
                Ui(() => { S.Macros = ""; S.MacrosOn = false; w.Navigate("macros"); w.Reload(); w.UpdateLayout(); });
                Check(Ui2(() => !named("Make one").IsEnabled), "with macros off, none can be made");
                Ui(() => { S.MacrosOn = true; w.Reload(); w.UpdateLayout(); });
                click("Make one");
                bool empty = Ui2(() => named("Add it").IsEnabled);
                Ui(() => { var box = Under<TextBox>(w).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "What it types"); box.Text = "Hello World"; });
                click("Add it");
                var got = Macro.ParseAll(S.Macros);
                Check(!empty && got.Count == 1 && got[0].Name == "Hello World" && got[0].Steps[0] == "tHello%20World" && got[0].NoDelay && Ui2(() => named("Add it") == null), "Make one: a text, added once there is one");
                var spots = new Queue<int[]>(new[] { null, new[] { 200, 400 }, new[] { 500, 400 } });
                SpotPicker.Instead = spots.Dequeue;
                click("Make one"); click("Drag");
                click("Pick on screen");
                bool none = Ui2(() => named("Add it").IsEnabled) || Ui2(() => Under<TextBlock>(w).Count(t => t.IsVisible && t.Text == "Not picked")) != 2;
                click("Pick on screen");
                bool half = Ui2(() => named("Add it").IsEnabled);
                Ui(() => Under<ButtonBase>(w).Where(b => b.IsVisible && Under<TextBlock>(b).Any(t => t.Text == "Pick on screen")).Last().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
                click("Smooth"); click("Add it");
                got = Macro.ParseAll(S.Macros);
                Check(!none && !half && got.Count == 2 && string.Join(",", got[1].Steps) == "x200:400,m+0,g500:400:250,m-0", "a drag: both spots picked on the screen, Esc picks none");
                // the picker itself, small and off the screen: a click gives the spot the mouse is at, a right-click none
                int answers = 0;
                int[] spot = null;
                Action<MouseButton> pick = button => Ui(() =>
                {
                    var p = new SpotPicker(at => { answers++; spot = at; }) { Left = -30000, Top = 0, Width = 400, Height = 200, ShowActivated = false };
                    p.Show();
                    p.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, button) { RoutedEvent = UIElement.MouseDownEvent });
                });
                pick(MouseButton.Left);
                bool picked = answers == 1 && spot != null && spot.Length == 2;
                pick(MouseButton.Right);
                Check(picked && answers == 2 && spot == null, "a click picks the spot, a right-click doesn't, and each answers once");
                Ui(() => { w.Reload(); w.UpdateLayout(); });
                string page = Ui2(() => Words(w));
                Check(page.Contains("Types \u201CHello World\u201D") && !page.Contains("Faster or slower"), "the page says what each one does, and shows no speed where nothing waits");
            }
            finally { SpotPicker.Instead = null; Ui(() => { w.CloseOverlay(); S.Macros = keep; S.MacrosOn = on; w.Reload(); w.UpdateLayout(); }); }
        }
    }
}
