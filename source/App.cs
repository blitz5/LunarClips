using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WF = System.Windows.Forms;
using SD = System.Drawing;

namespace Sovereign
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Native.SetProcessDPIAware();
            string cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "";
            if (cmd == "--write-icon" && args.Length > 1) { Icons.WriteIco(args[1]); return; }
            if (cmd == "--logo-png" && args.Length > 1) { Icons.WritePreview(args[1]); return; }

            if (cmd == "--plugin-host") { PluginHost.Serve(); return; }                  // see PluginHost.cs: plugins never run inside Sovereign itself
            if (cmd == "--plugin-panel") { PluginPanel.Serve(); return; }
            if (cmd == "--mic-engine") Environment.Exit(MicEngine.Elevated(args));      // the copy Windows asked you about: one job, then it ends

            if (cmd == "--check-update") Environment.Exit(Updater.Probe(args.Length > 1 ? args[1] : null, args.Length > 2 ? args[2] : null));
            if (cmd == "--check-ffmpeg")
            {
                // diagnostic: unpacks the built-in tools if needed, runs them, reports where they are
                string ff = Paths.FFmpeg, fp = Paths.FFprobe, o1 = "", o2 = "";
                int code = ff == null || fp == null ? 1 : Engine.Run(ff, "-hide_banner -version", 30000, out o1) | Engine.Run(fp, "-hide_banner -version", 30000, out o2);
                string r = "ffmpeg: " + (ff ?? "missing") + "\r\nffprobe: " + (fp ?? "missing") + "\r\n" + o1.Split('\n')[0].Trim() + "\r\n" + o2.Split('\n')[0].Trim() + "\r\nexit " + code;
                Log.Write("Tool check: " + r.Replace("\r\n", " | "));
                if (args.Length > 1) System.IO.File.WriteAllText(args[1], r);
                Environment.Exit(code);
            }

            // Lunar is now Sovereign: an old-named copy moves itself to Sovereign.exe first (see Rename.cs)
            string renamedFrom = null;
            if (cmd == "--renamed" && args.Length > 1)
            {
                renamedFrom = args[1];
                args = args.Skip(2).ToArray();
                cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "";
            }
            bool selfTest = cmd == "--self-test";
            bool trial = cmd == "--start-test" && args.Length > 1;     // the self-test: a real start, with folders of its own
            if (trial) Paths.Use(args[1]);
            bool snapshot = trial || cmd == "--ui-snapshot" || cmd == "--preset-sheet" || selfTest;   // both run next to an open Sovereign and change nothing
            if (renamedFrom == null && !snapshot && Rename.HandOver(WF.Application.ExecutablePath, args)) return;

            bool created;
            var mutex = new Mutex(true, "Sovereign.SingleInstance." + Environment.UserName, out created);
            if (!created && !snapshot && (cmd == "--updated" || cmd == "--updated-open" || renamedFrom != null))
            {
                // started by the old version as it installs this one: wait for it to finish closing
                try { created = mutex.WaitOne(TimeSpan.FromSeconds(30)); }
                catch (AbandonedMutexException) { created = true; }
            }
            if (!created && !snapshot) { Forward(cmd); return; }

            if (!snapshot)
            {
                // we hold the lock, so no other copy is using the data folders: give them their new name
                Engine.KillLeftovers();
                Paths.Migrate();
                if (renamedFrom != null) Rename.AfterHandOver(renamedFrom);
                BundleMice.Unpack();
            }

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml"))
                app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(s));
            app.DispatcherUnhandledException += (s, e) => { Log.Write("UI error: " + e.Exception); e.Handled = true; };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("Fatal: " + e.ExceptionObject);

            if (!snapshot)
            {
                var saved = Auth.ValidateSaved();
                if (!saved.Ok)
                {
                    var login = new LoginWindow();
                    if (login.ShowDialog() != true) { app.Shutdown(); GC.KeepAlive(mutex); return; }
                }
                Log.Write("Authenticated as " + Auth.Username);
            }

            LoaderWindow.OnThisThread();
            var core = new Core();
            if (trial) core.StartTrial(cmd == "--start-test" && args.Length > 2 ? args[2] : "");
            else if (selfTest) core.RunSelfCheck(args);
            else if (cmd == "--preset-sheet") core.PresetSheet(args);
            else if (snapshot) core.Snapshot(args);
            else core.Init(cmd);
            app.Run();
            GC.KeepAlive(mutex);
        }

        static void Forward(string cmd)
        {
            int code;
            switch (cmd)
            {
                case "--save": code = 1; break;
                case "--record": code = 2; break;
                case "--screenshot": code = 3; break;
                case "--toggle-replay": code = 4; break;
                case "--folder": code = 6; break;
                case "--quit": case "--exit": code = 7; break;
                case "--tray": code = 0; break;
                case "--check-updates": code = 8; break;
                default: code = 5; break;
            }
            IntPtr h = Native.FindWindow(null, Core.IpcTitle);
            if (h == IntPtr.Zero || code <= 0) return;
            // we were started by a double-click, so we may hand the running copy permission to come to the front
            if (code == 5) { uint pid; Native.GetWindowThreadProcessId(h, out pid); Native.AllowSetForegroundWindow(pid); }
            Native.PostMessage(h, Native.WM_APP + code, IntPtr.Zero, IntPtr.Zero);
        }
    }

    // ======================================================================== the app
    public class Core
    {
        public static readonly string Version = Updater.Pretty(Updater.Current);
        public const string IpcTitle = "Sovereign.IPC.Window";   // internal names stay: old copies must still find a running Sovereign
        public AppSettings S;
        public Engine Engine;
        public GameTracker Games;
        public Library Lib;
        public LookQueue Looks;   // the colour set in Sources, put on what you save
        public BlurQueue Blurs;   // motion blur, put on the clips you save
        public Crosshairs Crosshair;
        public MusicMonitor Music;
        internal readonly SoundBars Sound = new SoundBars();   // what the visualizer moves to
        public readonly MacroPlayer MacroPlay = new MacroPlayer();
        public bool MacroRecording;   // the Macros page is recording: macro hotkeys wait
        public Color AccentColor = Color.FromRgb(0x5A, 0xB4, 0xFF);
        public List<string> FailedHotkeys = new List<string>();
        public Updater Updates;
        internal Overlays Overlays;

        Dispatcher ui;
        HwndSource msg;
        WF.NotifyIcon tray;
        TrayMenu trayMenu;
        MainWindow win, tweaksWin;      // Sovereign, and Sovereign Tweaks
        internal ApoSession MicSession;  // what's open on the Mic sets page, also while its window is closed
        RecBadge badge;
        DispatcherTimer applyTimer, uiTimer;
        bool hotkeysSuspended;
        int lastIconState = -1;
        string lastIconAccent = "";
        SD.Icon trayIcon;
        string ffVersion;
        readonly object applyGate = new object();

        public Core() { NewWindow = second => new MainWindow(this, second); }

        // ------------------------------------------------------------ startup
        public void Init(string cmd)
        {
            ui = Dispatcher.CurrentDispatcher;
            bool firstRun = !File.Exists(Paths.SettingsFile);
            S = AppSettings.Load();
            if (Rename.Follow(S)) S.Save();
            if (Configs.AutoLoad(S)) S.Save();
            UseLook();
            Games = new GameTracker(S);
            Games.Start();
            Engine = new Engine(S, Games);
            Engine.Eased += (level, what) => ui.BeginInvoke(new Action(() => { if (S.Toasts) Toast.Show(this, "Your video encoder is full", char.ToUpperInvariant(what[0]) + what.Substring(1) + ", so clips keep their sound", null, null, false, "\uE9F5"); }));
            Engine.Problem += m => ui.BeginInvoke(new Action(() => { Toast.Show(this, "Capture problem", m, null, null, true); Sounds.Play(this, "error"); }));
            Engine.StateChanged += () => ui.BeginInvoke(new Action(UpdateTray));
            Lib = new Library(this);
            Looks = new LookQueue(this);
            Blur.Busy = () => Engine.IsRunning;
            Blurs = new BlurQueue(this);

            CreateMessageWindow();
            RegisterHotkeys();
            CreateTray();
            ApplyStartup();
            Music = new MusicMonitor(this);
            Overlays = new Overlays(this);
            if (Overlays.OneOfEach()) S.Save();
            Overlays.Apply();
            Crosshair = new Crosshairs(this);
            Crosshair.Apply();

            applyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            applyTimer.Tick += (s, e) => { applyTimer.Stop(); ApplyNow(); };
            uiTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            uiTimer.Tick += (s, e) => { GameGateTick(); UpdateTray(); VoiceSave.Tick(this); KeysOffTick(); };
            GameEvents.Apply(S);
            uiTimer.Start();
            Application.Current.SessionEnding += (s, e) => Shutdown();

            // "only while a game is open": look for a game before deciding whether to start
            Games.Sample();
            Engine.Allowed = !S.ReplayOnlyInGames || Games.GameRunning;
            if (S.ReplayOnlyInGames && Engine.Allowed) gameSeenUtc = DateTime.UtcNow;
            if (S.ReplayEnabled && Engine.Allowed) Engine.Start();
            if (!S.RememberMe) S.SignedIn = false;
            if (firstRun) S.Save();
            // Opening Sovereign yourself always goes through the loader. Starting with Windows (--tray)
            // stays quietly in the tray unless "Start minimized" is off; a restart after an update stays quiet too.
            if (cmd == "--updated" || cmd == "--updated-open")
            {
                Sounds.SkipWelcome();   // the window was already open before the update: no second greeting
                if (cmd == "--updated-open") ShowLoader();
                string notes = Updater.AfterUpdate();
                string first = notes.Split('\n')[0].Trim();
                if (!Trial) Toast.Show(this, "Sovereign updated", "Now on version " + Version + (first.Length > 0 ? "  ·  " + first : ""), null, null, false);
            }
            else if (cmd != "--tray" || !S.StartMinimized) ShowLoader();

            Updates = new Updater(this);
            Updates.Changed += () => ui.BeginInvoke(new Action(() => { if (win != null && win.Current == "about") win.Reload(); }));
            if (!Trial) Updates.Start();
            Log.Write("Sovereign " + Version + " started" + (cmd.StartsWith("--updated") ? " (just updated)" : ""));
        }

        public void RunOnUi(Action a) { ui.BeginInvoke(a); }

        // ------------------------------------------------------------ window + loader + profile
        LoaderWindow loader;

        public bool WindowOpen { get { return win != null || tweaksWin != null || loader != null; } }
        public bool SignedIn { get { return S.SignedIn && !string.IsNullOrWhiteSpace(S.ProfileName); } }


        /// <summary>The startup loader: real loading steps, then the profile sign-in if needed, then you pick one of the two apps.</summary>
        void ShowLoader()
        {
            if (loader != null) { loader.Activate(); return; }
            loader = new LoaderWindow(this);
            if (Trial) { loader.WindowStartupLocation = WindowStartupLocation.Manual; loader.Left = -30000; loader.Top = 0; loader.ShowActivated = loader.ShowInTaskbar = false; }
            loader.Closed += (s, e) => loader = null;
            loader.Show();
            if (!Trial) loader.Activate();
            Sounds.Welcome(this);
            // each one says what it found
            var steps = new[]
            {
                new LoadStep("unpacking recording tools", () => { if (Paths.FFmpeg == null) throw new Exception("Sovereign couldn't unpack its recording tools. Check there is free space on your C: drive."); return "recording tools ready"; }),
                new LoadStep("finding your displays", () => { int n = Displays.List().Count; return n == 1 ? "1 display" : n + " displays"; }),
                new LoadStep("warming up instant replay", () =>
                {
                    // it goes on warming up by itself: no need to wait for all of it here
                    var sw = Stopwatch.StartNew();
                    while (S.ReplayEnabled && Engine.Wanted && !Engine.IsRunning && sw.ElapsedMilliseconds < 400) Thread.Sleep(20);
                    return !S.ReplayEnabled ? "replay is off" : Engine.IsRunning ? "replay is on" : Engine.Wanted ? "replay is starting" : !Engine.Allowed ? "replay waits for a game" : "replay didn't start";
                }),
                new LoadStep("loading your clips", () => { int n = Lib.Scan().Count; return n == 0 ? "no clips yet" : n == 1 ? "1 clip" : n + " clips"; }),
            };
            loader.Run(steps, () => !SignedIn, ShowMainWindow);
        }

        /// <summary>The same window: it asks who you are whenever nobody is signed in.</summary>
        public void ShowLogin() { ShowLoader(); }

        public void SignOut()
        {
            S.SignedIn = false;
            S.Save();
            if (win != null) win.Close();
            if (tweaksWin != null) tweaksWin.Close();
            ShowLogin();
        }

        /// <summary>Opens a saved clip in the built-in player.</summary>
        public void OpenInPlayer(string path)
        {
            if (!SignedIn) { Open(path); return; }
            ShowWindow(null);
            if (win != null) win.OpenPlayer(Library.Item(path));
        }

        /// <summary>"Open Sovereign" (the tray, the hotkey): through the loader, unless the window is already open.</summary>
        public void OpenApp()
        {
            if (win != null || SignedIn && S.OpenFirst != "ask") { ShowMainWindow(null); return; }     // the loader could go to the other one
            ShowLoader();
        }

        /// <summary>The exe was started again: the loader, to pick an app, unless both are already open.</summary>
        void StartedAgain()
        {
            if (win != null && tweaksWin != null) ShowMainWindow(null); else ShowLoader();
        }

        public void ShowWindow(string page)
        {
            if (!SignedIn) { ShowLogin(); return; }
            ShowMainWindow(page);
        }

        /// <summary>Opens the app a page belongs to, at that page (null: Sovereign, as it was; "tweaks": the other one).</summary>
        void ShowMainWindow(string page)
        {
            bool second = MainWindow.IsTweak(page);
            var w = second ? tweaksWin : win;
            if (w == null)
            {
                w = NewWindow(second);
                if (switching != null) w.TakePlaceOf(switching);
                if (second) { tweaksWin = w; w.Closed += (s, e) => { tweaksWin = null; }; }
                else { win = w; w.Closed += (s, e) => { win = null; }; }
                w.Show();
            }
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            if (w.ShowActivated) { w.Activate(); w.Topmost = true; w.Topmost = false; }
            if (page != null && page != MainWindow.TweaksApp) w.Navigate(page);
        }
        MainWindow switching;

        /// <summary>From one app to the other, in the same place. The one you leave closes, unless both were open already or it's still at work.</summary>
        internal void SwitchApp(MainWindow from)
        {
            bool stays = (win != null && tweaksWin != null) || from.AtWork;
            switching = from;
            try { ShowMainWindow(from.Tweaks ? null : MainWindow.TweaksApp); } finally { switching = null; }
            if (!stays) from.Close();
        }

        internal Func<bool, MainWindow> NewWindow;      // true: Tweaks. The self-test makes them off the screen

        /// <summary>Light or dark was changed in one of the two windows: the other one follows.</summary>
        internal void RedrawOther(MainWindow here)
        {
            foreach (var w in new[] { win, tweaksWin }) if (w != null && w != here) { Themes.TitleBar(w); w.RebuildShell(); }
        }

        /// <summary>Every second, and when the switch is used: the Windows key is only held back while a game is in front.</summary>
        public void KeysOffTick()
        {
            var front = Games == null ? null : Games.Current;
            KeyGuard.Follow(KeyGuard.Parse(S.KeysOff), front != null && front.IsGame ? front.Pid : 0);
        }

        // ------------------------------------------------------------ tray
        void CreateTray()
        {
            tray = new WF.NotifyIcon { Visible = !Trial, Text = "Sovereign" };
            tray.MouseClick += (s, e) => { if (e.Button == WF.MouseButtons.Left) OpenApp(); else if (e.Button == WF.MouseButtons.Right) OpenTrayMenu(); };
            UpdateTray();
        }

        void OpenTrayMenu()
        {
            if (trayMenu != null) trayMenu.Close();
            var m = new TrayMenu(this);
            m.Closed += (s, e) => { if (trayMenu == m) trayMenu = null; };
            trayMenu = m;
            m.Open();
        }

        /// <summary>A little later, on the window thread.</summary>
        internal void After(int ms, Action then)
        {
            if (ms <= 0) { ui.BeginInvoke(then); return; }
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (s, e) => { t.Stop(); then(); };
            t.Start();
        }

        /// <summary>What it's doing right now, in a few words.</summary>
        internal string StatusText()
        {
            return Engine.Recording ? "Recording  " + Fmt.Duration((DateTime.UtcNow - Engine.RecordStartUtc).TotalSeconds)
                : Engine.IsRunning ? "Instant replay on  ·  " + MainWindow.LengthText(S.ReplaySeconds)
                : Engine.Wanted ? "Starting…" : WaitingForGame ? "Waiting for a game" : "Instant replay off";
        }

        void UpdateTray()
        {
            if (tray == null) return;
            int state = Engine.Recording ? 2 : Engine.IsRunning ? 1 : 0;
            if (state != lastIconState || S.Accent != lastIconAccent)
            {
                SD.Icon old = trayIcon;
                trayIcon = Icons.Tray(state);
                tray.Icon = trayIcon;
                if (old != null) { Native.DestroyIcon(old.Handle); old.Dispose(); }
                lastIconState = state;
                lastIconAccent = S.Accent;
            }
            string tip = "Sovereign  ·  " + StatusText();
            tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
            if (trayMenu != null) trayMenu.Refresh();

            if (Engine.Recording && S.RecordingOverlay)
            {
                if (badge == null) { badge = new RecBadge(this); badge.Show(); }
                badge.SetTime((DateTime.UtcNow - Engine.RecordStartUtc).TotalSeconds);
            }
            else if (badge != null) { badge.Close(); badge = null; }
        }

        // ------------------------------------------------------------ hotkeys + command line
        void CreateMessageWindow()
        {
            var p = new HwndSourceParameters(Trial ? IpcTitle + ".Test" : IpcTitle) { Width = 0, Height = 0, PositionX = 0, PositionY = 0, WindowStyle = 0 };
            msg = new HwndSource(p);
            msg.AddHook(WndProc);
        }

        IntPtr WndProc(IntPtr hwnd, int m, IntPtr w, IntPtr l, ref bool handled)
        {
            if (m == Native.WM_HOTKEY) { handled = true; Command(w.ToInt32()); }
            else if (m == Native.WM_APP + 5) { handled = true; StartedAgain(); }
            else if (m > Native.WM_APP && m <= Native.WM_APP + 8) { handled = true; Command(m - Native.WM_APP); }
            return IntPtr.Zero;
        }

        void Command(int c)
        {
            switch (c)
            {
                case 1: SaveReplay(); break;
                case 2: ToggleRecording(); break;
                case 3: Screenshot(); break;
                case 4: SetReplay(!S.ReplayEnabled, true); break;
                case 5: OpenApp(); break;
                case 6: OpenClipsFolder(); break;
                case 7: Shutdown(); break;
                case 8: if (Updates != null) Updates.CheckNow(); break;
                case 20: if (Crosshair != null) Crosshair.Toggle(); break;
                case 21: MacroPlay.Stop(); break;
                default: if (c >= 100 && c < 100 + Macro.MaxMacros) PlayMacro(c - 100); break;
            }
        }

        /// <summary>A macro's hotkey: plays it, or stops it if it's already playing.</summary>
        void PlayMacro(int index)
        {
            if (!S.MacrosOn || MacroRecording) return;
            if (MacroPlay.Playing && MacroPlay.PlayingIndex == index) { MacroPlay.Stop(); return; }
            var list = Macro.ParseAll(S.Macros);
            if (index < list.Count && list[index].Steps.Count > 0) MacroPlay.Play(list[index], index);
        }

        void RegisterHotkeys()
        {
            if (msg == null || Trial) return;
            for (int id = 1; id <= 5; id++) Native.UnregisterHotKey(msg.Handle, id);
            Native.UnregisterHotKey(msg.Handle, 20);
            Native.UnregisterHotKey(msg.Handle, 21);
            for (int id = 100; id < 100 + Macro.MaxMacros; id++) Native.UnregisterHotKey(msg.Handle, id);
            FailedHotkeys.Clear();
            if (hotkeysSuspended) return;
            Reg(1, S.HotkeySaveReplay);
            Reg(2, S.HotkeyRecord);
            Reg(3, S.HotkeyScreenshot);
            Reg(4, S.HotkeyToggleReplay);
            Reg(5, S.HotkeyOpenApp);
            Reg(20, S.HotkeyCrosshair);
            foreach (var kv in MacroPlayer.Hotkeys(S)) Reg(kv.Key, kv.Value);
            if (!S.MacrosOn) MacroPlay.Stop();
        }

        void Reg(int id, string hk)
        {
            uint mods; WF.Keys key;
            if (!Hotkey.TryParse(hk, out mods, out key)) return;
            if (!Native.RegisterHotKey(msg.Handle, id, mods | Hotkey.MOD_NOREPEAT, (uint)key))
            {
                FailedHotkeys.Add(hk);
                Log.Write("Hotkey " + hk + " is taken by another app");
            }
        }

        public void SuspendHotkeys(bool suspend) { hotkeysSuspended = suspend; RegisterHotkeys(); }
        public void ApplyHotkeysNow() { RegisterHotkeys(); UpdateTray(); }

        // ------------------------------------------------------------ actions
        public void SaveReplay()
        {
            if (!Engine.IsRunning)
            {
                if (WaitingForGame)
                {
                    Toast.Show(this, "Waiting for a game", "Instant replay starts by itself when a game opens. To clip anything, turn off \"Only while a game is open\".", null, null, true);
                    Sounds.Play(this, "error");
                    return;
                }
                Toast.Show(this, "Instant replay is off", Engine.Wanted ? "It's still starting, try again in a moment." : "Turn it on in Sovereign to save clips.", null, null, true);
                Sounds.Play(this, "error");
                return;
            }
            DateTime press = DateTime.UtcNow;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                SaveResult r = Engine.SaveReplay(press);
                ui.BeginInvoke(new Action(() => AfterSave(r)));
            });
        }

        /// <summary>The colour set went on (or couldn't): what's on the clipboard has to fit Discord, and a coloured
        /// clip can come out bigger than it was.</summary>
        /// <summary>Motion blur on a saved clip (not on recordings), once its colour set is on.</summary>
        void ToBlur(SaveResult r, string first)
        {
            if (Blurs == null || r.Kind != "Replay") return;
            var files = r.Files != null && r.Files.Count > 0 ? r.Files : new List<string> { r.Path };
            for (int i = 0; i < files.Count; i++) Blurs.Add(i == 0 && first != null ? first : files[i]);
        }

        void AfterLook(SaveResult r, string path, bool fitted)
        {
            ToBlur(r, path);
            if (S.CopyToClipboard && r.Kind != "Screenshot")
            {
                bool fits = path == r.Path ? Share.Fits(S, r.Path) : fitted;
                if (!fits) ShareClip(r.Path, 0, 0, true);
                else if (!fitted) CopyToClipboard(r.Path);   // it waited for the colour set, and now it fits
            }
            if (win != null)
            {
                if (win.Current == "home" || win.Current == "clips") win.Reload();
                else win.LookDone();
                win.CountClips();
            }
        }

        public void ToggleRecording()
        {
            if (Engine.Recording)
            {
                Sounds.Play(this, "stop");
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    SaveResult r = Engine.StopRecording();
                    ui.BeginInvoke(new Action(() => AfterSave(r)));
                });
            }
            else
            {
                Engine.StartRecording();
                Sounds.Play(this, "start");
                if (S.Toasts && !S.RecordingOverlay) Toast.Show(this, "Recording", "Press " + Hotkey.Pretty(S.HotkeyRecord) + " to stop", null, null, false, "\uE7C8");
            }
            UpdateTray();
        }

        public void Screenshot()
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                SaveResult r = Engine.Screenshot();
                ui.BeginInvoke(new Action(() => AfterSave(r)));
            });
        }

        void AfterSave(SaveResult r)
        {
            UpdateTray();
            if (!r.Ok)
            {
                Toast.Show(this, "Couldn't save", r.Error, null, null, true);
                Sounds.Play(this, "error");
                return;
            }
            if (r.Kind == "Recording") foreach (string part in r.Files != null && r.Files.Count > 0 ? r.Files : new List<string> { r.Path }) Recordings.Set(part, true);
            if (S.GameMarks && r.Kind != "Screenshot")
            {
                var made = r.Files != null && r.Files.Count > 0 ? r.Files : new List<string> { r.Path };
                for (int i = 0; i < made.Count && i < r.Spans.Count; i++) { string t = GameEvents.Mark(made[i], r.Spans[i].Key, r.Spans[i].Value); if (r.Title == "") r.Title = t; }
            }
            Sounds.Play(this, r.Kind == "Screenshot" ? "shot" : "saved");
            string title = r.Kind == "Replay" ? (r.Parts > 1 ? "Clip saved in " + r.Parts + " parts" : "Clip saved") : r.Kind == "Recording" ? (r.Parts > 1 ? "Recording saved in " + r.Parts + " parts" : "Recording saved") : "Screenshot saved";
            string sub = r.Game + "  ·  " + (r.Kind == "Screenshot" ? "PNG" : Fmt.Duration(r.Seconds)) + "  ·  " + Fmt.Size(r.Bytes);
            if (r.Title != "" && r.Parts <= 1) title += ": " + r.Title;
            if (S.Toasts) Toast.Show(this, title, sub, r.Path, r.Path, false);
            // a colour set showing in Sources goes on in the background, then the file is swapped in under the same name
            bool fitted = !S.CopyToClipboard || r.Kind == "Screenshot" || Share.Fits(S, r.Path);
            bool look = Looks != null && Looks.Add(r, path => AfterLook(r, path, fitted));
            if (!look) ToBlur(r, null);
            if (S.CopyToClipboard)
            {
                // too big for Discord: copy a version that fits instead (made on the graphics card, below normal priority),
                // once the colour set is on
                if (fitted) CopyToClipboard(r.Path);
                else if (!look) ShareClip(r.Path, 0, 0, true);
            }
            if (S.OpenFolderAfterSave) Reveal(r.Path);
            if (win != null && (win.Current == "home" || win.Current == "clips")) win.Reload();
            if (win != null) win.CountClips();
            if (S.MaxStorageGB > 0) { var s = S; ThreadPool.QueueUserWorkItem(_ => Library.EnforceLimit(s)); }
        }

        public void SetReplay(bool on) { SetReplay(on, false); }
        public void SetReplay(bool on, bool announce)
        {
            S.ReplayEnabled = on;
            S.Save();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                lock (applyGate)
                {
                    if (on) { if (Engine.Allowed) Engine.Start(); }
                    else if (!Engine.Recording) Engine.Stop();
                }
            });
            string sub = !on ? "Nothing is being recorded in the background"
                : Engine.Allowed ? "Keeping the last " + MainWindow.LengthText(S.ReplaySeconds) : "It starts by itself when you open a game";
            if (announce && S.Toasts) Toast.Show(this, on ? "Instant replay on" : "Instant replay off", sub, null, null, false, on ? "\uE81C" : "\uE769");
            UpdateTray();
        }

        // ------------------------------------------------------------ only while a game is open
        DateTime gameSeenUtc = DateTime.MinValue;

        /// <summary>Replay is switched on but no game is open, so it is waiting (see "Only while a game is open").</summary>
        public bool WaitingForGame { get { return S.ReplayEnabled && !Engine.Allowed && !Engine.IsRunning && !Engine.Recording; } }

        /// <summary>Every second: start the buffer when a game opens, stop it a minute after the last one closes
        /// (a minute, so a crash, a restart or a last save after closing don't lose anything).</summary>
        void GameGateTick()
        {
            if (Games == null || Engine == null) return;
            if (S.ReplayOnlyInGames && Games.GameRunning) gameSeenUtc = DateTime.UtcNow;
            bool allowed = !S.ReplayOnlyInGames || (DateTime.UtcNow - gameSeenUtc).TotalSeconds < 60;
            if (allowed == Engine.Allowed) return;
            Engine.Allowed = allowed;
            if (!S.ReplayEnabled) return;
            Log.Write(allowed ? "Instant replay: a game is open, starting" : "Instant replay: no game open, waiting for one");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                lock (applyGate)
                {
                    if (Engine.Allowed) Engine.Start();
                    else if (!Engine.Recording) Engine.Stop();
                }
            });
        }

        // ------------------------------------------------------------ sharing
        /// <summary>Puts a version of the clip (or the part a..b of it) that fits the Discord upload limit on the
        /// clipboard. background: just saved while you play, so use the graphics card and stay quiet until it's ready.</summary>
        public void ShareClip(string path, double a, double b, bool background)
        {
            if (!File.Exists(path)) return;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".png" || ext == ".jpg")
            {
                CopyToClipboard(path);
                Toast.Show(this, "Copied", "Paste it into Discord with Ctrl+V", null, null, false, "\uE8C8");
                return;
            }
            if (!background) Toast.Show(this, "Getting it ready for Discord\u2026", "Fitting it under " + S.ShareLimitMB + " MB. This takes a few seconds.", null, null, false, "\uE72D");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var r = Share.Make(this, path, a, b, background);
                ui.BeginInvoke(new Action(() =>
                {
                    if (!r.Ok)
                    {
                        Toast.Show(this, "Couldn't make a Discord copy", r.Error, null, null, true);
                        Sounds.Play(this, "error");
                        return;
                    }
                    CopyToClipboard(r.Path);
                    if (background && !S.Toasts) return;
                    Toast.Show(this, "Ready to paste", r.Detail + "  \u00B7  " + Fmt.Size(r.Bytes) + "  \u00B7  Ctrl+V in Discord", r.Path, r.Path, false);
                }));
            });
        }

        // ------------------------------------------------------------ clip files
        /// <summary>Renames a clip in its folder (keeps the extension). Returns the new path, or null with a reason.</summary>
        public string RenameClip(string path, string name, out string error)
        {
            error = "";
            var sb = new StringBuilder();
            foreach (char c in (name ?? "").Trim()) sb.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 || c < 32 ? ' ' : c);
            name = sb.ToString().Trim().TrimEnd('.').Trim();
            if (name.Length == 0) { error = "Type a name first"; return null; }
            if (name.Length > 120) name = name.Substring(0, 120).Trim();
            string dir = Path.GetDirectoryName(path), ext = Path.GetExtension(path);
            string dst = Path.Combine(dir, name + ext);
            if (dst == path) return path;
            if (Blurs != null) Blurs.Free(path);
            bool caseOnly = string.Equals(dst, path, StringComparison.OrdinalIgnoreCase);
            if (!caseOnly && File.Exists(dst)) { error = "There's already a clip called \"" + name + "\" in that folder"; return null; }
            try
            {
                if (caseOnly) { string tmp = path + ".renaming"; File.Move(path, tmp); File.Move(tmp, dst); }
                else File.Move(path, dst);
            }
            catch (Exception ex) { error = "Couldn't rename it: " + ex.Message; return null; }
            Favorites.Moved(path, dst);
            Recordings.Moved(path, dst);
            ClipNotes.Moved(path, dst);
            if (Blurs != null) Blurs.Moved(path, dst);
            Log.Write("Renamed " + path + " -> " + dst);
            return dst;
        }

        public void Redetect()
        {
            S.PipelineCache = "";
            S.Save();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                lock (applyGate)
                {
                    Engine.PipelineId = "";
                    if (Engine.Wanted && !Engine.Recording) { Engine.Stop(); Engine.Start(); }
                }
            });
        }

        /// <summary>Called on every settings edit. Saves and applies shortly after the last change.</summary>
        public void Changed()
        {
            if (applyTimer == null) return;
            applyTimer.Stop();
            applyTimer.Start();
        }

        void ApplyNow()
        {
            S.Normalize();
            S.Save();
            GameGateTick();
            var cfg = S;
            ThreadPool.QueueUserWorkItem(_ => { lock (applyGate) Engine.Apply(cfg); });
            RegisterHotkeys();
            ApplyStartup();
            UpdateTray();
            if (Overlays != null) Overlays.Apply();   // the recorded screen or your colour may have changed
        }

        /// <summary>Light or dark, the app's colour, its sizes and its language, as they're set, for everything made from now on.</summary>
        internal void UseLook()
        {
            Themes.Colour = S.StyleColour;
            Zoom.Apply(S);
            Lang.Apply(S.Language);
            Themes.Apply(S.Theme);
            ApplyAccent();
        }

        /// <summary>The same, and the app's windows that are open change along.</summary>
        internal void Restyle() { UseLook(); RedrawOther(null); Changed(); }

        public void ApplyAccent()
        {
            Color c;
            try { c = (Color)ColorConverter.ConvertFromString(S.Accent); }
            catch { c = Color.FromRgb(0x5A, 0xB4, 0xFF); }
            AccentColor = c;   // your overlays' colour; the window has its own (Themes.Accent)
            SetAccentBrushes(Themes.Accent);
            if (tray != null) UpdateTray();
        }

        /// <summary>A few made-up colour sets, for pictures of the pages.</summary>
        static void SampleSets()
        {
            Directory.CreateDirectory(ColorSets.Folder);
            if (ColorSets.List().Count == 0) Lut.Write(Path.Combine(ColorSets.Folder, "Sample_warm.cube"), 17, "Sample warm", (r, g, b) => new[] { Math.Min(1, r * 1.12 + 0.04), Math.Min(1, g * 1.02 + 0.01), b * 0.8 });
            if (ColorSets.List().Count == 1)
            {
                Lut.Write(Path.Combine(ColorSets.Folder, "Teal_and_orange.cube"), 17, "Teal and orange", (r, g, b) =>
                {
                    double l = 0.3 * r + 0.59 * g + 0.11 * b;
                    return new[] { Math.Min(1, l + (r - l) * 1.1 + (l - 0.5) * 0.18), Math.Min(1, l + (g - l) * 1.05), Math.Max(0, Math.Min(1, l + (b - l) * 1.1 - (l - 0.5) * 0.22)) };
                });
                Lut.Write(Path.Combine(ColorSets.Folder, "Faded_film.cube"), 17, "Faded film", (r, g, b) => new[] { 0.08 + r * 0.84, 0.07 + g * 0.82, 0.1 + b * 0.78 });
            }
        }

        /// <summary>Puts a colour on the window's buttons, switches and picked things. Text on it turns white or dark so
        /// it stays readable.</summary>
        public static void SetAccentBrushes(Color c)
        {
            c = Themes.Shown(c);   // deepened a little on the light look, so it reads on white
            var res = Application.Current.Resources;
            double l = ColorPick.Luminance(c);
            Color ink = Color.FromRgb(0x0B, 0x0B, 0x0D);
            res["AccentBrush"] = FrozenBrush(c);
            res["AccentSoftBrush"] = FrozenBrush(Color.FromArgb(0x33, c.R, c.G, c.B));
            res["AccentInkBrush"] = FrozenBrush(l > 0.18 ? ink : Colors.White);        // buttons: dark text unless the colour is dark
            res["AccentChipTextBrush"] = FrozenBrush(l > 0.5 ? ink : Colors.White);    // the picked option in a row: white unless the colour is light
        }

        static SolidColorBrush FrozenBrush(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        void ApplyStartup()
        {
            if (Trial) return;
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (k == null) return;
                    string want = "\"" + WF.Application.ExecutablePath + "\" --tray";
                    if (k.GetValue(Rename.Was) != null) k.DeleteValue(Rename.Was, false);   // the entry from before the rename
                    object cur = k.GetValue(Rename.Now);
                    if (S.StartWithWindows) { if (!want.Equals(cur as string)) k.SetValue(Rename.Now, want); }
                    else if (cur != null) k.DeleteValue(Rename.Now, false);
                }
            }
            catch (Exception ex) { Log.Write("Startup setting failed: " + ex.Message); }
        }

        public void ResetSettings()
        {
            var fresh = new AppSettings();
            foreach (FieldInfo f in typeof(AppSettings).GetFields(BindingFlags.Public | BindingFlags.Instance))
                if (f.Name != "PipelineCache") f.SetValue(S, f.GetValue(fresh));
            UseLook();
            RedrawOther(null);
            Changed();
        }

        public void CopyToClipboard(string path)
        {
            try
            {
                var sc = new StringCollection();
                sc.Add(path);
                Clipboard.SetFileDropList(sc);
            }
            catch (Exception ex) { Log.Write("Clipboard: " + ex.Message); }
        }

        /// <summary>Into the Recycle Bin (the self-test puts its own files somewhere else).</summary>
        internal static Action<string> Recycle = path => Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);

        public void Delete(string path)
        {
            try
            {
                if (Blurs != null) { Blurs.Free(path); Blurs.Drop(path); }
                Recycle(path);
                EditRender.FreeUp(path);   // the untouched recording of an edited clip goes with it
                ClipNotes.Forget(path);
                Favorites.Set(path, false);
                Recordings.Set(path, false);
            }
            catch (Exception ex) { Log.Write("Delete failed: " + ex.Message); }
        }

        internal void OpenClipsFolder()
        {
            try { Directory.CreateDirectory(S.ClipsFolder); } catch { }
            Open(S.ClipsFolder);
        }

        public static void Open(string path)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Write("Open failed: " + ex.Message); }
        }

        public static void Reveal(string path)
        {
            try { Process.Start("explorer.exe", "/select,\"" + path + "\""); }
            catch (Exception ex) { Log.Write("Reveal failed: " + ex.Message); }
        }

        public string FfmpegVersion()
        {
            if (ffVersion != null) return ffVersion;
            string ff = Paths.FFmpeg;
            if (ff == null) return ffVersion = "ffmpeg.exe not found";
            try
            {
                string outp;
                Engine.Run(ff, "-hide_banner -version", 5000, out outp);
                string first = outp.Split('\n')[0].Trim();
                int c = first.IndexOf(" Copyright", StringComparison.Ordinal);
                if (c > 0) first = first.Substring(0, c);
                ffVersion = first + "  ·  " + ff;
            }
            catch { ffVersion = ff; }
            return ffVersion;
        }

        public void Shutdown()
        {
            if (Updates != null) Updates.Stop();
            MacroPlay.Stop();   // lets go of anything a macro is holding
            VoiceSave.Stop();
            if (Overlays != null) Overlays.Shutdown();
            PluginHost.Stop();
            if (MicSession != null && MicSession.Files.Any(f => f.Changed)) { S.MicEditor = MicSession.ToString(true); S.Save(); }   // it's there again next time
            try
            {
                if (Engine.Recording)
                {
                    SaveResult r = Engine.StopRecording();
                    Log.Write("Saved recording on exit: " + r.Ok + " " + r.Path);
                }
                Engine.Stop();
            }
            catch { }
            if (tray != null) { var t = tray; tray = null; t.Visible = false; t.Dispose(); }
            if (msg != null) { for (int id = 1; id <= 5; id++) Native.UnregisterHotKey(msg.Handle, id); }
            Application.Current.Shutdown();
        }

        // ------------------------------------------------------------ self-test (see SelfCheck.cs)
        /// <summary>A copy the self-test started: everything a real start does, but off the screen, without an icon, hotkeys or updates,
        /// and with its own folders.</summary>
        internal static bool Trial;

        /// <summary>Starts like that, waits until one of the apps is open, writes down how it went and closes again.</summary>
        internal void StartTrial(string how)
        {
            Trial = true;
            NewWindow = second => new MainWindow(this, second) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
            var clock = Stopwatch.StartNew();
            Init(how);
            var look = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            bool quiet = how == "--tray", clicked = false;
            look.Tick += (s, e) =>
            {
                if (quiet && !clicked && clock.ElapsedMilliseconds > 1500) { clicked = true; if (loader == null && win == null) OpenApp(); }     // the icon by the clock
                bool open = win != null && win.IsLoaded || tweaksWin != null && tweaksWin.IsLoaded;
                if (!open && loader != null && loader.Waits && S.OpenFirst == "ask") { loader.SovereignKey.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); return; }
                if (!(open && loader == null) && !(loader != null && loader.AtLogin) && clock.ElapsedMilliseconds < 20000) return;
                look.Stop();
                File.WriteAllText(Path.Combine(Paths.Local, "result.txt"), (open ? tweaksWin != null ? "enhancements" : "sovereign" : loader != null ? "still in the startup window" : "nothing") + " " + clock.ElapsedMilliseconds);
                Shutdown();
            };
            look.Start();
        }

        public void RunSelfCheck(string[] args)
        {
            ui = Dispatcher.CurrentDispatcher;
            S = AppSettings.Load();
            Themes.Apply("dark");
            ApplyAccent();
            Games = new GameTracker(S);
            Games.Start();
            Engine = new Engine(S, Games);
            Lib = new Library(this);
            var t = new Thread(() =>
            {
                try { SelfCheck.Run(this, args); }
                catch (Exception ex) { Log.Write("Self-test: " + ex); }
                ui.BeginInvoke(new Action(() => Application.Current.Shutdown()));
            }) { IsBackground = true, Name = "SelfTest" };
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
        }

        // ------------------------------------------------------------ UI snapshots (for testing the look without clicking)
        public void Snapshot(string[] args)
        {
            ui = Dispatcher.CurrentDispatcher;
            S = AppSettings.Load();
            if (args.Length > 2) S.ClipsFolder = args[2];
            Themes.Apply("dark");
            ApplyAccent();
            Games = new GameTracker(S);
            Games.Start();
            Engine = new Engine(S, Games);
            Lib = new Library(this);
            Overlays = new Overlays(this) { Live = false };   // the page only: nothing goes on your screen
            Crosshair = new Crosshairs(this) { Live = false };
            Music = new MusicMonitor(this);
            SnapshotMusic();

            string outDir = args.Length > 1 ? args[1] : Path.Combine(Paths.Local, "snapshots");
            CoverFiles.Folder = Path.Combine(outDir, "covers");
            SnapshotPreviewSetup();
            Directory.CreateDirectory(outDir);
            string[] pages = { "home", "clips", "capture", "audio", "hotkeys", "general", "games", "about", "overlays", "crosshair", "music", "utilities", "configs", "clipping", "clipset" };
            win = new MainWindow(this) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
            win.SelectedSource = Overlays.InputId;
            win.Show();
            var lw1 = new LoaderWindow(this) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 900, ShowActivated = false, ShowInTaskbar = false };
            lw1.Show();
            lw1.ShowLoadingAt(0.62, "loading your clips");
            var lw2 = new LoaderWindow(this) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -29000, Top = 900, ShowActivated = false, ShowInTaskbar = false };
            lw2.Show();
            lw2.ShowLogin(p => { });
            int i = -1;
            bool playerShown = false;
            int picStep = 0, colourStep = 0, bigStep = 0, lightStep = 0;
            string[] lightPages = { "home", "clips", "clipping", "clipset", "overlays", "crosshair", "music", "utilities", "configs", "general", "audio" };
            double keepWidth = 0;
            Window popout = null;
            string oldPic = S.ProfileAvatar;
            // colour sets from the snapshot folder (a sample if it has none), never your own library
            ColorSets.Folder = Path.Combine(outDir, "colorsets");
            GameIcons.Folder = Path.Combine(outDir, "icons");
            AppSettings.SaveTo = Path.Combine(outDir, "saved-settings.ini");
            Directory.CreateDirectory(ColorSets.Folder);
            SampleSets();
            // one of your clips shown as a recording (marked in a list in the snapshot folder, not your own)
            Recordings.FileName = Path.Combine(outDir, "recordings.txt");
            try { File.Delete(Recordings.FileName); } catch { }
            var asRecording = Lib.Scan().Where(c => !c.IsImage).OrderByDescending(c => c.Bytes).FirstOrDefault();
            if (asRecording != null) Recordings.Set(asRecording.Path, true);
            // made-up configs, and the Utilities page part-way through its jobs
            Configs.Folder = Path.Combine(outDir, "configs");
            try { if (Directory.Exists(Configs.Folder)) Directory.Delete(Configs.Folder, true); } catch { }
            Configs.Save("Ranked", Configs.Capture(S));
            var tourney = Configs.Capture(S);
            tourney["Fps"] = "144"; tourney["HotkeySaveReplay"] = "F8"; tourney["CrosshairOn"] = "True"; tourney["StatsOverlay"] = "False";
            Configs.Save("Tournament", tourney);
            var chill = Configs.Capture(S);
            chill["Accent"] = "#FF6B9A"; chill["Fps"] = "30"; chill["ReplaySeconds"] = "120";
            Configs.Save("Chill streams", chill);
            MainWindow.SnapshotTools();
            S.ColorSet = ColorSets.List()[0].Name;   // in memory only
            S.LookSet = S.ColorSet;
            S.LookOn = true;
            S.LookStrength = 80;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
            t.Tick += (s, e) =>
            {
                try
                {
                    // pages added later are numbered from 30, after the snapshots of the first nine
                    if (i >= 0 && i < pages.Length) Render((FrameworkElement)win.Content, Path.Combine(outDir, (i < 9 ? (i + 1).ToString("00") : new[] { "30", "34", "37", "38", "39", "56", "57" }[i - 9]) + "-" + pages[i] + ".png"));
                    if (i >= 0 && i < pages.Length && pages[i] == "clips") SnapshotClipStates(Path.Combine(outDir, "13-clips-select.png"));
                    if (i >= 0 && i < pages.Length && pages[i] == "general") SnapshotColorPicker(Path.Combine(outDir, "17-color-picker.png"));
                    if (i >= 0 && i < pages.Length && pages[i] == "overlays") SnapshotOverlays(outDir);
                    if (i >= 0 && i < pages.Length && pages[i] == "crosshair") SnapshotScrolled(outDir, "31-crosshair-look", "32-crosshair-presets");
                    if (i >= 0 && i < pages.Length && pages[i] == "music") SnapshotScrolled(outDir, "34b-music-middle", "34c-music-lyrics");

                    if (i >= 0 && i < pages.Length && pages[i] == "audio")
                    {
                        // and further down, where the microphone is
                        var root = (FrameworkElement)win.Content;
                        var sv = Descendants(root).OfType<System.Windows.Controls.ScrollViewer>().LastOrDefault(v => v.ScrollableHeight > 0);
                        if (sv != null) { sv.ScrollToVerticalOffset(Math.Max(0, sv.ScrollableHeight - 120)); root.UpdateLayout(); Render(root, Path.Combine(outDir, "26-audio-mic.png")); sv.ScrollToHome(); root.UpdateLayout(); }
                    }
                    i++;
                    if (i < pages.Length) { win.Navigate(pages[i]); return; }
                    // the big live preview, the first overlay picked
                    if (bigStep == 0) { bigStep = 1; win.SelectedSource = Overlays.CoverPrefix + "channel.png"; win.Navigate("overlays"); popout = win.OpenLivePreview(false); return; }
                    if (bigStep == 1)
                    {
                        bigStep = 2;
                        Render((FrameworkElement)win.Content, Path.Combine(outDir, "24-overlays-picture.png"));
                        Render((FrameworkElement)popout.Content, Path.Combine(outDir, "23-live-preview.png"));
                        popout.Close();
                        keepWidth = win.Width;
                        win.Width = 900;   // the narrowest window
                        return;
                    }
                    if (bigStep == 2)
                    {
                        bigStep = 3;
                        Render((FrameworkElement)win.Content, Path.Combine(outDir, "25-overlays-narrow.png"));
                        win.Width = keepWidth;
                        win.SelectedSource = Overlays.LookId;
                        win.Navigate("overlays");
                        return;
                    }
                    if (bigStep == 3)
                    {
                        bigStep = 4;
                        Render((FrameworkElement)win.Content, Path.Combine(outDir, "27-overlays-look.png"));
                        win.SelectedSource = Overlays.StatsId;
                        win.Navigate("overlays");
                        return;
                    }
                    if (bigStep == 4)
                    {
                        bigStep = 5;
                        Render((FrameworkElement)win.Content, Path.Combine(outDir, "28-overlays-stats.png"));
                    }
                    // General again with a sample profile picture (in memory only: snapshots never save settings)
                    if (picStep == 0)
                    {
                        picStep = 1;
                        string pic = Path.Combine(outDir, "sample-picture.png");
                        SelfCheck.TestPicture(pic, 300, 200, 1);
                        S.ProfileAvatar = pic;
                        win.RefreshSideProfile();
                        win.Navigate("general");
                        return;
                    }
                    if (picStep == 1)
                    {
                        picStep = 2;
                        Render((FrameworkElement)win.Content, Path.Combine(outDir, "16-profile-picture.png"));
                        S.ProfileAvatar = oldPic;
                        win.RefreshSideProfile();
                    }
                    // the light look: the same pages again
                    if (lightStep <= lightPages.Length)
                    {
                        if (lightStep == 0) { Themes.Apply("light"); ApplyAccent(); win.RebuildShell(); }
                        else Render((FrameworkElement)win.Content, Path.Combine(outDir, (40 + lightStep - 1) + "-light-" + lightPages[lightStep - 1] + ".png"));
                        lightStep++;
                        if (lightStep <= lightPages.Length) { win.Navigate(lightPages[lightStep - 1]); return; }
                        Themes.Apply("dark"); ApplyAccent(); win.RebuildShell();
                        return;
                    }
                    if (!playerShown)
                    {
                        playerShown = true;
                        var clip = Lib.Scan().FirstOrDefault(c => !c.IsImage);
                        if (clip != null) { win.Navigate("clips"); win.OpenPlayer(clip); return; }
                    }
                    else if (colourStep == 0)
                    {
                        Render((FrameworkElement)win.Content, Path.Combine(outDir, "12-player.png"));
                        // then the colour sets panel, once its preview has had a moment to draw
                        colourStep = 1;
                        var cb = Descendants((FrameworkElement)win.Content).OfType<System.Windows.Controls.Button>().FirstOrDefault(b => (b.ToolTip as string ?? "").StartsWith("Colour sets"));
                        if (cb != null) { cb.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); return; }
                    }
                    else if (colourStep == 1) Render((FrameworkElement)win.Content, Path.Combine(outDir, "19-player-colour.png"));
                    Render((FrameworkElement)lw1.Content, Path.Combine(outDir, "10-loader.png"));
                    Render((FrameworkElement)lw2.Content, Path.Combine(outDir, "11-login.png"));
                    System.Windows.Controls.Border media;
                    var toast = Toast.Build(this, "Clip saved", "Roblox  ·  0:30  ·  48 MB", "x.mp4", "x.mp4", false, null, out media, () => { });
                    toast.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    toast.Arrange(new Rect(toast.DesiredSize));
                    toast.UpdateLayout();
                    Render(toast, Path.Combine(outDir, "09-toast.png"));
                }
                catch (Exception ex) { Log.Write("Snapshot failed: " + ex); }
                t.Stop();
                Application.Current.Shutdown();
            };
            t.Start();
        }

        /// <summary>The Clips page in select mode, one clip ticked and the mouse over another (for snapshots).</summary>
        void SnapshotClipStates(string path)
        {
            var root = (FrameworkElement)win.Content;
            root.UpdateLayout();
            var all = Descendants(root).ToList();
            var select = all.OfType<System.Windows.Controls.Button>().FirstOrDefault(b => b.ToolTip is string && ((string)b.ToolTip).StartsWith("Pick several clips"));
            var tiles = all.OfType<TilePanel>().FirstOrDefault();
            if (select == null || tiles == null || tiles.Children.Count == 0) { Log.Write("Snapshot: no clips to show selected"); return; }
            select.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            var last = (System.Windows.Controls.Border)tiles.Children[tiles.Children.Count - 1];
            var thumbHost = (UIElement)((System.Windows.Controls.StackPanel)last.Child).Children[0];
            thumbHost.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            if (tiles.Children.Count > 1)
                tiles.Children[0].RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = System.Windows.Input.Mouse.MouseEnterEvent });
            root.UpdateLayout();
            Render(root, path);

            // the menu a right-click (or the ⋯ button) opens, and the rename box
            var clip = Lib.Scan().FirstOrDefault(c => !c.IsImage);
            if (clip == null) return;
            string folder = Path.GetDirectoryName(path);
            var pop = UI.Menu(root, false, win.ClipMenu(clip, () => { }));
            var menu = (FrameworkElement)pop.Child;
            menu.UpdateLayout();
            Render(menu, Path.Combine(folder, "14-menu.png"));
            pop.IsOpen = false;
            win.RenameDialog(clip, null);
            root.UpdateLayout();
            // skip the fade-in, or the picture catches the box before it appears
            foreach (var b in Descendants(root).OfType<System.Windows.Controls.Border>().Where(b => b.Width == 460).ToList())
            {
                b.BeginAnimation(UIElement.OpacityProperty, null);
                b.Opacity = 1;
                b.RenderTransform = Transform.Identity;
            }
            root.UpdateLayout();
            Render(root, Path.Combine(folder, "15-rename.png"));
            win.CloseOverlay();
        }

        static IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int k = 0; k < n; k++)
            {
                var ch = VisualTreeHelper.GetChild(root, k);
                yield return ch;
                foreach (var d in Descendants(ch)) yield return d;
            }
        }

        /// <summary>The General page with the colour picker open under the profile colour (the picker is a popup, its
        /// own window, so it is drawn onto the page here).</summary>
        void SnapshotColorPicker(string path)
        {
            var root = (FrameworkElement)win.Content;
            var pill = Descendants(root).OfType<System.Windows.Controls.Border>().FirstOrDefault(b => (b.ToolTip as string ?? "").StartsWith("Your colour"));
            if (pill == null) { Log.Write("Snapshot: no colour picker on General (a profile picture is set)"); return; }
            var panel = new ColorPanel(S.Accent);
            panel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            panel.Arrange(new Rect(panel.DesiredSize));
            panel.UpdateLayout();
            Point at = pill.TranslatePoint(new Point(ColorPick.OffsetFor(pill, panel.DesiredSize.Width), pill.ActualHeight), root);
            int w = (int)Math.Ceiling(root.ActualWidth), h = (int)Math.Ceiling(root.ActualHeight);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(UI.B("BgBrush"), null, new Rect(0, 0, w, h));
                dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, w, h));
                dc.DrawRectangle(new VisualBrush(panel) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(-40, -40, panel.DesiredSize.Width + 80, panel.DesiredSize.Height + 80), ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(at.X - 40, at.Y - 40, panel.DesiredSize.Width + 80, panel.DesiredSize.Height + 80) }, null, new Rect(at.X - 40, at.Y - 40, panel.DesiredSize.Width + 80, panel.DesiredSize.Height + 80));
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = File.Create(path)) enc.Save(fs);
            // and the bottom of the page, where the accent colour is
            var scroll = Descendants(root).OfType<System.Windows.Controls.ScrollViewer>().FirstOrDefault();
            if (scroll != null) { scroll.ScrollToEnd(); root.UpdateLayout(); Render(root, Path.Combine(Path.GetDirectoryName(path), "18-general-bottom.png")); scroll.ScrollToHome(); root.UpdateLayout(); }
        }

        /// <summary>The keys-and-mouse overlay with a few keys held, over a dark picture (Sovereign's mouse, and the one in
        /// mouse.png from the snapshot folder if there is one), and a hand cam frame.</summary>
        void SnapshotOverlays(string outDir)
        {
            string own = Path.Combine(outDir, "mouse.png");
            for (int k = 0; k < 2; k++)
            {
                var pic = k == 0 ? null : Overlays.LoadPicture(own);
                if (k == 1 && pic == null) break;
                var v = new InputVisual(true, true, AccentColor, pic);
                foreach (int vk in new[] { 0x57, 0x41, 0x10 }) v.Key(vk, true);
                v.Button(0, true);
                if (k == 0) v.Button(3, true);
                var host = new System.Windows.Controls.Border { Background = new LinearGradientBrush(Color.FromRgb(0x5B, 0x6E, 0x7F), Color.FromRgb(0xC9, 0xC2, 0xB0), 30), Padding = new Thickness(24), Child = new System.Windows.Controls.Viewbox { Width = 560, Child = v } };
                host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                host.Arrange(new Rect(host.DesiredSize));
                host.UpdateLayout();
                Render(host, Path.Combine(outDir, k == 0 ? "20-input-overlay.png" : "21-input-own-mouse.png"));
            }
            var bmp = new WriteableBitmap(CamFeed.W, CamFeed.H, 96, 96, PixelFormats.Bgr32, null);
            var px = new byte[CamFeed.W * CamFeed.H * 4];
            for (int y = 0; y < CamFeed.H; y++) for (int x = 0; x < CamFeed.W; x++) { int o = (y * CamFeed.W + x) * 4; px[o] = (byte)(x * 255 / CamFeed.W); px[o + 1] = (byte)(y * 255 / CamFeed.H); px[o + 2] = 140; }
            bmp.WritePixels(new Int32Rect(0, 0, CamFeed.W, CamFeed.H), px, CamFeed.W * 4, 0);
            var cams = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            cams.Children.Add(new System.Windows.Controls.Viewbox { Width = 320, Child = new CamView(bmp, "rounded", true, AccentColor) });
            cams.Children.Add(new System.Windows.Controls.Viewbox { Width = 180, Margin = new Thickness(24, 0, 0, 0), Child = new CamView(bmp, "circle", false, AccentColor) });
            var camHost = new System.Windows.Controls.Border { Background = UI.Hex("#2E2E33"), Padding = new Thickness(24), Child = cams };
            camHost.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            camHost.Arrange(new Rect(camHost.DesiredSize));
            camHost.UpdateLayout();
            Render(camHost, Path.Combine(outDir, "22-hand-cam.png"));

            // the separate pieces: the keys, WASD and the mouse, a few things held
            var pieces = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            foreach (string piece in new[] { "full", "wasd", "mouse" })
            {
                var pv = new InputVisual(piece == "mouse" ? null : piece, piece == "mouse", AccentColor, null);
                pv.Key(0x57, true); pv.Key(0x20, true); pv.Button(1, true);
                pieces.Children.Add(new System.Windows.Controls.Viewbox { Height = pv.Height * 1.4, Width = pv.Width * 1.4, Margin = new Thickness(0, 0, 28, 0), VerticalAlignment = VerticalAlignment.Bottom, Child = pv });
            }
            var piecesHost = new System.Windows.Controls.Border { Background = new LinearGradientBrush(Color.FromRgb(0x5B, 0x6E, 0x7F), Color.FromRgb(0xC9, 0xC2, 0xB0), 30), Padding = new Thickness(24, 24, 0, 24), Child = pieces };
            piecesHost.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            piecesHost.Arrange(new Rect(piecesHost.DesiredSize));
            piecesHost.UpdateLayout();
            Render(piecesHost, Path.Combine(outDir, "33-input-pieces.png"));

            // the song and lyrics overlays, made-up
            var musicHost = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            string lookWas = S.MusicLook;
            foreach (string look in new[] { MusicPanel.Names, MusicPanel.Shine })
            {
                S.MusicLook = look;
                var st = new MusicStack(this, Overlays.MusicIds, false, true);
                musicHost.Children.Add(new System.Windows.Controls.Viewbox { Width = st.Width * 2, Height = st.Height * 2, Margin = new Thickness(0, 0, 24, 0), VerticalAlignment = VerticalAlignment.Top, Child = st });
            }
            S.MusicLook = lookWas;
            var musicBack = new System.Windows.Controls.Border { Background = new LinearGradientBrush(Color.FromRgb(0x3E, 0x5F, 0x46), Color.FromRgb(0xB8, 0xC9, 0xA3), 90), Padding = new Thickness(24), Child = musicHost };
            musicBack.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            musicBack.Arrange(new Rect(musicBack.DesiredSize));
            musicBack.UpdateLayout();
            Render(musicBack, Path.Combine(outDir, "35-music-overlays.png"));

            // the performance overlay with made-up numbers: in a row, in a list, and without its box
            var sample = new StatsReading { Fps = 143.6, Cpu = 23.4, Gpu = 87.2, VramGb = 5.43, RamGb = 11.24, RamTotalGb = 31.9, PingMs = 18 };
            var statsHost = new System.Windows.Controls.StackPanel();
            const string all = "fps,cpu,gpu,vram,ram,ping,time";
            var rowV = new StatsVisual(all, false, true, AccentColor); rowV.Show(sample);
            var listV = new StatsVisual("fps,cpu,gpu,ram,ping", true, true, AccentColor); listV.Show(sample);
            var bare = new StatsVisual("fps,cpu,gpu,ping", Color.FromRgb(0xE2, 0xE2, 0xE2)); bare.Show(new StatsReading { Fps = 60, Cpu = 9, Gpu = 41, RamGb = 7.9 });
            rowV.HorizontalAlignment = listV.HorizontalAlignment = bare.HorizontalAlignment = HorizontalAlignment.Left;
            listV.Margin = bare.Margin = new Thickness(0, 18, 0, 0);
            statsHost.Children.Add(rowV); statsHost.Children.Add(listV); statsHost.Children.Add(bare);
            var statsBack = new System.Windows.Controls.Border { Background = new LinearGradientBrush(Color.FromRgb(0x6E, 0x9C, 0xC8), Color.FromRgb(0xD8, 0xE4, 0xEA), 90), Padding = new Thickness(24), Child = statsHost };
            statsBack.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            statsBack.Arrange(new Rect(statsBack.DesiredSize));
            statsBack.UpdateLayout();
            Render(statsBack, Path.Combine(outDir, "29-stats-overlay.png"));
        }

        /// <summary>A made-up song with made-up lyrics (Sovereign's own words) for the Music page: nothing is looked up and
        /// your real player isn't read.</summary>
        void SnapshotMusic()
        {
            var cover = MusicStack.SampleCover;
            // always 41.5 s in, however long the snapshots take
            MusicMonitor.TestSource = () => new SongInfo { App = "Spotify", Title = "Paper Lanterns", Artist = "The Night Shift", Album = "Low Tide", Length = TimeSpan.FromSeconds(214), Position = TimeSpan.FromSeconds(41.5), PositionAt = DateTime.UtcNow, Playing = true, Shuffle = true, Repeat = "none", Art = cover };
            MusicMonitor.TestLyrics = s => new Lyrics { Lines = Lyrics.ParseLrc(SampleLrc) };
            S.LyricsOn = true;
            Music.Poll();
            Thread.Sleep(300);   // the made-up lyrics are "found" on another thread
            Music.Poll();
        }

        /// <summary>Sovereign's own made-up words, for snapshots and tests.</summary>
        public const string SampleLrc = "[00:30.00]Paper lanterns on the water\n[00:34.20]Drifting where the harbour ends\n[00:38.40]Every light a little smaller\n[00:42.10]Every wave a way to mend\n[00:46.00]\n[00:49.50]Hold the rope and count to seven\n[00:53.80]Let the evening do the rest\n[00:58.00]Paper lanterns on the water\n[01:02.30]Going home the way they know best";

        /// <summary>The page further down: halfway, then the bottom.</summary>
        void SnapshotScrolled(string outDir, string middle, string bottom)
        {
            var root = (FrameworkElement)win.Content;
            System.Windows.Controls.ScrollViewer sv = null;
            var stack = new Stack<DependencyObject>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var d = stack.Pop();
                var s = d as System.Windows.Controls.ScrollViewer;
                if (s != null && s.ScrollableHeight > 0 && (sv == null || s.ActualHeight > sv.ActualHeight)) sv = s;   // the page, not a box inside it
                for (int k = 0; k < VisualTreeHelper.GetChildrenCount(d); k++) stack.Push(VisualTreeHelper.GetChild(d, k));
            }
            if (sv == null) return;
            sv.ScrollToVerticalOffset(sv.ScrollableHeight / 2);
            root.UpdateLayout();
            Render(root, Path.Combine(outDir, middle + ".png"));
            sv.ScrollToVerticalOffset(sv.ScrollableHeight);
            root.UpdateLayout();
            Render(root, Path.Combine(outDir, bottom + ".png"));
            sv.ScrollToHome();
            root.UpdateLayout();
        }

        /// <summary>A made-up screen with made-up overlays on it for the live preview in snapshots. Nothing goes on your
        /// screen and your real screen is never copied.</summary>
        void SnapshotPreviewSetup()
        {
            OverlayScreen.Scale = 1;
            OverlayScreen.Bounds = new Rect(0, 0, 1920, 1080);
            var cam = new WriteableBitmap(CamFeed.W, CamFeed.H, 96, 96, PixelFormats.Bgr32, null);
            var px = new byte[CamFeed.W * CamFeed.H * 4];
            for (int y = 0; y < CamFeed.H; y++) for (int x = 0; x < CamFeed.W; x++) { int o = (y * CamFeed.W + x) * 4; px[o] = (byte)(90 + x * 80 / CamFeed.W); px[o + 1] = (byte)(70 + y * 60 / CamFeed.H); px[o + 2] = 120; }
            cam.WritePixels(new Int32Rect(0, 0, CamFeed.W, CamFeed.H), px, CamFeed.W * 4, 0);
            Color accent = AccentColor;
            Func<FrameworkElement> badge = () => new System.Windows.Controls.Border
            {
                Width = 420, Height = 120, CornerRadius = new CornerRadius(22), Background = new LinearGradientBrush(Color.FromRgb(0xFF, 0x7A, 0x59), Color.FromRgb(0xC1, 0x3B, 0x8F), 0),
                Child = new System.Windows.Controls.TextBlock { Text = "GG  ·  my channel", FontSize = 46, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            Func<FrameworkElement> sticker = () => new System.Windows.Shapes.Ellipse { Width = 200, Height = 200, Fill = new RadialGradientBrush(Color.FromRgb(0xFF, 0xD8, 0x4D), Color.FromRgb(0xE0, 0x8A, 0x1E)) };
            // the pictures' files, so their thumbnails show (in the snapshot folder, never Sovereign's own)
            Directory.CreateDirectory(CoverFiles.Folder);
            SavePng(badge(), CoverFiles.PathOf("channel.png"));
            SavePng(sticker(), CoverFiles.PathOf("sticker.png"));
            // made-up sources, in memory only: snapshots never save settings
            S.InputOverlay = true;
            S.HandCam = true;
            S.Covers = CoverFiles.Format(new List<Cover>
            {
                new Cover { File = "channel.png", Place = new OverlayPlace(0.70, 0.05, 0.24), Opacity = 100, On = true },
                new Cover { File = "sticker.png", Place = new OverlayPlace(0.45, 0.4, 0.1), Opacity = 80, On = false }
            });
            S.StatsOverlay = true;
            S.StatsShow = "fps,cpu,gpu,ram,ping";
            S.StatsPingHost = "1.1.1.1";
            S.SourceOrder = "stats|cover:channel.png|input|cam|cover:sticker.png";
            S.SourceLocks = "cam";
            var makers = new List<Func<FrameworkElement>>
            {
                () => { var v = new InputVisual(true, true, accent, null); v.Key(0x57, true); v.Key(0x10, true); v.Button(0, true); return v; },
                badge,
                () => new CamView(cam, "rounded", true, accent),
                () => { var v = new StatsVisual(S.StatsShow, false, true, accent); v.Show(new StatsReading { Fps = 143.6, Cpu = 23.4, Gpu = 87.2, RamGb = 11.24, PingMs = 18 }); return v; }
            };
            string[] ids = { Overlays.InputId, Overlays.CoverPrefix + "channel.png", Overlays.CamId, Overlays.StatsId };
            var places = new[] { Overlays.DefaultInput, new OverlayPlace(0.70, 0.05, 0.24), Overlays.DefaultCam, new OverlayPlace(0.012, 0.025, 0.3) };
            var wins = new Dictionary<string, OverlayWindow>();
            var scene = new System.Windows.Controls.Canvas { Width = 960, Height = 540, Background = new LinearGradientBrush(Color.FromRgb(0x2F, 0x5C, 0x8C), Color.FromRgb(0x9C, 0xC2, 0xD9), 90) };
            Action<double, double, double, double, string> block = (x, y, w, h, c) =>
            {
                var r = new System.Windows.Shapes.Rectangle { Width = w, Height = h, Fill = UI.Hex(c), RadiusX = 3, RadiusY = 3 };
                System.Windows.Controls.Canvas.SetLeft(r, x);
                System.Windows.Controls.Canvas.SetTop(r, y);
                scene.Children.Add(r);
            };
            block(0, 330, 960, 210, "#3F6B34");
            block(90, 220, 150, 120, "#7A5638");
            block(600, 180, 230, 160, "#5D6878");
            block(650, 120, 60, 60, "#5D6878");
            block(420, 290, 60, 60, "#C9A227");
            block(477, 268, 6, 2, "#FFFFFF");
            block(479, 266, 2, 6, "#FFFFFF");
            for (int k = 0; k < makers.Count; k++)
            {
                var place = places[k];
                var content = makers[k]();
                content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double aspect = content.Height > 0 && content.Width > 0 ? content.Height / content.Width : content.DesiredSize.Height / content.DesiredSize.Width;
                var w = new OverlayWindow(Overlays.WindowName(ids[k]), content, aspect, () => place, p => { });
                wins[ids[k]] = w;
                var vb = new System.Windows.Controls.Viewbox { Width = w.Width / 2, Height = w.Height / 2, Child = makers[k]() };
                System.Windows.Controls.Canvas.SetLeft(vb, w.Left / 2);
                System.Windows.Controls.Canvas.SetTop(vb, w.Top / 2);
                scene.Children.Add(vb);
            }
            scene.Measure(new Size(960, 540));
            scene.Arrange(new Rect(0, 0, 960, 540));
            scene.UpdateLayout();
            var rtb = new RenderTargetBitmap(960, 540, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(scene);
            rtb.Freeze();
            LivePreview.TestPicture = rtb;
            Overlays.TestWindows = wins;
        }

        /// <summary>Every ready-made overlay on sheets, resting and pressed, to look them over (--preset-sheet folder [group]).</summary>
        public void PresetSheet(string[] args)
        {
            S = new AppSettings();
            // lang=de tint=#5AB4FF zoom=125 (the small windows) menu=125
            Func<string, string, string> look = (name, normal) => args.Where(a => a.StartsWith(name + "=")).Select(a => a.Substring(name.Length + 1)).DefaultIfEmpty(normal).First();
            S.Language = look("lang", "en"); S.StyleColour = look("tint", ""); S.WindowScale = int.Parse(look("zoom", "100")); S.MenuScale = int.Parse(look("menu", "100"));
            args = args.Where(a => !a.StartsWith("lang=") && !a.StartsWith("tint=") && !a.StartsWith("zoom=") && !a.StartsWith("menu=")).ToArray();
            UseLook();
            string outDir = args[1];
            if (S.Language != "en") { Lang.Missed = new SortedSet<string>(); AppDomain.CurrentDomain.ProcessExit += (s, e) => File.WriteAllLines(Path.Combine(outDir, "missed.txt"), Lang.Missed); }
            Directory.CreateDirectory(outDir);
            Configs.Folder = Path.Combine(outDir, "configs");     // not your own ones, in a picture
            foreach (string a in args) if (a.StartsWith("mice=")) MicePhotos.Folder = a.Substring(5);
            args = args.Where(a => !a.StartsWith("mice=")).ToArray();
            Presets.ReadPhotos();
            if (args.Length > 2 && args[2].StartsWith("one:"))
            {
                // one preset, large, with a few keys and the left button down
                var p = Presets.Find(args[2].Substring(4));
                double k = args.Length > 3 ? double.Parse(args[3], CultureInfo.InvariantCulture) : 2;
                var v = p.Build(null, AccentColor, true);
                var i = v as IInputView;
                if (i != null) { foreach (int vk in new[] { 0x31, 0x57, 0x20 }) i.Press(vk, true); i.Button(0, true); }
                SavePng(new System.Windows.Controls.Border { Background = Ink.B(Ink.Hex("#2B2F3A")), Child = new System.Windows.Controls.Viewbox { Width = v.Width * k, Height = v.Height * k, Child = v } }, Path.Combine(outDir, "one-" + p.Id + ".png"));
                Environment.Exit(0);
            }
            if (args.Length > 2 && args[2] == "editor") { if (args.Contains("light")) Themes.Apply("light"); SelfCheck.EditorSheet(outDir, args); return; }
            if (args.Length > 2 && args[2] == "loader") { if (args.Contains("light")) Themes.Apply("light"); LoaderSheet(outDir, !args.Contains("light") && !args.Contains("still")); return; }
            if (args.Length > 2 && args[2].StartsWith("window:"))
            {
                // the Overlays page off the screen, at one group (then presets to add, size=WxH, keys=F1.F2 for the last one, and props for its settings)
                AppSettings.SaveTo = Path.Combine(outDir, "window-settings.ini");   // never your own
                MicSets.TestFolder = SelfCheck.MicSetFolder(Path.Combine(outDir, "apo"));
                if (args.Contains("noapo")) MicSets.TestState = MicSets.State.NotInstalled;
                if (args.Contains("noton")) MicSets.TestState = MicSets.State.NotOnThisMic;
                SelfCheck.MadeUpPc(Path.Combine(outDir, "pc"), args.Contains("noapo") ? "" : args.Contains("builtin") ? "ours" : args.Contains("moved") ? "ours, old" : "old");
                InputTweaks.Test = SelfCheck.MadeUpInput();
                if (args.Contains("changed")) { InputTweaks.Set(S, "accel", InputTweaks.AccelOff); InputTweaks.SetRepeat(S, 200, 45); S.KeysOff = "5B 5C"; InputTweaks.Set(S, "popups", InputTweaks.PopupsSet(false)); MicSets.Use("Sovereign\\Deep.txt"); }
                foreach (string a in args) if (a.StartsWith("glow=")) { var g = a.Substring(5).Split(','); S.TweakGlow = MainWindow.GlowColours.First(x => x[0] == g[0])[1]; if (g.Length > 1) S.TweakLight = int.Parse(g[1]); }
                bool tweaks = MainWindow.IsTweak(args[2].Substring(7).Replace("page-", ""));
                if (tweaks) SampleMacros();
                ui = Dispatcher.CurrentDispatcher;
                Games = new GameTracker(S);
                Engine = new Engine(S, Games);
                Lib = new Library(this);
                Overlays = new Overlays(this) { Live = false };
                Crosshair = new Crosshairs(this) { Live = false };
                Music = new MusicMonitor(this);
                SnapshotMusic();
                if (args.Contains("nolyrics")) { var song = MusicMonitor.TestSource; MusicMonitor.TestLyrics = s => null; MusicMonitor.TestSource = () => { var s = song(); s.Title = "Harbour Light"; return s; }; Music.Poll(); }
                foreach (string a in args.Where(x => x.StartsWith("mic="))) S.MicDevice = a.Substring(4);      // one that isn't connected, say
                if (args.Contains("silent")) { MusicMonitor.TestSource = () => null; S.LyricsOn = false; Music.Poll(); }
                foreach (string a in args) if (a.StartsWith("music=")) S.MusicLook = a.Substring(6);
                var w = new MainWindow(this, tweaks) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
                if (!tweaks) { w.Width = 1194; w.Height = 770; }
                win = w;
                S.ClipsFolder = outDir;
                foreach (string a in args) if (a.StartsWith("lib=")) S.ClipsFolder = a.Substring(4);
                Favorites.FileName = Path.Combine(outDir, "favorites.txt");
                Recordings.FileName = Path.Combine(outDir, "recordings.txt");
                ClipNotes.FileName = Path.Combine(outDir, "clips.json");
                foreach (var c in Lib.Scan()) { if (c.Name.StartsWith("Recording")) Recordings.Set(c.Path, true); if (c.Name.EndsWith("best")) Favorites.Set(c.Path, true); }
                w.Show();
                OverlayScreen.Scale = 1;
                OverlayScreen.Bounds = new Rect(0, 0, 1920, 1080);
                string last = null, colour = null;
                foreach (string a in args.Skip(3))
                {
                    if (a.StartsWith("size=")) { w.Width = double.Parse(a.Substring(5).Split('x')[0]); w.Height = double.Parse(a.Substring(5).Split('x')[1]); }
                    else if (a.StartsWith("keys=")) Overlays.SetUse(last, u => u.Keys = a.Substring(5).Split('.').Select(k => int.Parse(k, NumberStyles.HexNumber)).ToArray());
                    else if (a == "stats" || Overlays.MusicIds.Contains(a) || a == "cam") { Overlays.Add(a); last = a; }
                    else if (a.StartsWith("colour=")) colour = a.Substring(7);
                    else if (a == "sets") { ColorSets.Folder = Path.Combine(outDir, "colorsets"); SampleSets(); S.LookSet = "Teal and orange"; Overlays.Add(Overlays.LookId); }
                    else if (a != "onscreen" && a != "light" && a != "play" && a != "fill" && a != "running" && a != "silent" && a != "nolyrics" && !a.StartsWith("mic=") && !a.StartsWith("music=") && !a.StartsWith("find=") && !a.StartsWith("down=") && !a.StartsWith("lib=") && !a.StartsWith("over=")) { Overlays.AddPreset(a); last = Overlays.PresetPrefix + a; }
                }
                if (colour != null) w.ColourAll(colour);
                if (args.Contains("light")) w.SetTheme("light");
                // a made-up game with them on top, never your real screen
                var scene = new System.Windows.Controls.Canvas { Width = 960, Height = 540, Background = new LinearGradientBrush(Color.FromRgb(0x86, 0xB6, 0xE0), Color.FromRgb(0x4E, 0x7A, 0x52), 90) };
                var wins = new Dictionary<string, OverlayWindow>();
                foreach (string one in Overlays.Order())
                {
                    string id = one;
                    if (id == Overlays.LookId) continue;
                    var kind = OverlayKind.Find(OverlayKind.Of(id));
                    bool example;
                    var v = w.KindArt(kind, id, out example);
                    var ow = new OverlayWindow(Overlays.NameOf(id), v, v.Height / v.Width, () => Overlays.PlaceOf(id), q => { });
                    wins[id] = ow;
                    var box = new System.Windows.Controls.Viewbox { Width = ow.Width / 2, Height = ow.Height / 2, Child = w.KindArt(kind, id, out example) };
                    System.Windows.Controls.Canvas.SetLeft(box, ow.Left / 2);
                    System.Windows.Controls.Canvas.SetTop(box, ow.Top / 2);
                    scene.Children.Add(box);
                }
                scene.Measure(new Size(960, 540));
                scene.Arrange(new Rect(0, 0, 960, 540));
                scene.UpdateLayout();
                var shot = new RenderTargetBitmap(960, 540, 96, 96, PixelFormats.Pbgra32);
                shot.Render(scene);
                shot.Freeze();
                LivePreview.TestPicture = shot;
                Overlays.TestWindows = wins;
                string view = args[2].Substring(7);
                if (last != null && (view == "screen" || OverlayKind.Of(last) == view || OverlayKind.SortOf(last) == view)) w.SelectedSource = last;
                if (args.Contains("onscreen")) typeof(MainWindow).GetField("stageScreen", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(w, true);
                if (args.Contains("running"))
                {
                    // as it looks with the replay on: a stand-in for the capture, nothing is recorded
                    var any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
                    var stand = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"), "-n 20 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
                    typeof(Engine).GetField("StartedUtc", any).SetValue(Engine, DateTime.UtcNow);
                    typeof(Engine).GetField("proc", any).SetValue(Engine, stand);
                }
                bool whole = view.StartsWith("page-");
                if (whole)
                {
                    w.Navigate(view.Substring(5));
                    if (args.Contains("play")) w.OpenPlayer(w.PlayList[1]);
                    if (args.Contains("fill")) w.FillWindow(true);
                    SelfCheck.TurnTo(w, args);
                    foreach (string a in args) if (a.StartsWith("down=")) w.ScrollDown(double.Parse(a.Substring(5)));
                    var after = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2600) };
                    after.Tick += (s, e) => { after.Stop(); w.UpdateLayout(); Render((FrameworkElement)w.Content, Path.Combine(outDir, "window.png")); Environment.Exit(0); };
                    after.Start();
                    return;
                }
                w.OpenKind(view);
                foreach (string a in args) if (a.StartsWith("find=")) w.OverlaySearch.Text = a.Substring(5);
                var done = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                done.Tick += (s, e) =>
                {
                    if (w.Picker != null && w.Picker.Drawn < w.Picker.Shown || view == "cards" && !w.CardsDrawn) return;
                    done.Stop();
                    foreach (string a in args) if (a.StartsWith("over="))
                    {
                        // as it looks with the pointer on this card
                        var c = w.Cards.First(x => x.Kind.Id == a.Substring(5));
                        w.PointAt(c, c.Picture);
                        c.Box.BorderBrush = UI.B("PanelOnLineBrush");
                    }
                    w.UpdateLayout();
                    Render((FrameworkElement)w.Content, Path.Combine(outDir, "window.png"));
                    Environment.Exit(0);
                };
                done.Start();
                return;
            }
            foreach (string group in Presets.Groups.Select(g => g[0]))
            {
                if (args.Length > 2 && args[2] != group) continue;
                var list = Presets.All.Where(p => p.Group == group).ToList();
                if (list.Count == 0) continue;
                int cols = group == "board" ? 3 : group == "mice" ? 8 : group == "clicks" || group == "wasd" ? 6 : 4;
                double tw = 1920.0 / cols, th = group == "board" ? 210 : group == "mice" ? 260 : group == "clicks" || group == "wasd" ? 170 : 200;
                var wrap = new System.Windows.Controls.WrapPanel { Width = cols * tw, Background = new LinearGradientBrush(Color.FromRgb(0x5B, 0x7F, 0xA6), Color.FromRgb(0x3E, 0x5C, 0x46), 90) };
                foreach (var p in list)
                {
                    var both = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    foreach (bool down in new[] { false, true })
                    {
                        var v = p.Build(null, AccentColor, true);
                        var i = v as IInputView;
                        if (down && i != null && args.Length > 3 && args[3] == "wheel") { KeysView.Hold = true; i.Wheel(120); }
                        else if (down && i != null) { foreach (int vk in new[] { 0x57, 0x44, 0x20, 0x26, 0x31, 0x5A, 0x4B, 0x65 }) i.Press(vk, true); i.Button(0, true); i.Button(3, true); i.Wheel(120); if (v is IMouse) { i.Button(2, true); i.Button(4, true); i.Button(1, true); } }
                        double room = (tw - 14) / 2, s = Math.Min(room / v.Width, (th - 26) / v.Height);
                        both.Children.Add(new System.Windows.Controls.Viewbox { Width = v.Width * s, Height = v.Height * s, Child = v, Margin = new Thickness(2) });
                    }
                    var g = new System.Windows.Controls.Grid { Width = tw, Height = th };
                    g.Children.Add(both);
                    g.Children.Add(new System.Windows.Controls.TextBlock { Text = p.Id + "  " + p.Name, FontSize = 11, Foreground = System.Windows.Media.Brushes.White, Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(4, 1, 4, 1) });
                    wrap.Children.Add(g);
                }
                SavePng(wrap, Path.Combine(outDir, group + ".png"));
            }
            Environment.Exit(0);
        }

        /// <summary>Two made-up macros, for pictures.</summary>
        void SampleMacros()
        {
            S.MacrosOn = true;
            S.HotkeyStopMacros = "Ctrl+Alt+End";
            S.Macros = "Quick build;F6;once;3;100;k+11,w40,k-11,w25,k+1E,w30,k-1E,w60,m+0,w45,m-0|Inventory sort;Alt+F7;times;4;150;k+17,w55,k-17,w120,v-120,w80,v-120,w200,m+1,w70,m-1,w300,K+1C,w40,K-1C" + (Environment.GetCommandLineArgs().Contains("made") ? "|Hello World;F4;once;3;100;tHello%20World;nodelay|Smooth drag;F8;once;3;100;x200:400,m+0,g500:400:250,m-0;nodelay" : "");
        }

        /// <summary>--preset-sheet folder loader: the startup window off the screen with a made-up name, every state it can be
        /// in as a picture, then all of it running (frames.raw: bare pictures, one after another; frames.txt says how many a second).</summary>
        async void LoaderSheet(string outDir, bool film)
        {
            AppSettings.SaveTo = Path.Combine(outDir, "loader-settings.ini");   // never your own
            ui = Dispatcher.CurrentDispatcher;
            LoaderWindow.OnThisThread();
            Func<string, LoaderWindow> open = name =>
            {
                S.ProfileName = name;
                var w = new LoaderWindow(this) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
                w.Show();
                return w;
            };
            Action<LoaderWindow, string, double> save = (w, file, k) =>
            {
                var root = (FrameworkElement)System.Windows.Media.VisualTreeHelper.GetChild(w, 0);
                var back = new DrawingVisual();
                using (var dc = back.RenderOpen()) dc.DrawRectangle(Ink.B(Ink.Hex("#0E0E10")), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
                var rtb = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * k), (int)Math.Ceiling(root.ActualHeight * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
                rtb.Render(back);
                rtb.Render(root);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using (var fs = File.Create(Path.Combine(outDir, file))) enc.Save(fs);
            };
            Func<int, string, Func<string>> takes = (ms, found) => () => { Thread.Sleep(ms); return found; };
            Action<System.Windows.Controls.Button> click = b => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Action<LoaderWindow, Action> run = (w, finished) => w.Run(new[]
            {
                new LoadStep("unpacking recording tools", takes(60, "recording tools ready")), new LoadStep("finding your displays", takes(40, "2 displays")),
                new LoadStep("warming up instant replay", takes(260, "replay is on")), new LoadStep("loading your clips", takes(70, "148 clips"))
            }, () => !SignedIn, p => finished());
            // the states: loading, ready and waiting, signing in the first time and again, no name, a step that failed
            var shown = new Dictionary<string, LoaderWindow>();
            S.SignedIn = true;
            shown["loading"] = open("alex"); shown["loading"].ShowLoadingAt(0.62, "loading your clips");
            shown["ready"] = open("alex"); shown["ready"].Run(new[] { new LoadStep("finding your displays", takes(40, "2 displays")), new LoadStep("warming up instant replay", takes(40, "replay is on")), new LoadStep("loading your clips", takes(40, "148 clips")) }, () => false, p => { });
            shown["settings"] = open("alex"); shown["settings"].ShowLoadingAt(1, ""); click(shown["settings"].Gear);
            shown["about"] = open("alex"); shown["about"].ShowLoadingAt(1, ""); click(shown["about"].Gear); click(shown["about"].AboutKey);
            shown["picked"] = open("alex"); shown["picked"].ShowLoadingAt(0.4, "warming up instant replay"); click(shown["picked"].EnhancementsKey);
            shown["failed"] = open("a very long name that never ends");
            shown["failed"].Run(new[] { new LoadStep("unpacking recording tools", () => { throw new Exception("Sovereign couldn't unpack its recording tools. Check there is free space on your C: drive."); }), new LoadStep("finding your displays", takes(40, "2 displays")) }, () => false, p => { });
            S.SignedIn = false; shown["first"] = open(""); run(shown["first"], () => { });
            shown["noname"] = open(""); shown["noname"].ShowLogin(p => { }); click(shown["noname"].Enter);
            shown["login"] = open("alex"); run(shown["login"], () => { });
            await System.Threading.Tasks.Task.Delay(1600);
            foreach (var one in shown) save(one.Value, one.Key + "-100.png", 1);
            save(shown["login"], "login-150.png", 1.5); save(shown["loading"], "loading-150.png", 1.5);
            // the menu by the clock, twice as big to see it well
            S.HotkeySaveReplay = "Ctrl+Z"; S.HotkeyRecord = "Alt+F9"; S.HotkeyScreenshot = "Alt+F11"; S.ReplayEnabled = true;
            var byClock = new TrayMenu(this);
            byClock.Show("Instant replay on  ·  15 sec", true, false);
            byClock.Content = null;
            byClock.Pane.LayoutTransform = new System.Windows.Media.ScaleTransform(2, 2);
            var under = new System.Windows.Controls.Border { Background = Ink.B(Themes.Light ? Ink.Hex("#C9CCD4") : Ink.Hex("#2A2B33")), Child = byClock.Pane };
            byClock.Content = under;
            byClock.ShowActivated = false; byClock.Show();
            var spot = new SpotPicker(at => { }) { Left = -30000, Top = 0, Width = 420, Height = 160, ShowActivated = false };
            spot.Show();
            await System.Threading.Tasks.Task.Delay(600);
            SaveShown(under, Path.Combine(outDir, "tray-menu.png"));
            ((System.Windows.Controls.Panel)spot.Content).Background = Ink.B(Ink.Hex("#4A5B6C"));
            SaveShown((FrameworkElement)spot.Content, Path.Combine(outDir, "spot.png"));
            byClock.Close(); spot.Close();
            foreach (var w in shown.Values) w.Close();
            if (!film) Environment.Exit(0);
            // and running
            var live = open("alex");
            bool over = false;
            S.SignedIn = false;
            run(live, () => over = true);
            var sw = Stopwatch.StartNew();
            int frames = 0;
            var raw = File.Create(Path.Combine(outDir, "frames.raw"));
            double pressed = 0;
            while (!over && sw.Elapsed.TotalSeconds < 12)
            {
                var root = (FrameworkElement)System.Windows.Media.VisualTreeHelper.GetChild(live, 0);
                int fw = (int)live.Width, fh = (int)live.Height;
                var still = new RenderTargetBitmap(fw, fh, 96, 96, PixelFormats.Pbgra32);
                still.Render(root);
                var bytes = new byte[fw * fh * 4];
                still.CopyPixels(bytes, fw * 4, 0);
                raw.Write(bytes, 0, bytes.Length);
                frames++;
                if (live.AtLogin && pressed == 0) pressed = sw.Elapsed.TotalSeconds + 2.6;
                if (pressed > 0 && sw.Elapsed.TotalSeconds > pressed) { pressed = 1e9; live.Enter.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); }
                if (live.Waits && pressed == 1e9) pressed = -sw.Elapsed.TotalSeconds - 1.2;
                if (live.Waits && pressed < 0 && sw.Elapsed.TotalSeconds > -pressed) click(live.SovereignKey);
                await System.Threading.Tasks.Task.Delay(20);
            }
            raw.Close();
            File.WriteAllText(Path.Combine(outDir, "frames.txt"), (frames / sw.Elapsed.TotalSeconds).ToString("0.00", CultureInfo.InvariantCulture));
            Environment.Exit(0);
        }

        static void SavePng(FrameworkElement e, string path)
        {
            e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            e.Arrange(new Rect(e.DesiredSize));
            e.UpdateLayout();
            SaveShown(e, path);
        }

        static void SaveShown(FrameworkElement e, string path)
        {
            var rtb = new RenderTargetBitmap((int)Math.Ceiling(e.ActualWidth), (int)Math.Ceiling(e.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            rtb.Render(e);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = File.Create(path)) enc.Save(fs);
        }

        static void Render(FrameworkElement e, string path)
        {
            int w = (int)Math.Ceiling(e.ActualWidth), h = (int)Math.Ceiling(e.ActualHeight);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(UI.B("BgBrush"), null, new Rect(0, 0, w, h));
                dc.DrawRectangle(new VisualBrush(e), null, new Rect(0, 0, w, h));
            }
            int k = Environment.GetCommandLineArgs().Contains("twice") ? 2 : 1;     // 3D has rough edges in a picture: made twice as big, it can be made smaller again
            var rtb = new RenderTargetBitmap(w * k, h * k, 96 * k, 96 * k, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var fs = File.Create(path)) enc.Save(fs);
        }
    }

    // ======================================================================== clip library + thumbnails
    public class ClipItem
    {
        public string Path, Name, Folder;
        public DateTime Modified;
        public long Bytes;
        public bool IsImage;
        public double Duration = -1;
        public ImageSource ThumbImage;
        public bool Favorite { get { return Favorites.Has(Path); } }
        public bool IsRecording { get { return !IsImage && Recordings.Has(Path); } }
        /// <summary>clip, recording or screenshot</summary>
        public string Kind { get { return IsImage ? "screenshot" : IsRecording ? "recording" : "clip"; } }
    }

    /// <summary>Starred clips (full paths, one per line in favorites.txt next to the settings). The storage limit never deletes them.</summary>
    static class Favorites
    {
        static readonly PathSet set = new PathSet("favorites.txt");
        public static bool Has(string path) { return set.Has(path); }
        public static void Set(string path, bool on) { set.Set(path, on); }
        public static void Moved(string from, string to) { set.Moved(from, to); }
        public static void FolderMoved(string from, string to) { set.FolderMoved(from, to); }
        public static string FileName { get { return set.FilePath; } set { set.FilePath = value; } }   // the self-test points this elsewhere
    }

    /// <summary>What you recorded (with the record hotkey) rather than saved as a replay, so Clips can tell them apart.
    /// Marked as each recording saves; recordings from before Sovereign did this show as clips.</summary>
    static class Recordings
    {
        static readonly PathSet set = new PathSet("recordings.txt");
        public static bool Has(string path) { return set.Has(path); }
        public static void Set(string path, bool on) { set.Set(path, on); }
        public static void Moved(string from, string to) { set.Moved(from, to); }
        public static void FolderMoved(string from, string to) { set.FolderMoved(from, to); }
        public static string FileName { get { return set.FilePath; } set { set.FilePath = value; } }   // the self-test points this elsewhere
    }

    /// <summary>A list of files (full paths, one per line, in a text file next to the settings).</summary>
    class PathSet
    {
        readonly object gate = new object();
        HashSet<string> set;
        string file;
        public PathSet(string name) { file = name; }
        public string FilePath { get { return Path.IsPathRooted(file) ? file : Path.Combine(Paths.Roaming, file); } set { lock (gate) { file = value; this.set = null; } } }

        HashSet<string> Load()
        {
            if (set != null) return set;
            set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try { if (File.Exists(FilePath)) foreach (string l in File.ReadAllLines(FilePath, Encoding.UTF8)) if (l.Trim().Length > 0) set.Add(l.Trim()); }
            catch (Exception ex) { Log.Write(file + ": " + ex.Message); }
            return set;
        }

        void Save()
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(FilePath)); File.WriteAllLines(FilePath, set.ToArray(), Encoding.UTF8); }
            catch (Exception ex) { Log.Write(file + ": " + ex.Message); }
        }

        static string Key(string path) { try { return Path.GetFullPath(path); } catch { return path; } }

        public bool Has(string path) { if (path == null) return false; path = Key(path); lock (gate) return Load().Contains(path); }

        public void Set(string path, bool on)
        {
            if (path == null) return;
            path = Key(path);
            lock (gate)
            {
                bool changed = on ? Load().Add(path) : Load().Remove(path);
                if (changed) Save();
            }
        }

        public void Moved(string from, string to)
        {
            from = Key(from); to = Key(to);
            lock (gate) { if (Load().Remove(from)) { set.Add(to); Save(); } }
        }

        /// <summary>The whole clips folder got another name.</summary>
        public void FolderMoved(string from, string to)
        {
            lock (gate)
            {
                var now = Load().Select(p => Rename.InNew(p, from, to)).ToList();
                if (now.SequenceEqual(set)) return;
                set = new HashSet<string>(now, StringComparer.OrdinalIgnoreCase);
                Save();
            }
        }
    }

    public class Library
    {
        static readonly string[] VideoExt = { ".mp4", ".mkv", ".mov" };
        static readonly string[] ImageExt = { ".png", ".jpg" };
        readonly Core core;
        readonly BlockingCollection<Tuple<ClipItem, Action<ClipItem>>> queue = new BlockingCollection<Tuple<ClipItem, Action<ClipItem>>>();

        public Library(Core core)
        {
            this.core = core;
            var t = new Thread(Work) { IsBackground = true, Name = "Thumbnails", Priority = ThreadPriority.BelowNormal };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        public List<ClipItem> Scan() { return Scan(core.S.ClipsFolder); }

        public static ClipItem Item(string path)
        {
            var fi = new FileInfo(path);
            string ext = fi.Extension.ToLowerInvariant();
            return new ClipItem
            {
                Path = path, Name = System.IO.Path.GetFileNameWithoutExtension(path), Folder = fi.Directory != null ? fi.Directory.Name : "",
                Modified = fi.Exists ? fi.LastWriteTime : DateTime.Now, Bytes = fi.Exists ? fi.Length : 0, IsImage = Array.IndexOf(ImageExt, ext) >= 0
            };
        }

        public static List<ClipItem> Scan(string root)
        {
            var list = new List<ClipItem>();
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return list;
            string rootTrim = root.TrimEnd('\\', '/');
            try
            {
                foreach (string f in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
                {
                    string ext = System.IO.Path.GetExtension(f).ToLowerInvariant();
                    bool img = ImageExt.Contains(ext);
                    if (!img && !VideoExt.Contains(ext)) continue;
                    if (f.IndexOf("\\" + EditRender.HiddenFolder + "\\", StringComparison.OrdinalIgnoreCase) >= 0) continue;   // recordings kept for edited clips
                    var fi = new FileInfo(f);
                    string dir = System.IO.Path.GetDirectoryName(f);
                    string folder = string.Equals(dir.TrimEnd('\\'), rootTrim, StringComparison.OrdinalIgnoreCase) ? "Unsorted" : System.IO.Path.GetFileName(dir);
                    list.Add(new ClipItem { Path = f, Name = System.IO.Path.GetFileNameWithoutExtension(f), Folder = folder, Modified = fi.LastWriteTime, Bytes = fi.Length, IsImage = img });
                }
            }
            catch (Exception ex) { Log.Write("Library scan: " + ex.Message); }
            return list.OrderByDescending(x => x.Modified).ToList();
        }

        public void Request(ClipItem c, Action<ClipItem> done) { queue.Add(Tuple.Create(c, done)); }

        void Work()
        {
            foreach (var job in queue.GetConsumingEnumerable())
            {
                try { Fill(job.Item1); } catch (Exception ex) { Log.Write("Thumbnail: " + ex.Message); }
                try { job.Item2(job.Item1); } catch { }
            }
        }

        static string Key(ClipItem c)
        {
            using (var md5 = MD5.Create())
            {
                byte[] h = md5.ComputeHash(Encoding.UTF8.GetBytes(c.Path.ToLowerInvariant() + "|" + c.Bytes + "|" + c.Modified.Ticks));
                return BitConverter.ToString(h).Replace("-", "").Substring(0, 20).ToLowerInvariant();
            }
        }

        void Fill(ClipItem c)
        {
            if (c.IsImage) { c.ThumbImage = UI.LoadImage(c.Path, 480); return; }
            Directory.CreateDirectory(Paths.Thumbs);
            string key = Key(c);
            string jpg = System.IO.Path.Combine(Paths.Thumbs, key + ".jpg");
            string meta = System.IO.Path.Combine(Paths.Thumbs, key + ".txt");
            if (File.Exists(meta)) double.TryParse(File.ReadAllText(meta).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out c.Duration);
            else
            {
                string fp = Paths.FFprobe;
                if (fp != null)
                {
                    string outp;
                    Engine.Run(fp, "-v error -show_entries format=duration -of csv=p=0 \"" + c.Path + "\"", 15000, out outp);
                    double d;
                    if (double.TryParse(outp.Trim().Split('\n')[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) { c.Duration = d; File.WriteAllText(meta, d.ToString(CultureInfo.InvariantCulture)); }
                }
            }
            if (!File.Exists(jpg))
            {
                string ff = Paths.FFmpeg;
                if (ff != null)
                {
                    string at = c.Duration > 3 ? "1.5" : "0";
                    string err;
                    Engine.Run(ff, "-hide_banner -loglevel error -ss " + at + " -i \"" + c.Path + "\" -frames:v 1 -vf scale=480:-2 -q:v 4 -y \"" + jpg + "\"", 20000, out err);
                }
            }
            c.ThumbImage = UI.LoadImage(jpg, 480);
        }

        public static void EnforceLimit(AppSettings s)
        {
            try
            {
                long limit = (long)(s.MaxStorageGB * 1024 * 1024 * 1024);
                if (limit <= 0) return;
                var all = Scan(s.ClipsFolder).OrderBy(x => x.Modified).ToList();
                long total = all.Sum(x => x.Bytes + EditRender.OriginalSize(x.Path));
                foreach (var c in all)
                {
                    if (total <= limit) break;
                    if (c.Favorite) continue;   // starred clips stay, even if the folder stays over the limit
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(c.Path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                    total -= c.Bytes + EditRender.OriginalSize(c.Path);
                    EditRender.FreeUp(c.Path);
                    ClipNotes.Forget(c.Path);
                    Log.Write("Storage limit: moved " + c.Path + " to the Recycle Bin");
                }
            }
            catch (Exception ex) { Log.Write("Storage limit: " + ex.Message); }
        }
    }


    // ======================================================================== sounds (generated, no files to ship)
    static class Sounds
    {
        static int builtVolume = -1;
        static readonly object gate = new object();
        static System.Media.SoundPlayer player;

        public static void Play(Core core, string kind)
        {
            if (core.S == null || !core.S.Sounds || core.S.SoundVolume <= 0) return;
            try
            {
                string dir = Path.Combine(Paths.Local, "sounds");
                lock (gate)
                {
                    if (builtVolume != core.S.SoundVolume) { Build(dir, core.S.SoundVolume / 100.0); builtVolume = core.S.SoundVolume; }
                    player = new System.Media.SoundPlayer(Path.Combine(dir, kind + ".wav"));
                    player.Play();
                }
            }
            catch (Exception ex) { Log.Write("Sound: " + ex.Message); }
        }

        static bool welcomed;
        static System.Media.SoundPlayer voice;

        public static void SkipWelcome() { welcomed = true; }

        /// <summary>"Welcome to Sovereign": the voice clip built into the exe, once per start, at the sound volume.</summary>
        public static void Welcome(Core core)
        {
            if (welcomed || core.S == null || !core.S.WelcomeVoice || core.S.SoundVolume <= 0) return;
            welcomed = true;
            int volume = core.S.SoundVolume;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    string dir = Path.Combine(Paths.Local, "sounds"), path = Path.Combine(dir, "greeting-" + volume + ".wav");
                    if (!File.Exists(path))
                    {
                        byte[] wav;
                        using (var s = typeof(Sounds).Assembly.GetManifestResourceStream("welcome.wav"))
                        {
                            if (s == null) return;
                            wav = new byte[s.Length];
                            int got = 0;
                            while (got < wav.Length) { int n = s.Read(wav, got, wav.Length - got); if (n <= 0) break; got += n; }
                        }
                        Scale(wav, volume / 100.0);
                        Directory.CreateDirectory(dir);
                        foreach (string old in Directory.GetFiles(dir, "greeting-*.wav").Concat(Directory.GetFiles(dir, "hello-*.wav")).Concat(Directory.GetFiles(dir, "welcome-*.wav"))) try { File.Delete(old); } catch { }
                        File.WriteAllBytes(path, wav);
                    }
                    voice = new System.Media.SoundPlayer(path);
                    voice.Play();
                }
                catch (Exception ex) { Log.Write("Welcome voice: " + ex.Message); }
            });
        }

        /// <summary>Turns the 16-bit samples of a WAV file in memory down (or up) by a factor.</summary>
        static void Scale(byte[] wav, double factor)
        {
            if (wav.Length < 12 || Encoding.ASCII.GetString(wav, 0, 4) != "RIFF" || Encoding.ASCII.GetString(wav, 8, 4) != "WAVE") throw new Exception("not a WAV file");
            int pos = 12, bits = 0;
            while (pos + 8 <= wav.Length)
            {
                string id = Encoding.ASCII.GetString(wav, pos, 4);
                int size = BitConverter.ToInt32(wav, pos + 4), body = pos + 8;
                if (size < 0 || body + size > wav.Length) size = wav.Length - body;
                if (id == "fmt ") bits = BitConverter.ToInt16(wav, body + 14);
                else if (id == "data" && bits == 16)
                {
                    for (int i = body; i + 1 < body + size; i += 2)
                    {
                        int v = (int)Math.Round(BitConverter.ToInt16(wav, i) * factor);
                        v = Math.Max(-32768, Math.Min(32767, v));
                        wav[i] = (byte)(v & 0xFF); wav[i + 1] = (byte)((v >> 8) & 0xFF);
                    }
                }
                pos = body + size + (size & 1);
            }
        }

        static void Build(string dir, double vol)
        {
            Directory.CreateDirectory(dir);
            Write(Path.Combine(dir, "saved.wav"), vol, new[] { new[] { 784.0, 0.0, 0.16 }, new[] { 1175.0, 0.085, 0.32 } });
            Write(Path.Combine(dir, "start.wav"), vol, new[] { new[] { 660.0, 0.0, 0.14 }, new[] { 880.0, 0.08, 0.22 } });
            Write(Path.Combine(dir, "stop.wav"), vol, new[] { new[] { 880.0, 0.0, 0.14 }, new[] { 587.0, 0.08, 0.26 } });
            Write(Path.Combine(dir, "shot.wav"), vol, new[] { new[] { 1568.0, 0.0, 0.07 }, new[] { 2093.0, 0.035, 0.12 } });
            Write(Path.Combine(dir, "error.wav"), vol, new[] { new[] { 330.0, 0.0, 0.18 }, new[] { 262.0, 0.12, 0.3 } });
        }

        static void Write(string path, double vol, double[][] notes)
        {
            const int rate = 44100;
            double len = notes.Max(n => n[1] + n[2]) + 0.02;
            int count = (int)(len * rate);
            var samples = new short[count];
            for (int i = 0; i < count; i++)
            {
                double t = i / (double)rate, v = 0;
                foreach (var n in notes)
                {
                    double lt = t - n[1];
                    if (lt < 0 || lt > n[2]) continue;
                    double env = Math.Min(1, lt / 0.006) * Math.Exp(-lt * 9.0 / n[2] * 1.4);
                    v += env * (Math.Sin(2 * Math.PI * n[0] * lt) + 0.18 * Math.Sin(4 * Math.PI * n[0] * lt));
                }
                samples[i] = (short)Math.Max(-32767, Math.Min(32767, v * 0.32 * vol * 32767));
            }
            using (var fs = File.Create(path))
            using (var w = new BinaryWriter(fs))
            {
                w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + count * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data")); w.Write(count * 2);
                foreach (short s in samples) w.Write(s);
            }
        }
    }

    // ======================================================================== modern folder picker
    [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
    class FileOpenDialogCom { }

    [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOpenDialog
    {
        [PreserveSig] int Show(IntPtr parent);
        void SetFileTypes(); void SetFileTypeIndex(); void GetFileTypeIndex(); void Advise(); void Unadvise();
        void SetOptions(uint fos);
        void GetOptions(out uint fos);
        void SetDefaultFolder(IShellItem item);
        void SetFolder(IShellItem item);
        void GetFolder(); void GetCurrentSelection(); void SetFileName(); void GetFileName();
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel(); void SetFileNameLabel();
        void GetResult(out IShellItem item);
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(); void GetParent();
        [PreserveSig] int GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        void GetAttributes(); void Compare();
    }

    static class FolderPicker
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IShellItem item);

        public static string Pick(Window owner, string title, string initial)
        {
            try
            {
                var dlg = (IFileOpenDialog)new FileOpenDialogCom();
                dlg.SetOptions(0x20 | 0x40 | 0x800); // pick folders, file system only, path must exist
                dlg.SetTitle(title);
                if (!string.IsNullOrEmpty(initial) && Directory.Exists(initial))
                {
                    IShellItem start;
                    SHCreateItemFromParsingName(initial, IntPtr.Zero, typeof(IShellItem).GUID, out start);
                    dlg.SetFolder(start);
                }
                IntPtr hwnd = owner != null ? new WindowInteropHelper(owner).Handle : IntPtr.Zero;
                if (dlg.Show(hwnd) != 0) return null;
                IShellItem item;
                dlg.GetResult(out item);
                string path;
                item.GetDisplayName(0x80058000, out path);
                return path;
            }
            catch (Exception ex) { Log.Write("Folder picker: " + ex.Message); return null; }
        }
    }
}
