using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace Sovereign
{
    // ======================================================================== small UI toolkit
    static class UI
    {
        public static object Res(string k) { return Application.Current.FindResource(k); }
        public static Style S(string k) { return (Style)Res(k); }
        public static Brush B(string k) { return (Brush)Res(k); }
        public static FontFamily F(string k) { return (FontFamily)Res(k); }
        public static double TextWidth(string text, double size)
        {
            var t = new TextBlock { Text = text, FontSize = size, FontFamily = F("UiFont"), FontWeight = FontWeights.SemiBold };
            t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return t.DesiredSize.Width;
        }

        public static Brush Hex(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }
        /// <summary>One of the app's own fixed colours, as the light or dark look has it.</summary>
        public static Brush Themed(string hex) { return Hex(Themes.Map(hex)); }
        public static Brush Alpha(Color c, byte a)
        {
            var b = new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B));
            b.Freeze();
            return b;
        }

        public static TextBlock T(string text, string style) { return new TextBlock { Text = text, Style = S(style) }; }
        public static TextBlock T(string text, string style, Thickness margin) { var t = T(text, style); t.Margin = margin; return t; }

        public static TextBlock Glyph(string g, double size)
        {
            return new TextBlock { Text = g, FontFamily = F("IconFont"), FontSize = size, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }

        public static Button Btn(string text, string style, Action click) { return Btn(text, style, click, null); }
        public static Button Btn(string text, string style, Action click, string glyph)
        {
            var b = new Button { Style = S(style) };
            if (glyph != null && text != null)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                var g = Glyph(glyph, 13.5);
                g.Margin = new Thickness(0, 0, 8, 0);
                sp.Children.Add(g);
                sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
                b.Content = sp;
            }
            else if (glyph != null) { b.Content = Glyph(glyph, 14); b.Padding = new Thickness(9, 7, 9, 7); }
            else b.Content = text;
            b.Click += (s, e) => click();
            return b;
        }

        public static Border Card(UIElement child) { return new Border { Style = S("Card"), Child = child }; }

        /// <summary>One setting: its name and what sets it. desc is a line under the name, for what you have to know; one that
        /// starts with "?" only shows when you point at the name (and search finds it).</summary>
        public static Border Row(string title, string desc, UIElement control)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 28, 0) };
            left.Children.Add(T(title, "H2"));
            if (!string.IsNullOrEmpty(desc) && desc[0] == '?') Hint(left, desc.Substring(1));
            else if (!string.IsNullOrEmpty(desc)) left.Children.Add(T(desc, "Dim", new Thickness(0, 3, 0, 0)));
            g.Children.Add(left);
            if (control != null)
            {
                var fe = control as FrameworkElement;
                if (fe != null) fe.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(control, 1);
                g.Children.Add(control);
            }
            var card = Card(g);
            card.Tag = "row";   // GroupRows puts neighbouring rows into one card
            return card;
        }

        static void Hint(Panel left, string text) { left.ToolTip = text; left.Tag = "hint"; left.Background = Brushes.Transparent; }
        /// <summary>Words for a Row that only show when you point at its name.</summary>
        public static Border Hint(Border row, string text) { Hint((StackPanel)((Grid)row.Child).Children[0], text); return row; }

        /// <summary>A line of a Row that's only there when it has something to say.</summary>
        public static void Say(TextBlock line, string text)
        {
            if (line.Text != text) line.Text = text;
            line.Visibility = text.Trim().Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>The description line of a Row, to update it later.</summary>
        public static TextBlock RowDesc(Border row)
        {
            var left = ((Grid)row.Child).Children[0] as StackPanel;
            return left != null && left.Children.Count > 1 ? left.Children[1] as TextBlock : null;
        }

        public static TextBlock Section(string text)
        {
            var t = T(text.ToUpperInvariant(), "Section");
            t.Tag = "section:" + text.ToLowerInvariant();
            return t;
        }

        /// <summary>Tidies a settings page: neighbouring rows become one card with thin lines between them,
        /// and everything after an "Advanced" section folds away behind a header you can click.</summary>
        public static void GroupRows(StackPanel body, bool advancedOpen, Action<bool> advancedChanged)
        {
            var kids = body.Children.Cast<UIElement>().ToList();
            body.Children.Clear();
            Panel target = body;
            StackPanel group = null;
            foreach (var k in kids)
            {
                var tb = k as TextBlock;
                if (tb != null && "section:advanced".Equals(tb.Tag))
                {
                    var host = new StackPanel { Visibility = advancedOpen ? Visibility.Visible : Visibility.Collapsed };
                    body.Children.Add(AdvancedHeader(host, advancedOpen, advancedChanged));
                    body.Children.Add(host);
                    target = host;
                    group = null;
                    continue;
                }
                var row = k as Border;
                if (row != null && "row".Equals(row.Tag))
                {
                    if (group == null)
                    {
                        group = new StackPanel();
                        var card = new Border { Style = S("Card"), Padding = new Thickness(0), Child = group };
                        target.Children.Add(card);
                    }
                    else group.Children.Add(new Border { Height = 1, Background = B("SoftLineBrush"), Margin = new Thickness(20, 0, 20, 0) });
                    row.Style = null;
                    row.Background = Brushes.Transparent;
                    row.BorderThickness = new Thickness(0);
                    row.CornerRadius = new CornerRadius(0);
                    row.Margin = new Thickness(0);
                    row.Padding = new Thickness(20, 14, 20, 14);
                    group.Children.Add(row);
                    continue;
                }
                group = null;
                // a section heading at the top of the page needs less space above it
                var prev = target.Children.Count > 0 ? target.Children[target.Children.Count - 1] as FrameworkElement : null;
                if (tb != null && tb.Tag is string && ((string)tb.Tag).StartsWith("section:") && target == body && (prev == null || "top".Equals(prev.Tag)))
                    tb.Margin = new Thickness(tb.Margin.Left, 4, tb.Margin.Right, tb.Margin.Bottom);
                target.Children.Add(k);
            }
        }

        /// <summary>Rows for a narrow column: a control that would leave its words too little room goes under them, as wide as fits.</summary>
        public static void Narrow(StackPanel body, double wide, double beside = 0.4)
        {
            foreach (var row in body.Children.OfType<Border>().Where(b => "row".Equals(b.Tag)))
            {
                var g = row.Child as Grid;
                if (g == null || g.Children.Count < 2) continue;
                var control = (FrameworkElement)g.Children[1];
                ((FrameworkElement)g.Children[0]).Margin = new Thickness(0, 0, 14, 0);
                Under(g, control, wide, beside);
            }
        }

        /// <summary>A slider on a card: its name, what it's at in a pill, and the slider under them as wide as the card.</summary>
        public static Border SliderCard(string title, string tip, StackPanel sliderBox, string tag)
        {
            var g = Slide(T(title, "H2"), sliderBox);
            return new Border { Style = S("Card"), Padding = new Thickness(16, 11, 16, 12), Child = g, Tag = tag, ToolTip = tip };
        }

        static Grid Slide(TextBlock title, StackPanel sliderBox)
        {
            var slider = (Slider)sliderBox.Children[0];
            var value = (TextBlock)sliderBox.Children[1];
            sliderBox.Children.Clear();
            var g = new Grid { IsEnabled = sliderBox.IsEnabled, Opacity = sliderBox.Opacity };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition());
            title.FontSize = 13;
            title.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(title);
            value.Width = double.NaN;
            value.FontSize = 11.5;
            value.FontWeight = FontWeights.SemiBold;
            value.Foreground = B("TextBrush");
            var pill = new Border { Background = B("ChipBrush"), CornerRadius = new CornerRadius(9), Padding = new Thickness(9, 1, 9, 2), Child = value };
            Grid.SetColumn(pill, 1);
            g.Children.Add(pill);
            slider.Width = double.NaN;
            slider.Margin = new Thickness(0, 8, 0, 0);
            Grid.SetRow(slider, 1);
            Grid.SetColumnSpan(slider, 2);
            g.Children.Add(slider);
            return g;
        }

        /// <summary>For the panel beside an overlay: a slider goes under its name with what it's at in a pill, and what a
        /// slider or a colour is for shows when you point at it.</summary>
        public static void PanelRows(StackPanel body)
        {
            foreach (var row in body.Children.OfType<Border>().Where(b => "row".Equals(b.Tag)).ToList())
            {
                var g = row.Child as Grid;
                if (g == null || g.Children.Count < 2) continue;
                var left = g.Children[0] as StackPanel;
                var box = g.Children[1] as StackPanel;
                bool slides = box != null && box.Children.Count == 2 && box.Children[0] is Slider && box.Children[1] is TextBlock;
                if (left == null || !slides && !(g.Children[1] is CheckBox) && !"colour".Equals(((FrameworkElement)g.Children[1]).Tag) && !(box != null && box.Children.Count > 0 && "colour".Equals(((FrameworkElement)box.Children[0]).Tag))) continue;
                var title = (TextBlock)left.Children[0];
                title.FontSize = 13;
                if (left.Children.Count > 1)
                {
                    row.ToolTip = ((TextBlock)left.Children[1]).Text;
                    left.Children.RemoveAt(1);
                }
                if (!slides) continue;
                left.Children.Clear();
                g.Children.Clear();
                row.Child = Slide(title, box);
            }
        }

        static void Under(Grid g, FrameworkElement control, double wide, double beside)
        {
            var caps = control as KeyCaps;
            if (caps != null) caps.Fit(wide);
            Func<double> needs = () => { control.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); return control.DesiredSize.Width; };
            double w = needs();
            if (w <= wide * beside) return;
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(control, 1);
            Grid.SetColumn(control, 0);
            Grid.SetColumnSpan(control, 2);
            control.HorizontalAlignment = HorizontalAlignment.Left;
            control.Margin = new Thickness(0, 9, 0, 0);
            var p = control as StackPanel;
            var slider = p != null && p.Children.Count > 0 ? p.Children[0] as Slider : null;
            if (slider != null) { slider.Width = 100; slider.Width = Math.Max(80, 100 + wide - needs()); return; }
            if (w <= wide) return;
            var combo = control as ComboBox ?? (p != null ? p.Children.OfType<ComboBox>().FirstOrDefault() : null);
            if (combo != null) combo.Width = Math.Max(110, combo.Width - (w - wide));
            if (p == null || caps != null || needs() - 9 <= wide) return;
            p.Orientation = Orientation.Vertical;
            for (int i = 0; i < p.Children.Count; i++)
            {
                var fe = (FrameworkElement)p.Children[i];
                fe.HorizontalAlignment = HorizontalAlignment.Left;
                fe.Margin = new Thickness(0, i > 0 ? 7 : 0, 0, 0);
            }
        }

        static FrameworkElement AdvancedHeader(UIElement host, bool open, Action<bool> changed)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var label = new TextBlock { Text = "ADVANCED", Style = S("Section"), Margin = new Thickness(0) };
            var chev = Glyph(open ? "\uE70E" : "\uE70D", 10);
            chev.Foreground = B("MutedBrush");
            chev.Margin = new Thickness(8, 1, 0, 0);
            sp.Children.Add(label);
            sp.Children.Add(chev);
            var b = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(4, 22, 0, 10), HorizontalAlignment = HorizontalAlignment.Left, Child = sp, ToolTip = "Show or hide the advanced settings" };
            b.MouseEnter += (s, e) => { label.Foreground = B("DimBrush"); chev.Foreground = B("DimBrush"); };
            b.MouseLeave += (s, e) => { label.Foreground = B("MutedBrush"); chev.Foreground = B("MutedBrush"); };
            b.MouseLeftButtonUp += (s, e) =>
            {
                bool now = host.Visibility != Visibility.Visible;
                host.Visibility = now ? Visibility.Visible : Visibility.Collapsed;
                chev.Text = now ? "\uE70E" : "\uE70D";
                changed(now);
            };
            return b;
        }

        public static CheckBox Toggle(bool value, Action<bool> set)
        {
            var c = new CheckBox { Style = S("Toggle"), IsChecked = value };
            c.Checked += (s, e) => set(true);
            c.Unchecked += (s, e) => set(false);
            return c;
        }

        public static ComboBox Combo(IList<string[]> items, string selected, Action<string> set) { return Combo(items, selected, set, 260); }
        public static ComboBox Combo(IList<string[]> items, string selected, Action<string> set, double width)
        {
            var c = new ComboBox { Style = S("Combo"), Width = width };
            int sel = 0;
            for (int i = 0; i < items.Count; i++)
            {
                c.Items.Add(new ComboBoxItem { Content = items[i][1], Tag = items[i][0] });
                if (items[i][0] == selected) sel = i;
            }
            if (items.Count > 0) c.SelectedIndex = sel;
            c.SelectionChanged += (s, e) =>
            {
                var it = c.SelectedItem as ComboBoxItem;
                if (it != null) set((string)it.Tag);
            };
            return c;
        }

        public static FrameworkElement Segmented(IList<string[]> items, string selected, Action<string> set)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            string group = Guid.NewGuid().ToString("N");
            foreach (string[] it in items)
            {
                var rb = new RadioButton { Style = S("Segment"), Content = it[1], GroupName = group, IsChecked = it[0] == selected, Tag = it[0] };
                rb.Checked += (s, e) => set((string)((RadioButton)s).Tag);
                panel.Children.Add(rb);
            }
            return new Border
            {
                Background = B("InputBrush"), BorderBrush = B("LineBrush"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9), Padding = new Thickness(1), Child = panel, HorizontalAlignment = HorizontalAlignment.Right
            };
        }

        public static FrameworkElement SliderBox(double min, double max, double value, double step, Func<double, string> fmt, Action<double> set)
        {
            return SliderBox(min, max, value, step, fmt, set, 230);
        }
        public static FrameworkElement SliderBox(double min, double max, double value, double step, Func<double, string> fmt, Action<double> set, double width)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var sl = new Slider
            {
                Style = S("Slider"), Minimum = min, Maximum = max, Value = Math.Max(min, Math.Min(max, value)), Width = width,
                TickFrequency = step, IsSnapToTickEnabled = true, SmallChange = step, LargeChange = step
            };
            var label = new TextBlock { Text = fmt(sl.Value), Style = S("Body"), Width = 74, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Foreground = B("DimBrush") };
            sl.ValueChanged += (s, e) => { label.Text = fmt(sl.Value); set(sl.Value); };
            sp.Children.Add(sl);
            sp.Children.Add(label);
            return sp;
        }

        public static TextBox Input(string value, Action<string> set, double width)
        {
            var t = new TextBox { Style = S("Input"), Text = value ?? "", Width = width };
            t.TextChanged += (s, e) => set(t.Text);
            return t;
        }

        public static Grid WithPlaceholder(TextBox box, string placeholder) { return WithPlaceholder(box, placeholder, "\uE721"); }

        /// <summary>Grey text in an empty box, with an icon before it (none when glyph is null).</summary>
        public static Grid WithPlaceholder(TextBox box, string placeholder, string glyph)
        {
            var g = new Grid();
            var ph = new TextBlock { Text = placeholder, Foreground = B("MutedBrush"), FontSize = 13, Margin = new Thickness(glyph == null ? box.Padding.Left * 2 + 3 : 36, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            if (glyph == null)
            {
                box.TextChanged += (s, e) => ph.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                g.Children.Add(box);
                g.Children.Add(ph);
                return g;
            }
            var icon = Glyph(glyph, 13);
            icon.Foreground = B("MutedBrush");
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            icon.Margin = new Thickness(13, 0, 0, 0);
            icon.IsHitTestVisible = false;
            box.Padding = new Thickness(16.5, 0, 6, 0);   // a text box counts this twice, so what you type starts where the grey words do
            box.TextChanged += (s, e) => ph.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            g.Children.Add(box);
            g.Children.Add(icon);
            g.Children.Add(ph);
            return g;
        }

        public static StackPanel HStack(params UIElement[] kids)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            for (int i = 0; i < kids.Length; i++)
            {
                var fe = kids[i] as FrameworkElement;
                if (fe != null && i > 0) fe.Margin = new Thickness(8, 0, 0, 0);
                sp.Children.Add(kids[i]);
            }
            return sp;
        }

        public static Border Chip(string text)
        {
            return new Border
            {
                Style = S("Chip"),
                Child = new TextBlock { Text = text, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = B("DimBrush"), FontFamily = F("UiFont") }
            };
        }

        /// <summary>One entry of a pop-up menu (null in the list draws a divider).</summary>
        public class MenuItem
        {
            public string Glyph, Text;
            public bool Danger;
            public Action Click;
            public MenuItem(string glyph, string text, Action click) { Glyph = glyph; Text = text; Click = click; }
            public MenuItem(string glyph, string text, Action click, bool danger) : this(glyph, text, click) { Danger = danger; }
        }

        /// <summary>A small dark pop-up menu below an element, or at the mouse pointer (right-click).</summary>
        public static Popup Menu(FrameworkElement anchor, bool atMouse, IList<MenuItem> items)
        {
            var popup = new Popup { AllowsTransparency = true, StaysOpen = false, PlacementTarget = anchor, Placement = atMouse ? PlacementMode.MousePoint : PlacementMode.Bottom, PopupAnimation = PopupAnimation.Fade };
            var sp = new StackPanel { Margin = new Thickness(5) };
            foreach (var it in items)
            {
                if (it == null) { sp.Children.Add(new Border { Height = 1, Background = B("LineBrush"), Margin = new Thickness(10, 4, 10, 4) }); continue; }
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                var g = Glyph(it.Glyph, 14);
                g.Width = 18;
                g.Margin = new Thickness(0, 0, 12, 0);
                row.Children.Add(g);
                row.Children.Add(new TextBlock { Text = it.Text, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
                var b = new Button { Style = S("GhostBtn"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 8, 18, 8) };
                b.Foreground = it.Danger ? B("DangerBrush") : B("TextBrush");
                var act = it.Click;
                b.Click += (s, e) => { popup.IsOpen = false; act(); };
                sp.Children.Add(b);
            }
            popup.LayoutTransform = Zoom.Of(anchor);
            popup.Child = new Border
            {
                Background = Themed("#1D2431"), BorderBrush = B("LineBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                MinWidth = 210, Margin = new Thickness(0, 4, 14, 14), Child = sp,
                Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Opacity = 0.5, Color = Colors.Black }
            };
            popup.IsOpen = true;
            return popup;
        }

        public static Ellipse Dot(double size)
        {
            return new Ellipse { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        }

        /// <summary>
        /// Gently pulses a "live" dot (on), or leaves it solid (off). One shared timer at 15 frames a second drives every
        /// pulsing dot, and only while its window is in front: an endless WPF animation would redraw the whole window at
        /// the monitor's refresh rate (179 times a second here), even behind a game, and keep ticking after the window closed.
        /// </summary>
        public static void Pulse(FrameworkElement e, bool on) { Pulser.Set(e, on); }

        static class Pulser
        {
            static readonly HashSet<FrameworkElement> live = new HashSet<FrameworkElement>();
            static readonly DependencyProperty WantedProperty = DependencyProperty.RegisterAttached("PulseWanted", typeof(bool), typeof(Pulser), new PropertyMetadata(false));
            static readonly DependencyProperty HookedProperty = DependencyProperty.RegisterAttached("PulseHooked", typeof(bool), typeof(Pulser), new PropertyMetadata(false));
            static readonly Stopwatch clock = Stopwatch.StartNew();
            static DispatcherTimer timer;

            public static void Set(FrameworkElement e, bool on)
            {
                if (e == null || (bool)e.GetValue(WantedProperty) == on && (bool)e.GetValue(HookedProperty)) return;
                e.SetValue(WantedProperty, on);
                if (!(bool)e.GetValue(HookedProperty))
                {
                    e.SetValue(HookedProperty, true);
                    e.Loaded += (s, a) => { if ((bool)e.GetValue(WantedProperty)) Add(e); };
                    e.Unloaded += (s, a) => { live.Remove(e); };   // the page changed or the window closed
                }
                if (!on) { live.Remove(e); e.Opacity = 1; }
                else if (e.IsLoaded) Add(e);
            }

            static void Add(FrameworkElement e)
            {
                live.Add(e);
                if (timer == null)
                {
                    timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(66) };
                    timer.Tick += Tick;
                }
                if (!timer.IsEnabled) timer.Start();
            }

            static void Tick(object sender, EventArgs args)
            {
                double v = 0.65 + 0.35 * Math.Cos(clock.Elapsed.TotalSeconds * Math.PI / 0.9);   // 1 -> 0.3 -> 1 every 1.8 s
                foreach (var e in live.ToList())
                {
                    var w = Window.GetWindow(e);
                    if (w == null || PresentationSource.FromVisual(e) == null) { live.Remove(e); continue; }
                    // behind a game, minimized or hidden: stay solid and let the window rest
                    bool front = w.IsActive && w.IsVisible && w.WindowState != WindowState.Minimized && e.IsVisible;
                    double target = front ? v : 1;
                    if (Math.Abs(e.Opacity - target) > 0.01) e.Opacity = target;
                }
                if (live.Count == 0) timer.Stop();
            }
        }

        public static ImageSource LoadImage(string path, int decodeWidth)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bi.DecodePixelWidth = decodeWidth;
                bi.UriSource = new Uri(path);
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch { return null; }
        }

        /// <summary>Loads a picture to fill a square <paramref name="side"/> pixels across, such as a profile picture:
        /// decoded so its shorter side covers the square (wide or tall pictures stay sharp once cropped), and turned
        /// upright if a phone saved it sideways.</summary>
        public static ImageSource LoadCover(string path, int side)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                int w = 0, h = 0;
                Rotation turn = Rotation.Rotate0;
                using (var fs = File.OpenRead(path))
                {
                    var frame = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                    w = frame.PixelWidth; h = frame.PixelHeight;
                    try
                    {
                        var meta = frame.Metadata as BitmapMetadata;
                        object o = meta != null && meta.ContainsQuery("System.Photo.Orientation") ? meta.GetQuery("System.Photo.Orientation") : null;
                        ushort orient = o is ushort ? (ushort)o : (ushort)1;
                        turn = orient == 3 ? Rotation.Rotate180 : orient == 6 ? Rotation.Rotate90 : orient == 8 ? Rotation.Rotate270 : Rotation.Rotate0;
                    }
                    catch { }
                }
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                if (w >= h && h > 0) bi.DecodePixelHeight = Math.Min(side, h);
                else if (w > 0) bi.DecodePixelWidth = Math.Min(side, w);
                bi.Rotation = turn;
                bi.UriSource = new Uri(path);
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch { return LoadImage(path, side); }
        }

        public static void FadeIn(FrameworkElement e)
        {
            e.Opacity = 0;
            var tt = new TranslateTransform(0, 10);
            e.RenderTransform = tt;
            e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(240)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
    }

    // ======================================================================== equal-width tile grid
    /// <summary>Lays children out in as many equal columns as fit (each at least MinItemWidth wide), so a
    /// grid of clips always fills the width. MaxRows > 0 shows only that many rows.</summary>
    class TilePanel : Panel
    {
        public double MinItemWidth = 250, Gap = 14;
        public int MaxRows = 0;
        int cols = 1;
        double colW;
        readonly List<double> rowTops = new List<double>();   // where each row starts, and where the last one ends

        /// <summary>Makes the tiles whose row shows between these heights, at most so many rows of them.
        /// Returns how many rows had something to make.</summary>
        public int Make(double from, double to, int mostRows)
        {
            int did = 0;
            for (int r = 0; r + 1 < rowTops.Count && did < mostRows; r++)
            {
                if (rowTops[r + 1] < from) continue;
                if (rowTops[r] > to) break;
                bool any = false;
                for (int i = r * cols; i < Math.Min(InternalChildren.Count, (r + 1) * cols); i++)
                {
                    var t = InternalChildren[i] as LazyTile;
                    if (t != null && t.Child == null) { t.Make(colW); any = true; }
                }
                if (any) did++;
            }
            return did;
        }

        protected override Size MeasureOverride(Size avail)
        {
            double w = double.IsInfinity(avail.Width) ? MinItemWidth * 3 + Gap * 2 : avail.Width;
            cols = Math.Max(1, (int)((w + Gap) / (MinItemWidth + Gap)));
            colW = Math.Floor((w - Gap * (cols - 1)) / cols);
            double h = 0, rowH = 0;
            int shown = MaxRows > 0 ? Math.Min(InternalChildren.Count, MaxRows * cols) : InternalChildren.Count;
            for (int i = 0; i < InternalChildren.Count; i++)
            {
                var c = InternalChildren[i];
                if (i >= shown) { c.Measure(new Size(0, 0)); continue; }
                c.Measure(new Size(colW, double.PositiveInfinity));
                rowH = Math.Max(rowH, c.DesiredSize.Height);
                if (i % cols == cols - 1 || i == shown - 1) { h += rowH + (h > 0 ? Gap : 0); rowH = 0; }
            }
            return new Size(w, h);
        }

        protected override Size ArrangeOverride(Size final)
        {
            int shown = MaxRows > 0 ? Math.Min(InternalChildren.Count, MaxRows * cols) : InternalChildren.Count;
            double y = 0;
            rowTops.Clear();
            for (int start = 0; start < shown; start += cols)
            {
                double rowH = 0;
                rowTops.Add(y);
                for (int i = start; i < Math.Min(shown, start + cols); i++) rowH = Math.Max(rowH, InternalChildren[i].DesiredSize.Height);
                for (int i = start; i < Math.Min(shown, start + cols); i++)
                    InternalChildren[i].Arrange(new Rect((i - start) * (colW + Gap), y, colW, rowH));
                y += rowH + Gap;
            }
            rowTops.Add(y);
            for (int i = shown; i < InternalChildren.Count; i++) InternalChildren[i].Arrange(new Rect(0, 0, 0, 0));
            return final;
        }
    }

    /// <summary>A clip's place in the grid. The clip's card is only made once it's about to be seen: hundreds of them at
    /// once froze the window for a second. Until then this takes up exactly the room the card will.</summary>
    class LazyTile : Decorator
    {
        /// <summary>How much of a card is under its picture (from a real one).</summary>
        public static double Below = 55;
        readonly Func<double, FrameworkElement> make;
        public LazyTile(Func<double, FrameworkElement> make) { this.make = make; }

        public void Make(double width) { if (Child == null) Child = make(width); }

        /// <summary>The height of a card's 16:9 picture.</summary>
        public static double PictureHeight(double cardWidth) { return Math.Round((cardWidth - 2) * 9 / 16); }

        protected override Size MeasureOverride(Size avail)
        {
            return Child != null ? base.MeasureOverride(avail) : new Size(avail.Width, PictureHeight(avail.Width) + 2 + Below);
        }
    }

    // ======================================================================== hotkey picker
    class HotkeyBox : Border
    {
        readonly Core core;
        readonly Action<string> set;
        readonly TextBlock text;
        string value;
        bool listening;

        public HotkeyBox(Core core, string value, Action<string> set)
        {
            this.core = core; this.value = value ?? ""; this.set = set;
            Width = 210; Height = 34; CornerRadius = new CornerRadius(8);
            Background = UI.B("InputBrush"); BorderBrush = UI.B("LineBrush"); BorderThickness = new Thickness(1);
            Focusable = true; Cursor = Cursors.Hand; FocusVisualStyle = null;
            text = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Child = text;
            ToolTip = "Click, then press the keys. Backspace clears.";
            MouseLeftButtonDown += (s, e) => { Keyboard.Focus(this); e.Handled = true; };
            GotKeyboardFocus += (s, e) => { listening = true; core.SuspendHotkeys(true); Refresh(); };
            LostKeyboardFocus += (s, e) => { listening = false; core.SuspendHotkeys(false); Refresh(); };
            PreviewKeyDown += OnKey;
            MouseEnter += (s, e) => { if (!listening) BorderBrush = UI.Themed("#3C3F50"); };
            MouseLeave += (s, e) => { if (!listening) BorderBrush = UI.B("LineBrush"); };
            Refresh();
        }

        void Refresh()
        {
            if (listening)
            {
                text.Text = "Press a shortcut…";
                text.Foreground = UI.B("AccentBrush");
                SetResourceReference(BorderBrushProperty, "AccentBrush");
            }
            else
            {
                text.Text = Hotkey.Pretty(value);
                text.Foreground = value.Length == 0 ? UI.B("MutedBrush") : UI.B("TextBrush");
                BorderBrush = UI.B("LineBrush");
            }
        }

        void Done()
        {
            Keyboard.ClearFocus();
            var scope = FocusManager.GetFocusScope(this);
            FocusManager.SetFocusedElement(scope, null);
            listening = false;
            Refresh();
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            e.Handled = true;
            Key k = e.Key == Key.System ? e.SystemKey : e.Key;
            if (k == Key.Escape) { Done(); return; }
            if (k == Key.Back || k == Key.Delete) { value = ""; set(""); Done(); return; }
            if (k == Key.LeftCtrl || k == Key.RightCtrl || k == Key.LeftAlt || k == Key.RightAlt || k == Key.LeftShift || k == Key.RightShift || k == Key.LWin || k == Key.RWin)
            {
                var m0 = Keyboard.Modifiers;
                text.Text = (m0.HasFlag(ModifierKeys.Control) ? "Ctrl + " : "") + (m0.HasFlag(ModifierKeys.Alt) ? "Alt + " : "") + (m0.HasFlag(ModifierKeys.Shift) ? "Shift + " : "") + "…";
                return;
            }
            var m = Keyboard.Modifiers;
            int vk = KeyInterop.VirtualKeyFromKey(k);
            if (vk == 0) return;
            value = Hotkey.Format(m.HasFlag(ModifierKeys.Control), m.HasFlag(ModifierKeys.Alt), m.HasFlag(ModifierKeys.Shift), m.HasFlag(ModifierKeys.Windows), (System.Windows.Forms.Keys)vk);
            set(value);
            Done();
        }
    }

    // ======================================================================== live audio meter
    /// <summary>LED-style level meter: -60 dB on the left, 0 dB on the right, with a peak-hold marker.</summary>
    class LevelMeter : FrameworkElement
    {
        double level, hold;
        DateTime holdTime;
        bool muted, inactive = true;
        static Brush live, gray, track, gap, holdBrush;
        static bool madeLight;
        public float LastAmp;

        public LevelMeter()
        {
            Height = 10; SnapsToDevicePixels = true;
            if (live == null || madeLight != Themes.Light)
            {
                madeLight = Themes.Light;
                var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
                Color green = Color.FromRgb(0x2E, 0xD5, 0x73), yellow = Color.FromRgb(0xF5, 0xC2, 0x3D), red = Color.FromRgb(0xFF, 0x4D, 0x61);
                g.GradientStops.Add(new GradientStop(green, 0));
                g.GradientStops.Add(new GradientStop(green, 0.62));     // -23 dB
                g.GradientStops.Add(new GradientStop(yellow, 0.72));    // -17 dB
                g.GradientStops.Add(new GradientStop(yellow, 0.84));    // -10 dB
                g.GradientStops.Add(new GradientStop(red, 0.9));        //  -6 dB
                g.Freeze(); live = g;
                gray = UI.Themed("#4A4D5C"); track = UI.Themed("#12FFFFFF"); gap = UI.B("CardSolidBrush"); holdBrush = UI.Themed("#E6FFFFFF");
            }
        }

        public bool Muted { get { return muted; } set { if (muted != value) { muted = value; InvalidateVisual(); } } }

        static double Pos(float amp)
        {
            if (amp <= 0.001f) return 0;
            double db = 20 * Math.Log10(amp);
            return Math.Max(0, Math.Min(1, (db + 60) / 60));
        }

        public static string DbText(float amp)
        {
            if (amp < 0) return "";
            if (amp <= 0.001f) return "-inf";
            return Math.Round(20 * Math.Log10(amp)).ToString("0", CultureInfo.InvariantCulture) + " dB";
        }

        /// <summary>Feed the newest peak (linear 0..1, or negative when the source isn't running).</summary>
        public void Push(float amp)
        {
            LastAmp = amp;
            bool wasInactive = inactive;
            inactive = amp < 0;
            double p = inactive ? 0 : Pos(amp);
            level = p > level ? p : Math.Max(p, level - 0.022);
            DateTime now = DateTime.UtcNow;
            if (p >= hold) { hold = p; holdTime = now; }
            else if ((now - holdTime).TotalMilliseconds > 1400) hold = Math.Max(level, hold - 0.012);
            if (level > 0.0005 || hold > 0.0005 || wasInactive != inactive) InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            double r = h / 2;
            dc.DrawRoundedRectangle(track, null, new Rect(0, 0, w, h), r, r);
            if (!inactive && level > 0)
            {
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, w * level, h)));
                dc.DrawRoundedRectangle(muted ? gray : live, null, new Rect(0, 0, w, h), r, r);
                dc.Pop();
            }
            // LED cells: thin gaps every 1.5 dB
            int cells = h < 6 ? 0 : 40;
            for (int i = 1; i < cells; i++)
            {
                double x = Math.Round(w * i / cells);
                dc.DrawRectangle(gap, null, new Rect(x - 0.75, 0, 1.5, h));
            }
            if (!inactive && hold > 0.01)
            {
                double x = Math.Min(w - 2, w * hold);
                dc.DrawRectangle(muted ? gray : holdBrush, null, new Rect(x - 1, 0, 2, h));
            }
        }
    }

    // ======================================================================== main window
    partial class MainWindow : Window
    {
        readonly Core core;
        readonly ContentControl host = new ContentControl { Focusable = false };
        readonly Dictionary<string, RadioButton> navs = new Dictionary<string, RadioButton>();
        readonly Grid overlay = new Grid { Visibility = Visibility.Collapsed };
        readonly DispatcherTimer timer, fastTimer;
        Button maxBtn;
        Button gearBtn;
        Action pageTick, meterTick;
        public string Current = "";
        string lastSettings = "capture";
        static bool advancedOpen;

        // the settings pages share one sidebar entry and switch with tabs along the top
        static readonly string[][] SettingsTabs =
        {
            new[] { "capture", "Capture" }, new[] { "audio", "Audio" }, new[] { "hotkeys", "Replay & hotkeys" },
            new[] { "general", "General" }, new[] { "games", "Games" }, new[] { "about", "About" },
        };
        static bool IsSettings(string key) { return SettingsTabs.Any(t => t[0] == key); }

        public MainWindow(Core core) : this(core, false) { }

        public MainWindow(Core core, bool tweaks)
        {
            this.core = core;
            this.tweaks = tweaks;
            Title = tweaks ? "Sovereign Enhancements" : "Sovereign";
            if (tweaks) { Width = 980; Height = 700; MinWidth = 860; MinHeight = 560; }
            else { Width = 1160; Height = 780; MinWidth = 960; MinHeight = 640; }
            Background = UI.B("BgBrush");
            Foreground = UI.B("TextBrush");
            FontFamily = UI.F("UiFont");
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            UseLayoutRounding = true;
            Icon = Icons.Wpf(64);
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = BarHeight, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false
            });
            SourceInitialized += (s, e) => Native.DarkTitleBar(new WindowInteropHelper(this).Handle);
            Content = BuildShell();
            SetScale(false);
            StateChanged += (s, e) =>
            {
                ((FrameworkElement)Content).Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
                maxBtn.Content = UI.Glyph(WindowState == WindowState.Maximized ? "\uE923" : "\uE922", 10);
            };
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape && overlay.Visibility == Visibility.Visible) { CloseOverlay(); e.Handled = true; }
                else if (Playing != null && overlay.Visibility != Visibility.Visible && !(Keyboard.FocusedElement is TextBox) && PlayerKey(e.Key)) e.Handled = true;
                else if (Playing != null) { if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && overlay.Visibility != Visibility.Visible) { FillWindow(false); searchBox.Focus(); searchBox.SelectAll(); e.Handled = true; } }
                else if (overlay.Visibility != Visibility.Visible && !(Keyboard.FocusedElement is TextBox) && pageKey != null && pageKey(e.Key)) e.Handled = true;
                else if (e.Key == Key.F2 && overlay.Visibility != Visibility.Visible && hoverClip != null && !(Keyboard.FocusedElement is TextBox)) { RenameDialog(hoverClip, p => Reload()); e.Handled = true; }
                else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && searchBox != null) { searchBox.Focus(); searchBox.SelectAll(); e.Handled = true; }   // Ctrl+F: search
            };
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (s, e) => Tick();
            timer.Start();
            fastTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
            fastTimer.Tick += (s, e) =>
            {
                if (meterTick == null || WindowState == WindowState.Minimized || !IsVisible) return;
                try { meterTick(); } catch (Exception ex) { meterTick = null; Log.Write("meters: " + ex.Message); }
            };
            Closed += (s, e) => { timer.Stop(); fastTimer.Stop(); DropPicker(); ClosePlayer(); };
            Navigate(tweaks ? TweakPages[0][0] : CaptureTab);
            if (tweaks) { Deactivated += (s, e) => left = Outside(); Activated += (s, e) => BackHere(); }
            Tick();
        }

        // ------------------------------------------------------------ the menu (the window's frame is in ShellBar.cs)
        void AddNav(Panel p, string key, string glyph, string label)
        {
            var rb = new RadioButton { Style = UI.S("Nav"), Content = label, Tag = glyph, GroupName = "nav" };
            rb.Checked += (s, e) => Show(key == "settings" ? lastSettings : key == LibraryTab ? lastClipping : key);
            rb.Click += (s, e) => ClosePlayer();   // a clip over this page: back to the page
            if (key == "overlays") rb.Click += (s, e) => { if (OverlayView != "cards") OpenKind("cards"); };   // from one of its pages, back to all of them
            navs[key] = rb;
            p.Children.Add(rb);
        }

        public void Navigate(string key)
        {
            if (tweaks) { if (!navs.ContainsKey(key)) key = TweakPages[0][0]; if (navs[key].IsChecked == true) Show(key); else navs[key].IsChecked = true; return; }
            ClosePlayer();
            if (key == "settings") key = lastSettings;
            if (IsSettings(key)) lastSettings = key;
            else if (IsClipping(key)) lastClipping = key;
            else if (!navs.ContainsKey(key)) key = "home";
            string nav = IsSettings(key) ? "settings" : IsClipping(key) ? LibraryTab : key;
            if (navs[nav].IsChecked == true) Show(key);
            else navs[nav].IsChecked = true;
        }

        /// <summary>The tab strip along the top of the settings pages.</summary>
        FrameworkElement TabStrip(string[][] tabs)
        {
            var g = new Grid { Margin = new Thickness(0, 16, 0, 0) };
            g.Children.Add(new Border { Height = 1, Background = UI.B("SoftLineBrush"), VerticalAlignment = VerticalAlignment.Bottom });
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var tab in tabs)
            {
                string key = tab[0];
                bool on = key == Current;
                var text = new TextBlock { Text = tab[1], FontSize = 13.5, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, Foreground = UI.B(on ? "TextBrush" : "DimBrush") };
                var bar = new Border { Height = 2, CornerRadius = new CornerRadius(1), Margin = new Thickness(0, 9, 0, 0), Background = on ? UI.B("AccentBrush") : Brushes.Transparent };
                var col = new StackPanel();
                col.Children.Add(text);
                col.Children.Add(bar);
                var b = new Border { Background = Brushes.Transparent, Margin = new Thickness(0, 0, 24, 0), Child = col, Cursor = on ? null : Cursors.Hand };
                if (!on)
                {
                    b.MouseEnter += (s, e) => text.Foreground = UI.B("TextBrush");
                    b.MouseLeave += (s, e) => text.Foreground = UI.B("DimBrush");
                    b.MouseLeftButtonUp += (s, e) => Navigate(key);
                }
                sp.Children.Add(b);
            }
            g.Children.Add(sp);
            return g;
        }

        /// <summary>The page again, for something that changed. The clips stay searched, sorted and scrolled as they were.</summary>
        public void Reload()
        {
            if (Current.Length == 0) return;
            double at = Current == LibraryTab && clipsScroll != null ? clipsScroll.VerticalOffset : 0;
            clipsAgain = true;
            try { Show(Current); } finally { clipsAgain = false; }
            var sv = clipsScroll;
            if (Current == LibraryTab && at > 0 && sv != null) sv.Loaded += (s, e) => sv.ScrollToVerticalOffset(at);
        }

        void Show(string key)
        {
            if (key != Current) ClosePlayer();
            Current = key;
            if (topPage != null) topPage.Text = PageWord(key);
            ShowClips(clipCount);
            if (IsClipping(key)) CountClips();
            PlayList = null;
            if (gearBtn != null) { if (IsSettings(key)) gearBtn.SetResourceReference(ForegroundProperty, "AccentBrush"); else gearBtn.ClearValue(ForegroundProperty); }
            pageTick = null; pageKey = null; hoverClip = null;
            sourceSelected = null; overlaysRefresh = null; artChanged = null; placeChanged = null;
            Stage = null; Cards.Clear(); putBackShown = null;

            if (key != "overlays") { DropPicker(); OverlayView = "cards"; }   // Overlays opens on all of them again
            meterTick = null;
            FrameworkElement page;
            try { page = BuildPage(key); }
            catch (Exception ex)
            {
                Log.Write("Page " + key + " failed: " + ex);
                StackPanel body;
                page = Page("Something went wrong", ex.Message, out body, true);
            }
            var sv = page as ScrollViewer;
            if (sv != null && sv.Content is StackPanel)
                UI.GroupRows((StackPanel)sv.Content, advancedOpen, open => advancedOpen = open);
            if (IsClipping(key)) PutInPanel(key, page); else host.Content = page;
            if (tweaks) { if (key != "micsets") Sets = null; RoomFor(Sets != null); }
            UI.FadeIn(page);
            if (meterTick != null) fastTimer.Start(); else fastTimer.Stop();
        }

        /// <summary>A page, made fresh (search also makes them, off-screen, to read their settings).</summary>
        FrameworkElement BuildPage(string key)
        {
            FrameworkElement page;
            {
                switch (key)
                {
                    case LibraryTab: page = ClipsPage(); break;
                    case CaptureTab: page = CaptureTabPage(); break;
                    case ClipSetTab: page = ClipSettingsPage(); break;
                    case "overlays": page = OverlaysPage(); break;
                    case "crosshair": page = CrosshairPage(); break;
                    case "music": page = MusicPage(); break;
                    case "mouse": page = MousePage(); break;
                    case "keys": page = KeyboardPage(); break;
                    case "macros": page = MacrosPage(); break;
                    case "micsets": page = MicSetsPage(); break;
                    case "utilities": page = UtilitiesPage(); break;
                    case "configs": page = ConfigsPage(); break;
                    case "capture": page = CapturePage(); break;
                    case "audio": page = AudioPage(); break;
                    case "hotkeys": page = HotkeysPage(); break;
                    case "general": page = GeneralPage(); break;
                    case "games": page = GamesPage(); break;
                    case "about": page = AboutPage(); break;
                    default: page = HomePage(); break;
                }
            }
            return page;
        }

        void Tick()
        {
            if (!tweaks) { BarTick(); PanelTick(); }
            if (pageTick != null) { try { pageTick(); } catch (Exception ex) { Log.Write("tick: " + ex.Message); } }
        }

        public static string LengthText(double sec)
        {
            int s = (int)Math.Round(sec);
            if (s < 60) return s + " sec";
            if (s % 60 == 0) return (s / 60) + " min";
            return (s / 60) + " min " + (s % 60) + " sec";
        }

        /// <summary>An empty page. The menu and the bar on top already say which one it is, so it has no heading of its own unless
        /// it's asked for; what it's about is only for search.</summary>
        ScrollViewer Page(string title, string about, out StackPanel body, bool heading = false)
        {
            body = new StackPanel { Margin = new Thickness(PageLeft, 8, PageLeft, 40), MaxWidth = 980, Tag = about ?? "" };
            bool settings = IsSettings(Current);
            if (settings) { body.Children.Add(TabStrip(SettingsTabs)); body.Children.Add(new Border { Height = 14, Tag = "top" }); }
            if (heading)
            {
                body.Children.Add(UI.T(title, "H1"));
                if (about != null) body.Children.Add(UI.T(about, "Dim", new Thickness(0, 3, 0, 0)));
                body.Children.Add(new Border { Height = 14, Tag = "top" });
            }
            return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body, Focusable = false };
        }

        void Changed() { core.Changed(); }

        // ------------------------------------------------------------ overlay dialog
        public void Confirm(string title, string message, string yesText, bool danger, Action yes)
        {
            overlay.Children.Clear();
            overlay.Background = UI.Hex("#A6000000");
            var card = new Border
            {
                Width = 440, Background = UI.Themed("#1A202C"), CornerRadius = new CornerRadius(14), Padding = new Thickness(26, 24, 26, 22),
                BorderBrush = UI.B("LineBrush"), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 8, Opacity = 0.6, Color = Colors.Black }
            };
            var sp = new StackPanel();
            var t = UI.T(title, "H2");
            t.FontSize = 18;
            sp.Children.Add(t);
            sp.Children.Add(UI.T(message, "Dim", new Thickness(0, 8, 0, 22)));
            var cancel = UI.Btn("Cancel", "Btn", CloseOverlay);
            var ok = UI.Btn(yesText, danger ? "DangerBtn" : "PrimaryBtn", () => { CloseOverlay(); yes(); });
            sp.Children.Add(UI.HStack(cancel, ok));
            card.Child = sp;
            card.MouseLeftButtonDown += (s, e) => e.Handled = true;
            overlay.MouseLeftButtonDown -= OverlayBackdropClick;   // once only: CloseOverlay takes it off again
            overlay.MouseLeftButtonDown += OverlayBackdropClick;
            // keys go to the question now, not to what's behind it
            card.Focusable = true; card.FocusVisualStyle = null;
            if (focusBefore == null) focusBefore = Keyboard.FocusedElement as UIElement;
            overlay.Children.Add(card);
            overlay.Visibility = Visibility.Visible;
            card.Focus();
            UI.FadeIn(card);
        }
        UIElement focusBefore;                            // what had the keyboard before a question came up

        /// <summary>A dialog with one text box. ok returns an error to show, or null to close.</summary>
        public void Prompt(string title, string message, string value, string okText, Func<string, string> ok)
        {
            overlay.Children.Clear();
            overlay.Background = UI.Hex("#A6000000");
            var card = new Border
            {
                Width = 460, Background = UI.Themed("#1A202C"), CornerRadius = new CornerRadius(14), Padding = new Thickness(26, 24, 26, 22),
                BorderBrush = UI.B("LineBrush"), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 8, Opacity = 0.6, Color = Colors.Black }
            };
            var sp = new StackPanel();
            var t = UI.T(title, "H2");
            t.FontSize = 18;
            sp.Children.Add(t);
            if (message != null) sp.Children.Add(UI.T(message, "Dim", new Thickness(0, 8, 0, 0)));
            var box = new TextBox { Style = UI.S("Input"), Text = value, Margin = new Thickness(0, 16, 0, 0) };
            sp.Children.Add(box);
            var err = UI.T("", "Dim", new Thickness(0, 8, 0, 0));
            err.Foreground = UI.B("DangerBrush");
            err.Visibility = Visibility.Collapsed;
            sp.Children.Add(err);
            Action submit = () =>
            {
                string e2 = ok(box.Text);
                if (e2 == null) { CloseOverlay(); return; }
                err.Text = e2;
                err.Visibility = Visibility.Visible;
            };
            box.KeyDown += (s, e) => { if (e.Key == Key.Enter) { submit(); e.Handled = true; } };
            var cancel = UI.Btn("Cancel", "Btn", CloseOverlay);
            var okBtn = UI.Btn(okText, "PrimaryBtn", submit);
            var buttons = UI.HStack(cancel, okBtn);
            buttons.Margin = new Thickness(0, 20, 0, 0);
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            sp.Children.Add(buttons);
            card.Child = sp;
            card.MouseLeftButtonDown += (s, e) => e.Handled = true;
            overlay.MouseLeftButtonDown -= OverlayBackdropClick;   // once only: CloseOverlay takes it off again
            overlay.MouseLeftButtonDown += OverlayBackdropClick;
            overlay.Children.Add(card);
            overlay.Visibility = Visibility.Visible;
            UI.FadeIn(card);
            box.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
        }

        /// <summary>Asks for a new name and renames the clip. done gets the new path.</summary>
        internal void RenameDialog(ClipItem c, Action<string> done)
        {
            Prompt("Rename clip", "The file keeps its folder and its " + Path.GetExtension(c.Path).TrimStart('.').ToUpperInvariant() + " format.", c.Name, "Rename", name =>
            {
                string err;
                string p = core.RenameClip(c.Path, name, out err);
                if (p == null) return err;
                if (done != null) Dispatcher.BeginInvoke(new Action(() => done(p)));
                return null;
            });
        }

        internal void CloseOverlay()
        {
            var oc = overlayClosing;
            overlayClosing = null;
            if (oc != null) try { oc(); } catch { }
            overlay.MouseLeftButtonDown -= OverlayBackdropClick;
            overlay.Visibility = Visibility.Collapsed;
            overlay.Children.Clear();
            var f = focusBefore;
            focusBefore = null;
            if (f != null && f.IsVisible) f.Focus();
        }

        // ------------------------------------------------------------ HOME
        FrameworkElement HomePage()
        {
            StackPanel body;
            var S = core.S;
            var page = Page("Welcome back, " + S.ProfileName, null, out body, S.ProfileName.Length > 0);
            Color accent = Themes.Accent;

            // hero card: replay status, the switch, live numbers and the preview
            var hero = new Border
            {
                CornerRadius = new CornerRadius(16), Padding = new Thickness(26, 22, 22, 22), Margin = new Thickness(0, 0, 0, 12),
                BorderThickness = new Thickness(1), BorderBrush = UI.Alpha(accent, 0x40),
                Background = new LinearGradientBrush(Color.FromArgb(0x30, accent.R, accent.G, accent.B), Color.FromArgb(0x06, accent.R, accent.G, accent.B), new Point(0, 0), new Point(1, 1))
            };
            var hg = new Grid();
            hg.ColumnDefinitions.Add(new ColumnDefinition());
            hg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel();
            var titleRow = new DockPanel { LastChildFill = false };
            var dot = UI.Dot(12);
            dot.Margin = new Thickness(0, 2, 12, 0);
            var heroTitle = new TextBlock { FontSize = 23, FontWeight = FontWeights.SemiBold, FontFamily = UI.F("DisplayFont"), Foreground = UI.B("TextBrush") };
            titleRow.Children.Add(dot);
            titleRow.Children.Add(heroTitle);
            left.Children.Add(titleRow);
            var heroSub = UI.T("", "Dim", new Thickness(24, 6, 0, 0));
            heroSub.FontSize = 13.5;
            left.Children.Add(heroSub);
            var barBg = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = UI.Themed("#1FFFFFFF"), Margin = new Thickness(24, 18, 0, 0), Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
            var barFill = new Border { Height = 6, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            barFill.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            barBg.Child = barFill;
            left.Children.Add(barBg);
            var barLabel = UI.T("", "Dim", new Thickness(24, 7, 0, 0));
            barLabel.FontSize = 11.5;
            left.Children.Add(barLabel);
            // live numbers and where the next clip goes, in one quiet block at the bottom
            var facts = new StackPanel { Margin = new Thickness(24, 22, 0, 0) };
            var factGame = new TextBlock { FontSize = 12.5, Foreground = UI.B("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis };
            var factStats = new TextBlock { FontSize = 12, Foreground = UI.B("DimBrush"), Margin = new Thickness(0, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            facts.Children.Add(factGame);
            facts.Children.Add(factStats);
            // status at the top, the live numbers at the bottom, level with the preview
            var leftCol = new DockPanel { LastChildFill = false };
            DockPanel.SetDock(left, Dock.Top);
            DockPanel.SetDock(facts, Dock.Bottom);
            facts.Margin = new Thickness(24, 16, 0, 2);
            leftCol.Children.Add(left);
            leftCol.Children.Add(facts);
            hg.Children.Add(leftCol);
            var bigToggle = UI.Toggle(S.ReplayEnabled, v => { if (v != S.ReplayEnabled) core.SetReplay(v); });   // it also follows the bar, the tray and the hotkey: nothing to do then
            bigToggle.LayoutTransform = new ScaleTransform(1.2, 1.2);
            bigToggle.ToolTip = "Turn instant replay on or off";
            bigToggle.Margin = new Thickness(16, 0, 0, 0);
            DockPanel.SetDock(bigToggle, Dock.Right);
            titleRow.Children.Add(bigToggle);
            Action previewTick;
            var preview = PreviewFrame(336, false, out previewTick);
            preview.Margin = new Thickness(28, 0, 0, 0);
            preview.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(preview, 1);
            hg.Children.Add(preview);
            hero.Child = hg;
            body.Children.Add(hero);

            // action tiles
            var tiles = new UniformGrid { Columns = 3, Margin = new Thickness(-6, 0, -6, 4) };
            TextBlock t1, g1, t2, g2, t3, g3;
            Border b1, b2, b3;
            tiles.Children.Add(Tile("\uE81C", "Save clip", S.HotkeySaveReplay, true, core.SaveReplay, out t1, out g1, out b1));
            tiles.Children.Add(Tile("\uE7C8", "Start recording", S.HotkeyRecord, false, core.ToggleRecording, out t2, out g2, out b2));
            tiles.Children.Add(Tile("\uE722", "Screenshot", S.HotkeyScreenshot, false, core.Screenshot, out t3, out g3, out b3));
            body.Children.Add(tiles);


            // recent clips: one row, as many as fit
            var head = new Grid { Margin = new Thickness(2, 26, 0, 12) };
            head.Children.Add(UI.T("Recent clips", "H2"));
            var all = UI.Btn("See all", "GhostBtn", () => Navigate("clips"), "\uE76C");
            all.HorizontalAlignment = HorizontalAlignment.Right;
            all.Padding = new Thickness(10, 4, 10, 4);
            head.Children.Add(all);
            body.Children.Add(head);
            var items = core.Lib.Scan().Take(6).ToList();
            if (items.Count == 0)
            {
                var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 22) };
                var ei = UI.Glyph("\uE8B2", 30);
                ei.Foreground = UI.B("MutedBrush");
                empty.Children.Add(ei);
                var et = UI.T("No clips yet", "H2", new Thickness(0, 12, 0, 4));
                et.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Children.Add(et);
                var ed = UI.T("Press " + Hotkey.Pretty(S.HotkeySaveReplay) + " in a game", "Dim");
                ed.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Children.Add(ed);
                body.Children.Add(UI.Card(empty));
            }
            else
            {
                var grid = new TilePanel { MinItemWidth = 230, MaxRows = 1 };
                foreach (var it in items) grid.Children.Add(ClipCard(it, 0));
                PlayList = items;
                body.Children.Add(grid);
            }

            pageTick = () =>
            {
                var e = core.Engine;
                string spec = CaptureSpec();
                if (e.IsRunning)
                {
                    UI.Pulse(dot, true);
                    dot.Fill = UI.B("SuccessBrush");
                    heroTitle.Text = "Instant replay is on";
                    heroSub.Text = LengthText(S.ReplaySeconds) + "  ·  " + spec;
                    double buf = e.BufferedSeconds;
                    barFill.Width = 300 * Math.Min(1, buf / Math.Max(1, S.ReplaySeconds));
                    barLabel.Text = buf >= S.ReplaySeconds - 1 ? "Ready to clip" : (int)buf + " / " + S.ReplaySeconds + " sec";
                }
                else if (e.Wanted)
                {
                    UI.Pulse(dot, false);
                    dot.Fill = UI.B("WarnBrush");
                    heroTitle.Text = "Starting instant replay…";
                    heroSub.Text = e.LastError;
                    barFill.Width = 0; barLabel.Text = "";
                }
                else if (core.WaitingForGame)
                {
                    UI.Pulse(dot, false);
                    dot.Fill = UI.B("AccentBrush");
                    heroTitle.Text = "Waiting for a game";
                    heroSub.Text = "";
                    barFill.Width = 0; barLabel.Text = "";
                }
                else
                {
                    UI.Pulse(dot, false);
                    dot.Fill = UI.B("MutedBrush");
                    heroTitle.Text = "Instant replay is off";
                    heroSub.Text = e.LastError;
                    barFill.Width = 0; barLabel.Text = "";
                }
                barBg.Visibility = e.IsRunning ? Visibility.Visible : Visibility.Collapsed;
                barLabel.Visibility = barBg.Visibility;
                if (bigToggle.IsChecked != S.ReplayEnabled) bigToggle.IsChecked = S.ReplayEnabled;

                if (e.Recording)
                {
                    t2.Text = "Stop recording  " + Fmt.Duration((DateTime.UtcNow - e.RecordStartUtc).TotalSeconds);
                    g2.Text = "\uE71A"; g2.Foreground = Brushes.White;
                    b2.Background = UI.B("DangerBrush");
                }
                else
                {
                    t2.Text = "Start recording";
                    g2.Text = "\uE7C8"; g2.Foreground = UI.B("TextBrush");
                    b2.Background = UI.Themed("#1FFFFFFF");
                }
                string folder;
                factGame.Text = "Next clip goes to  " + NextClipFolder(out folder);
                factGame.ToolTip = folder;
                factStats.Text = LiveNumbers();
            };
            var homeTick = pageTick;
            pageTick = () => { homeTick(); previewTick(); };
            pageTick();
            return page;
        }

        /// <summary>What Sovereign records at: "1080p60  ·  NVENC" (the encoder once replay or recording has started).</summary>
        string CaptureSpec()
        {
            var S = core.S;
            var e = core.Engine;
            var d = e.Display ?? Displays.Resolve(S.Display);
            int h = S.Height > 0 && S.Height < d.Height ? S.Height : d.Height;
            return h + "p" + (e.IsRunning ? e.TargetFps : e.WantedFps) + (e.IsRunning ? "  ·  " + e.PipelineLabel.Replace(" · zero-copy", "") : "");
        }

        /// <summary>FPS, CPU and the buffer's size (Home and the Overlays status bar).</summary>
        string LiveNumbers()
        {
            var e = core.Engine;
            var parts = new List<string>();
            if (e.IsRunning && (DateTime.UtcNow - e.StartedUtc).TotalSeconds > 4 && e.Fps > 0) parts.Add(e.Fps.ToString("0", CultureInfo.InvariantCulture) + " FPS");
            parts.Add("CPU " + e.CpuPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%");
            if (e.IsRunning)
            {

                parts.Add("buffer " + Fmt.Size(Interlocked.Read(ref e.BufferBytes)));
            }
            return string.Join("  ·  ", parts);
        }

        /// <summary>The folder the next clip is saved in: its name, and its full path.</summary>
        string NextClipFolder(out string path)
        {
            var S = core.S;
            var cur = core.Games.Current;
            string game = cur != null ? cur.Name : S.DesktopFolderName;
            path = S.OrganizeByGame ? Path.Combine(S.ClipsFolder, game) : S.ClipsFolder;
            return S.OrganizeByGame ? game : Path.GetFileName(S.ClipsFolder.TrimEnd('\\'));
        }

        FrameworkElement MixerCard(List<Action> fast, List<Action> slow)
        {
            var sp = new StackPanel();
            sp.Children.Add(MixerRow(true, fast, slow));
            sp.Children.Add(new Border { Height = 1, Background = UI.B("SoftLineBrush"), Margin = new Thickness(0, 12, 0, 12) });
            sp.Children.Add(MixerRow(false, fast, slow));
            var card = UI.Card(sp);
            card.Margin = new Thickness(0, 6, 0, 8);
            return card;
        }

        FrameworkElement MixerRow(bool desktop, List<Action> fast, List<Action> slow)
        {
            var S = core.S;
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(9), Background = UI.Themed("#14FFFFFF"), Margin = new Thickness(0, 0, 12, 0) };
            var ig = UI.Glyph(desktop ? "\uE767" : "\uE720", 15);
            ig.Foreground = UI.B("DimBrush");
            icon.Child = ig;
            g.Children.Add(icon);

            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            Grid.SetColumn(names, 1);
            names.Children.Add(new TextBlock { Text = desktop ? "Game & desktop" : "Microphone", FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush") });
            var dev = UI.T("", "Dim");
            dev.FontSize = 11.5;
            dev.TextTrimming = TextTrimming.CharacterEllipsis;
            dev.TextWrapping = TextWrapping.NoWrap;
            names.Children.Add(dev);
            g.Children.Add(names);

            var meter = new LevelMeter { VerticalAlignment = VerticalAlignment.Center, MinWidth = 120 };
            Grid.SetColumn(meter, 2);
            g.Children.Add(meter);

            var db = UI.T("", "Dim");
            db.FontSize = 11.5;
            db.TextAlignment = TextAlignment.Right;
            db.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(db, 3);
            g.Children.Add(db);

            var vol = UI.SliderBox(0, 200, desktop ? S.DesktopVolume : S.MicVolume, 5, v => v + " %", v =>
            {
                if (desktop) S.DesktopVolume = (int)v; else S.MicVolume = (int)v;
                Changed();
            }, 120);
            vol.Margin = new Thickness(18, 0, 6, 0);
            vol.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(vol, 4);
            g.Children.Add(vol);

            var muteGlyph = UI.Glyph("", 15);
            var mute = new Button { Style = UI.S("GhostBtn"), Content = muteGlyph, Padding = new Thickness(9, 7, 9, 7), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(mute, 5);
            g.Children.Add(mute);
            Action refresh = () =>
            {
                bool m = desktop ? S.DesktopMuted : S.MicMuted;
                muteGlyph.Text = m ? "\uE74F" : "\uE767";
                muteGlyph.Foreground = m ? UI.B("DangerBrush") : UI.B("DimBrush");
                mute.ToolTip = m ? "Unmute" : "Mute (the track stays in the file, just silent)";
                meter.Muted = m;
            };
            mute.Click += (s, e) =>
            {
                if (desktop) S.DesktopMuted = !S.DesktopMuted; else S.MicMuted = !S.MicMuted;
                refresh();
                Changed();
            };
            refresh();

            float shownHold = -2;
            int frame = 0;
            fast.Add(() =>
            {
                bool on = desktop ? S.DesktopAudio : S.MicAudio;
                float p = desktop ? core.Engine.TakeDesktopPeak() : core.Engine.TakeMicPeak();
                if (!on) p = -1;
                meter.Push(p);
                // the dB readout updates a few times a second so it stays readable
                if (p > shownHold) shownHold = p;
                if (++frame % 8 == 0) { db.Text = LevelMeter.DbText(shownHold < 0 ? -1 : shownHold); shownHold = -2; }
            });
            slow.Add(() =>
            {
                bool on = desktop ? S.DesktopAudio : S.MicAudio;
                string name = desktop ? core.Engine.DesktopDeviceName : core.Engine.MicDeviceName;
                if (!on) dev.Text = "Off";
                else if (!core.Engine.IsRunning) dev.Text = "Replay is off";
                else dev.Text = name.Length > 0 ? name : "Default device";
                names.Opacity = on ? 1 : 0.55;
                refresh();
            });
            return g;
        }

        Button Tile(string glyph, string title, string hotkey, bool primary, Action click, out TextBlock titleBlock, out TextBlock glyphBlock, out Border iconBg)
        {
            Color accent = Themes.Accent;
            // one compact row: icon, name, and the hotkey on the right
            var b = new Button { Style = UI.S("Btn"), Margin = new Thickness(6), Padding = new Thickness(14, 12, 14, 12), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            if (primary)
            {
                b.Background = UI.Alpha(accent, 0x2A);
                b.BorderBrush = UI.Alpha(accent, 0x66);
            }
            else b.Background = UI.B("CardBrush");
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            iconBg = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Margin = new Thickness(0, 0, 12, 0) };
            if (primary) iconBg.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            else iconBg.Background = UI.Themed("#1FFFFFFF");
            glyphBlock = UI.Glyph(glyph, 15);
            glyphBlock.Foreground = UI.B(primary ? "AccentInkBrush" : "TextBrush");
            iconBg.Child = glyphBlock;
            g.Children.Add(iconBg);
            titleBlock = new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Foreground = UI.B("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(titleBlock, 1);
            g.Children.Add(titleBlock);
            if (hotkey.Length > 0)
            {
                var chip = UI.Chip(Hotkey.Pretty(hotkey));
                chip.VerticalAlignment = VerticalAlignment.Center;
                chip.Margin = new Thickness(10, 0, 0, 0);
                Grid.SetColumn(chip, 2);
                g.Children.Add(chip);
            }
            b.Content = g;
            b.Click += (s, e) => click();
            return b;
        }

        // ------------------------------------------------------------ clip cards
        /// <summary>Which clips are ticked while the Clips page is in select mode.</summary>
        public class ClipSelection
        {
            public bool Active;
            public readonly HashSet<string> Paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly List<Action> Painters = new List<Action>();   // one per card on screen
            public Action Changed;
            public void Toggle(string p) { if (!Paths.Remove(p)) Paths.Add(p); Raise(); }
            public void Raise()
            {
                foreach (var a in Painters.ToList()) a();
                if (Changed != null) Changed();
            }
        }

        static readonly System.Text.RegularExpressions.Regex DateInName = new System.Text.RegularExpressions.Regex(@"\d{4}-\d{2}-\d{2}");

        /// <summary>Still has the name Sovereign gave it (game + date)? Then the card shows the game; a name you chose shows as it is.</summary>
        static bool AutoNamed(ClipItem c) { return DateInName.IsMatch(c.Name); }

        /// <summary>Everything you can do to a clip: the card's "more" button, a right-click, and the player share it.</summary>
        internal List<UI.MenuItem> ClipMenu(ClipItem c, Action favChanged)
        {
            var l = new List<UI.MenuItem>();
            if (!c.IsImage) l.Add(new UI.MenuItem("\uE72D", "Copy for Discord (under " + core.S.ShareLimitMB + " MB)", () => core.ShareClip(c.Path, 0, 0, false)));
            if (!c.IsImage) l.Insert(0, new UI.MenuItem("\uE70F", "Edit", () => OpenEditor(c)));
            l.Add(new UI.MenuItem("\uE8C8", c.IsImage ? "Copy" : "Copy the file", () => { core.CopyToClipboard(c.Path); Toast.Show(core, "Copied", "Paste it into Discord or a folder", null, null, false, "\uE8C8"); }));
            l.Add(null);
            bool fav = c.Favorite;
            l.Add(new UI.MenuItem(fav ? "\uE735" : "\uE734", fav ? "Remove from favourites" : "Add to favourites", () =>
            {
                Favorites.Set(c.Path, !fav);
                if (favChanged != null) favChanged(); else Reload();
            }));
            if (!c.IsImage || ClipNotes.Collections().Count > 0) l.Add(new UI.MenuItem("\uE8B7", "Collections", () => CollectionsDialog(new[] { c.Path }, Reload)));
            l.Add(new UI.MenuItem("\uE8AC", "Rename  (F2)", () => RenameDialog(c, p => Reload())));
            l.Add(new UI.MenuItem("\uE838", "Show in folder", () => Core.Reveal(c.Path)));
            l.Add(null);
            l.Add(new UI.MenuItem("\uE74D", "Delete", () => Confirm("Delete this clip?", c.Name + " will be moved to the Recycle Bin.", "Delete", true, () => { core.Delete(c.Path); Reload(); }), true));
            return l;
        }

        FrameworkElement ClipCard(ClipItem c, double width) { return ClipCard(c, width, null); }

        FrameworkElement ClipCard(ClipItem c, double width, ClipSelection sel, double column = 0)
        {
            // width 0: the card fills whatever column a TilePanel gives it (this wide, if that's known), and the picture keeps 16:9
            bool fill = width <= 0;
            double th = fill && column > 0 ? LazyTile.PictureHeight(column) : Math.Round((fill ? 240 : width) * 9 / 16);
            Color accent = Themes.Accent;
            var card = new Border
            {
                CornerRadius = new CornerRadius(12), Background = UI.B("CardBrush"),
                BorderBrush = UI.B("SoftLineBrush"), BorderThickness = new Thickness(1)
            };
            if (!fill) { card.Width = width; card.Margin = new Thickness(0, 0, 14, 14); }
            var sp = new StackPanel();
            var thumbHost = new Grid { Height = th, Cursor = Cursors.Hand };
            if (fill) card.SizeChanged += (s, e) => { double h = LazyTile.PictureHeight(card.ActualWidth); if (Math.Abs(thumbHost.Height - h) > 0.5) thumbHost.Height = h; };
            // round the top corners of whatever plays in here (the picture, or the hover preview)
            thumbHost.SizeChanged += (s, e) => thumbHost.Clip = new RectangleGeometry(new Rect(0, 0, thumbHost.ActualWidth, thumbHost.ActualHeight + 14), 11, 11);
            var thumb = new Border { CornerRadius = new CornerRadius(11, 11, 0, 0), Background = UI.Hex("#0B0B0D") };
            var ph = UI.Glyph(c.IsImage ? "\uE722" : "\uE714", 26);
            ph.Foreground = UI.Hex("#33FFFFFF");
            thumb.Child = ph;
            thumbHost.Children.Add(thumb);
            var play = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(24), Background = UI.Hex("#A6000000"), Opacity = 0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            var pg = UI.Glyph(c.IsImage ? "\uE8A7" : "\uE768", 18);
            pg.Foreground = Brushes.White;
            play.Child = pg;
            thumbHost.Children.Add(play);
            var badge = new Border { Background = UI.Hex("#C0000000"), CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            var badgeText = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
            badge.Child = badgeText;
            thumbHost.Children.Add(badge);
            if (c.IsImage)
            {
                badge.Visibility = Visibility.Visible;
                badgeText.Text = "Screenshot";
            }

            // favourite star, top left: always there once starred, otherwise on hover
            bool hovering = false, fav = c.Favorite;
            var star = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = UI.Hex("#A6000000"), Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.Hand };
            var starGlyph = UI.Glyph("\uE734", 13);
            star.Child = starGlyph;
            Action paintStar = () =>
            {
                starGlyph.Text = fav ? "\uE735" : "\uE734";
                starGlyph.Foreground = fav ? UI.Hex("#F2C14E") : Brushes.White;
                star.Opacity = fav || hovering ? 1 : 0;
                star.ToolTip = fav ? "Remove from favourites" : "Add to favourites (the storage limit never deletes favourites)";
            };
            star.MouseLeftButtonDown += (s, e) => e.Handled = true;
            star.MouseLeftButtonUp += (s, e) => { e.Handled = true; fav = !fav; Favorites.Set(c.Path, fav); paintStar(); };
            thumbHost.Children.Add(star);

            // tick box, top right, in select mode
            var check = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(2), Margin = new Thickness(9), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            var checkGlyph = UI.Glyph("\uE73E", 12);
            checkGlyph.Foreground = UI.B("AccentInkBrush");
            checkGlyph.FontWeight = FontWeights.Bold;
            check.Child = checkGlyph;
            thumbHost.Children.Add(check);
            Action paintSel = () =>
            {
                bool on = sel != null && sel.Active, picked = on && sel.Paths.Contains(c.Path);
                check.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                check.Background = picked ? UI.B("AccentBrush") : UI.Hex("#66000000");
                check.BorderBrush = picked ? UI.B("AccentBrush") : UI.Hex("#E6FFFFFF");
                checkGlyph.Visibility = picked ? Visibility.Visible : Visibility.Hidden;
                card.BorderBrush = picked ? UI.Alpha(accent, 0xCC) : UI.B("SoftLineBrush");
            };
            if (sel != null) sel.Painters.Add(paintSel);
            paintSel();
            sp.Children.Add(thumbHost);

            var info = new Grid { Margin = new Thickness(13, 10, 8, 10) };
            info.ColumnDefinitions.Add(new ColumnDefinition());
            info.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            bool named = !AutoNamed(c);
            string did = named || c.IsImage ? "" : ClipNotes.Get(c.Path).Title;
            texts.Children.Add(new TextBlock { Text = named ? Lang.Own(c.Name) : did != "" ? did : Lang.Own(c.Folder), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
                        // in the library the heading above it says the day, or the game
            string group = sel == null ? "" : core.S.ClipsGroup == "day" && clipsSort == "big" ? "none" : core.S.ClipsGroup;
            var meta = UI.T((group != "game" && (named || did != "") ? c.Folder + "  ·  " : "") + (group == "day" ? c.Modified.ToString("HH:mm", CultureInfo.InvariantCulture) : When(c.Modified)) + "  ·  " + Fmt.Size(c.Bytes), "Dim", new Thickness(0, 2, 0, 0));
            meta.ToolTip = c.Folder + "  ·  " + When(c.Modified) + "  ·  " + Fmt.Size(c.Bytes);
            meta.FontSize = 11.5;
            meta.TextWrapping = TextWrapping.NoWrap;
            meta.TextTrimming = TextTrimming.CharacterEllipsis;
            texts.Children.Add(meta);
            info.Children.Add(texts);
            var acts = new StackPanel { Orientation = Orientation.Horizontal, Opacity = 0.0, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(acts, 1);
            if (!c.IsImage) acts.Children.Add(Mini("\uE72D", "Copy for Discord: a version under " + core.S.ShareLimitMB + " MB, ready to paste", () => core.ShareClip(c.Path, 0, 0, false)));
            else acts.Children.Add(Mini("\uE8C8", "Copy (paste into Discord)", () => { core.CopyToClipboard(c.Path); Toast.Show(core, "Copied", "Paste it into Discord with Ctrl+V", null, null, false, "\uE8C8"); }));
            Button more = null;
            more = Mini("\uE712", "More", () => UI.Menu(more, false, ClipMenu(c, () => { fav = c.Favorite; paintStar(); })));
            acts.Children.Add(more);
            info.Children.Add(acts);
            sp.Children.Add(info);
            if (fill) info.SizeChanged += (s, e) => LazyTile.Below = info.ActualHeight + info.Margin.Top + info.Margin.Bottom;
            card.Child = sp;
            card.MouseRightButtonUp += (s, e) => { e.Handled = true; UI.Menu(card, true, ClipMenu(c, () => { fav = c.Favorite; paintStar(); })); };

            // hover preview: after a moment under the mouse, the clip plays silently in the card
            MediaElement live = null;
            DispatcherTimer wait = null;
            Action stopPreview = () =>
            {
                if (wait != null) wait.Stop();
                if (live == null) return;
                var m = live;
                live = null;
                try { m.Stop(); m.Close(); } catch { }
                thumbHost.Children.Remove(m);
            };
            Action startPreview = () =>
            {
                if (c.IsImage || live != null || !File.Exists(c.Path)) return;
                var m = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, IsMuted = true, Stretch = Stretch.UniformToFill, IsHitTestVisible = false, Opacity = 0, ScrubbingEnabled = false };
                m.MediaOpened += (s, e) =>
                {
                    if (live != m) return;
                    double d = m.NaturalDuration.HasTimeSpan ? m.NaturalDuration.TimeSpan.TotalSeconds : 0;
                    if (d > 8) m.Position = TimeSpan.FromSeconds(d * 0.3);
                    m.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
                };
                m.MediaEnded += (s, e) => { if (live == m) { m.Position = TimeSpan.Zero; m.Play(); } };
                m.MediaFailed += (s, e) => { if (live == m) stopPreview(); };
                m.Source = new Uri(c.Path);
                thumbHost.Children.Insert(1, m);
                live = m;
                m.Play();
            };
            ArmDrag(thumbHost, c, sel, stopPreview);
            card.MouseEnter += (s, e) =>
            {
                hovering = true;
                hoverClip = c;
                play.Opacity = 1; acts.Opacity = 1; card.Background = UI.B("CardHoverBrush");
                paintStar();
                if (c.IsImage) return;
                if (wait == null)
                {
                    wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
                    wait.Tick += (s2, e2) => { wait.Stop(); if (card.IsMouseOver) { play.Opacity = 0; startPreview(); } };
                }
                wait.Start();
            };
            card.MouseLeave += (s, e) =>
            {
                hovering = false;
                if (hoverClip == c) hoverClip = null;
                play.Opacity = 0; acts.Opacity = 0; card.Background = UI.B("CardBrush");
                paintStar();
                stopPreview();
            };
            card.Unloaded += (s, e) => stopPreview();
            thumbHost.MouseLeftButtonUp += (s, e) =>
            {
                // select mode, or Ctrl+click to start it: tick the clip instead of playing it
                if (sel != null && (sel.Active || Keyboard.Modifiers == ModifierKeys.Control))
                {
                    sel.Active = true;
                    sel.Toggle(c.Path);
                    return;
                }
                stopPreview();
                OpenPlayer(c);
            };
            texts.ToolTip = c.Path;
            paintStar();

            var disp = Dispatcher;
            core.Lib.Request(c, done => disp.BeginInvoke(new Action(() =>
            {
                if (done.ThumbImage != null)
                {
                    thumb.Background = new ImageBrush(done.ThumbImage) { Stretch = Stretch.UniformToFill };
                    thumb.Child = null;
                }
                if (!done.IsImage && done.Duration > 0)
                {
                    badgeText.Text = Fmt.Duration(done.Duration);
                    badge.Visibility = Visibility.Visible;
                }
            })));
            return card;
        }

        /// <summary>"Today 22:10", "Yesterday 9:41", "Monday 14:02", "Dec 3 14:02", "Dec 3, 2025".</summary>
        static string When(DateTime t)
        {
            var today = DateTime.Today;
            string time = t.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (t.Date == today) return "Today " + time;
            if (t.Date == today.AddDays(-1)) return "Yesterday " + time;
            if (t.Date > today.AddDays(-7)) return t.ToString("dddd", CultureInfo.InvariantCulture) + " " + time;
            if (t.Year == today.Year) return t.ToString("MMM d", CultureInfo.InvariantCulture) + " " + time;
            return t.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
        }

        Button Mini(string glyph, string tip, Action a)
        {
            var b = UI.Btn(null, "GhostBtn", a, glyph);
            b.Padding = new Thickness(7, 6, 7, 6);
            b.ToolTip = tip;
            return b;
        }

        // ------------------------------------------------------------ CLIPS
        public static Color KindColor(string kind)
        {
            return kind == "recording" ? Color.FromRgb(0xFF, 0x4D, 0x61) : Themes.Light ? Color.FromRgb(0x5A, 0x5A, 0x62) : Color.FromRgb(0xC9, 0xC9, 0xD0);
        }

        string clipsFind = "", clipsSort = "new";   // kept while the page is made again for a new clip, a rename...
        int clipsMost = 400;
        bool clipsAgain;
        ScrollViewer clipsScroll;

        /// <summary>Clipping's Library: every clip, recording and screenshot.</summary>
        FrameworkElement ClipsPage()
        {
            if (!clipsAgain) { clipsFind = ""; clipsSort = "new"; clipsMost = 400; }
            // its name and tools along the top; under them the list of games and collections, and the clips beside it
            var root = new Grid { Margin = new Thickness(14, 14, 6, 0) };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(168) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            root.ColumnDefinitions.Add(new ColumnDefinition());
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition());

            var items = core.Lib.Scan();
            ShowClips(items.Count);
            var head = new StackPanel { Margin = new Thickness(4, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            var sub = UI.T("", "Dim", new Thickness(0, 0, 0, 0));
            sub.FontSize = 12.5;
            sub.TextWrapping = TextWrapping.NoWrap;
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            sub.ToolTip = core.S.ClipsFolder;
            head.Children.Add(sub);
            var sel = new ClipSelection();
            var shown = new List<ClipItem>();
            Action fill = null;

            var bar = new Grid { Margin = new Thickness(0, 0, 10, 12), MinHeight = 38 };
            bar.ColumnDefinitions.Add(new ColumnDefinition());
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumnSpan(bar, 3);
            bar.Children.Add(head);
            var search = new TextBox { Style = UI.S("Input"), Text = clipsFind };
            var sw = UI.WithPlaceholder(search, "Search clips");
            sw.VerticalAlignment = VerticalAlignment.Top;
            sw.Margin = new Thickness(0, 0, 0, 10);
            Grid.SetRow(sw, 1);
            root.Children.Add(sw);
            var sortSeg = UI.Segmented(new[] { new[] { "new", "Newest" }, new[] { "old", "Oldest" }, new[] { "big", "Largest" } }, clipsSort, v => { clipsSort = v; fill(); });
            var selectBtn = Tool("\uE762", "Select: pick several clips to delete or star them at once (or Ctrl+click a clip)", () => { sel.Active = true; sel.Raise(); });
            var openBtn = Tool("\uE838", "Open the clips folder", () => Core.Open(Directory.Exists(core.S.ClipsFolder) ? core.S.ClipsFolder : Paths.AppDir));
            var refresh = Tool("\uE72C", "Refresh", Reload);
            var importBtn = Tool("\uE8B5", "Bring in clips from NVIDIA, Discord, OBS and others (or drop videos on this page)", () => ImportDialog());
            Button groupBtn = null;
            groupBtn = Tool("\uE8FD", "Group clips by day or by game", () => UI.Menu(groupBtn, false, new[] { new[] { "day", "Group by day" }, new[] { "game", "Group by game" }, new[] { "none", "No groups" } }
                .Select(o => new UI.MenuItem(core.S.ClipsGroup == o[0] ? "\uE73E" : " ", o[1], () => { core.S.ClipsGroup = o[0]; core.S.Save(); fill(); })).ToList()));
            var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sortSeg.VerticalAlignment = VerticalAlignment.Center;
            sortSeg.Margin = new Thickness(0, 0, 5, 0);
            tools.Children.Add(sortSeg);
            foreach (var b in new[] { groupBtn, selectBtn, importBtn, openBtn, refresh }) { b.Margin = new Thickness(5, 0, 0, 0); tools.Children.Add(b); }
            Grid.SetColumn(tools, 1);
            bar.Children.Add(tools);

            // the same row in select mode: what's ticked and what to do with it
            var selBar = new WrapPanel { Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };   // two lines in a narrow window
            Grid.SetColumnSpan(selBar, 2);
            var selCount = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush"), VerticalAlignment = VerticalAlignment.Center };
            var selLeft = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 6), VerticalAlignment = VerticalAlignment.Center };
            selLeft.Children.Add(selCount);
            var allBtn = UI.Btn("Select all", "GhostBtn", () => { foreach (var it in shown) sel.Paths.Add(it.Path); sel.Raise(); });
            allBtn.Margin = new Thickness(12, 0, 0, 0);
            selLeft.Children.Add(allBtn);
            selBar.Children.Add(selLeft);
            var favSel = UI.Btn("Favourite", "Btn", () =>
            {
                foreach (string p in sel.Paths) Favorites.Set(p, true);
                Toast.Show(core, "Added to favourites", sel.Paths.Count + (sel.Paths.Count == 1 ? " clip" : " clips") + "  ·  the storage limit never deletes them", null, null, false, "\uE735");
                sel.Paths.Clear(); sel.Active = false; fill();
            }, "\uE734");
            var colSel = UI.Btn("Collections", "Btn", () => CollectionsDialog(sel.Paths.ToList(), Reload), "\uE8B7");
            Action deleteSel = () =>
            {
                int n = sel.Paths.Count;
                var paths = sel.Paths.ToList();
                Confirm("Delete " + n + (n == 1 ? " clip?" : " clips?"), (n == 1 ? "It" : "They") + " will be moved to the Recycle Bin.", "Delete", true, () =>
                {
                    foreach (string p in paths) core.Delete(p);
                    Reload();
                });
            };
            var delSel = UI.Btn("Delete", "DangerBtn", deleteSel, "\uE74D");
            var doneSel = UI.Btn("Done", "Btn", () => { sel.Paths.Clear(); sel.Active = false; sel.Raise(); });
            var selTools = UI.HStack(colSel, favSel, delSel, doneSel);
            selTools.Margin = new Thickness(0, 0, 0, 6);
            selBar.Children.Add(selTools);
            bar.Children.Add(selBar);
            root.Children.Add(bar);
            sel.Changed = () =>
            {
                selBar.Visibility = sel.Active ? Visibility.Visible : Visibility.Collapsed;
                tools.Visibility = head.Visibility = sel.Active ? Visibility.Collapsed : Visibility.Visible;
                int n = sel.Paths.Count;
                selCount.Text = n == 0 ? "Click clips to select them" : n + " selected  ·  " + Fmt.Size(items.Where(i => sel.Paths.Contains(i.Path)).Sum(i => i.Bytes));
                colSel.IsEnabled = favSel.IsEnabled = delSel.IsEnabled = n > 0;
            };

            // what kind: clips, recordings, screenshots (only the kinds you have)
            var chips = new WrapPanel { Margin = new Thickness(0, 1, 14, 4) };
            Grid.SetRow(chips, 1);
            Grid.SetColumn(chips, 2);
            var kindChips = new List<KeyValuePair<string, Border>>();
            Action paintKinds = () =>
            {
                foreach (var kv in kindChips)
                {
                    bool on = kv.Key == clipsKind;
                    kv.Value.Background = on ? UI.Alpha(Themes.Accent, 0x33) : UI.Themed("#0FFFFFFF");
                    kv.Value.BorderBrush = on ? UI.Alpha(Themes.Accent, 0x99) : UI.B("SoftLineBrush");
                }
            };
            var kinds = new[] { new[] { "clip", "Clips", "\uE8B2" }, new[] { "recording", "Recordings", "\uE7C8" }, new[] { "screenshot", "Screenshots", "\uE722" } };
            int kindsHad = kinds.Count(k => items.Any(i => i.Kind == k[0]));
            if (kindsHad < 2 || !items.Any(i => i.Kind == clipsKind)) clipsKind = "";
            if (kindsHad > 1)
            {
                foreach (var k in kinds)
                {
                    int n = items.Count(i => i.Kind == k[0]);
                    if (n == 0) continue;
                    string key = k[0];
                    var cp = new StackPanel { Orientation = Orientation.Horizontal };
                    var g = UI.Glyph(k[2], 12);
                    g.Foreground = new SolidColorBrush(KindColor(key));
                    g.Margin = new Thickness(0, 0, 7, 0);
                    cp.Children.Add(g);
                    cp.Children.Add(new TextBlock { Text = k[1], FontSize = 12.5, Foreground = UI.B("TextBrush") });
                    cp.Children.Add(new TextBlock { Text = n.ToString(), FontSize = 12, Foreground = UI.B("MutedBrush"), Margin = new Thickness(7, 0, 0, 0) });
                    var chip = new Border { CornerRadius = new CornerRadius(15), BorderThickness = new Thickness(1), Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 6), Cursor = Cursors.Hand, Child = cp };
                    chip.MouseLeftButtonUp += (s, e) => { clipsKind = clipsKind == key ? "" : key; paintKinds(); fill(); };   // click again for all kinds
                    chip.ToolTip = "Only " + k[1].ToLowerInvariant() + " (click again for everything)";
                    kindChips.Add(new KeyValuePair<string, Border>(key, chip));
                    chips.Children.Add(chip);
                }
                paintKinds();
                root.Children.Add(chips);
            }

            if (items.Count > 0 || ClipNotes.Collections().Count > 0)
            {
                var side = ClipsSide(items, () => fill());
                Grid.SetRow(side, 2);
                Grid.SetRowSpan(side, 2);
                root.Children.Add(side);
            }
            else sw.Visibility = Visibility.Collapsed;   // nothing to look through yet

            var holder = new StackPanel();
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = holder, Focusable = false, Padding = new Thickness(0, 0, 12, 24) };
            Grid.SetRow(scroll, kindsHad > 1 ? 2 : 1);
            Grid.SetRowSpan(scroll, 3);
            Grid.SetColumn(scroll, 2);
            root.Children.Add(scroll);
            clipsScroll = scroll;

            // only the clips you can see are made; the ones just above and below follow while nothing else is going on
            bool nearby = false;
            Func<double, int, int> make = (beyond, rows) =>
            {
                int did = 0;
                foreach (var tiles in holder.Children.OfType<TilePanel>())
                {
                    if (did >= rows) break;
                    double top = scroll.VerticalOffset - tiles.TranslatePoint(new Point(0, 0), holder).Y;
                    did += tiles.Make(top - beyond, top + scroll.ViewportHeight + beyond, rows - did);
                }
                return did;
            };
            Action more = null;
            more = () =>
            {
                nearby = false;
                if (clipsScroll != scroll || make(scroll.ViewportHeight, 1) == 0) return;
                nearby = true;
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, more);
            };
            Action seen = () =>
            {
                make(0, int.MaxValue);
                if (!nearby) { nearby = true; Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, more); }
            };
            scroll.ScrollChanged += (s, e) => { if (e.OriginalSource == scroll) seen(); };   // also when it's first laid out

            fill = () =>
            {
                holder.Children.Clear();
                sel.Painters.Clear();
                clipsFind = search.Text;
                string q = search.Text.Trim(), sort = clipsSort;
                IEnumerable<ClipItem> list = items;
                string at = clipsShown;
                if (at == FavKey) list = list.Where(i => i.Favorite);
                else if (at.StartsWith(ColKey, StringComparison.Ordinal)) list = list.Where(i => ClipNotes.In(i.Path, at.Substring(1)));
                else if (at.Length > 0) list = list.Where(i => i.Folder == at);
                if (clipsKind.Length > 0) list = list.Where(i => i.Kind == clipsKind);
                if (q.Length > 0) list = list.Where(i => Matches(i, q));
                if (sort == "old") list = list.OrderBy(i => i.Modified);
                else if (sort == "big") list = list.OrderByDescending(i => i.Bytes);
                else list = list.OrderByDescending(i => i.Modified);
                var every = list.ToList();
                shown = every.Take(clipsMost).ToList();
                PlayList = shown;
                sub.Text = (at.Length > 0 ? ShownName(at) + "  \u00B7  " : "") + Clips(every.Count) + "  \u00B7  " + Fmt.Size(every.Sum(i => i.Bytes));
                // by size there's no day to group by
                string group = core.S.ClipsGroup == "day" && sort == "big" ? "none" : core.S.ClipsGroup;
                DateTime today = DateTime.Today;
                foreach (var part in shown.GroupBy(i => group == "day" ? DayText(i.Modified, today) : group == "game" ? i.Folder : ""))
                {
                    var tiles = new TilePanel { MinItemWidth = 188 };
                    var here = part.ToList();
                    if (part.Key.Length > 0)
                    {
                        var h = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, holder.Children.Count == 0 ? 0 : 20, 0, 10) };
                        h.Children.Add(new TextBlock { Text = part.Key, FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
                        h.Children.Add(new TextBlock { Text = here.Count.ToString(), FontSize = 12.5, Foreground = UI.B("MutedBrush"), Margin = new Thickness(9, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                        var pick = new TextBlock { Text = "Select these", FontSize = 12.5, Foreground = UI.B("AccentBrush"), Margin = new Thickness(14, 1, 0, 0), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
                        pick.MouseLeftButtonUp += (s, e) => { bool all = here.All(i => sel.Paths.Contains(i.Path)); foreach (var i in here) if (all) sel.Paths.Remove(i.Path); else sel.Paths.Add(i.Path); sel.Raise(); };
                        sel.Painters.Add(() => pick.Visibility = sel.Active ? Visibility.Visible : Visibility.Collapsed);
                        h.Children.Add(pick);
                        holder.Children.Add(h);
                    }
                    foreach (var it in here) { var clip = it; tiles.Children.Add(new LazyTile(wide => ClipCard(clip, 0, sel, wide))); }
                    holder.Children.Add(tiles);
                }
                sel.Raise();
                if (every.Count > shown.Count)
                {
                    var older = UI.Btn("Show more (" + (every.Count - shown.Count) + " left)", "Btn", () => { clipsMost += 400; fill(); });
                    older.HorizontalAlignment = HorizontalAlignment.Center;
                    older.Margin = new Thickness(0, 22, 0, 0);
                    holder.Children.Add(older);
                }
                if (scroll.IsLoaded) { scroll.UpdateLayout(); seen(); }   // sorted or searched: nothing may have scrolled
                if (shown.Count > 0) return;
                // a collection you've just made
                bool hollow = at.StartsWith(ColKey, StringComparison.Ordinal) && !items.Any(i => ClipNotes.In(i.Path, at.Substring(1)));
                var empty = new StackPanel { Margin = new Thickness(0, 60, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
                var ei = UI.Glyph(hollow ? "\uE8B7" : "\uE8B2", 34);
                ei.Foreground = UI.B("MutedBrush");
                empty.Children.Add(ei);
                var et = UI.T(items.Count == 0 ? "No clips yet" : hollow ? "Nothing in here yet" : "Nothing matches", "H2", new Thickness(0, 14, 0, 4));
                et.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Children.Add(et);
                var ed = UI.T(items.Count == 0 ? "Press " + Hotkey.Pretty(core.S.HotkeySaveReplay) + " in a game" : hollow ? "Drag clips onto it" : "", "Dim");
                ed.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Children.Add(ed);
                if (items.Count == 0)
                {
                    var bring = UI.Btn("Bring in clips from other apps", "Btn", () => ImportDialog(), "\uE8B5");
                    bring.HorizontalAlignment = HorizontalAlignment.Center;
                    bring.Margin = new Thickness(0, 20, 0, 0);
                    empty.Children.Add(bring);
                }
                holder.Children.Add(empty);
            };
            search.TextChanged += (s, e) => fill();
            fill();
            pageKey = k =>
            {
                bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
                if (k == Key.A && ctrl) { sel.Active = true; foreach (var it in shown) sel.Paths.Add(it.Path); sel.Raise(); return true; }
                if (k == Key.Escape && sel.Active) { sel.Paths.Clear(); sel.Active = false; sel.Raise(); return true; }
                if (k == Key.Delete && sel.Active && sel.Paths.Count > 0) { deleteSel(); return true; }
                if (k == Key.F2 && sel.Active && sel.Paths.Count == 1) { var one = items.FirstOrDefault(i => sel.Paths.Contains(i.Path)); if (one != null) RenameDialog(one, p => Reload()); return one != null; }
                return false;
            };
            // videos dropped here from a folder are brought in
            root.Background = Brushes.Transparent;
            root.AllowDrop = true;
            root.DragOver += (s, e) => { e.Effects = !draggingClips && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            root.Drop += (s, e) => { e.Handled = true; if (draggingClips) return; var got = Dropped(e); Dispatcher.BeginInvoke(new Action(() => ImportDropped(got))); };
            return root;
        }

        // ------------------------------------------------------------ CAPTURE
        FrameworkElement CapturePage()
        {
            StackPanel body;
            var page = Page("Capture", "What gets recorded and how it's encoded. Changes apply in a second.", out body);
            var S = core.S;

            body.Children.Add(UI.Section("Display"));
            var d0 = Displays.Resolve(S.Display);
            body.Children.Add(UI.Row("Display", null, UI.Combo(DisplayItems(d0), d0.DeviceName, v => { S.Display = v; Changed(); })));
            var area = UI.Row("What to record", " ",
                UI.Segmented(new[] { new[] { "screen", "Whole screen" }, new[] { "game", "Only the game's window" } }, S.CaptureArea, v => { S.CaptureArea = v; Changed(); }));
            UI.Hint(area, "Only the game's window leaves out notifications, your desktop, and Sovereign's overlays and crosshair. With no game open it records the whole screen.");
            var areaDesc = UI.RowDesc(area);
            body.Children.Add(area);

            FrameworkElement scaleRow = null;
            body.Children.Add(UI.Row("Resolution", null, UI.Combo(ResolutionItems(d0), S.Height.ToString(), v =>
            {
                S.Height = int.Parse(v);
                scaleRow.IsEnabled = S.Height > 0;
                scaleRow.Opacity = S.Height > 0 ? 1 : 0.5;
                Changed();
            })));
            scaleRow = UI.Row("Scaling filter", "?For a resolution lower than your screen. Lanczos is sharpest.",
                UI.Segmented(new[] { new[] { "bilinear", "Bilinear" }, new[] { "bicubic", "Bicubic" }, new[] { "lanczos", "Lanczos" } }, S.ScaleFilter, v => { S.ScaleFilter = v; Changed(); }));
            scaleRow.IsEnabled = S.Height > 0;
            scaleRow.Opacity = S.Height > 0 ? 1 : 0.5;   // shown under Advanced
            body.Children.Add(UI.Row("Frame rate", d0.Hz > 0 ? "?Your screen shows " + d0.Hz + " pictures a second. Above that they repeat." : null,
                UI.Combo(FpsItems(d0), S.Fps.ToString(), v => { S.Fps = int.Parse(v); Changed(); }, 220)));
            body.Children.Add(UI.Row("Show mouse cursor", null, UI.Toggle(S.CaptureCursor, v => { S.CaptureCursor = v; Changed(); })));

            body.Children.Add(UI.Section("Encoding"));
            body.Children.Add(UI.Row("Encoder", null,
                UI.Combo(EncoderItems, S.Encoder, v => { S.Encoder = v; Changed(); })));
            body.Children.Add(UI.Row("Video format", "?H.264 plays everywhere. HEVC and AV1 make smaller files.",
                UI.Segmented(new[] { new[] { "h264", "H.264" }, new[] { "hevc", "HEVC" }, new[] { "av1", "AV1" } }, S.Codec, v => { S.Codec = v; Changed(); })));
            body.Children.Add(UI.Row("Quality", null,
                UI.Segmented(new[] { new[] { "0", "Low" }, new[] { "1", "Medium" }, new[] { "2", "High" }, new[] { "3", "Ultra" } }, S.Quality.ToString(), v => { S.Quality = int.Parse(v); Changed(); })));
            var active = UI.Row("Active encoder", " ", UI.Btn("Re-detect", "Btn", () => core.Redetect(), "\uE72C"));
            var activeDesc = UI.RowDesc(active);
            body.Children.Add(active);

            body.Children.Add(UI.Section("Advanced"));
            body.Children.Add(scaleRow);
            body.Children.Add(UI.Row("Screen capture", "?Try the other one if a game records black or frozen.",
                UI.Segmented(new[] { new[] { "auto", "Automatic" }, new[] { "windows", "Windows" }, new[] { "duplication", "Duplication" } }, S.ScreenCapture, v => { S.ScreenCapture = v; Changed(); })));
            FrameworkElement bitrate = null;
            body.Children.Add(UI.Row("Rate control", "?Constant quality adapts to the action. Bitrate gives predictable file sizes.",
                UI.Segmented(new[] { new[] { "quality", "Constant quality" }, new[] { "bitrate", "Bitrate" } }, S.RateControl, v => { S.RateControl = v; bitrate.IsEnabled = v == "bitrate"; Changed(); })));
            bitrate = UI.SliderBox(5, 150, S.BitrateMbps, 5, v => v + " Mbps", v => { S.BitrateMbps = (int)v; Changed(); });
            bitrate.IsEnabled = S.RateControl == "bitrate";
            body.Children.Add(UI.Row("Bitrate", "?For the Bitrate rate control. 20–40 Mbps is great for 1080p60.", bitrate));
            body.Children.Add(UI.Row("Encoder speed", null,
                UI.Segmented(new[] { new[] { "0", "Fast" }, new[] { "1", "Balanced" }, new[] { "2", "Quality" } }, S.Speed.ToString(), v => { S.Speed = int.Parse(v); Changed(); })));
            body.Children.Add(UI.Row("Capture priority", "?Above normal keeps clips smooth when a game maxes out your CPU. High can take a little from the game.",
                UI.Segmented(new[] { new[] { "normal", "Normal" }, new[] { "abovenormal", "Above normal" }, new[] { "high", "High" } }, S.Priority, v => { S.Priority = v; Changed(); })));
            pageTick = () =>
            {
                var e = core.Engine;
                string gpu = e.Display != null ? e.Display.Gpu : d0.Gpu;
                activeDesc.Text = e.PipelineLabel + (string.IsNullOrEmpty(gpu) ? "" : "  ·  " + gpu);
                UI.Say(areaDesc, e.AreaText);
            };
            pageTick();
            return page;
        }

        /// <summary>Picks a microphone or speakers. One you picked that isn't connected stays in the list, with what's used until it's back.</summary>
        internal static Border DeviceRow(string title, bool capture, string picked, Action<string> set)
        {
            var list = new List<string[]> { new[] { "", "Default (follows Windows)" } };
            list.AddRange(AudioDevices.List(capture).Select(d => new[] { d.Id, d.Name }));
            bool gone = !string.IsNullOrEmpty(picked) && !list.Any(x => x[0] == picked);
            string name = gone ? AudioDevices.Short(AudioDevices.NameOf(picked)) : "", now = gone ? AudioDevices.Short(AudioDevices.NameOf(AudioDevices.Using(capture, picked))) : "";
            if (gone) list.Insert(1, new[] { picked, (name.Length > 0 ? name : "The one you picked") + ", not connected" });
            TextBlock line = null;
            var row = UI.Row(title, " ", UI.Combo(list, picked, v => { UI.Say(line, v == picked && now.Length > 0 ? "Using " + now : ""); set(v); }, 300));
            line = UI.RowDesc(row);
            UI.Say(line, now.Length > 0 ? "Using " + now : "");
            return row;
        }

        // ------------------------------------------------------------ AUDIO
        FrameworkElement AudioPage()
        {
            StackPanel body;
            var page = Page("Audio", "Every source gets its own track, so you can mute or rebalance them later in any editor.", out body);
            var S = core.S;

            var fast = new List<Action>();
            var slow = new List<Action>();
            body.Children.Add(MixerCard(fast, slow));

            body.Children.Add(UI.Section("Game & desktop sound"));
            body.Children.Add(UI.Row("Record game and desktop audio", null, UI.Toggle(S.DesktopAudio, v => { S.DesktopAudio = v; Changed(); })));
            bool perApp = AudioRouting.Supported;
            var whatRow = UI.Row("What to record",
                perApp ? "?Only the game leaves out music, browsers and notifications. With no game open everything is recorded."
                       : "Recording only the game needs Windows 10 version 2004 or newer.",
                UI.Segmented(new[] { new[] { "all", "Everything" }, new[] { "game", "Only the game" } }, S.AudioCapture, v => { S.AudioCapture = v; Changed(); }));
            whatRow.IsEnabled = perApp;
            body.Children.Add(whatRow);
            var voiceRow = UI.Row("Voice chat",
                "?Discord, TeamSpeak and Mumble. On its own track, a shared clip doesn't have your friends' voices in it.",
                UI.Segmented(new[] { new[] { "mix", "In the clip" }, new[] { "track", "Own track" }, new[] { "off", "Leave out" } }, S.VoiceChat, v => { S.VoiceChat = v; Changed(); }));
            voiceRow.IsEnabled = perApp;
            body.Children.Add(voiceRow);
            body.Children.Add(DeviceRow("Output device", false, S.DesktopDevice, v => { S.DesktopDevice = v; Changed(); }));

            body.Children.Add(AppSoundsCard(fast));

            body.Children.Add(UI.Section("Microphone"));
            body.Children.Add(UI.Row("Record microphone", null, UI.Toggle(S.MicAudio, v => { S.MicAudio = v; Changed(); })));
            body.Children.Add(DeviceRow("Microphone", true, S.MicDevice, v => { S.MicDevice = v; Changed(); }));

            body.Children.Add(UI.Row("Noise suppression", "?Turns down a fan, hum or hiss in your clips. Too high makes your voice sound thin.",
                UI.SliderBox(0, 100, S.MicNoiseSuppression, 5, v => v <= 0 ? "Off" : v + " %", v => { S.MicNoiseSuppression = (int)v; Changed(); })));

            body.Children.Add(UI.Section("Tracks"));
            body.Children.Add(UI.Row("Separate audio tracks",
                "?Track 1: everything\nTrack 2: game and desktop\nTrack 3: microphone\nThen voice chat and apps on their own track",
                UI.Toggle(S.SeparateTracks, v => { S.SeparateTracks = v; Changed(); })));
            body.Children.Add(UI.Section("Advanced"));
            body.Children.Add(UI.Row("Audio quality", null,
                UI.Segmented(new[] { new[] { "128", "128k" }, new[] { "160", "160k" }, new[] { "192", "192k" }, new[] { "256", "256k" }, new[] { "320", "320k" } }, S.AudioBitrate.ToString(), v => { S.AudioBitrate = int.Parse(v); Changed(); })));
            body.Children.Add(UI.Row("Audio sync offset", "?Plus plays the sound later, minus earlier.",
                UI.SliderBox(-300, 300, S.AudioOffsetMs, 10, v => (v > 0 ? "+" : "") + v + " ms", v => { S.AudioOffsetMs = (int)v; Changed(); })));
            pageTick = () => { foreach (var a in slow) a(); };
            meterTick = () => { foreach (var a in fast) a(); };
            pageTick();
            return page;
        }

        // ------------------------------------------------------------ REPLAY & HOTKEYS
        FrameworkElement HotkeysPage()
        {
            StackPanel body;
            var page = Page("Replay & hotkeys", "Hotkeys work everywhere, even in fullscreen games.", out body);
            var S = core.S;
            body.Children.Add(UI.Section("Instant replay"));
            body.Children.Add(UI.Row("Instant replay", null, UI.Toggle(S.ReplayEnabled, v => core.SetReplay(v))));
            var est = UI.T("", "Dim", new Thickness(0, 6, 0, 0));
            est.FontSize = 11.5;
            est.HorizontalAlignment = HorizontalAlignment.Right;
            Action updateEst = () => est.Text = ReplayCost();
            var lenStack = new StackPanel();
            var lengths = ReplayLengths();
            lenStack.Children.Add(UI.SliderBox(0, lengths.Count - 1, lengths.IndexOf(S.ReplaySeconds), 1, v => LengthText(lengths[(int)v]), v => { S.ReplaySeconds = lengths[(int)v]; updateEst(); Changed(); }));
            lenStack.Children.Add(est);
            updateEst();
            body.Children.Add(UI.Row("Replay length", null, lenStack));
            body.Children.Add(UI.Row("Keep the replay in", "?Memory spares your drive: nothing is written until you save a clip. It takes up to " + Fmt.Size(MemoryPieces.DefaultMost()) + ", the rest goes to the drive.",
                UI.Segmented(new[] { new[] { "disk", "Drive" }, new[] { "memory", "Memory" } }, S.ReplayStore, v => { S.ReplayStore = v; updateEst(); Changed(); })));
            body.Children.Add(UI.Row("Only while a game is open",
                "?Instant replay starts when you open a game and stops a minute after you close it.",
                UI.Toggle(S.ReplayOnlyInGames, v => { S.ReplayOnlyInGames = v; Changed(); })));
            pageTick = updateEst;
            var bufBox = UI.Input(S.EffectiveBuffer, v => { }, 300);
            bufBox.IsReadOnly = true;
            var bufRow = (UI.Row("Buffer location", "?Temporary video, deleted as it goes. An SSD is best.",
                UI.HStack(bufBox, UI.Btn("Change", "Btn", () =>
                {
                    string f = FolderPicker.Pick(this, "Choose a folder for the replay buffer", S.EffectiveBuffer);
                    if (f != null) { S.BufferFolder = f; bufBox.Text = f; Changed(); }
                }))));

            body.Children.Add(UI.Section("Hotkeys"));
            body.Children.Add(HotkeyRow("Save clip", null, S.HotkeySaveReplay, v => S.HotkeySaveReplay = v));
            VoiceRow(body);
            body.Children.Add(HotkeyRow("Start / stop recording", null, S.HotkeyRecord, v => S.HotkeyRecord = v));
            body.Children.Add(HotkeyRow("Take screenshot", null, S.HotkeyScreenshot, v => S.HotkeyScreenshot = v));
            body.Children.Add(HotkeyRow("Turn instant replay on / off", null, S.HotkeyToggleReplay, v => S.HotkeyToggleReplay = v));
            body.Children.Add(HotkeyRow("Open Sovereign", null, S.HotkeyOpenApp, v => S.HotkeyOpenApp = v));
            body.Children.Add(HotkeyRow("Crosshair on / off", null, S.HotkeyCrosshair, v => S.HotkeyCrosshair = v));

            body.Children.Add(UI.Section("Advanced"));
            body.Children.Add(bufRow);
            return page;
        }

        FrameworkElement HotkeyRow(string title, string desc, string value, Action<string> set)
        {
            var warn = UI.T("", "Dim");
            warn.Foreground = UI.B("DangerBrush");
            warn.FontSize = 11.5;
            warn.Margin = new Thickness(0, 4, 0, 0);
            warn.HorizontalAlignment = HorizontalAlignment.Right;
            Action check = () =>
            {
                warn.Text = core.FailedHotkeys.Contains(value) ? "Another app is already using this shortcut" : "";
                warn.Visibility = warn.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            };
            var box = new HotkeyBox(core, value, v => { value = v; set(v); core.Changed(); core.ApplyHotkeysNow(); check(); });
            var sp = new StackPanel();
            sp.Children.Add(box);
            sp.Children.Add(warn);
            check();
            return UI.Row(title, desc, sp);
        }

        // ------------------------------------------------------------ GENERAL
        FrameworkElement GeneralPage()
        {
            StackPanel body;
            var page = Page("General", "Your profile, where clips go, what happens after saving, and how Sovereign looks.", out body);
            var S = core.S;
            ProfileSection(body);

            body.Children.Add(UI.Section("Saving"));
            var folderBox = UI.Input(S.ClipsFolder, v => { }, 300);
            folderBox.IsReadOnly = true;
            body.Children.Add(UI.Row("Clips folder", null, UI.HStack(folderBox,
                UI.Btn("Change", "Btn", () =>
                {
                    string f = FolderPicker.Pick(this, "Choose where to save clips", S.ClipsFolder);
                    if (f != null) { S.ClipsFolder = f; folderBox.Text = f; Changed(); }
                }),
                UI.Btn(null, "Btn", () => { Directory.CreateDirectory(S.ClipsFolder); Core.Open(S.ClipsFolder); }, "\uE838"))));
            body.Children.Add(UI.Row("A folder for each game", null, UI.Toggle(S.OrganizeByGame, v => { S.OrganizeByGame = v; Changed(); })));
            body.Children.Add(UI.Row("Folder for non-game clips", null, UI.Input(S.DesktopFolderName, v => { S.DesktopFolderName = v; Changed(); }, 220)));
            var preview = UI.T("", "Dim", new Thickness(0, 6, 0, 0));
            preview.FontSize = 11.5;
            preview.HorizontalAlignment = HorizontalAlignment.Right;
            Action updatePreview = () =>
            {
                DateTime t = DateTime.Now;
                string n = S.NameTemplate.Replace("{game}", "Roblox").Replace("{date}", t.ToString("yyyy-MM-dd")).Replace("{time}", t.ToString("HH-mm-ss"))
                    .Replace("{type}", "Replay").Replace("{year}", t.ToString("yyyy")).Replace("{month}", t.ToString("MM")).Replace("{day}", t.ToString("dd"));
                if (S.NoSpaces) n = n.Replace(' ', '_');
                preview.Text = "e.g.  " + n + "." + S.Container;
            };
            var nameBox = UI.Input(S.NameTemplate, v => { S.NameTemplate = v; updatePreview(); Changed(); }, 300);
            var nameStack = new StackPanel();
            nameStack.Children.Add(nameBox);
            nameStack.Children.Add(preview);
            updatePreview();
            // file naming and splitting are shown under Advanced, at the end of the page
            var advanced = new List<UIElement>();
            advanced.Add(UI.Row("File names", "{game} {date} {time} {type} {year} {month} {day}", nameStack));
            advanced.Add(UI.Row("No spaces in file names", null, UI.Toggle(S.NoSpaces, v => { S.NoSpaces = v; updatePreview(); Changed(); })));
            body.Children.Add(UI.Row("File format", "?MP4 plays everywhere. MKV survives a crash while recording. MOV suits Apple editors.",
                UI.Segmented(new[] { new[] { "mp4", "MP4" }, new[] { "mkv", "MKV" }, new[] { "mov", "MOV" } }, S.Container, v => { S.Container = v; updatePreview(); Changed(); })));
            advanced.Add(UI.Row("Split long recordings", null,
                UI.SliderBox(0, 120, S.SplitMinutes, 5, v => v == 0 ? "Off" : "Every " + v + " min", v => { S.SplitMinutes = (int)v; Changed(); }, 200)));
            body.Children.Add(UI.Row("Storage limit", "Above it the oldest clips go to the Recycle Bin. Favourites stay.",
                UI.SliderBox(0, 500, S.MaxStorageGB, 5, v => v == 0 ? "No limit" : v + " GB", v => { S.MaxStorageGB = v; Changed(); })));

            body.Children.Add(UI.Section("After saving"));
            body.Children.Add(UI.Row("Pop-up notification", null, UI.Toggle(S.Toasts, v => { S.Toasts = v; Changed(); })));
            body.Children.Add(UI.Row("Pop-up position", null, UI.Segmented(new[] { new[] { "TopLeft", "Top left" }, new[] { "TopRight", "Top right" }, new[] { "BottomRight", "Bottom right" } }, S.ToastPosition, v => { S.ToastPosition = v; Changed(); Toast.Preview(core); })));
            body.Children.Add(UI.Row("Sounds", null, UI.Toggle(S.Sounds, v => { S.Sounds = v; Changed(); })));
            body.Children.Add(UI.Row("Sound volume", null, UI.SliderBox(0, 100, S.SoundVolume, 5, v => v + " %", v => { S.SoundVolume = (int)v; Changed(); })));
            body.Children.Add(UI.Row("Welcome voice", null, UI.Toggle(S.WelcomeVoice, v => { S.WelcomeVoice = v; Changed(); })));
            body.Children.Add(UI.Row("Copy clip to clipboard", "?Press Ctrl+V in Discord. Clips over your upload limit are copied as a smaller version that fits.", UI.Toggle(S.CopyToClipboard, v => { S.CopyToClipboard = v; Changed(); })));
            body.Children.Add(UI.Row("Discord upload limit", "?10 MB without Nitro, 50 MB with Nitro Basic, 500 MB with Nitro.",
                UI.Segmented(new[] { new[] { "10", "10 MB" }, new[] { "50", "50 MB" }, new[] { "500", "500 MB" } }, S.ShareLimitMB.ToString(), v => { S.ShareLimitMB = int.Parse(v); Changed(); })));
            body.Children.Add(UI.Row("Open folder after saving", null, UI.Toggle(S.OpenFolderAfterSave, v => { S.OpenFolderAfterSave = v; Changed(); })));

            body.Children.Add(UI.Section("App"));
            LookRows(body);
            body.Children.Add(UI.Row("Start with Windows", null, UI.Toggle(S.StartWithWindows, v => { S.StartWithWindows = v; Changed(); })));
            body.Children.Add(UI.Row("Start minimized", null, UI.Toggle(S.StartMinimized, v => { S.StartMinimized = v; Changed(); })));
            body.Children.Add(UI.Row("Automatic updates", "?Only while Sovereign is in the tray and you're not playing or recording.", UI.Toggle(S.AutoUpdate, v => { S.AutoUpdate = v; Changed(); })));
            body.Children.Add(UI.Row("Crosshair", null, UI.Btn("Set it up", "Btn", () => Navigate("crosshair"))));
            body.Children.Add(UI.Row("Recording indicator", "?A small REC badge in the corner while you record.", UI.Toggle(S.RecordingOverlay, v => { S.RecordingOverlay = v; Changed(); })));
            body.Children.Add(UI.Row("Keep Sovereign out of clips", "?Its window, pop-ups and REC badge don't show in your clips.", UI.Toggle(S.HideFromCapture, v => { S.HideFromCapture = v; Changed(); })));

            body.Children.Add(UI.Section("Advanced"));
            foreach (var row in advanced) body.Children.Add(row);
            return page;
        }

        // ------------------------------------------------------------ GAMES
        /// <summary>Marks an app as a game or not, overriding what Sovereign would decide by itself.</summary>
        void SetIsGame(string exe, bool game)
        {
            var S = core.S;
            var not = AppSettings.SplitList(S.NotGames);
            var also = AppSettings.SplitList(S.AlsoGames);
            not.Remove(exe); also.Remove(exe);
            S.NotGames = AppSettings.JoinList(not);
            S.AlsoGames = AppSettings.JoinList(also);
            // "not a game" is always written down: a game found by its install folder (Steam, Epic...) would otherwise still count
            if (!game) not.Add(exe);
            else if (!core.Games.IsGame(exe, null)) also.Add(exe);
            S.NotGames = AppSettings.JoinList(not);
            S.AlsoGames = AppSettings.JoinList(also);
            core.Games.Forget(exe, game);
            Changed();
        }

        FrameworkElement GamesPage()
        {
            StackPanel body;
            var page = Page("Games", "Sovereign names each folder after the game in front when you save. Rename them here, and tell Sovereign which apps are games.", out body);
            var S = core.S;
            var cur = core.Games.Current;

            var curGrid = new Grid();
            curGrid.ColumnDefinitions.Add(new ColumnDefinition());
            curGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var cs = new StackPanel();
            var cap = UI.T("DETECTED RIGHT NOW", "Dim");
            cap.FontSize = 11; cap.FontWeight = FontWeights.SemiBold; cap.Foreground = UI.B("MutedBrush");
            cs.Children.Add(cap);
            cs.Children.Add(new TextBlock { Text = cur != null ? cur.Name : "Nothing yet", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 3, 0, 1) });
            string kind = cur == null ? "" : cur.IsDesktop ? "  ·  the desktop" : cur.IsGame ? "  ·  counts as a game" : "  ·  not a game";
            if (cur != null) cs.Children.Add(UI.T(cur.Exe + ".exe" + kind, "Dim"));
            curGrid.Children.Add(cs);
            if (cur != null && !cur.IsDesktop)
            {
                string exe = cur.Exe;
                bool isGame = cur.IsGame;
                var flip = UI.Btn(isGame ? "Not a game" : "It's a game", "Btn", () => { SetIsGame(exe, !isGame); Reload(); }, isGame ? "\uE711" : "\uE7FC");
                flip.ToolTip = isGame ? "Sovereign won't treat it as a game: no game audio, it doesn't start instant replay, and updates can install while it's open"
                                      : "Sovereign will treat it as a game: its sound counts as game audio, it starts instant replay, and updates wait until you close it";
                var acts = UI.HStack(flip);
                if (!S.GameNames.ContainsKey(exe))
                {
                    string name = cur.Name;
                    var add = UI.Btn(isGame ? "Rename this game" : "Name its folder", "PrimaryBtn", () => { S.GameNames[exe] = name; Changed(); Reload(); }, "\uE70F");
                    add.ToolTip = "Choose the folder name its clips are saved in";
                    add.Margin = new Thickness(8, 0, 0, 0);
                    acts.Children.Add(add);
                }
                acts.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(acts, 1);
                curGrid.Children.Add(acts);
            }
            body.Children.Add(UI.Card(curGrid));

            KillSection(body);
            body.Children.Add(UI.Section("Custom folder names"));
            if (S.GameNames.Count == 0)
                body.Children.Add(UI.T("None yet", "Dim", new Thickness(4, 0, 0, 0)));
            foreach (var kv in S.GameNames.OrderBy(k => k.Key).ToList())
            {
                string exe = kv.Key;
                bool isGame = core.Games.IsGame(exe, null);
                var box = UI.Input(kv.Value, v => { if (v.Trim().Length > 0) { S.GameNames[exe] = v.Trim(); Changed(); } }, 240);
                var gameToggle = UI.Toggle(isGame, v => { SetIsGame(exe, v); Reload(); });
                gameToggle.ToolTip = "Counts as a game (game audio, starts instant replay, updates wait for it)";
                var gameLabel = UI.T("Game", "Dim");
                gameLabel.VerticalAlignment = VerticalAlignment.Center;
                var del = UI.Btn(null, "GhostBtn", () => { S.GameNames.Remove(exe); Changed(); Reload(); }, "\uE74D");
                del.ToolTip = "Remove";
                body.Children.Add(UI.Row(exe + ".exe", null,
                    UI.HStack(box, gameLabel, gameToggle, del)));
            }

            // apps you marked "not a game" that have no folder name of their own
            var marked = AppSettings.SplitList(S.NotGames).Where(x => !S.GameNames.ContainsKey(x)).OrderBy(x => x).ToList();
            if (marked.Count > 0)
            {
                body.Children.Add(UI.Section("Not games"));
                foreach (string m in marked)
                {
                    string exe = m;
                    var undo = UI.Btn("It's a game", "Btn", () => { SetIsGame(exe, true); Reload(); }, "\uE7FC");
                    body.Children.Add(UI.Row(exe + ".exe", null, undo));
                }
            }

            var recent = core.Games.RecentApps().Where(x => !S.GameNames.ContainsKey(x)).ToList();
            if (recent.Count > 0)
            {
                body.Children.Add(UI.Section("Recently seen apps"));
                var wrap = new WrapPanel();
                foreach (string exe in recent)
                {
                    string e2 = exe;
                    var b = UI.Btn(exe, "Btn", () =>
                    {
                        S.GameNames[e2] = core.Games.NameFor(e2, null, "");
                        Changed(); Reload();
                    }, "\uE710");
                    b.ToolTip = "Give it a folder name of its own";
                    b.Margin = new Thickness(0, 0, 8, 8);
                    wrap.Children.Add(b);
                }
                body.Children.Add(wrap);
            }
            return page;
        }

        // ------------------------------------------------------------ ABOUT
        FrameworkElement AboutPage()
        {
            StackPanel body;
            var page = Page("About", null, out body);
            var hero = new Grid();
            hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hero.ColumnDefinitions.Add(new ColumnDefinition());
            var logo = new Image { Source = Icons.Wpf(128), Width = 48, Height = 48, Margin = new Thickness(0, 0, 16, 0) };
            RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
            hero.Children.Add(logo);
            var ht = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(ht, 1);
            ht.Children.Add(new TextBlock { Text = "Sovereign", FontSize = 20, FontWeight = FontWeights.SemiBold, FontFamily = UI.F("DisplayFont"), Foreground = UI.B("TextBrush") });
            ht.Children.Add(UI.T("Version " + Core.Version, "Dim", new Thickness(0, 3, 0, 0)));
            hero.Children.Add(ht);
            var heroCard = UI.Card(hero);
            heroCard.Margin = new Thickness(0, 14, 0, 8);
            body.Children.Add(heroCard);

            // updates: status, check / install, and where new versions come from
            var up = core.Updates;
            string upState = up != null ? up.State : "Up to date";
            string upSource = up != null ? up.SourceLabel : "GitHub";
            var upButtons = new StackPanel { Orientation = Orientation.Horizontal };
            if (up != null && up.Ready != null)
            {
                var install = UI.Btn("Install " + Updater.Pretty(up.Ready), "PrimaryBtn", () => up.CheckNow(), "\uE896");
                install.Margin = new Thickness(0, 0, 8, 0);
                install.ToolTip = "Restarts Sovereign on the new version now";
                upButtons.Children.Add(install);
            }
            upButtons.Children.Add(UI.Btn("Check now", "Btn", () => { if (up != null) up.CheckNow(); }, "\uE72C"));
            body.Children.Add(UI.Section("App"));
            body.Children.Add(UI.Row("Updates", upState + (core.S.UpdateSource.Trim().Length > 0 ? "  ·  from " + upSource : ""), upButtons));
            body.Children.Add(UI.Row("Video encoder", core.Engine.PipelineLabel, UI.Btn("Re-detect", "Btn", () => { core.Redetect(); Reload(); }, "\uE72C")));
            body.Children.Add(UI.Row("Log", null, UI.Btn("Open log", "Btn", () => Core.Open(Paths.LogFile), "\uE8A7")));
            body.Children.Add(UI.Row("Reset settings", null,
                UI.Btn("Reset", "DangerBtn", () => Confirm("Reset all settings?", "Every setting goes back to its default. Your clips stay where they are.", "Reset", true, () => { core.ResetSettings(); Reload(); }))));

            body.Children.Add(UI.Section("What's new"));
            body.Children.Add(UI.Card(LoaderWindow.NewsList(4)));

            body.Children.Add(UI.Section("Advanced"));
            body.Children.Add(UI.Row("Update source", "?Empty: Sovereign's GitHub releases. Or a folder, a link to a latest.json version file, or github:owner/repo.",
                UI.Input(core.S.UpdateSource, v => { core.S.UpdateSource = v; Changed(); }, 260)));
            body.Children.Add(UI.Row("Capture engine", core.FfmpegVersion(), UI.Btn("Open app folder", "Btn", () => Core.Open(Paths.AppDir), "\uE838")));
            body.Children.Add(UI.Row("Settings file", Paths.SettingsFile, UI.Btn("Open", "Btn", () => Core.Reveal(Paths.SettingsFile), "\uE8A7")));
            return page;
        }
    }
}
