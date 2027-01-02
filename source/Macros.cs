using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Sovereign
{
    /// <summary>A recorded macro: keys, mouse buttons and the wheel, with the time between them.
    /// Steps: "k+1E" a key down (its scan code), "K+1D" an extended key (right Ctrl, arrows…), "k-1E" up,
    /// "m+0".."m-4" a mouse button (0 left, 1 right, 2 middle, 3 back, 4 forward), "v120" the wheel, "w35" wait 35 ms,
    /// "x500:300" the mouse to that spot on the screen (real pixels), "g500:300:250" the same in small steps over 250 ms,
    /// "tHi%21" types text (written the way web addresses are, so nothing in it can break the list).</summary>
    public class Macro
    {
        public string Name = "Macro", Hotkey = "", Repeat = "once";   // once, times or loop (until stopped)
        public int Times = 3, Speed = 100;
        public bool NoDelay;                                          // leaves out the waits
        public List<string> Steps = new List<string>();
        public const int MaxSteps = 4000, MaxMacros = 64, MaxText = 500;

        public static string Clean(string name)
        {
            var s = new string((name ?? "").Where(c => c != '|' && c != ';' && c != ',' && c != '=' && c != '\r' && c != '\n').ToArray()).Trim();
            return s.Length == 0 ? "Macro" : s.Length > 40 ? s.Substring(0, 40) : s;
        }

        public static bool ValidStep(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length < 2) return false;
            int n;
            switch (s[0])
            {
                case 'k': case 'K': return s.Length >= 3 && (s[1] == '+' || s[1] == '-') && int.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out n) && n > 0 && n < 0x100;
                case 'm': return s.Length == 3 && (s[1] == '+' || s[1] == '-') && s[2] >= '0' && s[2] <= '4';
                case 'v': return int.TryParse(s.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n != 0 && Math.Abs(n) <= 1200;
                case 'w': return int.TryParse(s.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n >= 0 && n <= 600000;
                case 'x': return Numbers(s, 2) != null;
                case 'g': var to = Numbers(s, 3); return to != null && to[2] >= 10 && to[2] <= 10000;
                case 't': return TextStep(TextIn(s)) != null;
            }
            return false;
        }

        /// <summary>The numbers in "x500:300" or "g500:300:250"; null if there aren't that many, or a spot no screen has.</summary>
        internal static int[] Numbers(string s, int count)
        {
            var f = s.Substring(1).Split(':');
            if (f.Length != count) return null;
            var n = new int[count];
            for (int i = 0; i < count; i++) if (!int.TryParse(f[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n[i]) || Math.Abs(n[i]) > 40000) return null;
            return n;
        }

        /// <summary>The step that types this. Null when there's nothing to type.</summary>
        public static string TextStep(string text)
        {
            var sb = new StringBuilder();
            text = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            for (int i = 0; i < text.Length && sb.Length < MaxText; i++)
            {
                char c = text[i];
                if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) { if (sb.Length + 2 > MaxText) break; sb.Append(c).Append(text[++i]); }   // one sign made of two, like most emoji
                else if (!char.IsSurrogate(c) && (c == '\n' || c == '\t' || !char.IsControl(c))) sb.Append(c);
            }
            return sb.Length == 0 ? null : "t" + Uri.EscapeDataString(sb.ToString());
        }

        internal static string TextIn(string step) { return Uri.UnescapeDataString(step.Substring(1)); }

        /// <summary>All your macros: name;hotkey;repeat;times;speed;steps, with | between them. Then ;nodelay where it's on.</summary>
        public static List<Macro> ParseAll(string s)
        {
            var list = new List<Macro>();
            foreach (string item in (s ?? "").Split('|'))
            {
                var f = item.Split(';');
                if (f.Length < 6) continue;
                int times, speed;
                var m = new Macro
                {
                    Name = Clean(f[0]), Hotkey = f[1].Trim(),
                    Repeat = f[2] == "times" || f[2] == "loop" ? f[2] : "once",
                    Times = int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out times) ? Math.Max(2, Math.Min(999, times)) : 3,
                    Speed = int.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out speed) ? Math.Max(25, Math.Min(400, speed)) : 100,
                    Steps = f[5].Split(',').Where(ValidStep).Take(MaxSteps).Select(x => x[0] == 't' ? TextStep(TextIn(x)) : x).ToList(),
                    NoDelay = f.Length > 6 && f[6] == "nodelay"
                };
                list.Add(m);
                if (list.Count == MaxMacros) break;
            }
            return list;
        }

        public static string FormatAll(IEnumerable<Macro> list)
        {
            return string.Join("|", list.Take(MaxMacros).Select(m => string.Join(";", Clean(m.Name), (m.Hotkey ?? "").Replace(";", "").Replace("|", ""), m.Repeat,
                m.Times.ToString(CultureInfo.InvariantCulture), m.Speed.ToString(CultureInfo.InvariantCulture), string.Join(",", m.Steps.Where(ValidStep))) + (m.NoDelay ? ";nodelay" : "")));
        }

        public int Wait(string s)
        {
            int n;
            if (s[0] == 'g') return Numbers(s, 3)[2];
            return !NoDelay && s[0] == 'w' && int.TryParse(s.Substring(1), out n) ? n : 0;
        }

        /// <summary>How long one play takes at normal speed.</summary>
        public TimeSpan Length { get { return TimeSpan.FromMilliseconds(Steps.Sum(s => Wait(s))); } }

        /// <summary>"4 keys, 2 clicks and the wheel · 1.4 s"</summary>
        public string Summary
        {
            get
            {
                int keys = Steps.Count(s => s.StartsWith("k+") || s.StartsWith("K+"));
                int clicks = 0, drags = 0;
                bool wheel = Steps.Any(s => s.StartsWith("v"));
                for (int i = 0; i < Steps.Count; i++)
                {
                    if (!Steps[i].StartsWith("m+")) continue;
                    // the mouse goes somewhere before the button comes up again: a drag
                    int up = Steps.IndexOf("m-" + Steps[i].Substring(2), i);
                    if (Steps.Skip(i).Take(up < 0 ? 0 : up - i).Any(s => s[0] == 'x' || s[0] == 'g')) drags++; else clicks++;
                }
                var parts = new List<string>();
                string text = Steps.FirstOrDefault(s => s[0] == 't');
                if (text != null) parts.Add("types " + Short(TextIn(text), 24));
                if (keys > 0) parts.Add(keys + (keys == 1 ? " key" : " keys"));
                if (clicks > 0) parts.Add(clicks + (clicks == 1 ? " click" : " clicks"));
                if (drags > 0) parts.Add(drags + (drags == 1 ? " drag" : " drags"));
                if (wheel) parts.Add("the wheel");
                string what = parts.Count == 0 ? "Nothing recorded" : parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[parts.Count - 1];
                if (text != null) what = char.ToUpperInvariant(what[0]) + what.Substring(1);
                return what + "  ·  " + (NoDelay ? "no delay" : Length.TotalSeconds.ToString("0.0") + " s");
            }
        }

        static string Short(string text, int most)
        {
            text = text.Replace('\n', ' ').Replace('\t', ' ').Trim();
            return "\u201C" + (text.Length > most ? text.Substring(0, char.IsHighSurrogate(text[most - 1]) ? most - 1 : most).TrimEnd() + "\u2026" : text) + "\u201D";
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetKeyNameTextW(int lParam, StringBuilder buf, int size);

        public static string KeyName(int scan, bool ext)
        {
            var sb = new StringBuilder(64);
            return GetKeyNameTextW((scan << 16) | (ext ? 1 << 24 : 0), sb, 64) > 0 ? sb.ToString() : "Key " + scan.ToString("X2");
        }

        static readonly string[] Buttons = { "Left button", "Right button", "Wheel button", "Back button", "Forward button" };

        /// <summary>A step, readable: "W down", "Left button up", "Wheel down", "Wait 35 ms".</summary>
        public static string StepText(string s)
        {
            if (!ValidStep(s)) return s;
            if (s[0] == 'w') return "Wait " + s.Substring(1) + " ms";
            if (s[0] == 'v') return s[1] == '-' ? "Wheel down" : "Wheel up";
            if (s[0] == 't') return "Type " + Short(TextIn(s), 40);
            if (s[0] == 'x') return "Mouse to " + s.Substring(1).Replace(":", ", ");
            if (s[0] == 'g') { var to = Numbers(s, 3); return "Mouse smoothly to " + to[0] + ", " + to[1]; }
            bool down = s[1] == '+';
            if (s[0] == 'm') return Buttons[s[2] - '0'] + (down ? " down" : " up");
            return KeyName(int.Parse(s.Substring(2), NumberStyles.HexNumber), s[0] == 'K') + (down ? " down" : " up");
        }
    }

    /// <summary>Records a macro from Windows' raw input: Sovereign only listens, nothing is blocked or changed, and it stops
    /// listening the moment you stop recording. Mouse movement isn't recorded, only buttons and the wheel.</summary>
    public class MacroRecorder
    {
        RawInput raw;
        readonly Stopwatch sw = new Stopwatch();
        readonly List<string> steps = new List<string>();
        readonly List<string> down = new List<string>();   // what's held, in the order it was pressed
        long last;
        public bool Full { get; private set; }

        public int Count { get { return steps.Count(s => s[0] != 'w'); } }
        public TimeSpan Elapsed { get { return sw.Elapsed; } }

        public bool Start(out string error)
        {
            raw = new RawInput { Scan = (make, ext, isDown) => Add((ext ? "K" : "k") + (isDown ? "+" : "-") + make.ToString("X2")), Button = (i, isDown) => Add("m" + (isDown ? "+" : "-") + i), Wheel = d => Add("v" + Math.Max(-1200, Math.Min(1200, d)).ToString(CultureInfo.InvariantCulture)) };
            sw.Restart();
            if (raw.Start(out error)) return true;
            raw = null;
            return false;
        }

        public void Add(string step) { Add(step, sw.ElapsedMilliseconds); }

        /// <summary>One step at a time (ms since recording started), with the wait since the one before. Public for the self-test.</summary>
        public void Add(string step, long now)
        {
            if (!Macro.ValidStep(step)) return;
            string id = step.Substring(0, 1) + step.Substring(2);
            if (step[1] == '-' && step[0] != 'v' && !down.Remove(id)) return;   // let go of something held before recording started
            if (step[1] == '+' && step[0] != 'v' && down.Contains(id)) return;    // already down
            if (steps.Count >= Macro.MaxSteps - 2) { Full = true; return; }
            if (step[1] == '+' && step[0] != 'v') down.Add(id);
            if (steps.Count > 0 && now > last) steps.Add("w" + Math.Min(600000, now - last));
            last = now;
            steps.Add(step);
        }

        /// <summary>Stops listening. clickedStop: you clicked Stop in Sovereign, so that click is left out. Anything still
        /// held gets let go at the end, so a played macro never leaves a key down.</summary>
        public List<string> Stop(bool clickedStop)
        {
            if (raw != null) { raw.Dispose(); raw = null; }
            sw.Stop();
            var list = steps.ToList();
            if (clickedStop)
            {
                int i = list.LastIndexOf("m+0");
                if (i >= 0) list.RemoveRange(i, list.Count - i);
                down.Remove("m0");
            }
            while (list.Count > 0 && list[list.Count - 1][0] == 'w') list.RemoveAt(list.Count - 1);
            if (list.Count > 0)
                foreach (string id in Enumerable.Reverse(down)) list.Add(id.Substring(0, 1) + "-" + id.Substring(1));
            return list;
        }
    }

    /// <summary>Plays macros with Windows' SendInput, one at a time. Stopping (its hotkey again, the stop-all hotkey, or
    /// turning macros off) lets go of every key and button it's holding.</summary>
    public class MacroPlayer
    {
        [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Explicit)] struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public MOUSEINPUT mi; [FieldOffset(8)] public KEYBDINPUT ki; }
        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, INPUT[] inputs, int size);
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);

        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);

        /// <summary>A key goes down or up again at the earliest this long after it last changed: a whole picture at 60 fps.
        /// Games look at the keys once per picture, and would miss anything shorter.</summary>
        public const double Seen = 17;

        public static int InputSize { get { return Marshal.SizeOf(typeof(INPUT)); } }
        public static Action<string> TestSend;   // the self-test: steps go here instead of to Windows

        readonly object gate = new object();
        Thread thread;
        volatile bool stop;
        public int PlayingIndex { get; private set; }
        public string Problem = "";
        public event Action StateChanged;

        public MacroPlayer() { PlayingIndex = -1; }

        public bool Playing { get { var t = thread; return t != null && t.IsAlive; } }

        public void Play(Macro m, int index)
        {
            Stop();
            var steps = m.Steps.ToList();
            int loops = m.Repeat == "times" ? m.Times : m.Repeat == "loop" ? int.MaxValue : 1;
            double speed = Math.Max(25, Math.Min(400, m.Speed)) / 100.0;
            bool noDelay = m.NoDelay;
            stop = false;
            PlayingIndex = index;
            var t = new Thread(() => Run(steps, loops, speed, noDelay)) { IsBackground = true, Name = "Macro", Priority = ThreadPriority.AboveNormal };
            lock (gate) thread = t;
            t.Start();
            Raise();
        }

        public void Stop()
        {
            Thread t;
            lock (gate) t = thread;
            if (t == null) return;
            stop = true;
            if (t != Thread.CurrentThread) t.Join(2000);
            lock (gate) if (thread == t) thread = null;
            PlayingIndex = -1;
            Raise();
        }

        void Raise() { var h = StateChanged; if (h != null) h(); }

        /// <summary>Waits until then (ms on the watch), or until it's stopped.</summary>
        void Until(Stopwatch sw, double then)
        {
            while (!stop)
            {
                double left = then - sw.Elapsed.TotalMilliseconds;
                if (left <= 0) break;
                if (left > 2) Thread.Sleep((int)Math.Min(10, left - 1)); else Thread.SpinWait(200);
            }
        }

        void Run(List<string> steps, int loops, double speed, bool noDelay)
        {
            var held = new List<string>();
            var changed = new Dictionary<string, double>();
            int[] at = null;      // where a macro last put the mouse
            timeBeginPeriod(1);
            try { SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch { }     // spots are real pixels, whatever size Windows shows things
            try
            {
                // typing with Ctrl or Alt from its own hotkey still down would press shortcuts instead: wait for those to come up
                if (TestSend == null && steps.Any(x => x[0] == 't'))
                    for (int i = 0; i < 400 && !stop && new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C }.Any(vk => (GetAsyncKeyState(vk) & 0x8000) != 0); i++) Thread.Sleep(5);
                var sw = Stopwatch.StartNew();
                double due = 0;
                for (int loop = 0; loop < loops && !stop; loop++)
                {
                    foreach (string s in steps)
                    {
                        if (stop) break;
                        if (s[0] == 'w')
                        {
                            if (noDelay) continue;
                            int ms; int.TryParse(s.Substring(1), out ms);
                            due += ms / speed;
                            Until(sw, due);       // when it's due, not how long from now: keeps the timing right over a long macro
                            continue;
                        }
                        if (s[0] == 'g')
                        {
                            var to = Macro.Numbers(s, 3);
                            if (at == null) at = Spot();
                            double from = Math.Max(due, sw.Elapsed.TotalMilliseconds), ms = to[2] / (noDelay ? 1 : speed);
                            int parts = Math.Max(4, (int)(ms / 8));
                            bool sent = true;
                            for (int i = 1; i <= parts && sent; i++)
                            {
                                Until(sw, from + ms * i / parts);
                                if (stop) break;
                                sent = Send("x" + Part(at[0], to[0], i, parts) + ":" + Part(at[1], to[1], i, parts));
                            }
                            if (!sent) { stop = true; break; }
                            due = from + ms;
                            at = to;
                            continue;
                        }
                        string id = s[0] == 'x' || s[0] == 'v' ? null : s[0] == 't' ? "t" : s.Substring(0, 1) + s.Substring(2);
                        double last;
                        if (id != null && changed.TryGetValue(id, out last)) Until(sw, last + Seen);
                        if (stop) break;
                        if (!Send(s)) { stop = true; break; }
                        if (s[0] == 'x') at = Macro.Numbers(s, 2);
                        if (id == null) continue;
                        changed[id] = sw.Elapsed.TotalMilliseconds;
                        if (id == "t") continue;
                        if (s[1] == '+') { if (!held.Contains(id)) held.Add(id); }
                        else held.Remove(id);
                    }
                    due = sw.Elapsed.TotalMilliseconds;   // the next round starts now
                    if (loops > 1 && (noDelay || steps.All(x => x[0] != 'w'))) Thread.Sleep(1);   // never a loop with no pause at all
                }
            }
            catch (Exception ex) { Problem = ex.Message; Log.Write("Macro: " + ex.Message); }
            finally
            {
                // let go of everything still held, last pressed first
                for (int i = held.Count - 1; i >= 0; i--) { try { Send(held[i].Substring(0, 1) + "-" + held[i].Substring(1)); } catch { } }
                timeEndPeriod(1);
                lock (gate) if (thread == Thread.CurrentThread) thread = null;
                PlayingIndex = -1;
                Raise();
            }
        }

        static string Part(int a, int b, int i, int of) { return ((int)Math.Round(a + (b - a) * (double)i / of)).ToString(CultureInfo.InvariantCulture); }

        /// <summary>Where the mouse is now, in real pixels.</summary>
        internal static int[] Spot() { return WindowTarget.RealPixels(() => { var p = System.Windows.Forms.Cursor.Position; return new[] { p.X, p.Y }; }); }

        /// <summary>The whole desktop, every screen: left, top, width and height in real pixels.</summary>
        internal static int[] Desk() { return WindowTarget.RealPixels(() => new[] { GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79) }); }
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);

        /// <summary>A pixel, the way Windows wants it: 0 to 65535 across the whole desktop. Windows rounds down when it turns
        /// that back into a pixel, so this rounds up.</summary>
        internal static int Across(int pixel, int start, int size)
        {
            size = Math.Max(1, size);
            int p = Math.Max(0, Math.Min(size - 1, pixel - start));
            return (int)Math.Min(65535, (p * 65536L + size - 1) / size);
        }

        /// <summary>The presses that type a text: each sign as itself, whatever keyboard layout is on. Enter and Tab are real keys.</summary>
        static INPUT[] Typing(string text)
        {
            var list = new List<INPUT>();
            foreach (char c in text)
                for (int up = 0; up < 2; up++)
                {
                    var k = new INPUT { type = 1 };
                    bool key = c == '\n' || c == '\t';
                    k.ki.wScan = key ? (ushort)(c == '\n' ? 0x1C : 0x0F) : c;
                    k.ki.dwFlags = (key ? 0x0008u : 0x0004u) | (up == 1 ? 0x0002u : 0);
                    list.Add(k);
                }
            return list.ToArray();
        }

        bool Send(string s)
        {
            if (TestSend != null) { TestSend(s); return true; }
            if (s[0] == 't')
            {
                var all = Typing(Macro.TextIn(s));
                return SendInput((uint)all.Length, all, InputSize) == all.Length || Refused();
            }
            var input = new INPUT();
            if (s[0] == 'k' || s[0] == 'K')
            {
                input.type = 1;
                input.ki.wScan = ushort.Parse(s.Substring(2), NumberStyles.HexNumber);
                input.ki.dwFlags = 0x0008u | (s[0] == 'K' ? 0x0001u : 0) | (s[1] == '-' ? 0x0002u : 0);   // scan code, extended, key up
            }
            else if (s[0] == 'm')
            {
                input.type = 0;
                int b = s[2] - '0';
                bool d = s[1] == '+';
                uint[] downs = { 0x0002, 0x0008, 0x0020, 0x0080, 0x0080 }, ups = { 0x0004, 0x0010, 0x0040, 0x0100, 0x0100 };
                input.mi.dwFlags = d ? downs[b] : ups[b];
                if (b >= 3) input.mi.mouseData = (uint)(b == 3 ? 1 : 2);   // back, forward
            }
            else if (s[0] == 'v')
            {
                input.type = 0;
                input.mi.dwFlags = 0x0800;
                input.mi.mouseData = unchecked((uint)int.Parse(s.Substring(1), CultureInfo.InvariantCulture));
            }
            else if (s[0] == 'x')
            {
                var to = Macro.Numbers(s, 2);
                var desk = Desk();
                input.type = 0;
                input.mi.dx = Across(to[0], desk[0], desk[2]);
                input.mi.dy = Across(to[1], desk[1], desk[3]);
                input.mi.dwFlags = 0x0001 | 0x4000 | 0x8000;    // move, over every screen, to a spot
            }
            else return true;
            return SendInput(1, new[] { input }, InputSize) == 1 || Refused();
        }

        bool Refused()
        {
            Problem = "Windows didn't let Sovereign press keys there (error " + Marshal.GetLastWin32Error() + "). A game running as administrator, or its anti-cheat, can block it.";
            return false;
        }

        /// <summary>The hotkeys macros use (id, hotkey), only while macros are on: 21 stops them all, 100 and up play one each.</summary>
        public static List<KeyValuePair<int, string>> Hotkeys(AppSettings S)
        {
            var list = new List<KeyValuePair<int, string>>();
            if (!S.MacrosOn) return list;
            list.Add(new KeyValuePair<int, string>(21, S.HotkeyStopMacros));
            var all = Macro.ParseAll(S.Macros);
            for (int i = 0; i < all.Count; i++) if (all[i].Hotkey.Length > 0) list.Add(new KeyValuePair<int, string>(100 + i, all[i].Hotkey));
            return list;
        }
    }

    partial class MainWindow
    {
        MacroRecorder macroRecorder;
        int macroRecordingFor = -1;
        bool macroKeysHooked;
        readonly HashSet<int> macroStepsOpen = new HashSet<int>();

        /// <summary>The Macros page: the switch (off until you turn it on), a stop-all hotkey, and your
        /// macros, each recorded once and played with its own hotkey.</summary>
        FrameworkElement MacrosPage()
        {
            var S = core.S;
            StackPanel body;
            var page = Page("Macros", "Record keys and clicks, type text or click a spot, each with its own hotkey.", out body);
            if (!macroKeysHooked)
            {
                // while recording, keys you press don't also click Sovereign's buttons
                PreviewKeyDown += (s, e) => { if (macroRecorder != null) e.Handled = true; };
                // the Try it / Stop button follows what's playing
                Action follow = () => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (Current == "macros" && macroRecorder == null && !(Keyboard.FocusedElement is TextBox)) Reload();
                }));
                core.MacroPlay.StateChanged += follow;
                Closed += (s, e) =>
                {
                    core.MacroPlay.StateChanged -= follow;
                    if (macroRecorder == null) return;      // closed while recording: what it has goes
                    macroRecorder.Stop(false);
                    macroRecorder = null;
                    core.MacroRecording = false;
                };
                macroKeysHooked = true;
            }

            body.Children.Add(UI.Row("Macros", null,
                UI.Toggle(S.MacrosOn, v =>
                {
                    if (v)
                    {
                        Confirm("Turn on macros?", "Many online games and their anti-cheat treat played-back input as cheating and can ban your account for it. Only use macros where the game allows them. You're responsible for how you use them.", "Turn on", true, () =>
                        {
                            S.MacrosOn = true;
                            Changed();
                            core.ApplyHotkeysNow();
                            Reload();
                        });
                        Dispatcher.BeginInvoke(new Action(Reload));   // the switch stays off until you say yes
                        return;
                    }
                    S.MacrosOn = false;
                    core.MacroPlay.Stop();
                    StopMacroRecording(false);
                    Changed();
                    core.ApplyHotkeysNow();
                    Reload();
                })));
            body.Children.Add(HotkeyRow("Stop all macros", null, S.HotkeyStopMacros, v => S.HotkeyStopMacros = v));
            if (core.MacroPlay.Problem.Length > 0)
            {
                var r = UI.Row("The last macro stopped", core.MacroPlay.Problem, UI.Btn("OK", "Btn", () => { core.MacroPlay.Problem = ""; Reload(); }));
                UI.RowDesc(r).Foreground = UI.B("DangerBrush");
                body.Children.Add(r);
            }

            // ---- recording
            body.Children.Add(UI.Section("Your macros"));
            var list = Macro.ParseAll(S.Macros);
            Action<List<Macro>> save = l => { S.Macros = Macro.FormatAll(l); Changed(); core.ApplyHotkeysNow(); };
            if (macroRecorder != null)
            {
                var status = new TextBlock { FontSize = 13, Foreground = UI.B("DimBrush"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
                var dot = UI.Dot(10);
                dot.Fill = UI.B("DangerBrush");
                UI.Pulse(dot, true);
                var head = new StackPanel { Orientation = Orientation.Horizontal };
                head.Children.Add(dot);
                head.Children.Add(new TextBlock { Text = macroRecordingFor >= 0 && macroRecordingFor < list.Count ? "Recording " + list[macroRecordingFor].Name + " again" : "Recording a new macro", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush"), Margin = new Thickness(10, 0, 0, 0) });
                var text = new StackPanel();
                text.Children.Add(head);
                text.Children.Add(status);
                var stopBtn = UI.Btn("Stop and save", "PrimaryBtn", () => StopMacroRecording(true), "\uE71A");
                var cancel = UI.Btn("Cancel", "Btn", () => StopMacroRecording(false));
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var buttons = UI.HStack(cancel, stopBtn);
                Grid.SetColumn(buttons, 1);
                g.Children.Add(text);
                g.Children.Add(buttons);
                body.Children.Add(new Border { Background = UI.B("CardBrush"), BorderBrush = UI.B("DangerBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(16), Margin = new Thickness(0, 0, 0, 8), Child = g });
                var rec = macroRecorder;
                var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                Action show = () => status.Text = rec.Count + (rec.Count == 1 ? " step" : " steps") + "  ·  " + rec.Elapsed.TotalSeconds.ToString("0.0") + " s" + (rec.Full ? "  ·  full: stop now" : "")
                    + "\nSwitch to the window you want and press your keys and buttons. Mouse movement isn't recorded. Come back and click Stop and save when you're done.";
                tick.Tick += (s, e) => { if (macroRecorder != rec) { tick.Stop(); return; } show(); };
                show();
                tick.Start();
            }
            else
            {
                var add = UI.Btn("Record a new macro", "PrimaryBtn", () => StartMacroRecording(-1), "\uE7C8");
                var make = UI.Btn("Make one", "Btn", MakeMacro, "\uE70F");
                make.ToolTip = "Type text, click a spot or drag, without recording";
                add.IsEnabled = make.IsEnabled = S.MacrosOn && list.Count < Macro.MaxMacros;
                body.Children.Add(UI.Row("New macro", S.MacrosOn ? null : "Turn macros on first", UI.HStack(make, add)));
            }

            if (list.Count == 0)
            {
                var none = UI.T("None yet", "Dim", new Thickness(4, 6, 0, 0));
                body.Children.Add(none);
            }
            for (int i = 0; i < list.Count; i++) body.Children.Add(MacroCard(list, i, save));
            return page;
        }

        FrameworkElement MacroCard(List<Macro> list, int i, Action<List<Macro>> save)
        {
            var S = core.S;
            var m = list[i];
            int index = i;
            bool playing = core.MacroPlay.Playing && core.MacroPlay.PlayingIndex == index;
            var card = new StackPanel { Margin = new Thickness(0, 6, 0, 2) };

            // name and what's in it
            var nameBox = UI.Input(m.Name, v => { }, 220);
            nameBox.LostFocus += (s, e) => { string n = Macro.Clean(nameBox.Text); if (n != m.Name) { m.Name = n; save(list); } nameBox.Text = n; };
            var del = UI.Btn(null, "Btn", () => Confirm("Delete " + m.Name + "?", "Its steps and its hotkey go. This can't be undone.", "Delete", true, () =>
            {
                if (core.MacroPlay.PlayingIndex == index) core.MacroPlay.Stop();
                list.RemoveAt(index);
                macroStepsOpen.Clear();
                save(list);
                Reload();
            }), "\uE74D");
            del.ToolTip = "Delete it";
            card.Children.Add(UI.Row("Name", null, nameBox));

            // how it plays
            card.Children.Add(HotkeyRow("Its hotkey", S.MacrosOn ? null : "Works once macros are on", m.Hotkey, v => { m.Hotkey = v; S.Macros = Macro.FormatAll(list); }));
            var times = UI.SliderBox(2, 50, m.Times, 1, v => Math.Round(v) + " times", v => { m.Times = (int)Math.Round(v); save(list); }, 140);
            times.Visibility = m.Repeat == "times" ? Visibility.Visible : Visibility.Collapsed;
            var repeat = UI.Segmented(new[] { new[] { "once", "Once" }, new[] { "times", "A few times" }, new[] { "loop", "Until stopped" } }, m.Repeat, v =>
            {
                m.Repeat = v;
                times.Visibility = v == "times" ? Visibility.Visible : Visibility.Collapsed;
                save(list);
            });
            var repeatBox = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
            repeatBox.Children.Add(repeat);
            times.Margin = new Thickness(0, 8, 0, 0);
            ((FrameworkElement)times).HorizontalAlignment = HorizontalAlignment.Right;
            repeatBox.Children.Add(times);
            card.Children.Add(UI.Row("Play it", null, repeatBox));
            card.Children.Add(UI.Row("No delay", "?Each key still stays down for a moment, so games notice it.", UI.Toggle(m.NoDelay, v => { m.NoDelay = v; save(list); Dispatcher.BeginInvoke(new Action(Reload)); })));
            if (!m.NoDelay && m.Length.TotalMilliseconds > 0) card.Children.Add(UI.Row("Speed", null, UI.SliderBox(25, 400, m.Speed, 25, v => Math.Round(v) + " %", v => { m.Speed = (int)Math.Round(v); save(list); }, 180)));

            // try it, record it again, see its steps
            var tryBtn = UI.Btn(playing ? "Stop" : "Try it in 3 s", playing ? "PrimaryBtn" : "Btn", () =>
            {
                if (core.MacroPlay.Playing && core.MacroPlay.PlayingIndex == index) { core.MacroPlay.Stop(); Reload(); return; }
                var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                wait.Tick += (s, e) => { wait.Stop(); if (core.S.MacrosOn) core.MacroPlay.Play(m, index); };
                wait.Start();
                Toast.Show(core, "Playing " + m.Name + " in 3 seconds", "Switch to the window you want it in. " + (S.HotkeyStopMacros.Length > 0 ? Hotkey.Pretty(S.HotkeyStopMacros) + " stops it." : ""), null, null, false, "\uE768");
            }, playing ? "\uE71A" : "\uE768");
            tryBtn.IsEnabled = S.MacrosOn && m.Steps.Count > 0;
            var again = UI.Btn("Record again", "Btn", () => StartMacroRecording(index), "\uE7C8");
            again.IsEnabled = S.MacrosOn && macroRecorder == null;
            bool open = macroStepsOpen.Contains(index);
            var stepsBtn = UI.Btn(open ? "Hide steps" : "Steps", "Btn", () => { if (!macroStepsOpen.Remove(index)) macroStepsOpen.Add(index); Reload(); }, "\uE8FD");
            card.Children.Insert(0, UI.Row(Lang.Own(m.Name), m.Summary, UI.HStack(stepsBtn, again, tryBtn, del)));
            if (open)
            {
                var wrap = new WrapPanel();
                foreach (string s in m.Steps.Take(300))
                {
                    var chip = UI.Chip(Macro.StepText(s));
                    chip.Margin = new Thickness(0, 0, 6, 6);
                    wrap.Children.Add(chip);
                }
                if (m.Steps.Count > 300) wrap.Children.Add(UI.T("and " + (m.Steps.Count - 300) + " more", "Dim"));
                card.Children.Add(new Border { Tag = "row", Child = wrap });
            }
            UI.GroupRows(card, false, x => { });
            return card;
        }

        void StartMacroRecording(int index)
        {
            if (!core.S.MacrosOn || macroRecorder != null) return;
            core.MacroPlay.Stop();
            var rec = new MacroRecorder();
            string err;
            if (!rec.Start(out err)) { Toast.Show(core, "Sovereign can't record keys", err ?? "", null, null, true); return; }
            macroRecorder = rec;
            macroRecordingFor = index;
            core.MacroRecording = true;
            Keyboard.ClearFocus();
            Reload();
        }

        /// <summary>Stops recording: keep it (as a new macro, or in place of the one recorded again) or throw it away.</summary>
        void StopMacroRecording(bool keep)
        {
            var rec = macroRecorder;
            if (rec == null) return;
            macroRecorder = null;
            core.MacroRecording = false;
            var steps = rec.Stop(keep);
            if (keep && steps.Any(s => s[0] != 'w'))
            {
                var S = core.S;
                var list = Macro.ParseAll(S.Macros);
                if (macroRecordingFor >= 0 && macroRecordingFor < list.Count) list[macroRecordingFor].Steps = steps;
                else
                {
                    int n = list.Count + 1;
                    while (list.Any(x => x.Name == "Macro " + n)) n++;
                    list.Add(new Macro { Name = "Macro " + n, Steps = steps });
                }
                S.Macros = Macro.FormatAll(list);
                Changed();
                core.ApplyHotkeysNow();
            }
            else if (keep) Toast.Show(core, "Nothing was recorded", "Press some keys or buttons after you start recording.", null, null, true);
            macroRecordingFor = -1;
            Reload();
        }
    }
}
