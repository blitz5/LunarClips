using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Sovereign
{
    /// <summary>What a ready-made overlay is drawn with.</summary>
    class ArtLook
    {
        public Color C = Color.FromRgb(0x5A, 0xB4, 0xFF);
        public Color? Base;  // the colour of the thing itself (a mouse's shell, a key), where that can be changed
        public string Text = "", Mouse = "";   // what its buttons say, and the mouse you picked for it
        public int[] Keys;   // the keys you use instead of its own, in the same order; null: its own
        public bool Still;   // a thumbnail: drawn once, and it only moves while the pointer is on it
        public const double W = 1920;
    }

    /// <summary>Something Sovereign draws itself. Fps 0 never changes; 1 or 2 is a clock; 30 moves.</summary>
    class ArtView : FrameworkElement
    {
        readonly Action<DrawingContext, double> draw;
        readonly double fps;
        readonly bool still;
        double time = 3.7;   // what a thumbnail shows: a moment when everything's in the picture
        Stopwatch clock;
        double next;

        public ArtView(double w, double h, double fps, bool still, Action<DrawingContext, double> draw)
        {
            Width = w; Height = h;
            this.fps = fps; this.still = still; this.draw = draw;
            IsHitTestVisible = false;
            if (fps > 0)
            {
                Loaded += (s, e) => { if (!this.still) Play(true); };
                Unloaded += (s, e) => Play(false);
            }
        }

        public bool Playing { get { return clock != null; } }
        public int Draws;   // for the self-test
        public Func<bool> Busy;   // when set: only drawn again while there's something new to show

        public void Play(bool on)
        {
            if (on == Playing || fps <= 0) return;
            if (on) { clock = Stopwatch.StartNew(); next = 0; if (!still) time = 0; Ticker.Add(this); }
            else { clock = null; Ticker.Remove(this); }
            InvalidateVisual();
        }

        void Step()
        {
            if (clock == null) return;
            double now = clock.Elapsed.TotalSeconds;
            if (now < next) return;
            next = now + 1 / fps - 0.008;
            time = still ? 3.7 + now : now;
            if (IsVisible && (Busy == null || Busy())) InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc) { Draws++; draw(dc, time); }

        /// <summary>One clock for everything that moves, running only while something does.</summary>
        static class Ticker
        {
            static readonly List<ArtView> views = new List<ArtView>();
            static DispatcherTimer timer;

            public static void Add(ArtView v)
            {
                if (!views.Contains(v)) views.Add(v);
                if (timer == null) { timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) }; timer.Tick += (s, e) => { foreach (var x in views.ToList()) x.Step(); }; }
                Pace();
                timer.Start();
            }

            public static void Remove(ArtView v) { views.Remove(v); if (views.Count == 0 && timer != null) timer.Stop(); else Pace(); }

            /// <summary>As slow as what's showing allows: a clock on its own needs four looks a second, not thirty.</summary>
            static void Pace()
            {
                if (timer == null || views.Count == 0) return;
                double most = views.Max(v => v.fps);
                timer.Interval = TimeSpan.FromMilliseconds(most > 30 ? 15 : most > 10 ? 33 : most > 2 ? 100 : 250);
            }
        }
    }

    /// <summary>Drawing helpers: colours, brushes, shapes and text with an outline.</summary>
    static class Ink
    {
        public static readonly Color White = Colors.White, Black = Colors.Black;
        public const string Ui = "Segoe UI Variable Display, Segoe UI", Wide = "Bahnschrift, Segoe UI", Mono = "Consolas, Courier New";

        public static Color Hex(string s) { return (Color)ColorConverter.ConvertFromString(s); }
        public static Color A(Color c, double a) { return Color.FromArgb((byte)Math.Max(0, Math.Min(255, c.A * a)), c.R, c.G, c.B); }
        public static Color Mix(Color a, Color b, double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb((byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        }
        public static Color Light(Color c, double t) { return Mix(c, White, t); }
        public static Color Dark(Color c, double t) { return Mix(c, Black, t); }
        static double Lum(Color c)
        {
            Func<byte, double> f = b => { double v = b / 255.0; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); };
            return 0.2126 * f(c.R) + 0.7152 * f(c.G) + 0.0722 * f(c.B);
        }
        /// <summary>This colour for words on something dark: itself if you can read it there, or else lighter until you can.</summary>
        public static Color Readable(Color c, Color on)
        {
            Color best = c;
            for (double t = 0; t <= 1 && (Lum(best) + 0.05) / (Lum(on) + 0.05) < 4.6; t += 0.04) best = Light(c, t);
            return best;
        }
        /// <summary>A bright colour from the rainbow: 0 and 1 are red.</summary>
        public static Color Hue(double h)
        {
            h = (h - Math.Floor(h)) * 6;
            Func<double, byte> part = at => { double k = Math.Abs(((h - at) % 6 + 9) % 6 - 3); return (byte)(255 * Math.Max(0.22, Math.Min(1, k - 1 + 0.22))); };
            return Color.FromRgb(part(0), part(2), part(4));
        }
        /// <summary>Text that reads on a colour: near black or white.</summary>
        public static Color On(Color c) { return ColorPick.Luminance(c) > 0.45 ? Hex("#0B1220") : White; }

        public static Brush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        public static Pen P(Color c, double w) { return P(B(c), w); }
        public static Pen P(Brush b, double w) { var p = new Pen(b, w) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }
        public static Brush Down(Color a, Color b) { var g = new LinearGradientBrush(a, b, 90); g.Freeze(); return g; }
        public static Brush Across(params Color[] cs)
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            for (int i = 0; i < cs.Length; i++) g.GradientStops.Add(new GradientStop(cs[i], cs.Length == 1 ? 0 : (double)i / (cs.Length - 1)));
            g.Freeze();
            return g;
        }
        public static readonly Color[] Bright = { Hex("#FF5C7A"), Hex("#FF9F45"), Hex("#FFD84D"), Hex("#4BD98A"), Hex("#4BB8FF"), Hex("#9B7BFF") };

        public static void Box(DrawingContext d, double x, double y, double w, double h, double r, Brush fill, Pen pen) { d.DrawRoundedRectangle(fill, pen, new Rect(x, y, Math.Max(0, w), Math.Max(0, h)), r, r); }
        public static void Line(DrawingContext d, Pen p, double x1, double y1, double x2, double y2) { d.DrawLine(p, new Point(x1, y1), new Point(x2, y2)); }

        public static Geometry Poly(params double[] xy)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(xy[0], xy[1]), true, true);
                for (int i = 2; i + 1 < xy.Length; i += 2) c.LineTo(new Point(xy[i], xy[i + 1]), true, true);
            }
            g.Freeze();
            return g;
        }

        public static Geometry Path(string s) { var g = Geometry.Parse(s); g.Freeze(); return g; }

        public static FormattedText Text(string s, double size, string font, FontWeight weight, Brush b, bool italic = false)
        {
            return new FormattedText(string.IsNullOrEmpty(s) ? " " : s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(new FontFamily(font), italic ? FontStyles.Italic : FontStyles.Normal, weight, FontStretches.Normal), size, b, 1.0) { MaxLineCount = 1 };
        }

        /// <summary>Text with its capitals centred on cy. Align: 0 starts at x, 1 centred on it, 2 ends at it.</summary>
        public static void Put(DrawingContext d, string s, double x, double cy, double size, string font, FontWeight weight, Color c, int align = 1, bool italic = false)
        {
            var t = Text(s, size, font, weight, B(c), italic);
            d.DrawText(t, At(t, x, cy, size, align));
        }

        static Point At(FormattedText t, double x, double cy, double size, int align)
        {
            double w = t.WidthIncludingTrailingWhitespace;
            return new Point(align == 0 ? x : align == 1 ? x - w / 2 : x - w, cy + 0.35 * size - t.Baseline);
        }

        public static Geometry Shape(string s, double x, double cy, double size, string font, FontWeight weight, int align = 1, bool italic = false)
        {
            var t = Text(s, size, font, weight, Brushes.White, italic);
            return t.BuildGeometry(At(t, x, cy, size, align));
        }

        /// <summary>Text with an outline round it, so it reads on anything.</summary>
        public static void Outlined(DrawingContext d, string s, double x, double cy, double size, string font, FontWeight weight, Brush fill, Color edge, double width, int align = 1, bool italic = false)
        {
            var g = Shape(s, x, cy, size, font, weight, align, italic);
            d.DrawGeometry(null, P(edge, width * 2), g);
            d.DrawGeometry(fill, null, g);
        }

        public static Rect Cover(double w, double h) { return new Rect(0, 0, w, h); }
    }
}
