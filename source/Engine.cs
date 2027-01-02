using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Sovereign
{
    public class SaveResult
    {
        public bool Ok;
        public string Path, Error, Game, Kind;
        public double Seconds;
        public long Bytes;
        public int Parts = 1;
        public List<string> Files;   // a recording saved in parts: every part, first to last (Path is the first)
        public List<KeyValuePair<DateTime, double>> Spans = new List<KeyValuePair<DateTime, double>>();   // when each file starts, and how long it is
        public string Title = "";    // what the game said happened
        public static SaveResult Fail(string why) { return new SaveResult { Ok = false, Error = why }; }
    }

    class Seg
    {
        public int Index;
        public string Path;
        public MemPiece Mem;         // in memory instead of in a file
        public DateTime Created, End;
        /// <summary>A segment the muxer never closed: it only splits on video frames, so when the video dies and the
        /// audio keeps going one file grows forever (the "68-minute clip"). Never joined into a clip.</summary>
        public bool Runaway { get { return (End - Created).TotalSeconds > Engine.SegSeconds * 3 + 2; } }
    }

    /// <summary>
    /// Runs one ffmpeg process that captures the screen (Desktop Duplication, GPU encode) plus our audio pipe
    /// into 2-second MPEG-TS segments. Instant replay = join the last N segments. Recording = join every
    /// segment between start and stop. One capture serves both, so recording costs nothing extra.
    /// </summary>
    /// <summary>Is the encoder keeping up? Fed the number of frames written so far, it works out how far the video is
    /// behind real time, and says so once that has lasted (a short dip that recovers doesn't count).</summary>
    public class Pace
    {
        public const double Limit = 3, Lasting = 6;   // seconds behind, and for how long
        DateTime t0, last, since;
        long f0;
        double best, atSince;
        bool has, over;
        public double Behind { get; private set; }

        public void Reset() { has = over = false; Behind = 0; }

        /// <summary>True when the encoder is overloaded: well behind, and not catching up.</summary>
        public bool Add(DateTime now, long frames, int fps)
        {
            if (frames <= 0 || fps <= 0) return false;
            // the first report, or a long pause (the PC slept, the screen was taken away): start measuring from here
            if (!has || frames < f0 || (now - last).TotalSeconds > 5) { has = true; over = false; t0 = last = now; f0 = frames; best = 0; Behind = 0; return false; }
            last = now;
            double lag = (now - t0).TotalSeconds - (frames - f0) / (double)fps;
            if (lag < best) best = lag;
            Behind = lag - best;
            if (Behind < Limit) { over = false; return false; }
            if (!over) { over = true; since = now; atSince = Behind; return false; }
            if ((now - since).TotalSeconds < Lasting) return false;
            if (Behind < atSince - 0.5) { since = now; atSince = Behind; return false; }   // catching up by itself
            return true;
        }
    }

    public partial class Engine
    {
        public const int SegSeconds = 2;

        // ---- easing off: when the graphics card's video encoder is full (a screen share, other recorders), the capture
        // runs slower than real time, reads the sound too late, and clips come out silent. Then it steps down instead:
        // 1 the encoder's fastest speed, 2 at most 60 FPS, 3 at most 30 FPS with the encoder's extras off.
        // Your settings are never changed; it goes back up by itself (GoBackUp).
        volatile int ease;

        volatile bool easeRestart;
        DateTime easedAt = DateTime.MinValue;
        const double FirstHold = 5;
        double easeHoldMinutes = FirstHold;
        DateTime steppedUpAt = DateTime.MinValue;
        DateTime warnedAt = DateTime.MinValue;             // too slow at the last step before 30 FPS: once is a hiccup
        bool overloadTold;
        readonly Pace pace = new Pace();
        readonly List<int[]> setups = new List<int[]>();   // first segment number, how it was recorded: only alike segments can be joined
        readonly List<KeyValuePair<int, long[]>> begun = new List<KeyValuePair<int, long[]>>();   // first segment number, when its clock started
        internal double TestSlow = 1;                      // self-test only: pretend the encoder runs at this speed
        /// <summary>It eased off: the new level, and what that means.</summary>
        public event Action<int, string> Eased;
        public int EaseLevel { get { return ease; } }
        public double BehindSeconds { get { return pace.Behind; } }
        /// <summary>The frame rate it records at now (your setting, unless it eased off).</summary>
        public int TargetFps { get { return Rate(Cfg, ease, ScreenHz); } }
        /// <summary>The frame rate you picked. Never held to the screen's: above it the clip repeats pictures, and that's your choice.</summary>
        public int WantedFps { get { return Cfg.Fps; } }
        /// <summary>Pictures a second the recorded screen shows (0: unknown).</summary>
        public int ScreenHz
        {
            get
            {
                var d = Display;
                if (d != null && displayFor == Cfg.Display) return d.Hz;
                if (hzFor != Cfg.Display) { hzSeen = Displays.Resolve(Cfg.Display).Hz; hzFor = Cfg.Display; }
                return hzSeen;
            }
        }
        string hzFor, displayFor; int hzSeen;
        internal static int AtMost(int fps, int hz) { return hz > 0 ? Math.Min(fps, hz) : fps; }

        internal static int EaseSpeed(AppSettings s, int level) { return level >= 1 ? 0 : s.Speed; }
        internal static int EaseFps(AppSettings s, int level) { return level >= 3 ? Math.Min(30, s.Fps) : level == 2 ? Math.Min(60, s.Fps) : s.Fps; }
        /// <summary>What it records at on a level: your own frame rate, whatever the screen's is. Only when the encoder can't
        /// keep up do the pictures above the screen's rate go first: they're repeats, so nothing is lost with them.</summary>
        internal static int Rate(AppSettings s, int level, int hz) { return level == 0 ? s.Fps : AtMost(EaseFps(s, level), hz); }
        /// <summary>The next step down that changes anything with these settings, or 0 when there is none left.</summary>
        internal static int NextEase(AppSettings s, int level, int hz = 0)
        {
            for (int l = level + 1; l <= 3; l++)
                if (l == 3 || EaseSpeed(s, l) != EaseSpeed(s, level) || Rate(s, l, hz) != Rate(s, level, hz)) return l;
            return 0;
        }
        /// <summary>The step up from a level: back to the last one that differs.</summary>
        internal static int StepUp(AppSettings s, int level, int hz = 0)
        {
            int up = 0;
            for (int l = NextEase(s, 0, hz); l != 0 && l < level; l = NextEase(s, l, hz)) up = l;
            return up;
        }
        internal static string EaseText(AppSettings s, int level, int hz = 0)
        {
            int fps = Rate(s, level, hz);
            return fps < s.Fps ? "recording at " + fps + " FPS for now" : "still " + fps + " FPS, slightly lower quality for now";
        }
        /// <summary>Whether it's time to step back up, and to which level (-1: not yet). With no game in front it goes all the
        /// way back soon; during a game one step at a time, and later each time that turned out to be too much.</summary>
        internal static int GoBackUp(AppSettings s, int level, int hz, bool inGame, double minutes, double holdMinutes)
        {
            if (level <= 0) return -1;
            if (!inGame) return minutes >= Math.Min(2, holdMinutes) ? 0 : -1;
            return minutes >= holdMinutes ? StepUp(s, level, hz) : -1;
        }
        bool GameInFront { get { var c = games.Current; return c != null && !c.IsDesktop && c.IsGame; } }

        internal void TestSetup(int from, int level) { lock (setups) setups.Add(new[] { from, level }); }

        int SetupOf(int segment)
        {
            lock (setups) { int e = 0; foreach (var s in setups) if (s[0] <= segment) e = s[1]; return e; }
        }

        /// <summary>Once a second: step down while the encoder can't keep up, and back up when there's no game to disturb.</summary>
        void EaseCheck()
        {
            if (!want || stopping || easeRestart || !IsRunning) return;
            if (overloaded)
            {
                overloaded = false;
                double behind = pace.Behind;
                int next = NextEase(Cfg, ease, ScreenHz);
                if (next == 3 && (DateTime.UtcNow - warnedAt).TotalMinutes > 3)
                {
                    // 30 FPS is a big step for what may be one hiccup (the PC waking up, a game loading): start again as it was, first
                    warnedAt = DateTime.UtcNow;
                    Log.Write("The video encoder fell " + behind.ToString("0.0", CultureInfo.InvariantCulture) + " s behind: starting it again as it was");
                    EaseRestart();
                    return;
                }
                if (next == 0)
                {
                    if (!overloadTold) { overloadTold = true; Report("Your graphics card's video encoder is full, so clips may skip or lose sound. Close other recorders or screen shares."); }
                    return;
                }
                ease = next;
                easedAt = DateTime.UtcNow;
                if ((easedAt - steppedUpAt).TotalMinutes < 3) easeHoldMinutes = Math.Min(240, easeHoldMinutes * 2);   // going back up was too soon: wait longer
                string what = EaseText(Cfg, next, ScreenHz);
                Log.Write("The video encoder can't keep up (" + behind.ToString("0.0", CultureInfo.InvariantCulture) + " s behind), easing off to level " + next + ": " + what);
                EaseRestart();
                var h = Eased; if (h != null) try { h(next, what); } catch { }
            }
            else if (ease > 0 && !Recording && !Saving && pace.Behind < 0.5)
            {
                bool game = GameInFront;
                int up = GoBackUp(Cfg, ease, ScreenHz, game, (DateTime.UtcNow - easedAt).TotalMinutes, easeHoldMinutes);
                if (up < 0) return;
                ease = up;
                easedAt = steppedUpAt = DateTime.UtcNow;
                Log.Write("The video encoder has kept up" + (game ? "" : " and no game is in front") + ": " + (up == 0 ? "back to your own recording settings" : "back up to level " + up));
                EaseRestart();
            }
        }

        // ------------------------------------------------------------ how the screen is read
        // Desktop Duplication (ffmpeg's ddagrab) waits between pictures on Windows' coarse 15.6 ms clock, so it wakes about 64
        // times a second: at 120 FPS it caught 68 real pictures a second and repeated the rest (measured on a 180 Hz screen).
        // Windows' own capture hands each picture over as it is shown: 119 of 120, and 176 to 178 of 180.
        volatile bool wgc;                       // the capture running now uses Windows' own capture
        internal Func<bool> CanSee = Native.DesktopVisible;   // the self-test swaps it
        bool hidden;
        int wgcFails;
        bool wgcAway;
        double wgcRestMinutes = 10;
        DateTime wgcRestUntil = DateTime.MinValue;
        StillNudge nudge;
        string seenMode = "";
        /// <summary>True when it records with Windows' own capture, false with Desktop Duplication.</summary>
        public bool UsesWindowsCapture { get { return wgc; } }

        internal bool PickWindowsCapture(DisplayInfo d)
        {
            if (d == null || d.Monitor == IntPtr.Zero || Cfg.ScreenCapture == "duplication") return false;
            if (Cfg.ScreenCapture == "windows") return true;
            return Native.WindowsBuild() >= 22000 && DateTime.UtcNow >= wgcRestUntil;   // Windows 10 draws a yellow frame around the screen
        }

        /// <summary>It didn't start, or stood still, with Windows' own capture. Twice in a row: use the other way for a while.</summary>
        void WindowsCaptureFailed(string why)
        {
            var t = window;
            if (t != null && t.Kind == WindowTarget.How.Window)
            {
                Log.Write("Recording the game's window on its own " + why + ": using its part of the screen while it's in front");
                WindowFailed(t.Hwnd, false);
                return;
            }
            if (t != null && t.Kind == WindowTarget.How.Black) return;
            if (Cfg.ScreenCapture == "windows" || ++wgcFails < 2) return;
            wgcFails = 0;
            wgcAway = Native.IdleSeconds() > 60;   // nobody there: the screen may just have switched off, so it's back when they are
            double rest = wgcAway ? 10 : wgcRestMinutes;
            wgcRestUntil = DateTime.UtcNow.AddMinutes(rest);
            Log.Write("Windows' own capture " + why + ": using Desktop Duplication for " + rest + " min");
            if (!wgcAway) wgcRestMinutes = Math.Min(240, wgcRestMinutes * 2);
        }

        /// <summary>Once a second: starts again when the screen's size or rate changed, or when the smoother capture can be tried again.</summary>
        void ScreenCheck()
        {
            if (!want || stopping || easeRestart || !IsRunning) return;
            var d = Display;
            if (d == null || (DateTime.UtcNow - StartedUtc).TotalSeconds < 3) return;
            if (wgc && (DateTime.UtcNow - StartedUtc).TotalSeconds > 60) wgcFails = 0;
            int hz;
            string now = Displays.Mode(d.DeviceName, out hz);
            if (now.Length > 0 && d.Mode.Length > 0 && now != d.Mode)
            {
                if (now != seenMode) { seenMode = now; return; }   // still settling: once more
                Log.Write("The screen changed from " + d.Mode + " to " + now);
                seenMode = "";
                EaseRestart();
                return;
            }
            seenMode = "";
            if (WindowCheck()) return;
            if (wgcAway && Native.IdleSeconds() < 5) { wgcAway = false; wgcRestUntil = DateTime.MinValue; }
            if (!wgc && !Recording && !Saving && !GameInFront && PickWindowsCapture(d)) { Log.Write("Trying Windows' own capture again"); EaseRestart(); }
        }

        /// <summary>For the still-screen nudge: ms since the recording last moved on, or -1 when there's nothing to nudge.</summary>
        double SinceLastPicture()
        {
            if (!wgc || !want || stopping || easeRestart || !IsRunning || (DateTime.UtcNow - StartedUtc).TotalSeconds < 1) return -1;
            var t = window;
            if (t != null && t.Kind != WindowTarget.How.Piece) return -1;   // a window on its own doesn't notice the nudge
            return (DateTime.UtcNow - new DateTime(Interlocked.Read(ref lastAdvanceTicks), DateTimeKind.Utc)).TotalMilliseconds;
        }
        /// <summary>Self-test only: as if it had eased off to this level some time ago.</summary>
        internal void TestEased(int level, double minutesAgo) { ease = level; easedAt = DateTime.UtcNow.AddMinutes(-minutesAgo); }
        internal long Nudges { get { var n = nudge; return n == null ? 0 : n.Blinks; } }

        /// <summary>What must match for two segments to be joined into one file.</summary>
        int SetupId() { int[] o = OutSize(window, Display); return ease + 4 * TargetFps + 4000 * ((o[0] * 31 + o[1]) % 100000); }
        volatile bool overloaded;
        int easeBusy;   // the once-a-second timer can overlap itself while a restart waits

        void EaseRestart()
        {
            Process p; AudioPipe a;
            lock (gate) { p = proc; a = audio; }
            easeRestart = true;
            pace.Reset();
            Quit(p, a, 1000);   // it is behind, so finishing off would take long: every second here is missing from clips. OnExited starts it again
        }

        public AppSettings Cfg;
        readonly GameTracker games;
        readonly object gate = new object();
        readonly object saveGate = new object();
        readonly object launchGate = new object();   // one Launch at a time: two at once used to leave a second, untracked ffmpeg
        readonly List<Process> started = new List<Process>();   // every capture process we started, for the orphan check
        int generation;                              // bumped by Stop(): a Launch begun before it must not start ffmpeg
        Process proc;
        AudioPipe audio;
        volatile bool want;
        volatile bool stopping;
        int nextIndex;
        string runningSig = "";
        string bufDir = "";
        readonly MemoryPieces memory = new MemoryPieces();
        PieceReader reader;          // null: ffmpeg writes the pieces to the disk itself
        internal MemoryPieces Memory { get { return memory; } }
        int failStreak;
        DateTime lastLaunch = DateTime.MinValue;
        readonly Timer housekeeping;
        Timer restartTimer;
        readonly LinkedList<string> errLines = new LinkedList<string>();
        long savePinTicks = long.MaxValue;
        List<string> trackTitles = new List<string>();

        public volatile bool Recording;
        public DateTime RecordStartUtc;
        public DateTime StartedUtc;
        public string PipelineId = "";

        /// <summary>The encoder for edits: the one capture uses, or the one found last time while replay is off.</summary>
        public string EditPipelineId
        {
            get
            {
                if (!string.IsNullOrEmpty(PipelineId)) return PipelineId;
                string c = Cfg.PipelineCache ?? "";
                int eq = c.IndexOf('=');
                return eq > 0 ? c.Substring(eq + 1) : "";
            }
        }
        public DisplayInfo Display;
        public string LastError = "";
        public bool Starting;

        // live stats (updated about once a second)
        public volatile float Fps;
        public long DroppedFrames, DupFrames, FramesOut;
        public volatile float CpuPercent;
        public long BufferBytes;
        public double MeasuredBytesPerSec;
        long lastFrame; DateTime lastFrameTime;
        long lastAdvanceTicks; // last time the frame counter moved (watchdog)
        TimeSpan lastCpu; DateTime lastCpuTime;
        readonly Process self = Process.GetCurrentProcess();

        public event Action<string> Problem;
        public event Action StateChanged;

        /// <summary>True while a clip is being written.</summary>
        public bool Saving { get { if (!Monitor.TryEnter(saveGate)) return true; Monitor.Exit(saveGate); return false; } }

        public Engine(AppSettings cfg, GameTracker games)
        {
            Cfg = cfg;
            this.games = games;
            KillLeftovers();
            housekeeping = new Timer(_ => Housekeep(), null, 1000, 1000);
        }

        /// <summary>Stops copies of our built-in ffmpeg left behind by an earlier run that didn't close cleanly: ones whose
        /// Sovereign is gone. One that a running Sovereign still owns (the real app, while a self-test runs) is left alone.</summary>
        public static void KillLeftovers()
        {
            string bin = Path.Combine(Paths.Local, "bin");
            var byPid = new Dictionary<int, Native.Proc>();
            foreach (var p in Native.Processes()) byPid[p.Pid] = p;
            foreach (var q in Process.GetProcessesByName("ffmpeg"))
            {
                try
                {
                    Native.Proc me, parent;
                    if (!byPid.TryGetValue(q.Id, out me)) continue;   // it started just now, after the list was made: somebody's using it
                    if (byPid.TryGetValue(me.Parent, out parent) && IsSovereign(parent.Exe) && Native.ProcessAlive(parent.Pid)) continue;
                    string exe = q.MainModule.FileName;
                    if (exe.StartsWith(bin, StringComparison.OrdinalIgnoreCase)) { Log.Write("Stopping a capture left over from an earlier run (pid " + q.Id + ")"); q.Kill(); }
                }
                catch { }
            }
        }

        static bool IsSovereign(string exe) { return exe == "sovereign" || exe.StartsWith("lunar", StringComparison.Ordinal); }

        /// <summary>False while "only while a game is open" is on and no game is: instant replay then waits instead of running.</summary>
        public volatile bool Allowed = true;

        public bool IsRunning
        {
            get
            {
                lock (gate)
                {
                    if (proc == null) return false;
                    try { return !proc.HasExited; }
                    catch (InvalidOperationException) { return false; }   // created but not started yet
                }
            }
        }
        public bool Wanted { get { return want; } }

        public string PipelineLabel
        {
            get
            {
                if (string.IsNullOrEmpty(PipelineId)) return "Not detected yet";
                string[] p = PipelineId.Split(':');
                string enc = p[0] == "nvenc" ? "NVIDIA NVENC" : p[0] == "amf" ? "AMD AMF" : p[0] == "qsv" ? "Intel Quick Sync" : "CPU (x264)";
                string codec = p.Length > 2 ? (p[2] == "h264" ? "H.264" : p[2] == "hevc" ? "HEVC" : "AV1") : "";
                bool scaled = Cfg.Height > 0 && Display != null && Cfg.Height < Display.Height;
                string mode = scaled ? "resized on CPU" : p.Length > 1 && (p[1] == "d3d" || p[1] == "map") ? "zero-copy" : "";
                if (p.Length > 3 && p[3] == "basic") mode += (mode.Length > 0 ? " · " : "") + "basic tuning (older card)";
                if (ease > 0) mode += (mode.Length > 0 ? " · " : "") + "eased off, the encoder is busy";
                return enc + " · " + codec + (mode.Length > 0 ? " · " + mode : "");
            }
        }

        public double BufferedSeconds
        {
            get
            {
                if (!IsRunning) return 0;
                var segs = Segments();
                if (segs.Count == 0) return 0;
                return Math.Min(Cfg.ReplaySeconds, (DateTime.UtcNow - segs[0].Created).TotalSeconds);
            }
        }

        void Raise() { var h = StateChanged; if (h != null) try { h(); } catch { } }
        void Report(string msg) { LastError = msg; Log.Write("PROBLEM: " + msg); var h = Problem; if (h != null) try { h(msg); } catch { } }

        // ------------------------------------------------------------ lifecycle
        public void Start()
        {
            want = true;
            stopping = false;
            ThreadPool.QueueUserWorkItem(_ => Launch());
        }

        public void Stop()
        {
            want = false;
            stopping = true;
            easeRestart = overloaded = false;
            if ((DateTime.UtcNow - easedAt).TotalMinutes >= easeHoldMinutes) ease = 0;   // starting afresh: your own settings again
            Interlocked.Increment(ref generation);
            Process p; AudioPipe a;
            lock (gate) { p = proc; a = audio; }
            Quit(p, a);
            // nothing may keep capturing after a stop, including a process that was mid-start
            lock (started) foreach (var q in started) { try { if (!q.HasExited) q.Kill(); } catch { } }
            Raise();
        }

        /// <summary>Restart with new settings (keeps the replay buffer when the capture setup did not change).</summary>
        public void Apply(AppSettings cfg)
        {
            Cfg = cfg;
            games.Settings = cfg;
            bool engineChanged = cfg.EngineSignature() != runningSig;
            bool shouldRun = (cfg.ReplayEnabled && Allowed) || Recording;
            if (!shouldRun) { if (want) Stop(); return; }
            if (!want) { Start(); return; }
            if (engineChanged && !Recording) { Stop(); Start(); }
        }

        void Quit(Process p, AudioPipe a, int waitMs = 4000)
        {
            if (p != null)
            {
                try
                {
                    if (!p.HasExited)
                    {
                        try { p.StandardInput.Write("q"); p.StandardInput.Flush(); } catch { }
                        if (!p.WaitForExit(waitMs)) p.Kill();
                    }
                }
                catch { }
            }
            if (a != null) a.Dispose();
        }

        static int TimeBase() { return (int)((DateTime.UtcNow - new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds); }

        void Launch()
        {
            int gen = Thread.VolatileRead(ref generation);
            lock (launchGate) LaunchLocked(gen);
        }

        void LaunchLocked(int gen)
        {
            lock (gate)
            {
                if (!want || gen != generation) return;
                if (proc != null) { try { if (!proc.HasExited) return; } catch (InvalidOperationException) { } }
                if (!CanSee())
                {
                    if (!hidden) Log.Write("The screen is locked or shows an admin prompt: waiting for it");
                    hidden = true;
                    restartTimer = new Timer(_ => { if (want) Launch(); }, null, 1000, Timeout.Infinite);
                    return;
                }
                hidden = false;
                Starting = true;
            }
            Raise();
            try
            {
                string ff = Paths.FFmpeg;
                if (ff == null)
                {
                    want = false;
                    Report("Sovereign could not unpack its recording tools. Check there is free space on your C: drive, then restart Sovereign.");
                    return;
                }
                string which = Cfg.Display;
                Display = Displays.Resolve(which);
                displayFor = which;
                if (!ResolvePipeline()) { want = false; Report("No working video encoder was found for this display. See the log for details."); return; }

                string sig = Cfg.EngineSignature();
                string newBuf = Cfg.EffectiveBuffer;
                Directory.CreateDirectory(newBuf);
                if (runningSig.Length > 0 && sig != runningSig) { ease = 0; overloadTold = false; }   // you changed the settings: try them as they are
                // (easing off keeps what came before: a clip across that moment is saved in parts)
                if (sig != runningSig || newBuf != bufDir)
                {
                    // different capture setup -> old segments can't be joined with new ones
                    memory.Clear();
                    foreach (string f in SafeFiles(newBuf, "seg_*.ts")) TryDelete(f);
                    if (bufDir.Length > 0 && bufDir != newBuf) foreach (string f in SafeFiles(bufDir, "seg_*.ts")) TryDelete(f);
                }
                foreach (string f in SafeFiles(newBuf, "concat_*.txt")) TryDelete(f);
                bufDir = newBuf;
                memory.Folder = newBuf;
                runningSig = sig;

                int start = Math.Max(nextIndex, TimeBase());
                wgc = PickWindowsCapture(Display);
                window = seenWindow = PickWindow(wgc);
                lock (setups) { setups.Add(new[] { start, SetupId() }); if (setups.Count > 400) setups.RemoveRange(0, 200); }
                if (wgc && nudge == null) nudge = new StillNudge(SinceLastPicture, () => { var w = window; return w != null && w.Screen != null ? w.Screen : Display; });
                pace.Reset();
                overloaded = easeRestart = false;

                AudioPipe a = (Cfg.DesktopAudio || Cfg.MicAudio) ? new AudioPipe(Cfg, new AudioRouting(Cfg, games)) : null;
                lock (begun) { begun.Add(new KeyValuePair<int, long[]>(start, a != null ? a.Begun : new long[1])); if (begun.Count > 400) begun.RemoveRange(0, 200); }
                if (reader != null) reader.Dispose();
                reader = Cfg.ReplayStore == "memory" ? new PieceReader(memory, start, SegSeconds) : null;
                nextIndex = Math.Max(nextIndex, start + 1);
                string args = BuildArgs(a, start);
                Log.Write("Starting capture: " + args);
                var p = new Process();
                p.StartInfo = new ProcessStartInfo(ff, args)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardError = true, RedirectStandardInput = true, RedirectStandardOutput = true,
                    WorkingDirectory = bufDir
                };
                p.EnableRaisingEvents = true;
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) OnFfmpegLine(e.Data); };
                p.OutputDataReceived += (s, e) => { if (e.Data != null && ReferenceEquals(proc, p)) OnProgress(e.Data); };   // only the current process feeds the stats and watchdog
                p.Exited += (s, e) => OnExited(p, a);
                lock (gate)
                {
                    // a Stop() since this launch began (settings changed again, replay turned off): don't start
                    if (!want || gen != generation) { if (a != null) a.Dispose(); return; }
                    proc = p; audio = a;
                }
                if (a != null) a.Start();
                lastLaunch = DateTime.UtcNow;
                StartedUtc = DateTime.UtcNow;
                Fps = 0; lastFrame = 0; lastFrameTime = DateTime.UtcNow;
                Interlocked.Exchange(ref lastAdvanceTicks, DateTime.UtcNow.Ticks);
                Interlocked.Exchange(ref DroppedFrames, 0); Interlocked.Exchange(ref DupFrames, 0); Interlocked.Exchange(ref FramesOut, 0);
                lastCpuTime = DateTime.MinValue;
                p.Start();
                lock (started) started.Add(p);
                p.BeginErrorReadLine();
                p.BeginOutputReadLine();
                if (gen != Thread.VolatileRead(ref generation)) { Log.Write("Capture was stopped while starting"); try { p.Kill(); } catch { } return; }
                ProcessPriorityClass pc = Cfg.Priority == "high" ? ProcessPriorityClass.High : Cfg.Priority == "normal" ? ProcessPriorityClass.Normal : ProcessPriorityClass.AboveNormal;
                try { p.PriorityClass = pc; } catch { }
            }
            catch (Exception ex) { Report("Could not start capture: " + ex.Message); }
            finally { Starting = false; Raise(); }
        }

        void OnFfmpegLine(string line)
        {
            Log.Write("ffmpeg: " + line);
            lock (errLines) { errLines.AddLast(line); while (errLines.Count > 12) errLines.RemoveFirst(); }
        }

        /// <summary>Notes how far the recording is. True when the encoder is overloaded. Windows' own capture can stand still
        /// for other reasons (nothing changes on the screen, an admin prompt), and catches up at once afterwards: a full
        /// encoder is slow, but it does move.</summary>
        internal bool Moved(DateTime now, long n, bool windowsCapture)
        {
            bool on = n > Interlocked.Read(ref FramesOut);
            bool over = (on || !windowsCapture) && pace.Add(now, TestSlow == 1 ? n : (long)(n * TestSlow), TargetFps);
            if (on) Interlocked.Exchange(ref lastAdvanceTicks, now.Ticks);
            Interlocked.Exchange(ref FramesOut, n);
            return over;
        }

        /// <summary>Reads ffmpeg's "-progress" key=value lines (frame=, drop_frames=, dup_frames=).</summary>
        void OnProgress(string line)
        {
            int eq = line.IndexOf('=');
            if (eq <= 0) return;
            string k = line.Substring(0, eq), v = line.Substring(eq + 1).Trim();
            long n;
            if (!long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return;
            if (k == "frame")
            {
                DateTime now = DateTime.UtcNow;
                double dt = (now - lastFrameTime).TotalSeconds;
                if (dt > 0.3 && lastFrame > 0) Fps = (float)((n - lastFrame) / dt);
                if (dt > 0.3 || lastFrame == 0) { lastFrame = n; lastFrameTime = now; }
                if (Moved(now, n, wgc)) overloaded = true;
            }
            else if (k == "drop_frames") Interlocked.Exchange(ref DroppedFrames, n);
            else if (k == "dup_frames") Interlocked.Exchange(ref DupFrames, n);
        }

        public float TakeDesktopPeak() { AudioPipe a; lock (gate) a = audio; return a == null ? -1f : a.TakeDesktopPeak(); }
        public float TakeAppPeak(int i) { AudioPipe a; lock (gate) a = audio; return a == null ? -1f : a.TakeAppPeak(i); }
        public float TakeMicPeak() { AudioPipe a; lock (gate) a = audio; return a == null ? -1f : a.TakeMicPeak(); }
        public string DesktopDeviceName { get { AudioPipe a; lock (gate) a = audio; return a == null ? "" : a.DesktopName; } }
        public string MicDeviceName { get { AudioPipe a; lock (gate) a = audio; return a == null ? "" : a.MicName; } }

        void OnExited(Process p, AudioPipe a)
        {
            int code = 0;
            try { code = p.ExitCode; } catch { }
            lock (gate) { if (proc == p) { proc = null; audio = null; } }
            if (a != null) a.Dispose();
            Log.Write("Capture process exited with code " + code);
            Raise();
            if (!want || stopping) return;
            if (!CanSee())
            {
                // the lock screen or an admin prompt took the screen away: nothing is wrong, start again once it's back
                easeRestart = false;
                failStreak = 0;
                restartTimer = new Timer(_ => { if (want) Launch(); }, null, 1000, Timeout.Infinite);
                return;
            }
            if (wgc && !easeRestart && code != 0 && code != -1 && (DateTime.UtcNow - lastLaunch).TotalSeconds < 20) WindowsCaptureFailed("didn't work");
            if (easeRestart)
            {
                // our own restart with a lighter setup, not a failure
                easeRestart = false;
                restartTimer = new Timer(_ => { if (want) Launch(); }, null, 100, Timeout.Infinite);
                return;
            }

            failStreak = (DateTime.UtcNow - lastLaunch).TotalSeconds < 30 ? failStreak + 1 : 1;
            if (failStreak == 3)
            {
                string last;
                lock (errLines) last = errLines.Count > 0 ? errLines.Last.Value : "unknown error";
                Report("Capture keeps stopping: " + last);
                Cfg.PipelineCache = ""; // re-detect the encoder next time
            }
            // Windows refused a piece of sound: nothing is wrong with the capture, so the first time it starts again at once
            int delay = failStreak == 1 && a != null && a.Failed != null ? 100 : Math.Min(30000, 1500 * failStreak);
            restartTimer = new Timer(_ => { if (want) Launch(); }, null, delay, Timeout.Infinite);
        }

        // ------------------------------------------------------------ ffmpeg command line
        int TargetHeight()
        {
            return Cfg.Height > 0 && Cfg.Height < Display.Height ? Cfg.Height : 0;
        }

        internal string VideoGraph(string pipeline, DisplayInfo d) { return VideoGraph(pipeline, d, PickWindowsCapture(d)); }

        internal string VideoGraph(string pipeline, DisplayInfo d, bool windowsCapture, WindowTarget only = null)
        {
            if (only != null) return WindowGraph(pipeline, only, windowsCapture);
            string[] p = pipeline.Split(':');
            string mode = p[1];
            var g = new StringBuilder();
            // Windows' own capture hands over everything the screen shows and "-fps_mode cfr" picks from it: held to the
            // recording's own rate instead, it missed a quarter of the pictures at 120 FPS on a 180 Hz screen
            if (windowsCapture) g.Append("gfxcapture=hmonitor=").Append(d.Monitor.ToInt64() & 0xFFFFFFFFL).Append(":max_framerate=").Append(Math.Max(Math.Max(240, TargetFps), 2 * d.Hz)).Append(":capture_cursor=").Append(Cfg.CaptureCursor ? 1 : 0);
            else g.Append("ddagrab=output_idx=").Append(d.OutputIndex).Append(":framerate=").Append(TargetFps).Append(":draw_mouse=").Append(Cfg.CaptureCursor ? 1 : 0);
            int th = Cfg.Height > 0 && Cfg.Height < d.Height ? Cfg.Height : 0;
            int tw = th > 0 ? (int)Math.Round(d.Width * th / (double)d.Height / 2.0) * 2 : 0;
            // GPU scalers can't take Desktop Duplication frames on many drivers, so scaled output goes through the CPU scaler
            if (mode == "d3d" && th > 0) mode = "dl";
            if (mode == "d3d") { }
            else if (mode == "map")
            {
                g.Append(",hwmap=derive_device=qsv,format=qsv");
                if (th > 0) g.Append(",scale_qsv=w=").Append(tw).Append(":h=").Append(th);
            }
            else
            {
                g.Append(",hwdownload,format=bgra");
                if (th > 0) g.Append(",scale=").Append(tw).Append(':').Append(th).Append(":flags=").Append(Cfg.ScaleFilter);
                g.Append(p[0] == "x264" ? ",format=yuv420p" : ",format=nv12");
            }
            return g.ToString();
        }

        /// <summary>The most a quality setting may spend, in Mbps, scaled from 1080p60 to the real resolution, frame rate
        /// and codec. Quiet scenes stay far below it; busy ones (foliage, particles, fast turns) no longer balloon.
        /// About half of what the uncapped "High" used to reach in busy 1080p60 games.</summary>
        public int QualityCapMbps(DisplayInfo d)
        {
            int h = d != null ? (Cfg.Height > 0 && Cfg.Height < d.Height ? Cfg.Height : d.Height) : 1080;
            double w = d != null && d.Height > 0 ? h * d.Width / (double)d.Height : h * 16 / 9.0;
            return QualityCapMbps(w, h);
        }

        int QualityCapMbps(double w, double h)
        {
            double[] at1080p60 = { 10, 18, 26, 42 };
            double scale = w * h * TargetFps / (1920.0 * 1080 * 60);
            double cap = at1080p60[Math.Max(0, Math.Min(3, Cfg.Quality))] * Math.Pow(Math.Max(0.05, scale), 0.8);
            if (Cfg.Codec != "h264") cap *= 0.7;
            return Math.Max(3, (int)Math.Round(cap));
        }

        internal string EncoderArgs(string pipeline)
        {
            string[] p = pipeline.Split(':');
            string enc = p[0], codec = p[2];
            int fps = TargetFps, speed = EaseSpeed(Cfg, ease);
            int gop = fps * SegSeconds;
            bool cq = Cfg.RateControl != "bitrate";
            int mb = Cfg.BitrateMbps;
            var a = new StringBuilder();
            string bitrate = string.Format(CultureInfo.InvariantCulture, "-b:v {0}M -maxrate {0}M -bufsize {1}M ", mb, mb * 2);
            int[] size = OutSize(window, Display);
            int capMb = window != null ? QualityCapMbps(size[0], size[1]) : QualityCapMbps(Display);
            string cap = string.Format(CultureInfo.InvariantCulture, "-maxrate {0}M -bufsize {1}M ", capMb, capMb * 2);
            if (enc == "nvenc")
            {
                // Measured with VMAF on hard 1080p60 motion: adaptive quantization, B-frames and lookahead
                // lift quality at every speed for no loss of encoding speed. AV1's quality scale runs
                // higher, so it gets +4 for the same picture. Cards too old for the extras use the
                // ":basic" pipeline that Candidates() offers as a fallback.
                bool basic = ease >= 3 || (p.Length > 3 && p[3] == "basic");
                int[] q = { 33, 28, 24, 20 };
                int level = q[Cfg.Quality] + (codec == "av1" ? 4 : 0);
                string[] pre = { "p2", "p4", "p6" };
                int[] look = { 8, 16, 20 };
                a.Append("-c:v ").Append(codec).Append("_nvenc -preset ").Append(pre[speed]).Append(" -tune hq ");
                if (cq) a.Append("-rc vbr -cq ").Append(level).Append(" -b:v 0 ").Append(cap);
                else a.Append("-rc cbr ").Append(bitrate);
                if (!basic) a.Append("-spatial-aq 1 -temporal-aq 1 -bf 3 -b_ref_mode middle -rc-lookahead ").Append(look[speed]).Append(' ');
                a.Append("-forced-idr 1 ");
            }
            else if (enc == "amf")
            {
                int[] q = { 32, 28, 24, 20 };
                string[] pre = { "speed", "balanced", "quality" };
                a.Append("-c:v ").Append(codec).Append("_amf -quality ").Append(pre[speed]).Append(' ');
                if (cq) a.Append("-rc cqp -qp_i ").Append(q[Cfg.Quality]).Append(" -qp_p ").Append(q[Cfg.Quality]).Append(codec == "h264" ? " -qp_b " + q[Cfg.Quality] : "").Append(' ');
                else a.Append("-rc cbr ").Append(bitrate);
            }
            else if (enc == "qsv")
            {
                int[] q = { 32, 28, 24, 20 };
                string[] pre = { "veryfast", "medium", "slow" };
                a.Append("-c:v ").Append(codec).Append("_qsv -preset ").Append(pre[speed]).Append(' ');
                if (cq) a.Append("-global_quality ").Append(q[Cfg.Quality]).Append(' ');
                else a.Append(bitrate);
                a.Append("-forced_idr 1 ");
            }
            else
            {
                int[] q = { 28, 24, 21, 18 };
                string[] pre = { "ultrafast", "superfast", "veryfast" };
                a.Append("-c:v libx264 -preset ").Append(pre[speed]).Append(' ');
                if (cq) a.Append("-crf ").Append(q[Cfg.Quality]).Append(' ').Append(cap);
                else a.Append(bitrate);
            }
            a.Append("-g ").Append(gop).Append(" -keyint_min ").Append(gop).Append(' ');
            a.Append("-force_key_frames \"expr:gte(t,n_forced*").Append(SegSeconds).Append(")\" ");
            a.Append("-fps_mode cfr -r ").Append(fps).Append(' ');
            return a.ToString();
        }

        /// <summary>The encoder for edits (trims, colour sets): a second encode, so near-lossless to keep a clip looking
        /// like the original, on the same GPU encoder the capture uses.</summary>
        public static string EditCodec(string pipelineId)
        {
            string pid = pipelineId ?? "";
            return pid.StartsWith("nvenc") ? "h264_nvenc -preset p5 -tune hq -rc vbr -cq 17 -b:v 0" + (pid.EndsWith(":basic") ? "" : " -spatial-aq 1 -temporal-aq 1 -bf 3 -b_ref_mode middle -rc-lookahead 20")
                : pid.StartsWith("amf") ? "h264_amf -quality quality -rc cqp -qp_i 18 -qp_p 18"
                : pid.StartsWith("qsv") ? "h264_qsv -global_quality 20"
                : "libx264 -preset veryfast -crf 19";
        }

        internal const string Limiter ="alimiter=limit=0.97:level=false:latency=true";

        /// <summary>When Windows takes the screen away the video input ends but the audio pipe keeps flowing: -shortest
        /// makes ffmpeg exit then (and be restarted) instead of writing audio into one never-ending segment. Its sync
        /// buffer must stay small: at the default 10 s ffmpeg ran at half speed, read the sound up to 8 s late, and
        /// the oldest sound fell out of the audio buffer (a dropout once a second), with frames duplicated to catch up.</summary>
        internal const string Shortest = "-shortest -shortest_buf_duration 0.25 ";

        /// <summary>
        /// The audio part of the ffmpeg graph: input <paramref name="input"/> carries stereo pairs, desktop (c0 c1),
        /// microphone (c2 c3), then voice chat if it has its own track, then each app that does. Fills in the track titles and the -map labels.
        /// </summary>
        public static string AudioGraph(AppSettings cfg, int channels, int input, List<string> titles, List<string> maps)
        {
            string desk = "pan=stereo|c0=c0|c1=c1", mic = "pan=stereo|c0=c2|c1=c3", voice = "pan=stereo|c0=c4|c1=c5";
            var apps = AudioRouting.AppsOf(cfg);
            bool voiceTrack = channels - 2 * apps.Count == 6;
            Func<int, string> appPan = i => { int c = (voiceTrack ? 6 : 4) + 2 * i; return "pan=stereo|c0=c" + c + "|c1=c" + (c + 1); };
            // each output track is one source, or several mixed together
            var mixable = new List<string[]>();
            if (cfg.DesktopAudio) mixable.Add(new[] { "Game and desktop", desk });
            if (cfg.MicAudio) mixable.Add(new[] { "Microphone", mic });
            var outs = new List<KeyValuePair<string, List<string>>>();
            var alsoMixed = apps.Select((a, i) => a.InMix ? appPan(i) : null).Where(p => p != null).ToList();
            // an app apart from the rest always needs the mix next to it, or the first track (what Discord plays) would miss its sound
            if (mixable.Count > 1 || alsoMixed.Count > 0)
            {
                outs.Add(new KeyValuePair<string, List<string>>("All audio", mixable.Select(m => m[1]).Concat(alsoMixed).ToList()));
                if (cfg.SeparateTracks || alsoMixed.Count > 0) foreach (var m in mixable) outs.Add(new KeyValuePair<string, List<string>>(m[0], new List<string> { m[1] }));
            }
            else if (mixable.Count == 1) outs.Add(new KeyValuePair<string, List<string>>(mixable[0][0], new List<string> { mixable[0][1] }));
            if (voiceTrack) outs.Add(new KeyValuePair<string, List<string>>("Voice chat", new List<string> { voice }));   // never in the mix: a shared clip leaves your call out
            for (int i = 0; i < apps.Count; i++) outs.Add(new KeyValuePair<string, List<string>>(apps[i].Title, new List<string> { appPan(i) }));

            int uses = outs.Sum(o => o.Value.Count), u = 0;
            var fc = new StringBuilder("[").Append(input).Append(":a]asplit=").Append(uses);
            for (int i = 0; i < uses; i++) fc.Append("[u").Append(i).Append(']');
            for (int t = 0; t < outs.Count; t++)
            {
                var pans = outs[t].Value;
                if (pans.Count == 1) { fc.Append(";[u").Append(u++).Append(']').Append(pans[0]).Append("[o").Append(t).Append(']'); }
                else
                {
                    var ins = new StringBuilder();
                    foreach (string pan in pans) { fc.Append(";[u").Append(u).Append(']').Append(pan).Append("[p").Append(u).Append(']'); ins.Append("[p").Append(u).Append(']'); u++; }
                    fc.Append(';').Append(ins).Append("amix=inputs=").Append(pans.Count).Append(":duration=first:dropout_transition=0:normalize=0,").Append(Limiter).Append("[o").Append(t).Append(']');
                }
                maps.Add("[o" + t + "]");
                titles.Add(outs[t].Key);
            }
            return fc.ToString();
        }

        string BuildArgs(AudioPipe a, int startNumber)
        {
            var sb = new StringBuilder("-hide_banner -loglevel warning -nostats -progress pipe:1 -stats_period 0.25 ");
            sb.Append("-probesize 32 -analyzeduration 0 -f lavfi -i \"").Append(VideoGraph(PipelineId, Display, wgc, window)).Append("\" ");
            var titles = new List<string>();
            if (a != null)
            {
                // the pipe carries stereo pairs: desktop (c0 c1), microphone (c2 c3) and, when voice chat has its own track, voice (c4 c5)
                sb.Append("-probesize 32 -analyzeduration 0 -f f32le -sample_rate 48000 -ch_layout ").Append(AudioPipe.Layout(a.Channels)).Append(" -i \"").Append(a.FfmpegPath).Append("\" ");
                var maps = new List<string>();
                string fc = AudioGraph(Cfg, a.Channels, 1, titles, maps);
                sb.Append("-filter_complex \"").Append(fc).Append("\" ");
                sb.Append("-map 0:v ");
                foreach (string m in maps) sb.Append("-map \"").Append(m).Append("\" ");
            }
            else sb.Append("-map 0:v ");

            if (a != null) sb.Append(Shortest);
            sb.Append(EncoderArgs(PipelineId));
            if (a != null) sb.Append("-c:a aac -b:a ").Append(Cfg.AudioBitrate).Append("k -ar 48000 ");
            if (reader != null)
            {
                // one stream into our pipe, handed over packet by packet; -y because ffmpeg takes the pipe for a file that's already there
                sb.Append("-f mpegts -flush_packets 1 -y \"").Append(reader.FfmpegPath).Append('"');
                trackTitles = titles;
                return sb.ToString();
            }
            sb.Append("-f segment -segment_time ").Append(SegSeconds).Append(" -segment_time_delta 0.05 -segment_format mpegts ");
            sb.Append("-segment_start_number ").Append(startNumber).Append(" -reset_timestamps 0 ");
            sb.Append('"').Append(Path.Combine(bufDir, "seg_%010d.ts")).Append('"');
            trackTitles = titles;
            return sb.ToString();
        }

        // ------------------------------------------------------------ encoder detection
        string PipelineKey()
        {
            return Display.DeviceName + "/" + Cfg.Encoder + "/" + Cfg.Codec + "/" + (TargetHeight() > 0 ? "scaled" : "native");
        }

        bool ResolvePipeline()
        {
            string key = PipelineKey();
            string cache = Cfg.PipelineCache ?? "";
            if (cache.StartsWith(key + "=", StringComparison.Ordinal)) { PipelineId = cache.Substring(key.Length + 1); return true; }
            string found = Detect(Display);
            if (found == null) return false;
            PipelineId = found;
            Cfg.PipelineCache = key + "=" + found;
            Cfg.Save();
            return true;
        }

        public List<string> Candidates(DisplayInfo d)
        {
            var vendors = new List<string>();
            string choice = Cfg.Encoder;
            if (choice == "auto")
            {
                if (d.Vendor == 0x10DE) vendors.Add("nvenc");
                else if (d.Vendor == 0x1002) vendors.Add("amf");
                else if (d.Vendor == 0x8086) vendors.Add("qsv");
                foreach (string v in new[] { "nvenc", "amf", "qsv" }) if (!vendors.Contains(v)) vendors.Add(v);
                vendors.Add("x264");
            }
            else vendors.Add(choice);

            var list = new List<string>();
            string[] codecs = Cfg.Codec == "h264" ? new[] { "h264" } : new[] { Cfg.Codec, "h264" };
            foreach (string codec in codecs)
                foreach (string v in vendors)
                {
                    if (v == "x264") { if (codec == "h264") list.Add("x264:dl:h264"); continue; }
                    string zero = v + (v == "qsv" ? ":map:" : ":d3d:") + codec, dl = v + ":dl:" + codec;
                    list.Add(zero);
                    if (v == "nvenc") list.Add(zero + ":basic");   // older NVIDIA cards without B-frames / temporal AQ
                    list.Add(dl);
                    if (v == "nvenc") list.Add(dl + ":basic");
                }
            return list;
        }

        public string Detect(DisplayInfo d)
        {
            string ff = Paths.FFmpeg;
            if (ff == null) return null;
            foreach (string cand in Candidates(d))
            {
                string args = "-hide_banner -loglevel error -f lavfi -i \"" + VideoGraph(cand, d, false) + "\" -frames:v 20 " + EncoderArgs(cand) + "-f null -";
                string err;
                int code = Run(ff, args, 20000, out err);
                Log.Write("Encoder test " + cand + " -> " + code + (err.Length > 0 ? " : " + err.Trim().Replace("\r\n", " | ") : ""));
                if (code == 0) return cand;
            }
            return null;
        }

        public static int Run(string exe, string args, int timeoutMs, out string stderr) { return Run(exe, args, timeoutMs, out stderr, null); }

        public static int Run(string exe, string args, int timeoutMs, out string stderr, string workDir) { return Run(exe, args, timeoutMs, out stderr, workDir, false); }

        /// <summary>Runs a tool and waits for it; <paramref name="workDir"/> is the folder it starts in (null: ours), and
        /// <paramref name="low"/> runs it below normal priority, so a game keeps the processor.</summary>
        public static int Run(string exe, string args, int timeoutMs, out string stderr, string workDir, bool low) { return Run(exe, args, timeoutMs, out stderr, workDir, low, null); }

        /// <summary>The same, stopped (-2) as soon as <paramref name="go"/> says false.</summary>
        public static int Run(string exe, string args, int timeoutMs, out string stderr, string workDir, bool low, Func<bool> go)
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
            if (workDir != null) psi.WorkingDirectory = workDir;
            using (var p = Process.Start(psi))
            {
                if (low) try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                var errSb = new StringBuilder();
                var outSb = new StringBuilder();
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (errSb) errSb.AppendLine(e.Data); };
                p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (outSb) outSb.AppendLine(e.Data); };
                p.BeginErrorReadLine();
                p.BeginOutputReadLine();
                if (go != null)
                {
                    while (!p.WaitForExit(100)) if (!go()) { try { p.Kill(); p.WaitForExit(5000); } catch { } stderr = "stopped"; return -2; }
                }
                else if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } stderr = "timed out"; return -1; }
                p.WaitForExit();
                lock (errSb) stderr = errSb.ToString();
                lock (outSb) { if (outSb.Length > 0) stderr = outSb.ToString() + stderr; }
                return p.ExitCode;
            }
        }

        // ------------------------------------------------------------ segments
        static IEnumerable<string> SafeFiles(string dir, string pattern)
        {
            try { return Directory.Exists(dir) ? Directory.GetFiles(dir, pattern) : new string[0]; }
            catch { return new string[0]; }
        }

        static void TryDelete(string f) { try { File.Delete(f); } catch { } }

        List<Seg> Segments()
        {
            var list = new List<Seg>();
            string dir = bufDir;
            if (dir.Length == 0) return list;
            var mem = memory.List();     // before the files: a piece moving to the disk is then in one list or in both, never in neither
            var known = new HashSet<int>();
            foreach (var m in mem) { known.Add(m.Index); list.Add(new Seg { Index = m.Index, Mem = m, Created = m.Created }); }
            foreach (string f in SafeFiles(dir, "seg_*.ts"))
            {
                string n = Path.GetFileNameWithoutExtension(f);
                int idx;
                if (!int.TryParse(n.Substring(4), out idx) || !known.Add(idx)) continue;
                DateTime c;
                try { c = File.GetCreationTimeUtc(f); } catch { continue; }
                list.Add(new Seg { Index = idx, Path = f, Created = c });
            }
            list.Sort((x, y) => x.Index.CompareTo(y.Index));
            for (int i = 0; i < list.Count; i++)
                list[i].End = i + 1 < list.Count ? list[i + 1].Created : DateTime.UtcNow;
            return list;
        }

        void Housekeep()
        {
            try
            {
                var segs = Segments();
                if (segs.Count > 0) nextIndex = Math.Max(nextIndex, segs[segs.Count - 1].Index + 1);
                DateTime keepFrom = DateTime.UtcNow.AddSeconds(-(Cfg.ReplaySeconds + 12));
                long pin = Interlocked.Read(ref savePinTicks);
                if (Recording && RecordStartUtc.Ticks < pin) pin = RecordStartUtc.Ticks;
                for (int i = 0; i < segs.Count - 2; i++)
                {
                    var s = segs[i];
                    if (s.End < keepFrom && s.End.Ticks < pin) { if (s.Mem != null) memory.Drop(s.Mem); else TryDelete(s.Path); }
                }
                Interlocked.Exchange(ref memory.DiskFrom, Recording ? RecordStartUtc.AddSeconds(-SegSeconds - 1).Ticks : long.MaxValue);
                if (memory.Count > 0) memory.Spill();
            }
            catch { }
            // each step on its own: an error in one must never stop the watchdog from running
            try { UpdateStats(); } catch { }
            try { if (Interlocked.Exchange(ref easeBusy, 1) == 0) try { EaseCheck(); } finally { easeBusy = 0; } } catch (Exception ex) { Log.Write("Ease error: " + ex.Message); }
            try { ScreenCheck(); } catch (Exception ex) { Log.Write("Screen check error: " + ex.Message); }
            try { Watchdog(); } catch (Exception ex) { Log.Write("Watchdog error: " + ex.Message); }
        }

        /// <summary>ffmpeg can hang instead of exiting when Windows takes the screen away (fullscreen switch,
        /// resolution change, UAC, lock screen). No new frames for a while means it is stuck: kill it and the
        /// normal restart takes over.</summary>
        void Watchdog()
        {
            Process p;
            lock (gate) p = proc;

            // 1. any capture process that isn't the current one is a leftover: it would keep writing into the buffer
            lock (started)
            {
                for (int i = started.Count - 1; i >= 0; i--)
                {
                    var q = started[i];
                    bool exited;
                    try { exited = q.HasExited; } catch { exited = true; }
                    if (exited) { started.RemoveAt(i); continue; }
                    if (ReferenceEquals(q, p) && want) continue;
                    if (stopping && ReferenceEquals(q, p)) continue;   // Stop() is closing it right now
                    Log.Write("Stopping a leftover capture process (pid " + q.Id + ")");
                    try { q.Kill(); } catch { }
                }
            }

            if (p == null || !want || stopping || easeRestart) return;
            try { if (p.HasExited) return; } catch { return; }
            // the sound failed: ffmpeg should have ended by itself by now
            AudioPipe snd; lock (gate) snd = proc == p ? audio : null;
            if (snd != null && snd.Failed != null && (DateTime.UtcNow - snd.Failed.Value).TotalSeconds > 3)
            {
                Log.Write("Capture didn't end after its sound failed, restarting it");
                try { p.Kill(); } catch { }
                return;
            }
            if ((DateTime.UtcNow - StartedUtc).TotalSeconds < 12) return;   // give a fresh start time to settle

            // 2. no new frames for 8 s, or 3. the newest buffer file hasn't been split for 10 s
            //    (it only splits on video, so this catches video that died while the audio carries on)
            double idle = (DateTime.UtcNow - new DateTime(Interlocked.Read(ref lastAdvanceTicks), DateTimeKind.Utc)).TotalSeconds;
            var segs = Segments();
            double open = segs.Count > 0 ? (DateTime.UtcNow - segs[segs.Count - 1].Created).TotalSeconds : 0;
            string why = idle >= 8 ? "no new frames for " + (int)idle + " s" : open >= SegSeconds * 3 + 4 ? "no new video for " + (int)open + " s" : null;
            if (why == null) return;
            // it stalled because the encoder is full: starting it again just the same would only stall again
            if (pace.Behind >= Pace.Limit && NextEase(Cfg, ease, ScreenHz) != 0) { overloaded = true; return; }
            Log.Write("Capture stalled (" + why + "), restarting it");
            if (wgc && CanSee()) WindowsCaptureFailed("stood still");
            Interlocked.Exchange(ref lastAdvanceTicks, DateTime.UtcNow.Ticks);
            Fps = 0;
            try { p.Kill(); } catch { }
        }

        void UpdateStats()
        {
            // disk used by the buffer, and the real data rate (for the size estimate in settings)
            long total = 0, recent = 0; double recentSec = 0;
            var sizes = new List<long>();
            foreach (var s in Segments()) { long b = 0; try { b = s.Mem != null ? s.Mem.Length : new FileInfo(s.Path).Length; } catch { } sizes.Add(b); total += b; }
            // skip the newest piece (still being written); use up to the last 10 finished ones
            for (int i = sizes.Count - 2, n = 0; i >= 0 && n < 10; i--, n++) { recent += sizes[i]; recentSec += SegSeconds; }
            Interlocked.Exchange(ref BufferBytes, total);
            if (recentSec >= SegSeconds * 2) MeasuredBytesPerSec = recent / recentSec;

            // CPU used by Sovereign and its capture process, as a share of the whole machine
            Process p; lock (gate) p = proc;
            DateTime now = DateTime.UtcNow;
            TimeSpan cpu = TimeSpan.Zero;
            try { cpu += self.TotalProcessorTime; } catch { }
            try { if (p != null && !p.HasExited) cpu += p.TotalProcessorTime; } catch { }
            if (lastCpuTime != DateTime.MinValue)
            {
                double wall = (now - lastCpuTime).TotalMilliseconds * Environment.ProcessorCount;
                if (wall > 0) CpuPercent = (float)Math.Max(0, Math.Min(100, (cpu - lastCpu).TotalMilliseconds * 100.0 / wall));
            }
            lastCpu = cpu; lastCpuTime = now;
            if (!IsRunning) Fps = 0;
        }

        /// <summary>Estimated disk use for a replay buffer of the given length.</summary>
        public long EstimateBufferBytes(int seconds)
        {
            double bps = MeasuredBytesPerSec;
            if (bps <= 0 || !IsRunning)
            {
                // nothing measured yet: guess from the settings
                double vMbps;
                if (Cfg.RateControl == "bitrate") vMbps = Cfg.BitrateMbps;
                else
                {
                    var d = Display ?? Displays.Resolve(Cfg.Display);
                    int h = Cfg.Height > 0 && Cfg.Height < d.Height ? Cfg.Height : d.Height;
                    double w = h * d.Width / (double)Math.Max(1, d.Height);
                    double[] bpp = { 0.035, 0.06, 0.1, 0.16 };
                    vMbps = w * h * WantedFps * bpp[Math.Max(0, Math.Min(3, Cfg.Quality))] / 1e6;
                    if (Cfg.Codec != "h264") vMbps *= 0.7;
                    vMbps = Math.Min(vMbps, QualityCapMbps(d));
                }
                int tracks = (Cfg.DesktopAudio ? 1 : 0) + (Cfg.MicAudio ? 1 : 0);
                if (tracks == 2 && Cfg.SeparateTracks) tracks = 3; else if (tracks == 2) tracks = 1;
                if (Cfg.DesktopAudio && Cfg.VoiceChat == "track") tracks++;
                tracks += AudioRouting.AppsOf(Cfg).Count;
                bps = (vMbps * 1e6 + tracks * Cfg.AudioBitrate * 1000.0) / 8.0 * 1.04; // + MPEG-TS overhead
            }
            return (long)(bps * (seconds + SegSeconds * 2));
        }

        /// <summary>A piece appears only when its first picture comes out of the encoder, which holds pictures back for a moment
        /// (it looks ahead). So its first picture is older than the piece: by this many seconds.</summary>
        internal double Late(Seg s)
        {
            const double Usual = 0.75, Muxer = 1.4;     // without sound there's no clock to go by; MPEG-TS starts counting at 1.4 s
            long[] zero = null;
            lock (begun) foreach (var b in begun) if (b.Key <= s.Index) zero = b.Value;
            if (zero == null) return 0;                 // not from a capture of this session
            long at = Interlocked.Read(ref zero[0]);
            if (at == 0) return Usual;
            double first = double.NaN;
            if (s.Mem != null) first = s.Mem.First;
            else
                try
                {
                    var b = new byte[188 * 700]; int n = 0, k;
                    using (var fs = new FileStream(s.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) while (n < b.Length && (k = fs.Read(b, n, b.Length - n)) > 0) n += k;
                    first = PieceReader.FirstPicture(b, n);
                }
                catch { }
            if (double.IsNaN(first)) return Usual;
            double late = (s.Created - new DateTime(at, DateTimeKind.Utc)).TotalSeconds - (first - Muxer);
            late -= Math.Round(late / 95443.7177) * 95443.7177;     // that clock starts over after 26.5 hours
            return late > -1 && late < 60 ? Math.Max(0, late) : Usual;
        }

        /// <summary>The same for the newest pieces: the middle one of three.</summary>
        double Late()
        {
            var segs = Segments();
            var l = segs.Skip(Math.Max(0, segs.Count - 4)).Take(3).Select(s => Late(s)).OrderBy(v => v).ToList();
            return l.Count == 0 ? 0 : l[l.Count / 2];
        }

        void WaitForSegmentAfter(DateTime t, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (!IsRunning) return;
                if (Segments().Any(s => s.Created > t)) return;
                Thread.Sleep(100);
            }
        }

        // ------------------------------------------------------------ saving
        public SaveResult SaveReplay(DateTime pressUtc)
        {
            lock (saveGate)
            {
                if (!IsRunning && Segments().Count == 0) return SaveResult.Fail("Instant replay is off");
                DateTime from = pressUtc.AddSeconds(-Cfg.ReplaySeconds);
                Interlocked.Exchange(ref savePinTicks, from.AddSeconds(-SegSeconds).Ticks);
                try
                {
                    // going by when the pictures were taken, not by when their piece appeared: or the last moment before the press is missing
                    double late = Late();
                    WaitForSegmentAfter(pressUtc.AddSeconds(late), SegSeconds * 1000 + 3000 + (int)(Math.Min(late, 5) * 1000));
                    var pick = Segments().Where(s => !s.Runaway && s.End.AddSeconds(-late) > from.AddSeconds(0.25) && s.Created.AddSeconds(-late) <= pressUtc).ToList();
                    if (pick.Count == 0) return SaveResult.Fail("Nothing has been recorded yet, try again in a few seconds");
                    string game = games.FolderFor(from, pressUtc);
                    var chunks = Chunks(pick, int.MaxValue);
                    if (chunks.Count > 1) chunks = chunks.Where(c => c.Count > 1 || c == chunks[chunks.Count - 1]).ToList();   // no 2-second scraps
                    return JoinParts(chunks, game, "Replay");
                }
                finally { Interlocked.Exchange(ref savePinTicks, long.MaxValue); }
            }
        }

        public void StartRecording()
        {
            if (Recording) return;
            RecordStartUtc = DateTime.UtcNow;
            Recording = true;
            if (!want || !IsRunning) Start();
            Raise();
        }

        public SaveResult StopRecording()
        {
            if (!Recording) return SaveResult.Fail("Not recording");
            DateTime stop = DateTime.UtcNow;
            DateTime start = RecordStartUtc;
            Interlocked.Exchange(ref savePinTicks, start.AddSeconds(-SegSeconds).Ticks);
            Recording = false;
            Raise();
            try
            {
                lock (saveGate)
                {
                    double late = Late();
                    WaitForSegmentAfter(stop.AddSeconds(late), SegSeconds * 1000 + 3000 + (int)(Math.Min(late, 5) * 1000));
                    var pick = Segments().Where(s => !s.Runaway && s.End.AddSeconds(-late) > start && s.Created.AddSeconds(-late) <= stop).ToList();
                    if (!Cfg.ReplayEnabled || !Allowed) Stop();
                    if (pick.Count == 0) return SaveResult.Fail("The recording was empty");
                    string game = games.FolderFor(start, stop);
                    int per = Cfg.SplitMinutes > 0 ? Math.Max(1, Cfg.SplitMinutes * 60 / SegSeconds) : int.MaxValue;
                    var chunks = Chunks(pick, per);
                    // a long recording is saved as several files of SplitMinutes each, and starts a new one where it eased off
                    return JoinParts(chunks, game, "Recording");
                }
            }
            finally { Interlocked.Exchange(ref savePinTicks, long.MaxValue); }
        }

        SaveResult JoinParts(List<List<Seg>> chunks, string game, string kind)
        {
            if (chunks.Count == 1) return Join(chunks[0], game, kind);
            string baseName = FileBaseName(game, kind);
            var total = new SaveResult { Ok = true, Game = game, Kind = kind, Parts = 0 };
            for (int part = 1; part <= chunks.Count; part++)
            {
                var r = Join(chunks[part - 1], game, kind, baseName, part);
                if (!r.Ok) { if (total.Parts == 0) return r; Log.Write("Part " + part + " failed: " + r.Error); continue; }
                if (total.Path == null) total.Path = r.Path;
                (total.Files ?? (total.Files = new List<string>())).Add(r.Path);
                total.Parts++; total.Seconds += r.Seconds; total.Bytes += r.Bytes; total.Spans.AddRange(r.Spans);
            }
            return total;
        }

        internal List<List<Seg>> Chunks(List<Seg> pick, int per)
        {
            var all = new List<List<Seg>>();
            int setup = -1;
            foreach (var s in pick)
            {
                int e = SetupOf(s.Index);
                if (all.Count == 0 || e != setup || all[all.Count - 1].Count >= per) all.Add(new List<Seg>());
                setup = e;
                all[all.Count - 1].Add(s);
            }
            return all;
        }

        string Extension { get { return Cfg.Container == "mkv" ? ".mkv" : Cfg.Container == "mov" ? ".mov" : ".mp4"; } }

        string FileBaseName(string game, string kind)
        {
            DateTime t = DateTime.Now;
            string name = Cfg.NameTemplate
                .Replace("{game}", game).Replace("{date}", t.ToString("yyyy-MM-dd")).Replace("{time}", t.ToString("HH-mm-ss"))
                .Replace("{type}", kind).Replace("{year}", t.ToString("yyyy")).Replace("{month}", t.ToString("MM")).Replace("{day}", t.ToString("dd"));
            var sb = new StringBuilder();
            foreach (char c in name) sb.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '-' : c);
            name = sb.ToString().Trim();
            if (name.Length == 0) name = "Clip " + t.ToString("yyyy-MM-dd HH-mm-ss");
            if (Cfg.NoSpaces) name = name.Replace(' ', '_');
            return name;
        }

        public string OutputPath(string game, string kind, string ext) { return OutputPath(game, ext, FileBaseName(game, kind), 0); }

        string OutputPath(string game, string ext, string name, int part)
        {
            string dir = Cfg.ClipsFolder;
            if (Cfg.OrganizeByGame) dir = Path.Combine(dir, Fmt.SafeName(game));
            Directory.CreateDirectory(dir);
            string sp = Cfg.NoSpaces ? "_" : " ";
            if (part > 0) name = name + sp + "part" + sp + part;
            string path = Path.Combine(dir, name + ext);
            for (int i = 2; File.Exists(path); i++) path = Path.Combine(dir, name + sp + "(" + i + ")" + ext);
            return path;
        }

        SaveResult Join(List<Seg> segs, string game, string kind) { return Join(segs, game, kind, null, 0); }

        SaveResult Join(List<Seg> segs, string game, string kind, string baseName, int part)
        {
            string ff = Paths.FFmpeg;
            if (ff == null) return SaveResult.Fail("ffmpeg.exe is missing");
            string outPath;
            string container = Cfg.Container;
            // the best moment goes after the name: "Counter-Strike 2 2026-12-29 21-53-18 - 3 kills on Mirage"
            double secs = (segs[segs.Count - 1].End - segs[0].Created).TotalSeconds;
            DateTime begins = segs[0].Created.AddSeconds(-Late(segs[0]));
            string best = Cfg.GameMarks ? GameEvents.Title(GameEvents.Between(begins, begins.AddSeconds(secs))) : "";
            try { outPath = OutputPath(game, Extension, baseName ?? FileBaseName(game, kind) + (best == "" ? "" : Cfg.NoSpaces ? "_-_" + Fmt.SafeName(best).Replace(' ', '_') : " - " + Fmt.SafeName(best)), part); }
            catch (Exception ex) { return SaveResult.Fail("Can't write to the clips folder: " + ex.Message); }
            string tmp = outPath + ".part";
            try
            {
                // MPEG-TS segments are designed to be joined byte-for-byte: streaming them into ffmpeg keeps the
                // original timestamps, so there are no gaps or stutters at the 2-second joints.
                var a = new StringBuilder("-hide_banner -loglevel error -y -f mpegts -i pipe:0 -map 0 -c copy -avoid_negative_ts make_zero ");
                if (container != "mkv") a.Append("-movflags +faststart ");
                a.Append("-metadata title=\"").Append(game.Replace("\"", "'")).Append(' ').Append(kind).Append("\" ");
                for (int i = 0; i < trackTitles.Count; i++)
                {
                    a.Append("-metadata:s:a:").Append(i).Append(" title=\"").Append(trackTitles[i]).Append("\" ");
                    a.Append("-metadata:s:a:").Append(i).Append(" handler_name=\"").Append(trackTitles[i]).Append("\" ");
                    a.Append("-disposition:a:").Append(i).Append(i == 0 ? " default " : " 0 ");
                }
                a.Append("-f ").Append(container == "mkv" ? "matroska" : container == "mov" ? "mov" : "mp4").Append(" \"").Append(tmp).Append('"');
                string err;
                int code = RunFeeding(ff, a.ToString(), segs, 60 * 60 * 1000, out err);
                if (code != 0 || !File.Exists(tmp))
                {
                    Log.Write("Join failed (" + code + "): " + err);
                    TryDelete(tmp);
                    return SaveResult.Fail("Saving failed: " + FirstLine(err));
                }
                File.Move(tmp, outPath);
                long bytes = new FileInfo(outPath).Length;
                Log.Write("Saved " + kind + " " + outPath + " (" + secs.ToString("0.0") + "s, " + Fmt.Size(bytes) + ")");
                var done = new SaveResult { Ok = true, Path = outPath, Game = game, Kind = kind, Seconds = secs, Bytes = bytes };
                done.Spans.Add(new KeyValuePair<DateTime, double>(begins, secs));
                return done;
            }
            catch (Exception ex)
            {
                TryDelete(tmp);
                return SaveResult.Fail("Saving failed: " + ex.Message);
            }
        }

        int RunFeeding(string exe, string args, IList<Seg> segs, int timeoutMs, out string stderr)
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardInput = true, RedirectStandardOutput = true };
            using (var p = Process.Start(psi))
            {
                var errSb = new StringBuilder();
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (errSb) errSb.AppendLine(e.Data); };
                p.OutputDataReceived += (s, e) => { };
                p.BeginErrorReadLine();
                p.BeginOutputReadLine();
                try
                {
                    Stream stdin = p.StandardInput.BaseStream;
                    byte[] buf = new byte[1 << 20];
                    foreach (var s in segs)
                    {
                        // (a piece can move from memory to the disk while this runs)
                        if (s.Mem != null && memory.CopyTo(s.Mem, stdin)) continue;
                        string f = s.Path ?? Path.Combine(bufDir, "seg_" + s.Index.ToString("0000000000", CultureInfo.InvariantCulture) + ".ts");
                        using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        {
                            int n;
                            while ((n = fs.Read(buf, 0, buf.Length)) > 0) stdin.Write(buf, 0, n);
                        }
                    }
                    stdin.Close();
                }
                catch (IOException ex) { lock (errSb) errSb.AppendLine("feed: " + ex.Message); }
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } stderr = "timed out"; return -1; }
                p.WaitForExit();
                lock (errSb) stderr = errSb.ToString();
                return p.ExitCode;
            }
        }

        static string FirstLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "unknown error";
            string l = s.Trim().Split('\n')[0].Trim();
            return l.Length > 160 ? l.Substring(0, 160) : l;
        }

        // ------------------------------------------------------------ screenshots
        public SaveResult Screenshot()
        {
            try
            {
                var d = Displays.Resolve(Cfg.Display);
                var sample = games.Current;
                string game = sample != null ? sample.Name : Cfg.DesktopFolderName;
                string path = OutputPath(game, "Screenshot", ".png");
                using (var bmp = new Bitmap(d.Width, d.Height, PixelFormat.Format32bppRgb))
                {
                    using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(d.X, d.Y, 0, 0, new Size(d.Width, d.Height), CopyPixelOperation.SourceCopy);
                    bmp.Save(path, ImageFormat.Png);
                }
                return new SaveResult { Ok = true, Path = path, Game = game, Kind = "Screenshot", Bytes = new FileInfo(path).Length };
            }
            catch (Exception ex) { return SaveResult.Fail("Screenshot failed: " + ex.Message); }
        }
    }
}
