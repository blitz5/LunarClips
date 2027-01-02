using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Sovereign
{
    /// <summary>What to record when it's only the game's window: the window itself, wherever it is and whatever covers it; the
    /// piece of the screen it sits on, for windows Windows can't hand over on their own; or black, while it can't be seen.</summary>
    class WindowTarget
    {
        public enum How { Window, Piece, Black }
        public IntPtr Hwnd;
        public How Kind;
        public int W, H;              // the inside of the window, in real pixels
        public int X, Y;              // Piece: where that is on its screen
        public DisplayInfo Screen;    // Piece: the screen it is on

        public static bool Same(WindowTarget a, WindowTarget b)
        {
            if (a == null || b == null) return a == null && b == null;
            return a.Hwnd == b.Hwnd && a.Kind == b.Kind && a.W == b.W && a.H == b.H && (a.Kind != How.Piece || (a.X == b.X && a.Y == b.Y));
        }

        [StructLayout(LayoutKind.Sequential)] internal struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);

        /// <summary>Windows tells programs scaled sizes unless they ask for real ones.</summary>
        internal static T RealPixels<T>(Func<T> f)
        {
            IntPtr old = IntPtr.Zero;
            try { old = SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch { }
            try { return f(); }
            finally { if (old != IntPtr.Zero) try { SetThreadDpiAwarenessContext(old); } catch { } }
        }

        public static bool Minimised(IntPtr h) { return IsIconic(h); }
        public static bool InFront(IntPtr h) { IntPtr f = Native.GetForegroundWindow(); return f != IntPtr.Zero && (f == h || GetAncestor(f, 3) == h); }

        /// <summary>The inside of a window in real pixels, and where that is on the desktop. Nothing while it's minimised.</summary>
        public static bool Inside(IntPtr h, out int x, out int y, out int w, out int hgt)
        {
            int[] a = RealPixels(() =>
            {
                RECT r; var p = new POINT();
                if (!IsWindow(h) || IsIconic(h) || !GetClientRect(h, out r) || !ClientToScreen(h, ref p)) return new int[4];
                return new[] { p.X, p.Y, r.Right - r.Left, r.Bottom - r.Top };
            });
            x = a[0]; y = a[1]; w = a[2]; hgt = a[3];
            return w > 0 && hgt > 0;
        }

        public static DisplayInfo ScreenOf(IntPtr h)
        {
            IntPtr m = MonitorFromWindow(h, 2);
            return Displays.List().FirstOrDefault(d => d.Monitor == m);
        }

        /// <summary>The biggest real window of a program (games also open small ones: splash screens, crash reporters), or nothing.
        /// A minimised one counts when there is no other.</summary>
        public static IntPtr Biggest(int pid)
        {
            IntPtr best = IntPtr.Zero, min = IntPtr.Zero; long size = 0;
            EnumWindows((h, l) =>
            {
                uint p; Native.GetWindowThreadProcessId(h, out p);
                if (p != pid || !IsWindowVisible(h)) return true;
                int cloaked;
                if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
                if (IsIconic(h)) { if (min == IntPtr.Zero) min = h; return true; }
                int x, y, w, hh;
                if (Inside(h, out x, out y, out w, out hh) && w >= 200 && hh >= 150 && (long)w * hh > size) { size = (long)w * hh; best = h; }
                return true;
            }, IntPtr.Zero);
            return best != IntPtr.Zero ? best : min;
        }
    }

    public partial class Engine
    {
        volatile WindowTarget window;            // what the capture running now records; null: the screen
        internal Func<IntPtr> FindGame = null;   // the self-test swaps these two
        internal Func<IntPtr, bool> IsFront = WindowTarget.InFront;
        WindowTarget seenWindow;                 // what it should record, a second ago
        IntPtr pieceFor;                         // Windows can't hand this window over (or it shows nothing new): use the screen under it
        bool pieceStill, wasFront;
        DateTime pieceSince;

        internal WindowTarget WindowNow { get { return window; } }

        /// <summary>What the "only the game's window" setting comes to right now, for the Capture page.</summary>
        public string AreaText
        {
            get
            {
                if (Cfg.CaptureArea != "game") return "";
                if (!IsRunning) return "Nothing is being recorded right now.";
                var w = window;
                if (w == null) return "Right now: the whole screen, no game is open.";
                if (w.Kind == WindowTarget.How.Black) return "Right now: black, the game can't be seen.";
                return "Right now: the game's window, " + w.W + "×" + w.H + ".";
            }
        }

        IntPtr GameWindow()
        {
            var f = FindGame;
            if (f != null) return f();
            int pid = games.RunningGamePid;
            return pid == 0 ? IntPtr.Zero : WindowTarget.Biggest(pid);
        }

        /// <summary>The window to record, or null for the whole screen (that's the setting, or no game is open).</summary>
        internal WindowTarget PickWindow(bool windowsCapture)
        {
            if (Cfg.CaptureArea != "game") return null;
            IntPtr h = GameWindow();
            if (h == IntPtr.Zero) return null;
            bool front = IsFront(h);
            // a window that stood still gets another chance once you've been away from it
            if (pieceStill && pieceFor == h && !front && (wasFront || (DateTime.UtcNow - pieceSince).TotalMinutes > 2)) pieceFor = IntPtr.Zero;
            wasFront = front;

            var t = new WindowTarget { Hwnd = h };
            int x, y, w, hh;
            if (!WindowTarget.Inside(h, out x, out y, out w, out hh))
            {
                // minimised: black, in the size it had, so what you do meanwhile stays out of the clip
                var last = window != null && window.Hwnd == h ? window : seenWindow != null && seenWindow.Hwnd == h ? seenWindow : null;
                t.Kind = WindowTarget.How.Black;
                t.W = last != null ? last.W : Display.Width; t.H = last != null ? last.H : Display.Height;
                return t;
            }
            t.W = w; t.H = hh;
            if (windowsCapture && pieceFor != h) return t;
            if (!front) { t.Kind = WindowTarget.How.Black; return t; }   // something else may be covering it
            var s = WindowTarget.ScreenOf(h);
            if (s == null) { t.Kind = WindowTarget.How.Black; return t; }
            int l = Math.Max(x, s.X), top = Math.Max(y, s.Y), r = Math.Min(x + w, s.X + s.Width), b = Math.Min(y + hh, s.Y + s.Height);
            if (r - l < 64 || b - top < 64) { t.Kind = WindowTarget.How.Black; return t; }
            t.Kind = WindowTarget.How.Piece; t.Screen = s;
            t.X = l - s.X; t.Y = top - s.Y; t.W = r - l; t.H = b - top;
            return t;
        }

        /// <summary>Once a second: a game opened or closed, was minimised, or its window changed size. True when it starts again.</summary>
        bool WindowCheck()
        {
            if (Cfg.CaptureArea != "game" || Saving) return false;
            var now = window;
            double idle = (DateTime.UtcNow - new DateTime(Interlocked.Read(ref lastAdvanceTicks), DateTimeKind.Utc)).TotalSeconds;
            if (now != null && now.Kind == WindowTarget.How.Window && idle > 4 && (DateTime.UtcNow - StartedUtc).TotalSeconds > 6)
            {
                Log.Write("The game's window shows nothing new: recording that part of the screen while it's in front");
                WindowFailed(now.Hwnd, true);
            }
            var to = PickWindow(PickWindowsCapture(Display));
            if (WindowTarget.Same(to, now)) { seenWindow = to; return false; }
            bool sure = WindowTarget.Same(to, seenWindow) || (to != null && to.Kind == WindowTarget.How.Black);   // still being resized or opening: once more
            seenWindow = to;
            if (!sure) return false;
            Log.Write("Now recording " + (to == null ? "the whole screen" : to.Kind == WindowTarget.How.Black ? "black (the game can't be seen)" : "the game's window, " + to.W + "x" + to.H + (to.Kind == WindowTarget.How.Piece ? " (its part of the screen)" : "")));
            EaseRestart();
            return true;
        }

        void WindowFailed(IntPtr h, bool still) { pieceFor = h; pieceStill = still; pieceSince = DateTime.UtcNow; wasFront = IsFront(h); }

        /// <summary>The size a clip gets: the chosen resolution, never more than what is recorded, always even.</summary>
        internal int[] OutSize(WindowTarget t, DisplayInfo d)
        {
            int w = t != null ? t.W : d != null ? d.Width : 1920, h = t != null ? t.H : d != null ? d.Height : 1080;   // no screen picked yet: a usual one
            double k = Cfg.Height > 0 && Cfg.Height < h ? Cfg.Height / (double)h : 1;
            if (t != null && w * k > 4096) k = 4096.0 / w;   // the most H.264 encoders take
            if (k == 1) return new[] { w / 2 * 2, h / 2 * 2 };
            return new[] { (int)Math.Round(w * k / 2) * 2, (int)Math.Round(h * k / 2) * 2 };
        }

        string WindowGraph(string pipeline, WindowTarget t, bool windowsCapture)
        {
            string[] p = pipeline.Split(':');
            int[] o = OutSize(t, Display);
            var g = new StringBuilder();
            string yuv = p[0] == "x264" ? "yuv420p" : "nv12";
            if (t.Kind == WindowTarget.How.Black)
                return g.Append("color=c=black:s=").Append(o[0]).Append('x').Append(o[1]).Append(":r=").Append(TargetFps).Append(",format=").Append(yuv)
                    .Append(",setparams=range=tv:color_primaries=bt709:color_trc=iec61966-2-1:colorspace=bt470bg,realtime").ToString();   // labelled like the real picture, so both fit in one clip
            bool small = o[0] != t.W / 2 * 2 || o[1] != t.H / 2 * 2;
            if (windowsCapture)
            {
                g.Append("gfxcapture=");
                if (t.Kind == WindowTarget.How.Window) g.Append("hwnd=").Append(t.Hwnd.ToInt64() & 0xFFFFFFFFL);
                else g.Append("hmonitor=").Append(t.Screen.Monitor.ToInt64() & 0xFFFFFFFFL).Append(":crop_left=").Append(t.X).Append(":crop_top=").Append(t.Y)
                    .Append(":crop_right=").Append(Math.Max(0, t.Screen.Width - t.X - t.W)).Append(":crop_bottom=").Append(Math.Max(0, t.Screen.Height - t.Y - t.H));
                // the card itself fits the window into the clip's size; bars only while it changes shape
                g.Append(":width=").Append(o[0]).Append(":height=").Append(o[1]).Append(":resize_mode=scale_aspect:scale_mode=").Append(Cfg.ScaleFilter == "bilinear" ? "bilinear" : "bicubic");
                g.Append(":max_framerate=").Append(Math.Max(Math.Max(240, TargetFps), 2 * Math.Max(Display.Hz, t.Screen != null ? t.Screen.Hz : 0))).Append(":capture_cursor=").Append(Cfg.CaptureCursor ? 1 : 0);
                small = false;
            }
            else
                g.Append("ddagrab=output_idx=").Append(t.Screen.OutputIndex).Append(":framerate=").Append(TargetFps).Append(":draw_mouse=").Append(Cfg.CaptureCursor ? 1 : 0)
                    .Append(":offset_x=").Append(t.X).Append(":offset_y=").Append(t.Y).Append(":video_size=").Append(t.W / 2 * 2).Append('x').Append(t.H / 2 * 2);
            string mode = small ? "dl" : p[1];
            if (mode == "map") g.Append(",hwmap=derive_device=qsv,format=qsv");
            else if (mode == "dl")
            {
                g.Append(",hwdownload,format=bgra");
                if (small) g.Append(",scale=").Append(o[0]).Append(':').Append(o[1]).Append(":flags=").Append(Cfg.ScaleFilter);
                g.Append(",format=").Append(yuv);
            }
            return g.ToString();
        }
    }
}
