using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Sovereign
{
    /// <summary>"Copy" lines: which channel gets what from which others. L=0.5*L+0.5*R</summary>
    class ApoMix
    {
        public class Part { public double Factor = 1; public bool Db; public string Channel = ""; }        // Channel "": the number itself
        public string To = "";
        public List<Part> Parts = new List<Part>();

        public static List<ApoMix> Of(string value)
        {
            var l = new List<ApoMix>();
            foreach (string one in value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = one.IndexOf('=');
                if (eq <= 0) continue;
                var m = new ApoMix { To = one.Substring(0, eq) };
                foreach (string part in one.Substring(eq + 1).Split('+'))
                {
                    if (part == "") continue;
                    int star = part.IndexOf('*');
                    string first = star < 0 ? part : part.Substring(0, star);
                    var p = new Part();
                    if (star >= 0 || first == "0" || first.IndexOf('.') >= 0)
                    {
                        p.Db = first.EndsWith("dB", StringComparison.OrdinalIgnoreCase);
                        p.Factor = ApoLine.Number(first);
                        p.Channel = star < 0 ? "" : part.Substring(star + 1);
                    }
                    else p.Channel = first;
                    m.Parts.Add(p);
                }
                if (m.Parts.Count > 0) l.Add(m);
            }
            return l;
        }
        static string Say(Part p)
        {
            bool channel = p.Channel != "", factor = !channel || p.Factor != 1 || p.Db;
            string n = ApoLine.Num(p.Factor);
            if (n != "0" && n.IndexOf('.') < 0) n += ".0";
            return (factor ? n + (p.Db ? "dB" : "") : "") + (factor && channel ? "*" : "") + p.Channel;
        }
        public static string Text(IEnumerable<ApoMix> l) { return string.Join(" ", l.Where(m => m.To != "" && m.Parts.Count > 0).Select(m => m.To + "=" + string.Join("+", m.Parts.Select(Say)))); }
        public double Times(Part p) { return p.Db ? Math.Pow(10, p.Factor / 20) : p.Factor; }
    }

    /// <summary>The row for it: as wires to draw from channel to channel, or as a list.</summary>
    class ApoCopy : Grid
    {
        readonly ApoRow row;
        List<ApoMix> mix;
        readonly ApoWires wires;
        readonly StackPanel form = new StackPanel { Margin = new Thickness(9, 8, 9, 8) };
        readonly Border page = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), MinHeight = 62, Margin = new Thickness(0, 2, 0, 2) };
        readonly Button[] both;
        static bool asList;                               // the way it was looked at last

        public ApoCopy(ApoRow r, string value)
        {
            row = r;
            mix = ApoMix.Of(value);
            for (int i = 0; i < 3; i++) ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = ApoLook.T("Copy"); label.FontWeight = FontWeights.SemiBold; label.FontSize = 13; label.MinWidth = 84; label.Margin = new Thickness(0, 0, 10, 0);
            Children.Add(label);
            wires = new ApoWires { Margin = new Thickness(9, 8, 9, 8) };
            wires.Turned = () => { mix = wires.Mix(); Say(); };
            page.Background = ApoLook.B("field"); page.BorderBrush = ApoLook.B("soft");
            SetColumn(page, 1);
            Children.Add(page);
            var tabs = new StackPanel { Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            both = new[] { Tab("Graph", false), Tab("Assignments", true) };
            foreach (var t in both) tabs.Children.Add(t);
            SetColumn(tabs, 2);
            Children.Add(tabs);
            r.Follow = Show;
            Show();
        }
        Button Tab(string name, bool list)
        {
            var b = new Button { Style = ApoLook.S("FlatButton"), Width = 28, Height = 28, ToolTip = name, Focusable = false };
            AutomationProperties.SetName(b, name);
            b.Content = ApoLook.Icon(list ? "lines" : "wires");
            b.Click += (s, e) => { asList = list; Show(); };
            return b;
        }
        void Say() { row.Change(ApoMix.Text(mix), null); }
        List<string> channels;

        void Show()
        {
            channels = row.Ed.ChannelsAt(row);
            for (int i = 0; i < 2; i++) both[i].Foreground = ApoLook.B(asList == (i == 1) ? "ink" : "faint");
            if (asList) { Form(); page.Child = form; }
            else { wires.Put(channels, mix); page.Child = wires; }
        }

        // ------------------------------------------------------------ as a list
        ApoCombo Channel(string now, string name, bool number, Action<string> done)
        {
            var c = new ApoCombo { IsEditable = true, IsTextSearchEnabled = false, Width = 82, Margin = new Thickness(3, 0, 3, 0) };
            AutomationProperties.SetName(c, name);
            foreach (string n in channels) c.Items.Add(new ComboBoxItem { Content = n });
            c.Text = now;
            Action take = () => { string t = (c.Text ?? "").Trim().Replace(" ", ""); if (t != now) { now = t; done(t); } };
            c.SelectionChanged += (s, e) => { var i = c.SelectedItem as ComboBoxItem; if (i != null) { c.Text = (string)i.Content; take(); } };
            c.LostKeyboardFocus += (s, e) => take();
            c.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter && !c.IsDropDownOpen) { take(); e.Handled = true; } };
            return c;
        }
        static Button Btn(string icon, string text, Action act)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            var i = ApoLook.Icon(icon, 14); i.Margin = new Thickness(0, 0, 6, 0);
            p.Children.Add(i); p.Children.Add(ApoLook.T(text));
            var b = new Button { Content = p, Padding = new Thickness(10, 0, 11, 0), Margin = new Thickness(3, 0, 3, 0), HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(b, text);
            b.Click += (s, e) => act();
            return b;
        }
        static readonly string[] Ways = { "Channel", "Factor * channel", "dB factor * channel", "Constant value" };

        void Form()
        {
            form.Children.Clear();
            foreach (var one in mix.ToList())
            {
                var m = one;
                foreach (var some in m.Parts.ToList())
                {
                    var p = some;
                    var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 5) };
                    bool first = p == m.Parts[0];
                    var head = new Grid { Width = 158 };
                    if (first)
                    {
                        var h = new StackPanel { Orientation = Orientation.Horizontal };
                        var t = ApoLook.T("Channel"); t.Margin = new Thickness(0, 0, 4, 0);
                        h.Children.Add(t);
                        h.Children.Add(Channel(m.To, "Goes to", false, s => { m.To = s; Say(); }));
                        head.Children.Add(h);
                    }
                    var sign = ApoLook.T(first ? "=" : "+", "dim"); sign.HorizontalAlignment = HorizontalAlignment.Right; sign.Margin = new Thickness(0, 0, 5, 0);
                    head.Children.Add(sign);
                    line.Children.Add(head);

                    var way = ApoParts.Pick("Way", Ways);
                    way.SelectedIndex = p.Channel == "" ? 3 : p.Db ? 2 : p.Factor != 1 ? 1 : 0;
                    way.Margin = new Thickness(0, 0, 3, 0);
                    line.Children.Add(way);
                    var n = new ApoSpin(-99.99, 99.99, 4, p.Db ? " dB" : "") { Step = 0.1, Margin = new Thickness(3, 0, 3, 0) };
                    AutomationProperties.SetName(n, "Factor");
                    n.Show(p.Factor);
                    n.Turned = v => { p.Factor = v; row.Change(ApoMix.Text(mix), n); };
                    if (way.SelectedIndex != 0) line.Children.Add(n);
                    if (way.SelectedIndex == 1 || way.SelectedIndex == 2) line.Children.Add(ApoLook.T("\u00D7", "dim"));
                    if (way.SelectedIndex < 3) line.Children.Add(Channel(p.Channel == " " ? "" : p.Channel, "Comes from", true, s => { p.Channel = s == "" ? " " : s; if (s != "") Say(); }));
                    way.SelectionChanged += (s, e) =>
                    {
                        int w = way.SelectedIndex;
                        if (w < 0) return;
                        bool db = w == 2;
                        if (db != p.Db) p.Factor = Math.Round(db ? (p.Factor > 0 ? 20 * Math.Log10(p.Factor) : 0) : Math.Pow(10, p.Factor / 20), 4);
                        p.Db = db;
                        if (w == 0) { p.Factor = 1; p.Db = false; }
                        if (w >= 3) p.Channel = ""; else if (p.Channel == "") p.Channel = channels[0];
                        Say(); Form();
                    };
                    line.Children.Add(Btn("plus", "Add summand", () => { m.Parts.Insert(m.Parts.IndexOf(p) + 1, new ApoMix.Part { Channel = channels[0] }); Say(); Form(); }));
                    line.Children.Add(Btn("minus", m.Parts.Count == 1 ? "Remove assignment" : "Remove summand", () => { m.Parts.Remove(p); if (m.Parts.Count == 0) mix.Remove(m); Say(); Form(); }));
                    form.Children.Add(line);
                }
            }
            form.Children.Add(Btn("plus", "Add assignment", () =>
            {
                string to = channels.FirstOrDefault(c => mix.All(m => ApoDevice.Find(m.To.ToUpperInvariant(), channels) != channels.IndexOf(c))) ?? channels[0];
                mix.Add(new ApoMix { To = to, Parts = { new ApoMix.Part { Channel = to } } });
                Say(); Form();
            }));
        }
    }

    /// <summary>Channels above, channels below, and a wire for each way the sound goes. Draw from one to the other to add one.</summary>
    class ApoWires : Canvas
    {
        class Wire { public int From, To; public double Factor; public bool Db, Picked; }
        readonly List<string> above = new List<string>(), below = new List<string>();
        readonly List<Wire> wires = new List<Wire>();
        public Action Turned;
        int held = -1; bool heldBelow; Point end; bool drawing;
        readonly Button more;
        TextBox typing;
        const double Gap = 60;

        public ApoWires()
        {
            Focusable = true; FocusVisualStyle = null;
            Background = Brushes.Transparent;
            more = ApoRow.Plain("plus", "Add a channel", 26, 26);
            more.Click += (s, e) => Type(At(below.Count, true).Location, 60, "", t => { if (t != "") { below.Add(t); Lay(); } });
            Children.Add(more);
            IsEnabledChanged += (s, e) => Opacity = IsEnabled ? 1 : 0.4;
        }

        public void Put(List<string> channels, List<ApoMix> mix)
        {
            above.Clear(); below.Clear(); wires.Clear();
            above.AddRange(channels); below.AddRange(channels);
            above.Add("");                                // a number on its own
            foreach (var m in mix)
            {
                int to = Number(m.To, channels, below);
                foreach (var p in m.Parts) wires.Add(new Wire { From = p.Channel == "" ? channels.Count : Number(p.Channel, channels, above), To = to, Factor = p.Factor, Db = p.Db });
            }
            Lay();
        }
        static int Number(string name, List<string> channels, List<string> into)
        {
            int i = ApoDevice.Find(name.ToUpperInvariant(), channels);
            if (i < 0) i = into.IndexOf(name);
            if (i < 0) { into.Add(name); i = into.Count - 1; }
            return i;
        }
        public List<ApoMix> Mix()
        {
            var l = new List<ApoMix>();
            foreach (var g in wires.OrderBy(w => w.To).ThenBy(w => w.From).GroupBy(w => w.To))
                l.Add(new ApoMix { To = below[g.Key], Parts = g.Select(w => new ApoMix.Part { Factor = w.Factor, Db = w.Db, Channel = above[w.From] }).ToList() });
            return l;
        }
        Rect At(int i, bool low)
        {
            double x = 0;
            var l = low ? below : above;
            for (int k = 0; k < i && k < l.Count; k++) x += ApoTiles.Of(l[k]).Width + 8;
            return new Rect(new Point(x, low ? Gap : 0), i < l.Count ? ApoTiles.Of(l[i]) : new Size(26, 26));
        }
        void Lay()
        {
            Rect last = At(below.Count, true);
            SetLeft(more, last.X); SetTop(more, last.Y);
            Width = Math.Max(last.Right, At(above.Count - 1, false).Right) + 2;
            Height = Gap + 26;
            InvalidateVisual();
        }
        Point Out(int i) { var r = At(i, false); return new Point(r.X + r.Width / 2, r.Bottom); }
        Point In(int i) { var r = At(i, true); return new Point(r.X + r.Width / 2, r.Y); }

        static string Say(Wire w) { return ApoLine.Num(w.Factor) + (w.Db ? " dB" : ""); }
        protected override void OnRender(DrawingContext c)
        {
            base.OnRender(c);
            for (int i = 0; i < above.Count; i++) ApoTiles.Tile(c, above[i] == "" ? "1" : above[i], At(i, false), false);
            for (int i = 0; i < below.Count; i++) ApoTiles.Tile(c, below[i], At(i, true), wires.Any(w => w.To == i));
            foreach (var w in wires.OrderBy(w => w.Picked)) Arrow(c, Out(w.From), In(w.To), w.Picked);
            foreach (var w in wires.Where(w => w.Factor != 1 || w.Db))
            {
                Point a = Out(w.From), b = In(w.To);
                var t = ApoLook.Words(Say(w), 11, ApoLook.B(w.Picked ? "accentInk" : "ink"));
                var r = new Rect(Math.Round((a.X + b.X - t.Width) / 2) - 5.5, Math.Round((a.Y + b.Y) / 2) - 8.5, Math.Ceiling(t.Width) + 11, 17);
                c.DrawRoundedRectangle(ApoLook.B(w.Picked ? "accent" : "pop"), new Pen(ApoLook.B(w.Picked ? "accent" : "hotLine"), 1), r, 6, 6);
                c.DrawText(t, new Point(r.X + 5.5, r.Y + (r.Height - t.Height) / 2));
            }
            if (drawing) { if (heldBelow) Arrow(c, end, In(held), false); else Arrow(c, Out(held), end, false); }
        }
        static void Arrow(DrawingContext c, Point a, Point b, bool picked)
        {
            Brush ink = ApoLook.B(picked ? "accent" : "dim");
            Vector v = b - a;
            if (v.Length < 1) return;
            v.Normalize();
            var n = new Vector(-v.Y, v.X);
            c.DrawLine(new Pen(ink, picked ? 2.2 : 1.3), a, b - v * 4);
            var g = new StreamGeometry();
            using (var s = g.Open()) { s.BeginFigure(b, true, true); s.LineTo(b - v * 6 + n * 3, true, false); s.LineTo(b - v * 6 - n * 3, true, false); }
            c.DrawGeometry(ink, null, g);
        }

        bool Tile(Point p, out int i, out bool low)
        {
            for (int k = 0; k < above.Count; k++) if (At(k, false).Contains(p)) { i = k; low = false; return true; }
            for (int k = 0; k < below.Count; k++) if (At(k, true).Contains(p)) { i = k; low = true; return true; }
            i = -1; low = false;
            return false;
        }
        Wire Near(Point p)
        {
            Wire best = null;
            double least = 6;
            foreach (var w in wires)
            {
                Point a = Out(w.From), b = In(w.To);
                Vector v = b - a, q = p - a;
                double at = Math.Max(0, Math.Min(1, (q.X * v.X + q.Y * v.Y) / v.LengthSquared)), far = (q - v * at).Length;
                if (far < least) { least = far; best = w; }
            }
            return best;
        }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Focus();
            e.Handled = true;
            Point p = e.GetPosition(this);
            int i; bool low;
            if (Tile(p, out i, out low)) { held = i; heldBelow = low; end = p; drawing = false; CaptureMouse(); return; }
            var w = Near(p);
            if (w != null && e.ClickCount == 2) { Retype(w); return; }
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (!ctrl) foreach (var x in wires) x.Picked = false;
            if (w != null) w.Picked = !ctrl || !w.Picked;
            InvalidateVisual();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (held < 0 || !IsMouseCaptured) return;
            Point p = e.GetPosition(this);
            int i; bool low;
            if (!drawing && At(held, heldBelow).Contains(p)) return;
            drawing = true;
            end = Tile(p, out i, out low) && low != heldBelow ? (low ? In(i) : Out(i)) : p;
            InvalidateVisual();
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (held < 0) return;
            int i, from = held; bool low, was = drawing;
            held = -1; drawing = false;
            ReleaseMouseCapture();
            if (was) { if (Tile(e.GetPosition(this), out i, out low) && low != heldBelow) Join(heldBelow ? i : from, heldBelow ? from : i); }
            else foreach (var w in wires) w.Picked = heldBelow ? w.To == from : w.From == from;
            InvalidateVisual();
            e.Handled = true;
        }
        internal void Join(int from, int to)
        {
            if (wires.Any(w => w.From == from && w.To == to)) return;
            wires.Add(new Wire { From = from, To = to, Factor = above[from] == "" ? 0 : 1 });
            InvalidateVisual();
            if (Turned != null) Turned();
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key != Key.Delete || typing != null || wires.RemoveAll(w => w.Picked) == 0) return;
            InvalidateVisual();
            if (Turned != null) Turned();
            e.Handled = true;
        }
        void Retype(Wire w)
        {
            Point a = Out(w.From), b = In(w.To);
            Type(new Point((a.X + b.X) / 2 - 30, (a.Y + b.Y) / 2 - 12), 60, Say(w), t =>
            {
                double v;
                if (!ApoLine.Number(t.Replace(',', '.'), out v)) return;
                w.Factor = v; w.Db = t.Trim().EndsWith("db", StringComparison.OrdinalIgnoreCase);
                InvalidateVisual();
                if (Turned != null) Turned();
            });
        }
        void Type(Point at, double wide, string text, Action<string> done)
        {
            if (typing != null) Children.Remove(typing);
            var box = typing = new TextBox { Text = text, Width = wide };
            SetLeft(box, Math.Max(0, at.X)); SetTop(box, at.Y);
            Children.Add(box);
            if (at.X + wide > Width) Width = at.X + wide;
            Action<bool> end = yes => { if (typing != box) return; typing = null; string t = box.Text.Trim().Replace(" ", ""); Children.Remove(box); if (yes) done(t); Lay(); };
            box.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
            box.LostKeyboardFocus += (s, e) => end(true);
            box.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { end(true); e.Handled = true; } else if (e.Key == Key.Escape) { end(false); e.Handled = true; } };
        }
    }
}
