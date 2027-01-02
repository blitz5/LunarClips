using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Sovereign
{
    /// <summary>A scroll wheel. When you scroll, its ridges roll the same way.</summary>
    class WheelArt : FrameworkElement
    {
        /// <summary>A key with this for a name gets a wheel drawn on it.</summary>
        public const string Sign = "\u2195";

        static readonly DependencyProperty RollProperty = DependencyProperty.Register("Roll", typeof(double), typeof(WheelArt), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        readonly Color fill, edge, ridge;
        readonly double line;

        public Color Halo = Colors.Transparent;   // a soft light round it
        public double Turned { get; private set; }   // how many ridges it has rolled: up is less, down is more

        public WheelArt(double w, double h, Color fill, Color edge, double line, Color ridge)
        {
            Width = w; Height = h;
            this.fill = fill; this.edge = edge; this.line = line; this.ridge = ridge;
            IsHitTestVisible = false;
        }

        /// <summary>One for a key: just lines, in the colour the key's letters have.</summary>
        public static WheelArt For(Color ink, double size)
        {
            double h = size * 1.35;
            return new WheelArt(h * 0.62, h, Colors.Transparent, ink, Math.Max(1.4, h * 0.075), ink) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }

        public void Turn(bool up)
        {
            Turned += up ? -1 : 1;
            BeginAnimation(RollProperty, new DoubleAnimation(Turned, TimeSpan.FromMilliseconds(170)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        }

        protected override void OnRender(DrawingContext d)
        {
            if (Halo.A > 0) Ink.Box(d, 0, 0, Width, Height, Width / 2, null, Ink.P(Halo, 5));
            Draw(d, 0, 0, Width, Height, fill, edge, line, ridge, (double)GetValue(RollProperty));
        }

        public static void Draw(DrawingContext d, double x, double y, double w, double h, Color fill, Color edge, double line, Color ridge, double roll)
        {
            bool solid = fill.A > 128;
            Ink.Box(d, x + line / 2, y + line / 2, w - line, h - line, (w - line) / 2, solid ? Round(fill) : fill.A > 0 ? Ink.B(fill) : null, Ink.P(edge, line));
            // the ridges on the half you see: closer together and fainter towards the ends, as it's round
            int Seen = solid ? 7 : 4;
            double part = roll - Math.Floor(roll), high = h / 2 - line * 1.6;
            for (int i = 0; i < Seen; i++)
            {
                double turn = (i + part) / Seen * Math.PI, side = Math.Sin(turn);
                if (side < 0.2) continue;
                double at = y + h / 2 - Math.Cos(turn) * high, half = (w / 2 - line * 1.9) * (0.55 + 0.45 * side);
                Ink.Line(d, Ink.P(Ink.A(ridge, ridge.A / 255.0 * side), Math.Max(1, h * (solid ? 0.045 : 0.07) * side)), x + w / 2 - half, at, x + w / 2 + half, at);
            }
        }

        /// <summary>Its ends turn away from you, into the dark.</summary>
        static Brush Round(Color c)
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            g.GradientStops.Add(new GradientStop(Ink.Dark(c, 0.62), 0));
            g.GradientStops.Add(new GradientStop(c, 0.3));
            g.GradientStops.Add(new GradientStop(Ink.Light(c, 0.3), 0.46));
            g.GradientStops.Add(new GradientStop(c, 0.66));
            g.GradientStops.Add(new GradientStop(Ink.Dark(c, 0.62), 1));
            g.Freeze();
            return g;
        }

        /// <summary>The wheel that's somewhere on this key; null when there's none that rolls.</summary>
        public static WheelArt In(object on)
        {
            var it = on as WheelArt;
            if (it != null) return it;
            var box = on as Decorator;
            if (box != null) return In(box.Child);
            var panel = on as Panel;
            if (panel != null) foreach (var c in panel.Children) { it = In(c); if (it != null) return it; }
            return null;
        }
    }
}
