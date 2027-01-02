using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace Sovereign
{
    // How the Mic sets page looks: the same black, white and grey glass as the other pages, in a smaller size so a whole set
    // fits on the screen. The switches, dials and number boxes of its rows are drawn here.
    static class ApoLook
    {
        // name, then one of the app's own brushes, or a colour for dark and one for light
        static readonly string[][] Colours =
        {
            new[] { "win", "BgBrush" }, new[] { "pop", "PopupBrush" }, new[] { "ink", "TextBrush" }, new[] { "dim", "DimBrush" }, new[] { "faint", "MutedBrush" },
            new[] { "accent", "AccentBrush" }, new[] { "accentInk", "AccentInkBrush" }, new[] { "error", "DangerBrush" },
            new[] { "card", "CardBrush" }, new[] { "cardHot", "CardHoverBrush" }, new[] { "glass", "GlassLineBrush" }, new[] { "line", "LineBrush" }, new[] { "soft", "SoftLineBrush" }, new[] { "hotLine", "InputHoverLineBrush" },
            new[] { "field", "InputBrush" }, new[] { "hover", "ComboItemHoverBrush" }, new[] { "on", "AccentSoftBrush" }, new[] { "track", "SliderTrackBrush" }, new[] { "chip", "ChipBrush" },
            new[] { "switch", "ToggleTrackBrush" }, new[] { "switchLine", "ToggleLineBrush" }, new[] { "switchHot", "ToggleLineHoverBrush" }, new[] { "thumb", "ToggleThumbBrush" },
            new[] { "knobTop", "#38383E", "#FFFFFF" }, new[] { "knobLow", "#1B1B1F", "#E6E6EA" }, new[] { "knobRim", "#4C4C54", "#BEBEC6" },
            new[] { "grid", "#14FFFFFF", "#16000000" }, new[] { "zero", "#4DFFFFFF", "#59000000" }, new[] { "curve", "#FFFFFF", "#1C1C1F" }, new[] { "over", "#FF4D61", "#E0344A" }
        };

        static readonly Dictionary<string, Brush> made = new Dictionary<string, Brush>();
        static ResourceDictionary styles;
        static bool light;

        static void Fresh() { if (light != Themes.Light) { light = Themes.Light; made.Clear(); styles = null; } }

        static string[] Row(string name)
        {
            foreach (var c in Colours) if (c[0] == name) return c;
            throw new ArgumentException("no colour " + name);
        }
        /// <summary>One of the page's own colours (not one of the app's brushes).</summary>
        public static Color C(string name) { Fresh(); return (Color)ColorConverter.ConvertFromString(Row(name)[light ? 2 : 1]); }

        /// <summary>A colour by its name, or a fade from top to bottom ("knobTop>knobLow").</summary>
        public static Brush B(string name)
        {
            Fresh();
            Brush b;
            if (made.TryGetValue(name, out b)) return b;
            int two = name.IndexOf('>');
            if (two < 0 && Row(name).Length == 2) return UI.B(Row(name)[1]);
            b = two < 0 ? (Brush)new SolidColorBrush(C(name)) : new LinearGradientBrush(C(name.Substring(0, two)), C(name.Substring(two + 1)), 90);
            b.Freeze();
            return made[name] = b;
        }

        /// <summary>The smaller controls' styles (ApoTheme.xaml).</summary>
        public static ResourceDictionary Styles
        {
            get
            {
                Fresh();
                if (styles != null) return styles;
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ApoTheme.xaml")) return styles = (ResourceDictionary)XamlReader.Load(s);
            }
        }
        public static Style S(string key) { return (Style)Styles[key]; }

        /// <summary>Puts this look on a page or a window.</summary>
        public static void Wear(FrameworkElement e)
        {
            e.Resources.MergedDictionaries.Clear();
            e.Resources.MergedDictionaries.Add(Styles);
            TextElement.SetFontFamily(e, Face);
            TextElement.SetFontSize(e, Size);
            TextElement.SetForeground(e, B("ink"));
            e.UseLayoutRounding = true;
            e.SnapsToDevicePixels = true;
        }
        public const double Size = 12.5;
        public static FontFamily Face { get { return UI.F("UiFont"); } }

        public static FormattedText Words(string s, double size, Brush b, bool strong = false)
        {
            return new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Face, FontStyles.Normal, strong ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, b);
        }
        public static double Wide(string s) { return Words(Lang.T(s), Size, Brushes.Black).WidthIncludingTrailingWhitespace; }

        public static TextBlock T(string s, string colour = null)
        {
            var t = new TextBlock { Text = s, FontSize = Size, VerticalAlignment = VerticalAlignment.Center };
            if (colour != null) t.Foreground = B(colour);
            else t.IsEnabledChanged += (o, e) => { if (t.IsEnabled) t.ClearValue(TextBlock.ForegroundProperty); else t.Foreground = B("faint"); };
            return t;
        }

        // ------------------------------------------------------------ icons, in the colour of the words around them
        static readonly Dictionary<string, string> glyphs = new Dictionary<string, string>
        {
            { "new", "\uE7C3" }, { "open", "\uE838" }, { "save", "\uE74E" }, { "cut", "\uE8C6" }, { "copy", "\uE8C8" }, { "paste", "\uE77F" }, { "delete", "\uE74D" }, { "undo", "\uE7A7" }, { "redo", "\uE7A6" },
            { "plus", "\uE710" }, { "minus", "\uE74D" }, { "edit", "\uE70F" }, { "up", "\uE8A7" }, { "close", "\uE711" }, { "float", "\uE8A7" }, { "import", "\uE8B5" }, { "export", "\uEDE1" }, { "more", "\uE712" }
        };
        static readonly Dictionary<string, string> lines = new Dictionary<string, string>        // on 16 by 16
        {
            { "wires", "M 2,3.5 C 8,3.5 8,12.5 14,12.5 M 2,12.5 C 8,12.5 8,3.5 14,3.5" },
            { "lines", "M 2.5,3.5 L 13.5,3.5 M 2.5,8 L 13.5,8 M 2.5,12.5 L 13.5,12.5" },
            { "invert", "M 1.5,8 C 3.8,1.5 5.8,1.5 8,8 C 10.2,14.5 12.2,14.5 14.5,8" },
            { "normal", "M 1.5,3 L 14.5,3 M 1.5,13 C 4.5,13 5,5.5 8,5.5 C 11,5.5 11.5,13 14.5,13" },
            { "flat", "M 1.5,8 L 14.5,8" }
        };

        public static FrameworkElement Icon(string name, double size = 16)
        {
            string shape;
            if (!lines.TryGetValue(name, out shape))
            {
                var t = UI.Glyph(glyphs[name], size * 0.875);
                t.Width = t.Height = size;
                t.TextAlignment = TextAlignment.Center;
                t.LineHeight = size;
                t.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                return t;
            }
            var p = new System.Windows.Shapes.Path { Data = Geometry.Parse(shape), StrokeThickness = 1.2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            p.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new Binding { Path = new PropertyPath(TextElement.ForegroundProperty), RelativeSource = new RelativeSource(RelativeSourceMode.Self) });
            return new Viewbox { Width = size, Height = size, Child = new Canvas { Width = 16, Height = 16, Children = { p } } };
        }
    }

    /// <summary>The little switch in front of a line.</summary>
    class ApoPower : FrameworkElement
    {
        public bool On = true;
        public Action<bool> Turned;
        bool down;
        public ApoPower() { Width = 32; Height = 26; Cursor = Cursors.Hand; VerticalAlignment = VerticalAlignment.Center; ToolTip = "Turn this line on or off"; AutomationProperties.SetName(this, "On or off"); }

        protected override void OnRender(DrawingContext c)
        {
            c.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            double y = Height / 2;
            var line = new Pen(ApoLook.B(On ? "accent" : IsMouseOver ? "switchHot" : "switchLine"), 1);
            c.DrawRoundedRectangle(ApoLook.B(On ? "accent" : "switch"), line, new Rect(0.5, y - 8.5, 31, 17), 8.5, 8.5);
            c.DrawEllipse(ApoLook.B(On ? "accentInk" : "thumb"), null, new Point(On ? 23 : 9, y), 5, 5);
        }
        protected override void OnMouseEnter(MouseEventArgs e) { InvalidateVisual(); }
        protected override void OnMouseLeave(MouseEventArgs e) { down = false; InvalidateVisual(); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { down = true; e.Handled = true; }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (down) { down = false; Press(); } e.Handled = true; }
        public void Press() { On = !On; InvalidateVisual(); if (Turned != null) Turned(On); }
    }

    /// <summary>A round dial: drag round it, or click where it should point. The white ring shows how far it's turned.</summary>
    class ApoDial : FrameworkElement
    {
        public int Min, Max = 100, Page = 10, Value;
        public Action<int> Turned;
        const double Ring = 23, Knob = 17;
        public ApoDial()
        {
            Width = 62; Height = 62; Focusable = true; FocusVisualStyle = null; Cursor = Cursors.Hand;
            IsEnabledChanged += (s, e) => { Opacity = IsEnabled ? 1 : 0.4; };
            IsKeyboardFocusedChanged += (s, e) => InvalidateVisual();
        }
        Point Middle { get { return new Point(Width / 2, Height / 2 + 2); } }

        public void Show(double v) { Value = (int)Math.Max(Min, Math.Min(Max, Math.Round(v))); InvalidateVisual(); }

        /// <summary>Where a value points, in radians: from the lower left round the top to the lower right.</summary>
        double Angle(double v) { return (240 - 300 * (v - Min) / Math.Max(1, Max - Min)) * Math.PI / 180; }
        Point At(double v, double far) { double a = Angle(v); return new Point(Middle.X + Math.Cos(a) * far, Middle.Y - Math.Sin(a) * far); }

        void Arc(DrawingContext c, Brush b, double from, double to)
        {
            if (to - from < 0.001 * (Max - Min)) return;
            var g = new StreamGeometry();
            using (var s = g.Open())
            {
                s.BeginFigure(At(from, Ring), false, false);
                s.ArcTo(At(to, Ring), new Size(Ring, Ring), 0, Angle(from) - Angle(to) > Math.PI, SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            c.DrawGeometry(null, new Pen(b, 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
        }

        protected override void OnRender(DrawingContext c)
        {
            c.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            Arc(c, ApoLook.B("track"), Min, Max);
            double zero = Min < 0 && Max > 0 ? 0 : Min;       // louder and quieter both start from the middle
            Arc(c, ApoLook.B("accent"), Math.Min(zero, Value), Math.Max(zero, Value));
            c.DrawEllipse(ApoLook.B("knobTop>knobLow"), new Pen(ApoLook.B(IsKeyboardFocused ? "accent" : "knobRim"), 1), Middle, Knob, Knob);
            c.DrawLine(new Pen(ApoLook.B("accent"), 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, At(Value, 7.5), At(Value, 12.5));
        }

        void To(Point p)
        {
            double x = p.X - Middle.X, y = Middle.Y - p.Y;
            if (Math.Abs(x) < 1 && Math.Abs(y) < 1) return;
            double a = Math.Atan2(y, x) * 180 / Math.PI;      // 240 at the start, falling to -60
            if (a < -90) a += 360;
            double v = Min + (240 - a) / 300 * (Max - Min);
            Set((int)Math.Round(Math.Max(Min, Math.Min(Max, v))));
        }
        public void Set(int v)
        {
            v = Math.Max(Min, Math.Min(Max, v));
            if (v == Value) return;
            Value = v;
            InvalidateVisual();
            if (Turned != null) Turned(v);
        }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Focus(); CaptureMouse(); To(e.GetPosition(this)); e.Handled = true; }
        protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) To(e.GetPosition(this)); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); e.Handled = true; }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            int by = e.Key == Key.Up || e.Key == Key.Right ? 1 : e.Key == Key.Down || e.Key == Key.Left ? -1 : e.Key == Key.PageUp ? Page : e.Key == Key.PageDown ? -Page : 0;
            if (by != 0) { Set(Value + by); e.Handled = true; }
        }
    }

    /// <summary>A number with its unit, and two little arrows.</summary>
    class ApoSpin : Border
    {
        public double Min = -100, Max = 100, Step = 0.1, Value;
        public int Places = 2;
        public bool Doubles;                              // the arrows double and halve it
        public Action<double> Turned;
        string unit = "";
        internal readonly TextBox Box;
        readonly DispatcherTimer typed = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        bool mine;

        public ApoSpin(double min, double max, int places, string unit)
        {
            Min = min; Max = max; Places = places; this.unit = unit;
            Height = 28;
            CornerRadius = new CornerRadius(7);
            BorderThickness = new Thickness(1);
            Background = ApoLook.B("field");
            Box = new TextBox { Style = ApoLook.S("BareText"), Height = 26 };
            var arrows = new Grid { Width = 17, Margin = new Thickness(0, 3, 2, 3) };
            arrows.RowDefinitions.Add(new RowDefinition()); arrows.RowDefinitions.Add(new RowDefinition());
            RepeatButton up = Arrow("M 0,3 L 3,0 L 6,3", 1), low = Arrow("M 0,0 L 3,3 L 6,0", -1);
            Grid.SetRow(low, 1);
            arrows.Children.Add(up); arrows.Children.Add(low);
            var g = new DockPanel();
            DockPanel.SetDock(arrows, Dock.Right);
            g.Children.Add(arrows); g.Children.Add(Box);
            Child = g;
            Fit();
            IsEnabledChanged += (s, e) => { Opacity = IsEnabled ? 1 : 0.4; };
            MouseEnter += (s, e) => Edge(); MouseLeave += (s, e) => Edge();
            Edge();
            typed.Tick += (s, e) => Take(false);
            Box.TextChanged += (s, e) => { if (!mine && Box.IsKeyboardFocused) { typed.Stop(); typed.Start(); } };
            Box.LostKeyboardFocus += (s, e) => { Take(true); Edge(); };
            Box.GotKeyboardFocus += (s, e) => Edge();
            Box.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { Take(true); Box.SelectAll(); e.Handled = true; }
                else if (e.Key == Key.Up || e.Key == Key.Down) { Take(false); By(e.Key == Key.Up ? 1 : -1); e.Handled = true; }
                else if (e.Key == Key.PageUp || e.Key == Key.PageDown) { Take(false); By(e.Key == Key.PageUp ? 10 : -10); e.Handled = true; }
                else if (e.Key == Key.Escape) { typed.Stop(); Write(); }
            };
        }
        void Edge() { BorderBrush = ApoLook.B(Box.IsKeyboardFocused ? "accent" : IsMouseOver ? "hotLine" : "line"); }

        RepeatButton Arrow(string shape, int by)
        {
            var b = new RepeatButton { Focusable = false, Delay = 350, Interval = 40, Cursor = Cursors.Hand };
            var t = new ControlTemplate(typeof(RepeatButton));
            var face = new FrameworkElementFactory(typeof(Border), "f");
            face.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            face.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
            var p = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path), "p");
            p.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse(shape));
            p.SetValue(System.Windows.Shapes.Shape.StrokeProperty, ApoLook.B("faint"));
            p.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, 1.2);
            p.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            p.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            face.AppendChild(p);
            t.VisualTree = face;
            var hot = new Trigger { Property = IsMouseOverProperty, Value = true }; hot.Setters.Add(new Setter(Border.BackgroundProperty, ApoLook.B("hover"), "f")); hot.Setters.Add(new Setter(System.Windows.Shapes.Shape.StrokeProperty, ApoLook.B("ink"), "p"));
            var down = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true }; down.Setters.Add(new Setter(Border.BackgroundProperty, ApoLook.B("on"), "f"));
            t.Triggers.Add(hot); t.Triggers.Add(down);
            b.Template = t;
            int held = 0;
            DateTime last = DateTime.MinValue;
            b.Click += (s, e) =>
            {
                // held down for a while: it goes faster, but never past a round number's worth at once
                held = (DateTime.UtcNow - last).TotalMilliseconds < 150 ? held + 1 : 0;
                last = DateTime.UtcNow;
                By(by * (held > 90 ? 20 : held > 50 ? 10 : held > 25 ? 4 : 1));
            };
            return b;
        }

        void Fit() { MinWidth = Math.Ceiling(Math.Max(ApoLook.Wide(Say(Min)), ApoLook.Wide(Say(Max)))) + 31; }
        string Say(double v) { return v.ToString("F" + Places, ApoLine.Inv) + unit; }
        public void Unit(string u) { if (unit == u) return; unit = u; Fit(); Write(); }
        public void Decimals(int n) { Places = n; Write(); }
        void Write() { mine = true; Box.Text = Say(Value); mine = false; }

        /// <summary>Shows a value without telling anyone.</summary>
        public void Show(double v) { Value = Math.Round(Math.Max(Min, Math.Min(Max, v)), Places); typed.Stop(); Write(); }

        public void Set(double v)
        {
            double was = Value;
            Show(v);
            if (Value != was && Turned != null) Turned(Value);
        }
        void By(int steps)
        {
            if (Doubles) { double v = Value; for (int i = Math.Abs(steps); i > 0; i--) v = steps > 0 ? v * 2 : v / 2; Set(Math.Round(v)); return; }
            Set(Value + steps * Step);
        }
        void Take(bool tidy)
        {
            typed.Stop();
            double v;
            if (ApoLine.Number(Box.Text.Replace(',', '.'), out v) && Math.Round(v, Places) != Value)
            {
                v = Math.Round(Math.Max(Min, Math.Min(Max, v)), Places);
                bool other = v != Value;
                Value = v;
                if (other && Turned != null) Turned(v);
            }
            if (tidy) Write();
        }
    }
}
