using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

using Path = System.IO.Path;

namespace Sovereign
{
    /// <summary>One line of a set, as a card: its number, its switch, what the line is about, and at the end add, edit as text and remove.</summary>
    class ApoRow : Grid
    {
        public readonly ApoEditor Ed;
        public string Text;
        public ApoPower Power;
        internal ApoLine Line;
        internal FrameworkElement Body;                   // the dials and fields, or null for a line of plain words
        internal Action Follow;                           // the channels or the file before it changed
        internal readonly Button PlusBtn, MinusBtn, TextBtn;
        internal TextBox Raw;                             // the line as text, while it's being edited that way
        readonly Grid holder = new Grid();
        readonly TextBlock number = new TextBlock { FontSize = 11.5, Foreground = ApoLook.B("faint"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, Gap), IsHitTestVisible = false };
        readonly Border tools;
        readonly StackPanel row;
        readonly TranslateTransform along = new TranslateTransform();
        internal const double Gap = 6;                    // between two cards; it belongs to the upper one
        int at = -1;
        bool picked, focused;

        public ApoRow(ApoEditor ed, int at, string text)
        {
            Ed = ed; Text = text;
            Background = Brushes.Transparent;
            MinHeight = 38 + Gap;
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            PlusBtn = Plain("plus", "Add a line here", 26, 26);
            TextBtn = Plain("edit", "Edit this line as text", 26, 26);
            MinusBtn = Plain("minus", "Remove this line", 26, 26);
            PlusBtn.Click += (s, e) => Ed.AddMenu(PlusBtn, line => Ed.Insert(At, new[] { line })).IsOpen = true;
            MinusBtn.Click += (s, e) => Ed.RemoveRow(this);
            TextBtn.Click += (s, e) => EditText(Raw == null);
            row = new StackPanel();
            foreach (var b in new[] { PlusBtn, TextBtn, MinusBtn }) { b.Style = ApoLook.S("RowButton"); row.Children.Add(b); }
            tools = new Border { Child = row, CornerRadius = new CornerRadius(7), Padding = new Thickness(1), Margin = new Thickness(8, 0, 7, Gap), VerticalAlignment = VerticalAlignment.Center, RenderTransform = along };
            SetColumn(tools, 2);
            SetColumn(holder, 1);
            holder.Margin = new Thickness(0, 5, 0, 5 + Gap);
            Children.Add(number);
            Children.Add(holder);
            Children.Add(tools);
            At = at;
            Build();
            SizeChanged += (s, e) => Pin();
            MouseEnter += (s, e) => InvalidateVisual();
            MouseLeave += (s, e) => InvalidateVisual();
        }

        /// <summary>A little button that's only a picture until the pointer is on it.</summary>
        internal static Button Plain(string icon, string tip, double w, double h)
        {
            var b = new Button { Style = ApoLook.S("FlatButton"), Content = ApoLook.Icon(icon, 15), Width = w, Height = h, ToolTip = tip, Focusable = false };
            AutomationProperties.SetName(b, tip);
            return b;
        }

        public int At
        {
            get { return at; }
            set
            {
                if (at == value) return;
                at = value;
                number.Text = (at + 1).ToString();
                ColumnDefinitions[0].Width = new GridLength(at > 998 ? 42 : 32);
                AutomationProperties.SetName(this, "Line " + (at + 1));
            }
        }
        public void Look(bool picked, bool focused)
        {
            if (this.picked == picked && this.focused == focused) return;
            this.picked = picked; this.focused = focused;
            number.Foreground = ApoLook.B(picked ? "ink" : "faint");
            InvalidateVisual();
        }
        internal bool Picked { get { return picked; } }

        /// <summary>A line wider than the page: its buttons stay where they can be seen.</summary>
        internal void Pin()
        {
            double over = ActualWidth - Ed.scroll.ViewportWidth, off = over > 1 && Ed.scroll.ViewportWidth > 0 ? Ed.scroll.HorizontalOffset - over : 0;
            if (along.X == off) return;
            along.X = off;
            tools.Background = off < -1 ? ApoLook.B("pop") : null;
        }

        protected override void OnRender(DrawingContext c)
        {
            double w = ActualWidth, h = ActualHeight;
            c.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            var all = new Rect(0.5, 0.5, Math.Max(1, w - 1), Math.Max(1, h - Gap - 1));
            c.DrawRoundedRectangle(ApoLook.B(picked || IsMouseOver ? "cardHot" : "card"), new Pen(ApoLook.B(picked ? focused ? "accent" : "hotLine" : "glass"), 1), all, 10, 10);
        }

        // ------------------------------------------------------------ what's in it
        void Build()
        {
            holder.Children.Clear();
            Raw = null; Follow = null; Power = null;
            Line = ApoLine.Of(Text);
            Body = null;
            try { Body = ApoParts.Of(this, Line); }
            catch (Exception ex) { Log.Write("A line couldn't be shown as more than text: " + ex.Message); }
            row.Orientation = Body != null && (Body.Height >= 60 || Body is ApoStretch) ? Orientation.Vertical : Orientation.Horizontal;      // high cards: above each other
            if (Body == null)
            {
                // plain words: a line of the user's own, or one Sovereign only passes on
                string s = Text.Length > 600 ? Text.Substring(0, 600) + "..." : Text;
                var t = ApoLook.T(s, "dim");
                t.TextTrimming = TextTrimming.CharacterEllipsis;
                if (Text.Length > 60) t.ToolTip = s;
                holder.Children.Add(t);
                return;
            }
            var line = new DockPanel();
            Power = new ApoPower { On = Line.On, Margin = new Thickness(0, 0, 11, 0) };
            Power.Turned = on =>
            {
                Line.On = on;
                Body.IsEnabled = on;
                string raw = Text;
                if (on) { int hash = raw.IndexOf('#'); raw = hash < 0 ? raw : raw.Substring(0, hash) + raw.Substring(hash + 1).TrimStart(' ', '\t'); }
                else raw = "# " + raw;
                Ed.Say(this, raw, false, null);
            };
            line.Children.Add(Power);
            Body.IsEnabled = Line.On;
            Body.VerticalAlignment = VerticalAlignment.Center;
            Body.HorizontalAlignment = Body is ApoStretch ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
            line.Children.Add(Body);
            holder.Children.Add(line);
        }

        /// <summary>The line says something else after the colon now.</summary>
        internal void Change(string value, object same) { Line.Value = value; Ed.Say(this, ApoLine.Text(Line.On, Line.Command, value), false, same); }

        /// <summary>The whole line as text, to type in. Enter takes it, Esc leaves it as it was.</summary>
        public void EditText(bool on)
        {
            if (!on) { if (Raw != null) Take(true); return; }
            if (Raw != null) return;
            holder.Children.Clear();
            var box = Raw = new TextBox { Text = Text, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(box, "Line " + (at + 1) + " as text");
            box.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { Take(true); Ed.Focus(); e.Handled = true; }
                else if (e.Key == Key.Escape) { Take(false); Ed.Focus(); e.Handled = true; }
            };
            box.LostKeyboardFocus += (s, e) => { if (!(e.NewFocus is ContextMenu)) Take(true); };
            holder.Children.Add(box);
            box.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
        }
        void Take(bool yes)
        {
            if (Raw == null) return;
            string now = Raw.Text;
            Raw = null;
            if (yes && now != Text) Ed.Say(this, now, true, null);
            else Build();
        }

