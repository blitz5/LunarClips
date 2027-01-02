using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Sovereign
{
    /// <summary>A mouse beside the keys or on its own, drawn or a picture.</summary>
    interface IMouse : IInputView
    {
        double ButtonLevel(int i);   // 1 while it's down; -1: it has no such button
    }

    /// <summary>One picture in the mice folder, and what's known about it.</summary>
    class MousePhoto
    {
        public string Id, File, Name = "", About = "", Words = "", Mark = "";
        public int Order = 1000;
        /// <summary>Where the left, right, wheel, back and front button are: x and y in percent of the mouse, one after the other.</summary>
        public readonly double[][] Areas = new double[5][];
    }

    /// <summary>Pictures of real mice. Every PNG in Sovereign's mice folder is a preset of its own; Sovereign comes with none, they're
    /// the ones you put there. A text file with the same name can say what it's called and where its buttons are; without one
    /// they're where nearly every mouse has them.</summary>
    static class MicePhotos
    {
        static string folder;
        public static string Folder { get { return folder ?? Path.Combine(Paths.Roaming, "mice"); } set { folder = value; } }
        public const int Most = 300;
        const long MostBytes = 40L * 1024 * 1024;
        static readonly string[] Parts = { "left", "right", "wheel", "back", "front" };

        // a plain symmetrical mouse from above: the seam a little above the middle, the wheel near the front
        static readonly double[][] Usual =
        {
            new double[] { 6.5, -5, 49.2, -5, 49.2, 45, 13, 45, 9.5, 43, 7.8, 36, 6.5, 22, 6.5, 10 }, null,
            new double[] { 44, 12, 56, 12, 56, 27, 44, 27 },
            new double[] { 0, 47.5, 5, 47.5, 6, 60, 0, 60 }, new double[] { 0, 32, 4.5, 32, 5, 45.5, 0, 45.5 }
        };

        /// <summary>Everything in the folder now, in order.</summary>
        public static List<MousePhoto> Read()
        {
            var list = new List<MousePhoto>();
            try
            {
                if (!Directory.Exists(Folder)) return list;
                var ids = new HashSet<string>();
                foreach (var f in new DirectoryInfo(Folder).GetFiles("*.png").OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Take(Most))
                {
                    if (f.Length == 0 || f.Length > MostBytes) continue;
                    string plain = Path.GetFileNameWithoutExtension(f.Name);
                    var m = new MousePhoto { Id = IdOf(plain), File = f.FullName, Name = Nice(plain) };
                    if (!ids.Add(m.Id)) continue;
                    string notes = "";
                    try { var t = new FileInfo(Path.ChangeExtension(f.FullName, ".txt")); if (t.Exists && t.Length < 20000) notes = File.ReadAllText(t.FullName); } catch { }
                    Notes(m, notes);
                    m.Mark = f.Name + "/" + f.LastWriteTimeUtc.Ticks + "/" + f.Length + "/" + notes;
                    list.Add(m);
                }
            }
            catch (Exception ex) { Log.Write("Mice folder: " + ex.Message); }
            list = list.OrderBy(m => m.Order).ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            var names = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            foreach (var m in list) { string n = m.Name; for (int i = 2; !names.Add(m.Name); i++) m.Name = n + " " + i; }
            return list;
        }

        /// <summary>A name for the settings: letters, digits and dashes only. One that loses something gets a few digits, so two files never share it.</summary>
        internal static string IdOf(string name)
        {
            string low = name.ToLowerInvariant();
            var s = new System.Text.StringBuilder("p-");
            foreach (char ch in low) { if (ch >= 'a' && ch <= 'z' || ch >= '0' && ch <= '9') s.Append(ch); else if (s[s.Length - 1] != '-') s.Append('-'); }
            string id = s.ToString().TrimEnd('-');
            if (id.Length > 42) id = id.Substring(0, 42).TrimEnd('-');
            if (id == "p-" + low) return id;
            uint h = 2166136261;
            foreach (char ch in low) h = (h ^ ch) * 16777619;
            return (id == "p" ? "p-" : id + "-") + h.ToString("x8", CultureInfo.InvariantCulture);
        }

        static string Nice(string file)
        {
            string s = string.Join(" ", file.Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries));
            if (s.Length == 0) return "Mouse";
            s = char.ToUpper(s[0], CultureInfo.CurrentCulture) + s.Substring(1);
            return s.Length > 40 ? s.Substring(0, 40).TrimEnd() : s;
        }

        static void Notes(MousePhoto m, string text)
        {
            foreach (string line in text.Split('\n'))
            {
                int c = line.IndexOf(':');
                if (c <= 0) continue;
                string key = line.Substring(0, c).Trim().ToLowerInvariant(), v = new string(line.Substring(c + 1).Where(ch => !char.IsControl(ch)).ToArray()).Trim();
                if (v.Length == 0) continue;
                int n;
                if (key == "name") m.Name = v.Length > 40 ? v.Substring(0, 40) : v;
                else if (key == "about") m.About = v.Length > 80 ? v.Substring(0, 80) : v;
                else if (key == "words") m.Words = v.Length > 300 ? v.Substring(0, 300) : v;
                else if (key == "order") { if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) m.Order = n; }
                else
                {
                    int i = Array.IndexOf(Parts, key);
                    if (i < 0) continue;
                    var xy = new List<double>();
                    foreach (string one in v.Split(new[] { ' ', ',', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        double d;
                        if (!double.TryParse(one, NumberStyles.Float, CultureInfo.InvariantCulture, out d) || double.IsNaN(d) || Math.Abs(d) > 200) { xy.Clear(); break; }
                        xy.Add(d);
                    }
                    if (v == "none") m.Areas[i] = new double[0];
                    else if (xy.Count >= 6 && xy.Count % 2 == 0 && xy.Count <= 200) m.Areas[i] = xy.ToArray();
                }
            }
            for (int i = 0; i < 5; i++) if (m.Areas[i] == null && Usual[i] != null) m.Areas[i] = Usual[i];
            if (m.Areas[1] == null) m.Areas[1] = m.Areas[0].Select((v, i) => i % 2 == 0 ? 100 - v : v).ToArray();   // the other half, the other way round
        }

        /// <summary>Copies pictures into the folder. Says how many went in, and what was wrong with the last one that didn't.</summary>
        public static int Add(IEnumerable<string> files, out string problem)
        {
            problem = null;
            int n = 0;
            foreach (string f in files)
            {
                try
                {
                    if (!string.Equals(Path.GetExtension(f), ".png", StringComparison.OrdinalIgnoreCase)) { problem = "Only PNG pictures work, because they can have a see-through background."; continue; }
                    if (new FileInfo(f).Length > MostBytes) { problem = Path.GetFileName(f) + " is too big."; continue; }
                    if (MouseShot.Load(f) == null) { problem = "Windows can't read " + Path.GetFileName(f) + " as a picture."; continue; }
                    Directory.CreateDirectory(Folder);
                    if (string.Equals(Path.GetFullPath(Path.GetDirectoryName(f)), Path.GetFullPath(Folder), StringComparison.OrdinalIgnoreCase)) { n++; continue; }
                    string plain = Path.GetFileNameWithoutExtension(f), to = Path.Combine(Folder, plain + ".png");
                    for (int i = 2; File.Exists(to); i++) to = Path.Combine(Folder, plain + " " + i + ".png");
                    File.Copy(f, to);
                    string notes = Path.ChangeExtension(f, ".txt");
                    if (File.Exists(notes) && new FileInfo(notes).Length < 20000) File.Copy(notes, Path.ChangeExtension(to, ".txt"), true);
                    n++;
                }
                catch (Exception ex) { problem = ex.Message; }
            }
            return n;
        }
    }

    /// <summary>A picture ready to show: cut down to the mouse itself, with its outline and buttons as shapes.</summary>
    class MouseShot
    {
        public const double High = 200, Pad = 6;   // how high the mouse is drawn, and the room round it for the glow
        public BitmapSource Pic;
        public double Wide;
        public Geometry Outline;
        public readonly Geometry[] Areas = new Geometry[5];
        public Rect Wheel;

        // the last ones used are kept as long as something shows them (or there's room to spare)
        static readonly Dictionary<string, WeakReference> had = new Dictionary<string, WeakReference>();

        public static MouseShot Of(MousePhoto m)
        {
            lock (had)
            {
                WeakReference r;
                var s = had.TryGetValue(m.Id, out r) ? r.Target as Tuple<string, MouseShot> : null;
                if (s != null && s.Item1 == m.Mark) return s.Item2;
                var made = Make(m);
                had[m.Id] = new WeakReference(Tuple.Create(m.Mark, made));
                if (made != null) made.self = had[m.Id].Target;
                return made;
            }
        }
        object self;   // keeps the pair above alive as long as the picture is

        /// <summary>The picture without the empty space round the mouse. Null: it can't be read, or there's nothing on it.</summary>
        public static BitmapSource Load(string file)
        {
            try
            {
                int w, h;
                using (var fs = File.OpenRead(file))
                {
                    var f = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
                    w = f.PixelWidth; h = f.PixelHeight;
                }
                if (w < 8 || h < 8 || (long)w * h > 60000000) return null;
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache | BitmapCreateOptions.IgnoreColorProfile;
                if (h > 1400) bi.DecodePixelHeight = 1400;
                bi.UriSource = new Uri(file);
                bi.EndInit();
                bi.Freeze();
                var c = new FormatConvertedBitmap(bi, PixelFormats.Bgra32, null, 0);
                w = c.PixelWidth; h = c.PixelHeight;
                var px = new byte[w * h * 4];
                c.CopyPixels(px, w * 4, 0);
                int l = w, t = h, r = -1, b = -1;
                for (int y = 0; y < h; y++)
                    for (int x = 0, i = y * w * 4 + 3; x < w; x++, i += 4)
                        if (px[i] > 16) { if (x < l) l = x; if (x > r) r = x; if (y < t) t = y; b = y; }
                if (r - l < 6 || b - t < 6) return null;
                w = r - l + 1; h = b - t + 1;
                BitmapSource cut = new CroppedBitmap(c, new Int32Rect(l, t, w, h));
                if (h > 700) cut = new TransformedBitmap(cut, new ScaleTransform(700.0 / h, 700.0 / h));   // plenty, and it stays light
                var own = new WriteableBitmap(new FormatConvertedBitmap(cut, PixelFormats.Pbgra32, null, 0));   // a copy, so the big one can go
                own.Freeze();
                return own;
            }
            catch { return null; }
        }

        static MouseShot Make(MousePhoto m)
        {
            var pic = Load(m.File);
            if (pic == null) return null;
            var s = new MouseShot { Pic = pic, Wide = High * pic.PixelWidth / pic.PixelHeight };
            if (s.Wide > High * 3) return null;
            s.Outline = Edge(pic, s.Wide);
            var shapes = m.Areas.Select(a => a.Length < 6 ? null : Rounded(a, s.Wide)).ToArray();
            if (shapes[2] != null) s.Wheel = shapes[2].Bounds;
            for (int i = 0; i < 5; i++)
            {
                if (shapes[i] == null) continue;
                Geometry g = new CombinedGeometry(GeometryCombineMode.Intersect, s.Outline, shapes[i]);
                // the wheel sits in a gap between the two buttons
                if (i < 2 && shapes[2] != null) { var well = s.Wheel; well.Inflate(1.6, 2.6); g = new CombinedGeometry(GeometryCombineMode.Exclude, g, new RectangleGeometry(well, well.Width * 0.3, well.Width * 0.3)); }
                var flat = g.GetFlattenedPathGeometry(0.08, ToleranceType.Absolute);
                flat.Freeze();
                if (!flat.IsEmpty() && flat.Bounds.Width > 0.2) s.Areas[i] = flat;
            }
            return s;
        }

        /// <summary>The mouse's outline: what's between its first and last pixel both across and down, so dents show and holes don't.</summary>
        static Geometry Edge(BitmapSource pic, double wide)
        {
            int w = pic.PixelWidth, h = pic.PixelHeight;
            var px = new byte[w * h * 4];
            pic.CopyPixels(px, w * 4, 0);
            double k = High / h;
            int stepY = Math.Max(1, h / 220), stepX = Math.Max(1, w / 110);
            Func<int, int, bool> on = (x, y) => px[(y * w + x) * 4 + 3] > 110;
            var l = new List<Point>(); var r = new List<Point>(); var t = new List<Point>(); var b = new List<Point>();
            for (int y = 0; y < h; y = y == h - 1 ? h : Math.Min(h - 1, y + stepY))
            {
                int a = 0, z = w - 1;
                while (a < w && !on(a, y)) a++;
                if (a == w) continue;
                while (!on(z, y)) z--;
                l.Add(new Point(Pad + a * k, Pad + (y + 0.5) * k)); r.Add(new Point(Pad + (z + 1) * k, Pad + (y + 0.5) * k));
            }
            for (int x = 0; x < w; x = x == w - 1 ? w : Math.Min(w - 1, x + stepX))
            {
                int a = 0, z = h - 1;
                while (a < h && !on(x, a)) a++;
                if (a == h) continue;
                while (!on(x, z)) z--;
                t.Add(new Point(Pad + (x + 0.5) * k, Pad + a * k)); b.Add(new Point(Pad + (x + 0.5) * k, Pad + (z + 1) * k));
            }
            if (l.Count < 3 || t.Count < 3) { var all = new RectangleGeometry(new Rect(Pad, Pad, wide, High)); all.Freeze(); return all; }
            r.Reverse(); b.Reverse();
            var g = new CombinedGeometry(GeometryCombineMode.Intersect, Round(l.Concat(r)), Round(t.Concat(b))).GetFlattenedPathGeometry(0.05, ToleranceType.Absolute);
            g.Freeze();
            return g;
        }

        static Geometry Round(IEnumerable<Point> points)
        {
            var p = points.ToList();
            var g = new StreamGeometry();
            using (var c = g.Open()) { c.BeginFigure(p[0], true, true); c.PolyLineTo(p.Skip(1).ToList(), true, true); }
            g.Freeze();
            return g;
        }

        /// <summary>A shape from its corners, in percent, each a little rounded.</summary>
        static Geometry Rounded(double[] xy, double wide)
        {
            var p = new List<Point>();
            for (int i = 0; i + 1 < xy.Length; i += 2) p.Add(new Point(Pad + xy[i] / 100 * wide, Pad + xy[i + 1] / 100 * High));
            var g = new StreamGeometry();
            using (var c = g.Open())
                for (int i = 0; i < p.Count; i++)
                {
                    Point a = p[(i + p.Count - 1) % p.Count], at = p[i], z = p[(i + 1) % p.Count];
                    Vector u = a - at, v = z - at;
                    double r = Math.Min(3.5, Math.Min(u.Length, v.Length) * 0.45);
                    if (u.Length < 0.01 || v.Length < 0.01) { if (i == 0) c.BeginFigure(at, true, true); else c.LineTo(at, true, true); continue; }
                    Point from = at + u / u.Length * r, to = at + v / v.Length * r;
                    if (i == 0) c.BeginFigure(from, true, true); else c.LineTo(from, true, true);
                    c.QuadraticBezierTo(at, to, true, true);
                }
            g.Freeze();
            return g;
        }
    }

    /// <summary>A picture of a real mouse whose buttons light up where they really are.</summary>
    class PhotoMouse : Canvas, IMouse
    {
        readonly InputVisual.Lamp[] buttons = new InputVisual.Lamp[5];
        readonly WheelArt roll;

        PhotoMouse(MouseShot s, Color on)
        {
            Width = s.Wide + MouseShot.Pad * 2; Height = MouseShot.High + MouseShot.Pad * 2;
            // a soft shadow, so a black mouse shows on a dark game
            Children.Add(new ArtView(Width, Height, 0, true, (d, t) => { foreach (double w in new[] { 7.0, 4.5, 2.4 }) d.DrawGeometry(null, Ink.P(Ink.A(Ink.Black, 0.11), w), s.Outline); }));
            var pic = new Image { Source = s.Pic, Width = s.Wide, Height = MouseShot.High, Stretch = Stretch.Fill, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(pic, BitmapScalingMode.HighQuality);
            SetLeft(pic, MouseShot.Pad);
            SetTop(pic, MouseShot.Pad);
            Children.Add(pic);
            for (int i = 0; i < 5; i++)
            {
                var g = s.Areas[i];
                if (g == null) continue;
                bool side = i > 2, wheel = i == 2;
                buttons[i] = Lamp(d =>
                {
                    // the ones under the thumb are slivers from above, so they shine past the edge
                    d.DrawGeometry(null, Ink.P(Ink.A(on, side ? 0.45 : 0.28), side ? 7 : 5), g);
                    d.DrawGeometry(Ink.B(Ink.A(on, side ? 1 : wheel ? 0.8 : 0.68)), Ink.P(on, side ? 2.4 : 1.3), g);
                });
            }
            // where the picture's wheel is; one it wasn't found on gets it where they usually are
            roll = MouseView.Rolling(this, s.Wheel.Width > 3 && s.Wheel.Height > 6 ? s.Wheel : new Rect(Width / 2 - 6, Height * 0.2 - 14, 12, 28), on);
        }

        /// <summary>The picture, or one of Sovereign's own mice when the file can't be read any more.</summary>
        public static FrameworkElement Make(MousePhoto m, Color on)
        {
            var s = MouseShot.Of(m);
            if (s != null) return new PhotoMouse(s, on);
            return new MouseView("egg", Ink.Hex("#1E2127"), on);
        }

        InputVisual.Lamp Lamp(Action<DrawingContext> draw)
        {
            var v = new ArtView(Width, Height, 0, true, (d, t) => draw(d)) { Opacity = 0 };
            Children.Add(v);
            return new InputVisual.Lamp { Lit = v };
        }

        public void Press(int vk, bool isDown) { }
        public void Move(int dx, int dy) { }
        public void Button(int i, bool isDown) { if (i >= 0 && i < 5 && buttons[i] != null) InputVisual.Light(buttons[i], isDown); }
        public void Wheel(int delta) { KeysView.Roll(new[] { roll }, delta > 0); }
        public double ButtonLevel(int i) { return buttons[i] == null ? -1 : buttons[i].Level; }
    }
}
