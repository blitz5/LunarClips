using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Sovereign
{
    /// <summary>One reading of the performance numbers. -1 means Sovereign can't tell (yet).</summary>
    public class StatsReading
    {
        public double Fps = -1, Cpu = -1, Gpu = -1, VramGb = -1, RamGb = -1, RamTotalGb = -1;
        public int PingMs = -1;
        public bool PingLost;

        public StatsReading Copy() { return (StatsReading)MemberwiseClone(); }
    }

    /// <summary>Reads how hard your PC is working, once a second, on background threads, only while the performance
    /// overlay is on. All of it comes from Windows itself: nothing is installed and nothing leaves your PC, apart from
    /// the ping, which only goes to an address you type in.</summary>
    public sealed class StatsMonitor : IDisposable
    {
        readonly object gate = new object();
        readonly StatsReading now = new StatsReading();
        readonly int output;
        volatile bool running;
        volatile string pingHost = "";
        Thread main, frames, pinger;
        public string FpsProblem = "";   // why there's no FPS, if there isn't
        public TimeSpan MainCpu, FramesCpu, PingCpu;   // processor time each part has used so far (for the self-test)

        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
        [DllImport("kernel32.dll")] static extern bool GetThreadTimes(IntPtr thread, out long created, out long exited, out long kernel, out long user);

        static TimeSpan ThreadTime()
        {
            long c, e, k, u;
            return GetThreadTimes(GetCurrentThread(), out c, out e, out k, out u) ? TimeSpan.FromTicks(k + u) : TimeSpan.Zero;
        }

        public StatsMonitor(int outputIndex) { output = outputIndex; }

        public int Output { get { return output; } }

        public string PingHost
        {
            get { return pingHost; }
            set { pingHost = (value ?? "").Trim(); }
        }

        public StatsReading Read() { lock (gate) return now.Copy(); }

        public void Start()
        {
            if (running) return;
            running = true;
            main = new Thread(MainLoop) { IsBackground = true, Name = "Stats", Priority = ThreadPriority.BelowNormal };
            frames = new Thread(FrameLoop) { IsBackground = true, Name = "Stats FPS", Priority = ThreadPriority.BelowNormal };
            pinger = new Thread(PingLoop) { IsBackground = true, Name = "Stats ping", Priority = ThreadPriority.BelowNormal };
            main.Start();
            frames.Start();
            pinger.Start();
        }

        public void Dispose() { running = false; }

        bool Nap(int ms)
        {
            for (int t = 0; t < ms && running; t += 50) Thread.Sleep(Math.Min(50, ms - t));
            return running;
        }

        // ------------------------------------------------------------ processor, memory, graphics card
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        [StructLayout(LayoutKind.Sequential)]
        class MEMORYSTATUSEX
        {
            public uint dwLength = 64, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX m);

        /// <summary>Now and then Windows has no reading for one second. The last one stays for up to three of those, so the
        /// number doesn't flicker to a dash; after that it's a dash.</summary>
        internal sealed class Held
        {
            double last = -1; int missed;
            public double Take(double v)
            {
                if (v >= 0) { last = v; missed = 0; }
                else if (++missed > 3) last = -1;
                return last;
            }
        }

        void MainLoop()
        {
            Held heldLoad = new Held(), heldVram = new Held();
            long idle0 = 0, total0 = 0;
            GpuQuery gpu = null, next = null;
            var sw = Stopwatch.StartNew();
            try
            {
                while (running)
                {
                    long started = sw.ElapsedMilliseconds;
                    double cpu = -1, ramGb = -1, ramTotal = -1, gpuLoad = -1, vram = -1;
                    long idle, kernel, user;
                    if (GetSystemTimes(out idle, out kernel, out user))
                    {
                        long total = kernel + user;   // kernel time includes the idle time
                        if (total0 > 0 && total > total0) cpu = Math.Max(0, Math.Min(100, 100.0 * (1 - (double)(idle - idle0) / (total - total0))));
                        idle0 = idle; total0 = total;
                    }
                    var m = new MEMORYSTATUSEX();
                    if (GlobalMemoryStatusEx(m))
                    {
                        ramTotal = m.ullTotalPhys / 1073741824.0;
                        ramGb = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0;
                    }
                    try
                    {
                        // which programs use the graphics card changes as games start and stop: a fresh query every
                        // 10 s picks them up. It's made a second early, so its first (empty) reading is never shown.
                        if (gpu == null) gpu = GpuQuery.Make();
                        else if (next != null) { gpu.Dispose(); gpu = next; next = null; }
                        if (gpu.Read(out gpuLoad, out vram) && next == null && (DateTime.UtcNow - gpu.Made).TotalSeconds >= 10) next = GpuQuery.Make();
                    }
                    catch (Exception ex) { Log.Write("Stats GPU: " + ex.Message); }
                    lock (gate)
                    {
                        now.Cpu = cpu; now.RamGb = ramGb; now.RamTotalGb = ramTotal; now.Gpu = heldLoad.Take(gpuLoad); now.VramGb = heldVram.Take(vram);
                    }
                    MainCpu = ThreadTime();
                    long left = 1000 - (sw.ElapsedMilliseconds - started);
                    if (!Nap((int)Math.Max(50, left))) break;
                }
            }
            catch (Exception ex) { Log.Write("Stats: " + ex.Message); }
            finally
            {
                if (gpu != null) gpu.Dispose();
                if (next != null) next.Dispose();
            }
        }


        /// <summary>The graphics card's own counters, as Task Manager shows them: how busy its 3D part is (the busiest
        /// card if you have two) and how much of its memory is in use.</summary>
        sealed class GpuQuery : IDisposable
        {
            [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQueryW(string source, IntPtr user, out IntPtr query);
            [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
            [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr query);
            [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, out uint count, IntPtr buffer);
            [DllImport("pdh.dll")] static extern int PdhCloseQuery(IntPtr query);
            const uint Double = 0x200, NoCap = 0x8000;
            const int MoreData = unchecked((int)0x800007D2);
            static readonly Regex Luid = new Regex(@"luid_0x[0-9a-fA-F]+_0x[0-9a-fA-F]+", RegexOptions.Compiled);

            IntPtr q, util, mem;
            public DateTime Made;

            public static GpuQuery Make()
            {
                var g = new GpuQuery { Made = DateTime.UtcNow };
                if (PdhOpenQueryW(null, IntPtr.Zero, out g.q) != 0) { g.q = IntPtr.Zero; return g; }
                if (PdhAddEnglishCounterW(g.q, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out g.util) != 0) g.util = IntPtr.Zero;
                if (PdhAddEnglishCounterW(g.q, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out g.mem) != 0) g.mem = IntPtr.Zero;
                PdhCollectQueryData(g.q);
                return g;
            }

            /// <summary>Takes a reading. False if there isn't one this time (the first, or no counters).</summary>
            public bool Read(out double load, out double vramGb)
            {
                load = -1; vramGb = -1;
                if (q == IntPtr.Zero || PdhCollectQueryData(q) != 0) return false;
                var perCard = new Dictionary<string, double>();
                foreach (var kv in Values(util))
                {
                    var mm = Luid.Match(kv.Key);
                    string card = mm.Success ? mm.Value : "";
                    double v; perCard.TryGetValue(card, out v);
                    perCard[card] = v + kv.Value;
                }
                if (perCard.Count > 0) load = Math.Max(0, Math.Min(100, perCard.Values.Max()));
                var used = Values(mem);
                if (used.Count > 0) vramGb = used.Max(kv => kv.Value) / 1073741824.0;
                return util != IntPtr.Zero;
            }

            static List<KeyValuePair<string, double>> Values(IntPtr counter)
            {
                var list = new List<KeyValuePair<string, double>>();
                if (counter == IntPtr.Zero) return list;
                uint size = 0, count;
                if (PdhGetFormattedCounterArrayW(counter, Double | NoCap, ref size, out count, IntPtr.Zero) != MoreData || size == 0) return list;
                IntPtr buf = Marshal.AllocHGlobal((int)size);
                try
                {
                    if (PdhGetFormattedCounterArrayW(counter, Double | NoCap, ref size, out count, buf) != 0) return list;
                    int item = IntPtr.Size + 16;   // its name, then its status (padded to 8) and its value
                    for (int i = 0; i < count; i++)
                    {
                        IntPtr p = IntPtr.Add(buf, i * item);
                        int status = Marshal.ReadInt32(p, IntPtr.Size);
                        if (status != 0 && status != 1) continue;   // valid, or new and valid
                        string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(p)) ?? "";
                        list.Add(new KeyValuePair<string, double>(name, BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p, IntPtr.Size + 8))));
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
                return list;
            }

            public void Dispose()
            {
                if (q != IntPtr.Zero) { PdhCloseQuery(q); q = IntPtr.Zero; }
            }
        }

        // ------------------------------------------------------------ frames on the screen
        /// <summary>Counts the frames the screen Sovereign records shows each second, with Windows' desktop duplication (the
        /// way ffmpeg's ddagrab records it). Sovereign never copies the picture: it only counts the updates. That's the FPS
        /// you see, so it tops out at your screen's refresh rate.</summary>
        void FrameLoop()
        {
            var sw = Stopwatch.StartNew();
            IntPtr dup = IntPtr.Zero, device = IntPtr.Zero;
            ScreenFrames.AcquireFn acquire = null;
            ScreenFrames.ReleaseFn release = null;
            long count = 0, since = 0;
            try
            {
                while (running)
                {
                    if (dup == IntPtr.Zero)
                    {
                        string why;
                        if (!ScreenFrames.Open(output, out device, out dup, out why))
                        {
                            FpsProblem = why;
                            lock (gate) now.Fps = -1;
                            if (!Nap(3000)) break;
                            continue;
                        }
                        FpsProblem = "";
                        acquire = ScreenFrames.Method<ScreenFrames.AcquireFn>(dup, 8);
                        release = ScreenFrames.Method<ScreenFrames.ReleaseFn>(dup, 14);
                        count = 0;
                        since = sw.ElapsedMilliseconds;
                    }
                    ScreenFrames.FrameInfo info;
                    IntPtr res;
                    int hr = acquire(dup, 100, out info, out res);
                    if (hr == 0)
                    {
                        if (info.LastPresentTime != 0) count += info.AccumulatedFrames;   // zero: only the pointer moved
                        if (res != IntPtr.Zero) Marshal.Release(res);
                        release(dup);
                        // Windows adds up the frames in between, so looking about 40 times a second still counts every
                        // one of them, for a fraction of the processor time
                        Thread.Sleep(25);
                    }
                    else if (hr != ScreenFrames.WaitTimeout)
                    {
                        // the screen changed (resolution, a game going fullscreen, the lock screen): start again
                        ScreenFrames.Close(ref device, ref dup);
                        lock (gate) now.Fps = -1;
                        if (!Nap(250)) break;
                        continue;
                    }
                    long ms = sw.ElapsedMilliseconds;
                    if (ms - since >= 1000)
                    {
                        lock (gate) now.Fps = count * 1000.0 / (ms - since);
                        FramesCpu = ThreadTime();
                        count = 0;
                        since = ms;
                    }
                }
            }
            catch (Exception ex) { FpsProblem = ex.Message; Log.Write("Stats FPS: " + ex.Message); }
            finally { ScreenFrames.Close(ref device, ref dup); }
        }

        // ------------------------------------------------------------ ping
        void PingLoop()
        {
            try
            {
                using (var p = new Ping())
                {
                    var sw = Stopwatch.StartNew();
                    while (running)
                    {
                        long started = sw.ElapsedMilliseconds;
                        string host = pingHost;
                        int ms = -1;
                        bool lost = false;
                        if (host.Length > 0)
                        {
                            try
                            {
                                var reply = p.Send(host, 1500);
                                if (reply.Status == IPStatus.Success) ms = (int)reply.RoundtripTime; else lost = true;
                            }
                            catch { lost = true; }
                        }
                        lock (gate) { now.PingMs = ms; now.PingLost = lost; }
                        PingCpu = ThreadTime();
                        if (!Nap((int)Math.Max(50, 1000 - (sw.ElapsedMilliseconds - started)))) break;
                    }
                }
            }
            catch (Exception ex) { Log.Write("Stats ping: " + ex.Message); }
        }
    }

    /// <summary>Desktop duplication, only as far as counting frames needs it.</summary>
    static class ScreenFrames
    {
        [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);
        [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr levels, uint levelCount, uint sdk, out IntPtr device, out int level, out IntPtr context);

        public const int WaitTimeout = unchecked((int)0x887A0027);
        static Guid Factory1 = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        static Guid Output1 = new Guid("00cddea8-939b-4b83-a340-a685226666cc");

        [StructLayout(LayoutKind.Sequential)]
        public struct FrameInfo
        {
            public long LastPresentTime, LastMouseUpdateTime;
            public uint AccumulatedFrames;
            public int RectsCoalesced, ProtectedContentMaskedOut, PointerX, PointerY, PointerVisible;
            public uint TotalMetadataBufferSize, PointerShapeBufferSize;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate int EnumFn(IntPtr self, uint index, out IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate int DuplicateFn(IntPtr self, IntPtr device, out IntPtr dup);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate int AcquireFn(IntPtr self, uint timeoutMs, out FrameInfo info, out IntPtr resource);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate int ReleaseFn(IntPtr self);

        public static T Method<T>(IntPtr obj, int slot) where T : class
        {
            IntPtr table = Marshal.ReadIntPtr(obj);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table, slot * IntPtr.Size), typeof(T));
        }

        /// <summary>Starts counting the frames of one output of the main graphics card (the one ffmpeg's ddagrab records).</summary>
        public static bool Open(int outputIndex, out IntPtr device, out IntPtr dup, out string why)
        {
            device = IntPtr.Zero; dup = IntPtr.Zero; why = "";
            IntPtr factory = IntPtr.Zero, adapter = IntPtr.Zero, output = IntPtr.Zero, output1 = IntPtr.Zero, context = IntPtr.Zero;
            try
            {
                int hr = CreateDXGIFactory1(ref Factory1, out factory);
                if (hr != 0) { why = "Windows' graphics didn't start (" + Hex(hr) + ")"; return false; }
                hr = Method<EnumFn>(factory, 7)(factory, 0, out adapter);   // IDXGIFactory::EnumAdapters
                if (hr != 0) { why = "No graphics card found (" + Hex(hr) + ")"; return false; }
                hr = Method<EnumFn>(adapter, 7)(adapter, (uint)Math.Max(0, outputIndex), out output);   // IDXGIAdapter::EnumOutputs
                if (hr != 0) { why = "The screen Sovereign records isn't there (" + Hex(hr) + ")"; return false; }
                hr = Marshal.QueryInterface(output, ref Output1, out output1);
                if (hr != 0) { why = "This version of Windows can't count frames (" + Hex(hr) + ")"; return false; }
                int level;
                hr = D3D11CreateDevice(adapter, 0, IntPtr.Zero, 0, IntPtr.Zero, 0, 7, out device, out level, out context);
                if (hr != 0) { why = "The graphics card didn't start (" + Hex(hr) + ")"; return false; }
                hr = Method<DuplicateFn>(output1, 22)(output1, device, out dup);   // IDXGIOutput1::DuplicateOutput
                if (hr != 0)
                {
                    dup = IntPtr.Zero;
                    why = hr == unchecked((int)0x887A0022) ? "Too many programs are watching the screen right now"
                        : hr == unchecked((int)0x80070005) ? "Windows doesn't allow it on this screen right now (the lock screen or a UAC prompt)"
                        : "Windows didn't let Sovereign count frames (" + Hex(hr) + ")";
                    return false;
                }
                return true;
            }
            catch (Exception ex) { why = ex.Message; return false; }
            finally
            {
                foreach (IntPtr p in new[] { context, output1, output, adapter, factory }) if (p != IntPtr.Zero) Marshal.Release(p);
                if (dup == IntPtr.Zero && device != IntPtr.Zero) { Marshal.Release(device); device = IntPtr.Zero; }
            }
        }

        public static void Close(ref IntPtr device, ref IntPtr dup)
        {
            if (dup != IntPtr.Zero) { Marshal.Release(dup); dup = IntPtr.Zero; }
            if (device != IntPtr.Zero) { Marshal.Release(device); device = IntPtr.Zero; }
        }

        static string Hex(int hr) { return "0x" + hr.ToString("X8"); }
    }

    /// <summary>The performance overlay: the numbers you picked, in a row or a list. Every number has a fixed width,
    /// so the box never changes size or jumps around as they change.</summary>
    class StatsVisual : Border
    {
        public static readonly string[][] Items =
        {
            new[] { "fps", "FPS", "Frames on your screen each second" },
            new[] { "cpu", "CPU", "How busy the processor is" },
            new[] { "gpu", "GPU", "How busy the graphics card is" },
            new[] { "vram", "VRAM", "Graphics card memory in use" },
            new[] { "ram", "RAM", "Memory in use" },
            new[] { "ping", "PING", "How long an address you choose takes to answer" },
            new[] { "time", "TIME", "The time of day" },
        };

        public const string DefaultShow = "fps,cpu,gpu";
        /// <summary>How wide the plain look is with its three numbers, next to the box with four it used to come as.</summary>
        internal const double PlainToBox = 0.75;
        static readonly string[] PlainOrder = { "fps", "gpu", "cpu", "vram", "ram", "ping", "time" };
        readonly bool plain;

        /// <summary>The overlay as it's set up.</summary>
        public static StatsVisual Of(AppSettings S, Color accent)
        {
            if (S.StatsLook == "plain") return new StatsVisual(S.StatsShow, S.OneColour ? accent : Color.FromRgb(0xE2, 0xE2, 0xE2));
            return new StatsVisual(S.StatsShow, S.StatsLayout == "list", S.StatsPlate, accent);
        }
        /// <summary>Changes whenever the overlay has to be made again.</summary>
        public static string SigOf(AppSettings S, Color accent) { return S.StatsLook + "|" + S.StatsShow + "|" + S.StatsLayout + "|" + S.StatsPlate + "|" + S.OneColour + "|" + accent; }

        /// <summary>The plain look: one line of text and nothing behind it, only a thin dark edge so it can be read on a bright game.</summary>
        public StatsVisual(string show, Color label)
        {
            plain = true;
            var picked = Parse(show);
            keys = PlainOrder.Where(picked.Contains).ToList();
            if (keys.Count == 0) keys.Add("fps");
            var font = UI.F("UiFont");
            var labelBrush = new SolidColorBrush(label); labelBrush.Freeze();
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < keys.Count; i++)
            {
                string k = keys[i];
                line.Children.Add(new TextBlock { Text = Items.First(x => x[0] == k)[1], FontFamily = font, FontSize = 19, Foreground = labelBrush, Margin = new Thickness(i == 0 ? 0 : 13, 0, 8, 0) });
                var value = new TextBlock { FontFamily = font, FontSize = 19, FontWeight = FontWeights.Bold, Foreground = Brushes.White, TextAlignment = TextAlignment.Right };
                value.Width = Math.Ceiling(Widest(k).Concat(new[] { "N/A" }).Select(s => TextWidth(s, value)).Max()) + 1;
                values[k] = value;
                line.Children.Add(value);
            }
            Child = line;
            Padding = new Thickness(5, 3, 5, 4);
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 3, ShadowDepth = 0, Opacity = 0.9, Color = Colors.Black };
            Show(new StatsReading());
            Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Width = Math.Ceiling(DesiredSize.Width);
            Height = Math.Ceiling(DesiredSize.Height);
        }
        readonly Dictionary<string, TextBlock> values = new Dictionary<string, TextBlock>();
        readonly List<string> keys;

        public static List<string> Parse(string show)
        {
            var want = (show ?? "").Split(',').Select(x => x.Trim()).ToList();
            return Items.Select(i => i[0]).Where(want.Contains).ToList();
        }

        public StatsVisual(string show, bool list, bool plate, Color accent)
        {
            keys = Parse(show);
            if (keys.Count == 0) keys.Add("fps");
            var font = UI.F("UiFont");
            var labelBrush = new SolidColorBrush(accent);
            var grid = new Grid();
            for (int i = 0; i < keys.Count; i++)
            {
                string k = keys[i];
                var label = new TextBlock { Text = Items.First(x => x[0] == k)[1], FontFamily = font, FontSize = 12, FontWeight = FontWeights.Bold, Foreground = labelBrush, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 7, 0) };
                var value = new TextBlock { Text = "—", FontFamily = font, FontSize = 19, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextAlignment = list ? TextAlignment.Right : TextAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
                value.Width = Math.Ceiling(Widest(k).Select(s => TextWidth(s, value)).Max()) + 1;
                values[k] = value;
                if (list)
                {
                    if (i == 0) { grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); }
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    Grid.SetRow(label, i); Grid.SetRow(value, i); Grid.SetColumn(value, 1);
                    label.Margin = new Thickness(0, 2, 14, 0);
                    if (i > 0) { label.Margin = new Thickness(0, 4, 14, 0); value.Margin = new Thickness(0, 2, 0, 0); }
                    grid.Children.Add(label);
                    grid.Children.Add(value);
                }
                else
                {
                    var cell = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(i == 0 ? 0 : 16, 0, 0, 0) };
                    cell.Children.Add(label);
                    cell.Children.Add(value);
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    Grid.SetColumn(cell, i);
                    grid.Children.Add(cell);
                }
            }
            Child = grid;
            Padding = list ? new Thickness(14, 9, 14, 10) : new Thickness(14, 7, 14, 8);
            CornerRadius = new CornerRadius(10);
            if (plate)
            {
                Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x0C, 0x0C, 0x0E));
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
                BorderThickness = new Thickness(1);
            }
            else
            {
                // no plate: a soft dark edge keeps the numbers readable on a bright game
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 0, Opacity = 1, Color = Colors.Black };
            }
            Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Width = Math.Ceiling(DesiredSize.Width);
            Height = Math.Ceiling(DesiredSize.Height);
        }

        public IList<string> Keys { get { return keys; } }

        /// <summary>The widest each number can get, so its space is fixed.</summary>
        static IEnumerable<string> Widest(string k)
        {
            switch (k)
            {
                case "fps": return new[] { "000", "—" };
                case "cpu": case "gpu": return new[] { "100%", "—" };
                case "vram": case "ram": return new[] { "00.0 GB", "000 GB" };
                case "ping": return new[] { "000 ms", "Lost" };
                default: return new[] { new DateTime(2000, 1, 1, 10, 58, 0).ToString("t"), new DateTime(2000, 1, 1, 23, 58, 0).ToString("t") };
            }
        }

        static double TextWidth(string s, TextBlock like)
        {
            var t = new TextBlock { Text = s, FontFamily = like.FontFamily, FontSize = like.FontSize, FontWeight = like.FontWeight };
            t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return t.DesiredSize.Width;
        }

        /// <summary>How a number reads on the overlay.</summary>
        public static string Text(string k, StatsReading r)
        {
            switch (k)
            {
                case "fps": return r.Fps < 0 ? "—" : Math.Min(999, Math.Round(r.Fps)).ToString(CultureInfo.InvariantCulture);
                case "cpu": return r.Cpu < 0 ? "—" : Math.Round(r.Cpu) + "%";
                case "gpu": return r.Gpu < 0 ? "—" : Math.Round(r.Gpu) + "%";
                case "vram": return Gb(r.VramGb);
                case "ram": return Gb(r.RamGb);
                case "ping": return r.PingLost ? "Lost" : r.PingMs < 0 ? "—" : Math.Min(999, r.PingMs) + " ms";
                case "time": return DateTime.Now.ToString("t");
            }
            return "";
        }

        static string Gb(double gb)
        {
            if (gb < 0) return "—";
            return gb >= 99.95 ? Math.Min(999, Math.Round(gb)) + " GB" : gb.ToString("0.0", CultureInfo.CurrentCulture) + " GB";
        }

        public void Show(StatsReading r)
        {
            foreach (var kv in values)
            {
                string t = Reads(kv.Key, r);
                if (kv.Value.Text != t) kv.Value.Text = t;
            }
        }

        /// <summary>True if every number of this reading fits its space (for the self-test).</summary>
        public bool Fits(StatsReading r)
        {
            return values.All(kv => TextWidth(Reads(kv.Key, r), kv.Value) <= kv.Value.Width + 0.01);
        }

        string Reads(string k, StatsReading r) { string t = Text(k, r); return plain && t == "—" ? "N/A" : t; }

        public string ValueText(string k) { TextBlock t; return values.TryGetValue(k, out t) ? t.Text : null; }
    }

    partial class MainWindow
    {
        /// <summary>The performance overlay's properties: which numbers, in a row or a list, on a background or not, and
        /// the address for the ping.</summary>
        void StatsProperties(StackPanel body, Action apply)
        {
            var S = core.S;
            var ov = core.Overlays;
            var shown = StatsVisual.Parse(S.StatsShow);
            // more or fewer numbers, or the other look: it grows or shrinks, the text stays the same size
            Action<Action> change = what =>
            {
                double was = StatsVisual.Of(S, core.AccentColor).Width;
                what();
                if (S.StatsPlace.Length > 0)
                {
                    var p = OverlayPlace.Parse(S.StatsPlace, ov.DefaultStats());
                    p.W *= StatsVisual.Of(S, core.AccentColor).Width / was;
                    S.StatsPlace = p.Clamped().ToString();
                }
                apply();
            };
            var chips = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, MaxWidth = 380 };
            foreach (var it in StatsVisual.Items)
            {
                string k = it[0];
                bool on = shown.Contains(k);
                chips.Children.Add(StatChip(it[1], it[2], on, () =>
                {
                    var now = StatsVisual.Parse(S.StatsShow);
                    if (now.Contains(k)) { if (now.Count == 1) return; now.Remove(k); } else now.Add(k);
                    change(() => S.StatsShow = string.Join(",", StatsVisual.Items.Select(x => x[0]).Where(now.Contains)));
                    Reload();
                }));
            }
            body.Children.Add(UI.Row("What to show", null, chips));
            body.Children.Add(UI.Row("Look", null, UI.Segmented(new[] { new[] { "plain", "Plain" }, new[] { "box", "Box" } }, S.StatsLook, v => { change(() => S.StatsLook = v); Reload(); })));
            if (S.StatsLook == "box") body.Children.Add(UI.Row("Layout", null, UI.Segmented(new[] { new[] { "row", "In a row" }, new[] { "list", "In a list" } }, S.StatsLayout, v => change(() => S.StatsLayout = v))));
            if (S.StatsLook == "box") body.Children.Add(UI.Row("Background", null, UI.Toggle(S.StatsPlate, v => { S.StatsPlate = v; apply(); })));
            if (shown.Contains("fps"))
            {
                var mon = ov.Stats;
                string problem = mon != null ? mon.FpsProblem : "";
                if (problem.Length > 0)
                {
                    var r = UI.Row("FPS", "Not available right now: " + problem + ".", null);
                    UI.RowDesc(r).Foreground = UI.B("WarnBrush");
                    body.Children.Add(r);
                }
            }
            if (shown.Contains("ping"))
            {
                var host = UI.Input(S.StatsPingHost, v => { S.StatsPingHost = v.Trim(); Changed(); if (ov.Stats != null) ov.Stats.PingHost = S.StatsPingHost; }, 220);
                body.Children.Add(UI.Row("Ping address", "?Pinged once a second while Ping is shown", UI.WithPlaceholder(host, "Like 1.1.1.1")));
            }
        }

        /// <summary>A small pill you click to turn something on or off.</summary>
        Border StatChip(string text, string tip, bool on, Action click)
        {
            var t = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, FontFamily = UI.F("UiFont") };
            var b = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(11, 5, 11, 6), Margin = new Thickness(6, 3, 0, 3), BorderThickness = new Thickness(1), Child = t, Cursor = Cursors.Hand, ToolTip = tip };
            if (on)
            {
                b.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
                b.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
                t.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            }
            else
            {
                b.Background = UI.B("InputBrush");
                b.BorderBrush = UI.B("LineBrush");
                t.Foreground = UI.B("DimBrush");
            }
            b.MouseLeftButtonUp += (s, e) => click();
            return b;
        }
    }
}
