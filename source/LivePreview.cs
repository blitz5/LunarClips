using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RectShape = System.Windows.Shapes.Rectangle;
using Line = System.Windows.Shapes.Line;
using Shape = System.Windows.Shapes.Shape;

namespace Sovereign
{
    /// <summary>
    /// A live picture of the screen Sovereign records: the whole screen, about 30 times a second, as sharp as the box it's
    /// shown in, with Sovereign's own window left out so you see your game or desktop instead of Sovereign inside Sovereign.
    /// Copying the screen makes Windows pull the finished frame back from the graphics card, which costs a game frames,
    /// so it only moves while Sovereign is in front (you aren't playing then), and at half speed while a game is open, so
    /// you can still place your overlays over your game; otherwise the last picture stays.
    /// With editing on, your overlays sit on it as boxes: click one to pick it, drag it to move it, pull a corner to
    /// resize it, and nudge it with the arrow keys. The overlay on your real screen moves along as you drag.
    /// </summary>
    class LivePreview : Grid
    {
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr old);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, int rop);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
            public int pad0, pad1, pad2, pad3; // room for the colour table GDI may touch
        }

        /// <summary>One worker's copy of the screen. Only that worker makes and frees it.</summary>
        sealed class Dib
        {
            public IntPtr DC, Handle, Old, Bits;
            public int W, H;

            public void Make(int w, int h)
            {
                Free();
                IntPtr scr = GetDC(IntPtr.Zero);
                DC = CreateCompatibleDC(scr);
                var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
                Handle = CreateDIBSection(scr, ref bi, 0, out Bits, IntPtr.Zero, 0);
                ReleaseDC(IntPtr.Zero, scr);
                Old = SelectObject(DC, Handle);
                SetStretchBltMode(DC, 3);   // COLORONCOLOR: a quick copy; the graphics card smooths it down to the box
                SetBrushOrgEx(DC, 0, 0, IntPtr.Zero);
                W = w; H = h;
            }

            public void Free()
            {
                if (DC == IntPtr.Zero) return;
                SelectObject(DC, Old);
                DeleteObject(Handle);
                DeleteDC(DC);
                DC = Handle = Bits = IntPtr.Zero;
                W = H = 0;
            }
        }

        // the UI snapshot shows a made-up screen; the self-test uses made-up overlays (never put on your screen)
        public static BitmapSource TestPicture;
        public static Func<IEnumerable<OverlayWindow>> TestSource;
        static ImageSource last;   // the last picture, so a new preview never starts black

        // previews take turns: only the newest one on screen grabs (the big one over Home, say)
        static readonly List<LivePreview> open = new List<LivePreview>();
        [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr h, out uint affinity);
        static int hiders;
        static readonly List<IntPtr> hidden = new List<IntPtr>();
        static readonly object gate = new object();   // hidden is touched by the key watcher's thread too

        // ---- screenshots: while Sovereign is out of the picture, PrtScn or Win+Shift+S brings it straight back for a few
        // seconds, so the screenshot has Sovereign in it. The keys are only watched while Sovereign is out of the picture
        // (you're on the Overlays page), never while you play, and they always go on to Windows untouched.
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, KeyProc proc, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
        [DllImport("user32.dll")] static extern bool PeekMessage(out MSG m, IntPtr h, uint min, uint max, uint remove);
        [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        delegate IntPtr KeyProc(int code, IntPtr w, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static long backUntil;          // clock time until which Sovereign stays in screenshots
        static Thread keyThread;
        static uint keyThreadId;
        static volatile IntPtr keyHook;
        static readonly KeyProc keyProc = OnKeyAnywhere;   // kept alive while Windows holds it
        const int StayBackMs = 8000;

        static bool Back { get { return clock.ElapsedMilliseconds < Interlocked.Read(ref backUntil); } }

        /// <summary>PrtScn (with anything held), Win+Shift+S (Snipping Tool) or Win+Shift+R (its recorder).</summary>
        public static bool IsScreenshotKey(int vk, bool win, bool shift) { return vk == 0x2C || (win && shift && (vk == 0x53 || vk == 0x52)); }

        static bool Held(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

        static IntPtr OnKeyAnywhere(int code, IntPtr w, IntPtr l)
        {
            try
            {
                int msg = w.ToInt32();
                if (code >= 0 && (msg == 0x100 || msg == 0x104) && IsScreenshotKey(Marshal.ReadInt32(l), Held(0x5B) || Held(0x5C), Held(0x10)))
                    StepBackIn();
            }
            catch { }
            return CallNextHookEx(IntPtr.Zero, code, w, l);
        }

        /// <summary>Sovereign back in screen copies now, before Windows takes the picture (any thread).</summary>
        static void StepBackIn()
        {
            Interlocked.Exchange(ref backUntil, clock.ElapsedMilliseconds + StayBackMs);
            bool any;
            lock (gate)
            {
                any = hidden.Count > 0;
                foreach (var h in hidden) Native.SetWindowDisplayAffinity(h, 0);
                hidden.Clear();
            }
            if (any) { DwmFlush(); DwmFlush(); }   // on screen before the key reaches the screenshot tool
        }

        static void KeysOn()
        {
            if (keyThread != null) return;
            var ready = new ManualResetEvent(false);
            keyThread = new Thread(() =>
            {
                MSG m;
                PeekMessage(out m, IntPtr.Zero, 0, 0, 0);   // makes this thread's message queue, for the quit message
                keyThreadId = GetCurrentThreadId();
                IntPtr hook = SetWindowsHookEx(13 /*WH_KEYBOARD_LL*/, keyProc, GetModuleHandle(null), 0);
                keyHook = hook;
                ready.Set();
                if (hook == IntPtr.Zero) return;
                while (GetMessage(out m, IntPtr.Zero, 0, 0) > 0) { }
                UnhookWindowsHookEx(hook);
                if (keyHook == hook) keyHook = IntPtr.Zero;
            }) { IsBackground = true, Name = "Screenshot keys" };
            keyThread.Start();
            ready.WaitOne(1000);
        }

        static void KeysOff()
        {
            if (keyThread == null) return;
            PostThreadMessage(keyThreadId, 0x0012 /*WM_QUIT*/, IntPtr.Zero, IntPtr.Zero);
            keyThread = null;
        }

        public event Action SelectionChanged, Moved;
        public event Action<OverlayWindow> UserSelected;              // you clicked an overlay (or the empty screen: null)
        public Action<OverlayWindow, FrameworkElement> MenuRequested; // you right-clicked an overlay
        public Func<OverlayWindow> Follow;                             // the overlay that should be picked, in step with the page
        public Func<OverlayWindow, bool> Locked;                       // locked ones can be picked, not moved

        public bool ForceLive;     // the self-test: keep grabbing while Sovereign isn't in front
        public bool HideSelf;      // Sovereign steps out of the picture while you look at this one (the Overlays page, the pop-out)
        public Func<bool> Covered; // something is over it (a clip playing, a dialog): it pauses and Sovereign stays in the picture
        public string EmptyText = "";
        public int Frames;         // pictures shown so far (self-test)
        public double GrabMs;      // how long the last pictures took to copy, on average (self-test)

        readonly Core core;
        readonly bool editable;
        readonly Grid screen = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };
        readonly Image image = new Image { Stretch = Stretch.Fill };
        readonly Canvas stage = new Canvas { Background = Brushes.Transparent };
        readonly Canvas guides = new Canvas { IsHitTestVisible = false };
        readonly Border empty;
        readonly TextBlock status;
        DisplayInfo disp;
        double aspect = 16.0 / 9;

        WriteableBitmap wb;
        volatile int wantW = 640, wantH = 360;
        Thread thread;
        volatile bool running, shown, slow;
        volatile int gen;
        int pending;
        DispatcherTimer watch, sync;
        bool hiding, pinHide;

        class Item { public OverlayWindow Win; public Grid Box; public RectShape Outline; public FrameworkElement[] Handles; public Border Chip; public bool Hover; }
        readonly List<Item> items = new List<Item>();
        Item selected;
        int dragMode;   // 1 moving; 2 top-left, 3 top-right, 4 bottom-left, 5 bottom-right corner
        Point dragStart;
        Rect startRect;
        bool dragging;
        const double SnapPx = 6;

        public LivePreview(Core core, bool editable, bool showStatus)
        {
            this.core = core;
            this.editable = editable;
            Background = UI.Hex("#060607");
            Focusable = editable;
            FocusVisualStyle = null;
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.Linear);   // on the graphics card: at half size it averages each 2x2
            screen.Children.Add(image);
            if (last != null) image.Source = last;
            if (editable) { screen.Children.Add(stage); screen.Children.Add(guides); }
            Children.Add(screen);
            empty = new Border
            {
                Background = UI.Hex("#B3000000"), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 8, 14, 9), Visibility = Visibility.Collapsed,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
                Child = new TextBlock { FontSize = 12.5, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 320 }
            };
            Children.Add(empty);
            if (showStatus)
            {
                status = new TextBlock { FontSize = 11, Foreground = UI.Hex("#E8E8EB") };
                Children.Add(new Border
                {
                    Background = UI.Hex("#99000000"), CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 2, 7, 3), Margin = new Thickness(0, 0, 8, 8),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, Child = status
                });
            }
            disp = core.Engine != null && core.Engine.Display != null ? core.Engine.Display : Displays.Resolve(core.S.Display);
            Loaded += (s, e) => Begin();
            Unloaded += (s, e) => End();
            SizeChanged += (s, e) => Fit();
            if (editable)
            {
                stage.MouseLeftButtonDown += StageDown;
                stage.MouseRightButtonUp += StageRightUp;
                stage.MouseMove += StageMove;
                stage.MouseLeftButtonUp += (s, e) => EndDrag();
                stage.LostMouseCapture += (s, e) => EndDrag();
                KeyDown += OnKey;
            }
        }

        public OverlayWindow Selected { get { return selected != null ? selected.Win : null; } }
        public int ItemCount { get { return items.Count; } }
        public bool Live { get { return shown; } }

        double DeviceScale()
        {
            var src = PresentationSource.FromVisual(this);
            return src != null && src.CompositionTarget != null ? src.CompositionTarget.TransformToDevice.M11 : 1;
        }

        void Fit()
        {
            aspect = disp.Width > 0 && disp.Height > 0 ? (double)disp.Width / disp.Height : 16.0 / 9;
            double w = ActualWidth, h = ActualHeight;

            if (w <= 0 || h <= 0) return;
            double sw = w, sh = w / aspect;
            if (sh > h) { sh = h; sw = h * aspect; }
            sw = Math.Round(sw); sh = Math.Round(sh);
            screen.Width = sw; screen.Height = sh;
            stage.Width = sw; stage.Height = sh;
            guides.Width = sw; guides.Height = sh;
            int gw = GrabWidth(sw * DeviceScale(), disp.Width);
            wantW = gw;
            wantH = Math.Max(90, (int)Math.Round(gw / aspect));
            SyncItems();
        }

        /// <summary>How wide a copy of the screen to take for a box this many pixels wide: twice the box, so the
        /// graphics card can smooth it down sharply (about a third of the CPU smoothing it here would take), never
        /// more than the screen has.</summary>
        public static int GrabWidth(double boxPx, int screenW)
        {
            return (int)Math.Max(160, Math.Min(Math.Min(2560, screenW), Math.Round(boxPx * 2)));
        }

        // ------------------------------------------------------------ the picture
        void Begin()
        {
            if (running) return;
            running = true;
            open.Remove(this);
            open.Add(this);
            watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            watch.Tick += (s, e) => Watch();
            watch.Start();
            if (editable)
            {
                sync = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                sync.Tick += (s, e) => SyncItems();
                sync.Start();
            }
            Fit();
            if (TestPicture != null) { image.Source = TestPicture; Watch(); return; }
            Watch();
            int my = ++gen;
            thread = new Thread(() => Loop(my)) { IsBackground = true, Name = "Live preview", Priority = ThreadPriority.BelowNormal };
            thread.Start();
        }

        void Watch()
        {
            var w = Window.GetWindow(this);
            bool game = core.Games != null && core.Games.GameRunning;
            bool front = w != null && w.IsVisible && w.IsActive && w.WindowState != WindowState.Minimized;
            bool turn = open.Count > 0 && open[open.Count - 1] == this;
            bool covered = Covered != null && Covered();
            // Sovereign steps out of the picture while you place overlays (unless you want Sovereign in your clips)
            bool hide = pinHide || (HideSelf && TestPicture == null && turn && front && !covered && core.S.HideFromCapture);
            bool back = hide && Back;   // you just took a screenshot: the picture holds still while Sovereign is back in
            shown = TestPicture == null && turn && (front || ForceLive) && !covered && !back;
            slow = game;
            HideSovereign(hide);
            if (core.Engine != null && core.Engine.Display != null && core.Engine.Display != disp) { disp = core.Engine.Display; Fit(); }
            if (status != null) status.Text = TestPicture != null || shown || back ? "Live" : !turn || covered ? "Paused" : "Paused while Sovereign isn't in front";
        }

        void HideSovereign(bool on)
        {
            if (on != hiding)
            {
                hiding = on;
                if (on) { if (hiders++ == 0) KeysOn(); }
                else if (--hiders <= 0)
                {
                    hiders = 0;
                    KeysOff();
                    lock (gate)
                    {
                        foreach (var h in hidden) Native.SetWindowDisplayAffinity(h, 0);
                        hidden.Clear();
                    }
                }
            }
            if (hiders > 0) HideWindows();
        }

        /// <summary>Sovereign's own windows (the main one, the pop-out) step out of screen copies. Your overlays never do,
        /// and windows already kept out of clips (pop-ups) are left as they are.</summary>
        static void HideWindows()
        {
            if (Back) return;   // a screenshot was just taken: Sovereign stays in it for a few seconds
            lock (gate)
                foreach (Window w in Application.Current.Windows)
                {
                    if (w is OverlayWindow || w is CrosshairWindow || !w.IsVisible) continue;
                    IntPtr h = new WindowInteropHelper(w).Handle;
                    uint aff;
                    if (h == IntPtr.Zero || hidden.Contains(h) || !GetWindowDisplayAffinity(h, out aff) || aff != 0) continue;
                    if (Native.SetWindowDisplayAffinity(h, 0x11)) hidden.Add(h);
                }
        }

        void Loop(int my)
        {
            var dib = new Dib();
            int[] tint = null;   // the picture while the colour set in Sources goes on it
            bool first = true;   // one picture straight away, so it never starts black
            double total = 0; int count = 0;
            try
            {
                while (running && my == gen)
                {
                    var sw = Stopwatch.StartNew();
                    if ((shown || first) && Interlocked.CompareExchange(ref pending, 1, 0) == 0)
                    {
                        try
                        {
                            int w = wantW, h = wantH;
                            if (w != dib.W || h != dib.H) dib.Make(w, h);
                            var d = disp;
                            IntPtr scr = GetDC(IntPtr.Zero);
                            StretchBlt(dib.DC, 0, 0, w, h, scr, d.X, d.Y, d.Width, d.Height, 0x00CC0020);
                            ReleaseDC(IntPtr.Zero, scr);
                            var look = LiveLook.Table;
                            if (look != null)
                            {
                                int n = w * h;
                                if (tint == null || tint.Length < n) tint = new int[n];
                                Marshal.Copy(dib.Bits, tint, 0, n);
                                LiveLook.Apply(tint, n, look);
                                Marshal.Copy(tint, 0, dib.Bits, n);
                            }
                            total += sw.Elapsed.TotalMilliseconds;
                            GrabMs = total / ++count;
                            if (count == 60) { total = 0; count = 0; }
                            first = false;
                            IntPtr bits = dib.Bits;
                            Dispatcher.BeginInvoke(new Action(() => { try { Present(my, bits, w, h); } finally { Interlocked.Exchange(ref pending, 0); } }), DispatcherPriority.Render);
                        }
                        catch (Exception ex) { Interlocked.Exchange(ref pending, 0); Log.Write("Live preview: " + ex.Message); Thread.Sleep(1000); }
                    }
                    Thread.Sleep(Math.Max(4, (!shown ? 150 : slow ? 66 : 33) - (int)sw.ElapsedMilliseconds));
                }
            }
            finally { dib.Free(); }   // a picture still on its way checks gen first, so it never reads freed memory
        }

        void Present(int my, IntPtr bits, int w, int h)
        {
            if (!running || my != gen || bits == IntPtr.Zero) return;
            if (wb == null || wb.PixelWidth != w || wb.PixelHeight != h)
            {
                wb = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
                image.Source = wb;
                last = wb;
            }
            wb.WritePixels(new Int32Rect(0, 0, w, h), bits, w * h * 4, w * 4);
            Frames++;
        }

        void End()
        {
            running = false;
            shown = false;
            gen++;
            open.Remove(this);
            HideSovereign(false);
            if (watch != null) { watch.Stop(); watch = null; }
            if (sync != null) { sync.Stop(); sync = null; }
            EndDrag();
            thread = null;   // it sees gen change and stops on its own: nothing here waits for it
        }

        // ------------------------------------------------------------ the overlays on it
        IEnumerable<OverlayWindow> Wanted()
        {
            if (TestSource != null) return TestSource();
            return core.Overlays != null ? core.Overlays.Shown : Enumerable.Empty<OverlayWindow>();
        }

        void SyncItems()
        {
            if (!editable || double.IsNaN(stage.Width) || stage.Width <= 0) return;
            var wins = Wanted().ToList();
            foreach (var it in items.ToList())
                if (!wins.Contains(it.Win))
                {
                    stage.Children.Remove(it.Box);
                    items.Remove(it);
                    if (selected == it) { selected = null; if (dragging) { dragging = false; guides.Children.Clear(); } Fire(SelectionChanged); }
                }
            foreach (var w in wins) if (!items.Any(i => i.Win == w)) items.Add(MakeItem(w));
            foreach (var it in items) if (!(dragging && it == selected)) SetBox(it, FromWindow(it.Win));
            foreach (var it in items) Panel.SetZIndex(it.Box, wins.IndexOf(it.Win));   // stacked like the real ones
            if (Follow != null && !dragging)
            {
                var f = Follow();
                var want = f != null ? items.FirstOrDefault(i => i.Win == f) : null;
                if (want != selected) Select(want);
            }
            ((TextBlock)empty.Child).Text = EmptyText;
            empty.Visibility = items.Count == 0 && EmptyText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        Rect FromWindow(OverlayWindow w)
        {
            Rect b = OverlayScreen.Bounds;
            double sw = stage.Width, sh = stage.Height;
            return new Rect((w.Left - b.X) / b.Width * sw, (w.Top - b.Y) / b.Height * sh, w.Width / b.Width * sw, w.Height / b.Height * sh);
        }

        OverlayPlace ToPlace(Rect r) { return new OverlayPlace(r.X / stage.Width, r.Y / stage.Height, r.Width / stage.Width); }

        Item MakeItem(OverlayWindow w)
        {
            var it = new Item { Win = w };
            it.Box = new Grid { Background = Brushes.Transparent, Cursor = Cursors.SizeAll, Tag = it };
            it.Outline = new RectShape { StrokeThickness = 1, Stroke = UI.Hex("#80FFFFFF"), StrokeDashArray = new DoubleCollection { 4, 3 }, IsHitTestVisible = false, RadiusX = 2, RadiusY = 2 };
            it.Box.Children.Add(it.Outline);
            var name = new TextBlock { Text = w.Label, FontSize = 11, FontWeight = FontWeights.SemiBold, FontFamily = UI.F("UiFont") };
            name.SetResourceReference(TextBlock.ForegroundProperty, "AccentInkBrush");
            it.Chip = new Border
            {
                CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1, 6, 2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                IsHitTestVisible = false, Visibility = Visibility.Collapsed, Child = name
            };
            it.Chip.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            it.Box.Children.Add(it.Chip);
            var cursors = new[] { Cursors.SizeNWSE, Cursors.SizeNESW, Cursors.SizeNESW, Cursors.SizeNWSE };
            it.Handles = new FrameworkElement[4];
            for (int c = 0; c < 4; c++)
            {
                bool left = c % 2 == 0, top = c < 2;
                var h = new Border
                {
                    Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = Brushes.White, BorderThickness = new Thickness(1.5),
                    HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                    VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom,
                    Margin = new Thickness(left ? -5 : 0, top ? -5 : 0, left ? 0 : -5, top ? 0 : -5),
                    Cursor = cursors[c], Tag = c + 2, Visibility = Visibility.Collapsed
                };
                h.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
                it.Handles[c] = h;
                it.Box.Children.Add(h);
            }
            it.Box.MouseEnter += (s, e) => { it.Hover = true; Paint(it); };
            it.Box.MouseLeave += (s, e) => { it.Hover = false; Paint(it); };
            stage.Children.Add(it.Box);
            return it;
        }

        bool IsLocked(Item it) { return it != null && Locked != null && Locked(it.Win); }

        /// <summary>Picks up lock changes and the list without waiting for the next sync.</summary>
        public void Refresh() { SyncItems(); foreach (var it in items) Paint(it); }

        void Paint(Item it)
        {
            bool sel = it == selected, locked = IsLocked(it);
            ((TextBlock)it.Chip.Child).Text = it.Win.Label + (locked ? "  ·  locked" : "");
            it.Box.Cursor = locked ? Cursors.Arrow : Cursors.SizeAll;
            if (sel)
            {
                it.Outline.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
                it.Outline.StrokeDashArray = null;
                it.Outline.StrokeThickness = 2;
            }
            else
            {
                it.Outline.Stroke = UI.Hex(it.Hover ? "#E6FFFFFF" : "#80FFFFFF");
                it.Outline.StrokeDashArray = new DoubleCollection { 4, 3 };
                it.Outline.StrokeThickness = it.Hover ? 1.5 : 1;
            }
            foreach (var h in it.Handles) h.Visibility = sel && !locked ? Visibility.Visible : Visibility.Collapsed;
            it.Chip.Visibility = sel || it.Hover ? Visibility.Visible : Visibility.Collapsed;
        }

        void SetBox(Item it, Rect r)
        {
            if (double.IsNaN(r.Width) || r.Width <= 0) return;
            Canvas.SetLeft(it.Box, r.X);
            Canvas.SetTop(it.Box, r.Y);
            it.Box.Width = r.Width;
            it.Box.Height = r.Height;
            // the name sits just above the box; under it when the box touches the top; inside it only when neither fits
            if (r.Y >= 22) it.Chip.Margin = new Thickness(-1, -22, 0, 0);
            else if (r.Bottom + 26 <= stage.Height) it.Chip.Margin = new Thickness(-1, r.Height + 4, 0, -30);
            else it.Chip.Margin = new Thickness(4, 4, 0, 0);
        }

        static Rect BoxRect(Item it) { return new Rect(Canvas.GetLeft(it.Box), Canvas.GetTop(it.Box), it.Box.Width, it.Box.Height); }

        void Select(Item it)
        {
            if (selected == it) return;
            var old = selected;
            selected = it;
            if (old != null) Paint(old);
            if (it != null) Paint(it);
            Fire(SelectionChanged);
        }

        static void Fire(Action a) { if (a != null) a(); }

        Item HitItem(object source, out int corner)
        {
            corner = 0;
            var d = source as DependencyObject;
            while (d != null && d != stage)
            {
                var fe = d as FrameworkElement;
                if (fe != null && fe.Tag is int && corner == 0) corner = (int)fe.Tag;
                if (fe != null && fe.Tag is Item) return (Item)fe.Tag;
                d = d is Visual ? VisualTreeHelper.GetParent(d) : null;
            }
            return null;
        }

        void StageDown(object s, MouseButtonEventArgs e)
        {
            Focus();
            int corner;
            Item hit = HitItem(e.OriginalSource, out corner);
            Select(hit);
            var u = UserSelected;
            if (u != null) u(hit != null ? hit.Win : null);
            if (hit == null) return;
            e.Handled = true;
            if (IsLocked(hit)) return;
            dragMode = corner >= 2 && corner <= 5 ? corner : 1;
            dragStart = e.GetPosition(stage);
            startRect = BoxRect(hit);
            dragging = true;
            stage.CaptureMouse();
        }

        void StageRightUp(object s, MouseButtonEventArgs e)
        {
            int corner;
            Item hit = HitItem(e.OriginalSource, out corner);
            if (hit == null) return;
            Select(hit);
            var u = UserSelected;
            if (u != null) u(hit.Win);
            if (MenuRequested != null) MenuRequested(hit.Win, hit.Box);
            e.Handled = true;
        }

        void StageMove(object s, MouseEventArgs e)
        {
            if (!dragging || selected == null) return;
            Point p = e.GetPosition(stage);
            DragBy(p.X - dragStart.X, p.Y - dragStart.Y, (Keyboard.Modifiers & ModifierKeys.Alt) == 0);
        }

        void DragBy(double dx, double dy, bool snap)
        {
            double sw = stage.Width, sh = stage.Height;
            guides.Children.Clear();
            Rect r;
            if (dragMode == 1)
            {
                double x = Math.Max(0, Math.Min(sw - startRect.Width, startRect.X + dx));
                double y = Math.Max(0, Math.Min(sh - startRect.Height, startRect.Y + dy));
                if (snap)
                {
                    double gx, gy;
                    x = SnapAxis(x, startRect.Width, sw, SnapPx, out gx);
                    y = SnapAxis(y, startRect.Height, sh, SnapPx, out gy);
                    if (gx >= 0) Guide(gx, 0, gx, sh);
                    if (gy >= 0) Guide(0, gy, sw, gy);
                }
                r = new Rect(x, y, startRect.Width, startRect.Height);
            }
            else r = ResizeRect(startRect, dragMode, dx, dy, Math.Max(12, 40.0 / OverlayScreen.Bounds.Width * sw), sw, sh);
            SetBox(selected, r);
            selected.Win.PlaceAt(ToPlace(r));   // the real overlay follows as you drag
            Fire(Moved);
        }

        void EndDrag()
        {
            if (!dragging) return;
            dragging = false;
            guides.Children.Clear();
            if (stage.IsMouseCaptured) stage.ReleaseMouseCapture();
            if (selected != null) { selected.Win.Commit(ToPlace(BoxRect(selected))); Fire(Moved); }
        }

        void Guide(double x1, double y1, double x2, double y2)
        {
            var l = new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 5, 4 } };
            l.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
            guides.Children.Add(l);
        }

        void OnKey(object s, KeyEventArgs e)
        {
            if (selected == null || IsLocked(selected)) return;
            int kx = e.Key == Key.Left ? -1 : e.Key == Key.Right ? 1 : 0, ky = e.Key == Key.Up ? -1 : e.Key == Key.Down ? 1 : 0;
            if (kx == 0 && ky == 0) return;
            Nudge(kx, ky, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
            e.Handled = true;
        }

        /// <summary>One pixel of your screen at a time, ten with Shift.</summary>
        void Nudge(int kx, int ky, bool far)
        {
            double step = (far ? 10 : 1) / (OverlayScreen.Bounds.Width * OverlayScreen.Scale) * stage.Width;
            Rect r = BoxRect(selected);
            r.X = Math.Max(0, Math.Min(stage.Width - r.Width, r.X + kx * step));
            r.Y = Math.Max(0, Math.Min(stage.Height - r.Height, r.Y + ky * step));
            SetBox(selected, r);
            selected.Win.Commit(ToPlace(r));
            Fire(Moved);
        }

        // ---- for the self-test
        public void TestSync() { SyncItems(); }
        public Rect TestBox(int i) { return BoxRect(items[i]); }
        public void TestDrag(int i, int mode, double dx, double dy)
        {
            Select(items[i]);
            if (IsLocked(items[i])) return;
            dragMode = mode;
            startRect = BoxRect(items[i]);
            dragging = true;
            DragBy(dx, dy, true);
            EndDrag();
        }
        public void TestNudge(int i, int kx, int ky, bool far) { Select(items[i]); if (!IsLocked(items[i])) Nudge(kx, ky, far); }
        public int TestZ(int i) { return Panel.GetZIndex(items[i].Box); }
        public OverlayWindow TestWin(int i) { return items[i].Win; }
        public Size StageSize { get { return new Size(stage.Width, stage.Height); } }
        public int PictureWidth { get { return wb != null ? wb.PixelWidth : 0; } }
        public void TestHide(bool on) { pinHide = on; HideSovereign(on); }
        public static void TestBackIn() { StepBackIn(); }
        public static void TestBackOut() { Interlocked.Exchange(ref backUntil, 0); }
        public static bool KeysWatched { get { return keyHook != IntPtr.Zero; } }
        /// <summary>The colour of the picture at a point of the preview box.</summary>
        public Color TestPixel(double x, double y)
        {
            if (wb == null || double.IsNaN(stage.Width)) return Colors.Transparent;
            int px = (int)Math.Max(0, Math.Min(wb.PixelWidth - 1, x / stage.Width * wb.PixelWidth));
            int py = (int)Math.Max(0, Math.Min(wb.PixelHeight - 1, y / stage.Height * wb.PixelHeight));
            var b = new byte[4];
            wb.CopyPixels(new Int32Rect(px, py, 1, 1), b, 4, 0);
            return Color.FromRgb(b[2], b[1], b[0]);
        }

        /// <summary>Moves an edge or the middle of a box onto the screen's edge or middle when it's within tol.
        /// guide gets the line it snapped to, or -1.</summary>
        public static double SnapAxis(double pos, double size, double total, double tol, out double guide)
        {
            guide = -1;
            double best = double.MaxValue;
            foreach (double t in new[] { 0, total / 2, total })
                foreach (double edge in new[] { pos, pos + size / 2, pos + size })
                {
                    double d = t - edge;
                    if (Math.Abs(d) <= tol && Math.Abs(d) < Math.Abs(best)) { best = d; guide = t; }
                }
            return guide >= 0 ? pos + best : pos;
        }

        /// <summary>A box resized from one corner (2 top-left, 3 top-right, 4 bottom-left, 5 bottom-right), keeping its
        /// shape and the opposite corner where it is, and staying inside maxW x maxH.</summary>
        public static Rect ResizeRect(Rect r, int corner, double dx, double dy, double minW, double maxW, double maxH)
        {
            double a = r.Height / r.Width;
            bool left = corner == 2 || corner == 4, top = corner == 2 || corner == 3;
            // whichever way the mouse went further decides: out makes it bigger, in makes it smaller
            double gx = left ? -dx : dx, gy = (top ? -dy : dy) / a;
            double grow = Math.Abs(gx) >= Math.Abs(gy) ? gx : gy;
            double w = Math.Max(minW, r.Width + grow);
            double fx = left ? r.Right : r.Left, fy = top ? r.Bottom : r.Top;
            w = Math.Min(w, Math.Min(left ? fx : maxW - fx, (top ? fy : maxH - fy) / a));
            double h = w * a;
            return new Rect(left ? fx - w : fx, top ? fy - h : fy, w, h);
        }
    }
}
