using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Sovereign
{
    /// <summary>
    /// Loudness over pitch: 1 Hz to 30 kHz, +100 to -100 dB, with both rulers. The wheel zooms around the pointer, over a ruler
    /// only that way; the right button drags the picture about.
    /// </summary>
    class ApoGraph : FrameworkElement
    {
        public const double Left = 36, Low = 20, Wide = 1000, High = 500, Top = 30000;
        public double WideZoom, ZoomY = 1;                // WideZoom 0: as wide as there's room for
        public double AtX = -1, AtY = -1;                 // what's at the upper left, in pixels of the whole picture; -1: where it starts
        public double FirstHz = 1;
        public double[] Bands;                            // lines only at these, for an equalizer with fixed bands
        public Func<double, double> Curve;                // Hz to dB
        public Action Moved;
        Point? mouse;
        Point held;

        public ApoGraph() { ClipToBounds = true; Focusable = true; FocusVisualStyle = null; MinHeight = 60; }

        public double ViewW { get { return Math.Max(1, ActualWidth - Left); } }
        public double ViewH { get { return Math.Max(1, ActualHeight - Low); } }
        public double ZoomX { get { return WideZoom > 0 ? WideZoom : Math.Max(0.3, Math.Min(1, ViewW / Wide)); } }
        public double AllW { get { return Wide * ZoomX; } }
        public double AllH { get { return High * ZoomY; } }
        // in the middle of the whole card: a scroll bar at the side counts too
        double Spare { get { return ViewW - AllW + (ViewW - AllW >= 10 && AllH - ViewH > 0.5 ? 10 : 0); } }
        public double FarX { get { return ViewW >= AllW ? -Math.Floor(Spare / 2) : Math.Max(0, Math.Min(AllW - ViewW, AtX < 0 ? Math.Round(OfHz(FirstHz)) : AtX)); } }
        public double FarY { get { return ViewH >= AllH ? -Math.Floor((ViewH - AllH) / 2) : Math.Max(0, Math.Min(AllH - ViewH, AtY < 0 ? Math.Round(OfDb(22)) : AtY)); } }

        // pixels of the whole picture
        protected double OfHz(double hz) { return Math.Log(Math.Max(1e-9, hz)) / Math.Log(Top) * AllW; }
        protected double OfDb(double db) { return (100 - db) / 200 * AllH; }
        // pixels on this control
        public double X(double hz) { return Left + OfHz(hz) - FarX; }
        public double Y(double db) { return OfDb(db) - FarY; }
        public double Hz(double x) { return Math.Pow(Top, (x - Left + FarX) / AllW); }
        public double Db(double y) { return 100 - (y + FarY) / AllH * 200; }

        /// <summary>A curve from an answer's numbers: one dB value for each step of the spectrum.</summary>
        public void Show(float[] gain, int rate)
        {
            if (gain == null || gain.Length < 2) Curve = null;
            else
            {
                double step = rate / 2.0 / gain.Length;
                Curve = hz =>
                {
                    double at = hz / step;
                    int i = (int)at;
                    if (i >= gain.Length - 1) return hz > rate / 2.0 ? double.NaN : gain[gain.Length - 1];
                    double from = i == 0 ? 0.001 : i * step, to = (i + 1) * step;
                    return gain[i] + (gain[i + 1] - gain[i]) * Math.Max(0, Math.Log(hz / from) / Math.Log(to / from));
                };
            }
            InvalidateVisual();
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo i) { base.OnRenderSizeChanged(i); InvalidateVisual(); if (Changed != null) Changed(); }
        internal Action Changed;                          // size, zoom or place: for the scroll bars

        /// <summary>The steps between the lines across: 1, 2 or 5 times 10, 100, ... about 30 pixels apart.</summary>
        double Step()
        {
            double raw = 30 / AllH * 200, tens = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            return raw >= 5 * tens ? 5 * tens : raw >= 2 * tens ? 2 * tens : tens;
        }
        IEnumerable<double> Lines()
        {
            if (Bands != null) { foreach (double b in Bands) yield return b; yield break; }
            for (double tens = 1; tens <= 10000; tens *= 10) for (int i = tens == 1 ? 2 : 1; i < 10 && tens * i < Top; i++) yield return tens * i;      // none at the very ends
        }

        protected override void OnRender(DrawingContext c)
        {
            double w = ActualWidth, h = ActualHeight, x0 = Left, y1 = h - Low;
            c.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            if (w <= Left + 4 || h <= Low + 4) return;
            var view = new Rect(x0, 0, w - x0, y1);
            double fx = FarX, fy = FarY;
            var all = Rect.Intersect(view, new Rect(x0 - fx, -fy, AllW, AllH));
            Brush grid = ApoLook.B("grid"), label = ApoLook.B("faint");

            if (!all.IsEmpty)
            {
                c.PushClip(new RectangleGeometry(all));
                double step = Step();
                for (double db = Math.Floor(Db(all.Bottom) / step) * step; db <= Math.Ceiling(Db(all.Top) / step) * step; db += step) c.DrawRectangle(Math.Abs(db) < 0.0001 ? ApoLook.B("zero") : grid, null, new Rect(all.Left, Math.Floor(OfDb(db)) - fy, all.Width, 1));
                foreach (double hz in Lines()) { double x = Math.Floor(OfHz(hz)) - fx + x0; if (x >= all.Left && x < all.Right) c.DrawRectangle(grid, null, new Rect(x, all.Top, 1, all.Height)); }
                if (Curve != null) Line(c, all);
                Extra(c);
                c.Pop();
            }

            // the numbers at the side and underneath
            double s = Step();
            c.PushClip(new RectangleGeometry(new Rect(0, 0, x0, h)));
            for (double db = Math.Floor(Db(y1) / s) * s; db <= Math.Ceiling(Db(0) / s) * s + 0.001; db += s)
            {
                if (db < -100.001 || db > 100.001) continue;
                double y = Math.Floor(OfDb(db)) - fy;
                if (y > y1 + 8 || y < 5) continue;
                var t = ApoLook.Words(Math.Round(db, 3).ToString("0.###", ApoLine.Inv), 11, label);
                c.DrawText(t, new Point(Math.Round(x0 - 7 - t.Width), Math.Round(y - t.Height / 2)));
            }
            c.Pop();
            var hzs = Lines().ToList();
            c.PushClip(new RectangleGeometry(new Rect(0, y1, w, Low)));
            double full = double.MinValue;                // up to where there's writing
            for (int i = 0; i < hzs.Count; i++)
            {
                double x = Math.Floor(OfHz(hzs[i])) - fx + x0, next = i + 1 < hzs.Count ? OfHz(hzs[i + 1]) - fx + x0 : double.MaxValue;
                if (x < x0 || x > w) continue;
                var t = ApoLook.Words(hzs[i] < 1000 ? ApoLine.Num(hzs[i]) : ApoLine.Num(hzs[i] / 1000) + "k", 11, label);
                if (Bands != null ? x + 1 - t.Width / 2 < full + 7 : t.Width + 6 >= next - x) continue;
                full = x + 1 + t.Width / 2;
                c.DrawText(t, new Point(Math.Round(x + 1 - t.Width / 2), y1 + 2));
            }
            c.Pop();
            if (mouse != null) Where(c, mouse.Value, w, y1);
        }

        void Line(DrawingContext c, Rect all)
        {
            var curve = new StreamGeometry();
            var loud = new StreamGeometry();
            double zero = Y(0), from = all.Left - 1, to = all.Right + 1;
            bool any = false;
            using (var g = curve.Open())
            using (var r = loud.Open())
            {
                bool on = false;
                double last = 0;
                for (double x = from; x <= to; x++)
                {
                    double db = Curve(Hz(x));
                    if (double.IsNaN(db)) { if (on) r.LineTo(new Point(last, zero), false, false); on = false; continue; }
                    double y = Y(Math.Max(-100000, Math.Min(1000, db)));
                    y = Math.Max(all.Top - 2000, Math.Min(all.Bottom + 2000, y));
                    if (!on) { g.BeginFigure(new Point(x, y), false, false); r.BeginFigure(new Point(x, zero), true, true); r.LineTo(new Point(x, Math.Min(zero, y)), false, false); on = true; }
                    else { g.LineTo(new Point(x, y), true, true); r.LineTo(new Point(x, Math.Min(zero, y)), false, false); }
                    if (y < zero) any = true;
                    last = x;
                }
                if (on) r.LineTo(new Point(last, zero), false, false);
            }
            if (any) { c.PushOpacity(0.3); c.DrawGeometry(ApoLook.B("over"), null, loud); c.Pop(); }      // louder than it came in
            var pen = new Pen(ApoLook.B("curve"), 1.6) { LineJoin = PenLineJoin.Round };
            c.DrawGeometry(null, pen, curve);
        }

        /// <summary>What's drawn on top: an equalizer's points.</summary>
        protected virtual void Extra(DrawingContext c) { }

        /// <summary>The pointer's place in numbers, one little box on each ruler.</summary>
        void Where(DrawingContext c, Point p, double w, double y1)
        {
            Pen rim = new Pen(ApoLook.B("line"), 1);
            Brush ink = ApoLook.B("ink"), face = ApoLook.B("pop");
            if (p.Y >= 0 && p.Y < y1)
            {
                var t = ApoLook.Words(Db(p.Y).ToString("0.0", ApoLine.Inv), 11, ink);
                double y = Math.Round(Math.Max(9, Math.Min(y1 - 1, p.Y))), wide = Math.Ceiling(t.Width) + 8;
                c.DrawRoundedRectangle(face, rim, new Rect(Math.Max(0.5, Left - 2.5 - wide), y - 8.5, wide, 17), 5, 5);
                c.DrawText(t, new Point(Math.Max(0.5, Left - 2.5 - wide) + 4, y - t.Height / 2));
            }
            if (p.X >= Left && p.X <= w)
            {
                double hz = Hz(p.X);
                if (hz < 0.95 || hz > Top * 1.02) return;
                var t = ApoLook.Words(hz.ToString("0.0", ApoLine.Inv), 11, ink);
                double half = Math.Ceiling(t.Width / 2) + 5, x = Math.Round(Math.Max(half + 1, Math.Min(w - half - 1, p.X)));
                c.DrawRoundedRectangle(face, rim, new Rect(x - half + 0.5, y1 + 1.5, half * 2, 17), 5, 5);
                c.DrawText(t, new Point(x + 0.5 - t.Width / 2, y1 + 10 - t.Height / 2));
            }
        }

        // ------------------------------------------------------------ zooming and moving
        public void Zoom(int dx, int dy, Point at)
        {
            double hz = Hz(at.X), db = Db(at.Y);
            if (dx != 0) WideZoom = Math.Max(0.5, Math.Min(30, ZoomX * Math.Pow(1.001, dx)));
            if (dy != 0) ZoomY = Math.Max(0.5, Math.Min(30, ZoomY * Math.Pow(1.001, dy)));
            if (dx != 0) AtX = Math.Max(0, Math.Round(OfHz(hz) - (at.X - Left)));
            if (dy != 0) AtY = Math.Max(0, Math.Round(OfDb(db) - at.Y));
            Told();
        }
        public void MoveTo(double x, double y) { AtX = Math.Max(0, x); AtY = Math.Max(0, y); Told(); }
        protected void Told() { InvalidateVisual(); if (Changed != null) Changed(); if (Moved != null) Moved(); }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            Point p = e.GetPosition(this);
            bool side = p.X < Left, under = p.Y > ActualHeight - Low;
            Zoom(side ? 0 : e.Delta, under ? 0 : e.Delta, p);
            e.Handled = true;
        }
        protected override void OnMouseRightButtonDown(MouseButtonEventArgs e) { held = e.GetPosition(this); CaptureMouse(); Cursor = Cursors.SizeAll; e.Handled = true; }
        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { if (IsMouseCaptured) ReleaseMouseCapture(); Cursor = null; e.Handled = true; }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            Point p = e.GetPosition(this);
            if (e.RightButton == MouseButtonState.Pressed && IsMouseCaptured)
            {
                MoveTo(ViewW >= AllW ? AtX : FarX - (p.X - held.X), ViewH >= AllH ? AtY : FarY - (p.Y - held.Y));
                held = p;
            }
            mouse = p;
            InvalidateVisual();
        }
        protected override void OnMouseLeave(MouseEventArgs e) { mouse = null; InvalidateVisual(); }
    }

    /// <summary>The graph with its scroll bars.</summary>
    class ApoPlot : Grid
    {
        public readonly ApoGraph Graph;
        readonly ScrollBar down = new ScrollBar { Orientation = Orientation.Vertical }, across = new ScrollBar { Orientation = Orientation.Horizontal };
        public Action Moved { set { Graph.Moved = value; } }
        bool mine;

        public ApoPlot(ApoGraph graph = null)
        {
            Graph = graph ?? new ApoGraph();
            ColumnDefinitions.Add(new ColumnDefinition()); ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition()); RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            SetColumn(down, 1); SetRow(across, 1);
            Children.Add(Graph); Children.Add(down); Children.Add(across);
            Graph.Changed = Bars;
            down.Scroll += (s, e) => { if (!mine) Graph.MoveTo(Graph.ViewW >= Graph.AllW ? Graph.AtX : Graph.FarX, down.Value); };
            across.Scroll += (s, e) => { if (!mine) Graph.MoveTo(across.Value, Graph.ViewH >= Graph.AllH ? Graph.AtY : Graph.FarY); };
        }
        void Bars()
        {
            mine = true;
            double w = Graph.AllW - Graph.ViewW, h = Graph.AllH - Graph.ViewH;
            down.Visibility = h > 0.5 ? Visibility.Visible : Visibility.Collapsed;
            across.Visibility = w > 0.5 ? Visibility.Visible : Visibility.Collapsed;
            down.Maximum = Math.Max(0, h); down.ViewportSize = Graph.ViewH; down.SmallChange = 20; down.LargeChange = Graph.ViewH; down.Value = Math.Max(0, Graph.FarY);
            across.Maximum = Math.Max(0, w); across.ViewportSize = Graph.ViewW; across.SmallChange = 20; across.LargeChange = Graph.ViewW; across.Value = Math.Max(0, Graph.FarX);
            mine = false;
        }
        public void ZoomTo(double zx, double zy, double x, double y)
        {
            Graph.WideZoom = zx; Graph.ZoomY = zy <= 0 ? 1 : zy; Graph.AtX = x; Graph.AtY = y;
            Graph.InvalidateVisual();
            Bars();
        }
    }

    /// <summary>A graphic equalizer's points, to drag about: each is a pitch and how much louder or quieter it gets.</summary>
    class ApoEqGraph : ApoGraph
    {
        public List<Point> Nodes = new List<Point>();     // X: Hz, Y: dB, from low to high
        public readonly HashSet<int> Picked = new HashSet<int>();
        public Action Turned, PickedNow;                  // a point changed; another one is picked
        int held = -1;
        bool fixedBands { get { return Bands != null; } }
        Point? band;                                      // a box being drawn round some points
        Point bandTo;

        public ApoEqGraph() { FirstHz = 20; Curve = At; }

        /// <summary>Between two points it goes straight, along the pitch; outside it stays as the last one.</summary>
        public double At(double hz)
        {
            if (Nodes.Count == 0) return 0;
            if (hz <= Nodes[0].X) return Nodes[0].Y;
            for (int i = 1; i < Nodes.Count; i++)
                if (hz <= Nodes[i].X)
                {
                    double a = Nodes[i - 1].X, b = Nodes[i].X;
                    return b <= a ? Nodes[i].Y : Nodes[i - 1].Y + (Nodes[i].Y - Nodes[i - 1].Y) * Math.Log(hz / a) / Math.Log(b / a);
                }
            return Nodes[Nodes.Count - 1].Y;
        }

        protected override void Extra(DrawingContext c)
        {
            var rim = new Pen(ApoLook.B("accent"), 1.3);
            for (int i = 0; i < Nodes.Count; i++)
            {
                bool on = Picked.Contains(i);
                var p = new Point(Math.Round(X(Nodes[i].X)), Math.Round(Y(Nodes[i].Y)));
                c.DrawEllipse(ApoLook.B(on ? "accent" : "pop"), rim, p, on ? 7 : 6, on ? 7 : 6);
                if (i >= 99) continue;
                var t = ApoLook.Words((i + 1).ToString(), 8.5, ApoLook.B(on ? "accentInk" : "dim"), true);
                c.DrawText(t, new Point(p.X - t.Width / 2, p.Y - t.Height / 2));
            }
            if (band != null) c.DrawRoundedRectangle(ApoLook.B("hover"), new Pen(ApoLook.B("hotLine"), 1), new Rect(band.Value, bandTo), 4, 4);
        }

        int Hit(Point p)
        {
            for (int i = Nodes.Count - 1; i >= 0; i--) { double dx = X(Nodes[i].X) - p.X, dy = Y(Nodes[i].Y) - p.Y; if (dx * dx + dy * dy <= 42) return i; }
            return -1;
        }

        /// <summary>Puts one point somewhere else and keeps them in order. Returns its number now.</summary>
        public int Put(int i, double hz, double db)
        {
            hz = Math.Max(1, Math.Min(Top, hz)); db = Math.Max(-100, Math.Min(100, db));
            bool on = Picked.Remove(i);
            var list = Nodes.Select((n, k) => new { n, k, on = Picked.Contains(k) }).Where(n => n.k != i).ToList();
            int at = list.Count(n => n.n.X < hz || n.n.X == hz && n.k < i);
            Nodes.RemoveAt(i);
            Nodes.Insert(at, new Point(hz, db));
            Picked.Clear();
            for (int k = 0; k < list.Count; k++) if (list[k].on) Picked.Add(k < at ? k : k + 1);
            if (on) Picked.Add(at);
            InvalidateVisual();
            return at;
        }
        public int Add(double hz, double db)
        {
            int at = Nodes.Count(n => n.X < hz);
            Nodes.Insert(at, new Point(Math.Max(1, Math.Min(Top, hz)), Math.Max(-100, Math.Min(100, db))));
            Picked.Clear(); Picked.Add(at);
            InvalidateVisual();
            return at;
        }
        static double Neat(double hz) { return hz >= 10000 ? Math.Round(hz) : Math.Round(hz, 1); }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Focus();
            e.Handled = true;
            Point p = e.GetPosition(this);
            if (p.X < Left || p.Y > ActualHeight - Low) return;
            int i = Hit(p);
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (i < 0 && e.ClickCount == 2 && !fixedBands) { held = Add(Neat(Hz(p.X)), Math.Round(Db(p.Y), 1)); CaptureMouse(); Tell(true); return; }
            if (i < 0) { if (!ctrl) Picked.Clear(); band = bandTo = p; }
            else if (ctrl) { if (!Picked.Remove(i)) Picked.Add(i); }
            else { if (!Picked.Contains(i)) { Picked.Clear(); Picked.Add(i); } held = i; }
            CaptureMouse();
            Tell(false);
            InvalidateVisual();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (e.LeftButton != MouseButtonState.Pressed || !IsMouseCaptured) return;
            Point p = e.GetPosition(this);
            if (band != null)
            {
                bandTo = p;
                var r = new Rect(band.Value, bandTo);
                if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) Picked.Clear();
                for (int i = 0; i < Nodes.Count; i++) if (r.Contains(new Point(X(Nodes[i].X), Y(Nodes[i].Y)))) Picked.Add(i);
                Tell(false);
                InvalidateVisual();
                return;
            }
            if (held < 0) return;
            double hz = fixedBands ? Nodes[held].X : Neat(Hz(p.X)), db = Math.Round(Db(p.Y), ZoomY < 4 ? 1 : 2), up = db - Nodes[held].Y;
            if (up == 0 && hz == Nodes[held].X) return;
            // the others that are picked go along, up and down
            foreach (int k in Picked.Where(k => k != held).ToList()) Nodes[k] = new Point(Nodes[k].X, Math.Max(-100, Math.Min(100, Math.Round(Nodes[k].Y + up, 2))));
            held = Put(held, hz, db);
            Tell(true);
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { held = -1; band = null; if (IsMouseCaptured) ReleaseMouseCapture(); InvalidateVisual(); e.Handled = true; }
        void Tell(bool turned) { if (turned && Turned != null) Turned(); if (PickedNow != null) PickedNow(); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control) { for (int i = 0; i < Nodes.Count; i++) Picked.Add(i); InvalidateVisual(); Tell(false); e.Handled = true; return; }
            if (Picked.Count == 0) return;
            if (e.Key == Key.Delete && !fixedBands)
            {
                foreach (int i in Picked.OrderByDescending(i => i).ToList()) Nodes.RemoveAt(i);
                Picked.Clear();
            }
            else if (e.Key == Key.Up || e.Key == Key.Down) foreach (int i in Picked.ToList()) Nodes[i] = new Point(Nodes[i].X, Math.Max(-100, Math.Min(100, Nodes[i].Y + (e.Key == Key.Up ? 1 : -1))));
            else if ((e.Key == Key.Left || e.Key == Key.Right) && !fixedBands) foreach (int i in e.Key == Key.Left ? Picked.OrderBy(i => i).ToList() : Picked.OrderByDescending(i => i).ToList()) Put(i, Nodes[i].X + (e.Key == Key.Right ? 1 : -1), Nodes[i].Y);
            else return;
            InvalidateVisual();
            Tell(true);
            e.Handled = true;
        }
    }
}