        // ------------------------------------------------------------ picking and dragging
        Point from;
        bool drag;
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (e.Handled) return;
            e.Handled = true;
            if (e.ClickCount == 2 && Body == null && Raw == null) { EditText(true); return; }
            Ed.Press(this);
            from = e.GetPosition(Ed);
            drag = false;
            CaptureMouse();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool onNumber = e.GetPosition(this).X < ColumnDefinitions[0].ActualWidth;
            Cursor = onNumber || drag ? Cursors.Hand : null;
            if (!IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed) return;
            Point p = e.GetPosition(Ed);
            if (!drag && Math.Abs(p.Y - from.Y) < 6) return;
            drag = true;
            Ed.Dragged(e);
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!IsMouseCaptured) return;
            bool was = drag;
            drag = false;
            ReleaseMouseCapture();
            if (was) Ed.Dropped(true);
            else if (Keyboard.Modifiers == ModifierKeys.None) { Ed.picked.Clear(); Ed.picked.Add(this); Ed.Mark(); }
            e.Handled = true;
        }
        protected override void OnLostMouseCapture(MouseEventArgs e) { if (drag) { drag = false; Ed.Dropped(false); } }
        protected override void OnMouseRightButtonDown(MouseButtonEventArgs e) { if (!picked) Ed.Press(this); }
    }

    /// <summary>A part that takes all the width there is.</summary>
    class ApoStretch : Grid { }

    /// <summary>A text field as wide as what's in it.</summary>
    class ApoField : TextBox
    {
        string was;
        public Action<string> Done;
        public double Least = 60, Most = 900;
        public ApoField(string text)
        {
            SetResourceReference(StyleProperty, typeof(TextBox));
            Text = text;
            was = text;
            Fit();
        }
        protected override void OnTextChanged(TextChangedEventArgs e) { base.OnTextChanged(e); Fit(); }
        void Fit() { Width = Math.Min(Most, Math.Max(Least, Math.Ceiling(ApoLook.Wide(Text)) + 20)); }
        void Take() { if (Text == was) return; was = Text; if (Done != null) Done(Text); }
        public void Put(string s) { Text = s; Take(); }
        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); Take(); }
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { Take(); e.Handled = true; }
            else if (e.Key == Key.Escape) { Text = was; e.Handled = true; }
            base.OnPreviewKeyDown(e);
        }
    }

    /// <summary>What stands in a row, for every kind of line.</summary>
    static class ApoParts
    {
        /// <summary>The dials and fields for a line, or null when it's only words.</summary>
        public static FrameworkElement Of(ApoRow r, ApoLine l)
        {
            string v = l.Value;
            switch (l.Command)
            {
                case "Include": return Include(r, v.Trim());
                case "Preamp": return ApoLine.Preamp(v) == null ? null : Preamp(r, ApoLine.Preamp(v).Value);
                case "Delay": bool s; var d = ApoLine.Delay(v, out s); return d == null ? null : Delay(r, d.Value, s);
                case "VSTPlugin": return Plugin(r, ApoPlugin.Of(v));
                case "Channel": return Channel(r, v);
                case "Device": return Device(r, v.Trim());
                case "Stage": return Stage(r, v);
                case "Copy": return new ApoCopy(r, v);
                case "GraphicEQ": return GraphicEq(r, v);
                case "Convolution": return Convolution(r, v.Trim());
                case "LoudnessCorrection": return Loudness(r, v);
            }
            var band = ApoBand.Of(l.Command, v);
            return band == null ? null : Band(r, band);
        }

        // ---- small pieces
        /// <summary>What the line is, in front of its dials; as wide on every card, so they stand under each other.</summary>
        static TextBlock Name(string s) { var t = ApoLook.T(s); t.FontWeight = FontWeights.SemiBold; t.FontSize = 13; t.MinWidth = 84; t.Margin = new Thickness(0, 0, 10, 0); return t; }
        static TextBlock L(string s, double right = 6) { var t = ApoLook.T(s, "dim"); t.Margin = new Thickness(0, 0, right, 0); return t; }
        static StackPanel Side(params UIElement[] e) { var p = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var x in e) p.Children.Add(x); return p; }
        static Button Pic(string icon, string tip, Action act)
        {
            var b = new Button { Width = 30, Padding = new Thickness(0), Content = ApoLook.Icon(icon), Foreground = ApoLook.B("dim"), ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(b, tip);
            b.Click += (s, e) => act();
            return b;
        }
        static Button Btn(string text, Action act) { var b = new Button { Content = text }; AutomationProperties.SetName(b, text); b.Click += (s, e) => act(); return b; }

        /// <summary>A dial, and next to it two things above each other.</summary>
        static void Dial(Grid g, ApoDial dial, FrameworkElement over, FrameworkElement under)
        {
            int c = g.ColumnDefinitions.Count;
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DialWide) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            dial.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(dial, c); Grid.SetRowSpan(dial, 2);
            Grid.SetColumn(over, c + 1); Grid.SetColumn(under, c + 1); Grid.SetRow(under, 1);
            over.VerticalAlignment = under.VerticalAlignment = VerticalAlignment.Center;
            if (over is TextBlock) ((TextBlock)over).Foreground = ApoLook.B("dim");
            if (under is ApoSpin) { under.HorizontalAlignment = HorizontalAlignment.Left; if (!(over is TextBlock)) under.HorizontalAlignment = HorizontalAlignment.Stretch; }
            foreach (UIElement e in new UIElement[] { dial, over, under }) g.Children.Add(e);
        }
        const double DialWide = 68, Apart = 6;
        static Grid TwoRows() { var g = new Grid { Height = 62 }; g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition()); return g; }
        static void First(Grid g, FrameworkElement e, double gap)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(e, g.ColumnDefinitions.Count - 1); Grid.SetRowSpan(e, 2);
            e.VerticalAlignment = VerticalAlignment.Center;
            e.Margin = new Thickness(0, 0, gap, 0);
            g.Children.Add(e);
        }
        static void Space(Grid g, double w) { g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) }); }
        internal static ApoCombo Pick(string name, params string[] items)
        {
            var c = new ApoCombo();
            AutomationProperties.SetName(c, name);
            Fill(c, items, 0);
            return c;
        }
        static void Fill(ApoCombo c, string[] items, int at)
        {
            c.Put(items, at);
            c.MinWidth = Math.Max(c.MinWidth, Math.Ceiling(items.Max(i => ApoLook.Wide(i))) + 34);
            c.IsEnabled = items.Length > 1;
        }
        static ApoSpin Spin(string name, double min, double max, int places, string unit, double step = 1)
        {
            var s = new ApoSpin(min, max, places, unit) { Step = step };
            AutomationProperties.SetName(s, name); AutomationProperties.SetName(s.Box, name);
            return s;
        }

        // ---- Include
        static FrameworkElement Include(ApoRow r, string file)
        {
            var field = new ApoField(file);
            AutomationProperties.SetName(field, "Include");
            var wrong = ApoLook.T("", "error");
            wrong.Margin = new Thickness(8, 0, 0, 0);
            Func<string> full = () => field.Text.Trim() == "" ? "" : Path.Combine(Home(r), field.Text.Trim());
            Action check = () => { try { wrong.Text = full() == "" ? "No file selected" : File.Exists(full()) ? "" : "File not found"; } catch { wrong.Text = "File not found"; } };
            field.Done = s => { check(); r.Change(s, null); };
            r.Follow = check;
            var open = Pic("open", "Select file", () =>
            {
                string now = full();
                var d = new Microsoft.Win32.OpenFileDialog { Title = "Include file", Filter = "Set files (*.txt)|*.txt", InitialDirectory = now != "" && Directory.Exists(Path.GetDirectoryName(now)) ? Path.GetDirectoryName(now) : Home(r), FileName = now != "" ? Path.GetFileName(now) : "" };
                if (d.ShowDialog(Window.GetWindow(r)) == true) field.Put(Near(d.FileName, Home(r)));
            });
            var go = Pic("up", "Open file in editor", () => { string f = full(); if (f != "" && File.Exists(f)) r.Ed.Open(f); });
            check();
            var p = Side(Name("Include"), field, open, go, wrong);
            open.Margin = go.Margin = new Thickness(6, 0, 0, 0);
            foreach (FrameworkElement e in p.Children) e.VerticalAlignment = VerticalAlignment.Center;
            return p;
        }
        static string Home(ApoRow r) { var f = r.Ed.S.Now; return f != null && f.At != null ? Path.GetDirectoryName(f.At) : r.Ed.S.Folder; }
        /// <summary>A path as seen from a folder; the whole path when it's more than one folder up.</summary>
        internal static string Near(string path, string home) { return ApoPlugin.Short(path, home); }

        // ---- Preamp, Delay
        static FrameworkElement Preamp(ApoRow r, double db)
        {
            var g = TwoRows();
            First(g, Name("Preamp"), 8);
            var dial = new ApoDial { Min = -200, Max = 200, Page = 20 };
            var spin = Spin("Gain", -100, 100, 2, " dB", 0.1);
            Dial(g, dial, ApoLook.T("Gain"), spin);
            AutomationProperties.SetName(dial, "Preamplification");
            dial.Show(db / 0.1); spin.Show(db);
            dial.Turned = v => spin.Set(v * 0.1);
            spin.Turned = v => { dial.Show(v / 0.1); r.Change(ApoLine.Num(v) + " dB", spin); };
            return g;
        }

        static double OfLog(double v, double min, double max) { return v <= 0 ? 0 : 1000 * Math.Log(v / min) / Math.Log(max / min); }
        static double ToLog(double d, double min, double max) { return Math.Pow(max / min, d / 1000) * min; }

        static FrameworkElement Delay(ApoRow r, double time, bool samples)
        {
            var g = TwoRows();
            First(g, Name("Delay"), 8);
            var dial = new ApoDial { Min = 0, Max = 1000, Page = 10 };
            var unit = Pick("Unit", "Time", "Samples");
            var spin = Spin("Delay", 0, 1000000, samples ? 0 : 2, samples ? " samples" : " ms");
            Dial(g, dial, unit, spin);
            AutomationProperties.SetName(dial, "Delay");
            unit.SelectedIndex = samples ? 1 : 0;
            dial.Show(OfLog(time, 1, 10000)); spin.Show(time);
            Action say = () => r.Change(ApoLine.Num(spin.Value) + (unit.SelectedIndex == 1 ? " samples" : " ms"), spin);
            dial.Turned = v => spin.Set(ToLog(v, 1, 10000));
            spin.Turned = v => { dial.Show(OfLog(v, 1, 10000)); say(); };
            unit.SelectionChanged += (s, e) => { if (unit.SelectedItem == null) return; bool n = unit.SelectedIndex == 1; spin.Unit(n ? " samples" : " ms"); spin.Decimals(n ? 0 : 2); spin.Show(spin.Value); say(); };
            return g;
        }

        // ---- Filter
        static readonly string[] Shapes = { "Peaking", "Low pass", "High pass", "Band pass", "Low shelf", "High shelf", "Notch", "All pass" };
        static int Family(ApoShape s) { return s == ApoShape.LowPass || s == ApoShape.HighPass || s == ApoShape.BandPass ? 1 : s == ApoShape.LowShelf || s == ApoShape.HighShelf ? 2 : (int)s + 10; }
        /// <summary>How wide it can be given: F fixed, S slope, Q, B octaves.</summary>
        static string Modes(ApoShape s, bool corner) { return Family(s) == 2 ? corner ? "SQ" : "FSQ" : s == ApoShape.Peaking ? "QB" : s == ApoShape.AllPass ? "Q" : "FQ"; }

        static FrameworkElement Band(ApoRow r, ApoBand b)
        {
            var g = TwoRows();
            var type = Pick("Filter", Shapes);
            type.SelectedIndex = (int)b.Shape;
            type.MinWidth = 94;                          // as wide as the names on the other cards
            First(g, type, 8);
            ApoDial fd = new ApoDial { Max = 1000 }, gd = new ApoDial { Min = -200, Max = 200, Page = 20 }, qd = new ApoDial { Max = 1000 };
            ApoCombo fc = Pick("Kind of frequency", "Center freq.", "Corner freq."), qc = Pick("Kind of width", "Fixed Q", "Fixed S", "Slope", "Q factor", "Bandwidth");
            ApoSpin fs = Spin("Frequency", 0.01, 99999.99, 2, " Hz"), gs = Spin("Gain", -199.99, 199.99, 2, " dB"), qs = Spin("Width", 0.0001, 999.9999, 4, "", 0.1);
            var gl = ApoLook.T("Gain");
            var fl = ApoLook.T("Frequency", "dim");
            var what = new Grid();                       // a choice only where there is one
            what.Children.Add(fl); what.Children.Add(fc);
            Dial(g, fd, what, fs); Space(g, Apart);
            int gainAt = g.ColumnDefinitions.Count;
            Dial(g, gd, gl, gs); Space(g, Apart);
            Dial(g, qd, qc, qs);
            AutomationProperties.SetName(fd, "Frequency"); AutomationProperties.SetName(gd, "Gain"); AutomationProperties.SetName(qd, "Width");
            const double qMin = 0.3333, qMax = 33.3333;

            bool corner = b.Family() == 2 ? b.Corner : Family(b.Shape) == 1 && b.Shape != ApoShape.BandPass;
            char mode = b.Shape == ApoShape.Peaking ? (b.IsWidth ? 'B' : 'Q') : b.Pass ? (Math.Abs(b.Width - ApoBand.Root) < 1e-9 ? 'F' : 'Q')
                : b.Shelf ? (b.IsWidth ? (b.Width == 0.9 && !b.Corner ? 'F' : 'S') : 'Q') : b.Shape == ApoShape.Notch && b.Width == 30 ? 'F' : 'Q';
            ApoShape shape = b.Shape;
            bool mine = false;

            Action kinds = () =>                         // which ways there are for this shape, and which one is chosen
            {
                mine = true;
                bool shelf = Family(shape) == 2;
                fc.SelectedIndex = corner ? 1 : 0;
                fc.Visibility = shelf ? Visibility.Visible : Visibility.Collapsed;
                fl.Visibility = shelf ? Visibility.Collapsed : Visibility.Visible;
                string m = Modes(shape, corner);
                Fill(qc, m.Select(x => x == 'F' ? (shelf ? "Fixed S" : "Fixed Q") : x == 'S' ? "Slope" : x == 'Q' ? "Q factor" : "Bandwidth").ToArray(), Math.Max(0, m.IndexOf(mode)));
                qs.Unit(mode == 'B' ? " Oct" : mode == 'S' ? " dB/Oct" : "");
                qd.IsEnabled = qs.IsEnabled = mode != 'F';
                bool gain = shelf || shape == ApoShape.Peaking;
                gd.Visibility = gl.Visibility = gs.Visibility = gain ? Visibility.Visible : Visibility.Collapsed;
                g.ColumnDefinitions[gainAt].Width = new GridLength(gain ? DialWide : 0);
                g.ColumnDefinitions[gainAt + 2].Width = new GridLength(gain ? Apart : 0);
                mine = false;
            };
            Action<object> say = same =>
            {
                string n = ApoLine.Num(qs.Value), s = "ON ";
                bool shelf = Family(shape) == 2, gain = shelf || shape == ApoShape.Peaking, plain = mode == 'F';
                switch (shape)
                {
                    case ApoShape.Peaking: s += "PK"; break;
                    case ApoShape.LowPass: s += plain ? "LP" : "LPQ"; break;
                    case ApoShape.HighPass: s += plain ? "HP" : "HPQ"; break;
                    case ApoShape.BandPass: s += "BP"; break;
                    case ApoShape.LowShelf: s += !corner && !plain ? "LSC" : "LS"; break;
                    case ApoShape.HighShelf: s += !corner && !plain ? "HSC" : "HS"; break;
                    case ApoShape.Notch: s += "NO"; break;
                    default: s += "AP"; break;
                }
                if (mode == 'S') s += " " + n + " dB";
                s += " Fc " + ApoLine.Num(fs.Value) + " Hz";
                if (gain) s += " Gain " + ApoLine.Num(gs.Value) + " dB";
                if (mode == 'Q') s += " Q " + n; else if (mode == 'B') s += " BW Oct " + n;
                r.Change(s, same);
            };
            Action<double> width = v => { qs.Show(v); qd.Show(OfLog(qs.Value, qMin, qMax)); };

            fs.Show(b.Freq); fd.Show(OfLog(fs.Value, 20, 20000));
            gs.Show(b.Gain); gd.Show(gs.Value / 0.1);
            width(mode == 'S' ? b.Width * 12 : b.Width);
            kinds();

            fd.Turned = v => fs.Set(ToLog(v, 20, 20000));
            fs.Turned = v => { fd.Show(OfLog(v, 20, 20000)); say(fs); };
            gd.Turned = v => gs.Set(v * 0.1);
            gs.Turned = v => { gd.Show(v / 0.1); say(gs); };
            qd.Turned = v => qs.Set(ToLog(v, qMin, qMax));
            qs.Turned = v => { qd.Show(OfLog(v, qMin, qMax)); say(qs); };

            Action<char> to = next =>                     // the same width, said another way
            {
                double v = qs.Value, gain = gs.Value, q;
                bool shelf = Family(shape) == 2;
                if (next == 'F') v = shelf ? 0.9 : shape == ApoShape.Notch ? 30 : ApoBand.Root;
                else if (shelf)
                {
                    double slope = mode == 'F' ? 0.9 : mode == 'S' ? v / 12 : ApoBand.SlopeOfQ(v, gain);
                    if (next == 'S') v = slope * 12; else if (mode != 'Q') v = ApoBand.QOfSlope(slope, gain);
                }
                else if (mode == 'B' && next == 'Q') v = ApoBand.QOfOctaves(v);
                else if (mode == 'Q' && next == 'B') { q = v; v = ApoBand.OctavesOfQ(q); }
                mode = next;
                if (double.IsNaN(v) || double.IsInfinity(v) || v <= 0) v = shelf ? (next == 'S' ? 12 : ApoBand.Root) : 1;
                width(v);
            };
            type.SelectionChanged += (s, e) =>
            {
                if (type.SelectedIndex < 0) return;
                var next = (ApoShape)type.SelectedIndex;
                bool same = Family(next) == Family(shape);
                shape = next;
                if (!same) corner = shape == ApoShape.LowPass || shape == ApoShape.HighPass;
                else if (Family(shape) == 1) corner = shape != ApoShape.BandPass;
                string m = Modes(shape, corner);
                if (!same || m.IndexOf(mode) < 0)
                {
                    mode = m[0];
                    width(mode == 'F' ? (Family(shape) == 2 ? 0.9 : shape == ApoShape.Notch ? 30 : ApoBand.Root) : 10);
                }
                kinds(); say(null);
            };
            fc.SelectionChanged += (s, e) =>
            {
                if (mine || fc.SelectedIndex < 0 || Family(shape) != 2) return;
                bool next = fc.SelectedIndex == 1;
                if (next == corner) return;
                double slope = mode == 'F' ? 0.9 : mode == 'S' ? qs.Value / 12 : ApoBand.SlopeOfQ(qs.Value, gs.Value), up = ApoBand.CornerToMiddle(gs.Value, slope);
                corner = next;
                if (corner && mode == 'F') { mode = 'S'; width(0.9 * 12); }
                double f = !corner == (shape == ApoShape.LowShelf) ? fs.Value * up : fs.Value / up;
                if (!double.IsNaN(f) && !double.IsInfinity(f)) { fs.Show(f); fd.Show(OfLog(fs.Value, 20, 20000)); }
                kinds(); say(null);
            };
            qc.SelectionChanged += (s, e) =>
            {
                if (mine || qc.SelectedIndex < 0) return;
                char next = Modes(shape, corner)[qc.SelectedIndex];
                if (next == mode) return;
                to(next); kinds(); say(null);
            };
            return g;
        }
        static int Family(this ApoBand b) { return Family(b.Shape); }

        // ---- VST plugin
        static FrameworkElement Plugin(ApoRow r, ApoPlugin p)
        {
            var field = new ApoField(p.Library) { Most = 230 };
            AutomationProperties.SetName(field, "VST plugin");
            var name = ApoLook.T("");
            name.FontWeight = FontWeights.SemiBold; name.FontSize = 13;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            field.TextChanged += (s, e) => field.ToolTip = field.Text;
            field.ToolTip = p.Library;
            Func<string> full = () => ApoPlugin.FullPath(field.Text.Trim(), r.Ed.S.Plugins);
            Button panel = null;
            bool fine = false;
            Action dress = () => name.Foreground = ApoLook.B(!r.Line.On ? "faint" : fine ? "ink" : "error");
            Action look = () =>
            {
                string file = full();
                fine = false;
                name.Text = file == "" ? "No file selected." : !File.Exists(file) ? "File not found." : "";
                name.ToolTip = null;
                dress();
                if (panel != null) panel.IsEnabled = name.Text == "";
                if (name.Text != "") return;
                name.Text = Path.GetFileNameWithoutExtension(file);
                fine = true;
                dress();
                PluginHost.Name(file, (title, wrong) => r.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (full() != file) return;
                    fine = wrong == null;
                    name.Text = wrong ?? (string.IsNullOrEmpty(title) ? Path.GetFileNameWithoutExtension(file) : title);
                    if (wrong != null) name.ToolTip = wrong;
                    if (panel != null) panel.IsEnabled = wrong == null;
                    dress();
                })));
            };
            field.Done = s =>
            {
                p.Library = s.Trim(); p.Chunk = ""; p.Knobs.Clear();     // another plugin can't read this one's settings
                r.Change(p.ToString(), null);
                look();
            };
            var open = Pic("open", "Select file", () =>
            {
                string now = full(), dir = now == "" ? r.Ed.S.Plugins : Path.GetDirectoryName(now);
                var d = new Microsoft.Win32.OpenFileDialog { Title = "Select VST plugin", Filter = "VST plugins (*.dll)|*.dll", InitialDirectory = Directory.Exists(dir) ? dir : r.Ed.S.Plugins, FileName = now == "" ? "" : Path.GetFileName(now) };
                if (d.ShowDialog(Window.GetWindow(r)) == true) field.Put(ApoPlugin.Short(d.FileName, r.Ed.S.Plugins));
            });
            open.Margin = new Thickness(6, 0, 6, 0);

            Button opt = null;
            Action list = () =>
            {
                var c = r.Ed.PopUp(opt);
                c.Items.Add(ApoEditor.Item("Embed panel (not possible in Sovereign)", null, null, null, false));
                c.Items.Add(ApoEditor.MenuLine());
                c.Items.Add(ApoEditor.Item("Show its file", null, null, () => Core.Open(Path.GetDirectoryName(full())), File.Exists(full())));
                c.Items.Add(ApoEditor.Item("Back to how the plugin starts", null, null, () => { p.Chunk = ""; p.Knobs.Clear(); r.Change(p.ToString(), null); }, p.Chunk != "" || p.Knobs.Count > 0));
                c.IsOpen = true;
            };
            opt = Pic("more", "Options", list);
            opt.Margin = new Thickness(6, 0, 0, 0);

            panel = Btn("Open panel", () =>
            {
                string file = full();
                r.Ed.OpenPanel(r, file, p.ToString(), value =>
                {
                    if (full() != file) return;
                    var n = ApoPlugin.Of(value);
                    if (n.Chunk == p.Chunk && n.Knobs.SequenceEqual(p.Knobs)) return;
                    p.Chunk = n.Chunk; p.Knobs = n.Knobs;
                    r.Change(p.ToString(), panel);
                });
            });
            // which one it is, then where it is
            var words = new StackPanel { Width = 176, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(name);
            var g = Side(words, field, open, panel, opt);
            g.IsEnabledChanged += (s, e) => dress();
            look();
            return g;
        }

        // ---- Channel
        static FrameworkElement Channel(ApoRow r, string value)
        {
            var now = value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Select(w => w.ToUpperInvariant()).ToList();
            var tiles = new ApoTiles { Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            Action show = () =>
            {
                var all = r.Ed.ChannelsAt(r);
                var names = all.Concat(new[] { "ALL" }).ToList();
                var on = new HashSet<string>();
                foreach (string c in now)
                {
                    int i = c == "ALL" ? names.Count - 1 : ApoDevice.Find(c, all);
                    string n = i >= 0 ? names[i] : c;
                    if (i < 0 && !names.Contains(c)) names.Add(c);
                    on.Add(n);
                }
                tiles.Put(names, on);
            };
            r.Follow = show;
            Action<IEnumerable<string>> say = l => { now = l.ToList(); show(); r.Change(string.Join(" ", now), null); };
            tiles.Turned = on => say(tiles.Names.Where(on.Contains));
            var change = Btn("Change", () =>
            {
                var d = new ApoChoice(r, "Channel selection", "Select all channels", now.Contains("ALL"));
                var boxes = new List<CheckBox>();
                var all = r.Ed.ChannelsAt(r);
                foreach (string n in new[] { "L", "R", "C", "LFE", "RL", "RR", "RC", "SL", "SR" }.Concat(all).Concat(now.Where(c => c != "ALL" && ApoDevice.Find(c, all) < 0)).Distinct())
                {
                    string said = Long(n);
                    var b = new CheckBox { Content = said == null ? n : n + " (" + said + ")", Tag = n, IsChecked = now.Any(c => c == n || ApoDevice.Find(c, all) >= 0 && all[ApoDevice.Find(c, all)] == n), Margin = new Thickness(0, 4, 0, 4) };
                    boxes.Add(b);
                }
                d.Fill(boxes, "Another channel:");
                if (d.ShowDialog() != true) return;
                say(d.All ? new[] { "ALL" } : boxes.Where(b => b.IsChecked == true).Select(b => (string)b.Tag).Concat(d.More.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(w => w.ToUpperInvariant())).Distinct());
            });
            show();
            return Side(Name("Channels"), tiles, change);
        }
        static string Long(string n)
        {
            switch (n) { case "L": return "Left"; case "R": return "Right"; case "C": return "Center"; case "LFE": return "Subwoofer"; case "RL": return "Rear left"; case "RR": return "Rear right"; case "RC": return "Rear center"; case "SL": return "Side left"; case "SR": return "Side right"; }
            return null;
        }

        // ---- Device
        static FrameworkElement Device(ApoRow r, string value)
        {
            var table = new Grid { Margin = new Thickness(10, 4, 0, 4) };
            var box = new Border { Background = ApoLook.B("field"), BorderBrush = ApoLook.B("soft"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 8, 0), MinHeight = 28, VerticalAlignment = VerticalAlignment.Center, Child = table };
            var none = ApoLook.T("", "error"); none.Margin = new Thickness(0, 0, 10, 0);
            Action show = () =>
            {
                table.Children.Clear(); table.RowDefinitions.Clear(); table.ColumnDefinitions.Clear();
                var rows = new List<string[]>();
                if (value.Trim().ToLowerInvariant() == "all") rows.Add(new[] { "All devices" });
                else
                {
                    var hit = r.Ed.devices.Where(d => d.Matches(value)).ToList();
                    if (hit.Any(d => d.Has)) hit = hit.Where(d => d.Has).ToList();
                    rows.AddRange(hit.Select(d => new[] { d.Capture ? "Capture" : "Playback", d.Connection, d.Name, d.Has ? "APO installed" : "APO not installed" }));
                }
                none.Text = rows.Count == 0 ? "No device matched \"" + value + "\"" : "";
                box.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
                for (int i = 0; i < 4; i++) table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                foreach (var line in rows)
                {
                    table.RowDefinitions.Add(new RowDefinition { Height = new GridLength(18) });
                    for (int i = 0; i < line.Length; i++) { var t = ApoLook.T(line[i]); t.Margin = new Thickness(0, 0, 14, 0); Grid.SetColumn(t, i); Grid.SetRow(t, table.RowDefinitions.Count - 1); table.Children.Add(t); }
                }
            };
            r.Follow = show;
            var change = Btn("Change", () =>
            {
                var d = new ApoChoice(r, "Device selection", "Select all devices", value.Trim().ToLowerInvariant() == "all");
                var boxes = new List<CheckBox>();
                var heads = new Dictionary<int, string>();
                foreach (bool capture in new[] { false, true })
                {
                    heads[boxes.Count] = capture ? "Capture devices" : "Playback devices";
                    foreach (var one in r.Ed.devices.Where(x => x.Capture == capture)) boxes.Add(new CheckBox { Content = one.Title + (one.Has ? "" : "   (APO not installed)"), Tag = one.Full, Opacity = one.Has ? 1 : 0.55, IsChecked = one.Matches(value), Margin = new Thickness(0, 4, 0, 4) });
                }
                d.Fill(boxes, null, heads);
                if (d.ShowDialog() != true) return;
                var picked = boxes.Where(b => b.IsChecked == true).Select(b => (string)b.Tag).ToList();
                if (!d.All && picked.Count == 0) return;
                value = d.All ? "all" : string.Join("; ", picked);
                show();
                r.Change(value, null);
            });
            change.VerticalAlignment = VerticalAlignment.Center;
            show();
            return Side(Name("Device"), box, none, change);
        }

        // ---- Stage
        static FrameworkElement Stage(ApoRow r, string value)
        {
            var now = value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Select(w => w.ToLowerInvariant()).ToList();
            var boxes = new[] { "pre-mix", "post-mix", "capture" }.Select(n => new CheckBox { Content = char.ToUpperInvariant(n[0]) + n.Substring(1), IsChecked = now.Contains(n), Tag = n, Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center }).ToArray();
            foreach (var b in boxes) b.Click += (s, e) => r.Change(string.Join(" ", boxes.Where(x => x.IsChecked == true).Select(x => (string)x.Tag)), null);
            return Side(Name("Stage"), L("Playback", 10), boxes[0], boxes[1], new Border { Width = 1, Height = 18, Background = ApoLook.B("line"), Margin = new Thickness(0, 0, 18, 0) }, L("Capture", 10), boxes[2]);
        }

        // ---- Convolution
        static FrameworkElement Convolution(ApoRow r, string file)
        {
            var field = new ApoField(file);
            AutomationProperties.SetName(field, "Impulse response");
            TextBlock length = ApoLook.T(""), rate = ApoLook.T(""), wrong = ApoLook.T("", "error");
            Func<string> full = () => field.Text.Trim() == "" ? "" : Path.Combine(Home(r), field.Text.Trim());
            Action look = () =>
            {
                length.Text = rate.Text = "No file selected"; wrong.Text = "";
                string f = full();
                if (f == "") return;
                int n, hz;
                string w = Sound(f, out n, out hz);
                length.Text = w != null ? "?" : n + " samples (" + (n * 1000.0 / hz).ToString("0.#", ApoLine.Inv) + " ms)"; rate.Text = w != null ? "?" : hz + " Hz";
                wrong.Text = w ?? "";
            };
            field.Done = s => { look(); r.Change(s, null); };
            r.Follow = look;
            var open = Pic("open", "Select file", () =>
            {
                string now = full();
                var d = new Microsoft.Win32.OpenFileDialog { Title = "Select impulse response", Filter = "Sound files|*.wav;*.flac;*.ogg|All files|*.*", InitialDirectory = now != "" && Directory.Exists(Path.GetDirectoryName(now)) ? Path.GetDirectoryName(now) : Home(r) };
                if (d.ShowDialog(Window.GetWindow(r)) == true) field.Put(Near(d.FileName, Home(r)));
            });
            open.Margin = new Thickness(6, 0, 12, 0);
            length.Margin = rate.Margin = new Thickness(0, 0, 14, 0);
            look();
            var p = Side(Name("Convolution"), field, open, L("Length"), length, L("Sample rate"), rate, wrong);
            foreach (FrameworkElement e in p.Children) e.VerticalAlignment = VerticalAlignment.Center;
            return p;
        }
        /// <summary>How long a .wav is. Returns what's wrong, or null.</summary>
        internal static string Sound(string path, out int frames, out int rate)
        {
            frames = rate = 0;
            try
            {
                if (!File.Exists(path)) return "File not found";
                if (Path.GetExtension(path).ToLowerInvariant() != ".wav") return "Only .wav files can be looked into here";
                using (var b = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
                {
                    if (new string(b.ReadChars(4)) != "RIFF") return "Not a sound file";
                    b.ReadInt32(); b.ReadChars(4);
                    int align = 0;
                    while (b.BaseStream.Position + 8 <= b.BaseStream.Length)
                    {
                        string id = new string(b.ReadChars(4)); uint size = b.ReadUInt32();
                        long next = b.BaseStream.Position + size + (size & 1);
                        if (id == "fmt ") { b.ReadInt32(); rate = b.ReadInt32(); b.ReadInt32(); align = b.ReadInt16(); }
                        else if (id == "data" && align > 0 && rate > 0) { frames = (int)(Math.Min(size, b.BaseStream.Length - b.BaseStream.Position) / align); return null; }
                        b.BaseStream.Position = Math.Min(next, b.BaseStream.Length);
                    }
                }
                return "Not a sound file";
            }
            catch (Exception) { return "The file couldn't be read"; }
        }

        // ---- Loudness correction
        static readonly Regex State = new Regex(@"State\s+(\d)"), Level = new Regex(@"ReferenceLevel\s+([-+\d.,]+)"), Offset = new Regex(@"ReferenceOffset\s+([-+\d.,]+)"), Att = new Regex(@"Attenuation\s+([-+\d.,eE]+)");
        static FrameworkElement Loudness(ApoRow r, string value)
        {
            if (!Level.IsMatch(value) || !Offset.IsMatch(value) || !Att.IsMatch(value)) return null;
            string state = State.IsMatch(value) ? State.Match(value).Groups[1].Value : "1";
            Func<Regex, double> get = x => ApoLine.Number(x.Match(value).Groups[1].Value.Replace(',', '.'));
            var g = TwoRows();
            First(g, Name("Loudness"), 8);
            ApoDial ld = new ApoDial { Min = -99, Max = 99 }, od = new ApoDial { Min = -99, Max = 99 }, ad = new ApoDial { Max = 100 };
            ApoSpin ls = Spin("Reference level", -99, 99, 0, " dB"), os = Spin("Reference offset", -99, 99, 0, " dB"), at = Spin("Attenuation", 0, 1, 2, "", 0.01);
            Dial(g, ld, ApoLook.T("Reference level"), ls); Space(g, 10);
            Dial(g, od, ApoLook.T("Reference offset"), os); Space(g, 10);
            Dial(g, ad, ApoLook.T("Attenuation"), at);
            ls.Show(get(Level)); ld.Show(ls.Value); os.Show(get(Offset)); od.Show(os.Value); at.Show(get(Att)); ad.Show(at.Value * 100);
            Action<object> say = same => r.Change("State " + state + " ReferenceLevel " + ApoLine.Num(ls.Value) + " ReferenceOffset " + ApoLine.Num(os.Value) + " Attenuation " + at.Value.ToString("0.0#", ApoLine.Inv), same);
            ld.Turned = v => ls.Set(v); od.Turned = v => os.Set(v); ad.Turned = v => at.Set(v / 100.0);
            ls.Turned = v => { ld.Show(v); say(ls); }; os.Turned = v => { od.Show(v); say(os); }; at.Turned = v => { ad.Show(v * 100); say(at); };
            return g;
        }

        // ---- Graphic EQ
        internal static List<Point> Nodes(string value)
        {
            var l = new List<Point>();
            foreach (string pair in (value.IndexOf('.') >= 0 ? value : value.Replace(',', '.')).Split(';'))
            {
                var w = pair.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                double hz, db;
                if (w.Length >= 2 && ApoLine.Number(w[0], out hz) && ApoLine.Number(w[1], out db) && hz > 0) l.Add(new Point(hz, db));
            }
            return l.OrderBy(p => p.X).ToList();
        }
        static double[] Bands(int n) { return n == 15 ? ApoLine.Bands15.Select(b => ApoLine.Number(b)).ToArray() : n == 31 ? ApoLine.Bands31.Select(b => ApoLine.Number(b)).ToArray() : null; }

        static FrameworkElement GraphicEq(ApoRow r, string value)
        {
            var all = new ApoStretch();
            all.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); all.ColumnDefinitions.Add(new ColumnDefinition()); all.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var eq = new ApoEqGraph { Nodes = Nodes(value) };
            foreach (int n in new[] { 15, 31 }) if (eq.Nodes.Count == n && eq.Nodes.Select(p => p.X).SequenceEqual(Bands(n))) eq.Bands = Bands(n);
            AutomationProperties.SetName(eq, "Graphic EQ");
            var plot = new ApoPlot(eq) { Height = 150 };

            var table = new StackPanel();
            Action fill = null;
            bool mine = false;
            Action<object> say = same => r.Change(string.Join("; ", eq.Nodes.Select(p => ApoLine.Num(p.X) + " " + ApoLine.Num(p.Y))), same);
            Action<bool> turned = again => { if (again) fill(); say(again ? (object)null : eq); };

            // the numbers, one line for each point
            fill = () =>
            {
                mine = true;
                while (table.Children.Count > eq.Nodes.Count) table.Children.RemoveAt(table.Children.Count - 1);
                for (int i = 0; i < eq.Nodes.Count; i++)
                {
                    Grid line;
                    if (i < table.Children.Count) line = (Grid)table.Children[i];
                    else
                    {
                        line = new Grid { Height = 24 };
                        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) }); line.ColumnDefinitions.Add(new ColumnDefinition()); line.ColumnDefinitions.Add(new ColumnDefinition());
                        int k = i;
                        line.Children.Add(new TextBlock { Text = (i + 1).ToString(), FontSize = 11, Foreground = ApoLook.B("faint"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center });
                        for (int c = 0; c < 2; c++)
                        {
                            int col = c;
                            var b = new TextBox { Style = ApoLook.S("BareText"), Height = 24, FontSize = 12 };
                            Grid.SetColumn(b, c + 1);
                            Action take = () =>
                            {
                                double n;
                                if (mine || k >= eq.Nodes.Count) return;
                                var was = eq.Nodes[k];
                                if (!ApoLine.Number(b.Text.Replace(',', '.'), out n) || n == (col == 0 ? was.X : was.Y)) { fill(); return; }
                                eq.Put(k, col == 0 ? n : was.X, col == 1 ? n : was.Y);
                                turned(true);
                            };
                            b.LostKeyboardFocus += (s, e) => take();
                            b.GotKeyboardFocus += (s, e) => { eq.Picked.Clear(); eq.Picked.Add(k); eq.InvalidateVisual(); b.SelectAll(); };
                            b.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { take(); e.Handled = true; } else if (e.Key == Key.Escape) { fill(); e.Handled = true; } };
                            line.Children.Add(b);
                        }
                        table.Children.Add(line);
                    }
                    line.Background = eq.Picked.Contains(i) ? ApoLook.B("on") : null;
                    TextBox hz = (TextBox)line.Children[1], db = (TextBox)line.Children[2];
                    if (!hz.IsKeyboardFocused) hz.Text = ApoLine.Num(eq.Nodes[i].X);
                    if (!db.IsKeyboardFocused) db.Text = ApoLine.Num(eq.Nodes[i].Y);
                    hz.IsReadOnly = eq.Bands != null;
                    hz.Opacity = eq.Bands != null ? 0.6 : 1;
                }
                mine = false;
            };
            eq.Turned = () => { fill(); say(eq); };
            eq.PickedNow = () => { for (int i = 0; i < table.Children.Count; i++) ((Grid)table.Children[i]).Background = eq.Picked.Contains(i) ? ApoLook.B("on") : null; };
            fill();

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 10, 0) };
            var said = Name("Graphic EQ"); said.Margin = new Thickness(0, 0, 0, 9);
            left.Children.Add(said);
            string group = "eq" + Guid.NewGuid().ToString("N");
            foreach (int n in new[] { 15, 31, 0 })
            {
                int bands = n;
                var b = new RadioButton { Content = n == 0 ? "Variable" : n + " bands", GroupName = group, IsChecked = (eq.Bands == null ? 0 : eq.Bands.Length) == n, Margin = new Thickness(0, 0, 0, 6) };
                b.Click += (s, e) =>
                {
                    var to = Bands(bands);
                    if (to != null && !eq.Nodes.Select(p => p.X).SequenceEqual(to))
                    {
                        bool none = eq.Nodes.Count == 0;
                        eq.Nodes = to.Select(hz => new Point(hz, none ? 0 : Math.Round(eq.At(hz), 2))).ToList();
                    }
                    eq.Bands = to;
                    eq.Picked.Clear();
                    eq.InvalidateVisual();
                    turned(true);
                };
                left.Children.Add(b);
            }

            var tools = new WrapPanel { Margin = new Thickness(-5, 2, 0, 0), Width = 84 };
            Action<string, string, Action> tool = (icon, tip, act) => { var b = ApoRow.Plain(icon, tip, 27, 25); b.Click += (s, e) => act(); tools.Children.Add(b); };
            tool("import", "Import frequency response", () =>
            {
                var d = new Microsoft.Win32.OpenFileDialog { Title = "Import frequency response", Filter = "Frequency response (*.csv)|*.csv|All files (*.*)|*.*", InitialDirectory = Home(r), Multiselect = true };
                if (d.ShowDialog(Window.GetWindow(r)) != true) return;
                var got = new List<Point>();
                foreach (string f in d.FileNames) try { got.AddRange(Response(File.ReadAllLines(f))); } catch (Exception ex) { r.Ed.Wrong("That file didn't open", ex.Message); return; }
                if (got.Count == 0) { r.Ed.Wrong("Nothing to import", "There are no lines with a frequency and a gain in it."); return; }
                got = got.OrderBy(p => p.X).ToList();
                eq.Nodes = got;
                if (eq.Bands != null) eq.Nodes = eq.Bands.Select(hz => new Point(hz, Math.Round(new ApoEqGraph { Nodes = got }.At(hz), 2))).ToList();
                eq.Picked.Clear(); eq.InvalidateVisual(); turned(true);
            });
            tool("export", "Export frequency response", () =>
            {
                var d = new Microsoft.Win32.SaveFileDialog { Title = "Export frequency response", Filter = "Frequency response (*.csv)|*.csv", DefaultExt = ".csv", InitialDirectory = Home(r) };
                if (d.ShowDialog(Window.GetWindow(r)) != true) return;
                try { File.WriteAllLines(d.FileName, eq.Nodes.Select(p => ApoLine.Num(p.X) + "\t" + ApoLine.Num(p.Y))); } catch (Exception ex) { r.Ed.Wrong("The file wasn't saved", ex.Message); }
            });
            Action<Func<double, double>> each = f =>
            {
                for (int i = 0; i < eq.Nodes.Count; i++) if (eq.Picked.Count == 0 || eq.Picked.Contains(i)) eq.Nodes[i] = new Point(eq.Nodes[i].X, Math.Round(f(eq.Nodes[i].Y), 6));
                eq.InvalidateVisual(); turned(true);
            };
            tool("invert", "Invert response", () => each(v => v == 0 ? 0 : -v));
            tool("normal", "Normalize response", () => { if (eq.Nodes.Count == 0) return; double top = eq.Nodes.Where((n, i) => eq.Picked.Count == 0 || eq.Picked.Contains(i)).Max(n => n.Y); each(v => v - top); });
            tool("flat", "Reset response", () => each(v => 0));
            left.Children.Add(tools);

            var right = new DockPanel { Width = 150, Margin = new Thickness(8, 0, 0, 0), Height = 150 };
            var head = new Grid { Height = 20 };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) }); head.ColumnDefinitions.Add(new ColumnDefinition()); head.ColumnDefinitions.Add(new ColumnDefinition()); head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(11) });
            for (int i = 0; i < 2; i++) { var t = ApoLook.T(i == 0 ? "Hz" : "dB", "faint"); t.FontSize = 11; t.Margin = new Thickness(7, 0, 0, 0); Grid.SetColumn(t, i + 1); head.Children.Add(t); }
            DockPanel.SetDock(head, Dock.Top);
            right.Children.Add(head);
            var roll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Visible, Content = table, Focusable = false };
            roll.PreviewMouseWheel += (s, e) => { if (table.ActualHeight <= roll.ViewportHeight) return; roll.ScrollToVerticalOffset(roll.VerticalOffset - e.Delta / 120.0 * 48); e.Handled = true; };
            right.Children.Add(new Border { Background = ApoLook.B("field"), BorderBrush = ApoLook.B("soft"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(0, 4, 0, 4), Child = roll });

            // a corner to pull it taller
            var grip = new Border { Height = 5, Background = Brushes.Transparent, Cursor = Cursors.SizeNS, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, -4) };
            double y0 = 0, h0 = 0;
            grip.MouseLeftButtonDown += (s, e) => { y0 = e.GetPosition(r).Y; h0 = plot.Height; grip.CaptureMouse(); e.Handled = true; };
            grip.MouseMove += (s, e) => { if (grip.IsMouseCaptured) plot.Height = right.Height = Math.Max(100, Math.Min(700, h0 + e.GetPosition(r).Y - y0)); };
            grip.MouseLeftButtonUp += (s, e) => { grip.ReleaseMouseCapture(); e.Handled = true; };
            var frame = new Border { Background = ApoLook.B("field"), BorderBrush = ApoLook.B("soft"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Child = plot };
            Grid.SetColumn(frame, 1); Grid.SetColumn(right, 2); Grid.SetColumnSpan(grip, 3);
            all.Children.Add(left); all.Children.Add(frame); all.Children.Add(right); all.Children.Add(grip);
            return all;
        }
        /// <summary>Lines with a frequency and a gain, split by commas, semicolons or blanks.</summary>
        internal static List<Point> Response(IEnumerable<string> lines)
        {
            var l = new List<Point>();
            foreach (string line in lines)
            {
                if (line.TrimStart().StartsWith("*")) continue;
                string s = line.IndexOf('.') < 0 && line.IndexOfAny(new[] { ';', '\t' }) >= 0 ? line.Replace(',', '.') : line;
                var m = Regex.Matches(s, @"[-+]?\d*\.?\d+([eE][-+]?\d+)?");
                double hz, db;
                if (m.Count >= 2 && ApoLine.Number(m[0].Value, out hz) && ApoLine.Number(m[1].Value, out db) && hz > 0) l.Add(new Point(hz, db));
            }
            return l;
        }
    }

    /// <summary>Channels as tiles in a row; click one to turn it on or off, or draw a box over several.</summary>
    class ApoTiles : FrameworkElement
    {
        public readonly List<string> Names = new List<string>();
        public Action<HashSet<string>> Turned;
        HashSet<string> on = new HashSet<string>();

        public void Put(IEnumerable<string> names, HashSet<string> on) { Names.Clear(); Names.AddRange(names); this.on = on; InvalidateMeasure(); InvalidateVisual(); }
        public static Size Of(string name) { return new Size(Math.Max(32, Math.Ceiling(ApoLook.Words(name, 12, Brushes.Black, true).Width) + 18), 26); }
        /// <summary>One channel: filled when it counts, only an outline when it doesn't.</summary>
        public static void Tile(DrawingContext c, string name, Rect r, bool full, bool hot = false)
        {
            c.DrawRoundedRectangle(ApoLook.B(full ? "accent" : hot ? "hover" : "chip"), new Pen(ApoLook.B(full ? "accent" : hot ? "hotLine" : "line"), 1), new Rect(r.X + 0.5, r.Y + 0.5, r.Width - 1, r.Height - 1), 7, 7);
            var t = ApoLook.Words(name, 12, ApoLook.B(full ? "accentInk" : "dim"), true);
            c.DrawText(t, new Point(r.X + (r.Width - t.Width) / 2, r.Y + (r.Height - t.Height) / 2));
        }
        IEnumerable<KeyValuePair<string, Rect>> Tiles() { double x = 0; foreach (string n in Names) { var s = Of(n); yield return new KeyValuePair<string, Rect>(n, new Rect(x, 1, s.Width, s.Height)); x += s.Width + 5; } }
        protected override Size MeasureOverride(Size room) { return new Size(Tiles().Select(t => t.Value.Right).DefaultIfEmpty(20).Last(), 28); }
        protected override void OnRender(DrawingContext c)
        {
            c.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            if (!IsEnabled) c.PushOpacity(0.4);
            foreach (var t in Tiles()) Tile(c, t.Key, t.Value, on.Contains(t.Key));
            if (!IsEnabled) c.Pop();
        }
        public ApoTiles() { Cursor = Cursors.Hand; IsEnabledChanged += (s, e) => InvalidateVisual(); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Point p = e.GetPosition(this);
            foreach (var t in Tiles()) if (t.Value.Contains(p)) { Press(t.Key); e.Handled = true; return; }
        }
        internal void Press(string name)
        {
            if (!IsEnabled) return;
            var next = new HashSet<string>(on);
            if (!next.Remove(name)) next.Add(name);
            // "ALL" and single ones don't go together
            if (next.Contains("ALL")) { if (name == "ALL") next.RemoveWhere(n => n != "ALL"); else next.Remove("ALL"); }
            if (Turned != null) Turned(next);
        }
    }

    /// <summary>A little window to tick channels or devices in.</summary>
    class ApoChoice : Window
    {
        readonly CheckBox all;
        readonly StackPanel list = new StackPanel { Margin = new Thickness(14, 10, 14, 10) };
        readonly TextBox more = new TextBox { Width = 160 };
        public bool All { get { return all.IsChecked == true; } }
        public string More { get { return more.Text; } }
        public ApoChoice(ApoRow r, string title, string everything, bool on)
        {
            ApoLook.Wear(this);
            Title = title; Owner = GetWindow(r); Width = 460; Height = 420; MinWidth = 320; MinHeight = 240; ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.CenterOwner; Background = ApoLook.B("win"); Foreground = ApoLook.B("ink"); Icon = Icons.Wpf(32);
            SourceInitialized += (s, e) => { if (!Themes.Light) Native.DarkTitleBar(new System.Windows.Interop.WindowInteropHelper(this).Handle); };
            var g = new DockPanel { Margin = new Thickness(16) };
            all = new CheckBox { Content = everything, IsChecked = on, Margin = new Thickness(15, 0, 0, 12) };
            DockPanel.SetDock(all, Dock.Top);
            g.Children.Add(all);
            var ok = new Button { Content = "OK", IsDefault = true, Width = 84, Margin = new Thickness(0, 0, 8, 0), Background = ApoLook.B("accent"), Foreground = ApoLook.B("accentInk"), FontWeight = FontWeights.SemiBold };
            var no = new Button { Content = "Cancel", IsCancel = true, Width = 84 };
            ok.Click += (s, e) => DialogResult = true;
            var foot = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            foot.Children.Add(ok); foot.Children.Add(no);
            DockPanel.SetDock(foot, Dock.Bottom);
            g.Children.Add(foot);
            var box = new Border { Background = ApoLook.B("card"), BorderBrush = ApoLook.B("glass"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(0, 2, 0, 2), Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list, Focusable = false } };
            box.IsEnabled = !on;
            all.Click += (s, e) => box.IsEnabled = !All;
            g.Children.Add(box);
            Content = g;
        }
        public void Fill(List<CheckBox> boxes, string another, Dictionary<int, string> heads = null)
        {
            for (int i = 0; i <= boxes.Count; i++)
            {
                if (heads != null && heads.ContainsKey(i)) list.Children.Add(new TextBlock { Text = heads[i].ToUpperInvariant(), FontWeight = FontWeights.SemiBold, FontSize = 11.5, Foreground = ApoLook.B("faint"), Margin = new Thickness(0, i == 0 ? 2 : 14, 0, 4) });
                if (i < boxes.Count) list.Children.Add(boxes[i]);
            }
            if (another == null) return;
            var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 4) };
            var t = ApoLook.T(another); t.Margin = new Thickness(0, 0, 6, 0);
            p.Children.Add(t); p.Children.Add(more);
            list.Children.Add(p);
        }
    }
}
