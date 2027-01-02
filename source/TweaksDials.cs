using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace Sovereign
{
    /// <summary>One number you set with a slider and Apply, on a card or in the pop-up.</summary>
    class Dial
    {
        public string Title, Under, Glyph, Unit;
        public double Min, Max, Step;
        public Func<double> Now;
        public Func<double, string> Show;           // the number by itself
        public Func<double, bool> Set;              // false: Windows said no
        public double Want = double.NaN;            // where the slider is, if that isn't how it's set
        public double Value { get { return double.IsNaN(Want) ? Now() : Want; } }
        public string Say(double v) { string n = Show(v); return n.Length > 0 && char.IsDigit(n[0]) ? n + " " + Unit : n; }
    }

    /// <summary>Measures how a held key really repeats, from when its presses arrive. Times in ms.</summary>
    class HoldTimer
    {
        int key, count;
        double first, start, last;
        public double Wait { get; private set; }        // until the first repeat; 0: none yet
        public double Rate { get { return count > 3 && last > start ? (count - 1) * 1000 / (last - start) : 0; } }
        public void Down(int vk, double ms)
        {
            if (vk != key) { key = vk; count = 0; first = ms; Wait = 0; return; }
            if (++count == 1) { Wait = ms - first; start = ms; }
            last = ms;
        }
        public void Up(int vk) { if (vk == key) key = 0; }
    }

    /// <summary>Measures how often a mouse reports while it moves, from when its reports arrive.</summary>
    class RateTimer
    {
        static readonly int[] Usual = { 125, 250, 500, 1000, 2000, 4000, 8000 };
        readonly List<double> seen = new List<double>();
        double start = -1, last;
        int count;
        public int Hz { get; private set; }             // 0: not measured yet
        public bool Sure { get { return seen.Count >= 10; } }       // two seconds of moving

        /// <summary>One report. True when there's a new reading.</summary>
        public bool Add(double ms)
        {
            if (start < 0 || ms - last > 60) { start = last = ms; count = 0; return false; }       // it lay still in between
            last = ms; count++;
            if (ms - start < 200) return false;
            seen.Add(count * 1000 / (ms - start));
            if (seen.Count > 10) seen.RemoveAt(0);
            start = ms; count = 0;
            // moved slowly it skips reports, so the fastest counts; the second fastest, as one can be off
            var top = seen.OrderByDescending(x => x).ToList();
            Hz = Snap(top[Math.Min(1, top.Count - 1)]);
            return true;
        }

        public static int Snap(double hz)
        {
            foreach (int u in Usual) if (Math.Abs(hz - u) < u * 0.14) return u;
            return (int)Math.Round(hz);
        }
    }

    /// <summary>One thing Optimize does, and whether it's that way already.</summary>
    class Quicker
    {
        public string Says;
        public Func<bool> Good;
        public Action Make;
    }

    partial class MainWindow
    {
        // ------------------------------------------------------------ the picture, and the bar under it
        internal static readonly string[][] GlowColours =
        {
            new[] { "White", "#FFFFFF" }, new[] { "Red", "#FF3B4E" }, new[] { "Orange", "#FF8A2B" }, new[] { "Yellow", "#FFD23B" }, new[] { "Green", "#3BE07A" },
            new[] { "Cyan", "#35E0F0" }, new[] { "Blue", "#3B82FF" }, new[] { "Purple", "#9B5CFF" }, new[] { "Pink", "#FF5CC8" }
        };
        internal Board3D Board;                         // the one on this page
        readonly Dictionary<string, Point> turnedTo = new Dictionary<string, Point>();      // how you left each
        readonly Stopwatch pressClock = Stopwatch.StartNew();
        TextBlock popupSays;                            // the line in the open pop-up that shows what's measured
        readonly List<Action> dialsShown = new List<Action>();

        void Painted() { Board.Paint(Glow, core.S.TweakLight / 100.0); }
        Color Glow { get { try { return (Color)ColorConverter.ConvertFromString(core.S.TweakGlow); } catch { return Colors.White; } } }

        /// <summary>The keyboard or the mouse with what it measures on top, and the colours under it.</summary>
        TextBlock AddBoard(StackPanel body, bool mouse, string measure, string[] what, Quicker[] quick, Action<Board3D.Part> click)
        {
            string page = Current;
            dialsShown.Clear();
            var b = Board = new Board3D(mouse) { Height = 272, Margin = new Thickness(0, 0, 0, 8), Clicked = click };
            System.Windows.Automation.AutomationProperties.SetName(b, mouse ? "Mouse" : "Keyboard");
            Point at;
            if (turnedTo.TryGetValue(page, out at)) b.Face(at.X, at.Y);
            Painted();

            var says = new TextBlock { Text = measure, FontSize = 12, Foreground = Brushes.White, Opacity = 0.85 };
            b.Children.Add(new Border { Child = says, Background = UI.Hex("#59000000"), CornerRadius = new CornerRadius(8), Padding = new Thickness(11, 6, 11, 7), Margin = new Thickness(12), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false });

            var undoText = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(11, 6, 11, 7) };
            undoText.Children.Add(new TextBlock { Text = "\uE7A7", FontFamily = UI.F("IconFont"), FontSize = 11.5, Foreground = Brushes.White, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
            undoText.Children.Add(new TextBlock { Text = "Put it back", FontSize = 12, Foreground = Brushes.White });
            var undo = new Button { Style = UI.S("BareBtn"), Content = undoText, Background = UI.Hex("#59000000"), Margin = new Thickness(12), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, ToolTip = "Windows' settings on this page go back to how they were before you changed them here" };
            undo.Click += (s, e) =>
            {
                bool ok = InputTweaks.PutBack(core.S, what);
                Changed();
                Reload();
                if (!ok) Toast.Show(core, "Windows didn't change all of it", "Try again, or change it in Windows' own Settings.", null, null, true);
            };
            b.Children.Add(undo);

            var go = UI.Btn("Optimize", "PrimaryBtn", () =>
            {
                var todo = quick.Where(q => !q.Good()).ToList();
                foreach (var q in todo) q.Make();
                Changed();
                Reload();
                var did = todo.Where(q => q.Good()).ToList();
                if (did.Count > 0) Optimized(string.Join("\n", did.Select(q => q.Says)));
                if (did.Count < todo.Count) Toast.Show(core, "Windows didn't change all of it", "Not changed: " + string.Join(", ", todo.Except(did).Select(q => q.Says)), null, null, true);
            }, "\uE945");
            go.ToolTip = string.Join("\n", quick.Select(q => q.Says));
            var many = new TextBlock { FontSize = 12, Foreground = Brushes.White };
            var top = new StackPanel { Margin = new Thickness(12), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            top.Children.Add(go);
            top.Children.Add(new Border { Child = many, Background = UI.Hex("#59000000"), CornerRadius = new CornerRadius(8), Padding = new Thickness(11, 6, 11, 7), HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false });
            go.Margin = new Thickness(0, 0, 0, 8);
            b.Children.Add(top);

            putBackShown = () =>
            {
                undo.Visibility = InputTweaks.Changed(core.S, what) ? Visibility.Visible : Visibility.Collapsed;
                int good = quick.Count(q => q.Good());
                go.Visibility = good < quick.Length ? Visibility.Visible : Visibility.Collapsed;
                many.Text = good < quick.Length ? good + " of " + quick.Length + " done" : "Optimized: all " + good + " done";
            };
            putBackShown();
            b.Turned = () => turnedTo[page] = new Point(b.Turn, b.Tilt);
            body.Children.Add(b);
            body.Children.Add(GlowBar());
            return says;
        }

        FrameworkElement GlowBar()
        {
            var S = core.S;
            var dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var rings = new Dictionary<string, Border>();
            Action mark = () => { foreach (var r in rings) { if (string.Equals(r.Key, S.TweakGlow, StringComparison.OrdinalIgnoreCase)) r.Value.SetResourceReference(Border.BorderBrushProperty, "TextBrush"); else r.Value.BorderBrush = Brushes.Transparent; } };
            foreach (var g in GlowColours)
            {
                string hex = g[1];
                var ring = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(1.5), Child = new Ellipse { Width = 16, Height = 16, Fill = UI.Hex(hex), Stroke = UI.B("LineBrush"), StrokeThickness = 1 } };
                rings[hex] = ring;
                var b = new Button { Style = UI.S("BareBtn"), Content = ring, ToolTip = g[0], Padding = new Thickness(0), Margin = new Thickness(0, 0, 5, 0) };
                System.Windows.Automation.AutomationProperties.SetName(b, g[0]);
                b.Click += (s, e) => { S.TweakGlow = hex; Changed(); mark(); Painted(); };
                dots.Children.Add(b);
            }
            mark();
            var light = UI.SliderBox(0, 100, S.TweakLight, 1, v => Math.Round(v).ToString(), v => { S.TweakLight = (int)Math.Round(v); Changed(); Painted(); }, 170);
            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            right.Children.Add(new TextBlock { Text = "Glow", Style = UI.S("Body"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) });
            right.Children.Add(light);
            var bar = new DockPanel();
            DockPanel.SetDock(dots, Dock.Left);
            bar.Children.Add(dots);
            bar.Children.Add(right);
            return new Border { Style = UI.S("Card"), Padding = new Thickness(14, 9, 18, 9), Child = bar };
        }

        // ------------------------------------------------------------ the numbers
        /// <summary>The big number and its slider. Gives back what draws them again.</summary>
        Action DialParts(Dial d, double size, FrameworkElement beside, Panel into, Action moved)
        {
            var number = new TextBlock { FontSize = size, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush"), FontFamily = UI.F("UiFont") };
            var unit = new TextBlock { FontSize = Math.Max(13, size * 0.36), Foreground = UI.B("DimBrush"), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(size * 0.14, 0, 0, size * 0.16) };
            var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = beside == null ? HorizontalAlignment.Center : HorizontalAlignment.Left };
            line.Children.Add(number); line.Children.Add(unit);
            var both = new Grid();
            both.Children.Add(line);
            if (beside != null) { beside.HorizontalAlignment = HorizontalAlignment.Right; beside.VerticalAlignment = VerticalAlignment.Center; both.Children.Add(beside); }
            into.Children.Add(both);
            var sl = new Slider { Style = UI.S("Slider"), Minimum = d.Min, Maximum = d.Max, TickFrequency = d.Step, IsSnapToTickEnabled = true, SmallChange = d.Step, LargeChange = d.Step, Margin = new Thickness(0, 4, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(sl, d.Title);
            into.Children.Add(sl);
            bool mine = false;
            Action show = () =>
            {
                double v = d.Value;
                string n = d.Show(v);
                number.Text = n;
                unit.Text = char.IsDigit(n[0]) ? d.Unit : "";
                mine = true; sl.Value = v; mine = false;
            };
            sl.ValueChanged += (s, e) =>
            {
                if (mine) return;
                d.Want = Math.Round(sl.Value);
                if (d.Want == Math.Round(d.Now())) d.Want = double.NaN;
                show(); moved();
            };
            show();
            return show;
        }

        bool Apply(params Dial[] dials)
        {
            bool ok = true;
            foreach (var d in dials)
            {
                if (double.IsNaN(d.Want)) continue;
                ok &= d.Set(d.Want);
                d.Want = double.NaN;
            }
            Changed();
            if (putBackShown != null) putBackShown();
            foreach (var show in dialsShown.ToList()) show();
            if (!ok) Toast.Show(core, "Windows didn't change it", "Try again, or change it in Windows' own Settings.", null, null, true);
            return ok;
        }

        FrameworkElement DialCard(Dial d, Action details)
        {
            var sp = new StackPanel();
            var icon = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(9), Background = UI.B("ChipBrush"), Child = UI.Glyph(d.Glyph, 15), Margin = new Thickness(0, 0, 11, 0) };
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = d.Title, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush") });
            words.Background = Brushes.Transparent;
            words.ToolTip = d.Under;
            var now = new TextBlock { FontSize = 10.5, FontWeight = FontWeights.SemiBold };
            var pill = new Border { Child = now, CornerRadius = new CornerRadius(9), Padding = new Thickness(9, 3, 9, 4), VerticalAlignment = VerticalAlignment.Top, Background = UI.B("ChipBrush") };
            DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(pill, Dock.Right);
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            head.Children.Add(icon); head.Children.Add(pill); head.Children.Add(words);
            sp.Children.Add(head);

            Button apply = null;
            bool done = false;
            Action state = () =>
            {
                now.Text = "NOW " + d.Say(d.Now()).ToUpperInvariant();
                now.Foreground = UI.B(done ? "SuccessBrush" : "DimBrush");
                if (apply != null) apply.IsEnabled = !double.IsNaN(d.Want);
            };
            apply = UI.Btn("Apply", "PrimaryBtn", () => { done = Apply(d); state(); });
            var more = UI.Btn("Details", "GhostBtn", details);
            more.Margin = new Thickness(0, 0, 6, 0);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(more); buttons.Children.Add(apply);
            var redraw = DialParts(d, 32, buttons, sp, () => { done = false; state(); });
            dialsShown.Add(() => { redraw(); state(); });
            state();
            return new Border { Style = UI.S("Card"), Padding = new Thickness(18, 14, 18, 12), Child = sp };
        }

        static FrameworkElement SideBySide(FrameworkElement a, FrameworkElement b)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) }); g.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(b, 2);
            g.Children.Add(a); g.Children.Add(b);
            return g;
        }

        // ------------------------------------------------------------ the pop-up over the page
        /// <summary>One key or part of the mouse, big: its number, and what else there is to it.</summary>
        internal void OpenDial(string title, string small, string measure, Dial[] dials, params FrameworkElement[] more)
        {
            CloseOverlay();
            foreach (var d in dials) d.Want = double.NaN;
            overlay.Background = UI.Hex("#8C000000");
            var sp = new StackPanel();
            var card = new Border
            {
                Width = 430, Background = UI.B("PopupBrush"), CornerRadius = new CornerRadius(16), Padding = new Thickness(28, 22, 28, 24), BorderBrush = UI.B("LineBrush"), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = sp, Focusable = true, FocusVisualStyle = null,
                Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 8, Opacity = 0.6, Color = Colors.Black }
            };
            var head = new Grid();
            head.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            var x = UI.Btn(null, "GhostBtn", CloseOverlay, "\uE711");
            x.HorizontalAlignment = HorizontalAlignment.Right; x.Margin = new Thickness(0, -6, -12, -6);
            System.Windows.Automation.AutomationProperties.SetName(x, "Close");
            head.Children.Add(x);
            sp.Children.Add(head);

            Button apply = null;
            Action moved = () => { if (apply != null) apply.IsEnabled = dials.Any(d => !double.IsNaN(d.Want)); };
            bool first = true;
            foreach (var d in dials)
            {
                sp.Children.Add(new TextBlock { Text = d.Title, FontSize = 12.5, Foreground = UI.B("DimBrush"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, first ? 10 : 16, 0, 0) });
                DialParts(d, first ? 60 : 30, null, sp, moved);
                first = false;
            }
            popupSays = new TextBlock { Text = measure, FontSize = 12.5, Foreground = UI.B("TextBrush"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
            sp.Children.Add(new Border { Background = UI.B("ChipBrush"), CornerRadius = new CornerRadius(9), Padding = new Thickness(12, 8, 12, 9), Margin = new Thickness(0, 16, 0, 0), Child = popupSays });
            foreach (var m in more) { m.Margin = new Thickness(2, 14, 0, 0); sp.Children.Add(m); }
            sp.Children.Add(new TextBlock { Text = small, FontSize = 12, Foreground = UI.B("DimBrush"), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 14, 0, 14) });
            apply = UI.Btn("Apply", "PrimaryBtn", () =>
            {
                string what = string.Join(", ", dials.Where(d => !double.IsNaN(d.Want)).Select(d => d.Title + ": " + d.Say(d.Want)));
                if (Apply(dials)) Done(card, what); else CloseOverlay();
            });
            apply.HorizontalAlignment = HorizontalAlignment.Stretch;
            apply.Height = 40;
            sp.Children.Add(apply);
            moved();

            card.MouseLeftButtonDown += (s, e) => e.Handled = true;
            overlay.MouseLeftButtonDown += OverlayBackdropClick;
            host.Effect = new BlurEffect { Radius = 12, RenderingBias = RenderingBias.Performance };
            overlayClosing = () => { host.Effect = null; popupSays = null; foreach (var d in dials) d.Want = double.NaN; foreach (var show in dialsShown.ToList()) show(); };
            overlay.Children.Add(card);
            overlay.Visibility = Visibility.Visible;
            UI.FadeIn(card);
            card.Focus();
        }

        /// <summary>The same ring, by itself over the page, with everything Optimize just did.</summary>
        void Optimized(string what)
        {
            CloseOverlay();
            overlay.Background = UI.Hex("#8C000000");
            var card = new Border
            {
                Width = 380, Background = UI.B("PopupBrush"), CornerRadius = new CornerRadius(16), Padding = new Thickness(28, 12, 28, 16), BorderBrush = UI.B("LineBrush"), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Focusable = true, FocusVisualStyle = null,
                Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 8, Opacity = 0.6, Color = Colors.Black }
            };
            card.MouseLeftButtonDown += (s, e) => e.Handled = true;
            overlay.MouseLeftButtonDown += OverlayBackdropClick;
            host.Effect = new BlurEffect { Radius = 12, RenderingBias = RenderingBias.Performance };
            overlayClosing = () => host.Effect = null;
            overlay.Children.Add(card);
            overlay.Visibility = Visibility.Visible;
            Done(card, what, 3200);
            UI.FadeIn(card);
            card.Focus();
        }

        /// <summary>It's set already: the ring only says so, then the pop-up goes.</summary>
        void Done(Border card, string what, int stays = 1300)
        {
            const double R = 46, Thick = 5;
            double round = Math.PI * (2 * R - Thick) / Thick;
            var ring = new Ellipse { Width = 2 * R, Height = 2 * R, StrokeThickness = Thick, Stroke = UI.B("SuccessBrush"), StrokeDashArray = new DoubleCollection { round, round }, StrokeDashOffset = 0, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(-90) };
            var tick = UI.Glyph("\uE73E", 30);
            tick.Foreground = UI.B("SuccessBrush");
            var mark = new Grid { Margin = new Thickness(0, 26, 0, 18) };
            mark.Children.Add(new Ellipse { Width = 2 * R, Height = 2 * R, StrokeThickness = Thick, Stroke = UI.B("ChipBrush") });
            mark.Children.Add(ring); mark.Children.Add(tick);
            var sp = new StackPanel();
            sp.Children.Add(mark);
            sp.Children.Add(new TextBlock { Text = "Done", FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush"), HorizontalAlignment = HorizontalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = what, FontSize = 12.5, Foreground = UI.B("DimBrush"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 10) });
            card.Child = sp;
            ring.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty, new DoubleAnimation(round, 0, TimeSpan.FromMilliseconds(420)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut } });
            tick.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)) { BeginTime = TimeSpan.FromMilliseconds(340) });
            var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(stays) };
            wait.Tick += (s, e) => { wait.Stop(); if (overlay.Children.Contains(card)) CloseOverlay(); };
            wait.Start();
        }

        /// <summary>A switch with its words, in the pop-up.</summary>
        static FrameworkElement PopupSwitch(string title, string says, bool on, Action<bool> set)
        {
            var words = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
            words.Children.Add(new TextBlock { Text = title, FontSize = 13.5, Foreground = UI.B("TextBrush") });
            words.Children.Add(new TextBlock { Text = says, FontSize = 12, Foreground = UI.B("DimBrush"), TextWrapping = TextWrapping.Wrap });
            var t = UI.Toggle(on, set);
            t.VerticalAlignment = VerticalAlignment.Center;
            System.Windows.Automation.AutomationProperties.SetName(t, title);
            DockPanel.SetDock(t, Dock.Right);
            var d = new DockPanel();
            d.Children.Add(t); d.Children.Add(words);
            return d;
        }

        void Measured(TextBlock says, string text) { says.Text = text; if (popupSays != null) popupSays.Text = text; }

        // ------------------------------------------------------------ hearing your keys and your mouse
        /// <summary>Keys go down and light up on the picture while this window is in front, and a held one is measured.</summary>
        void HearKeys(Board3D b, TextBlock says)
        {
            var timer = new HoldTimer();
            Func<KeyEventArgs, int> code = e => KeyInterop.VirtualKeyFromKey(e.Key == Key.System ? e.SystemKey : e.Key);
            KeyEventHandler down = (s, e) =>
            {
                if (e.Handled) return;
                int vk = code(e);
                double ms = pressClock.Elapsed.TotalMilliseconds;
                b.Key(vk, true);
                timer.Down(vk, ms);
                string name = Board3D.KeyName(vk);
                if (timer.Wait > 0) Measured(says, "Measured: " + name + " repeated after " + Math.Round(timer.Wait) + " ms" + (timer.Rate > 0 ? ", then " + Math.Round(timer.Rate) + " times a second" : ""));
                // the picture or the pop-up has the keyboard: keys don't also move around the page
                var at = Keyboard.FocusedElement;
                Key k = e.Key == Key.System ? e.SystemKey : e.Key;
                bool leave = k == Key.Tab || k == Key.Escape || k == Key.F4 && e.Key == Key.System;
                if (!leave && (at == b || at is Border || at == this || at == null)) e.Handled = true;
            };
            KeyEventHandler up = (s, e) => { int vk = code(e); b.Key(vk, false); timer.Up(vk); if (e.Key == Key.System && (Keyboard.FocusedElement == b || Keyboard.FocusedElement is Border)) e.Handled = true; };
            EventHandler away = (s, e) => { b.LetGo(); timer.Up(0); timer = new HoldTimer(); };
            bool on = false;
            b.Loaded += (s, e) => { if (on) return; on = true; PreviewKeyDown += down; PreviewKeyUp += up; Deactivated += away; b.Focus(); };
            b.Unloaded += (s, e) => { if (!on) return; on = false; PreviewKeyDown -= down; PreviewKeyUp -= up; Deactivated -= away; };
        }

        /// <summary>The mouse's buttons light up on the picture, and how often it reports is measured while you move it.</summary>
        void HearMouse(Board3D b, TextBlock says)
        {
            var rate = new RateTimer();
            b.Moved = (dx, dy) =>
            {
                if (!rate.Add(pressClock.Elapsed.TotalMilliseconds) || popupSays != null) return;
                says.Text = "Measured: " + rate.Hz + " Hz, a report every " + (1000.0 / rate.Hz).ToString(rate.Hz > 1000 ? "0.###" : "0.#") + " ms" + (rate.Sure && rate.Hz < 900 ? ". Set 1000 Hz in your mouse's own app for less delay" : "");
            };
            double last = -9999;
            b.Pressed = (i, isDown) =>
            {
                if (i != 0 || !isDown) return;
                double ms = pressClock.Elapsed.TotalMilliseconds, apart = ms - last;
                last = ms;
                if (apart < 900 && popupSays != null && "clicks".Equals(popupSays.Tag)) popupSays.Text = "Your double-click: " + Math.Round(apart) + " ms apart";
            };
            EventHandler here = (s, e) =>
            {
                if (core.Overlays == null) return;
                bool listen = b.IsLoaded && IsActive;
                if (!listen) b.LetGo();
                if (listen) core.Overlays.Ear = b; else if (core.Overlays.Ear == b) core.Overlays.Ear = null;
            };
            b.Loaded += (s, e) => { Activated -= here; Deactivated -= here; Activated += here; Deactivated += here; here(null, null); };
            b.Unloaded += (s, e) => { Activated -= here; Deactivated -= here; if (core.Overlays != null && core.Overlays.Ear == b) core.Overlays.Ear = null; };
        }
    }
}
