using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Sovereign
{
    /// <summary>The editor's timeline: times along the top, the video and its cuts, and one row per sound with its volume
    /// drawn on it. It changes the edit it is given and says so; the editor around it does the rest.</summary>
    sealed class EditTimeline : FrameworkElement
    {
        public const double RulerH = 24, VideoH = 50, LaneH = 46, Gap = 5;
        public ClipEdit Edit;
        public float[][] Peaks = new float[0][];
        public List<ClipMark> Marks = new List<ClipMark>();
        public ImageSource Strip;                 // small pictures along the video, edge to edge
        public Color Accent = Colors.SkyBlue;
        public int Part = -1, DotLane = -1, Dot = -1;   // what's picked
        public double GapT = -1;                  // a moment in the cut-out stretch that's picked
        public Action<double> Seek;               // the playhead was moved
        public Action<bool> Scrubbing;            // the mouse took hold (true) or let go
        public Action Before, Changed;            // about to change the edit; changed it

        double at, viewA, viewLen = 1;
        readonly DrawingVisual head = new DrawingVisual();
        static readonly Typeface Face = new Typeface("Segoe UI");

        enum Hold { None, Scrub, Start, End, Split, Dot, Volume }
        Hold hold;
        int holdPart, holdLane, holdDot;
        double downX, downY, downDb;
        bool moved;

        public EditTimeline()
        {
            AddVisualChild(head);
            ClipToBounds = true;
            Cursor = Cursors.Arrow;
        }
        protected override int VisualChildrenCount { get { return 1; } }
        protected override Visual GetVisualChild(int index) { return head; }

        public static double HeightFor(int lanes) { return RulerH + VideoH + lanes * (LaneH + Gap) + 2; }
        protected override Size MeasureOverride(Size a) { return new Size(double.IsInfinity(a.Width) ? 400 : a.Width, HeightFor(Edit == null ? 1 : Edit.Lanes.Count)); }

        // ------------------------------------------------------------ time and place
        public double ViewA { get { return viewA; } }
        public double ViewLen { get { return viewLen; } }
        public double X(double t) { return (t - viewA) / viewLen * ActualWidth; }
        public double TimeAt(double x) { return Math.Max(0, Math.Min(Edit.Duration, viewA + x / Math.Max(1, ActualWidth) * viewLen)); }
        public static double LaneTop(int i) { return RulerH + VideoH + Gap + i * (LaneH + Gap); }
        int LaneAt(double y) { for (int i = 0; i < Edit.Lanes.Count; i++) if (y >= LaneTop(i) && y < LaneTop(i) + LaneH) return i; return -1; }
        public static double DbY(int lane, double db) { double f = (Math.Max(ClipEdit.Silent, Math.Min(ClipEdit.Loudest, db)) - ClipEdit.Silent) / (ClipEdit.Loudest - ClipEdit.Silent); return LaneTop(lane) + 5 + (1 - f) * (LaneH - 10); }
        static double YDb(int lane, double y) { double f = 1 - (y - LaneTop(lane) - 5) / (LaneH - 10); return ClipEdit.Silent + Math.Max(0, Math.Min(1, f)) * (ClipEdit.Loudest - ClipEdit.Silent); }
        // near 0 it catches, so "as it was" is easy to find again
        static double Catch(double db) { return Math.Abs(db) < 1.2 ? 0 : Math.Round(db * 2) / 2; }

        public void ShowAll() { viewA = 0; viewLen = Math.Max(0.1, Edit.Duration); InvalidateVisual(); }

        public void Zoom(double factor, double around)
        {
            double t = viewA + around * viewLen;
            viewLen = Math.Max(Math.Min(Edit.Duration, 12 / Edit.Fps), Math.Min(Edit.Duration, viewLen * factor));
            viewA = Math.Max(0, Math.Min(Edit.Duration - viewLen, t - around * viewLen));
            InvalidateVisual();
        }

        public void Pan(double part)
        {
            viewA = Math.Max(0, Math.Min(Edit.Duration - viewLen, viewA + part * viewLen));
            InvalidateVisual();
        }

        public double At
        {
            get { return at; }
            set
            {
                at = value;
                if (Edit != null && hold != Hold.Scrub && viewLen < Edit.Duration - 0.01 && (at < viewA || at > viewA + viewLen))
                {
                    viewA = Math.Max(0, Math.Min(Edit.Duration - viewLen, at - viewLen * 0.1));
                    InvalidateVisual();
                }
                PaintHead();
            }
        }

        void PaintHead()
        {
            using (var dc = head.RenderOpen())
            {
                if (Edit == null || ActualWidth <= 0) return;
                double x = Math.Round(X(at)) + 0.5;
                if (x < -8 || x > ActualWidth + 8) return;
                var pen = new Pen(Brushes.White, 1.5);
                pen.Freeze();
                dc.DrawLine(pen, new Point(x, 8), new Point(x, ActualHeight));
                dc.DrawRoundedRectangle(Brushes.White, null, new Rect(x - 5, 2, 10, 12), 3, 3);
            }
        }

        // ------------------------------------------------------------ drawing
        FormattedText Text(string s, double size, Brush b) { return new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip); }
        static Pen P(Brush b, double w) { var p = new Pen(b, w); p.Freeze(); return p; }

        protected override void OnRenderSizeChanged(SizeChangedInfo i) { base.OnRenderSizeChanged(i); PaintHead(); }

        protected override void OnRender(DrawingContext dc)
        {
            double W = ActualWidth, H = ActualHeight;
            if (Edit == null || W < 10) return;
            var e = Edit;
            var accent = UI.Alpha(Accent, 0xFF);
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, W, H));

            // times: a step that leaves room for the text, whole frames when it's zoomed in that far
            var muted = UI.Hex("#8E8E95");
            double[] steps = { 1 / e.Fps, 2 / e.Fps, 5 / e.Fps, 10 / e.Fps, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800 };
            double step = steps.First(s => s / viewLen * W >= 74 || s >= 1800);
            for (double t = Math.Floor(viewA / step) * step; t <= viewA + viewLen + step; t += step)
            {
                double x = Math.Round(X(t)) + 0.5;
                if (x < -40 || x > W) continue;
                dc.DrawLine(P(UI.Hex("#33FFFFFF"), 1), new Point(x, RulerH - 7), new Point(x, RulerH - 1));
                string s = step < 0.5 ? "f " + Math.Round(t * e.Fps).ToString(CultureInfo.InvariantCulture)
                    : (int)(t / 60) + ":" + ((int)(t % 60 + 1e-6)).ToString("00") + (step < 1 ? "." + (int)Math.Round(t * 10 % 10) : "");
                dc.DrawText(Text(s, 10.5, muted), new Point(x + 4, 4));
            }

            // the video
            double vy = RulerH;
            var laneBack = UI.Hex("#0FFFFFFF");
            double x0 = X(0), x1 = X(e.Duration);
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, W, H)));
            dc.PushClip(new RectangleGeometry(new Rect(x0, vy, Math.Max(1, x1 - x0), VideoH), 7, 7));
            dc.DrawRectangle(UI.Hex("#1A1A1D"), null, new Rect(x0, vy, Math.Max(1, x1 - x0), VideoH));
            if (Strip != null) dc.DrawImage(Strip, new Rect(x0, vy, Math.Max(1, x1 - x0), VideoH));
            dc.Pop();
            for (int i = 0; i < e.Lanes.Count; i++)
            {
                double top = LaneTop(i);
                dc.DrawRoundedRectangle(laneBack, null, new Rect(x0, top, Math.Max(1, x1 - x0), LaneH), 7, 7);
                if (i < Peaks.Length) Wave(dc, i, W);
            }

            // what's cut out: dark, with the pictures and sound still showing through
            var dark = UI.Hex("#C8080809");
            Action<double, double> gap = (a, b) =>
            {
                double ga = X(a), gb = X(b);
                if (gb - ga < 0.5 || gb < 0 || ga > W) return;
                dc.DrawRectangle(dark, null, new Rect(ga, vy, gb - ga, H - vy));
                bool picked = GapT >= a && GapT < b;
                dc.DrawRectangle(null, P(picked ? accent : UI.Hex("#2EFFFFFF"), picked ? 1.5 : 1), new Rect(ga + 0.5, vy + 0.5, Math.Max(0, gb - ga - 1), VideoH - 1));
                if (gb - ga > 54) dc.DrawText(Text("cut out", 11, muted), new Point((ga + gb) / 2 - 18, vy + VideoH / 2 - 8));
            };
            double from = 0;
            foreach (var p in e.Parts) { gap(from, p.A); from = p.B; }
            gap(from, e.Duration);

            for (int i = 0; i < e.Parts.Count; i++)
            {
                var p = e.Parts[i];
                double a = X(p.A), b = X(p.B);
                if (b < 0 || a > W) continue;
                bool picked = i == Part;
                dc.DrawRoundedRectangle(picked ? UI.Alpha(Accent, 0x38) : null, P(picked ? accent : UI.Alpha(Accent, 0x99), picked ? 2 : 1.2), new Rect(a + 1, vy + 1, Math.Max(1, b - a - 2), VideoH - 2), 7, 7);
                foreach (double hx in new[] { a + 3, b - 6 })   // something to take hold of
                    if (b - a > 16) dc.DrawRoundedRectangle(accent, null, new Rect(hx, vy + VideoH / 2 - 9, 3, 18), 1.5, 1.5);
            }

            // the volume of each sound, over its wave
            for (int i = 0; i < e.Lanes.Count; i++)
            {
                var l = e.Lanes[i];
                var line = l.Muted || !l.InMix ? UI.Hex("#55FFFFFF") : (Brush)UI.Hex("#F2C14E");
                var pts = new List<Point>();
                pts.Add(new Point(x0, DbY(i, l.Dots.Count == 0 ? l.Db : l.Db + l.Dots[0].Db)));
                foreach (var d in l.Dots) pts.Add(new Point(X(d.T), DbY(i, l.Db + d.Db)));
                pts.Add(new Point(x1, pts[pts.Count - 1].Y));
                for (int k = 1; k < pts.Count; k++) dc.DrawLine(P(line, 1.6), pts[k - 1], pts[k]);
                for (int k = 0; k < l.Dots.Count; k++)
                {
                    bool picked = DotLane == i && Dot == k;
                    dc.DrawEllipse(picked ? Brushes.White : line, P(UI.Hex("#0C0C0E"), 1.5), pts[k + 1], picked ? 6 : 5, picked ? 6 : 5);
                }
            }

            foreach (var m in Marks)
            {
                double x = Math.Round(X(m.T)) + 0.5;
                if (x < -6 || x > W + 6) continue;
                var c = MarkBrush(m);
                dc.DrawLine(P(c, 1), new Point(x, 14), new Point(x, vy + VideoH));
                var g = new StreamGeometry();
                using (var gc = g.Open()) { gc.BeginFigure(new Point(x - 5, 11), true, true); gc.PolyLineTo(new[] { new Point(x + 5, 11), new Point(x + 5, 17), new Point(x, 22), new Point(x - 5, 17) }, false, false); }
                g.Freeze();
                dc.DrawGeometry(c, null, g);
            }
            dc.Pop();
        }

        public static Brush MarkBrush(ClipMark m) { return m.Kind == "kill" ? UI.Hex("#FF6B6B") : m.Kind == "death" ? UI.Hex("#8E8E95") : UI.Hex("#5AD19A"); }

        void Wave(DrawingContext dc, int lane, double W)
        {
            var l = Edit.Lanes[lane];
            var pk = Peaks[lane];
            if (pk.Length == 0) return;
            double mid = LaneTop(lane) + LaneH / 2, half = LaneH / 2 - 4;
            int px = (int)Math.Ceiling(W);
            var hs = new double[px];
            for (int x = 0; x < px; x++)
            {
                double t = viewA + x / W * viewLen;
                int a = (int)(t * MixPlayer.PeaksPerSecond), b = (int)((viewA + (x + 1) / W * viewLen) * MixPlayer.PeaksPerSecond);
                if (a >= pk.Length) break;
                float top = 0;
                for (int i = Math.Max(0, a); i <= b && i < pk.Length; i++) if (pk[i] > top) top = pk[i];
                hs[x] = Math.Min(1, Math.Sqrt(Math.Min(1, top * ClipEdit.Gain(l, t)))) * half;   // quiet sound stays visible
            }
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(0, mid), true, true);
                for (int x = 0; x < px; x++) c.LineTo(new Point(x, mid - Math.Max(0.5, hs[x])), false, false);
                for (int x = px - 1; x >= 0; x--) c.LineTo(new Point(x, mid + Math.Max(0.5, hs[x])), false, false);
            }
            g.Freeze();
            dc.DrawGeometry(l.Muted || !l.InMix ? UI.Hex("#2BFFFFFF") : UI.Alpha(Accent, 0x8C), null, g);
        }

        // ------------------------------------------------------------ mouse
        struct Target { public Hold H; public int Part, Lane, Dot; }

        Target Find(Point p)
        {
            var r = new Target { H = Hold.Scrub, Part = -1, Lane = -1, Dot = -1 };
            if (p.Y >= RulerH && p.Y < RulerH + VideoH)
            {
                double best = 8;
                for (int i = 0; i < Edit.Parts.Count; i++)
                {
                    double a = Math.Abs(X(Edit.Parts[i].A) - p.X), b = Math.Abs(X(Edit.Parts[i].B) - p.X);
                    bool split = i > 0 && Edit.Parts[i].A - Edit.Parts[i - 1].B < 0.0005;
                    if (a < best || (split && a == best)) { best = a; r.H = split ? Hold.Split : Hold.Start; r.Part = i; }
                    if (b < best) { best = b; r.H = Hold.End; r.Part = i; }
                }
                return r;
            }
            int lane = LaneAt(p.Y);
            if (lane < 0) return r;
            var l = Edit.Lanes[lane];
            r.Lane = lane;
            for (int i = 0; i < l.Dots.Count; i++)
                if (Math.Abs(X(l.Dots[i].T) - p.X) < 9 && Math.Abs(DbY(lane, l.Db + l.Dots[i].Db) - p.Y) < 9) { r.H = Hold.Dot; r.Dot = i; return r; }
            if (Math.Abs(DbY(lane, ClipEdit.DbAt(l, TimeAt(p.X))) - p.Y) < 7) r.H = Hold.Volume;
            return r;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { e.Handled = true; if (Edit == null) return; CaptureMouse(); Down(e.GetPosition(this), e.ClickCount); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { e.Handled = true; ReleaseMouseCapture(); }
        protected override void OnLostMouseCapture(MouseEventArgs e) { Up(); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (Edit == null) return;
            var p = e.GetPosition(this);
            if (hold != Hold.None) { MoveTo(p); return; }
            var h = Find(p);
            Cursor = h.H == Hold.Start || h.H == Hold.End || h.H == Hold.Split ? Cursors.SizeWE : h.H == Hold.Dot ? Cursors.SizeAll : h.H == Hold.Volume ? Cursors.SizeNS : Cursors.Arrow;
            string tip = h.H == Hold.Dot ? VolumeText(Edit.Lanes[h.Lane].Db + Edit.Lanes[h.Lane].Dots[h.Dot].Db) + "  ·  drag it, right-click removes it"
                : h.H == Hold.Volume ? VolumeText(ClipEdit.DbAt(Edit.Lanes[h.Lane], TimeAt(p.X))) + "  ·  drag for the whole track, double-click for a point"
                : h.H == Hold.Split ? "Drag either way to cut something out here" : h.H == Hold.Start || h.H == Hold.End ? "Drag to cut more out, or bring it back" : null;
            if (!object.Equals(ToolTip, tip)) ToolTip = tip;
        }
        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (Edit == null) return;
            var h = Find(e.GetPosition(this));
            if (h.H == Hold.Dot) { DotLane = h.Lane; Dot = h.Dot; RemoveDot(); }
        }
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if (Edit == null) return;
            e.Handled = true;
            if ((Keyboard.Modifiers & (ModifierKeys.Shift)) != 0) Pan(e.Delta > 0 ? -0.12 : 0.12);
            else Zoom(e.Delta > 0 ? 0.8 : 1.25, e.GetPosition(this).X / Math.Max(1, ActualWidth));
        }

        public static string VolumeText(double db) { return db <= ClipEdit.Silent + 0.01 ? "silent" : Math.Abs(db) < 0.05 ? "as recorded" : (db > 0 ? "+" : "\u2212") + Math.Abs(db).ToString("0.#", CultureInfo.InvariantCulture) + " dB"; }

        internal void Down(Point p, int clicks)
        {
            var h = Find(p);
            hold = h.H; holdPart = h.Part; holdLane = h.Lane; holdDot = h.Dot;
            downX = p.X; downY = p.Y; moved = false;
            DotLane = Dot = -1;
            if (h.H == Hold.Dot) { DotLane = h.Lane; Dot = h.Dot; downDb = Edit.Lanes[h.Lane].Dots[h.Dot].Db; }
            if (h.H == Hold.Volume) downDb = Edit.Lanes[h.Lane].Db;
            if (clicks >= 2 && h.H == Hold.Volume) { AddDot(h.Lane, TimeAt(p.X)); hold = Hold.Dot; holdLane = h.Lane; holdDot = Dot; downDb = Edit.Lanes[h.Lane].Dots[Dot].Db; return; }
            if (p.Y >= RulerH && p.Y < RulerH + VideoH)
            {
                double t = TimeAt(p.X), a, b;
                Part = h.Part >= 0 && h.H != Hold.Split ? h.Part : Edit.PartAt(t);
                GapT = Part < 0 && Edit.GapAt(t, out a, out b) ? t : -1;
                if (clicks >= 2 && GapT >= 0) { BringBack(); hold = Hold.None; return; }
            }
            if (Scrubbing != null) Scrubbing(true);
            if (h.H == Hold.Scrub)
            {
                double t = TimeAt(p.X);
                if (p.Y < RulerH) foreach (var m in Marks) if (Math.Abs(X(m.T) - p.X) < 6) t = m.T;   // a flag: exactly there
                if (Seek != null) Seek(t);
            }
            InvalidateVisual();
        }

        internal void MoveTo(Point p)
        {
            if (hold == Hold.None) return;
            if (hold == Hold.Scrub) { if (Seek != null) Seek(TimeAt(p.X)); return; }
            if (!moved)
            {
                if (Math.Abs(p.X - downX) < 3 && Math.Abs(p.Y - downY) < 3) return;
                moved = true;
                if (Before != null) Before();
                if (hold == Hold.Split) { if (p.X < downX) { hold = Hold.End; holdPart--; } else hold = Hold.Start; }   // the side you pull it to opens
            }
            if (hold == Hold.Start || hold == Hold.End)
            {
                double t = Edit.MoveEnd(holdPart, hold == Hold.Start, TimeAt(p.X));
                if (Seek != null) Seek(hold == Hold.Start ? t : Math.Max(0, t - 1 / Edit.Fps));   // shows the first, or the last, picture that stays
            }
            else if (hold == Hold.Volume)
            {
                Edit.Lanes[holdLane].Db = Math.Max(ClipEdit.Silent, Math.Min(ClipEdit.Loudest, Catch(downDb + YDb(holdLane, p.Y) - YDb(holdLane, downY))));
            }
            else if (hold == Hold.Dot)
            {
                var l = Edit.Lanes[holdLane];
                double lo = holdDot > 0 ? l.Dots[holdDot - 1].T + 0.01 : 0, hi = holdDot + 1 < l.Dots.Count ? l.Dots[holdDot + 1].T - 0.01 : Edit.Duration;
                l.Dots[holdDot].T = Math.Max(lo, Math.Min(hi, TimeAt(p.X)));
                l.Dots[holdDot].Db = Catch(YDb(holdLane, p.Y)) - l.Db;
            }
            if (Changed != null) Changed();
            InvalidateVisual();
        }

        internal void Up()
        {
            if (hold == Hold.None) return;
            hold = Hold.None;
            if (Scrubbing != null) Scrubbing(false);
        }

        public void AddDot(int lane, double t)
        {
            var l = Edit.Lanes[lane];
            double db = ClipEdit.DotsAt(l, t);
            if (Before != null) Before();
            int at2 = l.Dots.Count(d => d.T <= t);
            l.Dots.Insert(at2, new ClipEdit.Dot { T = t, Db = db });
            DotLane = lane; Dot = at2;
            if (Changed != null) Changed();
            InvalidateVisual();
        }

        public bool RemoveDot()
        {
            if (DotLane < 0 || Dot < 0 || Dot >= Edit.Lanes[DotLane].Dots.Count) return false;
            if (Before != null) Before();
            Edit.Lanes[DotLane].Dots.RemoveAt(Dot);
            DotLane = Dot = -1;
            if (Changed != null) Changed();
            InvalidateVisual();
            return true;
        }

        public bool BringBack()
        {
            double a, b;
            if (GapT < 0 || !Edit.GapAt(GapT, out a, out b)) return false;
            if (Before != null) Before();
            Edit.BringBack(GapT);
            Part = Edit.PartAt(GapT);
            GapT = -1;
            if (Changed != null) Changed();
            InvalidateVisual();
            return true;
        }
    }

    /// <summary>The crop, drawn over the video: drag it around, or its corners.</summary>
    sealed class CropBox : FrameworkElement
    {
        public ClipEdit Edit;
        public int VideoW = 16, VideoH = 9;
        public Action Before, Changed;
        int corner = -2;       // -2: nothing held, -1: the whole box, 0..3: a corner
        Point down;
        double x0, y0, w0, h0;
        bool moved;

        /// <summary>Where the picture is, inside the black bars.</summary>
        public Rect Picture
        {
            get
            {
                double s = Math.Min(ActualWidth / VideoW, ActualHeight / VideoH);
                return new Rect((ActualWidth - VideoW * s) / 2, (ActualHeight - VideoH * s) / 2, VideoW * s, VideoH * s);
            }
        }
        Rect Box { get { var p = Picture; return new Rect(p.X + Edit.CropX * p.Width, p.Y + Edit.CropY * p.Height, Edit.CropW * p.Width, Edit.CropH * p.Height); } }

        protected override void OnRender(DrawingContext dc)
        {
            if (Edit == null || Edit.Shape == "") return;
            var p = Picture; var b = Box;
            var dark = UI.Hex("#B3000000");
            var hole = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(p), new RectangleGeometry(b));
            dc.DrawGeometry(dark, null, hole);
            dc.DrawRectangle(Brushes.Transparent, new Pen(Brushes.White, 1.5), b);
            var thin = new Pen(UI.Hex("#40FFFFFF"), 1);
            for (int i = 1; i < 3; i++)
            {
                dc.DrawLine(thin, new Point(b.X + b.Width * i / 3, b.Y), new Point(b.X + b.Width * i / 3, b.Bottom));
                dc.DrawLine(thin, new Point(b.X, b.Y + b.Height * i / 3), new Point(b.Right, b.Y + b.Height * i / 3));
            }
            foreach (var c in Corners(b)) dc.DrawEllipse(Brushes.White, null, c, 6, 6);
        }

        static Point[] Corners(Rect b) { return new[] { b.TopLeft, b.TopRight, b.BottomRight, b.BottomLeft }; }

        int Find(Point p)
        {
            if (Edit == null || Edit.Shape == "") return -2;
            var c = Corners(Box);
            for (int i = 0; i < 4; i++) if ((c[i] - p).Length < 14) return i;
            return Box.Contains(p) ? -1 : -2;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { if (Down(e.GetPosition(this))) { e.Handled = true; CaptureMouse(); } }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            var p = e.GetPosition(this);
            if (corner == -2) { int c = Find(p); Cursor = c == -1 ? Cursors.SizeAll : c == 0 || c == 2 ? Cursors.SizeNWSE : c == 1 || c == 3 ? Cursors.SizeNESW : null; return; }
            MoveTo(p);
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (corner != -2) { e.Handled = true; ReleaseMouseCapture(); } }
        protected override void OnLostMouseCapture(MouseEventArgs e) { corner = -2; }

        internal bool Down(Point p)
        {
            corner = Find(p);
            if (corner == -2) return false;
            down = p; moved = false;
            x0 = Edit.CropX; y0 = Edit.CropY; w0 = Edit.CropW; h0 = Edit.CropH;
            return true;
        }

        internal void MoveTo(Point p)
        {
            var pic = Picture;
            double dx = (p.X - down.X) / pic.Width, dy = (p.Y - down.Y) / pic.Height;
            if (!moved) { if ((p - down).Length < 2) return; moved = true; if (Before != null) Before(); }
            if (corner == -1)
            {
                Edit.CropX = Math.Max(0, Math.Min(1 - w0, x0 + dx));
                Edit.CropY = Math.Max(0, Math.Min(1 - h0, y0 + dy));
            }
            else
            {
                bool left = corner == 0 || corner == 3, top = corner < 2;
                double fx = left ? x0 + w0 : x0, fy = top ? y0 + h0 : y0;                 // the corner across stays put
                double maxW = left ? fx : 1 - fx, maxH = top ? fy : 1 - fy;
                double w = Math.Max(0.1, Math.Min(maxW, w0 + (left ? -dx : dx))), h = Math.Max(0.1, Math.Min(maxH, h0 + (top ? -dy : dy)));
                double r = ClipEdit.Ratio(Edit.Shape);
                if (r > 0)
                {
                    double k = r / (VideoW / (double)VideoH);   // width per height, in parts of the picture
                    w = Math.Min(Math.Max(w, h * k), Math.Min(maxW, maxH * k));
                    h = w / k;
                }
                Edit.CropW = w; Edit.CropH = h;
                Edit.CropX = left ? fx - w : fx;
                Edit.CropY = top ? fy - h : fy;
            }
            if (Changed != null) Changed();
            InvalidateVisual();
        }
    }
}
