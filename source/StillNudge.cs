using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Sovereign
{
    /// <summary>Windows' own screen capture only hands over a picture when something on the screen changes. On a perfectly
    /// still screen the recording would stand still too, so while that's the case this blinks one pixel in the corner,
    /// at 1/255 strength (you can't see it), about ten times a second. While anything moves, a game above all, there is no
    /// window at all.</summary>
    sealed class StillNudge : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateWindowExW(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern bool PeekMessageW(out MSG m, IntPtr h, uint min, uint max, uint remove);
        [DllImport("user32.dll")] static extern IntPtr DispatchMessageW(ref MSG m);

        const int StillMs = 400;     // no new picture for this long: the screen is still
        const int BurstMs = 2000;    // then nudge for this long before looking again

        readonly Func<double> sinceLast;      // ms since the recording last moved on; negative: nothing to do
        readonly Func<DisplayInfo> where;
        readonly Thread thread;
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        long blinks;

        /// <summary>How many times it has blinked (for the self-test).</summary>
        public long Blinks { get { return Interlocked.Read(ref blinks); } }

        public StillNudge(Func<double> sinceLast, Func<DisplayInfo> where)
        {
            this.sinceLast = sinceLast; this.where = where;
            thread = new Thread(Run) { IsBackground = true, Name = "Still screen" };
            thread.Start();
        }

        void Run()
        {
            IntPtr w = IntPtr.Zero;
            bool shown = false;
            var until = DateTime.MinValue;
            try
            {
                while (!stop.WaitOne(100))
                {
                    MSG m;
                    while (PeekMessageW(out m, IntPtr.Zero, 0, 0, 1)) DispatchMessageW(ref m);
                    double ms = sinceLast();
                    if (ms >= StillMs) until = DateTime.UtcNow.AddMilliseconds(BurstMs);
                    if (ms >= 0 && DateTime.UtcNow < until)
                    {
                        var d = where();
                        if (d == null) continue;
                        if (w == IntPtr.Zero)
                        {
                            // layered, click-through, never active, on top, not in Alt+Tab
                            w = CreateWindowExW(0x80000 | 0x20 | 0x08000000 | 0x8 | 0x80, "STATIC", "", 0x80000000, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                            if (w == IntPtr.Zero) { Log.Write("Still screen: no window (" + Marshal.GetLastWin32Error() + ")"); return; }
                            SetLayeredWindowAttributes(w, 0, 1, 2);
                        }
                        shown = !shown;
                        if (shown) SetWindowPos(w, new IntPtr(-1), d.X + d.Width - 1, d.Y + d.Height - 1, 1, 1, 0x0010 | 0x0040);
                        else SetWindowPos(w, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0080);
                        Interlocked.Increment(ref blinks);
                    }
                    else if (w != IntPtr.Zero) { DestroyWindow(w); w = IntPtr.Zero; shown = false; }
                }
            }
            catch (Exception ex) { Log.Write("Still screen error: " + ex.Message); }
            finally { if (w != IntPtr.Zero) DestroyWindow(w); }
        }

        public void Dispose() { stop.Set(); }
    }
}
