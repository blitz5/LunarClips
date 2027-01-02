using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PathShape = System.Windows.Shapes.Path;
using RectShape = System.Windows.Shapes.Rectangle;
using Ellipse = System.Windows.Shapes.Ellipse;
using Polygon = System.Windows.Shapes.Polygon;
using Shape = System.Windows.Shapes.Shape;

namespace Sovereign
{
    // Overlays are things Sovereign draws on top of your screen: the keys and mouse buttons you press, pictures and GIFs,
    // and your camera. Each one is a small see-through window that clicks pass straight through, so the capture
    // records it like everything else on the screen. Blending them into the video inside ffmpeg instead would mean
    // copying every 120 fps frame off the graphics card (1.5+ CPU cores, measured); a window costs almost nothing.

    /// <summary>Where an overlay sits on the recorded screen: its left and top edges and its width, each as a part
    /// (0..1) of that screen, so it stays in the same spot when the resolution changes.</summary>
    struct OverlayPlace
    {
        public double X, Y, W;
        public OverlayPlace(double x, double y, double w) { X = x; Y = y; W = w; }

        public static OverlayPlace Parse(string s, OverlayPlace fallback)
        {
            if (string.IsNullOrEmpty(s)) return fallback;
            var p = s.Split(',');
            double x, y, w;
            if (p.Length < 3
                || !double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x)
                || !double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y)
                || !double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out w)
                || double.IsNaN(x) || double.IsNaN(y) || double.IsNaN(w) || double.IsInfinity(x) || double.IsInfinity(y) || double.IsInfinity(w)) return fallback;
            return new OverlayPlace(x, y, w).Clamped();
        }

        public OverlayPlace Clamped()
        {
            double w = Math.Max(0.02, Math.Min(1, W));
            return new OverlayPlace(Math.Max(0, Math.Min(1 - w, X)), Math.Max(0, Math.Min(0.98, Y)), w);
        }

        public override string ToString() { return string.Format(CultureInfo.InvariantCulture, "{0:0.####},{1:0.####},{2:0.####}", X, Y, W); }
    }

    /// <summary>The screen Sovereign records, in WPF units (Sovereign is DPI aware for the whole system, so one scale fits all).</summary>
    static class OverlayScreen
    {
        public static double Scale = 1;
        public static Rect Bounds = new Rect(0, 0, 1920, 1080);

        public static void Update(string display)
        {
            try { using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) Scale = Math.Max(0.5, g.DpiX / 96.0); } catch { Scale = 1; }
            var d = Displays.Resolve(display);
            Bounds = new Rect(d.X / Scale, d.Y / Scale, Math.Max(100, d.Width) / Scale, Math.Max(100, d.Height) / Scale);
        }

        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    }

    /// <summary>One overlay on the screen. Clicks pass through it, it never takes focus and it stays out of Alt+Tab.
    /// While you move overlays it gets an outline, its name and a corner to resize it by.</summary>
    class OverlayWindow : Window
    {
        public readonly string Label;
        public bool Managed;   // Overlays keeps it on top, in your order; otherwise it keeps itself on top
        public IntPtr Handle { get { return hwnd; } }
        readonly Grid root = new Grid();
        readonly Grid edit = new Grid();
        readonly Border grip;
        readonly Func<OverlayPlace> getPlace;
        readonly Action<OverlayPlace> setPlace;
        readonly DispatcherTimer keepOnTop;
        double aspect;
        IntPtr hwnd;
        bool editing;
        int dragMode;   // 1 moving, 2 resizing
        Point dragStart;
        double startLeft, startTop, startWidth;

        public OverlayWindow(string label, FrameworkElement content, double aspect, Func<OverlayPlace> get, Action<OverlayPlace> set)
        {
            Label = label;
            this.aspect = aspect > 0 ? aspect : 1;
            getPlace = get;
            setPlace = set;
            Title = "Sovereign overlay: " + label;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            Topmost = true; ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize; Focusable = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            root.Children.Add(new Viewbox { Stretch = Stretch.Uniform, Child = content });

            var outline = new RectShape { StrokeThickness = 2, StrokeDashArray = new DoubleCollection { 4, 3 }, RadiusX = 6, RadiusY = 6 };
            outline.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
            outline.SetResourceReference(Shape.FillProperty, "AccentSoftBrush");
            edit.Children.Add(outline);
            edit.Children.Add(new Border
            {
                Background = UI.Hex("#E6101116"), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 4), Margin = new Thickness(6),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
                Child = new TextBlock { Text = label, FontSize = 12, Foreground = Brushes.White, FontFamily = UI.F("UiFont") }
            });
            grip = new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(4), Margin = new Thickness(3), Cursor = Cursors.SizeNWSE,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, ToolTip = "Drag to resize"
            };
            grip.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            edit.Children.Add(grip);
            edit.Visibility = Visibility.Collapsed;
            root.Children.Add(edit);
            Content = root;

            SourceInitialized += (s, e) =>
            {
                hwnd = new WindowInteropHelper(this).Handle;
                Native.MakeOverlay(hwnd, true, false);   // never hidden from capture: being recorded is the point
                if (editing) SetEditing(true);
            };
            keepOnTop = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            keepOnTop.Tick += (s, e) => OnTop();
            Loaded += (s, e) => { if (!Managed) keepOnTop.Start(); };
            Closed += (s, e) => keepOnTop.Stop();
            root.MouseLeftButtonDown += Down;
            root.MouseMove += MoveMouse;
            root.MouseLeftButtonUp += Up;
            root.LostMouseCapture += (s, e) => { if (dragMode != 0) { dragMode = 0; Save(); } };
            Place();
        }

        public double Aspect { get { return aspect; } }

        /// <summary>Puts the window where its saved place says, kept inside the recorded screen.</summary>
        public void Place() { PlaceAt(getPlace()); }

        /// <summary>Puts the window at a place without saving it (the live preview moves it while you drag).</summary>
        public void PlaceAt(OverlayPlace p)
        {
            Rect d = OverlayScreen.Bounds;
            double w = Math.Max(40, Math.Min(d.Width, p.W * d.Width));
            double h = w * aspect;
            if (h > d.Height) { h = d.Height; w = h / aspect; }
            Width = w; Height = h;
            Left = d.X + Math.Max(0, Math.Min(d.Width - w, p.X * d.Width));
            Top = d.Y + Math.Max(0, Math.Min(d.Height - h, p.Y * d.Height));
        }

        /// <summary>Puts the window at a place and saves it there.</summary>
        public void Commit(OverlayPlace p) { PlaceAt(p); Save(); }

        void Save()
        {
            Rect d = OverlayScreen.Bounds;
            setPlace(new OverlayPlace((Left - d.X) / d.Width, (Top - d.Y) / d.Height, Width / d.Width).Clamped());
        }

        public bool Editing { get { return editing; } }

        public void SetEditing(bool on)
        {
            editing = on;
            edit.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            root.Background = on ? new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) : null;   // the whole box can be grabbed, not just its pixels
            if (hwnd == IntPtr.Zero) return;
            long ex = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64();
            ex = on ? ex & ~Native.WS_EX_TRANSPARENT : ex | Native.WS_EX_TRANSPARENT;
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
        }

        /// <summary>True while clicks go through to whatever is underneath (for the self-test).</summary>
        public bool ClickThrough
        {
            get { return hwnd != IntPtr.Zero && (Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64() & Native.WS_EX_TRANSPARENT) != 0; }
        }

        // ---- buttons in it that work, while everything else about it lets clicks through to your game
        DispatcherTimer feel;
        Func<IEnumerable<FrameworkElement>> buttons;

        /// <summary>These can be clicked: the window takes the mouse only while the pointer is on one of them.</summary>
        public void LetClick(Func<IEnumerable<FrameworkElement>> which)
        {
            buttons = which;
            feel = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            feel.Tick += (s, e) => Feel();
            Loaded += (s, e) =>
            {
                HwndSource.FromHwnd(hwnd).AddHook((IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool done) =>
                {
                    if (msg != 0x0021 /*WM_MOUSEACTIVATE*/) return IntPtr.Zero;
                    done = true;
                    return new IntPtr(3);   // MA_NOACTIVATE: a click never takes the keyboard from your game
                });
                feel.Start();
            };
            Closed += (s, e) => feel.Stop();
        }

        internal void Feel()
        {
            if (editing || hwnd == IntPtr.Zero || !IsVisible) return;
            Point at;
            bool near = false, on = IsMouseCaptureWithin;    // a button that's held down keeps the mouse until you let go
            if (!on && Pointer.At(out at))
            {
                Point p = PointFromScreen(at);
                near = p.X > -200 && p.Y > -200 && p.X < ActualWidth + 200 && p.Y < ActualHeight + 200;
                on = near && buttons().Any(b => b.IsVisible && b.IsEnabled && new Rect(b.RenderSize).Contains(b.PointFromScreen(at))) && Pointer.Usable();
            }
            var pace = TimeSpan.FromMilliseconds(near || on ? 25 : 100);     // often only while the pointer is close
            if (feel.Interval != pace) feel.Interval = pace;
            if (on != ClickThrough) return;
            long ex = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64();
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(on ? ex & ~Native.WS_EX_TRANSPARENT : ex | Native.WS_EX_TRANSPARENT));
        }

        void OnTop()
        {
            // a game going fullscreen can end up above us: put the overlay back on top without taking focus
            if (hwnd != IntPtr.Zero) OverlayScreen.SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0200);
        }

        Point ScreenPoint(MouseEventArgs e)
        {
            Point p = PointToScreen(e.GetPosition(this));
            return new Point(p.X / OverlayScreen.Scale, p.Y / OverlayScreen.Scale);
        }

        bool OnGrip(object source)
        {
            var d = source as DependencyObject;
            while (d != null) { if (d == grip) return true; d = d is Visual ? VisualTreeHelper.GetParent(d) : null; }
            return false;
        }

        void Down(object s, MouseButtonEventArgs e)
        {
            if (!editing) return;
            dragStart = ScreenPoint(e);
            startLeft = Left; startTop = Top; startWidth = Width;
            dragMode = OnGrip(e.OriginalSource) ? 2 : 1;
            root.CaptureMouse();
            e.Handled = true;
        }

        void MoveMouse(object s, MouseEventArgs e)
        {
            if (dragMode == 0) return;
            Point p = ScreenPoint(e);
            double dx = p.X - dragStart.X, dy = p.Y - dragStart.Y;
            Rect d = OverlayScreen.Bounds;
            if (dragMode == 1)
            {
                Left = Math.Max(d.X, Math.Min(d.Right - Width, startLeft + dx));
                Top = Math.Max(d.Y, Math.Min(d.Bottom - Height, startTop + dy));
            }
            else
            {
                double w = Math.Max(48, startWidth + Math.Max(dx, dy / aspect));
                w = Math.Min(w, Math.Min(d.Right - Left, (d.Bottom - Top) / aspect));
                Width = w;
                Height = w * aspect;
            }
        }

        void Up(object s, MouseButtonEventArgs e)
        {
            if (dragMode == 0) return;
            dragMode = 0;
            root.ReleaseMouseCapture();
            Save();
        }
    }

    // ---------------------------------------------------------------- keys and mouse

    /// <summary>The mouse pointer, for overlays with buttons.</summary>
    static class Pointer
    {
        [StructLayout(LayoutKind.Sequential)] struct Info { public int Size, Flags; public IntPtr Shape; public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct Box { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref Info i);
        [DllImport("user32.dll")] static extern bool GetClipCursor(out Box b);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

        public static Func<Point?> Test;      // the self-test: a made-up pointer (null: a game has hidden it)

        static Info Now() { var i = new Info { Size = Marshal.SizeOf(typeof(Info)) }; if (!GetCursorInfo(ref i)) i.Flags = -1; return i; }

        /// <summary>Where it is on the screen, in pixels.</summary>
        public static bool At(out Point p)
        {
            if (Test != null) { var t = Test(); p = t ?? new Point(); return t != null; }
            var i = Now();
            p = new Point(i.X, i.Y);
            return i.Flags >= 0;
        }

        /// <summary>Whether you can point at things with it. A game you aim in hides it: then every click is the game's. Roblox
        /// hides it too but draws its own in the same place; while you aim there, it's held in one spot.</summary>
        public static bool Usable()
        {
            if (Test != null) return true;
            var i = Now();
            if (i.Flags == 1) return true;
            Box b;
            if (i.Flags != 0 || !GetClipCursor(out b) || b.Right - b.Left < 100 || b.Bottom - b.Top < 100) return false;
            try
            {
                uint pid;
                GetWindowThreadProcessId(Native.GetForegroundWindow(), out pid);
                using (var g = System.Diagnostics.Process.GetProcessById((int)pid)) return g.ProcessName.StartsWith("RobloxPlayer", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
    }

    /// <summary>Key presses and mouse buttons from Windows' raw input: Sovereign only listens, it never changes or blocks
    /// what goes to the game, and nothing it hears is saved or sent anywhere. Listens only while the overlay is on.</summary>
    sealed class RawInput : IDisposable
    {
        public Action<int, bool> Key;      // virtual-key code, pressed
        public Action<int, bool> Button;   // 0 left, 1 right, 2 wheel click, 3 back (side), 4 forward (side)
        public Action<int> Wheel;          // + up, - down
        public Action<int, int> Move;      // how far the mouse went, in its own steps (right and down are +)
        public Action<int, bool, bool> Scan;   // scan code, extended (E0), pressed: for recording macros

        HwndSource src;
        IntPtr buf = IntPtr.Zero;
        readonly byte[] bytes = new byte[256];
        readonly HashSet<int> keysDown = new HashSet<int>();
        readonly bool[] buttonsDown = new bool[5];
        readonly Dictionary<int, int> misses = new Dictionary<int, int>();
        DispatcherTimer check;

        [StructLayout(LayoutKind.Sequential)]
        struct RAWINPUTDEVICE { public ushort UsagePage; public ushort Usage; public uint Flags; public IntPtr Target; }
        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
        [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr input, uint command, IntPtr data, ref uint size, uint headerSize);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);

        public static int HeaderSize { get { return 8 + 2 * IntPtr.Size; } }

        public bool Start(out string error)
        {
            error = null;
            try
            {
                src = new HwndSource(new HwndSourceParameters("Sovereign input overlay") { ParentWindow = new IntPtr(-3), WindowStyle = 0, Width = 0, Height = 0 });
                src.AddHook(WndProc);
                buf = Marshal.AllocHGlobal(bytes.Length);
                var devs = new[]
                {
                    new RAWINPUTDEVICE { UsagePage = 1, Usage = 6, Flags = 0x100, Target = src.Handle },   // keyboard, even while a game is in front
                    new RAWINPUTDEVICE { UsagePage = 1, Usage = 2, Flags = 0x100, Target = src.Handle }    // mouse
                };
                if (!RegisterRawInputDevices(devs, 2, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE))))
                {
                    error = "Windows didn't let Sovereign see key presses (error " + Marshal.GetLastWin32Error() + ")";
                    Dispose();
                    return false;
                }
                check = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                check.Tick += (s, e) => CheckHeld();
                check.Start();
                return true;
            }
            catch (Exception ex) { error = ex.Message; Dispose(); return false; }
        }

        IntPtr WndProc(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg != 0x00FF || buf == IntPtr.Zero) return IntPtr.Zero;   // WM_INPUT
            uint size = 0, hdr = (uint)HeaderSize;
            GetRawInputData(l, 0x10000003, IntPtr.Zero, ref size, hdr);
            if (size == 0 || size > bytes.Length) return IntPtr.Zero;
            if (GetRawInputData(l, 0x10000003, buf, ref size, hdr) != size) return IntPtr.Zero;
            Marshal.Copy(buf, bytes, 0, (int)size);
            try { Feed(bytes); } catch (Exception ex) { Log.Write("Input overlay: " + ex.Message); }
            return IntPtr.Zero;   // DefWindowProc still runs, as Windows asks for WM_INPUT
        }

        /// <summary>One raw input record (RAWINPUT, as GetRawInputData gives it). Public for the self-test.</summary>
        public void Feed(byte[] d)
        {
            int h = HeaderSize;
            int type = BitConverter.ToInt32(d, 0);
            if (type == 1 && d.Length >= h + 8)
            {
                int make = BitConverter.ToUInt16(d, h), flags = BitConverter.ToUInt16(d, h + 2), vk = BitConverter.ToUInt16(d, h + 6);
                bool up = (flags & 1) != 0, e0 = (flags & 2) != 0;
                if (vk == 0 || vk >= 0xFF) return;
                if (e0 && (make == 0x2A || make == 0x36)) return;   // the "fake shift" some keys send around arrows, Home and End
                int id = (vk << 16) | make | (e0 ? 0x100 : 0);
                if (!up) { if (keysDown.Add(id)) { if (Key != null) Key(vk, true); if (Scan != null) Scan(make, e0, true); } }   // held keys repeat: only the first counts
                else if (keysDown.Remove(id)) { misses.Remove(id); if (Key != null) Key(vk, false); if (Scan != null) Scan(make, e0, false); }
            }
            else if (type == 0 && d.Length >= h + 8)
            {
                int bf = BitConverter.ToUInt16(d, h + 4);
                short data = BitConverter.ToInt16(d, h + 6);
                for (int i = 0; i < 5; i++)
                {
                    if ((bf & (1 << (2 * i))) != 0) SetButton(i, true);
                    if ((bf & (2 << (2 * i))) != 0) SetButton(i, false);
                }
                if ((bf & 0x0400) != 0 && data != 0 && Wheel != null) Wheel(data);
                if (Move != null && d.Length >= h + 20 && (BitConverter.ToUInt16(d, h) & 1) == 0)   // a mouse says how far it went; tablets and remote desktops say where it is
                {
                    int dx = BitConverter.ToInt32(d, h + 12), dy = BitConverter.ToInt32(d, h + 16);
                    if (dx != 0 || dy != 0) Move(dx, dy);
                }
            }
        }

        void SetButton(int i, bool down)
        {
            if (buttonsDown[i] == down) return;
            buttonsDown[i] = down;
            if (!down) misses.Remove(-1 - i);
            if (Button != null) Button(i, down);
        }

        /// <summary>A release can go missing (a UAC prompt, Ctrl+Alt+Del): anything Windows says isn't held any more,
        /// twice in a row, is let go.</summary>
        void CheckHeld()
        {
            foreach (int id in keysDown.ToList())
            {
                if ((GetAsyncKeyState(id >> 16) & 0x8000) != 0) { misses.Remove(id); continue; }
                int n; misses.TryGetValue(id, out n);
                if (++n < 2) { misses[id] = n; continue; }
                keysDown.Remove(id); misses.Remove(id);
                if (Key != null) Key(id >> 16, false);
                if (Scan != null) Scan(id & 0xFF, (id & 0x100) != 0, false);
            }
            bool swapped = GetSystemMetrics(23) != 0;
            int[] vks = { swapped ? 2 : 1, swapped ? 1 : 2, 4, 5, 6 };
            for (int i = 0; i < 5; i++)
            {
                if (!buttonsDown[i]) continue;
                if ((GetAsyncKeyState(vks[i]) & 0x8000) != 0) { misses.Remove(-1 - i); continue; }
                int n; misses.TryGetValue(-1 - i, out n);
                if (++n < 2) { misses[-1 - i] = n; continue; }
                SetButton(i, false);
            }
        }

        public void Dispose()
        {
            if (check != null) { check.Stop(); check = null; }
            if (src != null)
            {
                try
                {
                    var devs = new[]
                    {
                        new RAWINPUTDEVICE { UsagePage = 1, Usage = 6, Flags = 0x1, Target = IntPtr.Zero },
                        new RAWINPUTDEVICE { UsagePage = 1, Usage = 2, Flags = 0x1, Target = IntPtr.Zero }
                    };
                    RegisterRawInputDevices(devs, 2, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE)));
                }
                catch { }
                try { src.RemoveHook(WndProc); src.Dispose(); } catch { }
                src = null;
            }
            if (buf != IntPtr.Zero) { Marshal.FreeHGlobal(buf); buf = IntPtr.Zero; }
        }
    }

    /// <summary>Hands what RawInput hears to every keys-and-mouse overlay that's showing (the combined one and the
    /// separate pieces), so one listener serves them all.</summary>
    class InputHub
    {
        public List<IInputView> Views = new List<IInputView>();
        public void Key(int vk, bool down) { foreach (var v in Views) v.Press(vk, down); }
        public void Button(int i, bool down) { foreach (var v in Views) v.Button(i, down); }
        public void Wheel(int delta) { foreach (var v in Views) v.Wheel(delta); }
        public void Move(int dx, int dy) { foreach (var v in Views) v.Move(dx, dy); }
    }

    /// <summary>The keys and the mouse. A key or button lights up in your colour while it's held and fades quickly
    /// after you let go. Every press stays lit for at least a few frames, so even a very fast tap makes it into a
    /// 120 fps clip. Otherwise it shows exactly what you press, when you press it.</summary>
    class InputVisual : Grid, IInputView
    {
        public const double U = 34, Gap = 4, P = U + Gap;
        public const double MinLitMs = 35, FadeMs = 110;

        internal class Lamp
        {
            public UIElement Lit;
            public int Held;
            public DateTime Since;
            public double Ms = -1;             // how long it takes to light up and to go out again; below 0: at once, then a slower fade
            public ScaleTransform Grow;        // the key grows this much while it's held
            public double ToX = 1, ToY = 1;
            public double Level { get { return Held > 0 ? 1 : Lit.Opacity; } }
        }

        internal static readonly KeySpline Quick = new KeySpline(0.4, 0, 0.2, 1);

        static AnimationTimeline To(double value, double ms, TimeSpan wait)
        {
            var a = new DoubleAnimationUsingKeyFrames { BeginTime = wait };
            a.KeyFrames.Add(new SplineDoubleKeyFrame(value, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms)), Quick));
            return a;
        }

        static void Turn(Lamp l, bool on, TimeSpan wait)
        {
            l.Lit.BeginAnimation(OpacityProperty, To(on ? 1 : 0, l.Ms, wait));
            if (l.Grow == null) return;
            l.Grow.BeginAnimation(ScaleTransform.ScaleXProperty, To(on ? l.ToX : 1, l.Ms, wait));
            l.Grow.BeginAnimation(ScaleTransform.ScaleYProperty, To(on ? l.ToY : 1, l.Ms, wait));
        }

        // a row: "@offset" first if it's indented, then label:virtual-key(hex):width-in-keys
        static readonly string[][] Rows =
        {
            new[] { "@1", "1:31", "2:32", "3:33", "4:34" },
            new[] { "TAB:09:1.5", "Q:51", "W:57", "E:45", "R:52" },
            new[] { "SHIFT:10:1.75", "A:41", "S:53", "D:44", "F:46" },
            new[] { "CTRL:11:1.5", "ALT:12:1.5", "SPACE:20:2.75" },
        };
        const double RowsWide = 5.75;
        static readonly string[][] WasdRows =
        {
            new[] { "@1", "W:57" },
            new[] { "A:41", "S:53", "D:44" },
            new[] { "SPACE:20:3" },
        };
        const double WasdWide = 3;

        // the button areas, traced on a mouse seen from above, as parts of the whole picture (left, right, wheel)
        public static readonly double[][] Areas =
        {
            new[] { 0.488807, 0.193978, 0.437927, 0.194938, 0.395687, 0.204538, 0.367847, 0.221818, 0.352487, 0.252538, 0.359207, 0.445498, 0.488807, 0.445498, 0.488807, 0.354298, 0.464807, 0.354298, 0.464807, 0.258298, 0.488807, 0.258298 },
            new[] { 0.493193, 0.193978, 0.544073, 0.194938, 0.586313, 0.204538, 0.614153, 0.221818, 0.629513, 0.252538, 0.622793, 0.445498, 0.493193, 0.445498, 0.493193, 0.354298, 0.517193, 0.354298, 0.517193, 0.258298, 0.493193, 0.258298 },
            new[] { 0.468, 0.258, 0.515, 0.258, 0.515, 0.354, 0.468, 0.354 },
        };

        readonly Dictionary<int, Lamp> keys = new Dictionary<int, Lamp>();
        readonly Lamp[] buttons = new Lamp[5];
        WheelArt wheel;
        readonly Color accent;
        public TimeSpan LastFadeDelay;   // for the self-test

        public InputVisual(bool showKeys, bool showMouse, Color accent, BitmapSource mousePicture)
            : this(showKeys || !showMouse ? "full" : null, showMouse || !showKeys, accent, mousePicture) { }

        /// <summary>keys: "full" (the keys around WASD), "wasd" (just W, A, S, D and space) or null (no keys).</summary>
        public InputVisual(string keys, bool showMouse, Color accent, BitmapSource mousePicture)
        {
            this.accent = accent;
            if (keys == null && !showMouse) keys = "full";
            var rows = keys == "wasd" ? WasdRows : Rows;
            double kh = rows.Length * P - Gap, kw = (keys == "wasd" ? WasdWide : RowsWide) * P - Gap;
            double mh = 4 * P - Gap;   // the mouse is as tall as the full keys
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            if (keys != null) panel.Children.Add(Keyboard(rows, kw, kh));
            if (showMouse)
            {
                var m = Mouse(mh, mousePicture);
                if (keys != null) m.Margin = new Thickness(16, 0, 0, 0);
                panel.Children.Add(m);
            }
            panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Width = Math.Ceiling(panel.DesiredSize.Width);
            Height = Math.Max(keys != null ? kh : 0, showMouse ? mh : 0);
            Children.Add(panel);
        }

        Brush Ink { get { return new SolidColorBrush(ColorPick.Luminance(accent) > 0.45 ? Color.FromRgb(0x06, 0x12, 0x1F) : Colors.White); } }

        FrameworkElement Keyboard(string[][] rows, double kw, double kh)
        {
            var c = new Canvas { Width = kw, Height = kh };
            for (int r = 0; r < rows.Length; r++)
            {
                double x = 0;
                foreach (string item in rows[r])
                {
                    if (item.StartsWith("@")) { x = double.Parse(item.Substring(1), CultureInfo.InvariantCulture) * P; continue; }
                    var f = item.Split(':');
                    double w = f.Length > 2 ? double.Parse(f[2], CultureInfo.InvariantCulture) : 1;
                    int vk = int.Parse(f[1], NumberStyles.HexNumber);
                    var key = KeyCap(f[0], w * P - Gap, vk);
                    Canvas.SetLeft(key, x);
                    Canvas.SetTop(key, r * P);
                    c.Children.Add(key);
                    x += w * P;
                }
            }
            return c;
        }

        FrameworkElement KeyCap(string label, double width, int vk)
        {
            bool word = label.Length > 1;
            var g = new Grid { Width = width, Height = U };
            g.Children.Add(new Border
            {
                Background = UI.Hex("#D90E1219"), BorderBrush = UI.Hex("#38FFFFFF"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
                Child = Caption(label, word, Brushes.White)
            });
            var lit = new Border
            {
                Background = new SolidColorBrush(accent), CornerRadius = new CornerRadius(7), Opacity = 0,
                BorderBrush = new SolidColorBrush(Color.FromArgb(0xC0, 255, 255, 255)), BorderThickness = new Thickness(1),
                Child = Caption(label, word, Ink)
            };
            g.Children.Add(lit);
            keys[vk] = new Lamp { Lit = lit };
            return g;
        }

        static TextBlock Caption(string label, bool word, Brush fg)
        {
            return new TextBlock
            {
                Text = label, Foreground = fg, FontFamily = UI.F("UiFont"), FontWeight = FontWeights.SemiBold, FontSize = word ? 10.5 : 14,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
        }

        /// <summary>The mouse: Sovereign's own drawing, or your picture with the same button areas on it.</summary>
        FrameworkElement Mouse(double height, BitmapSource picture)
        {
            double vw = 1000, vh = 1000;
            Rect crop = new Rect(300, 170, 380, 710);
            var art = new Canvas();
            if (picture != null)
            {
                vh = 1000.0 * picture.PixelHeight / Math.Max(1, picture.PixelWidth);
                var img = new Image { Source = picture, Width = vw, Height = vh, Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                art.Children.Add(img);
                Rect b = AlphaBounds(picture);
                crop = new Rect(b.X * vw, b.Y * vh, b.Width * vw, b.Height * vh);
            }
            else
            {
                art.Children.Add(Side(380));
                art.Children.Add(Side(452));
                var body = new PathShape
                {
                    Data = Geometry.Parse("M 490.5,188 C 585,188 640,215 643,300 L 652,560 C 665,700 640,860 490.5,862 C 341,860 316,700 329,560 L 338,300 C 341,215 396,188 490.5,188 Z"),
                    Fill = new LinearGradientBrush(Color.FromRgb(0x36, 0x36, 0x3A), Color.FromRgb(0x16, 0x16, 0x18), 90),
                    Stroke = UI.Hex("#50FFFFFF"), StrokeThickness = 4
                };
                art.Children.Add(body);
                art.Children.Add(new PathShape { Data = Geometry.Parse("M 490.5,192 L 490.5,262 M 490.5,350 L 490.5,445 M 333,445.5 L 648,445.5"), Stroke = UI.Hex("#60FFFFFF"), StrokeThickness = 4 });
                var its = new RectShape { Width = 47, Height = 88, RadiusX = 20, RadiusY = 20, Fill = UI.Hex("#0C0C0E"), Stroke = UI.Hex("#60FFFFFF"), StrokeThickness = 3 };
                Canvas.SetLeft(its, 468); Canvas.SetTop(its, 262);
                art.Children.Add(its);
            }
            double fill = picture != null ? 0.6 : 0.9;
            for (int i = 0; i < 3; i++)
            {
                var poly = new Polygon { Fill = new SolidColorBrush(Color.FromArgb((byte)(255 * fill), accent.R, accent.G, accent.B)), Stroke = new SolidColorBrush(accent), StrokeThickness = 4, StrokeLineJoin = PenLineJoin.Round, Opacity = 0 };
                for (int k = 0; k + 1 < Areas[i].Length; k += 2) poly.Points.Add(new Point(Areas[i][k] * vw, Areas[i][k + 1] * vh));
                art.Children.Add(poly);
                buttons[i] = new Lamp { Lit = poly };
            }
            if (picture == null)
            {
                buttons[4] = new Lamp { Lit = SideLit(art, 380) };   // forward: the side button nearer the front
                buttons[3] = new Lamp { Lit = SideLit(art, 452) };   // back
            }
            wheel = MouseView.Rolling(art, new Rect(Areas[2][0] * vw, Areas[2][1] * vh, (Areas[2][2] - Areas[2][0]) * vw, (Areas[2][5] - Areas[2][1]) * vh), accent);

            Canvas.SetLeft(art, -crop.X);
            Canvas.SetTop(art, -crop.Y);
            var window = new Canvas { Width = crop.Width, Height = crop.Height, ClipToBounds = true };
            window.Children.Add(art);
            return new Viewbox { Height = height, Width = height * crop.Width / crop.Height, Stretch = Stretch.Uniform, Child = window };
        }

        static UIElement Side(double top)
        {
            var r = new RectShape { Width = 26, Height = 62, RadiusX = 9, RadiusY = 9, Fill = UI.Hex("#2A303A"), Stroke = UI.Hex("#60FFFFFF"), StrokeThickness = 3 };
            Canvas.SetLeft(r, 314); Canvas.SetTop(r, top);
            return r;
        }

        UIElement SideLit(Canvas art, double top)
        {
            var r = new RectShape { Width = 26, Height = 62, RadiusX = 9, RadiusY = 9, Fill = new SolidColorBrush(accent), Opacity = 0 };
            Canvas.SetLeft(r, 314); Canvas.SetTop(r, top);
            art.Children.Add(r);
            return r;
        }


        /// <summary>The part of a picture that isn't see-through, as parts of the whole (0..1), with a little room around it.</summary>
        public static Rect AlphaBounds(BitmapSource b)
        {
            try
            {
                var c = new FormatConvertedBitmap(b, PixelFormats.Pbgra32, null, 0);
                int w = c.PixelWidth, h = c.PixelHeight;
                var px = new byte[w * h * 4];
                c.CopyPixels(px, w * 4, 0);
                int x0 = w, y0 = h, x1 = -1, y1 = -1;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        if (px[(y * w + x) * 4 + 3] > 16)
                        {
                            if (x < x0) x0 = x; if (x > x1) x1 = x;
                            if (y < y0) y0 = y; if (y > y1) y1 = y;
                        }
                if (x1 < 0) return new Rect(0, 0, 1, 1);
                double m = 0.02;
                double l = Math.Max(0, (double)x0 / w - m), t = Math.Max(0, (double)y0 / h - m);
                double r = Math.Min(1, (double)(x1 + 1) / w + m), btm = Math.Min(1, (double)(y1 + 1) / h + m);
                return new Rect(l, t, r - l, btm - t);
            }
            catch { return new Rect(0, 0, 1, 1); }
        }

        internal static int Same(int vk)
        {
            if (vk == 0xA0 || vk == 0xA1) return 0x10;   // left/right shift, ctrl and alt all light the one key
            if (vk == 0xA2 || vk == 0xA3) return 0x11;
            if (vk == 0xA4 || vk == 0xA5) return 0x12;
            return vk;
        }

        /// <summary>A key went down or up. False if it isn't one of the keys shown.</summary>
        public bool Key(int vk, bool down)
        {
            Lamp l;
            if (!keys.TryGetValue(Same(vk), out l)) return false;
            Set(l, down);
            return true;
        }

        public void Button(int i, bool down) { if (i >= 0 && i < buttons.Length && buttons[i] != null) Set(buttons[i], down); }

        public void Wheel(int delta)
        {
            if (wheel != null) KeysView.Roll(new[] { wheel }, delta > 0);
        }

        public void Press(int vk, bool down) { Key(vk, down); }
        public void Move(int dx, int dy) { }

        void Set(Lamp l, bool down) { TimeSpan wait = Light(l, down); if (wait >= TimeSpan.Zero) LastFadeDelay = wait; }

        /// <summary>Lights a key or lets it fade. Gives how long it stays lit before it fades, or less than nothing if it isn't fading.</summary>
        internal static TimeSpan Light(Lamp l, bool down)
        {
            if (down)
            {
                if (l.Held++ > 0) return TimeSpan.FromTicks(-1);
                l.Since = DateTime.UtcNow;
                if (l.Ms > 0 && l.Lit is FrameworkElement && ((FrameworkElement)l.Lit).IsLoaded) { Turn(l, true, TimeSpan.Zero); return TimeSpan.FromTicks(-1); }
                if (l.Grow != null) { l.Grow.ScaleX = l.ToX; l.Grow.ScaleY = l.ToY; }
                l.Lit.BeginAnimation(OpacityProperty, null);
                l.Lit.Opacity = 1;
                return TimeSpan.FromTicks(-1);
            }
            if (l.Held == 0 || --l.Held > 0) return TimeSpan.FromTicks(-1);
            double shown = (DateTime.UtcNow - l.Since).TotalMilliseconds;
            var wait = TimeSpan.FromMilliseconds(Math.Max(0, MinLitMs - shown));
            if (l.Ms >= 0) { Turn(l, false, wait); return wait; }
            l.Lit.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(FadeMs)) { BeginTime = wait });
            return wait;
        }

        /// <summary>How lit a key is right now, 0..1 (for the self-test).</summary>
        public double KeyLevel(int vk) { Lamp l; return keys.TryGetValue(Same(vk), out l) ? l.Lit.Opacity : -1; }
        public double ButtonLevel(int i) { return i >= 0 && i < buttons.Length && buttons[i] != null ? buttons[i].Lit.Opacity : -1; }
        public int KeyCount { get { return keys.Count; } }
    }

    // ---------------------------------------------------------------- image covers

    class Cover
    {
        public string File;   // its name in CoverFiles.Folder
        public OverlayPlace Place;
        public int Opacity = 100;
        public bool On = true;
    }

    /// <summary>Pictures and GIFs you put on your screen. Sovereign keeps its own copy of each, so moving or deleting the
    /// original changes nothing.</summary>
    static class CoverFiles
    {
        static string folder;
        public static string Folder { get { return folder ?? Path.Combine(Paths.Roaming, "covers"); } set { folder = value; } }
        public static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp" };

        public static List<Cover> Parse(string s)
        {
            var list = new List<Cover>();
            foreach (string item in (s ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int at = item.IndexOf('@');
                string file = (at < 0 ? item : item.Substring(0, at)).Trim();
                if (file.Length == 0 || list.Any(c => c.File == file)) continue;
                var c2 = new Cover { File = file, Place = new OverlayPlace(0.4, 0.06, 0.2) };
                if (at >= 0)
                {
                    var f = item.Substring(at + 1).Split(',');
                    c2.Place = OverlayPlace.Parse(string.Join(",", f.Take(3)), c2.Place);
                    int op;
                    if (f.Length > 3 && int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out op)) c2.Opacity = Math.Max(10, Math.Min(100, op));
                    if (f.Length > 4) c2.On = f[4].Trim() != "0";
                }
                list.Add(c2);
            }
            return list;
        }

        public static string Format(IEnumerable<Cover> list)
        {
            return string.Join(";", list.Select(c => c.File + "@" + c.Place + "," + c.Opacity.ToString(CultureInfo.InvariantCulture) + "," + (c.On ? "1" : "0")));
        }

        public static string PathOf(string file) { return Path.Combine(Folder, file); }

        /// <summary>Copies a picture in and gives back the name of Sovereign's copy, or null with a reason.</summary>
        public static string Add(string source, out string error)
        {
            error = null;
            string ext = (Path.GetExtension(source) ?? "").ToLowerInvariant();
            if (!Extensions.Contains(ext)) { error = "Sovereign can use PNG, JPG, GIF and WebP pictures."; return null; }
            string safe = new string(Path.GetFileNameWithoutExtension(source).Select(ch => ch < 128 && char.IsLetterOrDigit(ch) || ch == '-' ? ch : '_').ToArray()).Trim('_');
            if (safe.Length == 0) safe = "Picture";
            if (safe.Length > 40) safe = safe.Substring(0, 40);
            try
            {
                Directory.CreateDirectory(Folder);
                long size = new FileInfo(source).Length;
                if (size > 200L * 1024 * 1024) { error = "That file is over 200 MB."; return null; }
                string dst = Path.Combine(Folder, safe + ext);
                for (int i = 2; File.Exists(dst); i++)
                {
                    if (new FileInfo(dst).Length == size && File.ReadAllBytes(dst).SequenceEqual(File.ReadAllBytes(source))) return Path.GetFileName(dst);
                    dst = Path.Combine(Folder, safe + "_" + i + ext);
                }
                File.Copy(source, dst);
                string why;
                var frames = CoverFrames.Load(dst, out why);
                if (frames == null)
                {
                    try { File.Delete(dst); } catch { }
                    error = "That picture can't be opened: " + why;
                    return null;
                }
                Log.Write("Cover added: " + Path.GetFileName(dst) + " (" + frames.Frames.Length + " frame" + (frames.Frames.Length == 1 ? "" : "s") + ")");
                return Path.GetFileName(dst);
            }
            catch (Exception ex) { error = "Couldn't add it: " + ex.Message; return null; }
        }

        public static void Remove(string file)
        {
            try { File.Delete(PathOf(file)); Log.Write("Cover removed: " + file); } catch (Exception ex) { Log.Write("Cover remove: " + ex.Message); }
        }
    }

    /// <summary>A picture's frames: one for a still picture, many for a GIF (decoded by ffmpeg at a steady rate).</summary>
    class CoverFrames
    {
        public BitmapSource[] Frames;
        public double Fps;
        public int Width, Height;
        const long Budget = 160L * 1024 * 1024;   // memory one animated cover may use

        public static CoverFrames Load(string path, out string error)
        {
            error = null;
            string ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            try
            {
                if (ext != ".gif" && ext != ".webp")
                {
                    int pw;
                    try { pw = BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0].PixelWidth; }
                    catch { error = "Windows can't read it as a picture"; return null; }
                    var img = UI.LoadImage(path, Math.Min(pw, 1600)) as BitmapSource;
                    if (img == null) { error = "it isn't a picture Windows can read"; return null; }
                    return new CoverFrames { Frames = new[] { img }, Fps = 0, Width = img.PixelWidth, Height = img.PixelHeight };
                }
                return Animated(path, out error);
            }
            catch (Exception ex) { error = ex.Message; return null; }
        }

        static CoverFrames Animated(string path, out string error)
        {
            error = null;
            string probe = Tools.Output(Paths.FFprobe, "-v error -select_streams v:0 -show_entries stream=width,height:format=duration -of default=nw=1 \"" + path + "\"", 20000);
            int w = 0, h = 0;
            double dur = 0;
            foreach (string line in probe.Split('\n'))
            {
                var kv = line.Trim().Split('=');
                if (kv.Length != 2) continue;
                if (kv[0] == "width") int.TryParse(kv[1], out w);
                else if (kv[0] == "height") int.TryParse(kv[1], out h);
                else if (kv[0] == "duration") double.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out dur);
            }
            if (w <= 0 || h <= 0) { error = "ffmpeg can't read it"; return null; }
            if (dur <= 0 || dur > 60) dur = Math.Min(60, dur <= 0 ? 10 : dur);
            double scale = Math.Min(1, 720.0 / Math.Max(w, h));
            double fps = 25;
            Func<double> bytes = () => Math.Round(w * scale) * Math.Round(h * scale) * 4 * dur * fps;
            if (bytes() > Budget) fps = Math.Max(10, fps * Budget / bytes());
            if (bytes() > Budget) scale *= Math.Sqrt(Budget / bytes());
            int ow = Math.Max(2, (int)Math.Round(w * scale)), oh = Math.Max(2, (int)Math.Round(h * scale));
            int frameBytes = ow * oh * 4, maxFrames = (int)Math.Max(1, Budget / frameBytes);
            var frames = new List<BitmapSource>();
            var psi = new ProcessStartInfo(Paths.FFmpeg, string.Format(CultureInfo.InvariantCulture,
                "-hide_banner -loglevel error -i \"{0}\" -t 60 -an -vf \"fps={1:0.###},scale={2}:{3}:flags=lanczos,format=bgra\" -f rawvideo -", path, fps, ow, oh))
            { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            var err = new StringBuilder();
            using (var p = Process.Start(psi))
            {
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (err) if (err.Length < 2000) err.AppendLine(e.Data); };
                p.BeginErrorReadLine();
                var st = p.StandardOutput.BaseStream;
                while (frames.Count < maxFrames)
                {
                    var buf = new byte[frameBytes];
                    int got = 0;
                    while (got < frameBytes) { int n = st.Read(buf, got, frameBytes - got); if (n <= 0) break; got += n; }
                    if (got < frameBytes) break;
                    var bs = BitmapSource.Create(ow, oh, 96, 96, PixelFormats.Bgra32, null, buf, ow * 4);
                    bs.Freeze();
                    frames.Add(bs);
                }
                try { if (!p.HasExited) p.Kill(); } catch { }
                p.WaitForExit(5000);
            }
            if (frames.Count == 0) { error = "ffmpeg found no pictures in it" + (err.Length > 0 ? " (" + err.ToString().Trim().Split('\n')[0] + ")" : ""); return null; }
            return new CoverFrames { Frames = frames.ToArray(), Fps = frames.Count > 1 ? fps : 0, Width = ow, Height = oh };
        }
    }

    /// <summary>A cover on screen: a still picture, or a GIF playing on a loop.</summary>
    class CoverView : Grid
    {
        readonly Image img = new Image { Stretch = Stretch.Fill };
        readonly CoverFrames frames;
        readonly DispatcherTimer timer;
        readonly Stopwatch clock = new Stopwatch();
        int shown = -1;

        public CoverView(CoverFrames f, int opacity)
        {
            frames = f;
            Width = f.Width; Height = f.Height;
            Opacity = Math.Max(0.1, Math.Min(1, opacity / 100.0));
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            img.Source = f.Frames[0];
            Children.Add(img);
            if (f.Frames.Length > 1 && f.Fps > 0)
            {
                timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(Math.Max(15, 1000 / f.Fps)) };
                timer.Tick += (s, e) => Next();
                Loaded += (s, e) => { clock.Restart(); timer.Start(); };
                Unloaded += (s, e) => { timer.Stop(); clock.Stop(); };
            }
        }

        void Next()
        {
            int i = (int)(clock.Elapsed.TotalSeconds * frames.Fps) % frames.Frames.Length;
            if (i == shown) return;
            shown = i;
            img.Source = frames.Frames[i];
        }
    }

    // ---------------------------------------------------------------- hand cam

    static class Cameras
    {
        /// <summary>The cameras Windows has (DirectShow names, as ffmpeg sees them).</summary>
        public static List<string> List()
        {
            string err;
            Engine.Run(Paths.FFmpeg, "-hide_banner -list_devices true -f dshow -i dummy", 15000, out err);
            var list = new List<string>();
            foreach (Match m in Regex.Matches(err ?? "", "\"([^\"]+)\"\\s*\\(video\\)"))
                if (!list.Contains(m.Groups[1].Value)) list.Add(m.Groups[1].Value);
            return list;
        }

        public static string Input(string device) { return "-f dshow -rtbufsize 64M -i video=\"" + device.Replace("\"", "") + "\""; }
    }

    /// <summary>Frames from a camera (or any ffmpeg input), read by a small ffmpeg and shown in a bitmap.</summary>
    sealed class CamFeed : IDisposable
    {
        public const int W = 640, H = 360;
        public readonly WriteableBitmap Bitmap = new WriteableBitmap(W, H, 96, 96, PixelFormats.Bgr32, null);
        public event Action<string> Stopped;   // on the UI thread; null when it was stopped on purpose
        public int Frames;
        public string Device;

        readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        readonly object gate = new object();
        Process p;
        byte[] back = new byte[W * H * 4], ready = new byte[W * H * 4], front = new byte[W * H * 4];
        bool fresh;
        int queued;
        volatile bool stopping;

        public bool Start(string inputArgs, out string error)
        {
            error = null;
            if (Paths.FFmpeg == null) { error = "ffmpeg.exe is missing"; return false; }
            try
            {
                var psi = new ProcessStartInfo(Paths.FFmpeg, "-hide_banner -loglevel error " + inputArgs + string.Format(CultureInfo.InvariantCulture,
                    " -an -vf \"scale={0}:{1}:force_original_aspect_ratio=increase,crop={0}:{1},format=bgr0\" -r 30 -f rawvideo -", W, H))
                { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
                p = Process.Start(psi);
                var err = new StringBuilder();
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (err) if (err.Length < 4000) err.AppendLine(e.Data); };
                p.BeginErrorReadLine();
                var t = new Thread(() => Read(err)) { IsBackground = true, Name = "Hand cam" };
                t.Start();
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        void Read(StringBuilder err)
        {
            try
            {
                var st = p.StandardOutput.BaseStream;
                int size = W * H * 4;
                while (!stopping)
                {
                    int got = 0;
                    while (got < size) { int n = st.Read(back, got, size - got); if (n <= 0) break; got += n; }
                    if (got < size) break;
                    lock (gate) { var x = ready; ready = back; back = x; fresh = true; }
                    if (Interlocked.Exchange(ref queued, 1) == 0) ui.BeginInvoke(DispatcherPriority.Render, new Action(Show));
                }
            }
            catch (Exception ex) { if (!stopping) lock (err) err.AppendLine(ex.Message); }
            string why = null;
            if (!stopping)
            {
                try { p.WaitForExit(2000); } catch { }
                string text;
                lock (err) text = err.ToString();
                why = Explain(text);
                Log.Write("Hand cam stopped: " + text.Trim().Replace("\r", "").Replace("\n", " | "));
            }
            ui.BeginInvoke(new Action(() => { var s = Stopped; if (s != null) s(why); }));
        }

        void Show()
        {
            Interlocked.Exchange(ref queued, 0);
            lock (gate)
            {
                if (!fresh) return;
                var x = front; front = ready; ready = x; fresh = false;
            }
            Bitmap.WritePixels(new Int32Rect(0, 0, W, H), front, W * 4, 0);
            Frames++;
        }

        static string Explain(string err)
        {
            string e = err.ToLowerInvariant();
            if (e.Contains("could not run graph") || e.Contains("in use") || e.Contains("busy")) return "Your camera is busy: close other apps using it (Discord, Zoom, OBS) and try again.";
            if (e.Contains("could not find") || e.Contains("no such") || e.Contains("i/o error")) return "Sovereign can't find that camera. Plug it in, or pick another in the set-up.";
            string first = err.Trim().Split('\n')[0].Trim();
            return first.Length > 0 ? "The camera stopped: " + first : "The camera stopped.";
        }

        public void Dispose()
        {
            stopping = true;
            // wait for it to go, so the camera is free again right away
            try { if (p != null && !p.HasExited) { p.Kill(); p.WaitForExit(1500); } } catch { }
        }
    }

    /// <summary>The camera picture: a rounded rectangle or a circle, mirrored if you like, with a ring in your colour.</summary>
    class CamView : Grid
    {
        public CamView(ImageSource frames, string shape, bool mirror, Color accent)
        {
            bool circle = shape == "circle";
            Width = circle ? 360 : 640;
            Height = 360;
            var img = new Image { Source = frames, Stretch = Stretch.UniformToFill, RenderTransformOrigin = new Point(0.5, 0.5), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (mirror) img.RenderTransform = new ScaleTransform(-1, 1);
            var holder = new Grid
            {
                Width = Width, Height = Height, Background = UI.Hex("#101318"),
                Clip = circle ? (Geometry)new EllipseGeometry(new Point(180, 180), 180, 180) : new RectangleGeometry(new Rect(0, 0, 640, 360), 30, 30)
            };
            holder.Children.Add(img);
            Children.Add(holder);
            var ring = circle ? (Shape)new Ellipse() : new RectShape { RadiusX = 28, RadiusY = 28 };
            ring.Stroke = new SolidColorBrush(accent);
            ring.StrokeThickness = 6;
            ring.Margin = new Thickness(3);
            Children.Add(ring);
        }
    }

    // ---------------------------------------------------------------- all of them

    /// <summary>Keeps the overlay windows in step with your settings.</summary>
    class Overlays
    {
        readonly Core core;
        public bool Live = true;   // false in the snapshot and self-test: nothing goes on your screen
        public event Action StateChanged;
        public string CamProblem = "";

        OverlayWindow inputWin;
        InputVisual input;
        RawInput raw;
        readonly InputHub hub = new InputHub();
        string inputSig = "";
        readonly Dictionary<string, OverlayWindow> pieceWins = new Dictionary<string, OverlayWindow>();
        readonly Dictionary<string, InputVisual> pieceViews = new Dictionary<string, InputVisual>();
        readonly Dictionary<string, string> pieceSigs = new Dictionary<string, string>();
        public string InputProblem = "";

        readonly Dictionary<string, OverlayWindow> coverWins = new Dictionary<string, OverlayWindow>();
        readonly Dictionary<string, CoverView> coverViews = new Dictionary<string, CoverView>();
        readonly HashSet<string> loading = new HashSet<string>();

        OverlayWindow camWin;
        CamFeed cam;
        string camSig = "";

        readonly Dictionary<string, OverlayWindow> musicWins = new Dictionary<string, OverlayWindow>();
        readonly Dictionary<string, MusicPanel> musicViews = new Dictionary<string, MusicPanel>();
        readonly System.Diagnostics.Stopwatch musicClock = System.Diagnostics.Stopwatch.StartNew();
        DispatcherTimer musicTimer;
        string musicSig = "";
        double musicAt;
        int musicBeat;

        OverlayWindow statsWin;
        StatsVisual statsView;
        StatsMonitor stats;
        DispatcherTimer statsTimer;
        string statsSig = "";

        readonly Dictionary<string, OverlayWindow> presetWins = new Dictionary<string, OverlayWindow>();
        readonly Dictionary<string, FrameworkElement> presetViews = new Dictionary<string, FrameworkElement>();
        readonly Dictionary<string, string> presetSigs = new Dictionary<string, string>();

        Window doneBar;
        public bool Editing { get; private set; }

        public static readonly OverlayPlace DefaultInput = new OverlayPlace(0.012, 0.70, 0.2);
        public static readonly OverlayPlace DefaultCam = new OverlayPlace(0.80, 0.68, 0.18);

        public Overlays(Core core) { this.core = core; }

        public CamFeed Camera { get { return cam; } }
        /// <summary>What your camera sees, once it's sending something.</summary>
        public ImageSource CamPicture { get { return cam != null && cam.Frames > 0 ? cam.Bitmap : null; } }
        public InputVisual Input { get { return input; } }
        public StatsMonitor Stats { get { return stats; } }
        public StatsVisual StatsView { get { return statsView; } }

        IEnumerable<OverlayWindow> Windows()
        {
            if (inputWin != null) yield return inputWin;
            foreach (var w in pieceWins.Values) yield return w;
            foreach (var w in coverWins.Values) yield return w;
            foreach (var w in presetWins.Values) yield return w;
            if (camWin != null) yield return camWin;
            if (statsWin != null) yield return statsWin;
            foreach (var w in musicWins.Values) yield return w;
        }

        public int Count { get { return Windows().Count(); } }

        /// <summary>The overlays on your screen now, bottom first (the live preview stacks its boxes the same way).</summary>
        public List<OverlayWindow> Shown
        {
            get
            {
                var list = new List<OverlayWindow>();
                var order = Order();
                for (int i = order.Count - 1; i >= 0; i--)
                {
                    var w = WindowOf(order[i]);
                    if (w != null && (TestWindows != null || w.IsVisible)) list.Add(w);
                }
                return list;
            }
        }

        public event Action Applied;   // a setting of one of them may have changed how it looks

        public void Apply()
        {
            ApplyAll();
            var a = Applied;
            if (a != null) a();
        }

        void ApplyAll()
        {
            LiveLook.Update(core.S);   // the previews show the colour set in Sources (or stop showing it)
            if (!Live) return;
            try
            {
                OverlayScreen.Update(core.S.Display);
                ApplyInput();
                ApplyPieces();
                ApplyPresets();
                ApplyRaw();
                ApplyCovers();
                ApplyCam();
                ApplyStats();
                ApplyMusic();
                Restack();
                if (stackTimer == null)
                {
                    // a game going fullscreen can end up above them: put them back on top, in your order, without taking focus
                    stackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                    stackTimer.Tick += (s, e) => Restack();
                    stackTimer.Start();
                }
                if (Editing && Count == 0) SetEditing(false);
                if (doneBar != null) PlaceDoneBar();
            }
            catch (Exception ex) { Log.Write("Overlays: " + ex); }
        }

        void Changed() { var c = StateChanged; if (c != null) c(); }

        // ---- keys and mouse
        void ApplyInput()
        {
            var S = core.S;
            if (!S.InputOverlay) { CloseInput(); return; }
            string sig = S.InputShow + "|" + S.MousePicture + "|" + core.AccentColor;
            if (inputWin != null && sig == inputSig) { inputWin.Place(); return; }
            CloseInput();
            input = new InputVisual(S.InputShow != "mouse", S.InputShow != "keys", core.AccentColor, LoadPicture(S.MousePicture));
            var v = input;
            inputWin = new OverlayWindow("Keys and mouse", v, v.Height / v.Width, () => OverlayPlace.Parse(core.S.InputPlace, DefaultInput), p => { core.S.InputPlace = p.ToString(); core.Changed(); });
            inputWin.Managed = true;
            inputWin.Show();
            if (Editing) inputWin.SetEditing(true);
            inputSig = sig;
        }

        void CloseInput()
        {
            if (inputWin != null) { inputWin.Close(); inputWin = null; }
            input = null;
            inputSig = "";
        }

        // ---- the separate pieces: the keys, WASD and the mouse, each in a place of its own
        public const string KeysId = "keys", WasdId = "wasd", MouseId = "mouse";
        static readonly string[] PieceIds = { KeysId, WasdId, MouseId };

        public static bool IsPiece(string id) { return id == KeysId || id == WasdId || id == MouseId; }

        bool PieceOn(string id)
        {
            var S = core.S;
            return id == KeysId ? S.KeyboardOverlay : id == WasdId ? S.WasdOverlay : id == MouseId && S.MouseOverlay;
        }

        void SetPiece(string id, bool on)
        {
            var S = core.S;
            if (id == KeysId) S.KeyboardOverlay = on; else if (id == WasdId) S.WasdOverlay = on; else if (id == MouseId) S.MouseOverlay = on;
        }

        string PiecePlace(string id) { var S = core.S; return id == KeysId ? S.KeyboardPlace : id == WasdId ? S.WasdPlace : S.MousePlace; }

        void SetPiecePlace(string id, string p)
        {
            var S = core.S;
            if (id == KeysId) S.KeyboardPlace = p; else if (id == WasdId) S.WasdPlace = p; else if (id == MouseId) S.MousePlace = p;
        }

        /// <summary>Where each piece starts: bottom left, at the size it has in Keys and mouse.</summary>
        public static OverlayPlace DefaultPiece(string id)
        {
            return id == KeysId ? new OverlayPlace(0.012, 0.70, 0.14) : id == WasdId ? new OverlayPlace(0.012, 0.78, 0.072) : new OverlayPlace(0.165, 0.70, 0.05);
        }

        void ApplyPieces()
        {
            var S = core.S;
            foreach (string id in PieceIds)
            {
                string pid = id;
                if (!PieceOn(pid)) { ClosePiece(pid); continue; }
                string sig = (pid == MouseId ? S.MousePicture : "") + "|" + core.AccentColor;
                OverlayWindow w;
                string had;
                if (pieceWins.TryGetValue(pid, out w) && pieceSigs.TryGetValue(pid, out had) && had == sig) { w.Place(); continue; }
                ClosePiece(pid);
                var v = new InputVisual(pid == KeysId ? "full" : pid == WasdId ? "wasd" : null, pid == MouseId, core.AccentColor, pid == MouseId ? LoadPicture(S.MousePicture) : null);
                w = new OverlayWindow(WindowName(pid), v, v.Height / v.Width, () => OverlayPlace.Parse(PiecePlace(pid), DefaultPiece(pid)), p => { SetPiecePlace(pid, p.ToString()); core.Changed(); });
                w.Managed = true;
                pieceWins[pid] = w;
                pieceViews[pid] = v;
                pieceSigs[pid] = sig;
                w.Show();
                if (Editing) w.SetEditing(true);
            }
        }

        void ClosePiece(string id)
        {
            OverlayWindow w;
            if (pieceWins.TryGetValue(id, out w)) w.Close();
            pieceWins.Remove(id);
            pieceViews.Remove(id);
            pieceSigs.Remove(id);
        }

        /// <summary>One listener for the keys and mouse, on while any of them is showing.</summary>
        void ApplyRaw()
        {
            var all = new List<IInputView>();
            if (input != null) all.Add(input);
            all.AddRange(pieceViews.Values);
            all.AddRange(presetViews.Values.OfType<IInputView>());
            if (closeUp != null) all.Add(closeUp);
            if (ear != null) all.Add(ear);
            hub.Views = all;
            if (all.Count == 0) { CloseRaw(); return; }
            // how the mouse moves is only looked at while something draws its path
            Action<int, int> move = all.OfType<KeysView>().Any(v => v.Pad != null) || closeUp != null && closeUp.Traces || ear != null ? hub.Move : (Action<int, int>)null;
            if (raw != null) { raw.Move = move; return; }
            raw = new RawInput { Key = hub.Key, Button = hub.Button, Wheel = hub.Wheel, Move = move };
            string err;
            if (raw.Start(out err)) { InputProblem = ""; return; }
            InputProblem = err ?? "";
            Log.Write("Input overlay: " + err);
            raw = null;   // Start cleaned up after itself; the next change tries again
        }

        IInputView ear;
        /// <summary>The mouse in Tweaks, while you're looking at it: the same listener tells it what the mouse does. Null: it isn't open.</summary>
        public IInputView Ear { get { return ear; } set { if (ear == value) return; ear = value; if (Live) ApplyRaw(); } }

        CloseUp closeUp;
        /// <summary>The close-up on the Overlays page, while you're looking at it: it lights up like the real ones. Null: it isn't open.</summary>
        public CloseUp CloseUp
        {
            get { return closeUp; }
            set
            {
                if (closeUp == value) { if (value != null && Live) ApplyRaw(); return; }   // it may show another one now, which follows the mouse
                if (closeUp != null) closeUp.LetGo();
                closeUp = value;
                if (Live) ApplyRaw();
            }
        }

        void CloseRaw()
        {
            if (raw != null) { raw.Dispose(); raw = null; }
        }

        public InputVisual PieceView(string id) { InputVisual v; return pieceViews.TryGetValue(id, out v) ? v : null; }

        // ---- ready-made ones (Presets.cs): each is on your list once, with a place, colour and words of its own
        public const string PresetPrefix = "preset:";
        public static bool IsPreset(string id) { return id != null && id.StartsWith(PresetPrefix); }
        public static Preset PresetOf(string id) { return IsPreset(id) ? Presets.Find(id.Substring(PresetPrefix.Length)) : null; }
        public List<PresetUse> Uses { get { return PresetUse.Parse(core.S.OverlayPresets); } }
        public PresetUse UseOf(string id) { return IsPreset(id) ? Uses.FirstOrDefault(u => PresetPrefix + u.Id == id) : null; }
        public FrameworkElement PresetView(string id) { FrameworkElement v; return IsPreset(id) && presetViews.TryGetValue(id.Substring(PresetPrefix.Length), out v) ? v : null; }

        void ApplyPresets()
        {
            var want = Uses.Where(u => u.On).ToList();
            foreach (string id in presetWins.Keys.ToList()) if (!want.Any(u => u.Id == id)) ClosePreset(id);
            foreach (var u in want)
            {
                var p = Presets.Find(u.Id);
                string pid = u.Id, sid = PresetPrefix + u.Id;
                // what you change about it or your own colour redraws it; where it is and how see-through don't
                var photo = p.Photo ?? Presets.PhotoOf(u.Mouse);
                string sig = u.Colour + "|" + u.Base + "|" + u.Text + "|" + u.Mouse + "|" + (u.Keys == null ? "" : string.Join(".", u.Keys)) + "|" + (p.Colour == null && u.Colour.Length == 0 ? core.AccentColor.ToString() : "") + "|" + (photo != null ? photo.Mark : "");
                OverlayWindow w;
                string had;
                if (presetWins.TryGetValue(pid, out w) && presetSigs.TryGetValue(pid, out had) && had == sig) { presetViews[pid].Opacity = u.Opacity / 100.0; w.Place(); continue; }
                var old = w;   // it stays till the new one is there, so nothing blinks while you type or drag a colour
                var v = p.Build(u, core.AccentColor, false);
                v.Opacity = u.Opacity / 100.0;
                w = new OverlayWindow(p.Name, v, v.Height / v.Width, () => PlaceOf(sid), q => SetUse(sid, x => x.Place = q));
                w.Managed = true;
                presetWins[pid] = w;
                presetViews[pid] = v;
                presetSigs[pid] = sig;
                w.Show();
                if (Editing) w.SetEditing(true);
                if (old != null) old.Close();
            }
        }

        void ClosePreset(string pid)
        {
            OverlayWindow w;
            if (presetWins.TryGetValue(pid, out w)) w.Close();
            presetWins.Remove(pid);
            presetViews.Remove(pid);
            presetSigs.Remove(pid);
        }

        /// <summary>Changes what's saved about one ready-made overlay.</summary>
        public void SetUse(string id, Action<PresetUse> change)
        {
            var list = Uses;
            var u = list.FirstOrDefault(x => PresetPrefix + x.Id == id);
            if (u == null) return;
            change(u);
            core.S.OverlayPresets = PresetUse.Format(list);
            core.Changed();
        }

        /// <summary>New words, a colour or another mouse. If that makes it wider or narrower, its keys stay the size they
        /// are and it stays where its middle was.</summary>
        public void ChangePreset(string id, Action<PresetUse> change)
        {
            var p = PresetOf(id);
            var u = UseOf(id);
            if (p == null || u == null) return;
            double was = p.Build(u, core.AccentColor, true).Width;
            SetUse(id, x =>
            {
                change(x);
                double now = p.Build(x, core.AccentColor, true).Width;
                if (Math.Abs(now - was) < 0.5) return;
                double w = Math.Max(0.02, Math.Min(1, x.Place.W * now / was));
                x.Place = new OverlayPlace(Math.Max(0, Math.Min(1 - w, x.Place.X + (x.Place.W - w) / 2)), x.Place.Y, w).Clamped();
            });
            Apply();
        }

        /// <summary>Where a ready-made one goes the first time: its own spot, or next to whatever's there already.</summary>
        public OverlayPlace StartOf(Preset p, PresetUse use = null)
        {
            var art = p.Build(use, core.AccentColor, true);
            var at = p.Place(art);
            Rect d = OverlayScreen.Bounds;
            Func<OverlayPlace, double, Rect> box = (q, aspect) => new Rect(q.X, q.Y, q.W, q.W * aspect * d.Width / d.Height);
            var taken = new List<Rect>();
            foreach (string id in Order())
            {
                if (PresetPrefix + p.Id == id || !IsOn(id)) continue;
                var other = PresetOf(id);
                var w = WindowOf(id);
                if (other != null) { var a = other.Build(UseOf(id), core.AccentColor, true); taken.Add(box(PlaceOf(id), a.Height / a.Width)); }
                else if (w != null) taken.Add(box(PlaceOf(id), w.Aspect));
            }
            Rect r = box(at, art.Height / art.Width);
            const double gap = 0.008;
            // from the left edge it moves right; from the bottom it moves up; from the top it moves down
            bool right = p.X >= 0, up = !right && p.Y < 0;
            for (int i = 0; i < 40; i++)
            {
                var hit = taken.Where(t => t.IntersectsWith(r)).ToList();
                if (hit.Count == 0) return new OverlayPlace(r.X, r.Y, at.W).Clamped();
                if (right) r.X = hit.Max(t => t.Right) + gap; else if (up) r.Y = hit.Min(t => t.Top) - gap - r.Height; else r.Y = hit.Max(t => t.Bottom) + gap;
                if (r.Right > 1 || r.Y < 0 || r.Bottom > 1) break;
            }
            return at;   // no room: where it normally goes
        }

        Dictionary<string, PresetUse> past;   // what you'd changed about ones you took off. Their places only until Sovereign closes.
        Dictionary<string, PresetUse> Past
        {
            get
            {
                if (past == null)
                {
                    past = new Dictionary<string, PresetUse>();
                    foreach (var u in PresetUse.Parse(core.S.OverlayPast)) { u.Place = new OverlayPlace(); past[u.Id] = u; }
                }
                return past;
            }
        }

        void SavePast()
        {
            core.S.OverlayPast = PresetUse.Format(Past.Values.Where(u => u.Colour.Length > 0 || u.Base.Length > 0 || u.Text != null || u.Mouse.Length > 0 || u.Keys != null || u.Opacity < 100));
        }

        /// <summary>One colour for all of them: the ones you took off come back in it too.</summary>
        public void ColourPast(string hex)
        {
            foreach (var u in Past.Values) { var p = Presets.Find(u.Id); if (p.HasColour) u.Colour = p.Colour == null ? "" : hex; }
            SavePast();
        }

        /// <summary>Once, the first time this version starts: of the looks that piled up before a new one replaced the last, the
        /// newest of each kind stays on your screen. The others are hidden, not taken off.</summary>
        public bool OneOfEach()
        {
            if (core.S.OneOfEach) return false;
            core.S.OneOfEach = true;
            var hide = new List<string>();
            foreach (var kind in OverlayKind.All.Where(k => k.First != null))
                hide.AddRange(Order().Where(x => OverlayKind.Of(x) == kind.Id && IsOn(x)).Skip(1));     // the newest is at the top
            var list = Uses;
            foreach (var u in list) if (hide.Contains(PresetPrefix + u.Id)) u.On = false;
            core.S.OverlayPresets = PresetUse.Format(list);
            foreach (string id in hide.Where(x => !IsPreset(x))) if (id == InputId) core.S.InputOverlay = false; else SetPiece(id, false);
            return true;
        }

        /// <summary>Shows this look instead of what you have of its kind: one keyboard, one mouse. It goes where the last one
        /// was if they're the same sort. What you'd changed about that one is kept for when you pick it again.</summary>
        public void PickPreset(string pid)
        {
            string id = PresetPrefix + pid, kind = OverlayKind.Of(id);
            if (Presets.Find(pid) == null || kind == null) return;
            var others = Order().Where(x => x != id && OverlayKind.Of(x) == kind).ToList();
            foreach (string piece in others.Where(x => !IsPreset(x))) Remove(piece);
            var list = Uses;
            var old = list.Where(u => others.Contains(PresetPrefix + u.Id)).ToList();
            var same = old.Where(u => OverlayKind.SortOf(PresetPrefix + u.Id) == OverlayKind.SortOf(id)).ToList();
            if (same.Count(u => u.On) == 1) same.RemoveAll(u => !u.On);
            // places from when they stood in a row next to each other mean nothing for one on its own
            foreach (var u in old) { var kept = u.Clone(); if (old.Count > 1) kept.Place = new OverlayPlace(); Past[u.Id] = kept; }
            if (old.Count > 0)
            {
                list.RemoveAll(old.Contains);
                core.S.OverlayPresets = PresetUse.Format(list);
                var order = Order();
                order.RemoveAll(others.Contains);
                var locks = Locks();
                if (locks.RemoveAll(others.Contains) > 0) core.S.SourceLocks = string.Join("|", locks);
                SaveOrder(order);
                SavePast();
            }
            bool had = HasPreset(pid);
            PresetUse was;
            if (!had && same.Count == 1)
            {
                was = Past.TryGetValue(pid, out was) ? was : Past[pid] = new PresetUse { Id = pid };
                was.Place = Instead(same[0], was);
            }
            if (!had) AddPreset(pid);
            else { if (old.Count > 1) SetUse(id, u => u.Place = StartOf(Presets.Find(pid), u)); SetOn(id, true); Changed(); }
        }

        /// <summary>Where a look goes when it takes another one's place: on the same spot, as much bigger or smaller than usual as that one was.</summary>
        OverlayPlace Instead(PresetUse old, PresetUse now)
        {
            Func<PresetUse, FrameworkElement> art = u => Presets.Find(u.Id).Build(u, core.AccentColor, true);
            FrameworkElement a = art(old), b = art(now);
            Rect d = OverlayScreen.Bounds;
            double w = Math.Max(0.02, Math.Min(1, Presets.Find(now.Id).Place(b).W * old.Place.W / Presets.Find(old.Id).Place(a).W));
            double high = old.Place.W * a.Height / a.Width * d.Width / d.Height, h = w * b.Height / b.Width * d.Width / d.Height;
            // the edge nearest to the screen's stays where it is
            Func<double, double, double, double> along = (at, was, size) => at + was / 2 < 0.35 ? at : at + was / 2 > 0.65 ? at + was - size : at + (was - size) / 2;
            return new OverlayPlace(along(old.Place.X, old.Place.W, w), Math.Max(0, Math.Min(1 - h, along(old.Place.Y, high, h))), w).Clamped();
        }

        /// <summary>Puts a ready-made overlay on your list, on top. Nothing you already have changes: one that's there already is left as it is.</summary>
        public void AddPreset(string pid)
        {
            var p = Presets.Find(pid);
            var list = Uses;
            if (p == null || list.Any(x => x.Id == pid)) return;
            var order = Order();
            string id = PresetPrefix + pid;
            PresetUse had;
            var u = Past.TryGetValue(pid, out had) ? had.Clone() : new PresetUse { Id = pid };
            u.On = true;
            if (u.Place.W <= 0) u.Place = StartOf(p, u);
            list.Add(u);
            core.S.OverlayPresets = PresetUse.Format(list);
            order.Remove(id);
            order.Insert(0, id);
            SaveOrder(order);
            Apply();
            Changed();
        }

        public bool HasPreset(string pid) { return Uses.Any(u => u.Id == pid); }

        public static BitmapSource LoadPicture(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            return UI.LoadImage(path, 0) as BitmapSource;
        }

        // ---- covers
        void ApplyCovers()
        {
            var want = CoverFiles.Parse(core.S.Covers).Where(c => c.On && File.Exists(CoverFiles.PathOf(c.File))).ToList();
            foreach (string f in coverWins.Keys.ToList())
                if (!want.Any(c => c.File == f)) { coverWins[f].Close(); coverWins.Remove(f); coverViews.Remove(f); }
            foreach (var c in want)
            {
                string file = c.File;
                OverlayWindow w;
                if (coverWins.TryGetValue(file, out w))
                {
                    coverViews[file].Opacity = c.Opacity / 100.0;   // see-through-ness changes live, no reload
                    w.Place();
                    continue;
                }
                if (!loading.Add(file)) continue;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    string err;
                    var frames = CoverFrames.Load(CoverFiles.PathOf(file), out err);
                    Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        loading.Remove(file);
                        if (frames == null) { Log.Write("Cover " + file + ": " + err); return; }
                        var now = CoverFiles.Parse(core.S.Covers).FirstOrDefault(x => x.File == file);
                        if (now == null || !now.On || coverWins.ContainsKey(file)) return;   // changed while it loaded
                        var view = new CoverView(frames, now.Opacity);
                        var win = new OverlayWindow(Path.GetFileNameWithoutExtension(file), view, (double)frames.Height / frames.Width,
                            () => { var x = CoverFiles.Parse(core.S.Covers).FirstOrDefault(y => y.File == file); return x != null ? x.Place : new OverlayPlace(0.4, 0.06, 0.2); },
                            p => SetCover(file, x => x.Place = p));
                        coverWins[file] = win;
                        coverViews[file] = view;
                        win.Managed = true;
                        win.Show();
                        if (Editing) win.SetEditing(true);
                        Restack();
                        Changed();
                    }));
                });
            }
        }

        /// <summary>Changes one cover's saved settings.</summary>
        public void SetCover(string file, Action<Cover> change)
        {
            var list = CoverFiles.Parse(core.S.Covers);
            var c = list.FirstOrDefault(x => x.File == file);
            if (c == null) return;
            change(c);
            core.S.Covers = CoverFiles.Format(list);
            core.Changed();
        }

        // ---- hand cam
        void ApplyCam()
        {
            var S = core.S;
            if (!S.HandCam) { CloseCam(); return; }
            if (string.IsNullOrEmpty(S.CamDevice))
            {
                var all = Cameras.List();
                if (all.Count == 0) { CamProblem = "Sovereign can't find a camera. Plug one in and try again."; S.HandCam = false; core.Changed(); CloseCam(); Changed(); return; }
                S.CamDevice = all[0];
                core.Changed();
            }
            string sig = S.CamDevice + "|" + S.CamShape + "|" + S.CamMirror + "|" + core.AccentColor;
            if (camWin != null && sig == camSig) { camWin.Place(); return; }
            if (cam == null || cam.Device != S.CamDevice)
            {
                StopFeed();
                cam = new CamFeed { Device = S.CamDevice };
                var mine = cam;
                mine.Stopped += why =>
                {
                    if (why == null || cam != mine) return;
                    CamProblem = why;
                    core.S.HandCam = false;
                    core.Changed();
                    CloseCam();
                    Changed();
                };
                string err;
                if (!cam.Start(Cameras.Input(S.CamDevice), out err)) { CamProblem = "The camera didn't start: " + err; S.HandCam = false; core.Changed(); CloseCam(); Changed(); return; }
                CamProblem = "";
                Log.Write("Hand cam on: " + S.CamDevice);
            }
            if (camWin != null) { camWin.Close(); camWin = null; }
            var view = new CamView(cam.Bitmap, S.CamShape, S.CamMirror, core.AccentColor);
            camWin = new OverlayWindow("Hand cam", view, view.Height / view.Width, () => OverlayPlace.Parse(core.S.CamPlace, DefaultCam), p => { core.S.CamPlace = p.ToString(); core.Changed(); });
            camWin.Managed = true;
            camWin.Show();
            if (Editing) camWin.SetEditing(true);
            camSig = sig;
        }

        void StopFeed()
        {
            if (cam == null) return;
            var c = cam;
            cam = null;
            c.Dispose();
            Log.Write("Hand cam off");
        }

        void CloseCam()
        {
            StopFeed();
            if (camWin != null) { camWin.Close(); camWin = null; }
            camSig = "";
        }

        // ---- what's playing: the player, the visualizer and the lyrics
        public const string SongId = "song", BarsId = "bars", LyricsId = "lyrics", MusicKind = "music";
        public static readonly string[] MusicIds = { SongId, BarsId, LyricsId };
        public static bool IsMusic(string id) { return Array.IndexOf(MusicIds, id) >= 0; }

        bool MusicOn(string id) { var S = core.S; return id == SongId ? S.SongOverlay : id == BarsId ? S.BarsOverlay : S.LyricsOverlay; }
        void SetMusic(string id, bool on) { var S = core.S; if (id == SongId) S.SongOverlay = on; else if (id == BarsId) S.BarsOverlay = on; else S.LyricsOverlay = on; }
        string MusicAt(string id) { var S = core.S; return id == SongId ? S.SongAt : id == BarsId ? S.BarsAt : S.LyricsAt; }
        void SetMusicAt(string id, string at) { var S = core.S; if (id == SongId) S.SongAt = at; else if (id == BarsId) S.BarsAt = at; else S.LyricsAt = at; }

        /// <summary>How much the panels are enlarged to begin with, on a screen 1920 wide.</summary>
        static double MusicScale(string look) { return look == MusicPanel.Shine ? 1.9 : 1.6; }

        /// <summary>Down the left of your screen, under each other, all three the same size.</summary>
        public static OverlayPlace DefaultMusic(string id, string look)
        {
            double k = MusicScale(look) / 1920, tall = k * OverlayScreen.Bounds.Width / Math.Max(1, OverlayScreen.Bounds.Height), y = 0.12;
            foreach (string one in MusicIds)
            {
                var size = MusicPanel.SizeOf(one, look);
                if (one == id) return new OverlayPlace(EdgeX, y, size.Width * k).Clamped();
                y += (size.Height + MusicStack.Gap(look)) * tall;
            }
            return DefaultCover;
        }

        /// <summary>The other look, for all three. They stay where they are, and what's written in them stays about as big.</summary>
        public void SetMusicLook(string look)
        {
            string was = core.S.MusicLook;
            if (look == was) return;
            foreach (string id in MusicIds)
            {
                if (MusicAt(id).Length == 0) continue;
                var first = DefaultMusic(id, was);
                var p = OverlayPlace.Parse(MusicAt(id), first);
                if (p.ToString() == first.ToString()) { SetMusicAt(id, ""); continue; }     // never moved: under each other again
                p.W *= MusicPanel.SizeOf(id, look).Width * MusicScale(look) / (MusicPanel.SizeOf(id, was).Width * MusicScale(was));
                SetMusicAt(id, p.Clamped().ToString());
            }
            core.S.MusicLook = look;
            core.Changed();
            Apply();
        }

        /// <summary>How often they're drawn, in milliseconds (0: none is on).</summary>
        internal double MusicPace { get { return musicTimer == null ? 0 : musicTimer.Interval.TotalMilliseconds; } }
        internal MusicPanel MusicPanelOf(string id) { MusicPanel v; return musicViews.TryGetValue(id, out v) ? v : null; }

        internal void ApplyMusic()
        {
            bool any = MusicIds.Any(MusicOn);
            if (core.Music != null) { if (any) core.Music.Need("overlays"); else core.Music.Release("overlays"); }
            string sig = core.S.MusicLook + "|" + core.AccentColor;
            if (sig != musicSig) foreach (string id in MusicIds) CloseMusic(id);
            musicSig = sig;
            foreach (string one in MusicIds)
            {
                string id = one;
                if (!MusicOn(id)) { CloseMusic(id); continue; }
                if (musicWins.ContainsKey(id)) { musicWins[id].Place(); continue; }
                var v = MusicPanel.Make(id, core.AccentColor, core.S.MusicLook, true);
                v.Opacity = 0;      // until something plays
                var w = new OverlayWindow(WindowName(id), v, v.Height / v.Width, () => PlaceOf(id), p => { SetMusicAt(id, p.ToString()); core.Changed(); });
                w.Managed = true;
                var player = v as SongVisual;
                if (player != null)
                {
                    foreach (var b in player.Buttons) { b.Focusable = false; ToolTipService.SetIsEnabled(b, false); }
                    player.Clicked += what =>
                    {
                        if (IsMusic(what)) { SetOn(what, !IsOn(what)); core.Changed(); }     // the visualizer or the lyrics, on or off your screen
                        else if (core.Music != null) core.Music.Control(what);
                    };
                    player.Sought += to => { if (core.Music != null) core.Music.Seek(to); UpdateMusic(true); };
                    w.LetClick(() => player.Opacity > 0 ? player.Working : new FrameworkElement[0]);
                }
                musicWins[id] = w;
                musicViews[id] = v;
                w.Show();
                if (Editing) w.SetEditing(true);
            }
            if (any && musicTimer == null)
            {
                musicTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
                musicTimer.Tick += (s, e) => UpdateMusic(false);
                musicTimer.Start();
            }
            if (!any && musicTimer != null) { musicTimer.Stop(); musicTimer = null; }
            UpdateMusic(true);
        }

        void UpdateMusic(bool all)
        {
            var m = core.Music;
            if (m == null || musicViews.Count == 0) return;
            var song = m.Song;
            MusicPanel v;
            double t = musicClock.Elapsed.TotalSeconds, passed = t - musicAt;
            musicAt = t;
            bool quick = false;
            if (musicViews.TryGetValue(BarsId, out v))
            {
                var bars = (BarsVisual)v;
                bars.Opacity = song == null ? 0 : 1;
                bars.Step(core.Sound.Read(song, bars.Count), passed);
                quick = song != null && song.Playing || !bars.Still;
            }
            // 30 times a second while the bars move, 8 otherwise; the song and the words never need more than that
            if (musicTimer != null && (musicTimer.Interval.TotalMilliseconds < 100) != quick) musicTimer.Interval = TimeSpan.FromMilliseconds(quick ? 33 : 120);
            if (quick && !all && musicBeat++ % 4 != 0) return;
            if (musicViews.TryGetValue(SongId, out v))
            {
                var player = (SongVisual)v;
                player.BarsOn = core.S.BarsOverlay;
                player.LyricsOn = core.S.LyricsOverlay;
                player.Show(song);
            }
            if (musicViews.TryGetValue(LyricsId, out v))
                ((LyricsVisual)v).Show(song != null && core.S.LyricsOn ? m.Lyrics : null, song == null ? TimeSpan.Zero : song.PositionNow() + TimeSpan.FromMilliseconds(core.S.LyricsOffsetMs), "");
        }

        void CloseMusic(string id)
        {
            OverlayWindow w;
            if (musicWins.TryGetValue(id, out w)) w.Close();
            musicWins.Remove(id);
            musicViews.Remove(id);
        }

        // ---- performance numbers
        void ApplyStats()
        {
            var S = core.S;
            if (!S.StatsOverlay) { CloseStats(); return; }
            int outputIndex = Displays.Resolve(S.Display).OutputIndex;
            if (stats != null && stats.Output != outputIndex) { stats.Dispose(); stats = null; }
            if (stats == null) { stats = new StatsMonitor(outputIndex); stats.Start(); }
            stats.PingHost = S.StatsPingHost;
            string sig = StatsVisual.SigOf(S, core.AccentColor);
            if (statsWin != null && sig == statsSig) { statsWin.Place(); return; }
            if (statsWin != null) { statsWin.Close(); statsWin = null; }
            var view = StatsVisual.Of(S, core.AccentColor);
            statsView = view;
            view.Show(stats.Read());
            statsWin = new OverlayWindow("Performance", view, view.Height / view.Width, () => OverlayPlace.Parse(core.S.StatsPlace, DefaultStats()), p => { core.S.StatsPlace = p.ToString(); core.Changed(); });
            statsWin.Managed = true;
            statsWin.Show();
            if (Editing) statsWin.SetEditing(true);
            if (statsTimer == null)
            {
                statsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                statsTimer.Tick += (s, e) => { if (statsView != null && stats != null) statsView.Show(stats.Read()); };
                statsTimer.Start();
            }
            statsSig = sig;
        }

        void CloseStats()
        {
            if (statsTimer != null) { statsTimer.Stop(); statsTimer = null; }
            if (statsWin != null) { statsWin.Close(); statsWin = null; }
            if (stats != null) { stats.Dispose(); stats = null; }
            statsView = null;
            statsSig = "";
        }

        /// <summary>Top left, at its natural size (its numbers as big as Sovereign draws them).</summary>
        public OverlayPlace DefaultStats()
        {
            double w = statsView != null ? statsView.Width : StatsVisual.Of(core.S, core.AccentColor).Width;
            return new OverlayPlace(0.012, 0.02, Math.Max(0.06, Math.Min(0.6, w / Math.Max(100, OverlayScreen.Bounds.Width)))).Clamped();
        }

        // ---- the list of sources: every overlay you've added, top first, hidden ones too
        public const string InputId = "input", CamId = "cam", CoverPrefix = "cover:", LookId = "look", StatsId = "stats";
        public static readonly OverlayPlace DefaultCover = new OverlayPlace(0.4, 0.06, 0.2);
        public Dictionary<string, OverlayWindow> TestWindows;   // the UI snapshot: made-up overlays, never on your screen
        DispatcherTimer stackTimer;

        public static bool IsCover(string id) { return id != null && id.StartsWith(CoverPrefix); }
        public static string CoverFile(string id) { return IsCover(id) ? id.Substring(CoverPrefix.Length) : null; }

        /// <summary>Your overlays, top first: "input", "cam" and "cover:file". Pictures added before there was a list,
        /// and anything turned on that isn't in it yet, go on top.</summary>
        public List<string> Order()
        {
            var S = core.S;
            var covers = CoverFiles.Parse(S.Covers).Select(c => CoverPrefix + c.File).ToList();
            var presets = Uses.Select(u => PresetPrefix + u.Id).ToList();
            var list = new List<string>();
            foreach (string id in (S.SourceOrder ?? "").Split('|'))
                if ((id == InputId || id == CamId || id == StatsId || IsMusic(id) || IsPiece(id) || covers.Contains(id) || presets.Contains(id)) && !list.Contains(id)) list.Add(id);
            var missing = new List<string>();
            foreach (string p in presets) if (!list.Contains(p)) missing.Add(p);
            foreach (string m in MusicIds) if (MusicOn(m) && !list.Contains(m)) missing.Add(m);
            foreach (string p in PieceIds) if (PieceOn(p) && !list.Contains(p)) missing.Add(p);
            if (S.StatsOverlay && !list.Contains(StatsId)) missing.Add(StatsId);
            if (S.HandCam && !list.Contains(CamId)) missing.Add(CamId);
            foreach (string c in covers) if (!list.Contains(c)) missing.Add(c);
            if (S.InputOverlay && !list.Contains(InputId)) missing.Add(InputId);
            list.InsertRange(0, missing);
            // the colour set goes under everything: it colours the whole picture, overlays included
            if (!string.IsNullOrEmpty(S.LookSet)) list.Add(LookId);
            return list;
        }

        void SaveOrder(IEnumerable<string> list) { core.S.SourceOrder = string.Join("|", list.Where(x => x != LookId)); core.Changed(); }

        public string NameOf(string id) { return id == LookId ? core.S.LookSet : WindowName(id); }

        public static string WindowName(string id)
        {
            if (id == InputId) return "Keys and mouse";
            if (id == CamId) return "Hand cam";
            if (id == StatsId) return "Performance";
            if (IsMusic(id)) return id == SongId ? "Player" : id == BarsId ? "Visualizer" : "Lyrics";
            if (id == KeysId) return "Keyboard";
            if (id == WasdId) return "WASD";
            if (id == MouseId) return "Mouse";
            if (IsPreset(id)) { var p = PresetOf(id); return p != null ? p.Name : ""; }
            return IsCover(id) ? Path.GetFileNameWithoutExtension(CoverFile(id)) : "";
        }

        public bool IsOn(string id)
        {
            if (id == InputId) return core.S.InputOverlay;
            if (id == CamId) return core.S.HandCam;
            if (id == StatsId) return core.S.StatsOverlay;
            if (IsPiece(id)) return PieceOn(id);
            if (IsMusic(id)) return MusicOn(id);
            if (id == LookId) return core.S.LookOn && !string.IsNullOrEmpty(core.S.LookSet);
            if (IsPreset(id)) { var u = UseOf(id); return u != null && u.On; }
            var c = CoverFiles.Parse(core.S.Covers).FirstOrDefault(x => CoverPrefix + x.File == id);
            return c != null && c.On;
        }

        /// <summary>Shows or hides one (the eye). It stays on the list either way.</summary>
        public void SetOn(string id, bool on)
        {
            var list = Order();
            if (id == InputId) core.S.InputOverlay = on;
            else if (id == CamId) { CamProblem = ""; core.S.HandCam = on; }
            else if (id == StatsId) core.S.StatsOverlay = on;
            else if (IsPiece(id)) SetPiece(id, on);
            else if (IsMusic(id)) { SetMusic(id, on); if (id == LyricsId && on) core.S.LyricsOn = true; }     // you want them, so they get looked up
            else if (id == LookId) core.S.LookOn = on;
            else if (IsPreset(id)) SetUse(id, u => u.On = on);
            else if (IsCover(id)) SetCover(CoverFile(id), c => c.On = on);
            if (!list.Contains(id)) list.Insert(0, id);
            SaveOrder(list);
            Apply();
        }

        List<string> Locks() { return (core.S.SourceLocks ?? "").Split('|').Where(x => x.Length > 0).ToList(); }
        public bool IsLocked(string id) { return id != null && Locks().Contains(id); }
        public bool IsLocked(OverlayWindow w) { return IsLocked(IdOf(w)); }

        public void SetLocked(string id, bool on)
        {
            var l = Locks();
            l.Remove(id);
            if (on) l.Add(id);
            core.S.SourceLocks = string.Join("|", l);
            core.Changed();
        }

        /// <summary>One step up the list (on top of the one above it, up = 1) or down (-1), on your screen too.</summary>
        public bool Move(string id, int up)
        {
            var l = Order();
            int i = l.IndexOf(id), j = i - up;
            if (i < 0 || j < 0 || j >= l.Count || id == LookId || l[j] == LookId) return false;
            l[i] = l[j];
            l[j] = id;
            SaveOrder(l);
            Restack();
            return true;
        }

        /// <summary>To the top of the list (on top of everything) or the bottom.</summary>
        public void ToEdge(string id, bool top)
        {
            var l = Order();
            if (id == LookId || !l.Remove(id)) return;
            if (top) l.Insert(0, id); else l.Add(id);
            SaveOrder(l);
            Restack();
        }

        /// <summary>Puts one on the list, on top, and shows it. A picture's file must already be in Sovereign (CoverFiles.Add).</summary>
        public void Add(string id)
        {
            if (IsPreset(id)) { AddPreset(id.Substring(PresetPrefix.Length)); return; }
            var l = Order();
            l.Remove(id);
            l.Insert(0, id);
            if (id == InputId) core.S.InputOverlay = true;
            else if (id == CamId) { CamProblem = ""; core.S.HandCam = true; }
            else if (id == StatsId) core.S.StatsOverlay = true;
            else if (IsPiece(id)) SetPiece(id, true);
            else if (IsMusic(id)) SetMusic(id, true);
            else if (id == LookId) core.S.LookOn = true;
            else if (IsCover(id)) SetCover(CoverFile(id), c => c.On = true);
            SaveOrder(l);
            Apply();
        }

        /// <summary>Takes one off the list. Keys and mouse and the hand cam keep their settings for next time; a picture's
        /// copy in Sovereign's folder is deleted (your own file stays where it is).</summary>
        public void Remove(string id)
        {
            var l = Order();
            l.Remove(id);
            if (id == InputId) core.S.InputOverlay = false;
            else if (id == CamId) core.S.HandCam = false;
            else if (id == StatsId) core.S.StatsOverlay = false;
            else if (IsPiece(id)) SetPiece(id, false);
            else if (IsMusic(id)) SetMusic(id, false);
            else if (id == LookId) { core.S.LookSet = ""; core.S.LookOn = false; }   // the colour set itself stays, for the clip player
            else if (IsPreset(id))
            {
                var uses = Uses;
                var u = UseOf(id);
                if (u != null) { Past[u.Id] = u; SavePast(); }
                uses.RemoveAll(x => PresetPrefix + x.Id == id);
                core.S.OverlayPresets = PresetUse.Format(uses);
            }
            else if (IsCover(id))
            {
                var covers = CoverFiles.Parse(core.S.Covers);
                covers.RemoveAll(c => CoverPrefix + c.File == id);
                core.S.Covers = CoverFiles.Format(covers);
            }
            var locks = Locks();
            if (locks.Remove(id)) core.S.SourceLocks = string.Join("|", locks);
            SaveOrder(l);
            Apply();
            if (IsCover(id)) CoverFiles.Remove(CoverFile(id));
        }

        public OverlayWindow WindowOf(string id)
        {
            if (id == null) return null;
            OverlayWindow w;
            if (TestWindows != null) return TestWindows.TryGetValue(id, out w) ? w : null;
            if (id == InputId) return inputWin;
            if (id == CamId) return camWin;
            if (id == StatsId) return statsWin;
            if (IsPiece(id)) return pieceWins.TryGetValue(id, out w) ? w : null;
            if (IsMusic(id)) return musicWins.TryGetValue(id, out w) ? w : null;
            if (IsPreset(id)) return presetWins.TryGetValue(id.Substring(PresetPrefix.Length), out w) ? w : null;
            return IsCover(id) && coverWins.TryGetValue(CoverFile(id), out w) ? w : null;
        }

        public string IdOf(OverlayWindow w)
        {
            if (w == null) return null;
            foreach (string id in Order()) if (WindowOf(id) == w) return id;
            return null;
        }

        public OverlayPlace PlaceOf(string id)
        {
            if (id == InputId) return OverlayPlace.Parse(core.S.InputPlace, DefaultInput);
            if (id == CamId) return OverlayPlace.Parse(core.S.CamPlace, DefaultCam);
            if (id == StatsId) return OverlayPlace.Parse(core.S.StatsPlace, DefaultStats());
            if (IsPiece(id)) return OverlayPlace.Parse(PiecePlace(id), DefaultPiece(id));
            if (IsMusic(id)) return OverlayPlace.Parse(MusicAt(id), DefaultMusic(id, core.S.MusicLook));
            if (IsPreset(id))
            {
                var u = UseOf(id);
                return u != null ? u.Place : DefaultCover;
            }
            var c = CoverFiles.Parse(core.S.Covers).FirstOrDefault(x => CoverPrefix + x.File == id);
            return c != null ? c.Place : DefaultCover;
        }

        public void SetPlace(string id, OverlayPlace p)
        {
            p = p.Clamped();
            var w = WindowOf(id);
            if (w != null) { w.Commit(p); return; }   // it saves through the window
            if (id == InputId) core.S.InputPlace = p.ToString();
            else if (id == CamId) core.S.CamPlace = p.ToString();
            else if (id == StatsId) core.S.StatsPlace = p.ToString();
            else if (IsPiece(id)) SetPiecePlace(id, p.ToString());
            else if (IsMusic(id)) SetMusicAt(id, p.ToString());
            else if (IsPreset(id)) SetUse(id, u => u.Place = p);
            else if (IsCover(id)) SetCover(CoverFile(id), c => c.Place = p);
            core.Changed();
        }

        /// <summary>Puts it in the middle of your screen, the same size.</summary>
        public void Centre(string id)
        {
            var w = WindowOf(id);
            if (w == null) return;
            Rect d = OverlayScreen.Bounds;
            double wf = w.Width / d.Width, hf = w.Height / d.Height;
            SetPlace(id, new OverlayPlace((1 - wf) / 2, (1 - hf) / 2, wf));
        }

        /// <summary>How tall it is for its width. 0 when that isn't known (a hidden picture, say).</summary>
        public double AspectOf(string id)
        {
            var w = WindowOf(id);
            if (w != null) return w.Aspect;
            if (IsMusic(id)) { var size = MusicPanel.SizeOf(id, core.S.MusicLook); return size.Height / size.Width; }
            var p = PresetOf(id);
            if (p == null) return 0;
            var art = p.Build(UseOf(id), core.AccentColor, true);
            return art.Height / art.Width;
        }

        /// <summary>How tall it is on your screen (0..1) when it's this wide.</summary>
        static double Tall(double w, double aspect) { return w * aspect * OverlayScreen.Bounds.Width / OverlayScreen.Bounds.Height; }

        /// <summary>Makes it this wide. One in a corner stays in that corner, one in the middle stays in the middle.</summary>
        public void SetSize(string id, double wide)
        {
            double aspect = AspectOf(id);
            if (aspect <= 0) return;
            var p = PlaceOf(id);
            double h = Tall(p.W, aspect);
            wide = Math.Max(0.02, Math.Min(Math.Min(1, wide), 1 / Tall(1, aspect)));
            double fx = p.W < 0.999 ? p.X / (1 - p.W) : 0.5, fy = h < 0.999 ? p.Y / (1 - h) : 0.5;
            SetPlace(id, new OverlayPlace(Math.Max(0, Math.Min(1, fx)) * (1 - wide), Math.Max(0, Math.Min(1, fy)) * (1 - Tall(wide, aspect)), wide));
        }

        const double EdgeX = 0.012, EdgeY = 0.02;   // how far from the edge of your screen a spot is

        OverlayPlace Spot(OverlayPlace p, double aspect, int col, int row)
        {
            double h = Tall(p.W, aspect);
            return new OverlayPlace(col == 0 ? EdgeX : col == 1 ? (1 - p.W) / 2 : 1 - EdgeX - p.W, row == 0 ? EdgeY : row == 1 ? (1 - h) / 2 : 1 - EdgeY - h, p.W).Clamped();
        }

        /// <summary>Puts it in one of nine spots: left, middle or right (0 to 2), at the top, middle or bottom (0 to 2).</summary>
        public void SetSpot(string id, int col, int row)
        {
            double aspect = AspectOf(id);
            if (aspect > 0) SetPlace(id, Spot(PlaceOf(id), aspect, col, row));
        }

        /// <summary>Which of the nine spots it's in, counted along the rows from the top left; -1: none of them.</summary>
        public int SpotOf(string id)
        {
            double aspect = AspectOf(id);
            if (aspect <= 0) return -1;
            var p = PlaceOf(id);
            for (int i = 0; i < 9; i++)
            {
                var q = Spot(p, aspect, i % 3, i / 3);
                if (Math.Abs(q.X - p.X) < 0.004 && Math.Abs(q.Y - p.Y) < 0.006) return i;
            }
            return -1;
        }

        /// <summary>Back where Sovereign first put it, at its first size.</summary>
        public void ResetPlace(string id) { SetPlace(id, IsPreset(id) ? StartOf(PresetOf(id), UseOf(id)) : id == InputId ? DefaultInput : id == CamId ? DefaultCam : id == StatsId ? DefaultStats() : IsPiece(id) ? DefaultPiece(id) : IsMusic(id) ? DefaultMusic(id, core.S.MusicLook) : DefaultCover); }

        /// <summary>Stacks the overlays on your screen in your order.</summary>
        public void Restack()
        {
            if (!Live) return;
            var top = new List<OverlayWindow>();
            foreach (string id in Order()) { var w = WindowOf(id); if (w != null && w.IsVisible) top.Add(w); }
            Stack(top);
            if (doneBar != null) OverlayScreen.SetWindowPos(new WindowInteropHelper(doneBar).Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0200);
        }

        /// <summary>Puts windows on top of everything, the first one highest, without taking focus.</summary>
        public static void Stack(IList<OverlayWindow> topFirst)
        {
            IntPtr above = new IntPtr(-1);   // HWND_TOPMOST
            foreach (var w in topFirst)
            {
                IntPtr h = w.Handle;
                if (h == IntPtr.Zero) continue;
                OverlayScreen.SetWindowPos(h, above, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0200);
                above = h;
            }
        }

        // ---- moving them
        public void SetEditing(bool on)
        {
            if (!Live) return;
            Editing = on && Count > 0;
            foreach (var w in Windows()) w.SetEditing(Editing);
            if (Editing && doneBar == null) { doneBar = DoneBar(); doneBar.Show(); PlaceDoneBar(); }
            if (!Editing && doneBar != null) { doneBar.Close(); doneBar = null; }
            Changed();
        }

        Window DoneBar()
        {
            var w = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true, ShowInTaskbar = false,
                ShowActivated = false, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.Manual,
                Title = "Sovereign: moving overlays"
            };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = "Drag an overlay to move it, pull its corner to resize", Foreground = Brushes.White, FontFamily = UI.F("UiFont"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 16, 0) });
            var done = UI.Btn("Done", "PrimaryBtn", () => SetEditing(false));
            sp.Children.Add(done);
            w.Content = new Border
            {
                Background = UI.Hex("#F0141416"), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 8, 8, 8), Margin = new Thickness(6),
                BorderBrush = UI.B("LineBrush"), BorderThickness = new Thickness(1), Child = sp
            };
            w.SourceInitialized += (s, e) => Native.MakeOverlay(new WindowInteropHelper(w).Handle, false, true);   // Sovereign's own controls stay out of clips
            return w;
        }

        void PlaceDoneBar()
        {
            if (doneBar == null) return;
            doneBar.UpdateLayout();
            Rect d = OverlayScreen.Bounds;
            double width = doneBar.ActualWidth > 0 ? doneBar.ActualWidth : 520;
            doneBar.Left = d.X + (d.Width - width) / 2;
            doneBar.Top = d.Y + 18;
        }

        public void Shutdown()
        {
            Editing = false;
            if (stackTimer != null) { stackTimer.Stop(); stackTimer = null; }
            if (doneBar != null) { doneBar.Close(); doneBar = null; }
            CloseInput();
            foreach (string id in PieceIds) ClosePiece(id);
            foreach (string id in presetWins.Keys.ToList()) ClosePreset(id);
            CloseRaw();
            foreach (var w in coverWins.Values) w.Close();
            coverWins.Clear();
            coverViews.Clear();
            CloseCam();
            CloseStats();
            foreach (string id in MusicIds) CloseMusic(id);
            if (musicTimer != null) { musicTimer.Stop(); musicTimer = null; }
            if (core.Music != null) core.Music.Release("overlays");
        }
    }

    static class Tools
    {
        /// <summary>Runs a tool and gives back what it printed (stdout), or "" if it couldn't run.</summary>
        public static string Output(string exe, string args, int timeoutMs)
        {
            if (exe == null) return "";
            try
            {
                var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
                using (var p = Process.Start(psi))
                {
                    p.ErrorDataReceived += (s, e) => { };
                    p.BeginErrorReadLine();
                    var task = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return ""; }
                    return task.Wait(2000) ? task.Result : "";
                }
            }
            catch { return ""; }
        }
    }
}
