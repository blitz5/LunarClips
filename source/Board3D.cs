using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace Sovereign
{
    /// <summary>
    /// A keyboard or a mouse in 3D, for Sovereign Tweaks: drag to turn it, click a key or a part to set it. It's all made
    /// here from numbers, no model files. Nothing moves by itself, so it costs nothing while you look at it.
    /// </summary>
    class Board3D : Grid, IInputView
    {
        /// <summary>A key, or a part of the mouse: "left", "right", "wheel" or "body".</summary>
        public class Part
        {
            public string Id, Name;
            public int Vk;
            public GeometryModel3D Face, Side;      // Face: what lights up
            public TranslateTransform3D At;
            public bool Held, Lit;                  // Lit: always in your colour
        }

        public readonly List<Part> Parts = new List<Part>();
        public Action<Part> Clicked;
        public Action<int, int> Moved;              // the mouse, one report at a time
        public Action<int, bool> Pressed;           // its buttons
        public Action Turned;
        readonly bool mouse;
        readonly Viewport3D view = new Viewport3D();
        readonly PerspectiveCamera cam = new PerspectiveCamera { FieldOfView = 34 };
        readonly AxisAngleRotation3D turn = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0), tilt = new AxisAngleRotation3D(new Vector3D(1, 0, 0), 0);
        readonly Model3DGroup all = new Model3DGroup();
        readonly Dictionary<Model3D, Part> partOf = new Dictionary<Model3D, Part>();
        readonly PointLight near = new PointLight(Colors.White, new Point3D()), far = new PointLight(Colors.White, new Point3D());
        readonly Border back = new Border { CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1) };
        readonly TextBlock hint;
        GeometryModel3D plate, floor;
        HashSet<int> off = new HashSet<int>();
        Material dark, lit, pressed, over, gone, side, sideOver, skin, skinOver, rubber, rubberOn;
        Part under;
        Point from, last;
        bool holding, turned;

        public double Turn { get { return turn.Angle; } }
        public double Tilt { get { return tilt.Angle; } }

        public Board3D(bool mouse)
        {
            this.mouse = mouse;
            Focusable = true;
            FocusVisualStyle = null;
            SnapsToDevicePixels = true;
            Children.Add(back);
            view.Camera = cam;
            view.IsHitTestVisible = false;
            Children.Add(view);
            hint = new TextBlock { Text = "Drag to turn it", FontSize = 11.5, Foreground = Brushes.White, Opacity = 0.6, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 22, 19), IsHitTestVisible = false };
            Children.Add(hint);

            var turning = new Transform3DGroup();
            turning.Children.Add(new RotateTransform3D(turn));
            turning.Children.Add(new RotateTransform3D(tilt));
            all.Transform = turning;
            if (mouse) BuildMouse(); else BuildKeys();
            var lights = new Model3DGroup();
            lights.Children.Add(new AmbientLight(Color.FromRgb(0x50, 0x50, 0x56)));
            lights.Children.Add(new DirectionalLight(Color.FromRgb(0x9A, 0x9A, 0xA0), new Vector3D(0.45, -1, -0.55)));
            lights.Children.Add(new DirectionalLight(Color.FromRgb(0x2C, 0x2C, 0x32), new Vector3D(-0.8, -0.35, 0.3)));
            lights.Children.Add(near); lights.Children.Add(far);
            lights.Children.Add(all);
            view.Children.Add(new ModelVisual3D { Content = lights });
            if (mouse) Face(58, 46); else Face(-9, 50);
            SizeChanged += (s, e) => Stand();
        }

        // ------------------------------------------------------------ turning and clicking
        /// <summary>How it's turned. The keyboard only so far that you can still read it; the mouse all the way round.</summary>
        public void Face(double y, double x)
        {
            turn.Angle = mouse ? y % 360 : Math.Max(-38, Math.Min(38, y));
            tilt.Angle = Math.Max(mouse ? 8 : 22, Math.Min(88, x));
            Stand();
            if (Turned != null) Turned();
        }

        /// <summary>The camera, just far enough away for all of it.</summary>
        void Stand()
        {
            double a = ActualWidth > 0 && ActualHeight > 0 ? ActualWidth / ActualHeight : 2.6;
            double w = mouse ? MouseW : BoardW + 0.7, d = mouse ? MouseL : BoardD + 0.7, low = mouse ? -0.85 : -0.72, top = mouse ? 0.95 : 0.66;
            double wide = Math.Tan(cam.FieldOfView * Math.PI / 360) * 0.9, high = Math.Tan(cam.FieldOfView * Math.PI / 360) / a * (mouse ? 0.95 : 0.8);
            var at = new List<Point3D>();
            foreach (double x in new[] { -w / 2, w / 2 }) foreach (double z in new[] { -d / 2, d / 2 }) foreach (double y in new[] { low, top }) at.Add(all.Transform.Transform(new Point3D(x, y, z)));
            double up = 0, dist = 20;
            for (int i = 0; i < 6; i++)     // the middle of it in the middle of the picture, then as near as it fits
            {
                up += dist * (at.Max(p => (p.Y - up) / (dist - p.Z)) + at.Min(p => (p.Y - up) / (dist - p.Z))) / 2;
                dist = at.Max(p => p.Z + Math.Max(Math.Abs(p.X) / wide, Math.Abs(p.Y - up) / high));
            }
            cam.Position = new Point3D(0, up, dist);
            cam.LookDirection = new Vector3D(0, 0, -1);
            cam.UpDirection = new Vector3D(0, 1, 0);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Focus();
            from = last = e.GetPosition(this);
            holding = true; turned = false;
            CaptureMouse();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var p = e.GetPosition(this);
            if (!holding) { Over(At(p)); return; }
            if (!turned && Math.Abs(p.X - from.X) + Math.Abs(p.Y - from.Y) < 5) return;
            turned = true;
            Over(null);
            Cursor = Cursors.SizeAll;
            Face(turn.Angle + (p.X - last.X) * 0.3, tilt.Angle + (p.Y - last.Y) * 0.3);
            last = p;

        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!holding) return;
            bool click = !turned;
            holding = false;
            ReleaseMouseCapture();
            var hit = At(e.GetPosition(this));
            Over(hit);
            if (click && hit != null && Clicked != null) Clicked(hit);
            e.Handled = true;
        }

        protected override void OnLostMouseCapture(MouseEventArgs e) { holding = false; }
        protected override void OnMouseLeave(MouseEventArgs e) { if (!holding) Over(null); }
        protected override HitTestResult HitTestCore(PointHitTestParameters p) { return new PointHitTestResult(this, p.HitPoint); }     // all of the picture, not only what's drawn

        /// <summary>The key or part at this place in the picture.</summary>
        public Part At(Point p)
        {
            Part found = null;
            view.IsHitTestVisible = true;
            VisualTreeHelper.HitTest(view, null, r =>
            {
                var hit = r as RayMeshGeometry3DHitTestResult;
                if (hit != null) partOf.TryGetValue(hit.ModelHit, out found);
                return HitTestResultBehavior.Stop;
            }, new PointHitTestParameters(p));
            view.IsHitTestVisible = false;
            return found;
        }

        void Over(Part p)
        {
            Cursor = p != null ? Cursors.Hand : Cursors.SizeAll;
            if (p == under) return;
            var was = under;
            under = p;
            if (was != null) Dress(was);
            if (p != null) Dress(p);
            hint.Text = p == null ? "Drag to turn it" : p.Vk == 0 ? p.Name : p.Name.EndsWith("arrow") ? "The " + p.Name : "The " + p.Name + " key";
        }

        // ------------------------------------------------------------ what you press
        public Part Find(string id) { return Parts.FirstOrDefault(p => p.Id == id); }

        public void Press(int vk, bool down) { }        // the page hands over keys itself: the shared listener can't tell left Shift from right
        public void Key(int vk, bool down) { var p = Parts.FirstOrDefault(k => k.Vk == vk); if (p != null && vk != 0) Hold(p, down); }
        public void Button(int i, bool down) { if (mouse && i < 3) Hold(Find(i == 0 ? "left" : i == 1 ? "right" : "wheel"), down); if (Pressed != null) Pressed(i, down); }
        public void Wheel(int delta) { }
        public void Move(int dx, int dy) { if (Moved != null) Moved(dx, dy); }
        public void LetGo() { foreach (var p in Parts.Where(x => x.Held).ToList()) Hold(p, false); }

        void Hold(Part p, bool down)
        {
            if (p.Held == down) return;
            p.Held = down;
            Dress(p);
            if (p.At != null) p.At.BeginAnimation(TranslateTransform3D.OffsetYProperty, new DoubleAnimation(down ? (mouse ? -0.07 : -0.2) : 0, TimeSpan.FromMilliseconds(down ? 35 : 90)) { EasingFunction = new QuadraticEase() });
        }

        // ------------------------------------------------------------ colours
        /// <summary>Which keys do nothing in games: they're dark, with a red name.</summary>
        public void Off(IEnumerable<int> keys) { off = new HashSet<int>(keys); foreach (var p in Parts) Dress(p); }

        void Dress(Part p)
        {
            bool me = p == under;
            if (p.Id == "wheel") { p.Face.Material = me || p.Held ? rubberOn : rubber; return; }
            if (p.Id == "body") { p.Face.Material = me ? skinOver : skin; return; }
            p.Face.Material = p.Held ? pressed : p.Vk != 0 && off.Contains(p.Vk) ? gone : me ? over : p.Lit ? lit : dark;
            if (p.Side != null) p.Side.Material = me || p.Held ? sideOver : side;
        }

        static Color Mix(Color a, Color b, double t) { return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t)); }
        static Color Times(Color c, double t) { return Color.FromRgb((byte)Math.Min(255, c.R * t), (byte)Math.Min(255, c.G * t), (byte)Math.Min(255, c.B * t)); }
        static Color Clear(Color c, double a) { return Color.FromArgb((byte)(255 * Math.Max(0, Math.Min(1, a))), c.R, c.G, c.B); }
        static Brush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        static Material Group(params Material[] m) { var g = new MaterialGroup(); foreach (var x in m) g.Children.Add(x); g.Freeze(); return g; }
        static Brush Skin(ImageSource img) { var b = new ImageBrush(img) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1), Stretch = Stretch.Fill }; RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.HighQuality); b.Freeze(); return b; }

        /// <summary>The glow: its colour, and how bright from 0 to 1.</summary>
        public void Paint(Color c, double light)
        {
            light = Math.Max(0, Math.Min(1, light));
            Color black = Color.FromRgb(0x0A, 0x0A, 0x0C), cap = Color.FromRgb(0x30, 0x31, 0x36);
            Color glow = Times(c, 0.25 + 0.75 * light);
            var bg = new RadialGradientBrush { Center = new Point(0.5, 0.56), GradientOrigin = new Point(0.5, 0.56), RadiusX = 0.72, RadiusY = 0.95 };
            bg.GradientStops.Add(new GradientStop(Mix(black, c, 0.06 + 0.40 * light), 0));
            bg.GradientStops.Add(new GradientStop(Mix(black, c, 0.03 + 0.17 * light), 0.55));
            bg.GradientStops.Add(new GradientStop(Mix(black, c, 0.02 + 0.03 * light), 1));
            back.Background = bg;
            back.BorderBrush = Solid(Clear(Mix(Colors.White, c, 0.5), 0.2));

            near.Color = Times(c, 0.55 * light); far.Color = Times(c, 0.35 * light);
            near.Position = mouse ? new Point3D(-5, 2, 3) : new Point3D(-11, 2.5, 2); far.Position = mouse ? new Point3D(5, 3, -4) : new Point3D(11, 3, -3);
            near.LinearAttenuation = far.LinearAttenuation = mouse ? 0.12 : 0.1;

            var shine = new SpecularMaterial(Solid(Color.FromRgb(0x34, 0x34, 0x38)), 26);
            var up = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };      // light from under the keys
            up.GradientStops.Add(new GradientStop(Clear(glow, 0), 0.15)); up.GradientStops.Add(new GradientStop(Clear(glow, 0.15 + 0.65 * light), 1));
            up.MappingMode = BrushMappingMode.Absolute; up.Freeze();
            side = Group(new DiffuseMaterial(Solid(Color.FromRgb(0x22, 0x23, 0x27))), new EmissiveMaterial(up));
            sideOver = Group(new DiffuseMaterial(Solid(Mix(cap, c, 0.35))), new EmissiveMaterial(up));
            Color bright = Mix(Color.FromRgb(0x50, 0x50, 0x55), c, 0.35 + 0.6 * light);
            if (mouse)
            {
                Color shell = Color.FromRgb(0x3A, 0x3B, 0x41), key = Color.FromRgb(0x4A, 0x4B, 0x52);
                var gloss = new SpecularMaterial(Solid(Color.FromRgb(0x50, 0x50, 0x56)), 20);
                skin = Group(new DiffuseMaterial(Solid(shell)), gloss);
                skinOver = Group(new DiffuseMaterial(Solid(Mix(shell, c, 0.16))), gloss);
                lit = dark = gone = Group(new DiffuseMaterial(Solid(key)), gloss);
                over = Group(new DiffuseMaterial(Solid(Mix(key, c, 0.3))), gloss);
                pressed = Group(new DiffuseMaterial(Solid(Mix(key, c, 0.75))), new EmissiveMaterial(Solid(Times(c, 0.25))), gloss);
                rubber = Group(new DiffuseMaterial(Solid(Color.FromRgb(0x1A, 0x1A, 0x1D))), shine);
                rubberOn = Group(new DiffuseMaterial(Solid(Color.FromRgb(0x60, 0x60, 0x66))), new EmissiveMaterial(Solid(Times(c, 0.4))), shine);
                var line = Group(new DiffuseMaterial(Solid(Color.FromRgb(0x0B, 0x0B, 0x0D))));
                var small = Group(new DiffuseMaterial(Solid(Color.FromRgb(0x62, 0x63, 0x6B))), gloss);
                var glowing = Group(new DiffuseMaterial(Solid(Color.FromRgb(0x18, 0x18, 0x1B))), new EmissiveMaterial(Solid(Times(c, 0.1 + 0.9 * light))));
                foreach (var g in seams) g.Material = line;
                foreach (var g in plain) g.Material = small;
                foreach (var g in glows) g.Material = glowing;
            }
            else
            {
                if (white == null) { white = Names(Colors.White, null, 1); red = Names(Color.FromRgb(0xFF, 0x4D, 0x61), null, 0.8); }
                var tint = new EmissiveMaterial(Skin(white)) { Color = Times(Mix(Colors.White, c, 0.3), 0.55 + 0.4 * light) };
                var plain = new DiffuseMaterial(Solid(cap));
                bool pale = 0.299 * bright.R + 0.587 * bright.G + 0.114 * bright.B > 120;
                var full = Skin(Names(pale ? Color.FromRgb(0x10, 0x10, 0x12) : Colors.White, bright, 1));
                dark = Group(plain, tint);
                over = Group(new DiffuseMaterial(Solid(Mix(cap, c, 0.35))), tint);
                lit = Group(new DiffuseMaterial(full), new EmissiveMaterial(full) { Color = Color.FromRgb(0x38, 0x38, 0x38) });
                var hot = Skin(Names(Color.FromRgb(0x10, 0x10, 0x12), Mix(c, Colors.White, 0.35), 1));
                pressed = Group(new DiffuseMaterial(hot), new EmissiveMaterial(hot) { Color = Color.FromRgb(0x70, 0x70, 0x70) });
                gone = Group(new DiffuseMaterial(Solid(Color.FromRgb(0x14, 0x14, 0x17))), new EmissiveMaterial(Skin(red)));
                plate.Material = Group(new DiffuseMaterial(Solid(Color.FromRgb(0x12, 0x12, 0x15))), new EmissiveMaterial(Solid(Times(c, 0.3 * light))));
            }
            // the light it throws on the table, over its shadow
            var pool = new RadialGradientBrush();
            pool.GradientStops.Add(new GradientStop(Clear(glow, 0.1 + 0.42 * light), 0));
            pool.GradientStops.Add(new GradientStop(Clear(glow, 0.05 + 0.2 * light), 0.5));
            pool.GradientStops.Add(new GradientStop(Clear(glow, 0), 1));
            floor.Material = new EmissiveMaterial(pool);
            foreach (var p in Parts) Dress(p);
        }

        // ------------------------------------------------------------ shapes
        class Shape
        {
            readonly MeshGeometry3D m = new MeshGeometry3D();
            public int Add(Point3D p, Vector3D n, Point uv) { n.Normalize(); m.Positions.Add(p); m.Normals.Add(n); m.TextureCoordinates.Add(uv); return m.Positions.Count - 1; }
            public void Tri(int a, int b, int c) { m.TriangleIndices.Add(a); m.TriangleIndices.Add(b); m.TriangleIndices.Add(c); }
            public MeshGeometry3D Done() { m.Freeze(); return m; }
        }

        /// <summary>The outline of a rounded rectangle, clockwise from above.</summary>
        static Vector[] Ring(double w, double d, double r, int steps)
        {
            var l = new List<Vector>();
            for (int c = 0; c < 4; c++)
                for (int i = 0; i <= steps; i++)
                {
                    double a = (c + (double)i / steps) * Math.PI / 2;
                    double sx = c == 0 || c == 3 ? 1 : -1, sz = c < 2 ? 1 : -1;
                    l.Add(new Vector(sx * (w / 2 - r) + r * Math.Cos(a), sz * (d / 2 - r) + r * Math.Sin(a)));
                }
            return l.ToArray();
        }

        /// <summary>Walls from ring to ring, each ring at its height and with how far its edge leans up.</summary>
        static MeshGeometry3D Walls(double cx, double cz, Vector[][] rings, double[] y, double[] lean)
        {
            var s = new Shape();
            int n = rings[0].Length;
            for (int r = 0; r < rings.Length; r++)
                for (int i = 0; i < n; i++)
                {
                    double a = (i / (n / 4) + (double)(i % (n / 4)) / (n / 4 - 1)) * Math.PI / 2;
                    s.Add(new Point3D(cx + rings[r][i].X, y[r], cz + rings[r][i].Y), new Vector3D(Math.Cos(a), lean[r], Math.Sin(a)), new Point(0, 1 - (double)r / (rings.Length - 1)));
                }
            for (int r = 0; r + 1 < rings.Length; r++)
                for (int i = 0; i < n; i++)
                {
                    int j = (i + 1) % n, a = r * n + i, b = r * n + j;
                    s.Tri(a, a + n, b + n); s.Tri(a, b + n, b);
                }
            return s.Done();
        }

        static MeshGeometry3D Top(double cx, double cz, Vector[] ring, double y, Func<double, double, Point> uv)
        {
            var s = new Shape();
            var up = new Vector3D(0, 1, 0);
            s.Add(new Point3D(cx, y, cz), up, uv(cx, cz));
            foreach (var v in ring) s.Add(new Point3D(cx + v.X, y, cz + v.Y), up, uv(cx + v.X, cz + v.Y));
            for (int i = 0; i < ring.Length; i++) s.Tri(0, 1 + (i + 1) % ring.Length, 1 + i);
            return s.Done();
        }

        static MeshGeometry3D Sheet(double x0, double x1, double z0, double z1, double y)
        {
            var s = new Shape();
            var up = new Vector3D(0, 1, 0);
            s.Add(new Point3D(x0, y, z0), up, new Point(0, 0)); s.Add(new Point3D(x1, y, z0), up, new Point(1, 0));
            s.Add(new Point3D(x1, y, z1), up, new Point(1, 1)); s.Add(new Point3D(x0, y, z1), up, new Point(0, 1));
            s.Tri(0, 2, 1); s.Tri(0, 3, 2);
            return s.Done();
        }

        GeometryModel3D Put(MeshGeometry3D m, Material skin) { var g = new GeometryModel3D(m, skin); all.Children.Add(g); return g; }

        // ------------------------------------------------------------ the keyboard: a small one (87 keys), one unit is one key
        const double BoardW = 18.25, BoardD = 6.25;
        static readonly string[] Rows =
        {
            "0 Esc|1B ~1 F1|70 F2|71 F3|72 F4|73 ~.5 F5|74 F6|75 F7|76 F8|77 ~.5 F9|78 F10|79 F11|7A F12|7B ~.25 PrtSc|2C ScrLk|91 Pause|13",
            "1.25 `|C0 1|31 2|32 3|33 4|34 5|35 6|36 7|37 8|38 9|39 0|30 -|BD =|BB Backspace|08|2 ~.25 Ins|2D Home|24 PgUp|21",
            "2.25 Tab|09|1.5 Q|51 W|57 E|45 R|52 T|54 Y|59 U|55 I|49 O|4F P|50 [|DB ]|DD \\|DC|1.5 ~.25 Del|2E End|23 PgDn|22",
            "3.25 Caps|14|1.75 A|41 S|53 D|44 F|46 G|47 H|48 J|4A K|4B L|4C ;|BA '|DE Enter|0D|2.25",
            "4.25 Shift|A0|2.25 Z|5A X|58 C|43 V|56 B|42 N|4E M|4D ,|BC .|BE /|BF Shift|A1|2.75 ~1.25 \u2191|26",
            "5.25 Ctrl|A2|1.25 Win|5B|1.25 Alt|A4|1.25 Space|20|6.25 Alt|A5|1.25 Win|5C|1.25 Menu|5D|1.25 Ctrl|A3|1.25 ~.25 \u2190|25 \u2193|28 \u2192|27"
        };
        class KeyAt { public string Label; public int Vk; public double X, Z, W; }
        static List<KeyAt> keys;
        static ImageSource white, red;      // the names on dark keys, and on keys that are off: the same for every colour
        static List<KeyAt> Keys
        {
            get
            {
                if (keys != null) return keys;
                var l = new List<KeyAt>();
                Func<string, double> num = t => double.Parse(t, CultureInfo.InvariantCulture);
                foreach (string row in Rows)
                {
                    var t = row.Split(' ');
                    double x = 0, z = num(t[0]);
                    foreach (string k in t.Skip(1))
                    {
                        if (k[0] == '~') { x += num(k.Substring(1)); continue; }
                        var f = k.Split('|');
                        double w = f.Length > 2 ? num(f[2]) : 1;
                        l.Add(new KeyAt { Label = f[0], Vk = int.Parse(f[1], NumberStyles.HexNumber), X = x, Z = z, W = w });
                        x += w;
                    }
                }
                return keys = l;
            }
        }

        /// <summary>A key as it's called in a sentence: "F", "Space", "left Shift".</summary>
        public static string KeyName(int vk)
        {
            var two = new Dictionary<int, string> { { 0xA0, "left Shift" }, { 0xA1, "right Shift" }, { 0xA2, "left Ctrl" }, { 0xA3, "right Ctrl" }, { 0xA4, "left Alt" }, { 0xA5, "right Alt" }, { 0x5B, "left Windows" }, { 0x5C, "right Windows" }, { 0x14, "Caps Lock" }, { 0x26, "up arrow" }, { 0x28, "down arrow" }, { 0x25, "left arrow" }, { 0x27, "right arrow" } };
            string name;
            if (two.TryGetValue(vk, out name)) return name;
            var k = Keys.FirstOrDefault(x => x.Vk == vk);
            return k == null ? "this" : k.Label;
        }
        public static bool IsKey(int vk) { return Keys.Any(k => k.Vk == vk); }

        /// <summary>Every key's name on one picture, each at its key's place. With a colour the caps are painted too.</summary>
        static ImageSource Names(Color ink, Color? cap, double strength)
        {
            const double U = 60;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                if (cap != null) dc.DrawRectangle(Solid(cap.Value), null, new Rect(0, 0, BoardW * U, BoardD * U));
                var b = Solid(Clear(ink, strength));
                var face = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
                foreach (var k in Keys)
                {
                    double cx = (k.X + k.W / 2) * U, cz = (k.Z + 0.46) * U;
                    if (k.Label == "Space") continue;
                    if (k.Label == "Win")
                    {
                        foreach (double x in new[] { -8.5, 1 }) foreach (double y in new[] { -8.5, 1 }) dc.DrawRectangle(b, null, new Rect(cx + x, cz + y, 7.5, 7.5));
                        continue;
                    }
#pragma warning disable 618
                    var t = new FormattedText(k.Label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, k.Label.Length == 1 ? 24 : k.Label.Length == 2 ? 19 : k.Label.Length < 5 && k.W < 1.2 ? 14.5 : 15.5, b);
#pragma warning restore 618
                    dc.DrawText(t, new Point(cx - t.Width / 2, cz - t.Height / 2));
                }
            }
            var img = new RenderTargetBitmap((int)(BoardW * U), (int)(BoardD * U), 96, 96, PixelFormats.Pbgra32);
            img.Render(dv);
            img.Freeze();
            return img;
        }

        void BuildKeys()
        {
            var holder = new Model3DGroup { Transform = new TranslateTransform3D(0, -0.4, 0) };
            floor = Put(Sheet(-BoardW * 0.72, BoardW * 0.72, -BoardD * 1.15, BoardD * 1.15, -0.75), null);
            // the case
            var skin = Group(new DiffuseMaterial(Solid(Color.FromRgb(0x1C, 0x1C, 0x20))), new SpecularMaterial(Solid(Color.FromRgb(0x4A, 0x4A, 0x50)), 22));
            double w = BoardW + 0.7, d = BoardD + 0.7;
            var outer = Ring(w, d, 0.42, 6); var inner = Ring(w - 0.24, d - 0.24, 0.32, 6);
            Put(Walls(0, 0, new[] { Ring(w - 0.3, d - 0.3, 0.3, 6), outer, outer, inner }, new[] { -0.72, -0.5, -0.02, 0.08 }, new[] { -0.6, 0.0, 0.25, 1.4 }), skin);
            Put(Top(0, 0, inner, 0.08, (x, z) => new Point(0, 0)), skin);
            plate = Put(Top(0, 0, Ring(BoardW + 0.1, BoardD + 0.1, 0.16, 4), 0.1, (x, z) => new Point(0, 0)), null);
            foreach (var k in Keys)
            {
                var p = new Part { Id = "k" + k.Vk.ToString("X2"), Name = KeyName(k.Vk), Vk = k.Vk, At = new TranslateTransform3D(), Lit = k.Vk == 0x57 || k.Vk == 0x41 || k.Vk == 0x53 || k.Vk == 0x44 || k.Vk == 0x20 };
                double cx = k.X + k.W / 2 - BoardW / 2, cz = k.Z + 0.5 - BoardD / 2;
                Func<double, double, double, Vector[]> ring = (less, lessD, r) => Ring(k.W - less, 1 - lessD, r, 3);
                var top = ring(0.26, 0.28, 0.12);
                double back = -0.03;     // the top sits a little further back than the foot, as on a real key
                p.Side = new GeometryModel3D(Walls(cx, cz, new[] { ring(0.06, 0.06, 0.09), ring(0.2, 0.2, 0.13).Select(v => new Vector(v.X, v.Y + back)).ToArray(), top.Select(v => new Vector(v.X, v.Y + back)).ToArray() }, new[] { 0.14, 0.6, 0.66 }, new[] { 0.15, 0.35, 1.6 }), null);
                p.Face = new GeometryModel3D(Top(cx, cz + back, top, 0.66, (x, z) => new Point((x + BoardW / 2) / BoardW, (z + BoardD / 2) / BoardD)), null);
                var both = new Model3DGroup { Transform = p.At };
                both.Children.Add(p.Side); both.Children.Add(p.Face);
                all.Children.Add(both);
                partOf[p.Side] = p; partOf[p.Face] = p;
                Parts.Add(p);
            }
        }

        // ------------------------------------------------------------ the mouse: a plain one, nobody's in particular
        const double MouseL = 6.0, MouseW = 3.2, MouseH = 1.9, Floor = -0.85;

        /// <summary>A point on its shell: t from the front (0) to the back (1), a from the right edge (0) over the top to the left (pi).</summary>
        static Point3D Shell(double t, double a)
        {
            double end = Math.Sqrt(Math.Max(0, 1 - Math.Pow(Math.Abs(2 * t - 1), t < 0.5 ? 6.5 : 2.7)));
            double waist = (1 - 0.085 * Math.Exp(-Math.Pow((t - 0.4) / 0.17, 2))) * (0.93 + 0.07 * Math.Min(1, t / 0.6));
            double w = MouseW / 2 * end * waist, h = MouseH * Math.Pow(end, 0.62) * (0.47 + 0.53 * Math.Exp(-Math.Pow((t - 0.62) / 0.36, 2)));
            double c = Math.Cos(a), s = Math.Max(0, Math.Sin(a));
            return new Point3D(w * Math.Sign(c) * Math.Pow(Math.Abs(c), 0.72) * (1 - 0.07 * (1 - s) * (1 - s)), h * Math.Pow(s, 0.66) + Floor, (t - 0.5) * MouseL);
        }
        static Vector3D Out(double t, double a)
        {
            const double e = 0.004;
            double t0 = Math.Max(0.002, t - e), t1 = Math.Min(0.998, t + e), a0 = Math.Max(0.004, a - e), a1 = Math.Min(Math.PI - 0.004, a + e);
            var n = Vector3D.CrossProduct(Shell(t1, a) - Shell(t0, a), Shell(t, a1) - Shell(t, a0));
            if (n.LengthSquared < 1e-14) n = new Vector3D(0, 0, t < 0.5 ? -1 : 1);
            n.Normalize();
            var p = Shell(t, a);
            return Vector3D.DotProduct(n, new Vector3D(p.X, p.Y - Floor, (t - 0.5) * 1.5)) < 0 ? -n : n;
        }

        /// <summary>A piece of the shell, lifted off it by this much. Its edges go down to the shell again.</summary>
        static MeshGeometry3D Piece(double t0, double t1, double a0, double a1, double lift, int nt, int na)
        {
            var s = new Shape();
            a0 *= Math.PI; a1 *= Math.PI;
            bool whole = t0 == 0 && t1 == 1;
            for (int i = 0; i <= nt; i++)
                for (int j = 0; j <= na; j++)
                {
                    bool rim = lift > 0.015 && (i == 0 || j == 0 || i == nt || j == na);
                    double u = (double)i / nt, v = (double)j / na, a = a0 + (a1 - a0) * v;
                    double t = whole ? 0.5 - 0.5 * Math.Cos(Math.PI * u) : t0 + (t1 - t0) * u;      // the whole shell: closer together at its ends, which are rounder
                    var n = Out(t, a);
                    s.Add(Shell(t, a) + n * (rim ? -0.02 : lift), n, new Point(v, u));
                }
            for (int i = 0; i < nt; i++)
                for (int j = 0; j < na; j++)
                {
                    int p = i * (na + 1) + j, q = p + na + 1;
                    s.Tri(p, p + 1, q + 1); s.Tri(p, q + 1, q);
                }
            return s.Done();
        }

        readonly List<GeometryModel3D> seams = new List<GeometryModel3D>(), plain = new List<GeometryModel3D>(), glows = new List<GeometryModel3D>();

        void BuildMouse()
        {
            floor = Put(Sheet(-7, 7, -5.5, 5.5, Floor - 0.02), null);
            Action<string, string, GeometryModel3D, TranslateTransform3D> part = (id, name, g, at) =>
            {
                g.Transform = at ?? Transform3D.Identity;
                all.Children.Add(g);
                var p = new Part { Id = id, Name = name, Face = g, At = at };
                partOf[g] = p;
                Parts.Add(p);
            };
            Action<List<GeometryModel3D>, string, MeshGeometry3D> also = (list, id, m) => { var g = Put(m, null); list.Add(g); partOf[g] = Find(id); };
            const double Back = 0.47, Edge = 0.19, Gap = 0.006;        // how far back the buttons go, how far down the sides, and the line between them
            part("body", "Mouse", new GeometryModel3D(Piece(0, 1, 0, 1, 0, 80, 56), null), null);
            part("right", "Right click", new GeometryModel3D(Piece(0.006, Back, Edge, 0.5 - Gap, 0.03, 44, 22), null), new TranslateTransform3D());
            part("left", "Left click", new GeometryModel3D(Piece(0.006, Back, 0.5 + Gap, 1 - Edge, 0.03, 44, 22), null), new TranslateTransform3D());

            // the lines around the buttons
            also(seams, "body", Piece(Back, Back + 0.009, Edge, 1 - Edge, 0.006, 2, 40));
            also(seams, "body", Piece(0.006, Back, 0.5 - Gap, 0.5 + Gap, 0.006, 40, 2));
            also(seams, "body", Piece(0.006, Back + 0.009, Edge - 0.008, Edge, 0.006, 40, 2));
            also(seams, "body", Piece(0.006, Back + 0.009, 1 - Edge, 1 - Edge + 0.008, 0.006, 40, 2));

            // the wheel, lying across in its slot
            part("wheel", "Scroll wheel", new GeometryModel3D(Tyre(0.15, 0.4, 0), null), new TranslateTransform3D());
            also(seams, "wheel", Piece(0.105, 0.29, 0.452, 0.548, 0.036, 14, 6));
            also(glows, "wheel", Tyre(0.185, 0.335, 0.335 - 0.05));
            // a small button behind it, and two for your thumb
            also(plain, "body", Piece(0.33, 0.385, 0.476, 0.524, 0.055, 6, 6));
            also(plain, "body", Piece(0.33, 0.455, 0.845, 0.905, 0.055, 14, 8));
            also(plain, "body", Piece(0.47, 0.6, 0.845, 0.905, 0.055, 14, 8));
            // a line of light around its foot
            also(glows, "body", Piece(0, 1, 0, 0.022, 0.012, 80, 2));
            also(glows, "body", Piece(0, 1, 0.978, 1, 0.012, 80, 2));
        }

        /// <summary>The wheel (with ridges), or the thinner ring of light on both sides of it.</summary>
        static MeshGeometry3D Tyre(double half, double radius, double inner)
        {
            var c = Shell(0.197, Math.PI / 2);
            var s = new Shape();
            const int N = 44;
            bool ridges = inner == 0;
            double[] xs = ridges ? new[] { -half, -half * 0.7, half * 0.7, half } : new[] { -half, -half * 0.8, half * 0.8, half };
            double[] rs = ridges ? new[] { radius * 0.86, radius, radius, radius * 0.86 } : new[] { inner, radius, radius, inner }, nx = { -1, -0.3, 0.3, 1 };
            for (int k = 0; k < 4; k++)
                for (int i = 0; i <= N; i++)
                {
                    double a = 2 * Math.PI * i / N, r = rs[k] - (ridges && i % 2 == 0 ? 0.02 : 0);
                    s.Add(new Point3D(c.X + xs[k], c.Y - 0.17 + r * Math.Cos(a), c.Z + r * Math.Sin(a)), new Vector3D(nx[k], Math.Cos(a), Math.Sin(a)), new Point(0, 0));
                }
            for (int k = 0; k < 3; k++)
                for (int i = 0; i < N; i++) { int p = k * (N + 1) + i, q = p + N + 1; s.Tri(p, p + 1, q + 1); s.Tri(p, q + 1, q); }
            return s.Done();
        }
    }
}
