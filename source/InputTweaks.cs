using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Sovereign
{
    /// <summary>
    /// Windows' own mouse and keyboard settings, read and changed through the same call Windows' Settings uses, so they
    /// count at once and stay after a restart. What one was before its first change is kept, to put it back.
    /// Values are text: whole numbers with spaces between them, exactly as Windows gives them.
    /// </summary>
    static class InputTweaks
    {
        [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfo(uint action, uint param, IntPtr data, uint flags);
        [DllImport("user32.dll")] static extern uint GetDoubleClickTime();
        const uint KeepAndTell = 3;     // in the registry too, and every app hears of it

        /// <summary>Tests, sheets and snapshots: made-up values instead of this PC's.</summary>
        internal static Dictionary<string, string> Test;
        static readonly object gate = new object();

        public static readonly string[] Mouse = { "accel", "speed", "scroll", "double", "usb", "windowed", "menu" }, Keys = { "delay", "rate", "filter", "popups", "usb" };
        public const string AccelOn = "6 10 1", AccelOff = "0 0 0";

        static int[] Ints(uint action, int count, int first)
        {
            IntPtr p = Marshal.AllocHGlobal(count * 4);
            try
            {
                var v = new int[count];
                v[0] = first;
                Marshal.Copy(v, 0, p, count);
                if (!SystemParametersInfo(action, (uint)(first > 0 ? first : 0), p, 0)) return null;
                Marshal.Copy(p, v, 0, count);
                return v;
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        static bool Put(uint action, uint param, int[] v)
        {
            IntPtr p = Marshal.AllocHGlobal(v.Length * 4);
            try { Marshal.Copy(v, 0, p, v.Length); return SystemParametersInfo(action, param, p, KeepAndTell); }
            finally { Marshal.FreeHGlobal(p); }
        }

        // Sticky Keys, Filter Keys and Toggle Keys: how to read and set each, and how many numbers it has
        static readonly int[][] Helpers = { new[] { 0x3A, 0x3B, 2 }, new[] { 0x32, 0x33, 6 }, new[] { 0x34, 0x35, 2 } };
        const int ByHotkey = 4;         // "can be turned on by pressing its key a few times": the pop-up

        // ------------------------------------------------------------ USB sleep, windowed games
        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
        [DllImport("powrprof.dll")] static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid group, ref Guid setting, out uint value);
        [DllImport("powrprof.dll")] static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid scheme, ref Guid group, ref Guid setting, uint value);
        static Guid usbGroup = new Guid("2a737441-1930-4402-8d77-b2bebba308a3"), usbSleep = new Guid("48e6b7a6-50f5-4782-a5d4-53bb8f07e226");

        static Guid? Plan()
        {
            IntPtr p;
            if (PowerGetActiveScheme(IntPtr.Zero, out p) != 0 || p == IntPtr.Zero) return null;
            try { return (Guid)Marshal.PtrToStructure(p, typeof(Guid)); } finally { Marshal.FreeHGlobal(p); }
        }

        /// <summary>Whether idle USB devices may be put to sleep (while plugged in), and in which power plan: each has its own.</summary>
        static string ReadUsb()
        {
            var plan = Plan();
            if (plan == null) return null;
            Guid g = plan.Value;
            uint v;
            if (PowerReadACValueIndex(IntPtr.Zero, ref g, ref usbGroup, ref usbSleep, out v) != 0) return null;
            var b = g.ToByteArray();
            return Text((int)v, BitConverter.ToInt32(b, 0), BitConverter.ToInt32(b, 4), BitConverter.ToInt32(b, 8), BitConverter.ToInt32(b, 12));
        }

        static bool WriteUsb(int[] v)
        {
            Guid g = new Guid(v.Skip(1).SelectMany(BitConverter.GetBytes).ToArray());
            if (PowerWriteACValueIndex(IntPtr.Zero, ref g, ref usbGroup, ref usbSleep, (uint)v[0]) != 0) return false;
            return Plan() != g || PowerSetActiveScheme(IntPtr.Zero, ref g) == 0;      // the plan in use counts once it's set again
        }

        // Windows 11's "Optimizations for windowed games": one entry among others in a line of text. -1: it isn't in there
        const string GamesKey = @"Software\Microsoft\DirectX\UserGpuPreferences", GamesLine = "DirectXUserGlobalSettings", Windowed = "SwapEffectUpgradeEnable";

        /// <summary>That line with the entry set (or taken out), and the other entries as they are.</summary>
        internal static string WithWindowed(string line, int v)
        {
            var parts = (line ?? "").Split(';').Where(p => p.Trim().Length > 0 && !p.Trim().StartsWith(Windowed + "=", StringComparison.OrdinalIgnoreCase)).ToList();
            if (v >= 0) parts.Add(Windowed + "=" + v);
            return parts.Count == 0 ? "" : string.Join(";", parts) + ";";
        }
        internal static int WindowedIn(string line)
        {
            foreach (string p in (line ?? "").Split(';')) if (p.Trim().StartsWith(Windowed + "=", StringComparison.OrdinalIgnoreCase)) return p.Trim().EndsWith("=1") ? 1 : 0;
            return -1;
        }

        static string ReadWindowed()
        {
            try
            {
                int build;
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion")) if (k == null || !int.TryParse(k.GetValue("CurrentBuild") as string, out build) || build < 22621) return null;
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(GamesKey)) return Text(WindowedIn(k == null ? null : k.GetValue(GamesLine) as string));
            }
            catch { return null; }
        }

        static bool WriteWindowed(int v)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(GamesKey))
                {
                    string line = WithWindowed(k.GetValue(GamesLine) as string, v);
                    if (line.Length == 0) k.DeleteValue(GamesLine, false); else k.SetValue(GamesLine, line);
                }
                return true;
            }
            catch (Exception x) { Log.Write("Windowed games: " + x.Message); return false; }
        }

        static string Text(params int[] v) { return v == null ? null : string.Join(" ", v.Select(i => i.ToString(CultureInfo.InvariantCulture))); }

        static int[] Numbers(string s)
        {
            var l = new List<int>();
            foreach (string part in (s ?? "").Split(' ')) { int n; if (!int.TryParse(part, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n)) return null; l.Add(n); }
            return l.ToArray();
        }

        /// <summary>How it's set now, or null if Windows doesn't say.</summary>
        public static string Read(string what)
        {
            if (Test != null) { string t; return Test.TryGetValue(what, out t) ? t : null; }
            switch (what)
            {
                case "accel": return Text(Ints(0x03, 3, 0));
                case "speed": return Text(Ints(0x70, 1, 0));
                case "scroll": return Text(Ints(0x68, 1, 0));
                case "double": return Text((int)GetDoubleClickTime());
                case "delay": return Text(Ints(0x16, 1, 0));
                case "rate": return Text(Ints(0x0A, 1, 0));
                case "menu": return Text(Ints(0x6A, 1, 0));
                case "usb": return ReadUsb();
                case "windowed": return ReadWindowed();
                case "popups":
                    var flags = new List<int>();
                    foreach (var h in Helpers) { var v = Ints((uint)h[0], h[2], h[2] * 4); if (v == null) return null; flags.Add(h[0] == 0x32 ? v[1] & ByHotkey : v[1]); }
                    return Text(flags.ToArray());
                case "filter":      // Filter Keys, without its pop-up: flags, wait, delay, repeat, bounce
                    var fk = Ints(0x32, 6, 24);
                    return fk == null ? null : Text(fk[1] & ~ByHotkey, fk[2], fk[3], fk[4], fk[5]);
            }
            return null;
        }

        /// <summary>A single number, or the given one if it can't be read.</summary>
        public static int Number(string what, int otherwise)
        {
            var v = Numbers(Read(what));
            return v != null && v.Length == 1 ? v[0] : otherwise;
        }

        public static bool Accel { get { var v = Numbers(Read("accel")); return v != null && v.Length == 3 && v[2] != 0; } }
        public static bool Popups { get { var v = Numbers(Read("popups")); return v != null && v.Any(f => (f & ByHotkey) != 0); } }

        /// <summary>USB devices stay awake. Null: Windows doesn't say.</summary>
        public static bool? UsbAwake { get { var v = Numbers(Read("usb")); return v == null || v.Length != 5 ? (bool?)null : v[0] == 0; } }
        public static string UsbSet(bool awake) { var v = Numbers(Read("usb")); if (v == null || v.Length != 5) return null; v[0] = awake ? 0 : 1; return Text(v); }

        /// <summary>The pop-ups' flags with the keys that bring them up on or off, and everything else as it is.</summary>
        public static string PopupsSet(bool on)
        {
            var v = Numbers(Read("popups"));
            return v == null ? null : Text(v.Select(f => on ? f | ByHotkey : f & ~ByHotkey).ToArray());
        }

        static bool Valid(string what, int[] v)
        {
            if (v == null) return false;
            switch (what)
            {
                case "accel": return v.Length == 3 && v.All(n => n >= 0 && n <= 1000);
                case "speed": return v.Length == 1 && v[0] >= 1 && v[0] <= 20;
                case "scroll": return v.Length == 1 && v[0] >= -1 && v[0] <= 100;      // -1: a page at a time
                case "double": return v.Length == 1 && v[0] >= 100 && v[0] <= 5000;
                case "delay": return v.Length == 1 && v[0] >= 0 && v[0] <= 3;
                case "rate": return v.Length == 1 && v[0] >= 0 && v[0] <= 31;
                case "menu": return v.Length == 1 && v[0] >= 0 && v[0] <= 5000;
                case "usb": return v.Length == 5 && (v[0] == 0 || v[0] == 1);
                case "windowed": return v.Length == 1 && v[0] >= -1 && v[0] <= 1;
                case "popups": return v.Length == 3;
                case "filter": return v.Length == 5 && v[0] >= 0 && v[0] < 128 && (v[0] & ByHotkey) == 0 && v.Skip(1).All(n => n >= 0 && n <= 20000);
            }
            return false;
        }

        // ------------------------------------------------------------ how keys repeat
        // Windows' own setting has four waits (250 to 1000 ms) and up to 30 repeats a second. Anything else goes through
        // Filter Keys, a part of Windows too, which repeats held keys at any speed you give it. It's only on when it's needed.
        public const int WaitMin = 100, WaitMax = 1000, RateMin = 5, RateMax = 60;

        static int PerSecond(int ms)
        {
            if (ms < 1) return 1000;
            for (int r = 5; r <= 100; r += 5) if ((int)Math.Round(1000.0 / r) == ms) return r;
            return (int)Math.Round(1000.0 / ms);
        }

        /// <summary>How long you hold a key before it repeats (ms), and how many times a second it does after that.</summary>
        public static void Repeat(out int wait, out int rate)
        {
            var f = Numbers(Read("filter"));
            if (f != null && f.Length == 5 && (f[0] & 1) != 0 && f[3] > 0) { wait = f[1] + f[2]; rate = PerSecond(f[3]); return; }
            wait = 250 * (Number("delay", 1) + 1);
            rate = (int)Math.Round(2.5 + Number("rate", 31) * 27.5 / 31);
        }

        public static bool SetRepeat(AppSettings S, int wait, int rate)
        {
            wait = Math.Max(WaitMin, Math.Min(WaitMax, wait)); rate = Math.Max(RateMin, Math.Min(RateMax, rate));
            var f = Numbers(Read("filter"));
            bool ok = true;
            if (wait % 250 == 0 && rate <= 30)
            {
                if (f != null && f.Length == 5 && (f[0] & 1) != 0) { f[0] &= ~1; ok = Set(S, "filter", Text(f)); }
                ok &= Set(S, "delay", Text(wait / 250 - 1));
                return ok & Set(S, "rate", Text(Math.Max(0, Math.Min(31, (int)Math.Round((rate - 2.5) * 31 / 27.5)))));
            }
            // on, with no sound for each key and no picture by the clock
            return f != null && f.Length == 5 && Set(S, "filter", Text(f[0] & ~0x70 | 3, 0, wait, (int)Math.Round(1000.0 / rate), 0));
        }

        static bool Write(string what, string value)
        {
            var v = Numbers(value);
            if (!Valid(what, v)) return false;
            if (Test != null) { Test[what] = value; return true; }
            if (AppSettings.SaveTo != null) return false;      // some test without values of its own: never this PC's
            lock (gate)
            {
                switch (what)
                {
                    case "accel": return Put(0x04, 0, v);
                    case "speed": return SystemParametersInfo(0x71, 0, new IntPtr(v[0]), KeepAndTell);
                    case "scroll": return SystemParametersInfo(0x69, unchecked((uint)v[0]), IntPtr.Zero, KeepAndTell);
                    case "double": return SystemParametersInfo(0x20, (uint)v[0], IntPtr.Zero, KeepAndTell);
                    case "delay": return SystemParametersInfo(0x17, (uint)v[0], IntPtr.Zero, KeepAndTell);
                    case "rate": return SystemParametersInfo(0x0B, (uint)v[0], IntPtr.Zero, KeepAndTell);
                    case "menu": return SystemParametersInfo(0x6B, (uint)v[0], IntPtr.Zero, KeepAndTell);
                    case "usb": return WriteUsb(v);
                    case "windowed": return WriteWindowed(v[0]);
                    case "popups":
                        bool ok = true;
                        for (int i = 0; i < Helpers.Length; i++)
                        {
                            var h = Helpers[i];
                            var now = Ints((uint)h[0], h[2], h[2] * 4);
                            if (now == null) { ok = false; continue; }
                            int to = h[0] == 0x32 ? now[1] & ~ByHotkey | v[i] & ByHotkey : v[i];
                            if (now[1] == to) continue;
                            now[1] = to;
                            ok &= Put((uint)h[1], (uint)(h[2] * 4), now);
                        }
                        return ok;
                    case "filter":
                        var was = Ints(0x32, 6, 24);
                        return was != null && Put(0x33, 24, new[] { 24, v[0] | was[1] & ByHotkey, v[1], v[2], v[3], v[4] });
                }
            }
            return false;
        }

        // ------------------------------------------------------------ how it was before
        static Dictionary<string, string> Before(AppSettings S)
        {
            var d = new Dictionary<string, string>();
            foreach (string part in (S.TweaksBefore ?? "").Split(';'))
            {
                int at = part.IndexOf('=');
                if (at > 0 && Valid(part.Substring(0, at), Numbers(part.Substring(at + 1)))) d[part.Substring(0, at)] = part.Substring(at + 1);
            }
            return d;
        }
        static void Keep(AppSettings S, Dictionary<string, string> d) { S.TweaksBefore = string.Join(";", d.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + "=" + k.Value)); }

        /// <summary>Whether any of these isn't how it was before Sovereign first changed it.</summary>
        public static bool Changed(AppSettings S, string[] what) { var d = Before(S); return what.Any(w => d.ContainsKey(w) && d[w] != Read(w)); }

        /// <summary>Changes one. False if Windows said no.</summary>
        public static bool Set(AppSettings S, string what, string value)
        {
            string was = Read(what);
            if (was == value) return true;
            var d = Before(S);
            if (what == "usb" && was != null && d.ContainsKey(what) && d[what].Substring(1) != was.Substring(1) && Write(what, d[what])) d.Remove(what);      // another power plan now: the last one goes back first
            if (was != null && !d.ContainsKey(what)) { d[what] = was; Keep(S, d); }
            bool ok = Write(what, value);
            if (Test == null) Log.Write("Tweak: " + what + " " + was + " -> " + value + (ok ? "" : " refused"));
            return ok;
        }

        public static bool PutBack(AppSettings S, string[] what)
        {
            var d = Before(S);
            bool all = true;
            foreach (string w in what)
            {
                if (!d.ContainsKey(w)) continue;
                if (Read(w) != d[w] && !Write(w, d[w])) { all = false; continue; }
                d.Remove(w);
            }
            Keep(S, d);
            return all;
        }
    }

    /// <summary>Keys you turned off do nothing while a game is in front. Windows only lets a program hold a key back with a
    /// keyboard hook, so there is one just for as long as a game is in front and a key is off. It looks at nothing but those keys.</summary>
    static class KeyGuard
    {
        delegate IntPtr KeyProc(int code, IntPtr w, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, KeyProc proc, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
        [DllImport("user32.dll")] static extern bool PeekMessage(out MSG m, IntPtr h, uint min, uint max, uint remove);
        [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);

        static readonly KeyProc proc = OnKey;   // kept alive while Windows holds it
        static readonly HeldKeys held = new HeldKeys();
        static Thread thread;
        static uint threadId;
        static volatile int gamePid;

        public static bool Running { get { return thread != null; } }

        /// <summary>The keys that are off, from the settings: "5B 5C" is both Windows keys.</summary>
        public static HashSet<int> Parse(string s)
        {
            var l = new HashSet<int>();
            foreach (string part in (s ?? "").Split(' ')) { int vk; if (int.TryParse(part, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out vk) && vk > 7 && vk < 255) l.Add(vk); }
            return l;
        }
        public static string With(string s, int vk, bool off)
        {
            var l = Parse(s);
            foreach (int k in vk == 0x5B || vk == 0x5C ? new[] { 0x5B, 0x5C } : new[] { vk }) if (off) l.Add(k); else l.Remove(k);     // the two Windows keys go together
            return string.Join(" ", l.OrderBy(k => k).Select(k => k.ToString("X2")));
        }

        /// <summary>Which presses are held back. A release is only held back with its own press, or the key would stay down.</summary>
        internal class HeldKeys
        {
            readonly HashSet<int> down = new HashSet<int>();
            public volatile HashSet<int> Off = new HashSet<int>();
            public bool Stop(int vk, bool pressed, bool gameInFront)
            {
                if (!pressed) return down.Remove(vk);
                if (gameInFront && Off.Contains(vk)) down.Add(vk);
                return down.Contains(vk);
            }
        }

        static IntPtr OnKey(int code, IntPtr w, IntPtr l)
        {
            try
            {
                int msg = w.ToInt32();
                if (code >= 0)
                {
                    int vk = Marshal.ReadInt32(l);
                    bool played = (Marshal.ReadInt32(l, 8) & 0x10) != 0;       // by a macro, not by hand
                    if (!played)
                    {
                        uint pid; Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out pid);
                        if (held.Stop(vk, msg == 0x100 || msg == 0x104, pid != 0 && pid == gamePid)) return new IntPtr(1);
                    }
                }
            }
            catch { }
            return CallNextHookEx(IntPtr.Zero, code, w, l);
        }

        /// <summary>Every second: on while any key is off and this game is in front (0 = none).</summary>
        public static void Follow(HashSet<int> off, int pid)
        {
            if (AppSettings.SaveTo != null) return;      // a test
            held.Off = off;
            gamePid = off.Count > 0 ? pid : 0;
            if (gamePid != 0 && thread == null)
            {
                var ready = new ManualResetEvent(false);
                thread = new Thread(() =>
                {
                    MSG m;
                    PeekMessage(out m, IntPtr.Zero, 0, 0, 0);   // makes this thread's message queue, for the quit message
                    threadId = GetCurrentThreadId();
                    IntPtr hook = SetWindowsHookEx(13, proc, GetModuleHandle(null), 0);
                    ready.Set();
                    if (hook == IntPtr.Zero) { Log.Write("Keys can't be turned off in games: error " + Marshal.GetLastWin32Error()); return; }
                    while (GetMessage(out m, IntPtr.Zero, 0, 0) > 0) { }
                    UnhookWindowsHookEx(hook);
                }) { IsBackground = true, Name = "Keys off in games", Priority = ThreadPriority.AboveNormal };
                thread.Start();
                ready.WaitOne(1000);
            }
            else if (gamePid == 0 && thread != null)
            {
                PostThreadMessage(threadId, 0x0012, IntPtr.Zero, IntPtr.Zero);
                thread = null;
            }
        }
    }
}
