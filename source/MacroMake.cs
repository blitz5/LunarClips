using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Sovereign
{
    /// <summary>Picking a spot on the screen: see-through over everything, with the numbers beside the mouse. A click picks it
    /// (and clicks nothing underneath); Esc or a right-click doesn't.</summary>
    class SpotPicker : Window
    {
        internal static Func<int[]> Instead;        // the self-test: the spot, without showing anything

        readonly TextBlock says = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
        readonly Border pill;
        readonly Action<int[]> done;
        bool over, settled;

        /// <summary>done gets the spot in real pixels, or null.</summary>
        public static void Pick(Window from, Action<int[]> done)
        {
            if (Instead != null) { done(Instead()); return; }
            var was = from.WindowState;
            var p = new SpotPicker(at => { from.WindowState = was == WindowState.Minimized ? WindowState.Normal : was; from.Activate(); done(at); });
            p.Show();
            p.Activate();
            // then the app gets out of the way, as the spot is in the window behind it. Without handing the keys to that window,
            // or Esc would never get here
            ShowWindow(new WindowInteropHelper(from).Handle, 7);
            var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            wait.Tick += (s, e) => { wait.Stop(); if (p.over) return; if (!p.IsActive) p.Activate(); p.settled = true; };
            wait.Start();
        }
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int how);

        internal SpotPicker(Action<int[]> done)
        {
            this.done = done;
            Title = "Pick a spot";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));       // as good as nothing, but it catches the click
            Cursor = Cursors.Cross;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = SystemParameters.VirtualScreenLeft; Top = SystemParameters.VirtualScreenTop;
            Width = SystemParameters.VirtualScreenWidth; Height = SystemParameters.VirtualScreenHeight;
            FontFamily = UI.F("UiFont");
            var hint = new TextBlock { Text = "Click to pick  ·  Esc to cancel", FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255)), Margin = new Thickness(0, 1, 0, 0) };
            var sp = new StackPanel();
            sp.Children.Add(says); sp.Children.Add(hint);
            pill = new Border
            {
                Child = sp, Background = new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x18)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x5C)), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 7, 12, 8), IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
            };
            var room = new Grid();
            room.Children.Add(pill);
            Content = room;
            Loaded += (s, e) => Follow(Mouse.GetPosition(this));
            MouseMove += (s, e) => Follow(e.GetPosition(this));
            MouseLeftButtonDown += (s, e) => { e.Handled = true; Finish(MacroPlayer.Spot()); };
            MouseRightButtonDown += (s, e) => { e.Handled = true; Finish(null); };
            KeyDown += (s, e) => { if (e.Key == Key.Escape) { e.Handled = true; Finish(null); } };
            Deactivated += (s, e) => { if (settled) Finish(null); };       // you went to another window
            Closed += (s, e) => Finish(null);
        }

        void Follow(Point p)
        {
            var at = MacroPlayer.Spot();
            says.Text = at[0] + ", " + at[1];
            pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double w = pill.DesiredSize.Width - pill.Margin.Left, h = pill.DesiredSize.Height - pill.Margin.Top;
            double x = p.X + 20 + w > ActualWidth ? p.X - 20 - w : p.X + 20, y = p.Y + 20 + h > ActualHeight ? p.Y - 20 - h : p.Y + 20;
            pill.Margin = new Thickness(Math.Max(0, Math.Min(ActualWidth - w, x)), Math.Max(0, Math.Min(ActualHeight - h, y)), 0, 0);
        }

        void Finish(int[] at)
        {
            if (over) return;
            over = true;
            try { Close(); } catch (InvalidOperationException) { }      // it's closing already
            done(at);
        }
    }

    partial class MainWindow
    {
        /// <summary>A macro made without recording: type a text, click a spot, or drag from one to another.</summary>
        internal static Macro MadeMacro(string kind, string text, string button, int[] from, int[] to, bool smooth)
        {
            var m = new Macro { NoDelay = true };
            if (kind == "text")
            {
                string t = Macro.TextStep(text);
                if (t == null) return null;
                m.Steps.Add(t);
                string n = Macro.Clean(Macro.TextIn(t).Replace('\n', ' '));
                m.Name = n.Length > 24 ? n.Substring(0, char.IsHighSurrogate(n[23]) ? 23 : 24).TrimEnd() : n;
                return m;
            }
            if (from == null) return null;
            m.Steps.Add("x" + from[0] + ":" + from[1]);
            if (kind == "click")
            {
                string b = button == "right" ? "1" : "0";
                for (int i = 0; i < (button == "double" ? 2 : 1); i++) { m.Steps.Add("m+" + b); m.Steps.Add("m-" + b); }
                m.Name = (button == "right" ? "Right click " : button == "double" ? "Double click " : "Click ") + from[0] + " x " + from[1];
                return m;
            }
            if (to == null) return null;
            m.Steps.Add("m+0");
            m.Steps.Add(smooth ? "g" + to[0] + ":" + to[1] + ":250" : "x" + to[0] + ":" + to[1]);
            m.Steps.Add("m-0");
            m.Name = smooth ? "Smooth drag" : "Drag";
            return m;
        }

        string makeKind = "text";

        void MakeMacro()
        {
            CloseOverlay();
            overlay.Background = UI.Hex("#A6000000");
            string text = "", button = "left", hotkey = "";
            int[] from = null, to = null;
            bool smooth = false;
            var card = new Border
            {
                Width = 520, Background = UI.B("PopupBrush"), CornerRadius = new CornerRadius(16), Padding = new Thickness(24, 20, 24, 20), BorderBrush = UI.B("LineBrush"), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 8, Opacity = 0.6, Color = Colors.Black }
            };
            var sp = new StackPanel();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            var title = UI.T("Make a macro", "H2");
            title.FontSize = 18; title.VerticalAlignment = VerticalAlignment.Center;
            var fields = new StackPanel();
            Button add = null;
            Func<Macro> made = () => MadeMacro(makeKind, text, button, from, to, smooth);
            Action fill = null;
            var kinds = UI.Segmented(new[] { new[] { "text", "Type text" }, new[] { "click", "Click" }, new[] { "drag", "Drag" } }, makeKind, v => { makeKind = v; fill(); });
            DockPanel.SetDock(kinds, Dock.Right);
            head.Children.Add(kinds); head.Children.Add(title);
            sp.Children.Add(head);
            sp.Children.Add(fields);

            Func<string, Func<int[]>, Action<int[]>, FrameworkElement> spot = (name, get, set) =>
            {
                var says = UI.T("", "Dim");
                says.VerticalAlignment = VerticalAlignment.Center;
                Action show = () => { var p = get(); says.Text = p == null ? "Not picked" : p[0] + ", " + p[1]; says.Foreground = UI.B(p == null ? "MutedBrush" : "TextBrush"); };
                show();
                return UI.Row(name, null, UI.HStack(says, UI.Btn("Pick on screen", "Btn", () => SpotPicker.Pick(this, p => { if (p == null) return; set(p); show(); add.IsEnabled = made() != null; }), "\uE8B0")));
            };
            fill = () =>
            {
                fields.Children.Clear();
                if (makeKind == "text")
                {
                    var box = new TextBox { Style = UI.S("Input"), Text = text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxLength = Macro.MaxText, Height = 92, Padding = new Thickness(8, 5, 8, 5), VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                    System.Windows.Automation.AutomationProperties.SetName(box, "What it types");
                    box.TextChanged += (s, e) => { text = box.Text; add.IsEnabled = made() != null; };
                    fields.Children.Add(box);
                    fields.Children.Add(UI.T("Saved as plain text: no passwords.", "Dim", new Thickness(2, 8, 0, 10)));
                    box.Loaded += (s, e) => { box.Focus(); box.CaretIndex = box.Text.Length; };
                }
                else if (makeKind == "click")
                {
                    fields.Children.Add(spot("Where", () => from, p => from = p));
                    fields.Children.Add(UI.Row("Button", null, UI.Segmented(new[] { new[] { "left", "Left" }, new[] { "right", "Right" }, new[] { "double", "Double" } }, button, v => button = v)));
                }
                else
                {
                    fields.Children.Add(spot("From", () => from, p => from = p));
                    fields.Children.Add(spot("To", () => to, p => to = p));
                    fields.Children.Add(UI.Row("How", "?Smooth moves there in small steps, for games that miss a fast one.", UI.Segmented(new[] { new[] { "fast", "Fast" }, new[] { "smooth", "Smooth" } }, smooth ? "smooth" : "fast", v => smooth = v == "smooth")));
                }
                fields.Children.Add(UI.Row("Its hotkey", null, new HotkeyBox(core, hotkey, v => hotkey = v)));
                if (add != null) add.IsEnabled = made() != null;
            };

            add = UI.Btn("Add it", "PrimaryBtn", () =>
            {
                var m = made();
                if (m == null) return;
                m.Hotkey = hotkey;
                var list = Macro.ParseAll(core.S.Macros);
                if (list.Count >= Macro.MaxMacros) { CloseOverlay(); return; }
                list.Add(m);
                core.S.Macros = Macro.FormatAll(list);
                Changed();
                core.ApplyHotkeysNow();
                CloseOverlay();
                Reload();
            });
            fill();
            var buttons = UI.HStack(UI.Btn("Cancel", "Btn", CloseOverlay), add);
            buttons.Margin = new Thickness(0, 14, 0, 0);
            sp.Children.Add(buttons);
            card.Child = sp;
            card.MouseLeftButtonDown += (s, e) => e.Handled = true;
            overlay.MouseLeftButtonDown += OverlayBackdropClick;
            overlay.Children.Add(card);
            overlay.Visibility = Visibility.Visible;
            UI.FadeIn(card);
        }
    }
}
