using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Sovereign
{
    /// <summary>
    /// Colour picking: a pill showing the colour and its hex code, which opens a picker under it (a saturation and
    /// brightness square, a hue bar and a hex box). Changes are reported live while you drag, and once more when the
    /// picker closes. Esc puts the colour back the way it was.
    /// </summary>
    static class ColorPick
    {
        static readonly FontFamily Mono = new FontFamily("Cascadia Mono, Consolas");

        public static FrameworkElement Button(string hex, Action<string> changing, Action<string> done)
        {
            string current = ToHex(Parse(hex, Color.FromRgb(0x5A, 0xB4, 0xFF)));
            var dot = new Ellipse { Width = 18, Height = 18, Fill = Solid(current), Stroke = UI.Themed("#38FFFFFF"), StrokeThickness = 1, VerticalAlignment = VerticalAlignment.Center };
            var text = new TextBlock { Text = current, FontFamily = Mono, FontSize = 12.5, Foreground = UI.B("TextBrush"), Margin = new Thickness(9, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
            var chev = UI.Glyph("\uE70D", 9);
            chev.Foreground = UI.B("MutedBrush");
            var chevTurn = new RotateTransform();
            chev.RenderTransform = chevTurn;
            chev.RenderTransformOrigin = new Point(0.5, 0.5);
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(dot);
            sp.Children.Add(text);
            sp.Children.Add(chev);
            var pill = new Border
            {
                Height = 32, Padding = new Thickness(7, 0, 11, 0), CornerRadius = new CornerRadius(16), Background = UI.B("InputBrush"), Tag = "colour",
                BorderBrush = UI.B("LineBrush"), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, Child = sp,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Pick a colour"
            };
            Popup popup = null;
            pill.MouseEnter += (s, e) => pill.BorderBrush = UI.B("PanelOnLineBrush");
            pill.MouseLeave += (s, e) => { if (popup == null || !popup.IsOpen) pill.BorderBrush = UI.B("LineBrush"); };
            pill.MouseLeftButtonUp += (s, e) =>
            {
                if (popup != null && popup.IsOpen) { Close(popup); return; }
                popup = Open(pill, current, h =>
                {
                    current = h;
                    dot.Fill = Solid(h);
                    text.Text = h;
                    if (changing != null) changing(h);
                }, done, () => { chevTurn.Angle = 0; if (!pill.IsMouseOver) pill.BorderBrush = UI.B("LineBrush"); });
                pill.BorderBrush = UI.B("PanelOnLineBrush");
                chevTurn.Angle = 180;
            };
            return pill;
        }

        /// <summary>Closes a picker opened with Open, keeping the colour.</summary>
        public static void Close(Popup picker)
        {
            var close = picker.Tag as Action;
            if (close != null) close(); else picker.IsOpen = false;
        }

        /// <summary>Opens the picker under an element. It closes on a click or scroll anywhere else in the window, when
        /// the window moves, minimizes or closes, when you switch to another app, or on Esc (which also puts the
        /// starting colour back). Not on the window's own Deactivated: typing in the hex box makes the picker the
        /// active window, which deactivates the window it belongs to. done gets the colour if it changed; closed is
        /// called however it closes.</summary>
        public static Popup Open(FrameworkElement anchor, string hex, Action<string> changing, Action<string> done, Action closed)
        {
            var panel = new ColorPanel(hex);
            panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            // StaysOpen: the picker closes itself (below), so dragging can capture the mouse like any control
            var popup = new Popup
            {
                AllowsTransparency = true, StaysOpen = true, PlacementTarget = anchor, Placement = PlacementMode.Bottom,
                HorizontalOffset = OffsetFor(anchor, panel.DesiredSize.Width), PopupAnimation = PopupAnimation.Fade, Child = panel, LayoutTransform = Zoom.Of(anchor)
            };
            string start = panel.Hex;
            bool finished = false;
            panel.Picked += h => { if (changing != null) changing(h); };
            var w = Window.GetWindow(anchor);
            var app = Application.Current;
            MouseButtonEventHandler outside = null;
            MouseWheelEventHandler wheel = null;
            EventHandler away = null;
            // every way of closing comes through here once (Popup.Closed alone isn't enough: it only comes once the
            // popup's window has been made, which can be later than a quick close)
            Action<bool> finish = keep =>
            {
                if (finished) return;
                finished = true;
                if (w != null) { w.PreviewMouseDown -= outside; w.PreviewMouseWheel -= wheel; w.LocationChanged -= away; w.StateChanged -= away; w.Closed -= away; }
                if (app != null) app.Deactivated -= away;
                popup.IsOpen = false;
                bool changed = !string.Equals(panel.Hex, start, StringComparison.OrdinalIgnoreCase);
                if (!keep && changed && changing != null) changing(start);
                if (keep && changed && done != null) done(panel.Hex);
                if (closed != null) closed();
            };
            outside = (s, e) => { if (!anchor.IsMouseOver) finish(true); };
            wheel = (s, e) => finish(true);
            away = (s, e) => finish(true);
            panel.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { finish(false); e.Handled = true; } };
            popup.Closed += (s, e) => finish(true);
            popup.Tag = (Action)(() => finish(true));
            if (w != null) { w.PreviewMouseDown += outside; w.PreviewMouseWheel += wheel; w.LocationChanged += away; w.StateChanged += away; w.Closed += away; }
            if (app != null) app.Deactivated += away;
            popup.IsOpen = true;
            return popup;
        }

        /// <summary>How far to shift the picker sideways to line it up with the anchor: its left edge under the anchor's
        /// left edge, or, when the anchor sits in the right half of its window, its right edge under the anchor's right edge
        /// (so it opens towards the middle of the window, not off the side).</summary>
        public static double OffsetFor(FrameworkElement anchor, double panelWidth)
        {
            bool right = false;
            try
            {
                var w = Window.GetWindow(anchor);
                var content = w == null ? null : w.Content as FrameworkElement;
                if (content != null) right = anchor.TranslatePoint(new Point(anchor.ActualWidth / 2, 0), content).X > content.ActualWidth / 2;
            }
            catch { }
            return right ? anchor.ActualWidth - panelWidth + ColorPanel.Shadow : -ColorPanel.Shadow;
        }

        // ------------------------------------------------------------ colour maths
        public static Color Parse(string hex, Color fallback)
        {
            Color c;
            return TryParse(hex, out c) ? c : fallback;
        }

        /// <summary>Reads "#RRGGBB" or "RRGGBB" (any case, spaces ignored).</summary>
        public static bool TryParse(string hex, out Color c)
        {
            c = Colors.Transparent;
            string t = (hex ?? "").Trim().TrimStart('#');
            int v;
            if (t.Length != 6 || !int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return false;
            c = Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
            return true;
        }

        public static string ToHex(Color c) { return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); }

        public static Color FromHsv(double h, double s, double v)
        {
            h = ((h % 360) + 360) % 360;
            double c = v * s, x = c * (1 - Math.Abs((h / 60) % 2 - 1)), m = v - c, r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; }
            else if (h < 120) { r = x; g = c; }
            else if (h < 180) { g = c; b = x; }
            else if (h < 240) { g = x; b = c; }
            else if (h < 300) { r = x; b = c; }
            else { r = c; b = x; }
            return Color.FromRgb(Byte(r + m), Byte(g + m), Byte(b + m));
        }

        public static void ToHsv(Color c, out double h, out double s, out double v)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            h = 0;
            if (d > 0)
            {
                if (max == r) h = 60 * (((g - b) / d) % 6);
                else if (max == g) h = 60 * ((b - r) / d + 2);
                else h = 60 * ((r - g) / d + 4);
            }
            if (h < 0) h += 360;
            s = max == 0 ? 0 : d / max;
            v = max;
        }

        /// <summary>Relative luminance (0 black to 1 white), for picking dark or white text on a colour.</summary>
        public static double Luminance(Color c)
        {
            Func<byte, double> lin = x => { double f = x / 255.0; return f <= 0.03928 ? f / 12.92 : Math.Pow((f + 0.055) / 1.055, 2.4); };
            return 0.2126 * lin(c.R) + 0.7152 * lin(c.G) + 0.0722 * lin(c.B);
        }

        static byte Byte(double d) { return (byte)Math.Max(0, Math.Min(255, Math.Round(d * 255))); }

        static SolidColorBrush Solid(string hex)
        {
            var b = new SolidColorBrush(Parse(hex, Colors.Gray));
            b.Freeze();
            return b;
        }
    }

    /// <summary>The picker itself: drag in the square for how strong and how bright, along the bar for the hue,
    /// or type a hex code.</summary>
    sealed class ColorPanel : Border
    {
        public const double Shadow = 14;
        const double W = 232, H = 150, Bar = 14;
        double h, s, v;
        bool settingText;
        readonly Rectangle hueFill = new Rectangle();
        readonly Ellipse svKnob, hueKnob, preview;
        readonly TranslateTransform svPos = new TranslateTransform(), huePos = new TranslateTransform();
        readonly TextBox hexBox;

        /// <summary>Raised on every change, with the colour as "#RRGGBB".</summary>
        public event Action<string> Picked;
        public Color Current { get { return ColorPick.FromHsv(h, s, v); } }
        public string Hex { get { return ColorPick.ToHex(Current); } }

        public ColorPanel(string hex)
        {
            ColorPick.ToHsv(ColorPick.Parse(hex, Color.FromRgb(0x5A, 0xB4, 0xFF)), out h, out s, out v);
            Background = UI.Themed("#1D2431");
            BorderBrush = UI.B("LineBrush");
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(14);
            Padding = new Thickness(14);
            Margin = new Thickness(Shadow, 6, Shadow, Shadow + 4);   // room for the shadow inside the popup
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = 0.55, Color = Colors.Black };
            var sp = new StackPanel { Width = W };

            // saturation grows to the right, brightness falls downwards
            var sv = new Grid { Width = W, Height = H, Cursor = Cursors.Cross, Background = Brushes.Transparent };
            var art = new Grid { Clip = new RectangleGeometry(new Rect(0, 0, W, H), 10, 10) };
            art.Children.Add(hueFill);
            art.Children.Add(new Rectangle { Fill = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0) });
            art.Children.Add(new Rectangle { Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) });
            art.Children.Add(new Border { CornerRadius = new CornerRadius(10), BorderBrush = UI.Themed("#1AFFFFFF"), BorderThickness = new Thickness(1) });
            sv.Children.Add(art);
            svKnob = Knob(18, svPos);
            var svLayer = new Canvas { IsHitTestVisible = false };
            svLayer.Children.Add(svKnob);
            sv.Children.Add(svLayer);
            sp.Children.Add(sv);

            // hue, all the way round
            var hue = new Grid { Height = Bar, Margin = new Thickness(0, 16, 0, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            var rainbow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            for (int i = 0; i <= 6; i++) rainbow.GradientStops.Add(new GradientStop(ColorPick.FromHsv(i * 60, 1, 1), i / 6.0));
            rainbow.Freeze();
            hue.Children.Add(new Border { CornerRadius = new CornerRadius(Bar / 2), Background = rainbow });
            hueKnob = Knob(20, huePos);
            var hueLayer = new Canvas { IsHitTestVisible = false };
            hueLayer.Children.Add(hueKnob);
            hue.Children.Add(hueLayer);
            sp.Children.Add(hue);

            // what you've picked, and its hex code to copy or type
            var row = new Grid { Margin = new Thickness(0, 16, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            preview = new Ellipse { Width = 34, Height = 34, Stroke = UI.Themed("#2EFFFFFF"), StrokeThickness = 1, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(preview);
            var boxWrap = new Border { Height = 34, Margin = new Thickness(12, 0, 0, 0), CornerRadius = new CornerRadius(9), Background = UI.B("InputBrush"), BorderBrush = UI.B("LineBrush"), BorderThickness = new Thickness(1) };
            Grid.SetColumn(boxWrap, 1);
            var bg = new Grid();
            bg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bg.ColumnDefinitions.Add(new ColumnDefinition());
            bg.Children.Add(new TextBlock { Text = "HEX", FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = UI.B("MutedBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 1, 10, 0) });
            hexBox = new TextBox
            {
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = UI.B("TextBrush"), CaretBrush = UI.B("TextBrush"),
                FontSize = 13.5, FontFamily = new FontFamily("Cascadia Mono, Consolas"), VerticalContentAlignment = VerticalAlignment.Center,
                MaxLength = 7, Padding = new Thickness(0), FocusVisualStyle = null, CharacterCasing = CharacterCasing.Upper
            };
            Grid.SetColumn(hexBox, 1);
            bg.Children.Add(hexBox);
            boxWrap.Child = bg;
            hexBox.GotKeyboardFocus += (o, e) => { boxWrap.SetResourceReference(Border.BorderBrushProperty, "AccentBrush"); hexBox.SelectAll(); };
            hexBox.LostKeyboardFocus += (o, e) => { boxWrap.BorderBrush = UI.B("LineBrush"); SetText(); };
            hexBox.PreviewMouseLeftButtonDown += (o, e) => { if (!hexBox.IsKeyboardFocusWithin) { hexBox.Focus(); e.Handled = true; } };
            hexBox.KeyDown += (o, e) => { if (e.Key == Key.Enter) { SetText(); hexBox.SelectAll(); } };
            hexBox.TextChanged += (o, e) =>
            {
                if (settingText) return;
                Color c;
                if (!ColorPick.TryParse(hexBox.Text, out c)) return;
                double nh, ns, nv;
                ColorPick.ToHsv(c, out nh, out ns, out nv);
                if (ns > 0 && nv > 0) h = nh;   // greys have no hue: the bar stays where it was
                s = ns; v = nv;
                Update(false);
            };
            row.Children.Add(boxWrap);
            sp.Children.Add(row);
            Child = sp;

            Drag(sv, p => PickAt(false, p));
            Drag(hue, p => PickAt(true, p));
            Update(true);
        }

        /// <summary>Picks from a point in the square (hueBar false) or along the bar, as a click or drag there would.</summary>
        internal void PickAt(bool hueBar, Point p)
        {
            if (hueBar) h = Math.Min(359.9, Clamp(p.X / W) * 360);
            else { s = Clamp(p.X / W); v = 1 - Clamp(p.Y / H); }
            Update(true);
        }

        static double Clamp(double x) { return x < 0 ? 0 : x > 1 ? 1 : x; }

        static void Drag(FrameworkElement area, Action<Point> at)
        {
            area.MouseLeftButtonDown += (o, e) => { area.CaptureMouse(); at(e.GetPosition(area)); e.Handled = true; };
            area.MouseMove += (o, e) => { if (area.IsMouseCaptured) at(e.GetPosition(area)); };
            area.MouseLeftButtonUp += (o, e) => { if (area.IsMouseCaptured) area.ReleaseMouseCapture(); };
        }

        static Ellipse Knob(double size, TranslateTransform pos)
        {
            return new Ellipse
            {
                Width = size, Height = size, Stroke = Brushes.White, StrokeThickness = 3, RenderTransform = pos,
                Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = 0.5, Color = Colors.Black }
            };
        }

        void SetText()
        {
            settingText = true;
            hexBox.Text = Hex;
            settingText = false;
        }

        void Update(bool text)
        {
            Color c = Current, pure = ColorPick.FromHsv(h, 1, 1);
            hueFill.Fill = new SolidColorBrush(pure);
            hueKnob.Fill = new SolidColorBrush(pure);
            svKnob.Fill = new SolidColorBrush(c);
            preview.Fill = new SolidColorBrush(c);
            svPos.X = s * W - 9; svPos.Y = (1 - v) * H - 9;
            huePos.X = h / 360 * W - 10; huePos.Y = Bar / 2 - 10;
            if (text) SetText();
            if (Picked != null) Picked(Hex);
        }
    }
}
