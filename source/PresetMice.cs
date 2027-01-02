using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Sovereign
{
    /// <summary>One mouse, seen from above. Sovereign draws these itself: no maker's pictures or logos are in here. Its
    /// buttons are cut out of its own outline, so what lights up is exactly the button you pressed.</summary>
    class MouseShape
    {
        public string Outline;            // about 100 wide; the middle of the wheel is at X = Mid
        public double H = 200, Mid = 50, Split = 92;   // where the main buttons end
        public double WheelY = 26, WheelW = 13, WheelH = 32;
        public double Bend = 6;           // how far the end of the buttons curves
        public double[] Sides = { 80, 98, 118 };   // top, middle and bottom of the two side buttons
        public double SideX = 5;          // the outline's left edge where they are
        public string More = "";          // holes, frame, grid, rest, wings, wing, cable, ball, band, solid, stripe, dpi
        public double Shine = 1;
    }

    class MouseView : Canvas, IMouse
    {
        public static readonly Dictionary<string, MouseShape> Shapes = new Dictionary<string, MouseShape>
        {
            // egg-shaped, the same on both sides
            { "egg", new MouseShape { Outline = "M 50,3 C 74,3 89,9 91,32 C 93,54 89,72 90,94 C 91,114 97,128 96,150 C 95,180 77,197 50,197 C 23,197 5,180 4,150 C 3,128 9,114 10,94 C 11,72 7,54 9,32 C 11,9 26,3 50,3 Z", SideX = 8, More = "" } },
            // long and low, buttons that flare out at the front
            { "low", new MouseShape { Outline = "M 54,8 L 78,2 C 91,3 96,12 95,30 C 93,58 85,74 86,98 C 87,120 97,136 95,158 C 92,184 74,197 50,197 C 26,197 8,184 5,158 C 3,136 13,120 14,98 C 15,74 7,58 5,30 C 4,12 9,3 22,2 L 46,8 Z", Split = 84, Bend = -5, SideX = 12, Sides = new[] { 78.0, 97, 117 }, WheelY = 24 } },
            // shaped for a right hand: a hollow for the thumb, a wide right side
            { "ergo", new MouseShape { Outline = "M 44,5 C 66,1 90,4 95,24 C 99,46 93,66 95,92 C 97,116 100,134 96,158 C 91,185 74,198 50,197 C 24,196 6,184 4,156 C 3,134 13,118 12,96 C 11,74 3,58 5,36 C 8,13 24,8 44,5 Z", Mid = 47, Split = 96, SideX = 9, Sides = new[] { 74.0, 95, 117 }, WheelY = 28 } },
            // the same shape, bigger and rounder
            { "big", new MouseShape { Outline = "M 46,4 C 70,1 94,8 96,34 C 97,54 94,72 96,94 C 98,118 101,140 95,162 C 88,187 72,198 50,198 C 25,198 5,186 3,158 C 2,138 9,120 8,98 C 7,78 1,60 4,38 C 8,12 24,7 46,4 Z", Mid = 48, Split = 100, SideX = 6, Sides = new[] { 78.0, 100, 123 }, WheelY = 28, WheelW = 15 } },
            { "holes", new MouseShape { Outline = "M 50,3 C 72,2 90,6 92,28 C 94,52 88,72 89,94 C 90,116 97,130 95,152 C 93,181 76,197 50,197 C 24,197 7,181 5,152 C 3,130 10,116 11,94 C 12,72 6,52 8,28 C 10,6 28,2 50,3 Z", SideX = 9, More = "holes dpi" } },
            { "frame", new MouseShape { Outline = "M 50,4 C 74,3 90,8 91,30 C 92,54 86,72 87,94 C 88,116 95,130 93,152 C 91,180 75,196 50,196 C 25,196 9,180 7,152 C 5,130 12,116 13,94 C 14,72 8,54 9,30 C 10,8 26,3 50,4 Z", SideX = 11, More = "frame" } },
            { "small", new MouseShape { H = 168, Outline = "M 50,3 C 76,3 92,9 94,32 C 96,50 91,64 92,82 C 93,98 97,108 95,124 C 91,150 75,165 50,165 C 25,165 9,150 5,124 C 3,108 7,98 8,82 C 9,64 4,50 6,32 C 8,9 24,3 50,3 Z", Split = 78, SideX = 7, Sides = new[] { 66.0, 82, 99 }, WheelY = 22, WheelH = 28 } },
            // twelve buttons under the thumb
            { "grid", new MouseShape { Outline = "M 52,5 C 74,1 93,6 96,28 C 99,50 95,70 96,94 C 98,118 101,136 96,160 C 91,186 74,198 52,197 C 28,196 5,186 3,158 L 3,66 C 3,50 6,30 14,18 C 22,8 36,8 52,5 Z", Mid = 56, Split = 98, SideX = 4, Sides = null, WheelY = 28, More = "grid" } },
            // a rest that sticks out under the thumb
            { "rest", new MouseShape { Outline = "M 54,5 C 76,2 94,7 96,28 C 99,50 94,70 95,94 C 97,118 100,136 95,160 C 90,186 74,198 54,197 C 36,196 26,188 20,176 C 6,170 1,152 2,132 C 3,116 14,108 18,98 C 20,76 15,58 17,36 C 20,13 36,8 54,5 Z", Mid = 57, Split = 98, SideX = 17, Sides = new[] { 72.0, 90, 109 }, WheelY = 28, WheelW = 14, More = "rest dpi" } },
            // sharp edges and extra buttons beside the wheel
            { "wings", new MouseShape { Outline = "M 40,8 L 52,3 L 86,7 L 94,30 L 90,74 L 97,112 L 98,150 L 86,184 L 62,198 L 36,196 L 16,178 L 2,146 L 4,118 L 16,98 L 12,66 L 14,30 L 24,12 Z", Mid = 55, Split = 100, Bend = 12, SideX = 13, Sides = new[] { 74.0, 93, 112 }, WheelY = 28, WheelW = 15, WheelH = 36, More = "wings stripe" } },
            // the everyday one: a line of light round its back
            { "start", new MouseShape { H = 188, Outline = "M 50,3 C 71,3 87,7 90,28 C 92,48 86,68 87,88 C 88,108 96,120 95,142 C 93,170 76,185 50,185 C 24,185 7,170 5,142 C 4,120 12,108 13,88 C 14,68 8,48 10,28 C 13,7 29,3 50,3 Z", Split = 88, SideX = 11, Sides = new[] { 74.0, 92, 111 }, WheelY = 25, More = "band dpi" } },
            // tall and wide, with a wing for the thumb
            { "master", new MouseShape { H = 196, Outline = "M 58,5 C 80,3 95,12 96,34 C 97,58 94,80 96,104 C 99,130 97,154 87,172 C 77,190 58,194 40,190 C 22,186 6,176 2,154 C -2,132 6,112 14,96 C 20,82 18,60 21,38 C 25,14 40,7 58,5 Z", Mid = 60, Split = 90, SideX = 17, Sides = new[] { 82.0, 97, 113 }, WheelY = 26, WheelW = 17, WheelH = 34, More = "wing dpi" } },
            { "office", new MouseShape { H = 176, Outline = "M 50,3 C 78,3 95,16 96,48 L 97,112 C 97,150 80,173 50,173 C 20,173 3,150 3,112 L 4,48 C 5,16 22,3 50,3 Z", Split = 80, Bend = 10, Sides = null, WheelY = 24, More = "cable" } },
            { "retro", new MouseShape { H = 170, Outline = "M 18,4 L 82,4 C 92,4 96,9 96,18 L 97,146 C 97,160 90,167 78,167 L 22,167 C 10,167 3,160 3,146 L 4,18 C 4,9 8,4 18,4 Z", Split = 66, Bend = 0, Sides = null, WheelH = 0, More = "cable", Shine = 0.5 } },
            { "slim", new MouseShape { H = 186, Outline = "M 50,3 C 76,3 88,16 89,44 L 89,142 C 88,170 76,183 50,183 C 24,183 12,170 11,142 L 11,44 C 12,16 24,3 50,3 Z", Split = 90, Bend = 0, Sides = null, WheelH = 0, More = "solid", Shine = 1.3 } },
            // the ball is moved with the thumb
            { "ball", new MouseShape { Outline = "M 56,5 C 80,3 95,12 96,36 C 97,62 96,84 97,108 C 98,136 96,162 86,180 C 76,196 52,199 34,194 C 14,188 3,170 2,146 C 1,118 8,96 16,74 C 22,56 18,40 24,24 C 31,9 42,6 56,5 Z", Mid = 61, Split = 88, SideX = 20, Sides = null, WheelY = 24, More = "ball" } }
        };

        readonly InputVisual.Lamp[] buttons = new InputVisual.Lamp[5];
        readonly WheelArt roll;   // null: it has no wheel

        /// <summary>face: "" as real as Sovereign can draw it, or a flat style: line, flat, white.</summary>
        public MouseView(string shape, Color shell, Color on, string face = "")
        {
            var s = Shapes[shape];
            Width = 108; Height = s.H + 8;
            var body = Moved(Geometry.Parse(s.Outline), 4, 3);
            double mid = s.Mid + 4, split = s.Split + 3, wy = s.WheelY + 3;
            bool real = face == "", line = face == "line";
            Color rim = line ? on : real ? Ink.Mix(shell, ColorPick.Luminance(shell) > 0.3 ? Ink.Black : Ink.White, 0.30) : Ink.Mix(shell, Ink.On(shell), 0.45);
            Color gap = line ? on : Ink.Mix(shell, Ink.Black, ColorPick.Luminance(shell) > 0.3 ? 0.42 : 0.72);

            // the two buttons, cut out of the outline: everything above the split, less the wheel's slot
            double slot = s.WheelH > 0 ? s.WheelW / 2 + 2.5 : 0;
            Func<bool, Geometry> cut = left =>
            {
                var half = new StreamGeometry();
                using (var c = half.Open())
                {
                    double inner = left ? mid - 1.1 : mid + 1.1, outer = left ? -10 : 120;
                    c.BeginFigure(new Point(outer, -10), true, true);
                    c.LineTo(new Point(inner, -10), true, false);
                    c.LineTo(new Point(inner, split), true, false);
                    c.QuadraticBezierTo(new Point((inner + (left ? 6 : 102)) / 2, split), new Point(left ? 6 : 102, split + s.Bend), true, false);
                    c.LineTo(new Point(outer, split + s.Bend), true, false);
                }
                Geometry g = new CombinedGeometry(GeometryCombineMode.Intersect, body, half);
                if (slot > 0) g = new CombinedGeometry(GeometryCombineMode.Exclude, g, new RectangleGeometry(new Rect(mid - slot, wy - 5, slot * 2, s.WheelH + 10), slot, slot));
                if (s.More.Contains("wings")) g = new CombinedGeometry(GeometryCombineMode.Exclude, g, Ink.Poly(14, 28, 24, 32, 24, 74, 14, 74));
                var flat = g.GetFlattenedPathGeometry(0.1, ToleranceType.Absolute);
                flat.Freeze();
                return flat;
            };
            Geometry l = cut(true), r = cut(false);

            Children.Add(new ArtView(Width, Height, 0, true, (d, t) =>
            {
                if (real)
                {
                    // a soft shadow, the shell lit from above, and a hump that catches the light
                    foreach (double w in new[] { 7.0, 4.5, 2.2 }) d.DrawGeometry(null, Ink.P(Ink.A(Ink.Black, 0.10), w), body);
                    if (s.More.Contains("cable")) Cable(d, mid, shell);
                    d.DrawGeometry(Body(shell, s), null, body);
                    d.PushClip(body);
                    double lightness = ColorPick.Luminance(shell) > 0.3 ? 0.75 : 0.22;
                    d.DrawRectangle(Glare(mid, s.H * 0.68, 42, s.H * 0.30, Ink.A(Ink.White, lightness * s.Shine)), null, Ink.Cover(Width, Height));
                    d.DrawRectangle(Across(shell), null, Ink.Cover(Width, Height));
                    d.Pop();
                    if (!s.More.Contains("solid"))
                    {
                        d.DrawGeometry(Ink.Down(Ink.A(Ink.White, ColorPick.Luminance(shell) > 0.3 ? 0.55 : 0.13), Ink.A(Ink.White, 0.0)), Ink.P(gap, 1.6), l);
                        d.DrawGeometry(Ink.Down(Ink.A(Ink.White, ColorPick.Luminance(shell) > 0.3 ? 0.55 : 0.13), Ink.A(Ink.White, 0.0)), Ink.P(gap, 1.6), r);
                    }
                }
                else
                {
                    if (s.More.Contains("cable")) Ink.Line(d, Ink.P(rim, 3), mid, 0, mid, 5);
                    d.DrawGeometry(Ink.B(line ? Ink.A(Ink.Black, 0.25) : shell), Ink.P(rim, line ? 3 : 2), body);
                    if (!s.More.Contains("solid")) { d.DrawGeometry(null, Ink.P(rim, line ? 2 : 1.5), l); d.DrawGeometry(null, Ink.P(rim, line ? 2 : 1.5), r); }
                }
                Extras(d, s, body, mid, split, shell, gap, on, real);
                if (real) d.DrawGeometry(null, Ink.P(Ink.A(rim, 0.85), 1.4), body);
                if (s.WheelH > 0) Wheel(d, mid, wy, s.WheelW, s.WheelH, real ? Ink.Hex("#1B1D23") : line ? Ink.A(Ink.Black, 0) : Ink.Mix(shell, Ink.On(shell), 0.2), rim, real);
                if (s.Sides != null) for (int i = 0; i < 2; i++) d.DrawGeometry(Ink.B(line ? Ink.A(Ink.Black, 0.2) : Ink.Mix(shell, Ink.Black, 0.35)), Ink.P(real ? gap : rim, 1.3), Side(s, i));
            }));

            buttons[0] = Lamp(d => Lit(d, l, on));
            buttons[1] = Lamp(d => Lit(d, r, on));
            if (s.WheelH > 0)
            {
                var w = new RectangleGeometry(new Rect(mid - s.WheelW / 2, wy, s.WheelW, s.WheelH), s.WheelW / 2, s.WheelW / 2);
                buttons[2] = Lamp(d => Lit(d, w, on));
            }
            if (s.Sides != null) { buttons[4] = Lamp(d => Lit(d, Side(s, 0), on)); buttons[3] = Lamp(d => Lit(d, Side(s, 1), on)); }
            else if (s.More.Contains("grid")) { buttons[4] = Lamp(d => Lit(d, GridKey(0), on)); buttons[3] = Lamp(d => Lit(d, GridKey(1), on)); }
            if (s.WheelH > 0) roll = Rolling(this, new Rect(mid - s.WheelW / 2, wy, s.WheelW, s.WheelH), on);
        }

        /// <summary>The wheel of a mouse, lit, for while you scroll.</summary>
        internal static WheelArt Rolling(Canvas mouse, Rect at, Color on)
        {
            var v = new WheelArt(at.Width, at.Height, on, Ink.Dark(on, 0.35), Math.Max(0.8, at.Width * 0.07), Ink.A(Ink.Black, 0.62)) { Halo = Ink.A(on, 0.45), Opacity = 0 };
            SetLeft(v, at.X);
            SetTop(v, at.Y);
            mouse.Children.Add(v);
            return v;
        }

        static Geometry Moved(Geometry g, double x, double y) { var c = g.Clone(); c.Transform = new TranslateTransform(x, y); var f = c.GetFlattenedPathGeometry(0.05, ToleranceType.Absolute); f.Freeze(); return f; }

        static Brush Body(Color shell, MouseShape s)
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
            g.GradientStops.Add(new GradientStop(Ink.Light(shell, 0.12), 0));
            g.GradientStops.Add(new GradientStop(shell, 0.45));
            g.GradientStops.Add(new GradientStop(Ink.Dark(shell, 0.28), 1));
            g.Freeze();
            return g;
        }

        static Brush Glare(double x, double y, double rx, double ry, Color c)
        {
            var g = new RadialGradientBrush { MappingMode = BrushMappingMode.Absolute, Center = new Point(x, y), GradientOrigin = new Point(x - 4, y - ry * 0.35), RadiusX = rx, RadiusY = ry };
            g.GradientStops.Add(new GradientStop(c, 0));
            g.GradientStops.Add(new GradientStop(Ink.A(c, 0.35), 0.55));
            g.GradientStops.Add(new GradientStop(Ink.A(c, 0), 1));
            g.Freeze();
            return g;
        }

        /// <summary>Its sides fall away into shade.</summary>
        static Brush Across(Color shell)
        {
            double a = ColorPick.Luminance(shell) > 0.3 ? 0.20 : 0.40;
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
            g.GradientStops.Add(new GradientStop(Ink.A(Ink.Black, a), 0));
            g.GradientStops.Add(new GradientStop(Ink.A(Ink.Black, 0), 0.24));
            g.GradientStops.Add(new GradientStop(Ink.A(Ink.Black, 0), 0.76));
            g.GradientStops.Add(new GradientStop(Ink.A(Ink.Black, a), 1));
            g.Freeze();
            return g;
        }

        static void Cable(DrawingContext d, double mid, Color shell)
        {
            Ink.Line(d, Ink.P(Ink.Dark(shell, 0.45), 4.5), mid, 1, mid, 8);
            Ink.Line(d, Ink.P(Ink.Light(shell, 0.1), 1.4), mid - 0.8, 1, mid - 0.8, 6);
        }

        static void Wheel(DrawingContext d, double mid, double y, double w, double h, Color fill, Color rim, bool real)
        {
            if (real) Ink.Box(d, mid - w / 2 - 2.5, y - 4, w + 5, h + 8, w / 2 + 2, Ink.B(Ink.Hex("#0A0B0E")), null);
            Ink.Box(d, mid - w / 2, y, w, h, w / 2, real ? Ink.Across(Ink.Hex("#15171C"), Ink.Hex("#454A55"), Ink.Hex("#15171C")) : Ink.B(fill), real ? null : Ink.P(rim, 1.8));
            if (real) for (double k = y + 5; k < y + h - 3; k += 3.6) Ink.Line(d, Ink.P(Ink.A(Ink.Black, 0.65), 1.2), mid - w / 2 + 2, k, mid + w / 2 - 2, k);
        }

        /// <summary>One of the two buttons under the thumb (0 the front one).</summary>
        static Geometry Side(MouseShape s, int i)
        {
            double x = s.SideX + 4, a = s.Sides[i] + 3 + (i == 1 ? 1 : 0), b = s.Sides[i + 1] + 3;
            return Ink.Path(string.Format(System.Globalization.CultureInfo.InvariantCulture, "M {0},{1} L {2},{3} C {4},{5} {4},{6} {2},{7} L {0},{8} C {9},{10} {9},{11} {0},{1} Z",
                x + 1, a, x + 7, a + 1, x + 9, a + 4, b - 4, b - 1, b, x - 2.5, b - 5, a + 5));
        }

        static Geometry GridKey(int i)
        {
            int row = i / 3, col = i % 3;
            var g = new RectangleGeometry(new Rect(9 + col * 9.4, 74 + row * 13.5, 8.2, 11.6), 2, 2);
            g.Freeze();
            return g;
        }

        static void Extras(DrawingContext d, MouseShape s, Geometry body, double mid, double split, Color shell, Color gap, Color on, bool real)
        {
            string m = s.More;
            if (m.Contains("holes"))
            {
                // a honeycomb you can see through, on the back
                var back = new CombinedGeometry(GeometryCombineMode.Intersect, new EllipseGeometry(new Point(54, 150), 36, 42), new RectangleGeometry(new Rect(0, split + 12, 108, 200)));
                for (int row = 0; row < 9; row++)
                    for (int col = -4; col <= 4; col++)
                    {
                        double x = 54 + (col + (row % 2) * 0.5) * 10.6, y = split + 17 + row * 9.2;
                        if (!back.FillContains(new Point(x, y))) continue;
                        d.DrawGeometry(Ink.B(Ink.Hex("#07080B")), Ink.P(Ink.A(Ink.White, real ? 0.16 : 0.3), 0.7), Hexagon(x, y, 4.5));
                    }
            }
            if (m.Contains("frame"))
            {
                Func<double, double, double, double, double, double, Geometry> tri = (a, b, c, e, f, g) => Ink.Poly(a, b, c, e, f, g);
                foreach (var g in new[] { tri(54, 112, 78, 138, 54, 138), tri(54, 112, 54, 138, 30, 138), tri(24, 108, 48, 108, 26, 132), tri(84, 108, 60, 108, 82, 132), Ink.Poly(28, 144, 52, 144, 52, 182, 34, 172), Ink.Poly(80, 144, 56, 144, 56, 182, 74, 172) })
                    d.DrawGeometry(Ink.B(Ink.Hex("#07080B")), Ink.P(Ink.Mix(shell, Ink.White, 0.25), 1.6), g);
            }
            if (m.Contains("grid")) for (int i = 0; i < 12; i++) d.DrawGeometry(Ink.B(Ink.Mix(shell, Ink.Black, 0.35)), Ink.P(real ? Ink.Mix(shell, on, 0.75) : gap, 1), GridKey(i));
            if (m.Contains("band"))
            {
                var arc = Ink.Path("M 13,146 C 15,166 31,178 54,178 C 77,178 93,166 95,146");
                if (real) d.DrawGeometry(null, Ink.P(Ink.A(on, 0.28), 7), arc);
                d.DrawGeometry(null, Ink.P(on, 2.4), arc);
            }
            if (m == "wing dpi") d.DrawGeometry(null, Ink.P(gap, 1.5), Ink.Path("M 24,116 C 34,136 32,160 36,190"));
            if (m.Contains("rest")) d.DrawGeometry(null, Ink.P(gap, 1.5), Ink.Path("M 24,102 C 26,124 20,140 26,176"));
            if (m.Contains("wings"))
            {
                d.DrawGeometry(Ink.B(Ink.Mix(shell, Ink.Black, 0.35)), Ink.P(gap, 1.2), Ink.Poly(17, 36, 25, 38, 25, 53, 17, 53));
                d.DrawGeometry(Ink.B(Ink.Mix(shell, Ink.Black, 0.35)), Ink.P(gap, 1.2), Ink.Poly(17, 56, 25, 56, 25, 71, 17, 71));
                d.DrawGeometry(Ink.B(Ink.Mix(shell, Ink.Black, 0.25)), Ink.P(gap, 1.3), Ink.Poly(46, 112, 72, 112, 80, 150, 60, 188, 40, 150));
                d.DrawGeometry(null, Ink.P(gap, 1.6), Ink.Path("M 22,106 L 30,130 L 22,172 M 92,108 L 86,132 L 90,170"));
            }
            if (m.Contains("stripe")) d.DrawGeometry(null, Ink.P(on, 2), Ink.Path("M 50,122 L 68,122 L 73,148 L 60,172 L 47,148 Z"));
            if (m.Contains("dpi")) Ink.Box(d, mid - 3.5, split - 12, 7, 11, 2.5, Ink.B(Ink.Mix(shell, Ink.Black, 0.4)), Ink.P(gap, 1));
            if (m.Contains("ball"))
            {
                var p = new Point(24, 118);
                d.DrawEllipse(Ink.B(Ink.Mix(shell, Ink.Black, 0.5)), null, p, 18, 18);
                var g = new RadialGradientBrush(Ink.Light(on, 0.45), Ink.Dark(on, 0.35)) { GradientOrigin = new Point(0.35, 0.3) };
                g.Freeze();
                d.DrawEllipse(g, null, p, 15.5, 15.5);
            }
        }

        static Geometry Hexagon(double x, double y, double r)
        {
            var xy = new double[12];
            for (int i = 0; i < 6; i++) { double a = Math.PI / 3 * i + Math.PI / 6; xy[i * 2] = x + r * Math.Cos(a); xy[i * 2 + 1] = y + r * Math.Sin(a); }
            return Ink.Poly(xy);
        }

        static void Lit(DrawingContext d, Geometry g, Color on)
        {
            d.DrawGeometry(null, Ink.P(Ink.A(on, 0.35), 4), g);
            d.DrawGeometry(Ink.B(Ink.A(on, 0.92)), Ink.P(Ink.Light(on, 0.45), 1), g);
        }

        InputVisual.Lamp Lamp(Action<DrawingContext> draw)
        {
            var v = new ArtView(Width, Height, 0, true, (d, t) => draw(d)) { Opacity = 0 };
            Children.Add(v);
            return new InputVisual.Lamp { Lit = v };
        }

        public void Press(int vk, bool isDown) { }
        public void Move(int dx, int dy) { }
        public void Button(int i, bool isDown) { if (i >= 0 && i < buttons.Length && buttons[i] != null) InputVisual.Light(buttons[i], isDown); }
        public void Wheel(int delta) { if (roll != null) KeysView.Roll(new[] { roll }, delta > 0); }
        public double ButtonLevel(int i) { return buttons[i] == null ? -1 : buttons[i].Lit.Opacity; }
    }
}
