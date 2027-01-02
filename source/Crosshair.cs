using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Sovereign
{
    /// <summary>How a crosshair looks. Sizes are in screen pixels, so it's equally sharp on every screen. It travels as a
    /// short code (LX1;...) you can copy, paste and send to a friend.</summary>
    public class CrosshairLook
    {
        public string Shape = "cross";   // cross, t, x, dot, circle, circledot
        public int Length = 6, Thickness = 2, Gap = 3, Dot = 2, Radius = 8;
        public string Color = "#00FF88";
        public int Opacity = 100;
        public bool Outline = true;
        public int OutlineWidth = 1;
        public string OutlineColor = "#000000";
        public bool CentreDot = false;

        public static readonly string[][] Shapes =
        {
            new[] { "cross", "Cross" }, new[] { "t", "T" }, new[] { "x", "X" },
            new[] { "dot", "Dot" }, new[] { "circle", "Circle" }, new[] { "circledot", "Circle and dot" }
        };

        public bool HasArms { get { return Shape == "cross" || Shape == "t" || Shape == "x"; } }
        public bool HasRing { get { return Shape == "circle" || Shape == "circledot"; } }
        public bool HasDot { get { return Shape == "dot" || Shape == "circledot" || (HasArms && CentreDot); } }

        public void Clamp()
        {
            if (!Shapes.Any(s => s[0] == Shape)) Shape = "cross";
            Length = Math.Max(1, Math.Min(40, Length));
            Thickness = Math.Max(1, Math.Min(10, Thickness));
            Gap = Math.Max(0, Math.Min(30, Gap));
            Dot = Math.Max(1, Math.Min(12, Dot));
            Radius = Math.Max(2, Math.Min(40, Radius));
            Opacity = Math.Max(10, Math.Min(100, Opacity));
            OutlineWidth = Math.Max(1, Math.Min(3, OutlineWidth));
            Color = ColorPick.ToHex(ColorPick.Parse(Color, Colors.Lime));
            OutlineColor = ColorPick.ToHex(ColorPick.Parse(OutlineColor, Colors.Black));
        }

        public CrosshairLook Clone() { return Parse(ToCode()); }

        /// <summary>The look as a code: LX1;s=cross;l=6;t=2;g=3;d=2;r=8;c=00FF88;a=100;o=1;ow=1;oc=000000;cd=0</summary>
        public string ToCode()
        {
            return string.Format(CultureInfo.InvariantCulture, "LX1;s={0};l={1};t={2};g={3};d={4};r={5};c={6};a={7};o={8};ow={9};oc={10};cd={11}",
                Shape, Length, Thickness, Gap, Dot, Radius, Color.TrimStart('#'), Opacity, Outline ? 1 : 0, OutlineWidth, OutlineColor.TrimStart('#'), CentreDot ? 1 : 0);
        }

        /// <summary>A look from its code (spaces and line breaks around it are fine). Null if it isn't a crosshair code.</summary>
        public static CrosshairLook Parse(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return null;
            string[] parts = code.Trim().Split(';');
            if (parts[0].Trim() != "LX1") return null;
            var l = new CrosshairLook();
            foreach (string p in parts.Skip(1))
            {
                int eq = p.IndexOf('=');
                if (eq <= 0) continue;
                string k = p.Substring(0, eq).Trim(), v = p.Substring(eq + 1).Trim();
                int n;
                bool num = int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n);
                switch (k)
                {
                    case "s": l.Shape = v.ToLowerInvariant(); break;
                    case "l": if (num) l.Length = n; break;
                    case "t": if (num) l.Thickness = n; break;
                    case "g": if (num) l.Gap = n; break;
                    case "d": if (num) l.Dot = n; break;
                    case "r": if (num) l.Radius = n; break;
                    case "c": l.Color = "#" + v; break;
                    case "a": if (num) l.Opacity = n; break;
                    case "o": l.Outline = v == "1"; break;
                    case "ow": if (num) l.OutlineWidth = n; break;
                    case "oc": l.OutlineColor = "#" + v; break;
                    case "cd": l.CentreDot = v == "1"; break;
                }
            }
            l.Clamp();
            return l;
        }

        /// <summary>How far from the middle anything is drawn, outline included, in pixels.</summary>
        public int Extent
        {
            get
            {
                int ow = Outline ? OutlineWidth : 0, e = 0;
                if (HasArms) e = Math.Max(e, Thickness + Gap + Length + ow);
                if (HasRing) e = Math.Max(e, Radius + Thickness + ow);
                if (HasDot) e = Math.Max(e, Dot + ow);
                return e + 1;
            }
        }

        /// <summary>The width and height of a box the crosshair fits in, middle pixel and all (always even).</summary>
        public int BoxPx { get { int s = 2 * (Extent + 3); return Math.Max(24, s + (s & 1)); } }

        public static CrosshairLook Default { get { return Presets[0].Item2.Clone(); } }

        /// <summary>Sovereign's own starting points.</summary>
        public static readonly List<Tuple<string, CrosshairLook>> Presets = new List<Tuple<string, CrosshairLook>>
        {
            Tuple.Create("Classic", new CrosshairLook()),
            Tuple.Create("Small", new CrosshairLook { Length = 4, Gap = 2, Color = "#00E5FF" }),
            Tuple.Create("No gap", new CrosshairLook { Length = 7, Gap = 0, Color = "#FFFFFF" }),
            Tuple.Create("Big", new CrosshairLook { Length = 12, Thickness = 3, Gap = 6, Color = "#FFE14D" }),
            Tuple.Create("Dot", new CrosshairLook { Shape = "dot", Dot = 4, Color = "#FF3B5C" }),
            Tuple.Create("Ring", new CrosshairLook { Shape = "circledot", Radius = 10, Thickness = 2, Dot = 2, Color = "#FFFFFF" }),
            Tuple.Create("T", new CrosshairLook { Shape = "t", Length = 7, Gap = 3, Color = "#7CFF4D" }),
            Tuple.Create("X", new CrosshairLook { Shape = "x", Length = 6, Gap = 3, Color = "#FF5CF0" }),
        };

        /// <summary>Your saved crosshairs: "name=code" with | between.</summary>
        public static List<Tuple<string, CrosshairLook>> ParseSaved(string s)
        {
            var list = new List<Tuple<string, CrosshairLook>>();
            foreach (string item in (s ?? "").Split('|'))
            {
                int eq = item.IndexOf('=');
                if (eq <= 0) continue;
                var look = Parse(item.Substring(eq + 1));
                if (look != null) list.Add(Tuple.Create(item.Substring(0, eq), look));
            }
            return list;
        }

        public static string FormatSaved(IEnumerable<Tuple<string, CrosshairLook>> list)
        {
            return string.Join("|", list.Select(t => t.Item1.Replace("|", " ").Replace("=", " ").Trim() + "=" + t.Item2.ToCode()));
        }
    }

    /// <summary>Draws a crosshair in the middle of its box, on whole screen pixels so lines stay sharp.</summary>
    class CrosshairView : FrameworkElement
    {
        CrosshairLook look;
        readonly double scale;   // screen pixels per WPF unit

        public CrosshairView(CrosshairLook look, double scale)
        {
            this.scale = scale > 0 ? scale : 1;
            Set(look);
            IsHitTestVisible = false;
        }

        public CrosshairLook Look { get { return look; } }

        public void Set(CrosshairLook l)
        {
            look = l ?? CrosshairLook.Default;
            int px = look.BoxPx;
            Width = px / scale;
            Height = px / scale;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            Draw(dc, look, scale);
        }

        /// <summary>The crosshair in a box of look.BoxPx pixels, the middle pixel at BoxPx / 2.</summary>
        public static void Draw(DrawingContext dc, CrosshairLook l, double scale)
        {
            int box = l.BoxPx, c = box / 2;
            double k = 1 / scale;
            var fill = new SolidColorBrush(ColorPick.Parse(l.Color, Colors.Lime));
            var edge = new SolidColorBrush(ColorPick.Parse(l.OutlineColor, Colors.Black));
            int ow = l.Outline ? l.OutlineWidth : 0;
            int t = l.Thickness, a = c - (t - 1) / 2;   // the middle square, t wide, starts at pixel a
            // rectangles in pixels: x, y, width, height
            var rects = new List<int[]>();
            if (l.Shape == "cross" || l.Shape == "t")
            {
                rects.Add(new[] { a + t + l.Gap, a, l.Length, t });               // right
                rects.Add(new[] { a - l.Gap - l.Length, a, l.Length, t });        // left
                rects.Add(new[] { a, a + t + l.Gap, t, l.Length });               // down
                if (l.Shape == "cross") rects.Add(new[] { a, a - l.Gap - l.Length, t, l.Length });   // up
                if (l.Gap == 0) rects.Add(new[] { a, a, t, t });                  // no gap: one solid shape
            }
            int d = l.Dot, da = c - (d - 1) / 2;
            bool dot = l.HasDot && !((l.Shape == "cross" || l.Shape == "t") && l.Gap == 0 && d <= t);
            dc.PushOpacity(l.Opacity / 100.0);
            // the outline first, all of it, then the colour on top: the outline never covers another part
            for (int pass = ow > 0 ? 0 : 1; pass < 2; pass++)
            {
                int grow = pass == 0 ? ow : 0;
                Brush b = pass == 0 ? edge : fill;
                foreach (var r in rects)
                    dc.DrawRectangle(b, null, new Rect((r[0] - grow) * k, (r[1] - grow) * k, (r[2] + 2 * grow) * k, (r[3] + 2 * grow) * k));
                if (l.Shape == "x")
                {
                    // the arms turned a quarter: drawn as a cross around the middle point, rotated 45 degrees
                    double m = (a + t / 2.0) * k;
                    dc.PushTransform(new RotateTransform(45, m, m));
                    foreach (var r in new[]
                    {
                        new[] { a + t + l.Gap, a, l.Length, t }, new[] { a - l.Gap - l.Length, a, l.Length, t },
                        new[] { a, a + t + l.Gap, t, l.Length }, new[] { a, a - l.Gap - l.Length, t, l.Length }
                    })
                        dc.DrawRectangle(b, null, new Rect((r[0] - grow) * k, (r[1] - grow) * k, (r[2] + 2 * grow) * k, (r[3] + 2 * grow) * k));
                    dc.Pop();
                }
                if (l.HasRing)
                {
                    double m = (a + t / 2.0) * k;
                    dc.DrawEllipse(null, new Pen(b, (t + 2 * grow) * k), new Point(m, m), l.Radius * k, l.Radius * k);
                }
                if (dot) dc.DrawRectangle(b, null, new Rect((da - grow) * k, (da - grow) * k, (d + 2 * grow) * k, (d + 2 * grow) * k));
            }
            dc.Pop();
        }

        /// <summary>The crosshair as a picture at screen pixels (for the page's close-up and the self-test).</summary>
        public static BitmapSource Picture(CrosshairLook l)
        {
            int box = l.BoxPx;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) Draw(dc, l, 1);
            var rtb = new RenderTargetBitmap(box, box, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }
    }

    /// <summary>The crosshair on your screen: a see-through window that clicks go straight through, kept on top, in the
    /// middle of the screen Sovereign records. Unless you want it in your clips, it's kept out of every capture.</summary>
    public class CrosshairWindow : Window
    {
        readonly CrosshairView view;
        readonly DispatcherTimer keepOnTop;
        IntPtr hwnd;
        bool inClips;
        int x, y, size;

        public CrosshairWindow(CrosshairLook look, double scale)
        {
            Title = "Sovereign crosshair";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            Topmost = true; ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize; Focusable = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -32000; Top = -32000;
            view = new CrosshairView(look, scale) { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            Content = view;
            SizeToContent = SizeToContent.Manual;
            SourceInitialized += (s, e) =>
            {
                hwnd = new WindowInteropHelper(this).Handle;
                Native.MakeOverlay(hwnd, true, false);
                Native.SetWindowDisplayAffinity(hwnd, inClips ? 0u : 0x11u);
                PlaceNow();
            };
            keepOnTop = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            keepOnTop.Tick += (s, e) => PlaceNow();
            Loaded += (s, e) => keepOnTop.Start();
            Closed += (s, e) => keepOnTop.Stop();
        }

        public IntPtr Handle { get { return hwnd; } }
        public CrosshairLook Look { get { return view.Look; } }
        public bool InClips { get { return inClips; } }

        /// <summary>Its look, where its middle pixel goes (screen pixels), and whether captures see it.</summary>
        public void Set(CrosshairLook look, int centreX, int centreY, bool clips)
        {
            view.Set(look);
            size = look.BoxPx;
            x = centreX - size / 2;
            y = centreY - size / 2;
            Width = view.Width;
            Height = view.Height;
            inClips = clips;
            if (hwnd != IntPtr.Zero) Native.SetWindowDisplayAffinity(hwnd, clips ? 0u : 0x11u);
            PlaceNow();
        }

        void PlaceNow()
        {
            // on whole pixels, on top of everything (a game going fullscreen can end up above it), without taking focus
            if (hwnd != IntPtr.Zero && size > 0) OverlayScreen.SetWindowPos(hwnd, new IntPtr(-1), x, y, size, size, 0x0010 | 0x0200);
        }

        /// <summary>Where it is on the screen, in pixels (for the self-test).</summary>
        public Int32Rect PlacePx { get { return new Int32Rect(x, y, size, size); } }
    }

    /// <summary>Turns the crosshair on and off and keeps it matching your settings.</summary>
    public class Crosshairs
    {
        readonly Core core;
        CrosshairWindow win;
        public bool Live = true;   // false in the snapshot: nothing on your screen

        public Crosshairs(Core core) { this.core = core; }

        public CrosshairWindow Window { get { return win; } }

        public CrosshairLook Look
        {
            get { return CrosshairLook.Parse(core.S.CrosshairStyle) ?? CrosshairLook.Default; }
        }

        /// <summary>Where its middle pixel goes: the middle of the screen Sovereign records, nudged by your offset.</summary>
        public Point CentrePx()
        {
            var d = Displays.Resolve(core.S.Display);
            return new Point(d.X + d.Width / 2 + core.S.CrosshairOffsetX, d.Y + d.Height / 2 + core.S.CrosshairOffsetY);
        }

        public void Apply()
        {
            if (!Live) return;
            try
            {
                if (!core.S.CrosshairOn)
                {
                    if (win != null) { win.Close(); win = null; }
                    return;
                }
                var p = CentrePx();
                if (win == null)
                {
                    win = new CrosshairWindow(Look, OverlayScreen.Scale);
                    win.Set(Look, (int)p.X, (int)p.Y, core.S.CrosshairInClips);
                    win.Show();
                }
                win.Set(Look, (int)p.X, (int)p.Y, core.S.CrosshairInClips);
            }
            catch (Exception ex) { Log.Write("Crosshair: " + ex.Message); }
        }

        public void Toggle()
        {
            core.S.CrosshairOn = !core.S.CrosshairOn;
            core.Changed();
            Apply();
        }
    }

    partial class MainWindow
    {
        /// <summary>The Crosshair page: a crosshair over any game, its look built here, with presets and a code to share.</summary>
        FrameworkElement CrosshairPage()
        {
            var S = core.S;
            StackPanel body;
            var page = Page("Crosshair", "A crosshair in the middle of your screen, on top of any game. Only you see it unless you want it in your clips.", out body);
            var look = core.Crosshair.Look;
            Action<CrosshairLook> keep = l =>
            {
                l.Clamp();
                S.CrosshairStyle = l.ToCode();
                Changed();
                core.Crosshair.Apply();
            };

            // ---- the preview: actual size over a sample scene, and a close-up of every pixel
            var card = new Border { Background = UI.B("CardBrush"), BorderBrush = UI.B("LineBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(14), Margin = new Thickness(0, 0, 0, 6) };
            var cg = new Grid();
            cg.ColumnDefinitions.Add(new ColumnDefinition());
            cg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            cg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            card.Child = cg;
            var scene = new Grid { Height = 220, ClipToBounds = true };
            scene.Children.Add(new Border { CornerRadius = new CornerRadius(9), Background = new LinearGradientBrush(Color.FromRgb(0x5E, 0x8F, 0xC2), Color.FromRgb(0xC9, 0xDB, 0xE6), 90) });
            scene.Children.Add(new Border { CornerRadius = new CornerRadius(0, 0, 9, 9), Height = 80, VerticalAlignment = VerticalAlignment.Bottom, Background = new LinearGradientBrush(Color.FromRgb(0x4E, 0x7D, 0x3A), Color.FromRgb(0x2E, 0x52, 0x24), 90) });
            scene.Children.Add(new Border { Width = 70, Height = 110, Background = UI.Hex("#707076"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 40) });
            var actual = new CrosshairView(look, OverlayScreen.Scale) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            scene.Children.Add(actual);
            var sceneTag = new Border { CornerRadius = new CornerRadius(6), Background = UI.Hex("#B3070708"), Padding = new Thickness(8, 3, 8, 4), Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = new TextBlock { Text = "Actual size", FontSize = 11.5, Foreground = Brushes.White } };
            scene.Children.Add(sceneTag);
            cg.Children.Add(scene);
            var zoomBox = new Border { Height = 220, CornerRadius = new CornerRadius(9), Background = UI.Hex("#46464B"), ClipToBounds = true };
            var zoom = new Image { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(zoom, BitmapScalingMode.NearestNeighbor);
            var zoomGrid = new Grid();
            zoomGrid.Children.Add(zoom);
            zoomGrid.Children.Add(new Border { CornerRadius = new CornerRadius(6), Background = UI.Hex("#B3070708"), Padding = new Thickness(8, 3, 8, 4), Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = new TextBlock { Text = "Close-up", FontSize = 11.5, Foreground = Brushes.White } });
            zoomBox.Child = zoomGrid;
            Grid.SetColumn(zoomBox, 2);
            cg.Children.Add(zoomBox);
            var codeBox = UI.Input(look.ToCode(), v => { }, 330);
            codeBox.IsReadOnly = true;
            codeBox.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            codeBox.FontSize = 11.5;
            Action showLook = () =>
            {
                actual.Set(look);
                var pic = CrosshairView.Picture(look);
                int zf = Math.Max(2, Math.Min(8, 200 / look.BoxPx));
                zoom.Source = pic;
                zoom.Width = pic.PixelWidth * zf / OverlayScreen.Scale;
                zoom.Height = pic.PixelHeight * zf / OverlayScreen.Scale;
                codeBox.Text = look.ToCode();
            };
            showLook();
            Action changed = () => { keep(look); showLook(); };
            body.Children.Add(card);

            var onRow = UI.Row("Show it on your screen", S.HotkeyCrosshair.Length > 0 ? Hotkey.Pretty(S.HotkeyCrosshair) : null,
                UI.Toggle(S.CrosshairOn, v => { S.CrosshairOn = v; Changed(); core.Crosshair.Apply(); }));
            body.Children.Add(onRow);
            body.Children.Add(UI.Row("In your clips", "?Off: only you see it.",
                UI.Toggle(S.CrosshairInClips, v => { S.CrosshairInClips = v; Changed(); core.Crosshair.Apply(); })));
            var warn = UI.T("Some games and tournaments don't allow crosshair overlays. Check the rules before ranked or competitive play.", "Dim", new Thickness(4, 8, 0, 0));
            warn.TextWrapping = TextWrapping.Wrap;
            warn.FontSize = 12.5;
            warn.Foreground = UI.B("WarnBrush");
            body.Children.Add(warn);

            // ---- shape
            body.Children.Add(UI.Section("Shape"));
            var shapes = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            foreach (var sh in CrosshairLook.Shapes)
            {
                string key = sh[0];
                var sample = look.Clone();
                sample.Shape = key;
                if (sample.HasRing && sample.Radius < 6) sample.Radius = 6;
                shapes.Children.Add(PickTile(CrosshairView.Picture(sample), sh[1], look.Shape == key, () => { look.Shape = key; keep(look); Reload(); }));
            }
            body.Children.Add(shapes);

            // ---- look
            body.Children.Add(UI.Section("Look"));
            body.Children.Add(UI.Row("Colour", null, ColorPick.Button(look.Color, h => { look.Color = h; changed(); }, h => { look.Color = h; changed(); })));
            body.Children.Add(UI.Row("Opacity", null, UI.SliderBox(10, 100, look.Opacity, 5, v => Math.Round(v) + " %", v => { look.Opacity = (int)Math.Round(v); changed(); }, 180)));
            Func<double, string> px = v => Math.Round(v) + " px";
            if (look.HasArms)
            {
                body.Children.Add(UI.Row("Length", null, UI.SliderBox(1, 40, look.Length, 1, px, v => { look.Length = (int)Math.Round(v); changed(); }, 180)));
                body.Children.Add(UI.Row("Gap", null, UI.SliderBox(0, 30, look.Gap, 1, px, v => { look.Gap = (int)Math.Round(v); changed(); }, 180)));
            }
            if (look.HasArms || look.HasRing)
                body.Children.Add(UI.Row("Thickness", null, UI.SliderBox(1, 10, look.Thickness, 1, px, v => { look.Thickness = (int)Math.Round(v); changed(); }, 180)));
            if (look.HasRing)
                body.Children.Add(UI.Row("Circle size", null, UI.SliderBox(2, 40, look.Radius, 1, px, v => { look.Radius = (int)Math.Round(v); changed(); }, 180)));
            if (look.HasArms)
                body.Children.Add(UI.Row("Centre dot", null, UI.Toggle(look.CentreDot, v => { look.CentreDot = v; keep(look); Reload(); })));
            if (look.HasDot)
                body.Children.Add(UI.Row("Dot size", null, UI.SliderBox(1, 12, look.Dot, 1, px, v => { look.Dot = (int)Math.Round(v); changed(); }, 180)));

            body.Children.Add(UI.Section("Outline"));
            body.Children.Add(UI.Row("Outline", null, UI.Toggle(look.Outline, v => { look.Outline = v; keep(look); Reload(); })));
            if (look.Outline)
            {
                body.Children.Add(UI.Row("Outline width", null, UI.SliderBox(1, 3, look.OutlineWidth, 1, px, v => { look.OutlineWidth = (int)Math.Round(v); changed(); }, 180)));
                body.Children.Add(UI.Row("Outline colour", null, ColorPick.Button(look.OutlineColor, h => { look.OutlineColor = h; changed(); }, h => { look.OutlineColor = h; changed(); })));
            }

            body.Children.Add(UI.Section("Position"));
            Action moved = () => { Changed(); core.Crosshair.Apply(); };
            body.Children.Add(UI.Row("Left and right", null, UI.SliderBox(-100, 100, S.CrosshairOffsetX, 1, px, v => { S.CrosshairOffsetX = (int)Math.Round(v); moved(); }, 180)));
            body.Children.Add(UI.Row("Up and down", null, UI.SliderBox(-100, 100, S.CrosshairOffsetY, 1, px, v => { S.CrosshairOffsetY = (int)Math.Round(v); moved(); }, 180)));
            var centre = UI.Btn("Back to the middle", "Btn", () => { S.CrosshairOffsetX = 0; S.CrosshairOffsetY = 0; moved(); Reload(); }, "\uE72C");
            centre.IsEnabled = S.CrosshairOffsetX != 0 || S.CrosshairOffsetY != 0;
            body.Children.Add(UI.Row("Middle", null, centre));

            // ---- presets: Sovereign's, then yours
            body.Children.Add(UI.Section("Presets"));
            var presets = new WrapPanel();
            string code = look.ToCode();
            foreach (var p in CrosshairLook.Presets)
            {
                var pl = p.Item2;
                presets.Children.Add(PickTile(CrosshairView.Picture(pl), p.Item1, pl.ToCode() == code, () => { keep(pl.Clone()); Reload(); }));
            }
            body.Children.Add(presets);

            body.Children.Add(UI.Section("My crosshairs"));
            var saved = CrosshairLook.ParseSaved(S.CrosshairSaved);
            if (saved.Count == 0)
            {
                var none = UI.T("None yet", "Dim", new Thickness(4, 0, 0, 6));
                none.FontSize = 12.5;
                body.Children.Add(none);
            }
            else
            {
                var mine = new WrapPanel();
                foreach (var p in saved)
                {
                    var item = p;
                    var tile = PickTile(CrosshairView.Picture(item.Item2), item.Item1, item.Item2.ToCode() == code, () => { keep(item.Item2.Clone()); Reload(); });
                    tile.ToolTip = item.Item1 + "  (right-click to remove)";
                    tile.MouseRightButtonUp += (s, e) =>
                    {
                        e.Handled = true;
                        UI.Menu(tile, true, new List<UI.MenuItem> { new UI.MenuItem("\uE74D", "Remove " + item.Item1, () =>
                        {
                            var left = CrosshairLook.ParseSaved(S.CrosshairSaved).Where(x => x.Item1 != item.Item1).ToList();
                            S.CrosshairSaved = CrosshairLook.FormatSaved(left);
                            Changed();
                            Reload();
                        }, true) });
                    };
                    mine.Children.Add(tile);
                }
                body.Children.Add(mine);
            }
            string newName = "My crosshair " + (saved.Count + 1);
            var nameBox = UI.Input(newName, v => newName = v, 200);
            var saveBtn = UI.Btn("Save", "PrimaryBtn", () =>
            {
                string n = (newName ?? "").Replace("|", " ").Replace("=", " ").Trim();
                if (n.Length == 0) return;
                var list = CrosshairLook.ParseSaved(S.CrosshairSaved).Where(x => x.Item1 != n).ToList();
                list.Add(Tuple.Create(n, look.Clone()));
                S.CrosshairSaved = CrosshairLook.FormatSaved(list);
                Changed();
                Reload();
            }, "\uE74E");
            body.Children.Add(UI.Row("Save this one", null, UI.HStack(nameBox, saveBtn)));

            // ---- share
            body.Children.Add(UI.Section("Share"));
            var copy = UI.Btn("Copy", "Btn", () => { try { Clipboard.SetText(look.ToCode()); Toast.Show(core, "Crosshair code copied", "Paste it to a friend, or into Sovereign on another PC.", null, null, false, "\uE8C8"); } catch (Exception ex) { Toast.Show(core, "Couldn't copy it", ex.Message, null, null, true); } }, "\uE8C8");
            body.Children.Add(UI.Row("Its code", null, UI.HStack(codeBox, copy)));
            var paste = UI.Btn("Paste a code", "Btn", () =>
            {
                string text = "";
                try { text = Clipboard.GetText(); } catch { }
                var got = CrosshairLook.Parse(text);
                if (got == null) { Toast.Show(core, "That isn't a crosshair code", "Copy a code that starts with LX1; and try again.", null, null, true); return; }
                keep(got);
                Reload();
            }, "\uE77F");
            body.Children.Add(UI.Row("Use a code", null, paste));
            return page;
        }

        /// <summary>A square tile with a picture over a name, lit when it's the one in use.</summary>
        Border PickTile(BitmapSource pic, string name, bool on, Action click)
        {
            var sp = new StackPanel();

            var holder = new Grid { Height = 64, Background = UI.Hex("#46464B") };
            // twice its real size, pixel for pixel, so even a small dot shows (smaller again if it doesn't fit)
            var big = new Image { Source = pic, Stretch = Stretch.Fill, Width = pic.PixelWidth * 2 / OverlayScreen.Scale, Height = pic.PixelHeight * 2 / OverlayScreen.Scale };
            RenderOptions.SetBitmapScalingMode(big, BitmapScalingMode.NearestNeighbor);
            var vb = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = big, Margin = new Thickness(4) };
            holder.Children.Add(vb);
            var clip = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = holder };
            sp.Children.Add(clip);
            sp.Children.Add(new TextBlock { Text = name, FontSize = 12, Foreground = UI.B("TextBrush"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 7, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            var tile = new Border
            {
                Width = 104, Padding = new Thickness(6, 6, 6, 8), Margin = new Thickness(0, 0, 8, 8), CornerRadius = new CornerRadius(10), Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1.5), Child = sp, ToolTip = name
            };
            if (on) { tile.SetResourceReference(Border.BorderBrushProperty, "AccentBrush"); tile.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush"); }
            else { tile.BorderBrush = UI.B("LineBrush"); tile.Background = UI.B("CardBrush"); }
            tile.MouseEnter += (s, e) => { if (!on) tile.Background = UI.B("CardHoverBrush"); };
            tile.MouseLeave += (s, e) => { if (!on) tile.Background = UI.B("CardBrush"); };
            tile.MouseLeftButtonUp += (s, e) => click();
            return tile;
        }
    }
}
