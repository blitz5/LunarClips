using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Sovereign
{
    /// <summary>Sovereign's own small pixel letters, nine dots high.</summary>
    static class PixelInk
    {
        // one letter each: its rows from the top, or "+n" first when it starts n dots further right, "vn" when it starts n rows lower
        const string Letters =
            "A +2 ...x... ...x... ..x.x.. ..x.x.. .x...x. .x...x. .xxxxx. x.....x x.....x;B xxxxx. x...x. x...x. x...x. xxxxx. x....x x....x x....x xxxxx.;" +
            "C ..xxxx. .x....x x...... x...... x...... x...... x...... .x....x ..xxxx.;D xxxxx.. x....x. x.....x x.....x x.....x x.....x x.....x x....x. xxxxx..;" +
            "E xxxxxx x..... x..... x..... xxxxxx x..... x..... x..... xxxxxx;F xxxxxx x..... x..... x..... xxxxxx x..... x..... x..... x.....;" +
            "G ..xxxx. .x....x x...... x...... x...... x...xxx x.....x .x....x ..xxxxx;H x....x x....x x....x x....x xxxxxx x....x x....x x....x x....x;" +
            "I xxx .x. .x. .x. .x. .x. .x. .x. xxx;J .xxx ...x ...x ...x ...x ...x ...x ...x xxx.;" +
            "K x....x x...x. x..x.. x.x... xx.... x.x... x..x.. x...x. x....x;L x.... x.... x.... x.... x.... x.... x.... x.... xxxxx;" +
            "M xx.....xx xx.....xx x.x...x.x x.x...x.x x..x.x..x x..x.x..x x...x...x x...x...x x.......x;N xx....x xx....x x.x...x x.x...x x..x..x x...x.x x...x.x x....xx x....xx;" +
            "O ..xxxx.. .x....x. x......x x......x x......x x......x x......x .x....x. ..xxxx..;P xxxxx. x....x x....x x....x xxxxx. x..... x..... x..... x.....;" +
            "Q ..xxxx.. .x....x. x......x x......x x......x x......x x......x .x....x. ..xxxx.. ....x... .....xxx;R xxxxx.. x....x. x....x. x....x. xxxxx.. x..x... x...x.. x....x. x.....x;" +
            "S .xxxxx. x.....x x...... x...... .xxxxx. ......x ......x x.....x .xxxxx.;T xxxxxxx ...x... ...x... ...x... ...x... ...x... ...x... ...x... ...x...;" +
            "U x.....x x.....x x.....x x.....x x.....x x.....x x.....x .x...x. ..xxx..;V x.....x x.....x x.....x .x...x. .x...x. ..x.x.. ..x.x.. ...x... ...x...;" +
            "W x....x....x x....x....x .x..x.x..x. .x..x.x..x. .x..x.x..x. ..x.x.x.x.. ..x.x.x.x.. ...x...x... ...x...x...;X x.....x .x...x. ..x.x.. ..x.x.. ...x... ..x.x.. ..x.x.. .x...x. x.....x;" +
            "Y x.....x .x...x. .x...x. ..x.x.. ...x... ...x... ...x... ...x... ...x...;Z xxxxxx .....x ....x. ...x.. ...x.. ..x... .x.... x..... xxxxxx;" +
            "0 .xxxx. x....x x....x x....x x....x x....x x....x x....x .xxxx.;1 ..x.. xxx.. ..x.. ..x.. ..x.. ..x.. ..x.. ..x.. xxxxx;2 .xxxx. x....x .....x .....x ....x. ..xx.. .x.... x..... xxxxxx;" +
            "3 .xxxx. x....x .....x .....x ..xxx. .....x .....x x....x .xxxx.;4 ....x. ...xx. ..x.x. .x..x. x...x. xxxxxx ....x. ....x. ....x.;5 xxxxxx x..... x..... x..... xxxxx. .....x .....x x....x .xxxx.;" +
            "6 ..xxx. .x.... x..... x..... xxxxx. x....x x....x x....x .xxxx.;7 xxxxxx .....x ....x. ....x. ...x.. ...x.. ..x... ..x... .x....;8 .xxxx. x....x x....x x....x .xxxx. x....x x....x x....x .xxxx.;" +
            "9 .xxxx. x....x x....x x....x .xxxxx .....x .....x ....x. .xxx..;- v4 xxxx;. v7 x x;, v7 .x .x x.;' x x x;` x. .x;= v3 xxxxxx ...... ...... xxxxxx;" +
            "[ xxx x.. x.. x.. x.. x.. x.. x.. x.. xxx;] xxx ..x ..x ..x ..x ..x ..x ..x ..x xxx;/ ....x ....x ...x. ...x. ..x.. .x... .x... x.... x....;\\ x.... x.... .x... .x... ..x.. ...x. ...x. ....x ....x;" +
            "c v2 .xxxx x.... x.... x.... x.... x.... .xxxx;m v2 x.xx.xx. xx.xx..x x..x...x x..x...x x..x...x x..x...x x..x...x;k x.... x.... x...x x..x. x.x.. xx... x.x.. x..x. x...x;x v2 x...x .x.x. .x.x. ..x.. .x.x. .x.x. x...x";

        class Letter { public double Lead, Wide; public List<Rect> Dots = new List<Rect>(); }
        static readonly Dictionary<char, Letter> letters = Read();

        static Dictionary<char, Letter> Read()
        {
            var all = new Dictionary<char, Letter>();
            foreach (string one in (Letters + ";: v3 x x . . x x").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var f = one.Split(' ');
                var l = new Letter();
                int row = 0;
                foreach (string r in f.Skip(1))
                {
                    if (r[0] == '+') { l.Lead = r[1] - '0'; continue; }
                    if (r[0] == 'v') { row = r[1] - '0'; continue; }
                    l.Wide = Math.Max(l.Wide, r.Length);
                    for (int i = 0; i < r.Length; i++)
                    {
                        if (r[i] != 'x') continue;
                        int from = i;
                        while (i + 1 < r.Length && r[i + 1] == 'x') i++;
                        l.Dots.Add(new Rect(from, row, i + 1 - from, 1));
                    }
                    row++;
                }
                all[f[0][0]] = l;
            }
            // the one that also parts the letters above
            var semi = new Letter { Wide = 2 };
            semi.Dots.Add(new Rect(1, 3, 1, 2)); semi.Dots.Add(new Rect(1, 7, 1, 2)); semi.Dots.Add(new Rect(0, 9, 1, 1));
            all[';'] = semi;
            return all;
        }

        public static bool Has(string s) { return s.Length > 0 && s.All(ch => ch == ' ' || letters.ContainsKey(ch)); }

        /// <summary>How wide it is in dots, with the space after each letter.</summary>
        public static double Wide(string s) { return s.Sum(ch => ch == ' ' ? 4 : letters[ch].Lead + letters[ch].Wide + 1); }

        static readonly Dictionary<string, Geometry> shapes = new Dictionary<string, Geometry>();

        static Geometry Shape(string s)
        {
            Geometry g;
            if (shapes.TryGetValue(s, out g)) return g;
            Geometry all = Geometry.Empty;
            var group = new GeometryGroup { FillRule = FillRule.Nonzero };
            double x = 0;
            foreach (char ch in s)
            {
                if (ch == ' ') { x += 4; continue; }
                var l = letters[ch];
                foreach (var d in l.Dots) { var r = d; r.Offset(x + l.Lead, 0); group.Children.Add(new RectangleGeometry(r)); }
                x += l.Lead + l.Wide + 1;
            }
            all = Geometry.Combine(group, Geometry.Empty, GeometryCombineMode.Union, null);   // one shape, so its outline goes round the outside
            all.Freeze();
            if (shapes.Count > 400) shapes.Clear();
            shapes[s] = all;
            return all;
        }

        /// <summary>Bold pixel letters with their capitals centred on cy. Align: 0 starts at x, 1 centred on it, 2 ends at it.</summary>
        public static void Put(DrawingContext d, string s, double x, double cy, double size, Color c, int align = 1, double outline = 0, double bold = Bold)
        {
            double k = size / 16, w = Wide(s) * k;
            d.PushTransform(new MatrixTransform(k, 0, 0, k, align == 0 ? x : align == 1 ? x - w / 2 : x - w, cy - 4.5 * k));
            var g = Shape(s);
            if (outline > 0) d.DrawGeometry(null, Edge(Colors.Black, bold + outline * 2 / k), g);
            d.DrawGeometry(Ink.B(c), Edge(c, bold), g);
            d.Pop();
        }

        public const double Bold = 0.6;   // how much thicker than one dot the lines are
        static Pen Edge(Color c, double w) { var p = new Pen(Ink.B(c), w) { LineJoin = PenLineJoin.Miter }; p.Freeze(); return p; }
    }

    /// <summary>A key's name in pixel letters, or in plain bold ones where it has a sign those don't.</summary>
    class PixelWord : FrameworkElement
    {
        string text;
        readonly Color c;
        readonly double size, outline;
        public PixelWord(string text, Color c, double size, double outline = 0) { this.text = text; this.c = c; this.size = size; this.outline = outline; IsHitTestVisible = false; }
        public double Bold = PixelInk.Bold;
        public string Text { get { return text; } set { if (text != value) { text = value; InvalidateVisual(); } } }

        protected override void OnRender(DrawingContext d)
        {
            if (text.Length == 0) return;
            double w = ActualWidth, h = ActualHeight;

            if (PixelInk.Has(text)) PixelInk.Put(d, text, w / 2, h / 2 - size * 0.085, Math.Min(size, size * Math.Min(46, w - 4) / (PixelInk.Wide(text) * size / 16)), c, 1, outline, Bold);
            else Ink.Put(d, text, w / 2, h / 2, Math.Min(size, (w - 6) / (text.Length * 0.72)), "Arial, Segoe UI Symbol", FontWeights.Bold, c);
        }
    }

    /// <summary>The light round a key, worked out once for each size and colour and kept as a small picture, so a press
    /// costs nothing to draw.</summary>
    static class Glow
    {
        static readonly Dictionary<string, ImageSource> made = new Dictionary<string, ImageSource>();

        /// <summary>A wide soft light, like a shadow with a blur of size pixels.</summary>
        public static FrameworkElement Soft(double w, double h, Color c, double size) { double s = size / 2; return Make("s", w, h, c, s * 2.6, 2, (x, from, to) => Normal((x - from) / s) - Normal((x - to) / s)); }

        /// <summary>A tight light that falls off quickly, down to almost nothing at size pixels.</summary>
        public static FrameworkElement Tight(double w, double h, Color c, double size)
        {
            double b = size / Math.Log(255 / 2.0);
            Func<double, double> under = x => x < 0 ? 0.5 * Math.Exp(x / b) : 1 - 0.5 * Math.Exp(-x / b);
            return Make("t", w, h, c, size + 4, 1, (x, from, to) => under(x - from) - under(x - to));
        }

        static FrameworkElement Make(string kind, double w, double h, Color c, double room, double dot, Func<double, double, double, double> along)
        {
            string key = string.Format(CultureInfo.InvariantCulture, "{0}{1:0.0},{2:0.0},{3},{4:0}", kind, w, h, c, room);
            ImageSource img;
            int pw = (int)Math.Ceiling((w + room * 2) / dot), ph = (int)Math.Ceiling((h + room * 2) / dot);
            if (!made.TryGetValue(key, out img))
            {
                var across = Enumerable.Range(0, pw).Select(i => along((i + 0.5) * dot, room, room + w)).ToArray();
                var down = Enumerable.Range(0, ph).Select(i => along((i + 0.5) * dot, room, room + h)).ToArray();
                var px = new byte[pw * ph * 4];
                for (int y = 0, at = 0; y < ph; y++)
                    for (int x = 0; x < pw; x++, at += 4)
                    {
                        // the last few pixels fade out, so the light never ends in an edge
                        double end = Math.Min(Math.Min(x + 0.5, pw - x - 0.5), Math.Min(y + 0.5, ph - y - 0.5)) * dot;
                        double a = across[x] * down[y] * c.A / 255.0 * Math.Min(1, end / 8);
                        px[at] = (byte)(c.B * a + 0.5); px[at + 1] = (byte)(c.G * a + 0.5); px[at + 2] = (byte)(c.R * a + 0.5); px[at + 3] = (byte)(255 * a + 0.5);
                    }
                img = BitmapSource.Create(pw, ph, 96, 96, PixelFormats.Pbgra32, null, px, pw * 4);
                img.Freeze();
                if (made.Count > 300) made.Clear();
                made[key] = img;
            }
            return new Image { Source = img, Width = pw * dot, Height = ph * dot, Stretch = Stretch.Fill, Margin = new Thickness(-room, -room, -room - (pw * dot - w - room * 2), -room - (ph * dot - h - room * 2)), IsHitTestVisible = false };
        }

        static double Normal(double z)
        {
            // the bell curve's running total (Abramowitz and Stegun 26.2.17)
            double t = 1 / (1 + 0.2316419 * Math.Abs(z)), p = 0.39894228 * Math.Exp(-z * z / 2) * t * (0.31938153 + t * (-0.356563782 + t * (1.781477937 + t * (-1.821255978 + t * 1.330274429))));
            return z > 0 ? 1 - p : p;
        }
    }

    /// <summary>Draws the path your mouse takes on a pad. The line goes off one side and comes back in on the other, gets
    /// thicker and changes colour while you hold the left button, and fades soon after you stop. In the corner: how far the
    /// mouse has moved on your desk, for a mouse at 400 DPI.</summary>
    class PadTrail
    {
        struct Spot { public double X, Y, T, D; public bool Held, Cut; }

        const double Keep = 0.6, Longest = 150, Wide = 2.5;   // seconds a line stays, how long it gets, how thick it is
        const int Taper = 12;
        readonly List<Spot> line = new List<Spot>();
        readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        readonly double w, h, reach;
        readonly Color c, held;
        readonly bool pixels;
        double x = double.NaN, y, owedX, owedY, travelled;
        string shown = "";
        bool clean;
        public bool Held;
        public readonly ArtView View;

        public PadTrail(double w, double h, Color c, Color held, bool pixels, bool still)
        {
            this.w = w; this.h = h; this.c = c; this.held = held; this.pixels = pixels;
            reach = 0.0505 * Math.Sqrt(w * h / 60000);
            View = new ArtView(w, h, 60, still, (d, t) => { if (still) Sample(d); else Draw(d); }) { ClipToBounds = true };
            View.Busy = () => line.Count > 0 || !clean || shown != Distance;
        }

        public double X { get { return x; } }
        public double Y { get { return y; } }
        public int Points { get { return line.Count; } }
        public int Pieces { get { return line.Count(p => p.Cut); } }

        public string Distance
        {
            get
            {
                double cm = travelled / 400 * 2.54;
                return cm >= 100000 ? (cm / 100000).ToString("0.00", CultureInfo.InvariantCulture) + " km" : cm >= 100 ? (cm / 100).ToString("0.00", CultureInfo.InvariantCulture) + " m" : cm.ToString("0.0", CultureInfo.InvariantCulture) + " cm";
            }
        }

        public void Add(int dx, int dy) { Add(dx, dy, clock.Elapsed.TotalSeconds); }

        void Add(double dx, double dy, double now)
        {
            travelled += Math.Sqrt(dx * dx + dy * dy);
            if (double.IsNaN(x)) { x = w / 2; y = h / 2; owedX = owedY = 0; }   // a new line starts in the middle
            owedX += dx * reach; owedY += dy * reach;
            double step = Math.Sqrt(owedX * owedX + owedY * owedY);
            if (step < 0.4) return;
            double nx = ((x + owedX) % w + w) % w, ny = ((y + owedY) % h + h) % h;
            bool over = Math.Abs(nx - x) > w / 2 || Math.Abs(ny - y) > h / 2;
            x = nx; y = ny; owedX = owedY = 0;
            line.Add(new Spot { X = x, Y = y, T = now, Held = Held, Cut = over || line.Count == 0, D = (line.Count > 0 ? line[line.Count - 1].D : 0) + (over ? 0 : step) });
            int old = 0;
            while (old < line.Count - 1 && line[line.Count - 1].D - line[old].D > Longest) old++;
            Drop(old);
        }

        void Drop(int n)
        {
            if (n <= 0) return;
            line.RemoveRange(0, n);
            if (line.Count > 0 && !line[0].Cut) { var p = line[0]; p.Cut = true; line[0] = p; }
        }

        void Draw(DrawingContext d)
        {
            double now = clock.Elapsed.TotalSeconds;
            int old = 0;
            while (old < line.Count && now - line[old].T > Keep) old++;
            Drop(old);
            clean = line.Count == 0;
            if (clean) x = double.NaN;
            Paint(d, now);
        }

        void Paint(DrawingContext d, double now)
        {
            if (line.Count > 0)
            {
                double fade = Math.Max(0, 1 - (now - line[line.Count - 1].T) / Keep);
                Brush plain = Ink.B(Ink.A(c, fade)), bright = Ink.B(Ink.A(held, Math.Min(1, fade * 1.2)));
                for (int from = 0; from < line.Count; )
                {
                    int to = from + 1;
                    while (to < line.Count && !line[to].Cut) to++;
                    Run(d, from, to - 1, plain, bright);
                    from = to;
                }
                var tip = line[line.Count - 1];
                double r = Wide * (tip.Held ? 1.5 : 1) * 1.2;
                d.DrawEllipse(tip.Held ? bright : plain, null, new Point(tip.X, tip.Y), r, r);
            }
            shown = Distance;
            double size = Math.Max(9, Math.Round(Math.Min(w, h) * 0.085)), pad = Math.Round(size * 0.5), cy = h - pad * 0.55 - size * 0.46;
            if (pixels) PixelInk.Put(d, shown, w - pad, cy, size, Ink.A(c, 0.92), 2);
            else Ink.Put(d, shown, w - pad, cy, size, Ink.Ui, FontWeights.Bold, Ink.A(c, 0.92), 2);
        }

        /// <summary>One unbroken piece of the line: thin where it starts, smooth through every point.</summary>
        void Run(DrawingContext d, int from, int to, Brush plain, Brush bright)
        {
            int thin = Math.Min(to, from + Taper);
            for (int i = from; i < thin; i++)
            {
                bool on = line[i].Held || line[i + 1].Held;
                Stroke(d, from, to, i, i + 1, on ? bright : plain, Wide * (on ? 1.5 : 1) * (i - from + 1) / (thin - from));
            }
            for (int i = thin; i < to; )
            {
                int end = i + 1;
                while (end < to && line[end].Held == line[i].Held) end++;
                Stroke(d, from, to, i, end, line[i].Held ? bright : plain, Wide * (line[i].Held ? 1.5 : 1));
                i = end;
            }
        }

        void Stroke(DrawingContext d, int first, int last, int from, int to, Brush b, double wide)
        {
            var g = new StreamGeometry();
            using (var s = g.Open())
            {
                s.BeginFigure(new Point(line[from].X, line[from].Y), false, false);
                for (int i = from; i < to; i++)
                {
                    Spot p0 = line[Math.Max(first, i - 1)], p1 = line[i], p2 = line[i + 1], p3 = line[Math.Min(last, i + 2)];
                    int parts = Math.Max(1, Math.Min(6, (int)(p2.D - p1.D)));
                    for (int k = 1; k <= parts; k++)
                    {
                        double t = (double)k / parts;
                        s.LineTo(new Point(Curve(p0.X, p1.X, p2.X, p3.X, t), Curve(p0.Y, p1.Y, p2.Y, p3.Y, t)), true, true);
                    }
                }
            }
            g.Freeze();
            d.DrawGeometry(null, Ink.P(b, wide), g);
        }

        // a smooth curve from b to c, on its way from a to d (Catmull and Rom's)
        static double Curve(double a, double b, double c, double d, double t) { return 0.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t * t * t); }

        // a line that's just been drawn, for a thumbnail
        void Sample(DrawingContext d)
        {
            line.Clear();
            travelled = 2000;
            for (int i = 0; i <= 70; i++) { double t = i / 70.0; line.Add(new Spot { X = w * (0.27 + 0.4 * t), Y = h * (0.5 - 0.2 * Math.Sin(t * 5.4)), D = i * 2, Cut = i == 0, Held = t > 0.62 }); }
            Paint(d, 0);
        }
    }
}
