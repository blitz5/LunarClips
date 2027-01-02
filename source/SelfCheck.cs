using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Sovereign
{
    /// <summary>
    /// Sovereign.exe --self-test &lt;folder&gt; [clip]: tries the parts that need real sound devices, ffmpeg and files
    /// (per-app audio, the audio tracks, Discord copies, favourites and renaming) and writes report.txt in the folder.
    /// It never saves settings and runs next to a Sovereign that is already open. It plays a quiet beep a few times.
    /// </summary>
    static partial class SelfCheck
    {
        static readonly StringBuilder report = new StringBuilder();
        static string dir;
        static int passed, failed;

        static void Say(string s)
        {
            report.AppendLine(s);
            try { File.WriteAllText(Path.Combine(dir, "report.txt"), report.ToString()); } catch { }
        }

        static void Check(bool ok, string what)
        {
            if (ok) passed++; else failed++;
            Say((ok ? "  PASS  " : "  FAIL  ") + what);
        }

        static string F(double v) { return v.ToString("0.000", CultureInfo.InvariantCulture); }

        public static void Run(Core core, string[] args)
        {
            dir = args.Length > 1 ? args[1] : Path.Combine(Paths.Local, "selftest");
            Directory.CreateDirectory(dir);
            GameIcons.Folder = Path.Combine(dir, "icons");   // never your own
            Favorites.FileName = Path.Combine(dir, "favorites.txt");
            BlurQueue.FileName = Path.Combine(dir, "blur.txt");
            AppSettings.SaveTo = Path.Combine(dir, "saved-settings.ini");
            MicSets.TestFolder = MicSetFolder(Path.Combine(dir, "apo"));   // never your real one
            core.S.MicEditor = "";   // (and not the tabs you had open)
            core.S.SongOverlay = core.S.BarsOverlay = core.S.LyricsOverlay = false;   // in this copy of your settings: which of them you have on mustn't change the outcome
            Say("Sovereign self-test  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  version " + Updater.Pretty(Updater.Current) + "  Windows build " + Native.WindowsBuild());
            // the third argument is a clip to use, or "only:games,files" to run some of the steps
            string clip = args.Length > 2 && !args[2].StartsWith("only:") ? args[2] : null;
            string only = args.Length > 2 && args[2].StartsWith("only:") ? "," + args[2].Substring(5) + "," : null;
            Func<string, bool> on = k => only == null || only.Contains("," + k + ",");
            if (only != null && on("windows")) Step("What the windows cost while open", () => WindowCost(core));
            if (only != null && on("capture")) Step("What recording costs", () => CaptureCost(core));
            if (on("loader")) Step("The startup window", () => Loader(core));
            if (on("start")) Step("Starting for real, in copies of its own", () => StartTest());
            if (on("blur")) Step("Motion blur", () => BlurPicture(core));
            if (only != null && on("blurreal")) Step("Motion blur on real clips", () => BlurReal(core));
            if (on("blurclips")) Step("Motion blur on whole clips", () => BlurClips(core));
            if (on("games")) Step("Game detection", () => Games(core));
            if (on("audio")) Step("Per-app audio", () => PerApp(core));
            if (on("graph")) Step("Audio tracks (ffmpeg graph)", () => Graphs());
            if (on("graph")) Step("Mic noise suppression", () => NoiseTest());
            if (on("kills")) Step("Kills and deaths from games", () => KillTest(core));
            if (only != null && on("kills-live")) Step("Kills during a real recording", () => KillsLive(core));
            if (only != null && on("voice-live")) Step("Listening to your microphone for five seconds", () => VoiceLive(core));
            if (on("voice")) Step("Saving by voice", () => VoiceTest());
            if (on("library")) Step("The Clips page, and clips from other apps", () => LibraryTest(core));
            if (on("menu")) Step("The menu, the bar along the top and the list beside your clips", () => MenuTest(core));
            if (only != null && on("menu-live")) Step("The Save clip button for real", () => MenuLive(core));
            if (on("memory")) Step("The replay in memory", () => MemoryTest());
            if (only != null && on("memory-live")) Step("A real recording with the replay in memory", () => MemoryLive(core));
            if (on("bars")) Step("The visualizer, with real sound", () => VisualizerLive());
            if (on("apps")) Step("Apps with a sound track of their own", () => AppSoundTest());
            if (on("apps")) Step("Three programs playing at once, two on their own track", () =>
            {
                for (int i = 0; i < 4; i++) { AppSoundPipe(core); if (!loud) return; }
                Check(false, "other programs were too loud four times: run  only:apps  again when it's quieter");
            });
            if (on("pipe")) Step("Audio pipe end to end", () => PipeEndToEnd(core));
            if (on("soundfail")) Step("When Windows refuses a piece of sound", () => SoundFailTest(core));
            if (only != null && on("soundfail-live")) Step("The same during a real recording", () => SoundFailLive(core));
            if (on("dropouts")) Step("Audio dropouts (your desktop sound, steady tone)", () => Dropouts(core, false));
            if (only != null && on("dropouts-video")) Step("Audio dropouts while recording the screen", () => Dropouts(core, true));
            if (on("encoder")) Step("Capture size (encoder settings)", () => EncoderTest(core, clip));
            if (on("share")) Step("Copy for Discord", () => ShareTest(core, clip));
            if (on("files")) Step("Favourites and renaming", () => Files(core, clip));
            if (on("tweaks")) Step("Sovereign Tweaks (the second app, with made-up Windows settings)", () => TweaksTest(core));
            if (on("micengine")) Step("The mic engine (Equalizer APO built in), on a made-up PC", () => MicEngineTest(core));
            if (on("apoeditor")) Step("The mic set editor (files, rows, graph and a pretend plugin)", () => MicEditorTest(core));
            if (on("words")) Step("The languages, how big things are and the app's colour", () => WordsTest(core));
            if (on("micpick")) Step("The mic when the one you picked isn't connected (only reads which ones there are)", () => MicPickTest(core));
            if (on("micsets")) Step("Mic sets (what Sovereign writes for Equalizer APO, in a made-up folder)", () => MicSetTest(core));
            if (on("files")) Step("Profile pictures", () => Ui(ProfilePictures));
            if (on("files")) Step("Colour picker", () => Ui(ColorPicker));
            if (on("colours")) Step("Colour sets (.cube looks over a clip)", () => Colours(core));
            if (on("overlays")) Step("Overlays (keys and mouse, pictures, hand cam)", () => OverlaysTest(core));
            if (on("preview")) Step("Live preview (picking, moving and resizing overlays on it)", () => PreviewTest(core));
            if (on("preview")) Step("Sources (the list of overlays: order, eye, lock)", () => SourcesTest(core));
            if (on("look")) Step("Colour set in Sources (on the previews and on what you save)", () => LookTest(core));
            if (on("crosshair")) Step("Crosshair (its look, its code and its pixels)", () => Ui(CrosshairTest));
            if (on("ease")) Step("Easing off when the video encoder is full (so clips keep their sound)", () => EaseTest(core));
            if (on("smooth")) Step("Smooth clips (the screen's rate, how it's read, and going back up after easing off)", () => SmoothTest(core));
            if (only != null && on("smooth-live")) Step("Smooth clips for real: a moving bar, both ways of reading the screen", () => SmoothLive(core));
            if (on("window")) Step("Recording only the game's window", () => WindowTest(core));
            if (only != null && on("window-live")) Step("Recording a stand-in game's window: covered, minimised, still, resized and closed", () => WindowLive(core));
            if (only != null && on("still-live")) Step("A still screen for 5 seconds, then going back up after easing off", () => StillLive(core));
            if (only != null && on("ease-live")) Step("Easing off for real: a second capture on this PC for about a minute", () => EaseLive(core));
            if (on("kinds")) Step("Clips, recordings and screenshots (marked as they save, kept through renames)", () => KindsTest(core));
            if (on("rename")) Step("From Lunar to Sovereign (settings, clips, shortcuts and updates, on made-up folders)", RenameTest);
            if (on("search")) Step("Search and the light look (finding settings, switching light and dark)", () => SearchTest(core));
            if (on("configs")) Step("Configs (saving, switching, and what a file from someone else can't change)", () => ConfigsTest(core));
            if (on("colours")) Step("Colours (colour sets on the sample picture)", () => ColoursTest(core));
            if (on("utilities")) Step("Utilities (GIF, MP3, MP4, joining and shrinking, on made-up videos)", () => UtilitiesTest(core));
            if (on("macros")) Step("Macros (recording, playing back, stopping, and staying off until turned on)", () => MacrosTest(core));
            if (only != null && on("macros-live")) Step("Macros for real: Sovereign presses F24 (a key nothing uses) and hears it", () => MacrosLive(core));
            if (on("music")) Step("Music (what's playing, lyrics in time, and what's sent where)", () => MusicTest(core));
            if (on("editor")) Step("The clip editor (cuts, crop, volumes, saving and going back, on a made-up video)", () => EditorTest(core));
            if (on("clipping")) Step("Clipping (its tabs, a clip playing in the page, and the settings on them)", () => ClippingTest(core));
            if (on("libspeed")) Step("Opening the Library with hundreds of clips", () => LibrarySpeedTest(core));
            if (on("cards")) Step("The Overlays page (its cards, and each one's own page)", () => CardsTest(core));
            if (on("presets")) Step("Ready-made keyboard and mouse overlays, and the gallery you pick them from", () => PresetTest(core));
            if (on("pieces")) Step("Keyboard, WASD and mouse on their own (one listener for all of them)", () => PiecesTest(core));
            if (on("stats")) Step("Performance overlay (its numbers, how they read, and what it costs)", () => StatsTest(core));
            if (only != null && on("stats-live")) Step("Performance overlay: FPS while something moves on your screen", () => StatsLive(core));
            if (only != null && on("crosshair-live")) Step("Crosshair on your screen (in the middle, clicks go through, out of clips)", () => CrosshairLive(core));
            if (on("preview")) Step("Screenshots (Sovereign is in them, and previews pause under a clip)", () => ScreenshotTest(core));
            if (only != null && on("preview-live")) Step("Live preview on your screen: overlays in, Sovereign out", () => PreviewLive(core));
            if (only != null && on("overlays-live")) Step("An overlay on your screen ends up in the capture", () => OverlaysLive(core));
            Say("");
            Say("Done: " + passed + " passed, " + failed + " failed");
        }

        static void Step(string name, Action a)
        {
            Say("");
            Say("== " + name);
            var sw = Stopwatch.StartNew();
            try { a(); }
            catch (Exception ex) { failed++; Say("  FAIL  crashed: " + ex); }
            Say("  (" + sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s)");
        }

        // ------------------------------------------------------------ how much the windows cost while they're open
        static void Ui(Action a) { Application.Current.Dispatcher.Invoke(a); }

        static List<KeyValuePair<string, PerformanceCounter>> GpuCounters(int pid)
        {
            var list = new List<KeyValuePair<string, PerformanceCounter>>();
            try
            {
                foreach (string inst in new PerformanceCounterCategory("GPU Engine").GetInstanceNames())
                {
                    if (!inst.StartsWith("pid_" + pid + "_")) continue;
                    int t = inst.IndexOf("engtype_");
                    string type = t >= 0 ? inst.Substring(t + 8) : "?";
                    list.Add(new KeyValuePair<string, PerformanceCounter>(type, new PerformanceCounter("GPU Engine", "Utilization Percentage", inst, true)));
                }
            }
            catch { }
            return list;
        }

        static string GpuText(List<KeyValuePair<string, PerformanceCounter>> cs)
        {
            var by = new Dictionary<string, double>();
            foreach (var kv in cs)
            {
                double v = 0;
                try { v = kv.Value.NextValue(); } catch { }
                double old;
                by[kv.Key] = (by.TryGetValue(kv.Key, out old) ? old : 0) + v;
            }
            double d3 = by.ContainsKey("3D") ? by["3D"] : 0, cp = by.ContainsKey("Copy") ? by["Copy"] : 0;
            return "3D " + d3.ToString("0.0", CultureInfo.InvariantCulture) + "%, copy " + cp.ToString("0.0", CultureInfo.InvariantCulture) + "%";
        }

        static void Measure(string label)
        {
            Thread.Sleep(1500);   // let opening animations finish
            var me = Process.GetCurrentProcess();
            var dwmP = Process.GetProcessesByName("dwm").FirstOrDefault();
            var mine = GpuCounters(me.Id);
            var dwm = dwmP != null ? GpuCounters(dwmP.Id) : new List<KeyValuePair<string, PerformanceCounter>>();
            GpuText(mine); GpuText(dwm);
            me.Refresh();
            var cpu0 = me.TotalProcessorTime;
            var sw = Stopwatch.StartNew();
            Thread.Sleep(4000);
            me.Refresh();
            double cpu = (me.TotalProcessorTime - cpu0).TotalMilliseconds / sw.ElapsedMilliseconds * 100;
            Say("  " + label.PadRight(28) + " CPU " + cpu.ToString("0.0", CultureInfo.InvariantCulture).PadLeft(5) + "% of a core   Sovereign GPU: " + GpuText(mine) + "   Windows compositor GPU: " + GpuText(dwm));
        }

        // ------------------------------------------------------------ what recording costs
        /// <summary>Records the real screen for a few seconds with the same capture and encoder settings Sovereign uses
        /// (and, for comparison, other settings: in memory only), and measures what ffmpeg takes from the computer.
        /// The graphics card's video encoder is a separate chip; the 3D, copy and compute engines are what a game
        /// also needs, so their share is what recording can take from the game.</summary>
        static void CaptureCost(Core core)
        {
            var S = core.S;
            string cache = S.PipelineCache ?? "";
            int eq = cache.IndexOf('=');
            string pipe = eq > 0 ? cache.Substring(eq + 1) : null;
            if (core.Engine.Display == null) core.Engine.Display = Displays.Resolve(S.Display);
            if (pipe == null || core.Engine.Display == null) { Say("  no encoder detected yet"); return; }
            Say("  encoder " + pipe + "  ·  screen " + core.Engine.Display.Width + "x" + core.Engine.Display.Height + "  ·  each run records for 10 s and is measured once a second for 6 s");
            int fps = S.Fps, quality = S.Quality, speed = S.Speed, mb = S.BitrateMbps;
            string rc = S.RateControl;
            try
            {
                CostRun(core, pipe, "your settings now", fps, rc, quality, speed, mb, false);
                CostRun(core, pipe, "before (240 FPS, 50 Mbps)", 240, "bitrate", 2, 1, 50, false);
                CostRun(core, pipe, "your settings again", fps, rc, quality, speed, mb, false);
                CostRun(core, pipe, "your settings, busy picture", fps, rc, quality, speed, mb, true);
                CostRun(core, pipe, "before, busy picture", 240, "bitrate", 2, 1, 50, true);
            }
            finally { S.Fps = fps; S.RateControl = rc; S.Quality = quality; S.Speed = speed; S.BitrateMbps = mb; }
        }

        static void CostRun(Core core, string pipe, string label, int fps, string rc, int quality, int speed, int mb, bool busy)
        {
            var S = core.S;
            S.Fps = fps; S.RateControl = rc; S.Quality = quality; S.Speed = speed; S.BitrateMbps = mb;   // in memory only
            string outFile = Path.Combine(dir, "cost.ts");
            try { File.Delete(outFile); } catch { }
            // the busy picture is a moving test pattern made on the CPU, so only its encoder load means anything
            string input = busy ? "-f lavfi -i \"testsrc2=size=" + core.Engine.Display.Width + "x" + core.Engine.Display.Height + ":rate=" + fps + ",format=nv12\" "
                                : "-probesize 32 -analyzeduration 0 -f lavfi -i \"" + core.Engine.VideoGraph(pipe, core.Engine.Display) + "\" ";
            var psi = new ProcessStartInfo(Ff, "-hide_banner -loglevel error -y " + input + "-t 10 " + core.Engine.EncoderArgs(pipe) + "-an -f mpegts \"" + outFile + "\"")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            var err = new StringBuilder();
            using (new StillNudge(() => 1000, () => core.Engine.Display))   // the screen may be still: keep the pictures coming
            using (var p = Process.Start(psi))
            {
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
                p.BeginErrorReadLine();
                Thread.Sleep(3000);
                if (p.HasExited) { Check(false, label + ": ffmpeg stopped: " + err.ToString().Trim()); return; }
                var counters = GpuCounters(p.Id);
                foreach (var kv in counters) try { kv.Value.NextValue(); } catch { }
                p.Refresh();
                var cpu0 = p.TotalProcessorTime;
                var sw = Stopwatch.StartNew();
                // one reading a second, averaged: a single long reading of these counters sometimes comes back as zero
                var by = new SortedDictionary<string, double>();
                var trace = new List<string>();
                int n = 0;
                for (int i = 0; i < 6; i++)
                {
                    Thread.Sleep(1000);
                    if (p.HasExited) break;
                    n++;
                    double enc1 = 0, d31 = 0;
                    foreach (var kv in counters)
                    {
                        double v = 0;
                        try { v = kv.Value.NextValue(); } catch { }
                        string type = kv.Key;
                        int us = type.IndexOf('_');
                        if (us > 0) type = type.Substring(0, us);   // Compute_0, Compute_1 ... together
                        double old;
                        by[type] = (by.TryGetValue(type, out old) ? old : 0) + v;
                        if (type == "VideoEncode") enc1 += v; else if (type != "VideoDecode") d31 += v;
                    }
                    trace.Add(d31.ToString("0.0", CultureInfo.InvariantCulture) + "/" + enc1.ToString("0", CultureInfo.InvariantCulture));
                }
                foreach (var k in by.Keys.ToList()) by[k] = n > 0 ? by[k] / n : 0;
                double cpu = 0;
                try { p.Refresh(); cpu = (p.TotalProcessorTime - cpu0).TotalMilliseconds / sw.ElapsedMilliseconds * 100; } catch { }
                p.WaitForExit(20000);
                double game = by.Where(kv => kv.Key != "VideoEncode" && kv.Key != "VideoDecode").Sum(kv => kv.Value);
                double encode = by.ContainsKey("VideoEncode") ? by["VideoEncode"] : 0;
                double mbps = File.Exists(outFile) ? new FileInfo(outFile).Length * 8 / 1e6 / 10 : 0;
                Say("  " + label.PadRight(30) + (busy ? "" : " shared with games (3D, copy, compute) " + game.ToString("0.0", CultureInfo.InvariantCulture) + "%  ·  CPU " + cpu.ToString("0", CultureInfo.InvariantCulture) + "% of a core  ·  ")
                    + "video encoder chip " + encode.ToString("0.0", CultureInfo.InvariantCulture) + "%  ·  " + mbps.ToString("0.0", CultureInfo.InvariantCulture) + " Mbps"
                    + "   per second (shared/encoder): " + string.Join("  ", trace));
                Check(p.HasExited && File.Exists(outFile), label + ": recorded");
            }
            try { File.Delete(outFile); } catch { }
        }

        static void WindowCost(Core core)
        {
            Say("  each window sits off-screen for 4 s with nothing happening (it should cost almost nothing)");
            Measure("nothing open");
            LoaderWindow lw = null;
            Ui(() =>
            {
                lw = new LoaderWindow(core) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
                lw.Show();
                lw.ShowLoadingAt(0.62, "Loading your clips");
            });
            Measure("startup window (loading)");
            Ui(() => lw.ShowLogin(p => { }));
            Measure("startup window (sign-in)");
            Ui(() => lw.Close());
            MainWindow w = null;
            Ui(() =>
            {
                w = new MainWindow(core) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
                w.Show();
            });
            Measure("main window: Home");
            Ui(() => w.Navigate("clips"));
            Measure("main window: Clips");
            Ui(() => w.Navigate("capture"));
            Measure("main window: Settings");
            Ui(() => w.WindowState = WindowState.Minimized);
            Measure("main window: minimized");
            Ui(() => w.Close());
            Measure("closed again");
            // the player overlay: a name that fits, and one that slides
            SongVisual sv = null;
            Window over = null;
            Ui(() =>
            {
                sv = new SongVisual(Colors.White, MusicPanel.Shine) { LayoutTransform = new ScaleTransform(1.5, 1.5) };
                over = new Window { Content = sv, SizeToContent = SizeToContent.WidthAndHeight, WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = null, Topmost = true, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0 };
                over.Show();
                sv.Show(new SongInfo { Title = "Short", Artist = "Them", Playing = true, Length = TimeSpan.FromSeconds(100) });
            });
            Measure("player, short name");
            Ui(() => sv.Show(new SongInfo { Title = "A made-up song with a very long name (Prod. Somebody)", Artist = "Them", Playing = true, Length = TimeSpan.FromSeconds(100) }));
            Measure("player, name that slides");
            Thread.Sleep(5500);
            Measure("player, between slides");
            Ui(() => over.Close());
        }

        // ------------------------------------------------------------ overlays
        [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr h, out uint affinity);
        [DllImport("user32.dll")] static extern IntPtr GetTopWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);

        /// <summary>How far down the stack of windows one is (0 = on top of everything).</summary>
        static int ZRank(IntPtr h)
        {
            int i = 0;
            for (IntPtr w = GetTopWindow(IntPtr.Zero); w != IntPtr.Zero && i < 100000; w = GetWindow(w, 2), i++) if (w == h) return i;
            return -1;
        }

        static byte[] RawKey(int make, int flags, int vk)
        {
            int h = RawInput.HeaderSize;
            var d = new byte[h + 16];
            BitConverter.GetBytes(1).CopyTo(d, 0);
            BitConverter.GetBytes((ushort)make).CopyTo(d, h);
            BitConverter.GetBytes((ushort)flags).CopyTo(d, h + 2);
            BitConverter.GetBytes((ushort)vk).CopyTo(d, h + 6);
            return d;
        }

        static byte[] RawMouse(int buttonFlags, int wheel)
        {
            int h = RawInput.HeaderSize;
            var d = new byte[h + 24];
            BitConverter.GetBytes(0).CopyTo(d, 0);
            BitConverter.GetBytes((ushort)buttonFlags).CopyTo(d, h + 4);
            BitConverter.GetBytes((short)wheel).CopyTo(d, h + 6);
            return d;
        }

        static void ScreenshotTest(Core core)
        {
            Check(LivePreview.IsScreenshotKey(0x2C, false, false) && LivePreview.IsScreenshotKey(0x2C, true, false), "PrtScn counts as a screenshot (with or without Win, Alt and so on)");
            Check(LivePreview.IsScreenshotKey(0x53, true, true) && LivePreview.IsScreenshotKey(0x52, true, true), "Win+Shift+S and Win+Shift+R count");
            Check(!LivePreview.IsScreenshotKey(0x53, false, true) && !LivePreview.IsScreenshotKey(0x53, true, false) && !LivePreview.IsScreenshotKey(0x41, true, true), "other keys don't");
            Check(!LivePreview.KeysWatched, "keys aren't watched while nothing is hidden");

            LivePreview lp = null;
            Window host = null;
            IntPtr h = IntPtr.Zero;
            bool covered = true;
            Ui(() =>
            {
                lp = new LivePreview(core, true, false) { ForceLive = true, Covered = () => covered };
                host = new Window
                {
                    WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, Width = 640, Height = 360, Content = lp
                };
                host.Show();
                h = new WindowInteropHelper(host).Handle;
            });
            try
            {
                Thread.Sleep(800);
                int a = 0, b = 0;
                Ui(() => a = lp.Frames);
                Thread.Sleep(700);
                Ui(() => b = lp.Frames);
                Check(b == a, "a preview under a clip or a dialog pauses (" + (b - a) + " new pictures)");
                covered = false;
                Thread.Sleep(500);
                Ui(() => a = lp.Frames);
                Thread.Sleep(700);
                Ui(() => b = lp.Frames);
                Check(b > a, "and carries on once it's uncovered (" + (b - a) + " new pictures)");

                Func<uint> aff = () => { uint v = 99; Ui(() => GetWindowDisplayAffinity(h, out v)); return v; };
                Ui(() => lp.TestHide(true));
                Check(aff() == 0x11, "Sovereign steps out of the picture while you place overlays");
                Check(LivePreview.KeysWatched, "the screenshot keys are watched only now");
                var t = new Thread(LivePreview.TestBackIn);   // from another thread, like the key watcher
                t.Start();
                t.Join();
                Check(aff() == 0, "a screenshot key brings Sovereign straight back");
                Ui(() => lp.TestHide(true));
                Check(aff() == 0, "and it stays in for a few seconds");
                Ui(() => { LivePreview.TestBackOut(); lp.TestHide(true); });
                Check(aff() == 0x11, "then steps out again");
                Ui(() => lp.TestHide(false));
                Thread.Sleep(200);
                Check(aff() == 0 && !LivePreview.KeysWatched, "leaving puts it back and stops watching the keys");
            }
            finally
            {
                LivePreview.TestBackOut();
                Ui(() => host.Close());
            }
        }

        static void SourcesTest(Core core)
        {
            var S = core.S;
            string[] keep = { S.Covers, S.SourceOrder, S.SourceLocks, S.InputPlace, S.CamPlace, S.OverlayPresets };
            bool keepInput = S.InputOverlay, keepCam = S.HandCam;
            // other sources you may have on (a colour set, performance, song, lyrics, the separate pieces) are set aside too
            string keepLook = S.LookSet;
            bool[] keepMore = { S.StatsOverlay, S.SongOverlay, S.LyricsOverlay, S.KeyboardOverlay, S.WasdOverlay, S.MouseOverlay, S.BarsOverlay };
            S.LookSet = ""; S.OverlayPresets = ""; S.StatsOverlay = S.SongOverlay = S.BarsOverlay = S.LyricsOverlay = S.KeyboardOverlay = S.WasdOverlay = S.MouseOverlay = false;
            string cdir = Path.Combine(dir, "source-covers");
            Directory.CreateDirectory(cdir);
            CoverFiles.Folder = cdir;
            try
            {
                // ---- the list (made-up settings, put back afterwards; the self-test never saves them)
                var ov = new Overlays(core) { Live = false };
                S.Covers = CoverFiles.Format(new List<Cover>
                {
                    new Cover { File = "a.png", Place = Overlays.DefaultCover, Opacity = 100, On = true },
                    new Cover { File = "b.gif", Place = Overlays.DefaultCover, Opacity = 100, On = false }
                });
                S.InputOverlay = true; S.HandCam = false; S.SourceOrder = ""; S.SourceLocks = "";
                Func<string> list = () => string.Join(" ", ov.Order());
                Check(list() == "cover:a.png cover:b.gif input", "before there's a list, what you already had is on it (" + list() + ")");
                S.SourceOrder = "input|cam|cover:b.gif|junk";
                Check(list() == "cover:a.png input cam cover:b.gif", "your order is kept, a hidden hand cam stays on it, unknown names drop off, new pictures go on top (" + list() + ")");
                Check(ov.NameOf("cover:b.gif") == "b" && ov.NameOf("cam") == "Hand cam", "each has a name");
                Check(ov.Move("cam", 1) && list() == "cover:a.png cam input cover:b.gif", "moving one up swaps it with the one above (" + list() + ")");
                Check(!ov.Move("cover:a.png", 1), "the top one can't go higher");
                ov.ToEdge("cover:b.gif", true);
                Check(list() == "cover:b.gif cover:a.png cam input" && S.SourceOrder == "cover:b.gif|cover:a.png|cam|input", "bring to front puts it on top, and it's saved (" + S.SourceOrder + ")");
                ov.SetOn("input", false);
                Check(!S.InputOverlay && list().Contains("input"), "hiding one keeps it on the list");
                Check(!ov.IsOn("cover:b.gif"), "a hidden picture reads as hidden");
                ov.SetOn("cover:b.gif", true);
                Check(ov.IsOn("cover:b.gif") && CoverFiles.Parse(S.Covers).First(c => c.File == "b.gif").On, "showing a picture turns it on");
                ov.SetLocked("cam", true);
                Check(ov.IsLocked("cam") && !ov.IsLocked("input"), "a lock is kept for that one only");
                ov.SetLocked("cam", false);
                Check(!ov.IsLocked("cam") && S.SourceLocks == "", "and comes off");
                ov.SetPlace("input", new OverlayPlace(0.3, 0.4, 0.2));
                Check(S.InputPlace == "0.3,0.4,0.2", "a hidden one can still be placed (" + S.InputPlace + ")");
                ov.ResetPlace("input");
                Check(S.InputPlace == Overlays.DefaultInput.ToString(), "reset puts it back where Sovereign first put it");
                ov.SetLocked("cam", true);
                ov.Remove("cam");
                Check(!S.HandCam && !list().Contains("cam") && S.SourceLocks == "", "removing the hand cam takes it off the list (and its lock)");
                ov.Remove("cover:a.png");
                Check(!CoverFiles.Parse(S.Covers).Any(c => c.File == "a.png") && !list().Contains("cover:a.png"), "removing a picture takes it out of Sovereign");
                ov.Add("cam");
                Check(S.HandCam && ov.Order()[0] == "cam", "adding one puts it on top, shown");

                // ---- the real stacking on your screen, with windows kept far off it
                Rect savedBounds = OverlayScreen.Bounds;
                var ws = new List<OverlayWindow>();
                Ui(() =>
                {
                    OverlayScreen.Bounds = new Rect(-30000, 0, 1920, 1080);
                    foreach (string n in new[] { "A", "B", "C" })
                    {
                        var w = new OverlayWindow(n, new System.Windows.Controls.Border { Width = 100, Height = 60, Background = Brushes.Gray }, 0.6, () => new OverlayPlace(0.1, 0.1, 0.1), p => { }) { Managed = true };
                        w.Show();
                        ws.Add(w);
                    }
                });
                Thread.Sleep(200);
                Ui(() =>
                {
                    Overlays.Stack(new[] { ws[2], ws[0], ws[1] });
                    int c = ZRank(ws[2].Handle), a = ZRank(ws[0].Handle), b = ZRank(ws[1].Handle);
                    Check(c >= 0 && c < a && a < b, "the overlays stack on your screen in your order (C " + c + ", A " + a + ", B " + b + ")");
                    Overlays.Stack(new[] { ws[1], ws[2], ws[0] });
                    c = ZRank(ws[2].Handle); a = ZRank(ws[0].Handle); b = ZRank(ws[1].Handle);
                    Check(b < c && c < a, "and restack when the order changes (B " + b + ", C " + c + ", A " + a + ")");
                    Check(ws.All(w => (Native.GetWindowLongPtr(w.Handle, Native.GWL_EXSTYLE).ToInt64() & 0x8) != 0), "they're all still on top of other windows");
                });

                // ---- the preview follows the pick and honours locks
                LivePreview lp = null;
                Window host = null;
                OverlayWindow picked = null;
                Ui(() =>
                {
                    LivePreview.TestSource = () => new[] { ws[0], ws[1] };   // bottom first
                    lp = new LivePreview(core, true, false) { Follow = () => picked, Locked = w => w == ws[1] };
                    host = new Window
                    {
                        WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
                        WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, Width = 960, Height = 540, Content = lp
                    };
                    host.Show();
                });
                Thread.Sleep(400);
                Ui(() =>
                {
                    int ia = lp.TestWin(0) == ws[0] ? 0 : 1, ib = 1 - ia;
                    Check(lp.TestZ(ib) > lp.TestZ(ia), "on the preview, the one on top of the list is on top");
                    picked = ws[1];
                    lp.TestSync();
                    Check(lp.Selected == ws[1], "picking one in the list picks it on the preview");
                    double left = ws[1].Left;
                    lp.TestDrag(ib, 1, 80, 40);
                    lp.TestNudge(ib, 1, 0, true);
                    Check(Math.Abs(ws[1].Left - left) < 0.01, "a locked one can't be dragged or nudged");
                    left = ws[0].Left;
                    picked = ws[0];
                    lp.TestDrag(ia, 1, 80, 0);
                    Check(Math.Abs(ws[0].Left - left) > 1, "an unlocked one still can");
                    picked = null;
                    lp.TestSync();
                    Check(lp.Selected == null, "picking nothing clears it");
                    host.Close();
                    foreach (var w in ws) w.Close();
                    LivePreview.TestSource = null;
                    OverlayScreen.Bounds = savedBounds;
                });
            }
            finally
            {
                S.Covers = keep[0]; S.SourceOrder = keep[1]; S.SourceLocks = keep[2]; S.InputPlace = keep[3]; S.CamPlace = keep[4]; S.OverlayPresets = keep[5];
                S.InputOverlay = keepInput; S.HandCam = keepCam;
                S.LookSet = keepLook; S.StatsOverlay = keepMore[0]; S.SongOverlay = keepMore[1]; S.LyricsOverlay = keepMore[2]; S.KeyboardOverlay = keepMore[3]; S.WasdOverlay = keepMore[4]; S.MouseOverlay = keepMore[5]; S.BarsOverlay = keepMore[6];
                CoverFiles.Folder = null;
            }
        }

        static void PreviewTest(Core core)
        {
            Func<Rect, Rect, bool> near = (a, b) => Math.Abs(a.X - b.X) < 0.01 && Math.Abs(a.Y - b.Y) < 0.01 && Math.Abs(a.Width - b.Width) < 0.01 && Math.Abs(a.Height - b.Height) < 0.01;
            // ---- the maths for snapping and resizing
            double g;
            Check(Math.Abs(LivePreview.SnapAxis(97, 10, 200, 6, out g) - 95) < 1e-9 && g == 100, "a box near the middle snaps onto it");
            Check(LivePreview.SnapAxis(3, 10, 200, 6, out g) == 0 && g == 0, "a box near the edge snaps onto it");
            Check(LivePreview.SnapAxis(50, 10, 200, 6, out g) == 50 && g < 0, "a box away from the edges and the middle stays where you put it");
            var r = LivePreview.ResizeRect(new Rect(100, 100, 100, 50), 5, 50, 0, 10, 1000, 1000);
            Check(near(r, new Rect(100, 100, 150, 75)), "pulling the bottom-right corner out makes it bigger and keeps its shape (" + r + ")");
            r = LivePreview.ResizeRect(new Rect(100, 100, 100, 50), 2, 20, 0, 10, 1000, 1000);
            Check(near(r, new Rect(120, 110, 80, 40)), "pulling the top-left corner in makes it smaller and the opposite corner stays put (" + r + ")");
            r = LivePreview.ResizeRect(new Rect(900, 100, 100, 50), 5, 500, 0, 10, 1000, 1000);
            Check(near(r, new Rect(900, 100, 100, 50)), "it can't grow past the edge of the screen (" + r + ")");
            r = LivePreview.ResizeRect(new Rect(100, 100, 100, 50), 3, -1000, 0, 10, 1000, 1000);
            Check(Math.Abs(r.Width - 10) < 0.01 && Math.Abs(r.Bottom - 150) < 0.01, "it can't shrink to nothing (" + r + ")");

            var split = new AppSettings { PreviewSplit = 3 };
            split.Normalize();
            var split2 = new AppSettings { PreviewSplit = double.NaN };
            split2.Normalize();
            Check(split.PreviewSplit == 0.85 && split2.PreviewSplit == AppSettings.DefaultPreviewSplit && new AppSettings().PreviewSplit == 0.62, "the preview's share of the Overlays page stays sensible");

            // ---- picking and moving on the preview, with an overlay kept far off your screen
            Rect savedBounds = OverlayScreen.Bounds;
            double savedScale = OverlayScreen.Scale;
            string place = "0.1,0.2,0.25";
            OverlayWindow w = null;
            LivePreview lp = null;
            Window host = null;
            Size st = Size.Empty;
            Ui(() =>
            {
                OverlayScreen.Bounds = new Rect(-30000, 0, 1920, 1080);
                OverlayScreen.Scale = 1;
                var v = new InputVisual(true, true, core.AccentColor, null);
                w = new OverlayWindow("Test", v, v.Height / v.Width, () => OverlayPlace.Parse(place, Overlays.DefaultInput), np => place = np.ToString());
                w.Show();
                LivePreview.TestSource = () => new[] { w };
                lp = new LivePreview(core, true, true) { ForceLive = true };
                host = new Window
                {
                    WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = 0, Width = 960, Height = 540, Content = lp
                };
                host.Show();
            });
            Thread.Sleep(400);
            Ui(() =>
            {
                st = lp.StageSize;
                Check(lp.ItemCount == 1, "the overlay shows up on the preview");
                Check(near(lp.TestBox(0), new Rect(0.1 * st.Width, 0.2 * st.Height, 0.25 * st.Width, w.Height / 1080 * st.Height)), "its box sits where the overlay is (" + lp.TestBox(0) + " on " + st + ")");
                lp.TestDrag(0, 1, 0.1 * st.Width, 0.05 * st.Height);
                Check(lp.Selected == w, "clicking it picks it");
                Check(place == "0.2,0.25,0.25", "dragging it moves it and saves the new place (" + place + ")");
                Check(Math.Abs(w.Left - (-30000 + 0.2 * 1920)) < 0.5 && Math.Abs(w.Top - 0.25 * 1080) < 0.5, "the overlay on the screen moves with it (" + w.Left + ", " + w.Top + ")");
                // put its middle 3 px from the screen's middle: it snaps there
                var b = lp.TestBox(0);
                lp.TestDrag(0, 1, st.Width / 2 + 3 - (b.X + b.Width / 2), 0);
                b = lp.TestBox(0);
                Check(Math.Abs(b.X + b.Width / 2 - st.Width / 2) < 0.01, "dragged near the middle, it snaps onto the middle (" + place + ")");
                lp.TestDrag(0, 5, 0.1 * st.Width, 0);
                Check(place.EndsWith(",0.35") && Math.Abs(w.Width - 0.35 * 1920) < 0.5, "pulling its corner resizes it, on the screen too (" + place + ", " + w.Width + ")");
                double left = w.Left;
                lp.TestNudge(0, 1, 0, false);
                Check(Math.Abs(w.Left - left - 1) < 0.05, "an arrow key nudges it one pixel (" + (w.Left - left).ToString("0.##") + ")");
                left = w.Left;
                lp.TestNudge(0, -1, 0, true);
                Check(Math.Abs(left - w.Left - 10) < 0.05, "Shift and an arrow key nudge it ten (" + (left - w.Left).ToString("0.##") + ")");
            });
            int f0 = 0, f1 = 0;
            Ui(() => f0 = lp.Frames);
            var cpu0 = Process.GetCurrentProcess().TotalProcessorTime;
            Thread.Sleep(1000);
            double cpuMs = (Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalMilliseconds;
            Ui(() =>
            {
                f1 = lp.Frames;
                var dd = core.Engine.Display ?? Displays.Resolve(core.S.Display);
                Say("  " + (f1 - f0) + " pictures in a second, " + lp.GrabMs.ToString("0.0") + " ms each to copy from a " + dd.Width + "x" + dd.Height + " screen, "
                    + lp.PictureWidth + " px wide for a " + st.Width + " px box; Sovereign used " + cpuMs.ToString("0") + " ms of CPU in that second");
                bool game = core.Games != null && core.Games.GameRunning;
                Check(f1 - f0 >= (game ? 10 : 20), game ? "with a game open it still moves, about 15 pictures a second (" + (f1 - f0) + ")" : "it moves smoothly, about 30 pictures a second (" + (f1 - f0) + ")");
                double scale = PresentationSource.FromVisual(lp).CompositionTarget.TransformToDevice.M11;
                var d = core.Engine.Display ?? Displays.Resolve(core.S.Display);
                int want = LivePreview.GrabWidth(st.Width * scale, d.Width);
                Check(lp.PictureWidth == want && want >= Math.Min(d.Width, st.Width * scale), "the picture is at least as sharp as the box (" + lp.PictureWidth + " px for a " + st.Width * scale + " px box)");
                Check(LivePreview.GrabWidth(336, 2560) == 672 && LivePreview.GrabWidth(1400, 3840) == 2560 && LivePreview.GrabWidth(1200, 1920) == 1920, "it copies twice the box, never more than the screen has");
                LivePreview.TestSource = () => new OverlayWindow[0];
                lp.TestSync();
                Check(lp.ItemCount == 0 && lp.Selected == null, "an overlay that's turned off leaves the preview");
                host.Close();
            });
            Thread.Sleep(300);
            Ui(() =>
            {
                Check(!lp.Live, "it stops when it's closed");
                w.Close();
                LivePreview.TestSource = null;
                OverlayScreen.Bounds = savedBounds;
                OverlayScreen.Scale = savedScale;
            });
        }

        /// <summary>Shows a magenta overlay and a window with the live preview on your screen for a moment: the preview's
        /// picture has the overlay in it, and the window steps out of screen grabs while it's hidden. Only by name.</summary>
        static void PreviewLive(Core core)
        {
            string err;
            OverlayScreen.Update(core.S.Display);
            var d = Displays.Resolve(core.S.Display);
            string pic = Path.Combine(dir, "magenta.png");
            Engine.Run(Paths.FFmpeg, "-hide_banner -loglevel error -f lavfi -i color=c=0xFF00FF:s=160x90 -frames:v 1 -y \"" + pic + "\"", 30000, out err);
            OverlayWindow w = null;
            LivePreview lp = null;
            Window host = null;
            Ui(() =>
            {
                string e2;
                w = new OverlayWindow("Live test", new CoverView(CoverFrames.Load(pic, out e2), 100), 90.0 / 160, () => new OverlayPlace(0.45, 0.45, 0.1), np => { });
                w.Show();
                LivePreview.TestSource = () => new[] { w };
                lp = new LivePreview(core, true, true) { ForceLive = true };
                var band = new System.Windows.Controls.Border { Height = 40, Background = new SolidColorBrush(Color.FromRgb(0, 255, 255)) };
                System.Windows.Controls.DockPanel.SetDock(band, System.Windows.Controls.Dock.Top);
                var dock = new System.Windows.Controls.DockPanel();
                dock.Children.Add(band);
                dock.Children.Add(lp);
                host = new Window
                {
                    WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = OverlayScreen.Bounds.X + 40, Top = OverlayScreen.Bounds.Y + 40, Width = 480, Height = 310, Content = dock
                };
                host.Show();
            });
            Thread.Sleep(900);
            int bx = 0, by = 0;
            Ui(() =>
            {
                var b = lp.TestBox(0);
                var c = lp.TestPixel(b.X + b.Width / 2, b.Y + b.Height / 2);
                Say("  preview picture under the overlay's box: R" + c.R + " G" + c.G + " B" + c.B);
                Check(c.R > 200 && c.G < 60 && c.B > 200, "the overlay is in the preview's picture, under its box");
                bx = (int)((host.Left + 240) * OverlayScreen.Scale); by = (int)((host.Top + 20) * OverlayScreen.Scale);
            });
            Func<System.Drawing.Color> grab = () =>
            {
                using (var b = new System.Drawing.Bitmap(1, 1))
                {
                    using (var gr = System.Drawing.Graphics.FromImage(b)) gr.CopyFromScreen(bx, by, 0, 0, new System.Drawing.Size(1, 1));
                    return b.GetPixel(0, 0);
                }
            };
            var shown = grab();
            Check(shown.R < 40 && shown.G > 200 && shown.B > 200, "the test window is in a screen grab to begin with (R" + shown.R + " G" + shown.G + " B" + shown.B + ")");
            Ui(() => lp.TestHide(true));
            Thread.Sleep(300);
            uint affOn = 99;
            Ui(() => GetWindowDisplayAffinity(new WindowInteropHelper(host).Handle, out affOn));
            Check(affOn == 0x11, "Sovereign's window is marked to stay out of captures while the preview runs (0x" + affOn.ToString("X") + ")");
            uint affOv = 99;
            Ui(() => GetWindowDisplayAffinity(new WindowInteropHelper(w).Handle, out affOv));
            Check(affOv == 0, "your overlays stay in the picture (0x" + affOv.ToString("X") + ")");
            var hidden = grab();
            Check(!(hidden.R < 40 && hidden.G > 200 && hidden.B > 200), "while the preview runs, Sovereign's window steps out of screen grabs (R" + hidden.R + " G" + hidden.G + " B" + hidden.B + ")");
            Ui(() => lp.TestHide(false));
            Thread.Sleep(300);
            uint affOff = 99;
            Ui(() => GetWindowDisplayAffinity(new WindowInteropHelper(host).Handle, out affOff));
            Check(affOff == 0, "the mark comes off when the preview stops (0x" + affOff.ToString("X") + ")");
            var back = grab();
            Check(back.R < 40 && back.G > 200 && back.B > 200, "and comes back after (R" + back.R + " G" + back.G + " B" + back.B + ")");
            Ui(() => { host.Close(); w.Close(); LivePreview.TestSource = null; });
        }

        /// <summary>Puts a small magenta box on your screen for a moment, grabs one frame the way recording does and
        /// checks the box is in it. Only when asked for by name: it shows on your screen.</summary>
        static void OverlaysLive(Core core)
        {
            string err;
            OverlayScreen.Update(core.S.Display);
            var d = Displays.Resolve(core.S.Display);
            string pic = Path.Combine(dir, "magenta.png"), shot = Path.Combine(dir, "overlay-in-capture.png");
            Engine.Run(Paths.FFmpeg, "-hide_banner -loglevel error -f lavfi -i color=c=0xFF00FF:s=160x90 -frames:v 1 -y \"" + pic + "\"", 30000, out err);
            OverlayWindow w = null;
            Ui(() =>
            {
                string e2;
                var frames = CoverFrames.Load(pic, out e2);
                w = new OverlayWindow("Live test", new CoverView(frames, 100), 90.0 / 160, () => new OverlayPlace(0.45, 0.45, 0.1), np => { });
                w.Show();
            });
            Thread.Sleep(800);
            double cx = 0, cy = 0;
            Ui(() => { cx = (w.Left + w.Width / 2) * OverlayScreen.Scale - d.X; cy = (w.Top + w.Height / 2) * OverlayScreen.Scale - d.Y; });
            Engine.Run(Paths.FFmpeg, "-hide_banner -loglevel error -f lavfi -i ddagrab=output_idx=" + d.OutputIndex + ":framerate=30:draw_mouse=0 -vf hwdownload,format=bgra -frames:v 1 -y \"" + shot + "\"", 30000, out err);
            Ui(() => w.Close());
            Check(File.Exists(shot), "a frame was captured" + (File.Exists(shot) ? "" : " (" + (err ?? "").Trim() + ")"));
            if (!File.Exists(shot)) return;
            var bmp = new FormatConvertedBitmap(BitmapDecoder.Create(new Uri(shot), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Bgra32, null, 0);
            var px = new byte[4];
            int x = (int)cx, y = (int)cy;
            bmp.CopyPixels(new Int32Rect(Math.Max(0, Math.Min(bmp.PixelWidth - 1, x)), Math.Max(0, Math.Min(bmp.PixelHeight - 1, y)), 1, 1), px, 4, 0);
            Say("  pixel at " + x + "," + y + " of " + bmp.PixelWidth + "x" + bmp.PixelHeight + ": R" + px[2] + " G" + px[1] + " B" + px[0]);
            Check(px[2] > 200 && px[1] < 60 && px[0] > 200, "the overlay is in the captured picture");
        }

        static void OverlaysTest(Core core)
        {
            // ---- places
            var p = OverlayPlace.Parse("0.25,0.5,0.3", Overlays.DefaultInput);
            Check(Math.Abs(p.X - 0.25) < 1e-9 && Math.Abs(p.Y - 0.5) < 1e-9 && Math.Abs(p.W - 0.3) < 1e-9, "a saved place reads back");
            Check(OverlayPlace.Parse("junk", Overlays.DefaultInput).W == Overlays.DefaultInput.W, "a broken place falls back to the default");
            var q = OverlayPlace.Parse("0.95,1.4,0.3", Overlays.DefaultInput);
            Check(q.X + q.W <= 1.0001 && q.Y <= 0.98, "a place off the screen is pulled back on (" + q + ")");

            // ---- raw input records: made-up ones, so no real key or click is ever sent
            var events = new List<string>();
            var raw = new RawInput();
            raw.Key = (vk, d) => events.Add("k" + vk.ToString("X2") + (d ? "+" : "-"));
            raw.Button = (i, d) => events.Add("b" + i + (d ? "+" : "-"));
            raw.Wheel = d => events.Add("w" + d);
            raw.Feed(RawKey(0x11, 0, 0x57)); raw.Feed(RawKey(0x11, 0, 0x57)); raw.Feed(RawKey(0x11, 1, 0x57));   // W down, a repeat, up
            raw.Feed(RawKey(0x2A, 2, 0x10)); raw.Feed(RawKey(0x2A, 3, 0x10));                                    // the fake shift around arrow keys
            raw.Feed(RawKey(0x2A, 0, 0x10)); raw.Feed(RawKey(0x36, 0, 0x10)); raw.Feed(RawKey(0x2A, 1, 0x10)); raw.Feed(RawKey(0x36, 1, 0x10));   // both shifts
            raw.Feed(RawMouse(0x0001, 0)); raw.Feed(RawMouse(0x0002, 0)); raw.Feed(RawMouse(0x0040, 0)); raw.Feed(RawMouse(0x0080, 0));
            raw.Feed(RawMouse(0x0400, 120)); raw.Feed(RawMouse(0x0400, -120)); raw.Feed(RawMouse(0x0002, 0));   // wheel up, down, a stray release
            raw.Feed(RawMouse(0x0005, 0)); raw.Feed(RawMouse(0x000A, 0));                                       // both buttons in one record
            string got = string.Join(" ", events);
            Say("  events: " + got);
            Check(got == "k57+ k57- k10+ k10+ k10- k10- b0+ b0- b3+ b3- w120 w-120 b0+ b1+ b0- b1-", "presses come through once each; repeats, fake shifts and stray releases are ignored");

            bool started = false;
            string why = null;
            Ui(() => { var r = new RawInput(); started = r.Start(out why); r.Dispose(); });
            Check(started, "Windows lets Sovereign listen for keys and clicks" + (why != null ? " (" + why + ")" : ""));

            // ---- the overlay window, kept far off your screen
            InputVisual v = null;
            OverlayWindow w = null;
            Rect savedBounds = OverlayScreen.Bounds;
            string place = "0.1,0.2,0.25";
            Ui(() =>
            {
                v = new InputVisual(true, true, core.AccentColor, null);
                OverlayScreen.Bounds = new Rect(-30000, 0, 1920, 1080);
                w = new OverlayWindow("Test", v, v.Height / v.Width, () => OverlayPlace.Parse(place, Overlays.DefaultInput), np => place = np.ToString());
                w.Show();
            });
            Thread.Sleep(300);
            Ui(() =>
            {
                Check(v.KeyCount == 17, "17 keys: 1-4, Tab QWER, Shift ASDF, Ctrl Alt Space");
                Check(Math.Abs(w.Left - (-30000 + 192)) < 1 && Math.Abs(w.Top - 216) < 1 && Math.Abs(w.Width - 480) < 1, "it sits where its place says (" + w.Left + ", " + w.Top + ", " + w.Width + ")");
                IntPtr h = new WindowInteropHelper(w).Handle;
                long ex = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE).ToInt64();
                Check(w.ClickThrough, "clicks go through it");
                Check((ex & Native.WS_EX_NOACTIVATE) != 0 && (ex & Native.WS_EX_TOOLWINDOW) != 0, "it never takes focus and stays out of Alt+Tab");
                Check((ex & 0x8) != 0, "it stays on top of other windows");
                uint aff;
                Check(GetWindowDisplayAffinity(h, out aff) && aff == 0, "it isn't hidden from capture, so it's in your clips");
                w.SetEditing(true);
                Check(!w.ClickThrough, "while moving overlays, you can grab it");
                w.SetEditing(false);
                Check(w.ClickThrough, "after moving, clicks go through again");

                v.Key(0x57, true);
                Check(v.KeyLevel(0x57) == 1, "a held key lights up");
                v.Key(0xA0, true);
                Check(v.KeyLevel(0x10) == 1, "left shift lights SHIFT");
                v.Key(0x57, false);
                Check(v.LastFadeDelay.TotalMilliseconds > 20, "a very quick tap still stays lit for a few frames (" + v.LastFadeDelay.TotalMilliseconds.ToString("0") + " ms)");
                Check(!v.Key(0x70, true), "keys that aren't on the overlay are left alone");
                v.Button(0, true);
                Check(v.ButtonLevel(0) == 1, "a left click lights up");
                v.Button(0, false);
            });
            Thread.Sleep(450);
            Ui(() =>
            {
                Check(v.KeyLevel(0x57) < 0.01, "a released key fades out (" + F(v.KeyLevel(0x57)) + ")");
                Check(v.KeyLevel(0x10) == 1, "a key still held stays lit");
                Check(v.ButtonLevel(0) < 0.01, "a released click fades out");
                w.Close();
                OverlayScreen.Bounds = savedBounds;
            });

            // ---- pictures and GIFs, in the test folder
            string cdir = Path.Combine(dir, "covers"), srcDir = Path.Combine(dir, "cover-sources");
            Directory.CreateDirectory(srcDir);
            CoverFiles.Folder = cdir;
            try
            {
                string gif = Path.Combine(srcDir, "Party time!.gif"), png = Path.Combine(srcDir, "logo.png"), txt = Path.Combine(srcDir, "notes.png"), err;
                Engine.Run(Paths.FFmpeg, "-hide_banner -loglevel error -f lavfi -i testsrc2=s=320x180:r=10:d=2 -y \"" + gif + "\"", 60000, out err);
                Engine.Run(Paths.FFmpeg, "-hide_banner -loglevel error -f lavfi -i color=c=red:s=200x100 -frames:v 1 -y \"" + png + "\"", 60000, out err);
                File.WriteAllText(txt, "not a picture");
                string fg = CoverFiles.Add(gif, out err);
                Check(fg != null, "a GIF can be added" + (err != null ? " (" + err + ")" : ""));
                Check(fg == "Party_time.gif", "Sovereign's copy gets a plain name (" + fg + ")");
                Check(CoverFiles.Add(gif, out err) == fg, "adding the same GIF again doesn't make a second copy");
                string fp = CoverFiles.Add(png, out err);
                Check(fp != null, "a PNG can be added");
                Check(CoverFiles.Add(txt, out err) == null, "a file that isn't a picture is refused (" + err + ")");
                var fr = fg != null ? CoverFrames.Load(CoverFiles.PathOf(fg), out err) : null;
                Check(fr != null && fr.Frames.Length >= 45 && fr.Frames.Length <= 55 && Math.Abs(fr.Fps - 25) < 0.01, "the GIF plays: " + (fr != null ? fr.Frames.Length + " frames at " + fr.Fps + " fps" : err));
                var fs = fp != null ? CoverFrames.Load(CoverFiles.PathOf(fp), out err) : null;
                Check(fs != null && fs.Frames.Length == 1 && fs.Width == 200, "a still picture is one frame, full size");
                var list = new List<Cover> { new Cover { File = "a.gif", Place = new OverlayPlace(0.1, 0.2, 0.3), Opacity = 70, On = false }, new Cover { File = "b.png", Place = new OverlayPlace(0.5, 0.5, 0.25) } };
                var back = CoverFiles.Parse(CoverFiles.Format(list));
                Check(back.Count == 2 && back[0].Opacity == 70 && !back[0].On && back[1].On && Math.Abs(back[0].Place.W - 0.3) < 1e-9 && back[1].File == "b.png", "covers are saved and read back");
                if (fg != null) CoverFiles.Remove(fg);
                Check(fg == null || (!File.Exists(CoverFiles.PathOf(fg)) && File.Exists(gif)), "removing a cover deletes only Sovereign's copy");
            }
            finally { CoverFiles.Folder = null; }

            // ---- hand cam: your cameras are listed but never opened here; a test picture stands in
            var cams = Cameras.List();
            Say("  cameras: " + (cams.Count == 0 ? "none found" : string.Join(", ", cams)));
            CamFeed feed = null;
            string ferr = null;
            bool fok = false;
            Ui(() => { feed = new CamFeed(); fok = feed.Start("-re -f lavfi -i testsrc2=s=1280x720:r=30", out ferr); });
            Thread.Sleep(2000);
            int frames = 0;
            Ui(() => { frames = feed.Frames; feed.Dispose(); });
            Check(fok && frames >= 20, "camera pictures arrive (" + frames + " frames in 2 s)" + (ferr != null ? " " + ferr : ""));
        }

        // ------------------------------------------------------------ games
        static void Games(Core core)
        {
            var g = core.Games;
            string[] games = { "robloxplayerbeta", "cs2", "valorant-win64-shipping", "fortniteclient-win64-shipping", "minecraft", "javaw" };
            string[] notGames = { "discord", "chrome", "msedge", "firefox", "spotify", "obs64", "steam", "explorer", "robloxstudiobeta", "code", "notepad" };
            // check the built-in list on its own: your "It's a game" / "Not a game" choices are put back afterwards
            string oldNot = core.S.NotGames, oldAlso = core.S.AlsoGames;
            if (!string.IsNullOrEmpty(oldNot) || !string.IsNullOrEmpty(oldAlso))
                Say("  (your own choices are left out of this check: It's a game = " + (oldAlso ?? "") + ", Not a game = " + (oldNot ?? "") + ")");
            try
            {
                core.S.NotGames = ""; core.S.AlsoGames = "";
                foreach (string e in games) Say("  " + e + ": " + (g.IsGame(e, null) ? "game" : "not a game"));
                foreach (string e in notGames) Check(!g.IsGame(e, null), e + " is not a game");
                Check(g.IsGame("robloxplayerbeta", null), "robloxplayerbeta is a game");
                Check(g.IsGame("somegame", @"C:\Program Files (x86)\Steam\steamapps\common\Some Game\somegame.exe"), "an exe in a Steam library is a game");

                // your own choice wins both ways
                core.S.NotGames = "robloxplayerbeta"; core.S.AlsoGames = "notepad";
                Check(!g.IsGame("robloxplayerbeta", null), "'Not a game' overrides a known game");
                Check(g.IsGame("notepad", null), "'It's a game' overrides the built-in list");
            }
            finally { core.S.NotGames = oldNot; core.S.AlsoGames = oldAlso; }

            var cur = g.Current;
            Say("  in front now: " + (cur == null ? "nothing" : cur.Exe + (cur.IsGame ? " (game)" : " (not a game)")));
            int pid = g.RunningGamePid;
            Say("  game open now: " + (pid == 0 ? "none" : ProcName(pid) + " (" + pid + ")"));
        }

        static string ProcName(int pid)
        {
            var p = Native.Processes().FirstOrDefault(x => x.Pid == pid);
            return p == null ? "?" : p.Exe;
        }

        // ------------------------------------------------------------ per-app audio
        static byte[] Tone(double seconds, double freq, double amp)
        {
            int rate = 48000, n = (int)(seconds * rate), data = n * 4;
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + data); w.Write(Encoding.ASCII.GetBytes("WAVE"));
            w.Write(Encoding.ASCII.GetBytes("fmt ")); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(rate); w.Write(rate * 4); w.Write((short)4); w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data")); w.Write(data);
            for (int i = 0; i < n; i++)
            {
                double env = Math.Min(1.0, Math.Min(i, n - i) / (0.05 * rate));
                short v = (short)(Math.Sin(2 * Math.PI * freq * i / rate) * amp * env * 32767);
                w.Write(v); w.Write(v);
            }
            w.Flush();
            return ms.ToArray();
        }

        const double Amp = 0.03;   // about -30 dB: quiet, but easy to measure

        static void Beep(double seconds)
        {
            using (var sp = new System.Media.SoundPlayer(new MemoryStream(Tone(seconds, 440, Amp)))) sp.PlaySync();
        }

        static AudioSource Source(string label, Func<LoopTarget> target)
        {
            var s = new AudioSource(true, "", () => 1f, () => false) { Label = label, Target = target };
            s.Start();
            return s;
        }

        static bool WaitFor(Func<bool> cond, int ms)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms) { if (cond()) return true; Thread.Sleep(50); }
            return cond();
        }

        static void PerApp(Core core)
        {
            Check(AudioRouting.Supported, "Windows supports per-app audio (build 19041 or newer)");
            if (!AudioRouting.Supported) return;
            int me = Process.GetCurrentProcess().Id;
            var inc = Source("TestOnlySovereign", () => new LoopTarget { Pid = me, Include = true, Name = "only this test" });
            var exc = Source("TestAllButSovereign", () => new LoopTarget { Pid = me, Include = false, Name = "everything but this test" });
            var all = Source("TestDevice", null);
            try
            {
                bool started = WaitFor(() => inc.DeviceName == "only this test" && exc.DeviceName == "everything but this test" && all.DeviceName.Length > 0, 5000);
                Check(started, "per-app capture starts (include: '" + inc.DeviceName + "', exclude: '" + exc.DeviceName + "', device: '" + all.DeviceName + "')");
                Thread.Sleep(400);
                inc.TakePeak(); exc.TakePeak(); all.TakePeak();
                Beep(2.0);
                Thread.Sleep(300);
                float pi = inc.TakePeak(), pe = exc.TakePeak(), pa = all.TakePeak();
                Say("  beep at " + F(Amp) + ": only-this-app peak " + F(pi) + ", everything-else peak " + F(pe) + ", whole-device peak " + F(pa));
                Check(pi > Amp * 0.5, "recording just one app hears that app");
                Check(pe < Amp * 0.5 || pe > Amp * 1.6, "recording everything except one app leaves that app out" + (pe >= Amp * 0.5 ? " (something else is playing too)" : ""));
                Check(pa > Amp * 0.5, "recording the whole device still hears it");
            }
            finally { inc.Stop(); exc.Stop(); all.Stop(); Thread.Sleep(300); }

            int voice = AudioRouting.VoicePid();
            Say("  voice chat app: " + (voice == 0 ? "none open" : ProcName(voice) + " (" + voice + ")"));
            if (voice != 0)
            {
                var vs = Source("TestVoice", () => new LoopTarget { Pid = voice, Include = true, Name = "voice chat" });
                try
                {
                    Check(WaitFor(() => vs.DeviceName == "voice chat", 5000), "voice chat capture starts");
                    vs.TakePeak();
                    Thread.Sleep(1500);
                    Say("  voice chat peak over 1.5 s: " + F(vs.TakePeak()) + " (0 unless someone is talking)");
                }
                finally { vs.Stop(); Thread.Sleep(300); }
            }
        }

        // ------------------------------------------------------------ the ffmpeg audio graph, every combination
        static string Ff { get { return Paths.FFmpeg; } }

        static int AudioStreams(string file)
        {
            string o;
            Engine.Run(Paths.FFprobe, "-v error -select_streams a -show_entries stream=index -of csv=p=0 \"" + file + "\"", 20000, out o);
            return o.Split('\n').Count(l => l.Trim().Length > 0);
        }

        static void NoiseTest()
        {
            var n = new AppSettings { MicNoiseSuppression = 250 };
            n.Normalize();
            Check(n.MicNoiseSuppression == 100, "it can't go past 100 %");
            var off = new AppSettings();
            var low = new AppSettings { MicNoiseSuppression = 20 };
            var high = new AppSettings { MicNoiseSuppression = 90 };
            Check(off.EngineSignature() != low.EngineSignature() && low.EngineSignature() == high.EngineSignature(), "turning it on restarts the capture once; moving the slider doesn't");

            const int rate = 48000, secs = 8;
            var rnd = new Random(7);
            int total = rate * secs;
            var voice = new float[total];
            var noise = new float[total];
            double b0 = 0, b1 = 0, b2 = 0;
            for (int i = 0; i < total; i++)
            {
                double t = i / (double)rate;
                bool talking = (t % 1.2) < 0.6;
                double env = talking ? Math.Pow(Math.Sin(Math.PI * (t % 1.2) / 0.6), 2) : 0;
                double f = 160 + 30 * Math.Sin(2 * Math.PI * 1.7 * t);   // a voice-like buzz, its pitch wandering
                double v = 0;
                for (int h = 1; h <= 8; h++) v += Math.Sin(2 * Math.PI * f * h * t + h) / h;
                voice[i] = (float)(0.12 * env * v);
                double w = rnd.NextDouble() * 2 - 1;   // pinkish noise, like a fan
                b0 = 0.99765 * b0 + w * 0.0990460; b1 = 0.96300 * b1 + w * 0.2965164; b2 = 0.57000 * b2 + w * 1.0526913;
                noise[i] = (float)(0.012 * (b0 + b1 + b2 + w * 0.1848));
            }
            Func<int, float[], float[]> run = (strength, mono) =>
            {
                var d = new Denoiser { Strength = strength };
                var outp = new float[total];
                var buf = new float[480 * 2];
                for (int i = 0; i < total; i += 480)
                {
                    int c = Math.Min(480, total - i);
                    for (int j = 0; j < c; j++) { buf[j * 2] = mono[i + j]; buf[j * 2 + 1] = mono[i + j]; }
                    d.Process(buf, c);
                    for (int j = 0; j < c; j++) outp[i + j] = buf[j * 2];
                }
                return outp;
            };
            // levels from 2 s on (after it has learned the noise), the output moved back by its delay
            Func<float[], int, bool?, double> level = (x, shift, talkingOnly) =>
            {
                double sum = 0; int cnt = 0;
                for (int i = 2 * rate; i < total - Denoiser.Latency; i++)
                {
                    double t = i / (double)rate;
                    bool talking = (t % 1.2) < 0.6;
                    if (talkingOnly.HasValue && talking != talkingOnly.Value) continue;
                    double v = x[i + shift];
                    sum += v * v; cnt++;
                }
                return 10 * Math.Log10(sum / Math.Max(1, cnt) + 1e-20);
            };
            var mix = new float[total];
            for (int i = 0; i < total; i++) mix[i] = voice[i] + noise[i];

            var sw = Stopwatch.StartNew();
            var same = run(0, mix);
            double worst = 0;
            for (int i = 0; i < total - Denoiser.Latency; i++) worst = Math.Max(worst, Math.Abs(same[i + Denoiser.Latency] - mix[i]));
            Check(worst < 1e-4, "at 0 % the sound comes through untouched, just " + Denoiser.Latency + " samples late (largest change " + worst.ToString("0.000000", CultureInfo.InvariantCulture) + ")");
            var cleaned = run(70, mix);
            long ms = sw.ElapsedMilliseconds;
            var quiet = run(70, noise);
            Func<double, string> db = v => v.ToString("0.0", CultureInfo.InvariantCulture) + " dB";
            double nIn = level(noise, 0, null), nOut = level(quiet, Denoiser.Latency, null);
            Check(nIn - nOut >= 10, "a fan on its own is turned down at 70 % (" + db(nIn) + " to " + db(nOut) + ")");
            double gIn = level(mix, 0, false), gOut = level(cleaned, Denoiser.Latency, false);
            Check(gIn - gOut >= 8, "and in the gaps between words (" + db(gIn) + " to " + db(gOut) + ")");
            double vIn = level(voice, 0, true), vOut = level(cleaned, Denoiser.Latency, true);
            Check(Math.Abs(vIn - vOut) <= 2.5, "while the voice keeps its level (" + db(vIn) + " clean, " + db(vOut) + " after)");
            double hard = level(run(100, noise), Denoiser.Latency, null), soft = level(run(20, noise), Denoiser.Latency, null);
            Check(hard < soft - 3, "higher takes out more (" + db(soft) + " at 20 %, " + db(hard) + " at 100 %)");
            Check(ms < 1500, "it's light: 16 s of stereo sound cleaned in " + ms + " ms");
        }

        static void Graphs()
        {
            foreach (int ch in new[] { 4, 6 })
                foreach (bool mic in new[] { false, true })
                    foreach (bool sep in new[] { false, true })
                    {
                        var cfg = new AppSettings { DesktopAudio = true, MicAudio = mic, SeparateTracks = sep };
                        var titles = new List<string>();
                        var maps = new List<string>();
                        string fc = Engine.AudioGraph(cfg, ch, 0, titles, maps);
                        string layout = ch == 6 ? "5.1" : "quad";
                        string pan = "pan=" + layout + string.Concat(Enumerable.Range(0, ch).Select(i => "|c" + i + "=c0"));
                        string outFile = Path.Combine(dir, "graph-" + ch + (mic ? "-mic" : "") + (sep ? "-sep" : "") + ".mka");
                        var a = new StringBuilder("-hide_banner -loglevel error -y -f lavfi -i \"sine=f=440:sample_rate=48000:d=1," + pan + "\" ");
                        a.Append("-filter_complex \"").Append(fc).Append("\" ");
                        foreach (string m in maps) a.Append("-map \"").Append(m).Append("\" ");
                        a.Append("-c:a aac -b:a 128k \"").Append(outFile).Append('"');
                        string err;
                        int code = Engine.Run(Ff, a.ToString(), 30000, out err);
                        int n = code == 0 ? AudioStreams(outFile) : -1;
                        Check(code == 0 && n == titles.Count, ch + " channels, mic " + (mic ? "on" : "off") + ", separate " + (sep ? "on" : "off") + ": " + string.Join(" / ", titles) + (code != 0 ? "  ffmpeg: " + err.Trim() : n != titles.Count ? "  got " + n + " tracks" : ""));
                        try { File.Delete(outFile); } catch { }
                    }
        }

        static double MaxVolume(string file, int track)
        {
            string o;
            Engine.Run(Ff, "-hide_banner -i \"" + file + "\" -map 0:a:" + track + " -af volumedetect -f null NUL", 30000, out o);
            var m = Regex.Match(o, @"max_volume:\s*(-?[\d.]+|-inf) dB");
            if (!m.Success) return double.NaN;
            if (m.Groups[1].Value == "-inf") return -999;
            return double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        /// <summary>The real path: sources -> named pipe -> ffmpeg, with voice chat on its own track and then "game only".</summary>
        static void PipeEndToEnd(Core core)
        {
            Record(core, "all", "track", "everything, voice chat on its own track");
            if (!AudioRouting.Supported) return;
            // pretend this test is the game, so "only the game" should hear the beep
            string oldAlso = core.S.AlsoGames;
            core.S.AlsoGames = AppSettings.JoinList(new HashSet<string>(AppSettings.SplitList(oldAlso)) { Process.GetCurrentProcess().ProcessName.ToLowerInvariant() });
            core.Games.Forget("", true);
            try
            {
                bool found = WaitFor(() => core.Games.RunningGamePid == Process.GetCurrentProcess().Id, 8000);
                int pid = core.Games.RunningGamePid;
                if (!found) Say("  note: another game is open (" + ProcName(pid) + "), so 'only the game' records that one instead of this test");
                Check(pid != 0, "a running game is found in the background (" + (pid == 0 ? "none" : ProcName(pid)) + ")");
                Record(core, "game", "off", "only the game (this test), voice chat left out", found);
            }
            finally { core.S.AlsoGames = oldAlso; core.Games.Forget(Process.GetCurrentProcess().ProcessName.ToLowerInvariant(), false); }
        }

        /// <summary>Your own desktop sound settings through the real pipe while a steady tone plays: every stretch of
        /// digital silence in it is a dropout. With video, ffmpeg records the screen at your settings at the same time,
        /// exactly as instant replay does. Writes audio-trace*.csv (every packet, placement and read) next to the report.</summary>
        static void Dropouts(Core core, bool withVideo)
        {
            var cfg = AppSettings.Load();   // a copy: never saved
            cfg.MicAudio = false; cfg.DesktopMuted = false; cfg.DesktopVolume = 100; cfg.AudioOffsetMs = 0;
            const int seconds = 14;
            string tag = withVideo ? "-video" : "";
            string tracePath = Path.Combine(dir, "audio-trace" + tag + ".csv");
            string outFile = Path.Combine(dir, "dropouts.ts");
            var data = new MemoryStream();
            int ch = 4;
            string vpipe = null;
            if (withVideo)
            {
                string cache = core.S.PipelineCache ?? "";
                int eq = cache.IndexOf('=');
                vpipe = eq > 0 ? cache.Substring(eq + 1) : null;
                if (core.Engine.Display == null) core.Engine.Display = Displays.Resolve(core.S.Display);
                if (vpipe == null || core.Engine.Display == null) { Say("  no encoder detected yet"); return; }
                try { File.Delete(outFile); } catch { }
            }
            var err = new StringBuilder();
            double toneFrom = 0, toneTo = 0;   // seconds on the pipe's timeline
            using (var tw = new StreamWriter(tracePath))
            {
                AudioSource.Trace = TextWriter.Synchronized(tw);
                try
                {
                    using (var pipe = new AudioPipe(cfg, new AudioRouting(cfg, core.Games)))
                    {
                        ch = pipe.Channels;
                        pipe.Start();
                        Thread reader;
                        if (!withVideo)
                            reader = new Thread(() =>
                            {
                                using (var c = new System.IO.Pipes.NamedPipeClientStream(".", pipe.PipeName, System.IO.Pipes.PipeDirection.In))
                                {
                                    c.Connect(5000);
                                    var buf = new byte[1 << 16];
                                    var sw = Stopwatch.StartNew();
                                    int r;
                                    while (sw.ElapsedMilliseconds < (seconds + 1) * 1000 && (r = c.Read(buf, 0, buf.Length)) > 0) data.Write(buf, 0, r);
                                }
                            }) { IsBackground = true };
                        else
                        {
                            var titles = new List<string>();
                            var maps = new List<string>();
                            string fc = Engine.AudioGraph(cfg, pipe.Channels, 1, titles, maps);
                            var a = new StringBuilder("-hide_banner -loglevel warning -y -probesize 32 -analyzeduration 0 -f lavfi -i \"").Append(core.Engine.VideoGraph(vpipe, core.Engine.Display)).Append("\" ");
                            a.Append("-probesize 32 -analyzeduration 0 -f f32le -sample_rate 48000 -ch_layout ").Append(AudioPipe.Layout(pipe.Channels)).Append(" -i \"").Append(pipe.FfmpegPath).Append("\" ");
                            a.Append("-filter_complex \"").Append(fc).Append("\" -map 0:v ");
                            foreach (string m in maps) a.Append("-map \"").Append(m).Append("\" ");
                            a.Append(Engine.Shortest).Append("-t ").Append(seconds).Append(' ').Append(core.Engine.EncoderArgs(vpipe));
                            a.Append("-c:a aac -b:a ").Append(cfg.AudioBitrate).Append("k -ar 48000 -f mpegts \"").Append(outFile).Append('"');
                            Say("  video: " + vpipe + " at " + core.S.Fps + " FPS, " + core.Engine.Display.Width + "x" + core.Engine.Display.Height);
                            reader = new Thread(() =>
                            {
                                var psi = new ProcessStartInfo(Ff, a.ToString()) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
                                using (new StillNudge(() => 1000, () => core.Engine.Display))
                                using (var p = Process.Start(psi))
                                {
                                    try { p.PriorityClass = ProcessPriorityClass.AboveNormal; } catch { }
                                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
                                    p.BeginErrorReadLine();
                                    if (!p.WaitForExit((seconds + 20) * 1000)) { try { p.Kill(); } catch { } }
                                }
                            }) { IsBackground = true };
                        }
                        reader.Start();
                        Thread.Sleep(700);
                        Say("  desktop source: " + pipe.DesktopName + "  ·  playing a steady tone for " + (seconds - 2) + " s");
                        long toneStart = Stopwatch.GetTimestamp();
                        using (var sp = new System.Media.SoundPlayer(new MemoryStream(Tone(seconds - 2, 440, Amp)))) sp.PlaySync();
                        long toneEnd = Stopwatch.GetTimestamp();
                        reader.Join((seconds + 25) * 1000);
                        // only the middle of the tone counts: before and after it, quiet sound from other apps can be truly silent
                        toneFrom = (toneStart - pipe.StartTicks) / (double)Stopwatch.Frequency + 0.3;
                        toneTo = (toneEnd - pipe.StartTicks) / (double)Stopwatch.Frequency - 0.3;
                    }
                }
                finally { AudioSource.Trace = null; }
            }
            float[] f;
            if (withVideo)
            {
                if (err.Length > 0) Say("  ffmpeg: " + err.ToString().Trim().Replace("\n", "\n          "));
                if (!File.Exists(outFile)) { Check(false, "recorded the screen and sound"); return; }
                string raw = Path.Combine(dir, "dropouts.f32");
                string o;
                Engine.Run(Ff, "-hide_banner -loglevel error -y -i \"" + outFile + "\" -map 0:a:0 -ac 2 -ar 48000 -f f32le \"" + raw + "\"", 60000, out o);
                byte[] rb = File.Exists(raw) ? File.ReadAllBytes(raw) : new byte[0];
                ch = 2;
                f = new float[rb.Length / 4];
                Buffer.BlockCopy(rb, 0, f, 0, f.Length * 4);
                try { File.Delete(raw); } catch { }
            }
            else
            {
                byte[] bytes = data.ToArray();
                f = new float[bytes.Length / 4 / ch * ch];
                Buffer.BlockCopy(bytes, 0, f, 0, f.Length * 4);
            }
            int frames = f.Length / ch;
            const float quiet = 1e-5f;   // the tone is about 0.03; decoded AAC silence is (almost) exactly zero
            int first = -1, last = -1;
            int lo = Math.Max(0, (int)(toneFrom * 48000)), hi = Math.Min(frames, (int)(toneTo * 48000));
            for (int i = lo; i < hi; i++) if (Math.Abs(f[i * ch]) > quiet || Math.Abs(f[i * ch + 1]) > quiet) { if (first < 0) first = i; last = i; }
            Say("  got " + (frames / 48000.0).ToString("0.00", CultureInfo.InvariantCulture) + " s of sound; judging " + toneFrom.ToString("0.00", CultureInfo.InvariantCulture) + " s to " + toneTo.ToString("0.00", CultureInfo.InvariantCulture) + " s, while the tone plays" + (first < 0 ? ": all silent" : ""));
            if (first < 0) { Check(false, "the tone reaches the desktop source (is it your default output?)"); return; }
            var gaps = new List<string>();
            double lost = 0;
            for (int i = first, run = 0; i <= last + 1; i++)
            {
                bool zero = i <= last && Math.Abs(f[i * ch]) <= quiet && Math.Abs(f[i * ch + 1]) <= quiet;
                if (zero) { run++; continue; }
                if (run >= 96) { gaps.Add(((i - run) / 48.0).ToString("0", CultureInfo.InvariantCulture) + "+" + (run / 48.0).ToString("0", CultureInfo.InvariantCulture)); lost += run / 48.0; }
                run = 0;
            }
            Say("  gaps (start ms + length ms): " + (gaps.Count == 0 ? "none" : string.Join("  ", gaps)));
            Check(gaps.Count == 0, (withVideo ? "while recording video: " : "") + "no dropouts in " + ((last - first) / 48000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s of steady sound (" + gaps.Count + " gaps, " + lost.ToString("0", CultureInfo.InvariantCulture) + " ms silent)");
            Say("  trace: " + tracePath);
        }

        static void Record(Core core, string capture, string voice, string what, bool expectBeep = true)
        {
            var cfg = AppSettings.Load();   // a copy: never saved
            cfg.DesktopAudio = true; cfg.MicAudio = false; cfg.SeparateTracks = false;
            cfg.DesktopMuted = false; cfg.DesktopVolume = 100; cfg.AudioOffsetMs = 0;
            cfg.AudioCapture = capture; cfg.VoiceChat = voice;
            cfg.NotGames = core.S.NotGames; cfg.AlsoGames = core.S.AlsoGames;
            var route = new AudioRouting(cfg, core.Games);
            string outFile = Path.Combine(dir, "pipe-" + capture + "-" + voice + ".mka");
            using (var pipe = new AudioPipe(cfg, route))
            {
                pipe.Start();
                var titles = new List<string>();
                var maps = new List<string>();
                string fc = Engine.AudioGraph(cfg, pipe.Channels, 0, titles, maps);
                var a = new StringBuilder("-hide_banner -loglevel error -y -probesize 32 -analyzeduration 0 -f f32le -sample_rate 48000 -ch_layout ");
                a.Append(AudioPipe.Layout(pipe.Channels)).Append(" -i \"").Append(pipe.FfmpegPath).Append("\" -filter_complex \"").Append(fc).Append("\" ");
                foreach (string m in maps) a.Append("-map \"").Append(m).Append("\" ");
                a.Append("-t 4 -c:a aac -b:a 160k \"").Append(outFile).Append('"');
                string err = "";
                int code = -1;
                var t = new Thread(() => { code = Engine.Run(Ff, a.ToString(), 30000, out err); }) { IsBackground = true };
                t.Start();
                Thread.Sleep(1000);
                Beep(2.0);
                t.Join(20000);
                Check(code == 0 && File.Exists(outFile), what + ": ffmpeg recorded from the pipe" + (code != 0 ? " (" + code + ": " + err.Trim() + ")" : ""));
                if (code != 0) return;
                int n = AudioStreams(outFile);
                Check(n == titles.Count, what + ": " + n + " track(s): " + string.Join(" / ", titles));
                for (int i = 0; i < n; i++)
                {
                    double v = MaxVolume(outFile, i);
                    Say("    track " + (i + 1) + " (" + titles[i] + "): loudest " + (v <= -998 ? "silent" : v.ToString("0.0", CultureInfo.InvariantCulture) + " dB"));
                    if (i == 0 && expectBeep) Check(v > -40, what + ": the beep is in the first track");
                }
            }
        }

        // ------------------------------------------------------------ capture size: the encoder settings on real gameplay
        static void EncoderTest(Core core, string clip)
        {
            if (clip == null) clip = PickClip(core, 15L * 1000 * 1000);
            if (clip == null) { Say("  no clip to re-encode"); return; }
            string cache = core.S.PipelineCache ?? "";
            int eq = cache.IndexOf('=');
            string pid = eq > 0 ? cache.Substring(eq + 1) : "x264:sys:h264";
            if (!pid.StartsWith("nvenc") && !pid.StartsWith("amf") && !pid.StartsWith("qsv")) pid = "x264:sys:h264";
            double srcMbps = new FileInfo(clip).Length * 8 / 1e6 / Math.Max(1, ClipSeconds(clip));
            Say("  source: " + Path.GetFileName(clip) + " at " + srcMbps.ToString("0.0", CultureInfo.InvariantCulture) + " Mbps as recorded  ·  encoder " + pid);
            int oldQ = core.S.Quality;
            string oldRc = core.S.RateControl;
            if (oldRc == "bitrate") Say("  note: your Capture settings use a fixed " + core.S.BitrateMbps + " Mbps, so these quality caps don't apply to you until you switch to Quality");
            core.S.RateControl = "quality";   // in memory only
            string[] names = { "Low", "Medium", "High", "Highest" };
            try
            {
                for (int q = 0; q < 4; q++)
                {
                    core.S.Quality = q;   // in memory only
                    int capMb = core.Engine.QualityCapMbps(core.Engine.Display);
                    string enc = core.Engine.EncoderArgs(pid);
                    string outFile = Path.Combine(dir, "enc-q" + q + ".mp4");
                    string err;
                    var sw = Stopwatch.StartNew();
                    int code = Engine.Run(Ff, "-hide_banner -loglevel error -y -i \"" + clip + "\" -t 12 " + enc + "-an -f mp4 \"" + outFile + "\"", 120000, out err);
                    if (code != 0 || !File.Exists(outFile)) { Check(false, names[q] + ": ffmpeg failed: " + err.Trim()); continue; }
                    double mbps = new FileInfo(outFile).Length * 8 / 1e6 / Math.Max(1, ClipSeconds(outFile));
                    Check(mbps <= capMb * 1.1, names[q] + ": " + mbps.ToString("0.0", CultureInfo.InvariantCulture) + " Mbps (cap " + capMb + ")  ·  about " + (mbps * 60 / 8).ToString("0", CultureInfo.InvariantCulture) + " MB a minute  ·  " + sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s");
                    if (q == oldQ) Engine.Run(Ff, "-hide_banner -loglevel error -y -ss 4 -i \"" + outFile + "\" -frames:v 1 \"" + Path.ChangeExtension(outFile, ".png") + "\"", 15000, out err);
                    else try { File.Delete(outFile); } catch { }
                }
            }
            finally { core.S.Quality = oldQ; core.S.RateControl = oldRc; }
            Say("  your setting: " + names[Math.Max(0, Math.Min(3, oldQ))]);
        }

        // ------------------------------------------------------------ colour sets: a .cube look over a clip
        static double MeanDiff(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return double.NaN;
            long s = 0;
            for (int i = 0; i < a.Length; i++) s += Math.Abs(a[i] - b[i]);
            return s / (double)a.Length;
        }

        static void Colours(Core core)
        {
            string lib = Path.Combine(dir, "colorsets");
            try { if (Directory.Exists(lib)) Directory.Delete(lib, true); } catch { }
            string realLib = ColorSets.Folder;
            ColorSets.Folder = lib;   // never touches your own colour sets
            try
            {
                // a few seconds of a real clip (its colour tags are what matter), or a test pattern
                string src = Path.Combine(dir, "colour-src.mp4"), o;
                string real = PickClip(core, 20L * 1000 * 1000);
                int code = real != null
                    ? Engine.Run(Ff, "-hide_banner -loglevel error -y -ss 1 -i \"" + real + "\" -t 3 -map 0 -c copy \"" + src + "\"", 60000, out o)
                    : Engine.Run(Ff, "-hide_banner -loglevel error -y -f lavfi -i testsrc2=s=1280x720:r=30:d=3 -f lavfi -i sine=f=440:d=3 -c:v libx264 -pix_fmt yuv420p -colorspace bt470bg -color_range tv -c:a aac -shortest \"" + src + "\"", 60000, out o);
                if (code != 0 || !File.Exists(src)) { Check(false, "made a test clip: " + o.Trim()); return; }
                Say("  test clip: " + (real != null ? "3 s of " + Path.GetFileName(real) : "a test pattern"));

                // files that can't be used are turned away with a reason
                string bad = Path.Combine(dir, "broken.cube"), oneD = Path.Combine(dir, "curve.cube");
                File.WriteAllText(bad, "TITLE \"broken\"\nLUT_3D_SIZE 4\n0 0 0\n1 1 1\n");
                File.WriteAllText(oneD, "LUT_1D_SIZE 2\n0 0 0\n1 1 1\n");
                string err;
                Check(ColorSets.Add(bad, out err) == null && err.Contains("colour values"), "a cut-short .cube file is refused: " + err);
                Check(ColorSets.Add(oneD, out err) == null && err.Contains("1D"), "a 1D .cube file is refused: " + err);

                string ident = Path.Combine(dir, "Identity.cube"), warm = Path.Combine(dir, "Warm test.cube");
                Lut.Write(ident, 17, "Identity", (r, g, b) => new[] { r, g, b });
                Lut.Write(warm, 33, "Warm", (r, g, b) => new[] { Math.Min(1, r * 1.12 + 0.04), Math.Min(1, g * 1.02 + 0.01), b * 0.8 });
                var idSet = ColorSets.Add(ident, out err);
                Check(idSet != null, "an identity .cube is added" + (err != null ? ": " + err : ""));
                var warmSet = ColorSets.Add(warm, out err);
                Check(warmSet != null && warmSet.Name == "Warm test", "a .cube with a space in its name is added as '" + (warmSet == null ? err : warmSet.Name) + "'");
                ColorSets.Add(ident, out err);
                Check(ColorSets.List().Count == 2, "adding the same file twice keeps one copy (" + ColorSets.List().Count + " sets)");
                if (idSet == null || warmSet == null) return;

                string codec = Engine.EditCodec(core.Engine.EditPipelineId);
                Say("  encoder for edits: " + codec.Split(' ')[0]);
                const int W = 640, H = 360;
                double at = Math.Min(1.5, ClipSeconds(src) / 2);
                byte[] before = ColorSets.Frame(src, at, W, H);
                Check(before != null, "a preview frame comes out of the clip");

                // the identity look must leave the picture as it was (no colour shift on the way through)
                string outId = Path.Combine(dir, "colour-identity.mp4");
                var sw = Stopwatch.StartNew();
                Check(ColorSets.Render(src, outId, idSet, 1.0, 0, 0, 0, codec, 160, out err), "saved with the identity look (" + sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s)" + (err.Length > 0 ? ": " + err : ""));
                double dId = MeanDiff(before, ColorSets.Frame(outId, at, W, H));
                Check(dId < 2.0, "the identity look keeps the colours (" + dId.ToString("0.00", CultureInfo.InvariantCulture) + " levels off on average)");

                // a real look at 60 %: the preview Sovereign draws must match the saved clip
                string outWarm = Path.Combine(dir, "colour-warm.mp4");
                sw.Restart();
                Check(ColorSets.Render(src, outWarm, warmSet, 0.6, 0, 0, 0, codec, 160, out err), "saved with the warm look at 60 % (" + sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s)" + (err.Length > 0 ? ": " + err : ""));
                byte[] after = ColorSets.Frame(outWarm, at, W, H);
                var lut = ColorSets.Load(warmSet, out err);
                byte[] preview = before == null ? null : (byte[])before.Clone();
                if (preview != null && lut != null) lut.Apply(preview, W * H, 0.6);
                double changed = MeanDiff(before, after), match = MeanDiff(preview, after);
                Check(changed > 4, "the look changes the picture (" + changed.ToString("0.0", CultureInfo.InvariantCulture) + " levels on average)");
                Check(match < 2.5, "the preview matches the saved clip (" + match.ToString("0.00", CultureInfo.InvariantCulture) + " levels off on average)");
                Check(AudioStreams(outWarm) == AudioStreams(src), "every sound track is kept (" + AudioStreams(outWarm) + " of " + AudioStreams(src) + ")");
                double ds = ClipSeconds(src), dw = ClipSeconds(outWarm);
                Check(Math.Abs(ds - dw) < 0.15, "same length as the original (" + dw.ToString("0.00", CultureInfo.InvariantCulture) + " s vs " + ds.ToString("0.00", CultureInfo.InvariantCulture) + " s)");

                // just the trimmed part
                string outPart = Path.Combine(dir, "colour-part.mp4");
                double pa = ds * 0.2, pb = ds * 0.7;
                Check(ColorSets.Render(src, outPart, warmSet, 1.0, 0, pa, pb, codec, 160, out err), "saved just a marked part with colour" + (err.Length > 0 ? ": " + err : ""));
                double dp = ClipSeconds(outPart);
                Check(Math.Abs(dp - (pb - pa)) < 0.15 && AudioStreams(outPart) == AudioStreams(src), "the part is " + (pb - pa).ToString("0.00", CultureInfo.InvariantCulture) + " s long with its sound (" + dp.ToString("0.00", CultureInfo.InvariantCulture) + " s, " + AudioStreams(outPart) + " tracks)");

                string name = ColorSets.CopyName(src, "Warm test", false);
                Check(Path.GetFileName(name) == "colour-src (Warm test).mp4", "a coloured copy is named " + Path.GetFileName(name));
                // motion blur, on a moving test picture at 120 fps with sound
                string mov = Path.Combine(dir, "blur-src.mp4"), outBlur = Path.Combine(dir, "blur-only.mp4"), outBoth = Path.Combine(dir, "blur-warm.mp4");
                Engine.Run(Paths.FFmpeg, "-hide_banner -loglevel error -f lavfi -i testsrc2=s=640x360:r=120:d=3 -f lavfi -i sine=f=440:d=3 -c:v libx264 -preset veryfast -crf 18 -pix_fmt yuv420p -c:a aac -shortest -y \"" + mov + "\"", 120000, out err);
                Check(ColorSets.BlurFrames(240, 100) == 4 && ColorSets.BlurFrames(240, 50) == 2 && ColorSets.BlurFrames(60, 100) == 2, "without the graphics card, as many frames are mixed as the shutter is open for (4 of 240 at full)");
                sw.Restart();
                Check(ColorSets.Render(mov, outBlur, null, 1.0, 100, 0, 0, codec, 160, out err), "saved with motion blur only (" + sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s)" + (err.Length > 0 ? ": " + err : ""));
                double fpsOut = ColorSets.VideoFps(outBlur);
                Check(Math.Abs(fpsOut - 120) < 0.5, "a 120 fps clip with blur stays at 120 fps (" + fpsOut.ToString("0.##", CultureInfo.InvariantCulture) + ")");
                Check(Math.Abs(ClipSeconds(outBlur) - 3) < 0.15 && AudioStreams(outBlur) == 1, "same length, sound kept (" + ClipSeconds(outBlur).ToString("0.00", CultureInfo.InvariantCulture) + " s)");
                byte[] sharp = ColorSets.Frame(mov, 1.5, W, H), smeared = ColorSets.Frame(outBlur, 1.5, W, H);
                double bd = MeanDiff(sharp, smeared);
                Check(bd > 0.5, "the blur changes the moving picture (" + F(bd) + " levels on average)");
                Check(ColorSets.Render(mov, outBoth, warmSet, 0.6, 50, 0, 0, codec, 160, out err) && Math.Abs(ColorSets.VideoFps(outBoth) - 120) < 0.5, "colour and half blur save together" + (err.Length > 0 ? ": " + err : ""));
                double hd = MeanDiff(sharp, ColorSets.Frame(outBoth, 1.5, W, H));
                Say("  colour + half blur changes it by " + F(hd));
                Check(!ColorSets.Render(mov, Path.Combine(dir, "nothing.mp4"), null, 1, 0, 0, 0, codec, 160, out err), "with no colour and no blur there's nothing to save: " + err);
                Check(Path.GetFileName(ColorSets.CopyName(src, null, 40, false)) == "colour-src (motion blur).mp4" && Path.GetFileName(ColorSets.CopyName(src, warmSet, 40, false)) == "colour-src (Warm test blur).mp4", "blurred copies are named '(motion blur)' or '(Warm test blur)'");
                foreach (string f in new[] { mov, outBlur, outBoth }) try { File.Delete(f); } catch { }

                ColorSets.Remove(idSet);
                Check(ColorSets.List().Count == 1 && File.Exists(ident), "removing a set deletes Sovereign's copy only (" + ColorSets.List().Count + " left, your file still there)");
                foreach (string f in new[] { src, outId, outWarm, outPart, bad, oneD, ident, warm }) try { File.Delete(f); } catch { }
            }
            finally { ColorSets.Folder = realLib == Path.Combine(Paths.Roaming, "colorsets") ? null : realLib; }
        }

        static double ClipSeconds(string file)
        {
            string o;
            Engine.Run(Paths.FFprobe, "-v error -show_entries format=duration -of default=nw=1:nk=1 \"" + file + "\"", 15000, out o);
            double d;
            return double.TryParse(o.Trim().Split('\n')[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : 0;
        }

        // ------------------------------------------------------------ Copy for Discord
        static string PickClip(Core core, long minBytes)
        {
            try
            {
                return Library.Scan(core.S.ClipsFolder).Where(c => !c.IsImage && c.Bytes >= minBytes && c.Path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(c => c.Bytes).Select(c => c.Path).FirstOrDefault();
            }
            catch { return null; }
        }

        static void ShareTest(Core core, string clip)
        {
            core.S.ShareLimitMB = 10;   // in memory only
            if (clip == null) clip = PickClip(core, 15L * 1000 * 1000);
            if (clip == null) { Say("  no clip over 15 MB to try (pass one after the folder)"); return; }
            Say("  clip: " + Path.GetFileName(clip) + "  " + Fmt.Size(new FileInfo(clip).Length));
            string cache = core.S.PipelineCache ?? "";
            int eq = cache.IndexOf('=');
            core.Engine.PipelineId = eq > 0 ? cache.Substring(eq + 1) : "";
            Say("  encoder pipeline: " + (core.Engine.PipelineId.Length > 0 ? core.Engine.PipelineId : "not detected yet (the GPU test uses x264)"));
            long limit = Share.LimitBytes(core.S);

            Shot(core, clip, 0, 0, false, "whole clip, x264 two-pass (when you click it)", "share-x264.mp4", limit);
            Shot(core, clip, 0, 0, true, "whole clip, graphics card (after saving, while you play)", "share-gpu.mp4", limit);
            Shot(core, clip, 2, 12, false, "a 10 s part", "share-part.mp4", limit);
        }

        static void Shot(Core core, string clip, double a, double b, bool bg, string what, string keepAs, long limit)
        {
            var sw = Stopwatch.StartNew();
            var r = Share.Make(core, clip, a, b, bg);
            double secs = sw.Elapsed.TotalSeconds;
            if (!r.Ok) { Check(false, what + ": " + r.Error); return; }
            Check(r.Bytes <= limit, what + ": " + Fmt.Size(r.Bytes) + " (" + (r.Bytes * 100.0 / limit).ToString("0.0", CultureInfo.InvariantCulture) + "% of 10 MB), " + r.Detail + ", " + secs.ToString("0.0", CultureInfo.InvariantCulture) + " s");
            if (r.Original) return;
            string keep = Path.Combine(dir, keepAs);
            try { if (File.Exists(keep)) File.Delete(keep); File.Move(r.Path, keep); } catch { keep = r.Path; }
            string o;
            Engine.Run(Paths.FFprobe, "-v error -show_entries stream=codec_name,width,height,r_frame_rate,bit_rate:format=duration -of compact=p=0:nk=0 \"" + keep + "\"", 15000, out o);
            Say("    " + o.Trim().Replace("\r", "").Replace("\n", "\n    "));
            Engine.Run(Ff, "-hide_banner -loglevel error -y -ss 3 -i \"" + keep + "\" -frames:v 1 \"" + Path.ChangeExtension(keep, ".png") + "\"", 15000, out o);
        }

        // ------------------------------------------------------------ favourites and renaming
        static void Files(Core core, string clip)
        {
            string src = clip ?? PickClip(core, 1);
            if (src == null) { Say("  no clip to copy"); return; }
            string root = Path.Combine(dir, "clips"), game = Path.Combine(root, "Test Game");
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(game);

            string p1 = Path.Combine(game, "Test Game 2026-12-07 10-00-00.mp4"), p2 = Path.Combine(game, "Test Game 2026-12-07 10-05-00.mp4");
            File.Copy(src, p1); File.Copy(src, p2);
            File.SetLastWriteTime(p1, DateTime.Now.AddMinutes(-10));
            File.SetLastWriteTime(p2, DateTime.Now);   // a copy keeps the original date
            try
            {
                Favorites.Set(p1, true);
                Check(Library.Scan(root + "\\").Single(c => c.Path.EndsWith("10-00-00.mp4")).Favorite, "a starred clip shows as a favourite (even with a slash after the folder)");
                string err;
                string p3 = core.RenameClip(p1, "Best clip: ever?", out err);
                Check(p3 != null && File.Exists(p3) && Path.GetFileName(p3) == "Best clip  ever.mp4", "rename cleans the name: " + (p3 == null ? err : Path.GetFileName(p3)));
                Check(p3 != null && Favorites.Has(p3) && !Favorites.Has(p1), "the star follows the renamed clip");
                string p4 = core.RenameClip(p3, "best CLIP  ever", out err);
                Check(p4 != null && Path.GetFileName(p4) == "best CLIP  ever.mp4" && Directory.GetFiles(game).Any(f => Path.GetFileName(f) == "best CLIP  ever.mp4"), "rename to a different case: " + (p4 == null ? err : Path.GetFileName(p4)));
                string p5 = core.RenameClip(p2, "best CLIP  ever", out err);
                Check(p5 == null && err.Length > 0, "rename to a name that's taken is refused: " + err);
                var scan = Library.Scan(root);
                var all = scan.OrderBy(c => c.Modified).ToList();
                Check(all.Count == 2 && all[0].Favorite && !all[1].Favorite, "the storage limit would skip the starred (older) clip and delete the other first");
                Favorites.Set(p4 ?? p3 ?? p1, false);
                Check(!Favorites.Has(p4 ?? p3 ?? p1), "un-starring works");
            }
            finally
            {
                Favorites.Set(p1, false);
                try { Directory.Delete(root, true); } catch { }

            }
        }

        // ------------------------------------------------------------ profile pictures
        static void ProfilePictures()
        {
            string folder = Path.Combine(dir, "profile");
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.CreateDirectory(folder);
            string wide = Path.Combine(dir, "pic-wide.png"), tall = Path.Combine(dir, "pic-tall.jpg"), turned = Path.Combine(dir, "pic-phone.jpg"), junk = Path.Combine(dir, "pic-junk.png");
            TestPicture(wide, 300, 200, 1);
            TestPicture(tall, 120, 400, 1);
            TestPicture(turned, 300, 200, 6);
            File.WriteAllText(junk, "not a picture");

            string a = LoaderWindow.StoreAvatar(wide, folder);
            Check(a != null && File.Exists(a) && Path.GetFileName(a).StartsWith("avatar") && a.EndsWith(".png"), "a chosen picture is copied next to the settings");
            Thread.Sleep(5);
            string b = LoaderWindow.StoreAvatar(tall, folder);
            Check(b != null && File.Exists(b) && Directory.GetFiles(folder, "avatar*").Length == 1, "choosing another replaces the old copy");
            string c = LoaderWindow.StoreAvatar(junk, folder);
            Check(c == null && File.Exists(b) && Directory.GetFiles(folder, "avatar*").Length == 1, "a file that isn't a picture is refused, and the current one stays");

            var w = UI.LoadCover(wide, 68) as BitmapSource;
            Check(w != null && w.PixelHeight == 68 && w.PixelWidth >= 100, "a wide picture is loaded big enough to fill the circle: " + (w == null ? "null" : w.PixelWidth + "x" + w.PixelHeight));
            var t = UI.LoadCover(tall, 68) as BitmapSource;
            Check(t != null && t.PixelWidth == 68 && t.PixelHeight >= 220, "a tall picture too: " + (t == null ? "null" : t.PixelWidth + "x" + t.PixelHeight));
            var r = UI.LoadCover(turned, 68) as BitmapSource;
            Check(r != null && r.PixelHeight > r.PixelWidth && Math.Min(r.PixelWidth, r.PixelHeight) >= 68, "a phone photo saved sideways is turned upright: " + (r == null ? "null" : r.PixelWidth + "x" + r.PixelHeight));

            var pic = LoaderWindow.Avatar("Test User", "#5AB4FF", b, 34);
            Check(pic.Background is ImageBrush && pic.Child == null, "the bubble shows the picture");
            var none = LoaderWindow.Avatar("Test User", "#5AB4FF", Path.Combine(folder, "gone.png"), 34);
            var initials = none.Child as System.Windows.Controls.TextBlock;
            Check(initials != null && initials.Text == "TU", "without a picture (or if it was deleted) it shows the initials: " + (initials == null ? "none" : initials.Text));
            try { Directory.Delete(folder, true); } catch { }
        }

        // ------------------------------------------------------------ colour picker
        static void ColorPicker()
        {
            bool roundTrip = true;
            foreach (string hx in new[] { "#5AB4FF", "#8B7CFF", "#000000", "#FFFFFF", "#808080", "#FF0000", "#12345A", "#F2C14E" })
            {
                double h, s, v;
                ColorPick.ToHsv(ColorPick.Parse(hx, Colors.Transparent), out h, out s, out v);
                string back = ColorPick.ToHex(ColorPick.FromHsv(h, s, v));
                if (back != hx) { roundTrip = false; Say("  " + hx + " came back as " + back); }
            }
            Check(roundTrip, "colours survive the trip to hue/saturation/brightness and back");
            Color c;
            Check(ColorPick.TryParse("#5ab4ff", out c) && ColorPick.TryParse("5AB4FF", out c) && !ColorPick.TryParse("#5AB4F", out c) && !ColorPick.TryParse("zzzzzz", out c), "hex codes are read with or without # and in any case; half-typed ones are ignored");

            var panel = new ColorPanel("#5AB4FF");
            string last = null;
            panel.Picked += x => last = x;
            Check(panel.Hex == "#5AB4FF", "the picker opens on the current colour: " + panel.Hex);
            panel.PickAt(true, new Point(0, 7));
            panel.PickAt(false, new Point(232, 0));
            Check(panel.Hex == "#FF0000" && last == "#FF0000", "top right of the square is the pure hue, and the change is reported: " + panel.Hex);
            panel.PickAt(false, new Point(0, 0));
            string white = panel.Hex;
            panel.PickAt(false, new Point(120, 150));
            string black = panel.Hex;
            panel.PickAt(false, new Point(-50, 400));
            Check(white == "#FFFFFF" && black == "#000000" && panel.Hex == "#000000", "top left is white, the bottom is black, and dragging past the edge stops there");
            panel.PickAt(true, new Point(232 / 3.0, 7));
            panel.PickAt(false, new Point(232, 0));
            Check(panel.Hex == "#00FF00", "a third of the way along the bar is green: " + panel.Hex);

            var box = Find<System.Windows.Controls.TextBox>(panel);
            box.Text = "#34D399";
            Check(panel.Hex == "#34D399" && last == "#34D399", "typing a hex code picks it: " + panel.Hex);
            box.Text = "#34D3";
            Check(panel.Hex == "#34D399", "a half-typed code changes nothing yet");
            box.Text = "#808080";
            double hh, ss, vv;
            ColorPick.ToHsv(ColorPick.Parse("#34D399", Colors.Transparent), out hh, out ss, out vv);
            box.Text = "#FFFFFF";
            panel.PickAt(false, new Point(232, 0));
            Check(Math.Abs(ColorPick.Luminance(panel.Current) - ColorPick.Luminance(ColorPick.FromHsv(hh, 1, 1))) < 0.01, "after a grey, the bar still remembers the hue: " + panel.Hex);

            // in a window: Esc puts the colour back, a click elsewhere keeps the new one
            var w = new Window { Width = 400, Height = 300, Left = -30000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false };
            var anchor = new System.Windows.Controls.Border { Width = 100, Height = 30 };
            w.Content = anchor;
            w.Show();
            var seen = new List<string>();
            string done = null;
            var popup = ColorPick.Open(anchor, "#5AB4FF", x => seen.Add(x), x => done = x, null);
            var p1 = (ColorPanel)popup.Child;
            p1.PickAt(false, new Point(0, 0));
            p1.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(p1), 0, System.Windows.Input.Key.Escape) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
            Check(!popup.IsOpen && done == null && seen.Count >= 2 && seen[seen.Count - 1] == "#5AB4FF", "Esc closes it and puts the colour back: " + string.Join(" ", seen));
            seen.Clear();
            popup = ColorPick.Open(anchor, "#5AB4FF", x => seen.Add(x), x => done = x, null);
            ((ColorPanel)popup.Child).PickAt(false, new Point(0, 0));
            w.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseDownEvent });
            bool closedNow = !popup.IsOpen;
            Pump();   // the popup reports Closed a moment later
            Check(closedNow && done == "#FFFFFF", "a click elsewhere in the window closes it and keeps the colour: " + (closedNow ? "closed" : "still open") + ", " + (done ?? "nothing saved"));
            w.Close();

            // text stays readable on any accent or profile colour
            Core.SetAccentBrushes(ColorPick.Parse("#FFF35C", Colors.Transparent));
            bool lightOk = ((SolidColorBrush)Application.Current.Resources["AccentInkBrush"]).Color.R < 0x40 && ((SolidColorBrush)Application.Current.Resources["AccentChipTextBrush"]).Color.R < 0x40;
            Core.SetAccentBrushes(ColorPick.Parse("#1B1F5E", Colors.Transparent));
            bool darkOk = ((SolidColorBrush)Application.Current.Resources["AccentInkBrush"]).Color == Colors.White && ((SolidColorBrush)Application.Current.Resources["AccentChipTextBrush"]).Color == Colors.White;
            Core.SetAccentBrushes(ColorPick.Parse("#5AB4FF", Colors.Transparent));
            bool blueOk = ((SolidColorBrush)Application.Current.Resources["AccentInkBrush"]).Color.R < 0x40 && ((SolidColorBrush)Application.Current.Resources["AccentChipTextBrush"]).Color == Colors.White;
            Check(lightOk && darkOk && blueOk, "button text turns dark on light accents and white on dark ones (the default blue looks as before)");
            var lightAv = LoaderWindow.Avatar("Test User", "#FFF4B0", null, 34).Child as System.Windows.Controls.TextBlock;
            var blueAv = LoaderWindow.Avatar("Test User", "#5AB4FF", null, 34).Child as System.Windows.Controls.TextBlock;
            Check(lightAv != null && ((SolidColorBrush)lightAv.Foreground).Color.R < 0x40 && blueAv != null && ((SolidColorBrush)blueAv.Foreground).Color == Colors.White, "initials turn dark on a light profile colour");

            // one colour: the profile colour and the accent are merged once, keeping whichever was changed
            Func<string, string, bool, string> merge = (profile, accent, merged) =>
            {
                var t = new AppSettings { ProfileColor = profile, Accent = accent, ColorsMerged = merged };
                t.MergeColors();
                return t.Accent + (t.ProfileColor == t.Accent && t.ColorsMerged ? "" : " (not in step)");
            };
            string m1 = merge("#C28700", "#5AB4FF", false), m2 = merge("#5AB4FF", "#34D399", false), m3 = merge("#C28700", "#34D399", false),
                m4 = merge("#5AB4FF", "#5AB4FF", false), m5 = merge("#C28700", "#5AB4FF", true), m6 = merge("#c28700", "nonsense", false), m7 = merge("#000000", "#5AB4FF", false);
            Check(m1 == "#C28700" && m2 == "#34D399" && m3 == "#34D399" && m4 == "#5AB4FF" && m5 == "#5AB4FF" && m6 == "#C28700" && m7 == "#5AB4FF",
                "merging the colours keeps the one you changed (the accent if both, or if the other is too dark to see): " + string.Join(" ", new[] { m1, m2, m3, m4, m5, m6, m7 }));
            var ringed = LoaderWindow.Avatar("Test User", "#C28700", null, 40, true) as System.Windows.Controls.Grid;
            var ring = ringed == null ? null : ringed.Children.OfType<System.Windows.Shapes.Ellipse>().FirstOrDefault();
            var innerBubble = ringed == null ? null : ringed.Children.OfType<System.Windows.Controls.Border>().FirstOrDefault();
            Check(ring != null && ((SolidColorBrush)ring.Stroke).Color == ColorPick.Parse("#C28700", Colors.Transparent) && innerBubble != null && innerBubble.Width == 32 && ringed.Width == 40,
                "your picture gets a ring in your colour, inside the same space: " + (innerBubble == null ? "no bubble" : innerBubble.Width + " in " + ringed.Width));
        }

        // ------------------------------------------------------------ the crosshair
        static void CrosshairTest()
        {
            // codes: every preset comes back the same, junk is turned away, wild numbers are kept in range
            bool same = CrosshairLook.Presets.All(p => CrosshairLook.Parse(p.Item2.ToCode()).ToCode() == p.Item2.ToCode());
            Check(same, "every preset's code reads back as the same crosshair");
            Check(CrosshairLook.Parse("") == null && CrosshairLook.Parse("hello") == null && CrosshairLook.Parse("CSGO-abcde") == null, "text that isn't a crosshair code is turned away");
            var wild = CrosshairLook.Parse("  LX1;s=SPIRAL;l=999;t=-4;g=80;c=zzz;a=3;ow=9 \r\n");
            Check(wild != null && wild.Shape == "cross" && wild.Length == 40 && wild.Thickness == 1 && wild.Gap == 30 && wild.Opacity == 10 && wild.OutlineWidth == 3 && wild.Color == "#00FF00",
                "out-of-range numbers are kept in range (" + (wild == null ? "null" : wild.ToCode()) + ")");
            var saved = CrosshairLook.ParseSaved("Mine=" + CrosshairLook.Presets[4].Item2.ToCode() + "|bad=nope|Two=" + CrosshairLook.Presets[0].Item2.ToCode());
            Check(saved.Count == 2 && saved[0].Item1 == "Mine" && saved[0].Item2.Shape == "dot", "saved crosshairs read back, skipping a broken one");
            Check(CrosshairLook.ParseSaved(CrosshairLook.FormatSaved(saved)).Count == 2, "and are written back the same way");

            // pixels: the classic cross (6 long, 2 thick, gap 3, 1 px black outline)
            var l = CrosshairLook.Default;
            var pic = CrosshairView.Picture(l);
            int box = l.BoxPx, c = box / 2;
            var px = new byte[box * box * 4];
            pic.CopyPixels(px, box * 4, 0);
            Func<int, int, string> at = (x, y) => { int o = (y * box + x) * 4; return px[o + 3] == 0 ? "clear" : string.Format("{0:X2}{1:X2}{2:X2}/{3}", px[o + 2], px[o + 1], px[o], px[o + 3]); };
            Check(pic.PixelWidth == box && box % 2 == 0 && box >= 2 * l.Extent, "its picture is " + box + " px square, room for all of it");
            Check(at(c + 7, c) == "00FF88/255" && at(c + 7, c + 1) == "00FF88/255", "the right line is the colour, 2 px thick (" + at(c + 7, c) + ")");
            Check(at(c + 7, c - 1) == "000000/255" && at(c + 7, c + 2) == "000000/255", "with a 1 px outline above and below");
            Check(at(c + 7, c - 2) == "clear" && at(c + 7, c + 3) == "clear", "and nothing past the outline");
            Check(at(c, c) == "clear" && at(c + 3, c) == "clear", "the gap in the middle is clear (" + at(c + 3, c) + ")");
            Check(at(c, c + 7) == "00FF88/255" && at(c, c - 6) == "00FF88/255" && at(c - 6, c) == "00FF88/255", "the lines below, above and to the left are there too");
            Check(at(c + 4, c) == "000000/255" && at(c + 5, c) == "00FF88/255" && at(c + 10, c) == "00FF88/255" && at(c + 11, c) == "000000/255", "each line is exactly 6 px long, after a 3 px gap");

            var t = l.Clone(); t.Shape = "t";
            px = new byte[t.BoxPx * t.BoxPx * 4]; box = t.BoxPx; c = box / 2;
            CrosshairView.Picture(t).CopyPixels(px, box * 4, 0);
            Check(at(c, c - 6) == "clear" && at(c, c + 7) == "00FF88/255", "a T has no line on top");

            var solid = l.Clone(); solid.Gap = 0; solid.Outline = false;
            box = solid.BoxPx; c = box / 2; px = new byte[box * box * 4];
            CrosshairView.Picture(solid).CopyPixels(px, box * 4, 0);
            Check(at(c, c) == "00FF88/255" && at(c + 1, c + 1) == "00FF88/255", "with no gap the middle is filled in");

            var dot = new CrosshairLook { Shape = "dot", Dot = 4, Color = "#FF0000", Outline = false, Opacity = 50 };
            box = dot.BoxPx; c = box / 2; px = new byte[box * box * 4];
            CrosshairView.Picture(dot).CopyPixels(px, box * 4, 0);
            int lit = 0;
            for (int i = 3; i < px.Length; i += 4) if (px[i] != 0) lit++;
            string mid = at(c, c);
            Check(lit == 16 && (mid.EndsWith("/128") || mid.EndsWith("/127")), "a 4 px dot at half opacity is 16 half-see-through pixels (" + lit + ", " + mid + ")");

            var ring = new CrosshairLook { Shape = "circle", Radius = 10, Thickness = 2, Outline = false, Color = "#FFFFFF" };
            box = ring.BoxPx; c = box / 2; px = new byte[box * box * 4];
            CrosshairView.Picture(ring).CopyPixels(px, box * 4, 0);
            Func<int, int, int> alpha = (x, y) => px[(y * box + x) * 4 + 3];
            Check(at(c, c) == "clear" && at(c + 5, c) == "clear" && alpha(c + 10, c) > 200 && alpha(c - 9, c) > 200 && alpha(c + 1, c - 9) > 200 && at(c + 14, c) == "clear",
                "a circle is a ring around a clear middle (" + at(c + 10, c) + " on the ring, " + at(c + 5, c) + " inside)");
        }

        /// <summary>The crosshair really on your screen for a moment (only when asked for: only:crosshair-live).</summary>
        static void CrosshairLive(Core core)
        {
            var S = core.S;
            bool keepOn = S.CrosshairOn, keepClips = S.CrosshairInClips;
            int keepX = S.CrosshairOffsetX, keepY = S.CrosshairOffsetY;
            Crosshairs xh = null;
            try
            {
                Ui(() =>
                {
                    OverlayScreen.Update(S.Display);
                    xh = new Crosshairs(core);
                    S.CrosshairOn = true; S.CrosshairInClips = false; S.CrosshairOffsetX = 12; S.CrosshairOffsetY = -7;
                    xh.Apply();
                });
                Thread.Sleep(400);
                var d = Displays.Resolve(S.Display);
                Ui(() =>
                {
                    var w = xh.Window;
                    Check(w != null && w.IsVisible, "it's on the screen");
                    if (w == null) return;
                    var r = w.PlacePx;
                    Check(r.X + r.Width / 2 == d.X + d.Width / 2 + 12 && r.Y + r.Height / 2 == d.Y + d.Height / 2 - 7, "its middle pixel is the middle of the screen, nudged 12 right and 7 up (" + (r.X + r.Width / 2) + ", " + (r.Y + r.Height / 2) + ")");
                    Native.RECT wr;
                    Native.GetWindowRect(w.Handle, out wr);
                    Check(wr.Left == r.X && wr.Top == r.Y && wr.Right - wr.Left == r.Width, "the window sits on those exact pixels (" + wr.Left + ", " + wr.Top + ", " + (wr.Right - wr.Left) + " wide)");
                    long ex = Native.GetWindowLongPtr(w.Handle, Native.GWL_EXSTYLE).ToInt64();
                    Check((ex & Native.WS_EX_TRANSPARENT) != 0 && (ex & 0x08000000) != 0, "clicks go through it and it never takes focus");
                    uint aff;
                    Check(GetWindowDisplayAffinity(w.Handle, out aff) && aff == 0x11, "it's kept out of clips and screenshots");
                    S.CrosshairInClips = true;
                    xh.Apply();
                    Check(GetWindowDisplayAffinity(w.Handle, out aff) && aff == 0, "with In your clips on, captures see it");
                    xh.Toggle();
                    Check(xh.Window == null && !S.CrosshairOn, "its hotkey turns it off");
                });
            }
            finally
            {
                Ui(() =>
                {
                    S.CrosshairOn = false;
                    if (xh != null) xh.Apply();
                    S.CrosshairOn = keepOn; S.CrosshairInClips = keepClips; S.CrosshairOffsetX = keepX; S.CrosshairOffsetY = keepY;
                });
            }
        }

        // ------------------------------------------------------------ what kind each file is
        // ------------------------------------------------------------ easing off
        /// <summary>Feeds Pace one report a second at a given speed; returns the second it called it overloaded, or -1.</summary>
        static int PaceRun(Pace p, ref DateTime t, ref double frames, int fps, double speed, int seconds)
        {
            for (int i = 1; i <= seconds; i++)
            {
                t = t.AddSeconds(1); frames += fps * speed;
                if (p.Add(t, (long)frames, fps)) return i;
            }
            return -1;
        }

        static void EaseTest(Core core)
        {
            var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            double fr = 60;
            var p = new Pace();
            Check(PaceRun(p, ref t, ref fr, 120, 1.0, 600) < 0 && p.Behind < 0.1, "at full speed for 10 minutes: never overloaded");
            p = new Pace(); fr = 60;
            PaceRun(p, ref t, ref fr, 120, 1.0, 60);
            int a = PaceRun(p, ref t, ref fr, 120, 0.5, 4), b = PaceRun(p, ref t, ref fr, 120, 1.5, 6), c = PaceRun(p, ref t, ref fr, 120, 1.0, 60);
            Check(a < 0 && b < 0 && c < 0, "a 4-second dip that catches up again: left alone");
            foreach (double speed in new[] { 0.7, 0.45 })
            {
                p = new Pace(); fr = 60;
                int s = PaceRun(p, ref t, ref fr, 120, speed, 60);
                Check(s > 0 && p.Behind < AudioSource.HoldSeconds, "at " + speed.ToString("0%", CultureInfo.InvariantCulture) + " speed: noticed after " + s + " s, " + p.Behind.ToString("0.0", CultureInfo.InvariantCulture) + " s behind (the sound is kept for " + AudioSource.HoldSeconds + " s)");
            }
            p = new Pace(); fr = 60;
            PaceRun(p, ref t, ref fr, 120, 1.0, 30);
            t = t.AddSeconds(45);   // the PC slept
            Check(PaceRun(p, ref t, ref fr, 120, 1.0, 30) < 0, "the PC sleeping for 45 s isn't an overload");

            var cfg = AppSettings.Load();   // a copy: never saved
            string before = File.Exists(Paths.SettingsFile) ? File.ReadAllText(Paths.SettingsFile) : "";
            Func<int, int, string> steps = (fps, speed) =>
            {
                cfg.Fps = fps; cfg.Speed = speed;
                var l = new List<string>();
                for (int e = Engine.NextEase(cfg, 0); e != 0; e = Engine.NextEase(cfg, e)) l.Add(e + ":" + Engine.EaseFps(cfg, e) + "/" + Engine.EaseSpeed(cfg, e));
                return string.Join(" ", l);
            };
            string s1 = steps(120, 2), s2 = steps(60, 0), s3 = steps(30, 0);
            Check(s1 == "1:120/0 2:60/0 3:30/0", "120 FPS, best quality steps down as: " + s1);
            Check(s2 == "3:30/0" && s3 == "3:30/0", "settings that are light already skip steps that change nothing: " + s2 + " and " + s3);

            cfg.Fps = 120; cfg.Speed = 2;
            var eng = new Engine(cfg, core.Games);
            eng.TestSetup(100, 0); eng.TestSetup(110, 2);
            var segs = new List<Seg>();
            for (int i = 104; i < 116; i++) segs.Add(new Seg { Index = i });
            var parts = eng.Chunks(segs, int.MaxValue);
            Check(parts.Count == 2 && parts[0].Count == 6 && parts[1].Count == 6 && parts[1][0].Index == 110, "a clip across the moment it eased off is saved as two files, split there");
            eng.TestSetup(130, 2);
            segs.Add(new Seg { Index = 131 });
            Check(eng.Chunks(segs, int.MaxValue).Count == 2, "restarting without easing off doesn't split it");

            // the sound: 15 s that nobody read yet must all still be there
            var src = new AudioSource(true, "", () => 1f, () => false);
            src.Begin(Stopwatch.GetTimestamp());
            const int rate = 48000;
            var block = new float[rate / 100 * 2];
            for (int i = 0; i < block.Length; i++) block[i] = 0.25f;
            for (int i = 0; i < 1500; i++) src.Append(block, rate / 100, i / 100.0);
            var got = new float[rate * 2];
            int lost = 0, quiet = 0;
            for (int s = 0; s < 14; s++) { lost += src.ReadAt((long)s * rate, rate, got); foreach (float x in got) if (x == 0) quiet++; }
            Check(lost == 0 && quiet == 0, "sound read 15 s late is all still there (" + lost + " frames lost, " + quiet + " silent samples)");
            Check((File.Exists(Paths.SettingsFile) ? File.ReadAllText(Paths.SettingsFile) : "") == before, "your saved settings weren't touched");
        }

        /// <summary>A real capture into its own folder. "ease-live" uses the encoder as it is; if it keeps up, half speed is pretended.</summary>
        static void EaseLive(Core core)
        {
            var cfg = AppSettings.Load();   // a copy: never saved
            string buf = Path.Combine(dir, "ease-buffer");
            Directory.CreateDirectory(buf);
            cfg.BufferFolder = buf; cfg.ClipsFolder = dir; cfg.ReplaySeconds = 15; cfg.OrganizeByGame = false;
            var eng = new Engine(cfg, core.Games);
            var told = new List<string>();
            var sw = Stopwatch.StartNew();
            eng.Eased += (l, what) => { lock (told) told.Add(sw.Elapsed.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s: level " + l + ", " + what); };
            string problems = "";
            eng.Problem += m => problems += m + "  ";
            try
            {
                eng.Start();
                bool pretended = false;
                double worst = 0;
                int steady = 0;
                while (sw.Elapsed.TotalSeconds < 80 && steady < 6)
                {
                    Thread.Sleep(1000);
                    worst = Math.Max(worst, eng.BehindSeconds);
                    if ((int)sw.Elapsed.TotalSeconds % 5 == 0) Say("  " + (int)sw.Elapsed.TotalSeconds + " s: level " + eng.EaseLevel + ", " + eng.Fps.ToString("0", CultureInfo.InvariantCulture) + " of " + eng.TargetFps + " FPS, " + eng.BehindSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s behind");
                    if (!pretended && eng.EaseLevel == 0 && sw.Elapsed.TotalSeconds > 25 && eng.BehindSeconds < 1) { pretended = true; eng.TestSlow = 0.5; Say("  it keeps up by itself: pretending half speed from here"); }
                    if (pretended && eng.EaseLevel > 0) eng.TestSlow = 1;
                    steady = eng.EaseLevel > 0 && eng.Fps > eng.TargetFps * 0.95 && eng.BehindSeconds < 0.5 ? steady + 1 : 0;
                }
                lock (told) foreach (string s in told) Say("  eased off at " + s);
                Check(told.Count > 0, "it eased off by itself" + (problems.Length > 0 ? " (" + problems.Trim() + ")" : ""));
                Check(worst < AudioSource.HoldSeconds, "never further behind than the sound is kept: " + worst.ToString("0.0", CultureInfo.InvariantCulture) + " of " + AudioSource.HoldSeconds + " s");
                Check(eng.BehindSeconds < Pace.Limit, "and at the end it keeps up (" + eng.BehindSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s behind)");
                // a soft steady tone, so any hole in the sound shows
                Say("  playing a soft tone for 14 s at level " + eng.EaseLevel);
                var player = new System.Media.SoundPlayer(new MemoryStream(Tone(14, 440, Amp)));
                player.Load(); player.Play();
                Thread.Sleep(13000);
                var r = eng.SaveReplay(DateTime.UtcNow);
                player.Dispose();
                Check(r.Ok, "a clip saves: " + (r.Ok ? r.Seconds.ToString("0.0", CultureInfo.InvariantCulture) + " s in " + r.Parts + " file(s)" : r.Error));
                if (r.Ok)
                {
                    foreach (string f in r.Files ?? new List<string> { r.Path })
                    {
                        string o, raw = Path.Combine(dir, "ease.f32");
                        Engine.Run(Ff, "-hide_banner -loglevel error -y -i \"" + f + "\" -map 0:a:0 -ac 1 -ar 48000 -f f32le \"" + raw + "\"", 60000, out o);
                        byte[] rb = File.Exists(raw) ? File.ReadAllBytes(raw) : new byte[0];
                        var x = new float[rb.Length / 4];
                        Buffer.BlockCopy(rb, 0, x, 0, x.Length * 4);
                        // the longest stretch with no hole of 2 ms or more
                        int best = 0, from = 0, zero = 0;
                        for (int i = 0; i < x.Length; i++)
                        {
                            if (Math.Abs(x[i]) <= 1e-5f) { if (++zero >= 96) from = i + 1; } else zero = 0;
                            if (zero == 0) best = Math.Max(best, i - from + 1);
                        }
                        Check(best > 48000 * 10, Path.GetFileName(f) + ": " + (best / 48000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s of unbroken sound in " + (x.Length / 48000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s, with the encoder still full");
                        try { File.Delete(raw); File.Delete(f); } catch { }
                    }
                }
            }
            finally
            {
                eng.Stop();
                Thread.Sleep(500);
                try { Directory.Delete(buf, true); } catch { }
            }
        }

        static void KindsTest(Core core)
        {
            string keep = Recordings.FileName;
            string dir = Path.Combine(Path.GetTempPath(), "sovereign-kinds-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                Recordings.FileName = Path.Combine(dir, "recordings.txt");
                string a = Path.Combine(dir, "Game 1.mp4"), b = Path.Combine(dir, "Game 2.mp4"), shot = Path.Combine(dir, "Game 3.png");
                File.WriteAllText(a, "x"); File.WriteAllText(b, "x"); File.WriteAllText(shot, "x");
                Recordings.Set(a, true);
                var ia = new ClipItem { Path = a }; var ib = new ClipItem { Path = b }; var ish = new ClipItem { Path = shot, IsImage = true };
                Check(ia.Kind == "recording" && ib.Kind == "clip" && ish.Kind == "screenshot", "a marked file is a recording, the rest are clips, pictures are screenshots");
                Recordings.FileName = Path.Combine(dir, "recordings.txt");   // read again from the file
                Check(Recordings.Has(a) && File.ReadAllText(Path.Combine(dir, "recordings.txt")).Contains("Game 1.mp4"), "the mark is kept in a file");
                string err;
                string moved = core.RenameClip(a, "Renamed", out err);
                Check(moved != null && Recordings.Has(moved) && !Recordings.Has(a), "renamed, it's still a recording (" + (moved == null ? err : Path.GetFileName(moved)) + ")");
                Recordings.Set(moved ?? a, false);
                Check(!Recordings.Has(moved ?? a), "and the mark comes off");
            }
            finally { Recordings.FileName = keep; try { Directory.Delete(dir, true); } catch { } }
        }

        // ------------------------------------------------------------ search, and light or dark
        static void SearchTest(Core core)
        {
            var S = core.S;
            string keepTheme = S.Theme;
            // the app makes these at start; the self-test does not, and two pages use them
            bool made = false;
            Ui(() =>
            {
                if (core.Overlays != null) return;
                made = true;
                core.Overlays = new Overlays(core) { Live = false };
                core.Crosshair = new Crosshairs(core) { Live = false };
                core.Music = new MusicMonitor(core);
            });
            MainWindow w = null;
            try
            {
                Ui(() =>
                {
                    w = new MainWindow(core) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
                    w.Show();
                });
                List<SearchHit> index = null;
                long ms = 0;
                Ui(() => { var sw = Stopwatch.StartNew(); index = w.SearchIndex(); ms = sw.ElapsedMilliseconds; });
                var pages = index.Select(h => h.Page).Distinct().ToList();
                Check(index.Count > 80 && pages.Count >= 13, "search knows " + index.Count + " settings and pages, on " + pages.Count + " pages (read in " + ms + " ms)");
                Func<string, string> top = q => { var r = MainWindow.Find(index, q, 8); return r.Count == 0 ? "(nothing)" : r[0].Title + " @" + r[0].Page; };
                string[][] cases =
                {
                    new[] { "lyrics", "Lyrics @overlays" }, new[] { "find lyrics", "Find lyrics @music" }, new[] { "gif", "Make a GIF @utilities" },
                    new[] { "start with windows", "Start with Windows @general" },
                    new[] { "discord", "" }, new[] { "crosshair", "@crosshair" }, new[] { "light", "Look @" }, new[] { "import", "Import Config @configs" },
                    new[] { "microphone", "@audio" }, new[] { "hand cam", "Hand cam @overlays" }, new[] { "speakers", "@audio" }, new[] { "black or frozen", "Screen capture @capture" }, new[] { "theme", "Look @general" }, new[] { "png", "Take screenshot @hotkeys" }
                };
                var got = new List<string>();
                bool ok = true;
                foreach (var c in cases)
                {
                    string t = top(c[0]);
                    got.Add(c[0] + " → " + t);
                    if (t == "(nothing)" || !t.Contains(c[1])) ok = false;
                }
                Check(ok, "it finds the right thing first: " + string.Join("; ", got));
                Check(!index.Any(h => MainWindow.IsTweak(h.Page)) && MainWindow.Find(index, "stop all macros", 1).Count == 0 && MainWindow.Find(index, "mic set", 8).All(h => h.Title != "Mic set"), "macros and mic sets aren't in it: they have their own app");
                Check(MainWindow.Find(index, "zzqx", 8).Count == 0 && MainWindow.Find(index, "  ", 8).Count == 0, "nothing for nonsense or nothing typed");
                bool went = false;
                Ui(() =>
                {
                    w.Navigate("home");
                    var hit = MainWindow.Find(index, "find lyrics", 1)[0];
                    w.GoTo(hit);
                    went = w.Current == "music";
                });
                Thread.Sleep(300);
                Check(went, "picking one opens its page (" + w.Current + ")");

                // light and dark
                string darkText = null, lightText = null, backText = null, lightCurrent = null;
                bool lightFlag = false, behind = false;
                Ui(() =>
                {
                    darkText = ((SolidColorBrush)Application.Current.FindResource("TextBrush")).Color.ToString();
                    w.Navigate("configs");
                    w.SetTheme("light");
                    lightFlag = Themes.Light;
                    lightText = ((SolidColorBrush)Application.Current.FindResource("TextBrush")).Color.ToString();
                    lightCurrent = w.Current;
                    behind = ((SolidColorBrush)w.Background).Color == ((SolidColorBrush)Application.Current.FindResource("BgBrush")).Color && ((SolidColorBrush)w.Background).Color.R > 200;
                    foreach (var p in new[] { "home", "clips", "clipping", "clipset", "overlays", "crosshair", "music", "utilities", "configs", "capture", "audio", "hotkeys", "general", "games", "about" }) w.Navigate(p);
                    w.SetTheme("dark");
                    backText = ((SolidColorBrush)Application.Current.FindResource("TextBrush")).Color.ToString();
                });
                Check(lightFlag && lightText == "#FF141416" && lightCurrent == "configs" && S.Theme == "dark" && backText == darkText && !Themes.Light,
                    "light swaps the colours and keeps your page (text " + lightText + "), every page opens in it, and dark puts them back (" + backText + ")");
                Check(behind, "the window behind the pages turns light too, at once");
                Check(Themes.Map("#111622") == "#111622", "on dark, the app's own colours are as they were");
                Check(!Themes.WantsLight("dark") && Themes.WantsLight("light") && Themes.WantsLight("system") == Themes.WindowsIsLight(), "Match Windows follows Windows (it's " + (Themes.WindowsIsLight() ? "light" : "dark") + " here)");
            }
            finally
            {
                S.Theme = keepTheme;
                Ui(() => { Themes.Apply("dark"); core.ApplyAccent(); if (w != null) w.Close(); if (made) { core.Overlays = null; core.Crosshair = null; core.Music = null; } });
            }
        }

        // ------------------------------------------------------------ colours
        static void ColoursTest(Core core)
        {
            string keep = ColorSets.Folder;
            string dir = Path.Combine(Path.GetTempPath(), "sovereign-colours-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            ColorSets.Folder = dir;
            try
            {
                Directory.CreateDirectory(dir);
                Lut.Write(Path.Combine(dir, "Same.cube"), 17, "Same", (r, g, b) => new[] { r, g, b });
                Lut.Write(Path.Combine(dir, "Red.cube"), 17, "Red", (r, g, b) => new[] { Math.Min(1, r + 0.3), g * 0.7, b * 0.7 });
                Ui(() =>
                {
                    var orig = LookPreview.Scene();
                    var same = LookPreview.With(ColorSets.Find("Same"));
                    var red = LookPreview.With(ColorSets.Find("Red"));
                    Func<BitmapSource, int[]> px = b => { var a = new int[LookPreview.W * LookPreview.H]; b.CopyPixels(a, LookPreview.W * 4, 0); return a; };
                    var ps = px(same); var pr = px(red);
                    int far = 0; double redder = 0;
                    for (int i = 0; i < orig.Length; i += 7)
                    {
                        int o = orig[i], s = ps[i], r = pr[i];
                        if (Math.Abs(((o >> 16) & 255) - ((s >> 16) & 255)) > 4 || Math.Abs(((o >> 8) & 255) - ((s >> 8) & 255)) > 4 || Math.Abs((o & 255) - (s & 255)) > 4) far++;
                        redder += ((r >> 16) & 255) - ((r >> 8) & 255) - (((o >> 16) & 255) - ((o >> 8) & 255));
                    }
                    Check(orig.Length == 320 * 180 && far == 0, "a set that changes nothing leaves the sample as it was (" + far + " pixels off)");
                    Check(redder > 0, "a red set makes it redder");
                    Check(ReferenceEquals(LookPreview.With(ColorSets.Find("Red")), red), "each set's picture is made once");
                });
                Check(MainWindow.AccentPresets.All(p => { try { ColorConverter.ConvertFromString(p[0]); return true; } catch { return false; } }) && MainWindow.AccentPresets.Any(p => p[0] == AppSettings.DefaultColor),
                    "the colour presets are real colours, Sovereign's own blue among them");
            }
            finally { ColorSets.Folder = keep; try { Directory.Delete(dir, true); } catch { } }
        }

        // ------------------------------------------------------------ utilities
        static void UtilitiesTest(Core core)
        {
            var S = core.S;
            string ff = Paths.FFmpeg;
            Check(ff != null, "ffmpeg is there");
            if (ff == null) return;
            string dir = Path.Combine(Path.GetTempPath(), "sovereign-tools-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                Func<string, string, string> make = (name, args) => { string p = Path.Combine(dir, name), e; Engine.Run(ff, "-hide_banner -loglevel error -y " + args + " \"" + p + "\"", 60000, out e); return p; };
                string a = make("a.mp4", "-f lavfi -i testsrc2=s=320x240:r=30:d=3 -f lavfi -i sine=f=440:d=3 -c:v libx264 -pix_fmt yuv420p -c:a aac -shortest");
                string b = make("b.mp4", "-f lavfi -i testsrc2=s=320x240:r=30:d=2 -f lavfi -i sine=f=660:d=2 -c:v libx264 -pix_fmt yuv420p -c:a aac -shortest");
                string small = make("c.mp4", "-f lavfi -i testsrc2=s=160x120:r=25:d=2 -c:v libx264 -pix_fmt yuv420p");
                string mkv = make("d.mkv", "-f lavfi -i testsrc2=s=320x240:r=30:d=2 -f lavfi -i sine=d=2 -c:v libx264 -pix_fmt yuv420p -c:a aac -shortest");
                string old = make("e.avi", "-f lavfi -i testsrc2=s=320x240:r=30:d=2 -f lavfi -i sine=d=2 -c:v mpeg4 -c:a libmp3lame -shortest");
                string longer = make("f.mp4", "-f lavfi -i testsrc2=s=1280x720:r=60:d=40 -c:v libx264 -preset ultrafast -pix_fmt yuv420p");
                var ia = MediaTools.Probe(a);
                Check(ia.W == 320 && ia.H == 240 && Math.Abs(ia.Duration - 3) < 0.2 && ia.VCodec == "h264" && ia.Audio.Count == 1 && ia.Audio[0] == "aac", "a video is read: " + ia.W + "x" + ia.H + ", " + ia.Duration.ToString("0.0") + " s, " + ia.VCodec + ", sound " + string.Join(",", ia.Audio));
                Check(!MediaTools.Probe(Path.Combine(dir, "nothing.mp4")).HasVideo, "a missing file is nothing");

                Func<Action<ToolJob>, ToolJob> run = w => { var j = new ToolJob(); w(j); j.Done = true; return j; };
                var gif = run(j => MediaTools.Gif(S, j, a, "last", 2, 160, 15));
                var ig = MediaTools.Probe(gif.Output);
                Check(gif.Ok && gif.Output.EndsWith("a (gif).gif") && ig.VCodec == "gif" && ig.W == 160, "a GIF of the last 2 s, 160 px wide (" + (gif.Ok ? Fmt.Size(gif.Bytes) + ", " + gif.Note : gif.Error) + ")");
                var gif2 = run(j => MediaTools.Gif(S, j, a, "last", 2, 160, 15));
                Check(gif2.Ok && gif2.Output.EndsWith("a (gif) 2.gif"), "again: a new name, the first one kept (" + Path.GetFileName(gif2.Output) + ")");
                var mp3 = run(j => MediaTools.Mp3(S, j, a, 192));
                var im = MediaTools.Probe(mp3.Output);
                Check(mp3.Ok && im.Audio.Count == 1 && im.Audio[0] == "mp3" && !im.HasVideo && Math.Abs(im.Duration - 3) < 0.3, "its sound as an MP3 (" + (mp3.Ok ? im.Duration.ToString("0.0") + " s" : mp3.Error) + ")");
                var noSound = run(j => MediaTools.Mp3(S, j, small, 192));
                Check(!noSound.Ok && noSound.Error == "This video has no sound", "a video with no sound says so");
                var remux = run(j => MediaTools.ToMp4(S, j, mkv));
                var ir = MediaTools.Probe(remux.Output);
                Check(remux.Ok && ir.VCodec == "h264" && ir.Audio.Count == 1 && remux.Note == "copied as it was, nothing lost", "an MKV becomes an MP4, copied as it was (" + (remux.Ok ? remux.Note : remux.Error) + ")");
                var re = run(j => MediaTools.ToMp4(S, j, old));
                var ire = MediaTools.Probe(re.Output);
                Check(re.Ok && ire.VCodec == "h264" && ire.Audio.Count == 1 && ire.Audio[0] == "mp3", "an old AVI is made again as H.264, its MP3 sound kept (" + (re.Ok ? re.Note : re.Error) + ")");
                var already = run(j => MediaTools.ToMp4(S, j, a));
                Check(!already.Ok && already.Error.StartsWith("It's already an MP4"), "an MP4 that plays everywhere is left alone");
                var join = run(j => MediaTools.Join(S, j, new List<string> { a, b }));
                var ij = MediaTools.Probe(join.Output);
                Check(join.Ok && join.Note.Contains("copied together") && Math.Abs(ij.Duration - 5) < 0.3 && ij.Audio.Count == 1, "two alike videos joined by copying (" + (join.Ok ? ij.Duration.ToString("0.0") + " s" : join.Error) + ")");
                var join2 = run(j => MediaTools.Join(S, j, new List<string> { a, small }));
                var ij2 = MediaTools.Probe(join2.Output);
                Check(join2.Ok && join2.Note.Contains("made again") && ij2.W == 320 && ij2.H == 240 && Math.Abs(ij2.Duration - 5) < 0.4 && ij2.Audio.Count == 1, "different ones are made again to match the first, silence where one has no sound (" + (join2.Ok ? ij2.W + "x" + ij2.H + ", " + ij2.Duration.ToString("0.0") + " s" : join2.Error) + ")");
                var one = run(j => MediaTools.Join(S, j, new List<string> { a }));
                Check(!one.Ok, "joining needs two or more");

                // stopping part-way leaves nothing behind
                var slow = new ToolJob();
                var t = new Thread(() => { MediaTools.Gif(S, slow, longer, "all", 30, 640, 30); slow.Done = true; });
                t.Start();
                for (int i = 0; i < 400 && slow.Progress <= 0.02 && !slow.Done; i++) Thread.Sleep(50);   // a GIF reads the whole video for its colours before it reports anything: slow on a busy PC
                double seen = slow.Progress;
                slow.Cancel = true;
                t.Join(10000);
                Check(seen > 0 && !slow.Ok && slow.Error == "Stopped" && !Directory.GetFiles(dir, "*.part").Any() && !File.Exists(Path.Combine(dir, "f (gif).gif")), "it shows how far it is (" + Math.Round(seen * 100) + " %), and stopping leaves no half-made file");

                var shrink = run(j => MediaTools.Shrink(core, j, a));
                Check(shrink.Ok && shrink.Output == a && shrink.Note.StartsWith("it already fits"), "a video that already fits isn't copied (" + shrink.Note + ")");
                Check(MediaTools.LooksLikeVideo("x.MKV") && !MediaTools.LooksLikeVideo("x.txt"), "dropped files: videos only");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        // ------------------------------------------------------------ macros
        static void MacrosTest(Core core)
        {
            var S = core.S;
            // ---- saving them
            var list = Macro.ParseAll("Build;F6;once;3;100;k+11,w40,k-11,bad,w-5,m+9,m+0,w20,m-0,v120|Two;;loop;0;9999;K+1C,w10,K-1C|broken");
            Check(list.Count == 2 && list[0].Name == "Build" && list[0].Hotkey == "F6" && string.Join(",", list[0].Steps) == "k+11,w40,k-11,m+0,w20,m-0,v120"
                && list[1].Repeat == "loop" && list[1].Times == 2 && list[1].Speed == 400, "macros read back, bad steps and broken entries dropped, numbers kept in range (" + string.Join(",", list[0].Steps) + ")");
            list[0].Name = "Bad|name;with=stuff";
            var again = Macro.ParseAll(Macro.FormatAll(list));
            Check(again.Count == 2 && again[0].Name == "Badnamewithstuff" && string.Join(",", again[0].Steps) == "k+11,w40,k-11,m+0,w20,m-0,v120", "saved and read again, a name can't break the list (" + again[0].Name + ")");
            Check(Macro.StepText("m+0") == "Left button down" && Macro.StepText("v-120") == "Wheel down" && Macro.StepText("w35") == "Wait 35 ms" && Macro.StepText("k+11") == "W down" && Macro.StepText("K-1C").EndsWith(" up"),
                "steps read as words (" + Macro.StepText("k+11") + ", " + Macro.StepText("K-1C") + ")");
            Check(again[0].Summary == "1 key, 1 click and the wheel  ·  0.1 s", "a macro sums itself up (" + again[0].Summary + ")");

            // ---- recording (times made up, nothing listened to)
            var rec = new MacroRecorder();
            rec.Add("k-1E", 0);       // let go of a key held before recording: left out
            rec.Add("k+11", 100);
            rec.Add("k+11", 130);     // held keys repeat: once
            rec.Add("k+1F", 180);
            rec.Add("k-11", 260);
            rec.Add("v-120", 300);
            rec.Add("m+0", 400);      // clicking Stop and save: left out
            var steps = rec.Stop(true);
            Check(string.Join(",", steps) == "k+11,w80,k+1F,w80,k-11,w40,v-120,k-1F", "recorded with the time between, the Stop click left out, a key still held let go at the end (" + string.Join(",", steps) + ")");
            rec = new MacroRecorder();
            for (int i = 0; i < Macro.MaxSteps; i++) rec.Add(i % 2 == 0 ? "v120" : "v-120", i);
            Check(rec.Full && rec.Stop(false).Count <= Macro.MaxSteps, "a recording stops growing at " + Macro.MaxSteps + " steps");

            // ---- playing (nothing reaches Windows: the steps are caught here)
            var sent = new List<KeyValuePair<string, double>>();
            var clock = Stopwatch.StartNew();
            MacroPlayer.TestSend = s => { lock (sent) sent.Add(new KeyValuePair<string, double>(s, clock.Elapsed.TotalMilliseconds)); };
            var player = new MacroPlayer();
            try
            {
                Func<string> got = () => { lock (sent) return string.Join(",", sent.Select(x => x.Key)); };
                Action wait = () => { for (int i = 0; i < 300 && player.Playing; i++) Thread.Sleep(10); };
                var m = new Macro { Steps = "k+11,w200,k-11,w100,m+0,w50,m-0".Split(',').ToList() };
                clock.Restart(); lock (sent) sent.Clear();
                player.Play(m, 0); wait();
                double t1 = sent.Count == 4 ? sent[1].Value - sent[0].Value : -1, t2 = sent.Count == 4 ? sent[3].Value - sent[0].Value : -1;
                Check(got() == "k+11,k-11,m+0,m-0" && Math.Abs(t1 - 200) < 25 && Math.Abs(t2 - 350) < 30, "played in order, on time (" + t1.ToString("0") + " ms, " + t2.ToString("0") + " ms; recorded 200, 350)");
                m.Speed = 200;
                clock.Restart(); lock (sent) sent.Clear();
                player.Play(m, 0); wait();
                t2 = sent.Count == 4 ? sent[3].Value - sent[0].Value : -1;
                Check(Math.Abs(t2 - 175) < 25, "at 200 % it takes half as long (" + t2.ToString("0") + " ms)");
                m.Speed = 100; m.Repeat = "times"; m.Times = 3;
                lock (sent) sent.Clear();
                player.Play(m, 0); wait();
                Check(sent.Count == 12, "A few times: 3 times plays it 3 times (" + sent.Count + " steps)");
                m.Repeat = "loop";
                m.Steps = "k+2A,w30,k+11,w60,k-11,w30".Split(',').ToList();   // Shift down, W pressed again and again… Shift never let go
                lock (sent) sent.Clear();
                player.Play(m, 5);
                Thread.Sleep(400);
                bool playing = player.Playing && player.PlayingIndex == 5;
                player.Stop();
                string all = got();
                Check(playing && !player.Playing && player.PlayingIndex == -1 && all.EndsWith("k-2A") && all.Split(',').Count(x => x == "k+11") >= 3
                    && all.Split(',').Count(x => x == "k+11") == all.Split(',').Count(x => x == "k-11"), "Until stopped keeps going; stopping lets go of everything held (ends " + all.Substring(Math.Max(0, all.Length - 24)) + ")");
                m.Repeat = "once";
                m.Steps = "m+1,w5000,m-1".Split(',').ToList();
                lock (sent) sent.Clear();
                player.Play(m, 0);
                Thread.Sleep(80);
                var sw = Stopwatch.StartNew();
                player.Stop();
                Check(got() == "m+1,m-1" && sw.ElapsedMilliseconds < 100, "a long wait stops at once (" + sw.ElapsedMilliseconds + " ms), the button let go");
                int changes = 0;
                player.StateChanged += () => Interlocked.Increment(ref changes);
                m.Steps = "k+11,w20,k-11".Split(',').ToList();
                player.Play(m, 0); wait();
                Thread.Sleep(50);
                Check(changes >= 2, "the page hears when one starts and ends (" + changes + ")");
            }
            finally { player.Stop(); MacroPlayer.TestSend = null; }
            MacrosMade(core);
            Check(MacroPlayer.InputSize == (IntPtr.Size == 8 ? 40 : 28), "Windows' input record is the right size (" + MacroPlayer.InputSize + " bytes)");

            // ---- off until you turn them on
            bool keepOn = S.MacrosOn;
            string keepMacros = S.Macros, keepStop = S.HotkeyStopMacros;
            try
            {
                S.Macros = "A;F6;once;3;100;k+11,w10,k-11|B;;once;3;100;k+11|C;Ctrl+F7;once;3;100;k+11";
                S.HotkeyStopMacros = "Ctrl+Alt+End";
                S.MacrosOn = false;
                bool none = MacroPlayer.Hotkeys(S).Count == 0;
                S.MacrosOn = true;
                var hk = MacroPlayer.Hotkeys(S);
                string ids = string.Join(" ", hk.Select(kv => kv.Key + "=" + kv.Value));
                Check(none && ids == "21=Ctrl+Alt+End 100=F6 102=Ctrl+F7", "off: no hotkeys at all; on: stop-all and each macro with one (" + ids + ")");
                Check(!new AppSettings().MacrosOn && new AppSettings().Macros == "", "macros start off, with none");
            }
            finally { S.MacrosOn = keepOn; S.Macros = keepMacros; S.HotkeyStopMacros = keepStop; }
        }

        /// <summary>Records while Sovereign presses F24 (a key no keyboard has) through Windows, then plays the recording back
        /// and hears it again: the whole path, for real (only when asked for: only:macros-live).</summary>
        static void MacrosLive(Core core)
        {
            MacroRecorder rec = null;
            string err = null;
            Ui(() => { rec = new MacroRecorder(); if (!rec.Start(out err)) rec = null; });
            Check(rec != null, "recording starts (" + (err ?? "ok") + ")");
            if (rec == null) return;
            var player = new MacroPlayer();
            var heard = new List<string>();
            RawInput ear = null;
            try
            {
                player.Play(new Macro { Steps = "k+76,w60,k-76".Split(',').ToList() }, 0);   // F24
                for (int i = 0; i < 100 && player.Playing; i++) Thread.Sleep(10);
                Thread.Sleep(150);
                List<string> got = null;
                Ui(() => got = rec.Stop(false));
                rec = null;
                string g = string.Join(",", got);
                Check(got.Count == 3 && got[0] == "k+76" && got[2] == "k-76" && player.Problem == "", "Windows took the key press and the recorder heard it (" + g + ")");

                // play the recording back and listen for it
                Ui(() =>
                {
                    ear = new RawInput { Scan = (make, ext, d) => { lock (heard) heard.Add((ext ? "K" : "k") + (d ? "+" : "-") + make.ToString("X2")); } };
                    string e2; ear.Start(out e2);
                });
                var m = new Macro { Steps = got };
                player.Play(m, 0);
                for (int i = 0; i < 100 && player.Playing; i++) Thread.Sleep(10);
                Thread.Sleep(150);
                Ui(() => { });   // let the window hear what's waiting
                Thread.Sleep(50);
                string h;
                lock (heard) h = string.Join(",", heard);
                Check(h == "k+76,k-76", "played back, it's heard again (" + h + ")");
            }
            finally
            {
                player.Stop();
                Ui(() => { if (rec != null) rec.Stop(false); if (ear != null) ear.Dispose(); });
            }
        }

        // ------------------------------------------------------------ music: what's playing and its lyrics
        static void MusicTest(Core core)
        {
            var S = core.S;
            Check(SongInfo.AppName("Spotify.exe") == "Spotify" && SongInfo.AppName("msedge") == "Edge" && SongInfo.AppName("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic") == "Media Player" && SongInfo.AppName("BraveBeta") == "Brave",
                "players get readable names (Spotify, Edge, Media Player, Brave)");

            // ---- reading synced lyrics (made-up words)
            var lines = Lyrics.ParseLrc("[ar:Someone]\n[00:01.50]First line\r\n[00:04.2]Second\n[00:07.123][00:20.00]Twice\n[00:10.00]\nno time here");
            string got = string.Join(" | ", lines.Select(x => x.At.TotalMilliseconds + "=" + x.Text));
            Check(got == "1500=First line | 4200=Second | 7123=Twice | 10000= | 20000=Twice", "LRC lines read with their times, tags and lines without a time skipped (" + got + ")");
            var l = new Lyrics { Lines = lines };
            Func<double, int> at = s => l.IndexAt(TimeSpan.FromSeconds(s));
            Check(at(0) == -1 && at(1.5) == 0 && at(4.19) == 0 && at(4.2) == 1 && at(30) == 4, "the line at a time is the last one that started");
            Ui(() =>
            {
                var lv = new LyricsVisual(Colors.Cyan, MusicPanel.Names);
                Func<double, string> line = s => { lv.Show(l, TimeSpan.FromSeconds(s), ""); return lv.Line; };
                Check(lv.Opacity == 0 && line(0.5) == "" && lv.Opacity == 1 && line(5) == "Second" && line(8) == "Twice" && line(11) == "" && line(21) == "Twice", "the lyrics panel has the line being sung in the middle");
                lv.Show(l, TimeSpan.FromSeconds(2), "");
                lv.Peek(2); int two = lv.Peeking;
                lv.Peek(50); int end = lv.Peeking;
                lv.Peek(-50);
                Check(two == 2 && end == 4 && lv.Peeking == 0 && lv.Line == "First line", "you can scroll through them, from the first to the last (" + two + ", " + end + ", " + lv.Peeking + ")");
                lv.Show(null, TimeSpan.Zero, "No lyrics yet");
                bool says = lv.Opacity == 1 && lv.Said == "No lyrics yet" && !lv.CanPeek;
                lv.Show(null, TimeSpan.Zero, "");
                Check(says && lv.Opacity == 0, "without lyrics it says why on the Music page, and shows nothing on your screen");
            });
            Check(SongInfo.ExeOf("Spotify.exe") == "spotify" && SongInfo.ExeOf("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify") == "spotify" && SongInfo.ExeOf("Chrome") == "chrome" && SongInfo.ExeOf(@"C:\Apps\foobar2000.exe") == "foobar2000" && SongInfo.ExeOf("308046B0AF4A39CB") == "firefox" && SongInfo.ExeOf("Something.Else_1!App") == "" && SongInfo.ExeOf(null) == "",
                "the player's program is known, for the visualizer (" + SongInfo.ExeOf("Spotify.exe") + ", " + SongInfo.ExeOf("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify") + ", " + SongInfo.ExeOf("308046B0AF4A39CB") + ")");
            VisualizerTest();

            // ---- tidying names from videos
            Func<string, string, string, string, string> clean = (title, artist, album, app) =>
            {
                string t, ar;
                LyricsSource.Clean(new SongInfo { Title = title, Artist = artist, Album = album, App = app }, out t, out ar);
                return ar + " / " + t;
            };
            string c1 = clean("Some Artist - Some Song (Official Music Video)", "SomeArtistVEVO", "", "Chrome");
            string c2 = clean("Some Song (feat. Another)", "Some Band - Topic", "An Album", "Spotify");
            string c3 = clean("Some Song | Live in Somewhere", "Some Band", "", "Spotify");
            string c4 = clean("Some Song [Lyrics] ft. Another", "Some Band", "", "Firefox");
            Check(c1 == "Some Artist / Some Song" && c2 == "Some Band / Some Song" && c3 == "Some Band / Some Song" && c4 == "Some Band / Some Song",
                "video titles are tidied for the search (" + c1 + "; " + c2 + "; " + c3 + "; " + c4 + ")");
            var cloud = new[] { "Some Artist - Some Song (Prod Xy)", "Some Artist - Some Song [prod. by Xy]", "Some Artist \u2013 Some Song prod. Xy", "Some Artist- Some Song (Prod Xy", "Some Artist - Some Song (ft. Another) (Free DL)" }
                .Select(x => clean(x, "An Uploader", "", "BraveBeta")).ToList();
            Check(cloud.All(x => x == "Some Artist / Some Song"), "SoundCloud: the artist comes from the name, not from who uploaded it, and who made the beat is left out (" + string.Join("; ", cloud.Distinct()) + ")");
            string k1 = clean("Some Song (Product of You)", "Jay-Zed", "", "Chrome"), k2 = clean("Anti-Hero", "Some Band", "", "Chrome"), k3 = clean("(Prod Xy)", "Some Band", "", "Chrome");
            Check(k1 == "Jay-Zed / Some Song (Product of You)" && k2 == "Some Band / Anti-Hero" && k3 == "Some Band / (Prod Xy)", "what only looks like that stays (" + k1 + "; " + k2 + "; " + k3 + ")");

            // ---- where the song is
            var song = new SongInfo { Title = "x", Length = TimeSpan.FromSeconds(60), Position = TimeSpan.FromSeconds(10), PositionAt = DateTime.UtcNow.AddSeconds(-2), Playing = true };
            double p = song.PositionNow().TotalSeconds;
            song.Playing = false;
            double paused = song.PositionNow().TotalSeconds;
            song.Playing = true; song.PositionAt = DateTime.UtcNow.AddSeconds(-500);
            Check(p > 11.9 && p < 12.3 && paused == 10 && song.PositionNow().TotalSeconds == 60, "playing, it moves on from the last known place (" + p.ToString("0.00") + " s); paused, it stays; it stops at the end");

            // ---- looking up lyrics: a stand-in for the lyrics sites on this PC, so nothing goes out
            var requests = new List<string>();
            Func<string, string> answer = null;   // what the stand-in finds for a search, by its first line
            var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            server.Start();
            int port = ((System.Net.IPEndPoint)server.LocalEndpoint).Port;
            var serving = new Thread(() =>
            {
                try
                {
                    while (true)
                    {
                        using (var c = server.AcceptTcpClient())
                        using (var st = c.GetStream())
                        {
                            var buf = new byte[8192];
                            int n = 0, r;
                            while ((r = st.Read(buf, n, buf.Length - n)) > 0) { n += r; if (Encoding.ASCII.GetString(buf, 0, n).Contains("\r\n\r\n")) break; }
                            string req = Encoding.ASCII.GetString(buf, 0, n);
                            lock (requests) requests.Add(req);
                            string first = req.Split('\n')[0];
                            string bodyText, status;
                            if (first.Contains("/api/get") || first.StartsWith("GET /v1/")) { status = "404 Not Found"; bodyText = "{\"code\":404,\"name\":\"TrackNotFound\",\"message\":\"Failed to find specified track\"}"; }
                            else
                            {
                                status = "200 OK";
                                bodyText = "[{\"id\":1,\"trackName\":\"Stub Song\",\"artistName\":\"Stub Artist\",\"duration\":150,\"instrumental\":false,\"plainLyrics\":\"Wrong one\",\"syncedLyrics\":\"[00:01.00]Wrong one\"},"
                                    + "{\"id\":2,\"trackName\":\"Stub Song\",\"artistName\":\"Stub Artist\",\"duration\":201.0,\"instrumental\":false,\"plainLyrics\":\"Stub line one\\nStub line two\",\"syncedLyrics\":\"[00:01.00]Stub line one\\n[00:02.50]Stub line two\"}]";
                            }
                            if (answer != null) { bodyText = answer(first); status = bodyText.Length > 0 ? "200 OK" : "404 Not Found"; }
                            var bytes = Encoding.UTF8.GetBytes(bodyText);
                            var head = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: application/json\r\nContent-Length: " + bytes.Length + "\r\nConnection: close\r\n\r\n");
                            st.Write(head, 0, head.Length);
                            st.Write(bytes, 0, bytes.Length);
                        }
                    }
                }
                catch { }   // stopped
            }) { IsBackground = true };
            serving.Start();
            string keepBase = LyricsSource.Base, keepMore = LyricsSource.More, keepWords = LyricsSource.Words;
            try
            {
                LyricsSource.Base = LyricsSource.More = LyricsSource.Words = "http://127.0.0.1:" + port;
                string why;
                var found = LyricsSource.Find(new SongInfo { Title = "Stub Song", Artist = "Stub Artist", Album = "Stub Album", Length = TimeSpan.FromSeconds(200) }, out why);
                List<string> seen;
                lock (requests) seen = requests.ToList();
                string firsts = string.Join(" ; ", seen.Select(x => x.Split('\r')[0]));
                Check(seen.Count == 2 && seen[0].StartsWith("GET /api/get?track_name=Stub%20Song&artist_name=Stub%20Artist&album_name=Stub%20Album&duration=200 ")
                    && seen[1].StartsWith("GET /api/search?track_name=Stub%20Song&artist_name=Stub%20Artist "), "it asks for the exact song, then searches when there's no exact match (" + firsts + ")");
                Check(found != null && found.Synced && found.Lines.Count == 2 && found.Lines[1].Text == "Stub line two" && why == "", "from the search it picks the one with the same length (" + (found == null ? why : found.Lines[0].Text) + ")");
                var ua = seen.Count > 0 ? Regex.Match(seen[0], @"User-Agent: ([^\r]*)").Groups[1].Value : "";
                var v = typeof(SelfCheck).Assembly.GetName().Version;
                Check(ua == "Sovereign/" + v.Major + "." + v.Minor + "." + v.Build, "it says it's " + ua + ": just Sovereign's name and version");
                var lower = seen.Count > 0 ? seen[0].ToLowerInvariant() : "";
                Check(!lower.Contains("cookie:") && !lower.Contains("referer:") && !lower.Contains("authorization:") && !lower.Contains(Environment.UserName.ToLowerInvariant()), "no cookies, no referrer, nothing about you");
                // SoundCloud and the like: who uploaded it isn't who sings it
                Func<string, string, int, string> rec = (name, who, len) => "{\"id\":9,\"trackName\":\"" + name + "\",\"artistName\":\"" + who + "\",\"duration\":" + len + ",\"instrumental\":false,\"plainLyrics\":\"x\",\"syncedLyrics\":\"[00:01.00]" + name + " by " + who + " " + len + "\"}";
                Func<string, string, string> ask = (title, by) =>
                {
                    lock (requests) requests.Clear();
                    var hit = LyricsSource.Find(new SongInfo { App = "BraveBeta", Title = title, Artist = by, Album = "", Length = TimeSpan.FromSeconds(130) }, out why);
                    lock (requests) seen = requests.Select(x => Uri.UnescapeDataString(x.Split('\r')[0].Replace(" HTTP/1.1", ""))).ToList();
                    return hit == null ? "" : hit.Lines[0].Text;
                };
                answer = x => x.Contains("track_name=Stub%20Song&artist_name=Stub%20Artist") ? "[" + rec("Stub Song", "Stub Artist", 90) + "," + rec("Stub Song", "Stub Artist - Topic", 131) + "]" : "[]";
                string f1 = ask("Stub Artist - Stub Song (Prod Xy)", "An Uploader");
                Check(f1 == "Stub Song by Stub Artist - Topic 131" && seen.Count == 1, "a song on SoundCloud is found at once, the one with the nearest length (" + f1 + "; " + string.Join(" ; ", seen) + ")");
                answer = x => x.Contains("q=") ? "[" + rec("Stub Song", "Stub Artist", 130) + "]" : "[]";
                string f2 = ask("Stub Song - Stub Artist", "An Uploader"), f3 = ask("Stub Artist x Another - Stub Song", "An Uploader");
                Check(f2 == "Stub Song by Stub Artist 130" && f3 == f2, "also when it's written the other way round, or with a second artist (" + f2 + "; " + f3 + ")");
                answer = x => x.Contains("artist_name=Stub%20Artist") ? "[" + rec("Stub Song", "Stub Artist", 130) + "]" : "[]";
                string f4 = ask("Stub Song - Slowed down", "Stub Artist");
                Check(f4 == "Stub Song by Stub Artist 130", "and when who uploaded it does sing it (" + f4 + ")");
                answer = x => "[" + rec("Four Years, Stub Song", "Stub Artist", 130) + "," + rec("Stub Song", "Somebody Else", 130) + "," + rec("Stub Song", "St", 130) + "]";
                string f5 = ask("Stub Artist - Stub Song (Prod Xy)", "An Uploader");
                Check(f5 == "" && why == "No lyrics found for Stub Song by Stub Artist" && seen.Count >= 6 && seen.Count <= 9, "another song, or the same name by somebody else, isn't taken; it says what it looked for (" + why + "; " + f5 + "; asked " + seen.Count + " times)");
                Check(seen.All(x => !x.Contains(Environment.UserName)) && seen.All(x => x.StartsWith("GET /api/search?") || x.StartsWith("GET /compat/lrclib/api/get?") || x.StartsWith("GET /v1/")), "all it sends is the song's name and artist (" + string.Join(" ; ", seen) + ")");
                // the second site, for what the first one doesn't have
                answer = x => x.Contains("/compat/") ? rec("Stub Song", "Stub Artist", 131) : x.Contains("/v1/") ? "" : "[]";
                string g1 = ask("Stub Artist - Stub Song (Prod Xy)", "An Uploader");
                Check(g1 == "Stub Song by Stub Artist 131" && seen.Last() == "GET /compat/lrclib/api/get?track_name=Stub Song&artist_name=Stub Artist&duration=130" && seen.Count(x => x.Contains("/compat/")) == 1 && !seen.Any(x => x.Contains("/v1/")), "what the first site doesn't have comes from the second (" + g1 + "; " + seen.Last() + ")");
                answer = x => x.Contains("/compat/") ? rec("Stub Song", "Somebody Else", 131) : x.Contains("/v1/") ? "" : "[]";
                string g2 = ask("Stub Artist - Stub Song (Prod Xy)", "An Uploader");
                Check(g2 == "" && why == "No lyrics found for Stub Song by Stub Artist", "but not somebody else's song (" + why + "; " + g2 + ")");
                // the third has words without times: they're spread over the song
                answer = x => x.Contains("/v1/Stub%20Artist/Stub%20Song ") ? "{\"lyrics\":\"Paroles de la chanson Stub Song par Stub Artist\\r\\n[Verse 1]\\r\\nStub one\\r\\nStub two, which is a longer one\\r\\n\\r\\nStub three\"}" : x.Contains("/api/search") ? "[]" : "";
                ask("Stub Artist - Stub Song (Prod Xy)", "An Uploader");
                var spread = LyricsSource.Find(new SongInfo { App = "BraveBeta", Title = "Stub Artist - Stub Song", Artist = "An Uploader", Album = "", Length = TimeSpan.FromSeconds(130) }, out why);
                var ats = spread == null ? new List<double>() : spread.Lines.Select(x => x.At.TotalSeconds).ToList();
                Check(spread != null && spread.Guessed && why == "" && string.Join("|", spread.Lines.Select(x => x.Text)) == "Stub one|Stub two, which is a longer one|Stub three" && ats[0] > 2 && ats[1] > ats[0] && ats[2] - ats[1] > ats[1] - ats[0] && ats[2] < 125,
                    "words without times are spread over the song, longer lines for longer (" + string.Join(", ", ats.Select(x => x.ToString("0"))) + " of 130 s)");
                // one of them being down doesn't stop the others
                LyricsSource.Base = "http://127.0.0.1:1";
                answer = x => x.Contains("/compat/") ? rec("Stub Song", "Stub Artist", 131) : "";
                string g3 = ask("Stub Artist - Stub Song (Prod Xy)", "An Uploader");
                Check(g3 == g1, "with the first site down, the second still finds it (" + g3 + ")");
                answer = null;
                LyricsSource.More = LyricsSource.Words = LyricsSource.Base;
                found = LyricsSource.Find(new SongInfo { Title = "Stub Song", Artist = "Stub Artist", Length = TimeSpan.FromSeconds(200) }, out why);
                Check(found == null && why == "lrclib.net couldn't be reached", "when none can be reached it says so (" + why + ")");
            }
            finally { LyricsSource.Base = keepBase; LyricsSource.More = keepMore; LyricsSource.Words = keepWords; server.Stop(); }

            // ---- the monitor: lyrics only when Find lyrics is on, once per song
            bool keepLyrics = S.LyricsOn;
            var now = new SongInfo { App = "Test", Title = "One", Artist = "Band", Length = TimeSpan.FromSeconds(100), Playing = true };
            MusicMonitor.TestSource = () => now.Copy();
            MusicMonitor.TestLyrics = x => new Lyrics { Lines = Lyrics.ParseLrc("[00:00.50]Made-up words for " + x.Title) };
            var mon = new MusicMonitor(core);
            try
            {
                S.LyricsOn = false;
                mon.Need("test");
                Thread.Sleep(1300);
                Check(mon.Running && mon.Song != null && mon.Song.Title == "One" && mon.Lookups == 0 && mon.LyricsStatus == "Lyrics are off", "with Find lyrics off it follows the song and never looks anything up");
                S.LyricsOn = true;
                mon.LyricsSettingChanged();
                Thread.Sleep(400);
                var ly = mon.Lyrics;
                Check(mon.Lookups == 1 && ly != null && ly.Lines[0].Text == "Made-up words for One", "turned on, it looks up this song's lyrics once (" + mon.Lookups + ")");
                Thread.Sleep(1200);
                Check(mon.Lookups == 1, "the same song isn't looked up again");
                now.Title = "Two";
                mon.Poll(); Thread.Sleep(300);
                Check(mon.Lookups == 2 && mon.Lyrics != null && mon.Lyrics.Lines[0].Text == "Made-up words for Two", "a new song gets its own lyrics");
                now.Title = "One";
                mon.Poll(); Thread.Sleep(300);
                Check(mon.Lookups == 2 && mon.Lyrics != null && mon.Lyrics.Lines[0].Text == "Made-up words for One", "going back to a song uses what was found before");
                MusicMonitor.TestLyrics = x => null;
                now.Title = "Three"; mon.Poll(); Thread.Sleep(300);
                string none = mon.LyricsStatus;
                now.Title = "One"; mon.Poll(); Thread.Sleep(200); now.Title = "Three"; mon.Poll(); Thread.Sleep(300);
                Check(mon.Lookups == 3 && mon.Lyrics == null && none == "No lyrics found for Three" && mon.LyricsStatus == none, "a song without lyrics says so, and isn't looked up over and over (" + none + ")");
                mon.Release("test");
                Thread.Sleep(1200);
                Check(!mon.Running, "nothing needs it: it stops");
                // by itself, but only while something shows them
                Check(new AppSettings().LyricsOn, "lyrics are found without switching anything on");
                bool shown = S.LyricsOverlay;
                try
                {
                    MusicMonitor.TestLyrics = x => new Lyrics { Lines = Lyrics.ParseLrc("[00:00.50]Made-up words for " + x.Title) };
                    now.Title = "Four";
                    S.LyricsOverlay = false;
                    mon.Need("overlays"); mon.Poll(); Thread.Sleep(300);
                    int before = mon.Lookups;
                    bool nothing = before == 3 && mon.Lyrics == null && mon.Song.Title == "Four";
                    S.LyricsOverlay = true;
                    mon.Poll(); Thread.Sleep(300);
                    Check(nothing && mon.Lookups == 4 && mon.Lyrics != null, "with only the player on screen no song's name is sent; with the lyrics on screen they're found");
                }
                finally { S.LyricsOverlay = shown; mon.Release("overlays"); }
            }
            finally
            {
                mon.Release("test");
                MusicMonitor.TestSource = null;
                MusicMonitor.TestLyrics = null;
                S.LyricsOn = keepLyrics;
            }

            // ---- the overlays keep their size
            Ui(() =>
            {
                foreach (string look in new[] { MusicPanel.Names, MusicPanel.Shine })
                {
                    var sv = new SongVisual(Colors.Cyan, look);
                    bool empty = sv.Opacity == 0;
                    sv.Show(new SongInfo { Title = new string('W', 300), Artist = new string('A', 200), App = new string('P', 90), Length = TimeSpan.FromSeconds(100), Position = TimeSpan.FromSeconds(50), Playing = true });
                    var lv = new LyricsVisual(Colors.Cyan, look);
                    lv.Show(new Lyrics { Lines = Lyrics.ParseLrc("[00:01.00]" + string.Join(" ", Enumerable.Repeat("words", 80))) }, TimeSpan.FromSeconds(2), "");
                    var bv = new BarsVisual(Colors.Cyan, look);
                    bv.Set(Enumerable.Repeat(1.0, bv.Count).ToArray());
                    var over = new List<string>();
                    foreach (MusicPanel mp in new MusicPanel[] { sv, bv, lv })
                    {
                        mp.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); mp.Arrange(new Rect(0, 0, mp.Width, mp.Height)); mp.UpdateLayout();
                        var r = VisualTreeHelper.GetDescendantBounds(mp);
                        if (r.IsEmpty || r.Left < -0.5 || r.Top < -0.5 || r.Right > mp.Width + 0.5 || r.Bottom > mp.Height + 0.5) over.Add(mp.GetType().Name + " " + r);
                    }
                    Check(empty && sv.Opacity == 1 && over.Count == 0, "look \"" + look + "\": empty while nothing plays, and very long names and lines stay inside" + (over.Count == 0 ? "" : ": " + string.Join(", ", over)));
                }
            });

            // ---- a long name slides, so you can read all of it
            foreach (string look in new[] { MusicPanel.Names, MusicPanel.Shine })
            {
                SongVisual sv = null;
                Window host = null;
                Func<string, bool, SongInfo> tune = (title, plays) => new SongInfo { App = "Spotify", Title = title, Artist = "Who it's by", Length = TimeSpan.FromSeconds(100), Position = TimeSpan.FromSeconds(40), Playing = plays };
                const string longName = "A made-up song with a very long name (Prod. Somebody)";
                Action<string> picture = file => Ui(() =>
                {
                    var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(sv.Width * 3), (int)(sv.Height * 3), 288, 288, PixelFormats.Pbgra32);
                    rtb.Render(sv);
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                    using (var fs = File.Create(Path.Combine(dir, "slide-" + look + "-" + file + ".png"))) enc.Save(fs);
                });
                Ui(() =>
                {
                    sv = new SongVisual(Colors.White, look);
                    host = new Window { Content = sv, SizeToContent = SizeToContent.WidthAndHeight, WindowStyle = WindowStyle.None, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0 };
                    host.Show();
                    sv.Show(tune("Short", true));
                });
                bool still = Ui2(() => !sv.Title.Moving && !sv.Artist.Moving);
                Ui(() => sv.Show(tune(longName, true)));
                double over = Ui2(() => sv.Title.Over), most = 0;
                bool moves = Ui2(() => sv.Title.Moving && !sv.Artist.Moving);
                Thread.Sleep(1500);
                double waits = Ui2(() => sv.Title.At);
                picture("start");
                var slid = Stopwatch.StartNew();
                while (slid.Elapsed.TotalSeconds < over / 20 + 1.6) { most = Math.Max(most, Ui2(() => sv.Title.At)); Thread.Sleep(30); }
                picture("end");
                MusicPanel.Slider.Rest = 0.3;
                Thread.Sleep(3300);
                bool again = Ui2(() => sv.Title.Slides == 1 && sv.Title.Moving);
                double second = 0;
                for (int i = 0; i < 40; i++) { second = Math.Max(second, Ui2(() => sv.Title.At)); Thread.Sleep(30); }
                MusicPanel.Slider.Rest = 10;
                Check(again && second > 5, "look \"" + look + "\": it goes back to the start, rests, and slides again");
                Ui(() => sv.Show(tune(longName, false)));
                bool rests = Ui2(() => !sv.Title.Moving && sv.Title.At == 0);
                Ui(() => { sv.Show(tune(longName, true)); host.Close(); });
                bool stops = Ui2(() => !sv.Title.Moving);
                Check(still && moves && over > 20 && waits == 0 && Math.Abs(most - over) < 0.5, "look \"" + look + "\": a long name waits, then slides to its very end (" + most.ToString("0") + " of " + over.ToString("0") + "); a short one stands still");
                Check(rests && stops, "and it stands still while the song is paused or the overlay is off");
            }

            // ---- the keys on the Music page
            Ui(() =>
            {
                foreach (string look in new[] { MusicPanel.Names, MusicPanel.Shine })
                {
                    var asked = new List<string>();
                    var sv = new SongVisual(Colors.Cyan, look, true);
                    sv.Clicked += asked.Add;
                    sv.Show(new SongInfo { Title = "One", Artist = "Them", Playing = true, Length = TimeSpan.FromSeconds(100), Shuffle = true, Repeat = "none" });
                    string[] all = look == MusicPanel.Names ? new[] { "bars", "shuffle", "previous", "toggle", "next", "repeat", "lyrics" } : new[] { "bars", "previous", "toggle", "next", "lyrics" };
                    foreach (string k in all) if (sv.KeyOf(k).IsEnabled) sv.KeyOf(k).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    bool pause = sv.IconOf("toggle") == "pause", shuffles = look == MusicPanel.Shine || sv.IsLit("shuffle") && !sv.IsLit("repeat");
                    sv.Show(new SongInfo { Title = "One", Artist = "Them", Playing = false, Length = TimeSpan.FromSeconds(100) });
                    bool rests = sv.IconOf("toggle") == "play" && (look == MusicPanel.Shine || !sv.KeyOf("shuffle").IsEnabled && !sv.KeyOf("repeat").IsEnabled);
                    sv.Show(new SongInfo { Title = "Nothing's playing", Real = false });
                    bool off = !sv.KeyOf("toggle").IsEnabled && !sv.KeyOf("next").IsEnabled && sv.KeyOf("bars").IsEnabled;
                    Check(string.Join(" ", asked) == string.Join(" ", all) && pause && shuffles && rests && off, "look \"" + look + "\": every key does its own thing, and none does what the player can't (" + string.Join(" ", asked) + ")");
                }
            });

            // ---- dragging the time bar
            Ui(() =>
            {
                foreach (string look in new[] { MusicPanel.Names, MusicPanel.Shine })
                {
                    var went = new List<double>();
                    Func<string, bool, SongInfo> tune = (title, can) => new SongInfo { App = "Spotify", Title = title, Artist = "Them", Playing = true, Length = TimeSpan.FromSeconds(100), Position = TimeSpan.FromSeconds(10), CanSeek = can };
                    var sv = new SongVisual(Colors.White, look, true);
                    sv.Sought += to => went.Add(Math.Round(to.TotalSeconds, 1));
                    sv.Show(tune("One", false));
                    bool cannot = !sv.Seek.IsEnabled;
                    sv.Show(tune("One", true));
                    bool can2 = sv.Seek.IsEnabled;
                    double wide = sv.Seek.Width - 2 * SeekBar.Edge;
                    sv.Seek.Press(SeekBar.Edge + wide * 0.3); sv.Seek.Drag(SeekBar.Edge + wide * 0.6);
                    sv.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); sv.Arrange(new Rect(0, 0, sv.Width, sv.Height)); sv.UpdateLayout();
                    var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(sv.Width * 3), (int)(sv.Height * 3), 288, 288, PixelFormats.Pbgra32);
                    rtb.Render(sv);
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                    using (var fs = File.Create(Path.Combine(dir, "seek-" + look + ".png"))) enc.Save(fs);
                    sv.Seek.Drop();
                    sv.Seek.Press(5); sv.Seek.Drag(9999); sv.Seek.Drop();       // past the end
                    sv.Seek.Press(-50); sv.Seek.Drop();
                    sv.Seek.Press(40); sv.Show(tune("Two", true)); sv.Seek.Drop();      // the song changed while you held it
                    sv.Seek.Press(40); sv.Show(null); sv.Seek.Drop();
                    Check(cannot && can2 && string.Join(" ", went) == "60 100 0", "look \"" + look + "\": you land where you let go, never past the ends or in the next song, and only where the player allows it (" + string.Join(" ", went) + ")");
                    Check(new SongVisual(Colors.White, look).Seek == null, "in pictures and examples there's nothing to drag");
                }
            });
            var seekWas = MusicMonitor.TestSource; var controlled = MusicMonitor.TestControl;
            try
            {
                var asked = new List<string>();
                var real = new SongInfo { App = "Test", Title = "Long one", Artist = "Band", Length = TimeSpan.FromSeconds(100), Position = TimeSpan.FromSeconds(10), PositionAt = DateTime.UtcNow, Playing = false, CanSeek = true };
                MusicMonitor.TestSource = () => real.Copy(); MusicMonitor.TestControl = asked.Add;
                var jump = new MusicMonitor(core);
                jump.Poll();
                Thread.Sleep(20);
                jump.Seek(TimeSpan.FromSeconds(70));
                double atOnce = jump.Song.PositionNow().TotalSeconds;
                jump.Poll();                                          // the player hasn't said anything new yet
                double held = jump.Song.PositionNow().TotalSeconds;
                Thread.Sleep(2100); jump.Poll();                      // it never did
                double truth = jump.Song.PositionNow().TotalSeconds;
                jump.Seek(TimeSpan.FromSeconds(500));
                real.Position = TimeSpan.FromSeconds(99); real.PositionAt = DateTime.UtcNow.AddMilliseconds(5); jump.Poll();     // it answers
                double answered = jump.Song.PositionNow().TotalSeconds;
                real.CanSeek = false; jump.Poll(); jump.Seek(TimeSpan.FromSeconds(5));
                Check(atOnce == 70 && held == 70 && truth == 10 && answered == 99 && string.Join(" ", asked) == "seek 70.0 seek 100.0",
                    "it shows where you jumped at once, and what the player says after that (" + atOnce + " " + held + " " + truth + " " + answered + "; " + string.Join(" ", asked) + ")");
            }
            finally { MusicMonitor.TestSource = seekWas; MusicMonitor.TestControl = controlled; }

            // ---- the list of sources (made-up settings, put back afterwards)
            string[] keep = { S.SourceOrder, S.SourceLocks, S.Covers, S.LookSet, S.OverlayPresets, S.MusicLook, S.SongAt, S.LyricsAt, S.BarsAt };
            bool[] keepOn = { S.InputOverlay, S.HandCam, S.StatsOverlay, S.SongOverlay, S.LyricsOverlay, S.KeyboardOverlay, S.WasdOverlay, S.MouseOverlay, S.BarsOverlay };
            try
            {
                Ui(() =>
                {
                    var ov = new Overlays(core) { Live = false };
                    S.InputOverlay = false; S.HandCam = false; S.StatsOverlay = false; S.SongOverlay = S.BarsOverlay = S.LyricsOverlay = false; S.KeyboardOverlay = S.WasdOverlay = S.MouseOverlay = false;
                    S.Covers = ""; S.LookSet = ""; S.SourceOrder = ""; S.SourceLocks = ""; S.OverlayPresets = ""; S.SongAt = S.BarsAt = S.LyricsAt = ""; S.MusicLook = MusicPanel.Names;
                    bool lyricsWere = S.LyricsOn;
                    S.LyricsOn = false;
                    foreach (string id in Overlays.MusicIds) ov.Add(id);
                    ov.SetOn(Overlays.LyricsId, true);
                    bool lookedUp = S.LyricsOn;
                    S.LyricsOn = lyricsWere;
                    Check(lookedUp, "putting the lyrics on your screen is enough to get them found");
                    string order = string.Join(" ", ov.Order()), called = string.Join(" ", Overlays.MusicIds.Select(ov.NameOf));
                    Check(order == "lyrics bars song" && called == "Player Visualizer Lyrics" && S.SongOverlay && S.BarsOverlay && S.LyricsOverlay, "the player, the visualizer and the lyrics are sources (" + order + ")");

                    // the other look: the ones you moved stay there, the rest line up again
                    var moved = new OverlayPlace(0.6, 0.55, 0.25);
                    ov.SetPlace(Overlays.LyricsId, moved);
                    ov.SetPlace(Overlays.BarsId, Overlays.DefaultMusic(Overlays.BarsId, MusicPanel.Names));
                    ov.SetMusicLook(MusicPanel.Shine);
                    var after = ov.PlaceOf(Overlays.LyricsId);
                    bool stays = after.X == moved.X && after.Y == moved.Y && after.W > 0.2 && after.W < 0.3 && S.BarsAt == "" && ov.PlaceOf(Overlays.BarsId).ToString() == Overlays.DefaultMusic(Overlays.BarsId, MusicPanel.Shine).ToString();
                    ov.SetMusicLook(MusicPanel.Names);
                    Check(stays && Math.Abs(ov.PlaceOf(Overlays.LyricsId).W - moved.W) < 0.002, "the other look and back: one you moved is still there and as big (" + moved.W + " → " + after.W + " → " + ov.PlaceOf(Overlays.LyricsId).W + "), the others line up");
                    foreach (string look in new[] { MusicPanel.Names, MusicPanel.Shine })
                    {
                        double end = 0; bool fits = true;
                        foreach (string id in Overlays.MusicIds)
                        {
                            var at0 = Overlays.DefaultMusic(id, look); var size = MusicPanel.SizeOf(id, look);
                            fits &= at0.Y > end;
                            end = at0.Y + at0.W * size.Height / size.Width * OverlayScreen.Bounds.Width / OverlayScreen.Bounds.Height;
                        }
                        Check(fits && end < 0.8, "look \"" + look + "\": they start under each other on the left, down to " + Math.Round(end * 100) + "% of the screen");
                    }
                    foreach (string id in Overlays.MusicIds) ov.Remove(id);
                    Check(ov.Order().Count == 0 && !S.SongOverlay && !S.BarsOverlay && !S.LyricsOverlay, "and come off again");
                });
            }
            finally
            {
                S.SourceOrder = keep[0]; S.SourceLocks = keep[1]; S.Covers = keep[2]; S.LookSet = keep[3]; S.OverlayPresets = keep[4]; S.MusicLook = keep[5]; S.SongAt = keep[6]; S.LyricsAt = keep[7]; S.BarsAt = keep[8];
                S.InputOverlay = keepOn[0]; S.HandCam = keepOn[1]; S.StatsOverlay = keepOn[2]; S.SongOverlay = keepOn[3]; S.LyricsOverlay = keepOn[4]; S.KeyboardOverlay = keepOn[5]; S.WasdOverlay = keepOn[6]; S.MouseOverlay = keepOn[7]; S.BarsOverlay = keepOn[8];
            }
            MusicPageTest(core);

            // ---- Windows' media controls answer (what's playing isn't written down here)
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var nowOn = MediaSession.Read("");
            Check(MediaSession.Problem.Length == 0 && sw.ElapsedMilliseconds < 5000, "Windows' media controls answer in " + sw.ElapsedMilliseconds + " ms: " + (nowOn == null ? "nothing's playing" : "a player is open (" + nowOn.App + ")"));
        }

        // ------------------------------------------------------------ the visualizer: the bars for sounds worked out here (nothing is played or listened to)
        static void VisualizerTest()
        {
            var rnd = new Random(5);
            var clock = DateTime.UtcNow;
            SoundBars ear = null;
            // noise as music has it: less and less the higher it goes (pink)
            double b0 = 0, b1 = 0, b2 = 0;
            Func<double> pink = () => { double x = rnd.NextDouble() * 2 - 1; b0 = 0.99765 * b0 + x * 0.0990460; b1 = 0.96300 * b1 + x * 0.2965164; b2 = 0.57000 * b2 + x * 1.0526913; return (b0 + b1 + b2 + x * 0.1848) / 4; };
            // so many seconds of a tone (0 Hz: noise), and the bars at the end of it
            Func<double, double, int, double, double[]> hear = (hz, loud, count, seconds) =>
            {
                double[] v = null;
                var st = new float[960];
                for (int part = 0; part < seconds * 100; part++)
                {
                    for (int i = 0; i < 480; i++) st[i * 2] = st[i * 2 + 1] = (float)(hz > 0 ? loud * Math.Sin(2 * Math.PI * hz * (part * 480 + i) / 48000) : loud * pink());
                    ear.Hear(st, 480);
                    clock = clock.AddMilliseconds(10);
                    if (part % 3 == 2) v = ear.Levels(count, clock);
                }
                return v;
            };
            Func<double[], int> peak = v => Array.IndexOf(v, v.Max());
            double[] tones = { 60, 125, 250, 500, 1000, 2000, 4000, 8000, 12000 };
            var where = tones.Select(hz => { ear = new SoundBars(); return peak(hear(hz, 0.4, 40, 0.4)); }).ToArray();
            bool rising = Enumerable.Range(1, where.Length - 1).All(i => where[i] > where[i - 1]);
            Check(rising && where[0] <= 3 && where.Last() >= 36, "the visualizer: bass on the left, treble on the right (bars " + string.Join(" ", where) + " of 40)");
            ear = new SoundBars();
            var one = hear(1000, 0.4, 40, 0.5);
            Check(one[peak(one)] > 0.9 && one.Count(x => x > 0.6) <= 4, "one tone lifts its own bars only (" + one.Count(x => x > 0.6) + " above the middle)");
            double soon = hear(1000, 0.05, 40, 0.3).Max(), later = hear(1000, 0.05, 40, 7).Max();
            Check(soon > 0.4 && soon < 0.7 && later > 0.9, "turned down, the bars drop, and after a while they fill the panel again (" + Math.Round(soon * 100) + "%, then " + Math.Round(later * 100) + "%)");
            ear = new SoundBars();
            var all32 = hear(0, 0.3, 32, 0.6);
            Check(all32.Count(x => x > 0.4) >= 28, "noise with every pitch in it lifts them all alike (" + all32.Count(x => x > 0.4) + " of 32, the lowest " + Math.Round(all32.Min() * 100) + "%)");
            var nothing = hear(1000, 0, 40, 0.3);
            Check(nothing.Length == 40 && nothing.All(x => x < 0.02), "silence: they lie flat");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 200; i++) ear.Levels(40, clock);
            double each = sw.Elapsed.TotalMilliseconds / 200;
            Check(each < 2, "working them out takes " + each.ToString("0.00", CultureInfo.InvariantCulture) + " ms, 30 times a second");
            // it listens to the player on its own, or to everything when that stays silent
            var t = DateTime.UtcNow.AddSeconds(100);
            var fresh = new SoundBars();
            string said = string.Join(" ", new[] { 0.0, 4, 6, 40, 67, 71, 73 }.Select(s => fresh.Alone("player", t.AddSeconds(s)) ? "one" : "all"));
            Check(said == "one one all all one one all" && fresh.Alone("other", t.AddSeconds(74)), "a player that stays silent on its own: it listens to everything for a minute, then tries again (" + said + ")");
            // moving: up fast, down slowly, and still once there's nothing
            Ui(() =>
            {
                var v = new BarsVisual(Colors.Cyan, MusicPanel.Names);
                var full = Enumerable.Repeat(1.0, v.Count).ToArray(); var none = new double[v.Count];
                bool still = v.Still;
                for (int i = 0; i < 4; i++) v.Step(full, 0.033);
                double up = v.Now[0];
                v.Step(none, 0.033);
                double down = v.Now[0];
                int steps = 0;
                while (!v.Still && steps < 300) { v.Step(none, 0.033); steps++; }
                Check(still && up > 0.9 && down > 0.8 && v.Still && steps > 10 && steps < 90, "the bars jump up, fall back by themselves and then lie still (" + Math.Round(steps * 0.033, 1) + " s)");
            });
            var keepSource = MusicMonitor.TestSource;
            MusicMonitor.TestSource = () => null;
            try
            {
                var test = new SoundBars();
                var bars = test.Read(new SongInfo { Title = "One", Playing = true }, 40);
                Check(bars.Any(x => x > 0.2) && test.Read(null, 40).All(x => x == 0) && !test.Listening, "with a made-up song it makes the bars up, and doesn't listen");
            }
            finally { MusicMonitor.TestSource = keepSource; }
            Check(new SoundBars().Read(null, 40).All(x => x == 0) && !new SoundBars().Listening, "no song: nothing listens");
        }

        /// <summary>For real: two programs play a soft tone, and it only hears the one that's the player.</summary>
        static void VisualizerLive()
        {
            if (!AudioRouting.Supported) { Say("  not on this Windows"); return; }
            string log = Path.Combine(dir, "bars-pid"), wav = Path.Combine(dir, "bars-tone.wav");
            try { File.Delete(log); } catch { }
            File.WriteAllBytes(wav, Tone(7, 500, Amp));
            string ps = "[IO.File]::WriteAllText('" + log + "', $PID); (New-Object Media.SoundPlayer '" + wav + "').PlaySync()";
            var psi = new ProcessStartInfo("cmd.exe", "/c start \"\" /b powershell -NoProfile -WindowStyle Hidden -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(ps))) { UseShellExecute = false, CreateNoWindow = true };
            Process.Start(psi).WaitForExit(5000);
            int pid = 0;
            if (!WaitFor(() => { try { pid = int.Parse(File.ReadAllText(log)); } catch { } return pid != 0; }, 8000)) { Check(false, "the test program starts"); return; }
            var own = new System.Media.SoundPlayer(new MemoryStream(Tone(7, 4000, Amp)));
            own.Load(); own.Play();
            var ear = new SoundBars { Find = exe => exe == "player" ? pid : 0 };
            var song = new SongInfo { Title = "One", Exe = "player", Playing = true };
            var sum = new double[40];
            var cpu = Process.GetCurrentProcess().TotalProcessorTime;
            var sw = Stopwatch.StartNew();
            double first = -1; int reads = 0;
            while (sw.ElapsedMilliseconds < 3500)
            {
                var v = ear.Read(song, 40);
                if (first < 0 && v.Max() > 0.3) first = sw.Elapsed.TotalSeconds;
                if (sw.ElapsedMilliseconds > 1800) { reads++; for (int i = 0; i < 40; i++) sum[i] += v[i]; }
                Thread.Sleep(33);
            }
            double used = (Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalSeconds / sw.Elapsed.TotalSeconds * 100;
            own.Stop();
            Func<double, int> bar = hz => (int)(40 * Math.Log(hz / 45) / Math.Log(15000 / 45.0));
            double player = sum[bar(500)] / reads, other = sum[bar(4000)] / reads;
            Check(player > 0.8 && other < 0.25, "the visualizer hears the player (" + Math.Round(player * 100) + "%, from " + first.ToString("0.0", CultureInfo.InvariantCulture) + " s on) and not the other program (" + Math.Round(other * 100) + "%)");
            Say("    it takes " + used.ToString("0.0", CultureInfo.InvariantCulture) + "% of one processor core");
            bool was = ear.Listening;
            Check(was && WaitFor(() => { ear.Read(null, 40); return !ear.Listening; }, 6000), "with nothing playing it stops listening");
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool QueryProcessCycleTime(IntPtr process, out ulong cycles);
        static ulong Cycles() { ulong c; QueryProcessCycleTime((IntPtr)(-1), out c); return c; }
        static double cyclesPerSecond;

        /// <summary>How much of one processor core this program uses over a while, in percent. Counted in processor cycles:
        /// Windows' own clock only goes in steps of 16 ms, far too coarse for something this small.</summary>
        static double CoreUse(int ms)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (cyclesPerSecond == 0)
            {
                ulong a = Cycles();
                while (sw.ElapsedMilliseconds < 120) { }
                cyclesPerSecond = (Cycles() - a) / sw.Elapsed.TotalSeconds;
            }
            sw.Restart();
            ulong from = Cycles();
            Thread.Sleep(ms);
            return (Cycles() - from) / sw.Elapsed.TotalSeconds / cyclesPerSecond * 100;
        }

        // ------------------------------------------------------------ the Music page, with a made-up song
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr WindowFromPoint(ScreenAt p);
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] struct ScreenAt { public int X, Y; }

        /// <summary>The keys of the player on your screen: they take a click, everything round them lets it through to the game.</summary>
        static void PlayerKeys(Overlays ov)
        {
            var did = new List<string>();
            var controlWas = MusicMonitor.TestControl;
            MusicMonitor.TestControl = did.Add;
            Point? at = null;
            Pointer.Test = () => at;
            try
            {
                foreach (string look in new[] { MusicPanel.Names, MusicPanel.Shine })
                {
                    Ui(() => { ov.SetMusicLook(look); ov.ApplyMusic(); });
                    WaitFor(() => { bool on = false; Ui(() => on = ov.MusicPanelOf(Overlays.SongId).Opacity > 0); return on; }, 3000);
                    Ui(() =>
                    {
                        var win = ov.WindowOf(Overlays.SongId);
                        var song = (SongVisual)ov.MusicPanelOf(Overlays.SongId);
                        win.UpdateLayout();
                        Func<System.Windows.Controls.Button, Point> middle = b => b.PointToScreen(new Point(b.ActualWidth / 2, b.ActualHeight / 2));
                        Func<Point?, bool> takes = p => { at = p; win.Feel(); return !win.ClickThrough; };
                        var could = song.Buttons.Where(b => b.IsEnabled).ToList();
                        var stuck = could.Where(b => !takes(middle(b)) || takes(null)).Select(b => (string)b.Tag).ToList();
                        bool cover = takes(win.PointToScreen(new Point(win.ActualWidth * 0.5, win.ActualHeight * 0.12)));
                        bool away = takes(win.PointToScreen(new Point(-300, -300)));
                        Check(could.Count >= 5 && stuck.Count == 0 && !cover && !away, look + ": the player's " + could.Count + " keys on your screen take a click; the rest of it doesn't, and nothing does while a game hides the pointer" + (stuck.Count > 0 ? ": " + string.Join(", ", stuck) : ""));

                        foreach (string k in new[] { "previous", "toggle", "next" }) song.KeyOf(k).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                        Check(string.Join(" ", did) == "previous toggle next", "previous, pause and next do that (" + string.Join(" ", did) + ")");
                        did.Clear();
                        // the time bar
                        var bar = song.Seek;
                        Func<double, Point> along = part => bar.PointToScreen(new Point(SeekBar.Edge + (bar.ActualWidth - 2 * SeekBar.Edge) * part, bar.ActualHeight / 2));
                        bool grabs = takes(along(0.02)) && takes(along(0.5)) && takes(along(0.98)) && !takes(null);
                        double wide = bar.Width - 2 * SeekBar.Edge;
                        bar.Press(SeekBar.Edge + wide * 0.2); bar.Drag(SeekBar.Edge + wide * 0.75);
                        bool notYet = did.Count == 0 && bar.Held;
                        bar.Drop();
                        Check(grabs && notYet && string.Join(" ", did) == "seek 150.0", look + ": the time bar on your screen can be dragged, and letting go jumps there once (" + string.Join(" ", did) + " of 200 s)");
                        did.Clear();
                        Action<string> press = k => song.KeyOf(k).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                        press("bars"); press("lyrics");
                        bool off = !ov.IsOn(Overlays.BarsId) && !ov.IsOn(Overlays.LyricsId) && ov.WindowOf(Overlays.SongId) == win;
                        press("bars"); press("lyrics");
                        Check(off && ov.IsOn(Overlays.BarsId) && ov.IsOn(Overlays.LyricsId) && did.Count == 0, "the other two put the visualizer and the lyrics away and back");
                        win.SetEditing(true);
                        bool grab = !win.ClickThrough; takes(null); grab &= !win.ClickThrough;
                        win.SetEditing(false);
                        Check(grab && win.ClickThrough, "while you arrange them, all of it can be grabbed as before");
                    });
                }
                // Windows itself: a tiny button you can hardly see, on the screen for a moment
                OverlayWindow tiny = null;
                int clicks = 0;
                System.Windows.Controls.Button b2 = null;
                Ui(() =>
                {
                    b2 = new System.Windows.Controls.Button { Style = UI.S("BareBtn"), Width = 24, Height = 24, Focusable = false, Background = new SolidColorBrush(Color.FromArgb(3, 128, 128, 128)) };
                    b2.Click += (s, e) => clicks++;
                    tiny = new OverlayWindow("test", b2, 1, () => new OverlayPlace(0, 0, 0.01), p => { });
                    tiny.LetClick(() => new[] { b2 });
                    tiny.Show();
                    var screen = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                    tiny.Width = tiny.Height = 24; tiny.Left = 60 / OverlayScreen.Scale; tiny.Top = (screen.Height / 2) / OverlayScreen.Scale;
                    tiny.UpdateLayout();
                });
                Pump(0.15);
                try
                {
                    bool ours = false, still = true, calm = false;
                    IntPtr front = Native.GetForegroundWindow();
                    Ui(() =>
                    {
                        var key = b2.PointToScreen(new Point(12, 12));
                        var spot = new ScreenAt { X = (int)key.X, Y = (int)key.Y };
                        at = null; tiny.Feel(); still = WindowFromPoint(spot) == tiny.Handle;
                        at = key; tiny.Feel(); ours = WindowFromPoint(spot) == tiny.Handle;
                        calm = SendMessage(tiny.Handle, 0x0021, IntPtr.Zero, (IntPtr)(0x0201 << 16 | 1)) == (IntPtr)3;
                        IntPtr inside = (IntPtr)(12 << 16 | 12);
                        SendMessage(tiny.Handle, 0x0200, IntPtr.Zero, inside);
                        SendMessage(tiny.Handle, 0x0201, (IntPtr)1, inside);
                        SendMessage(tiny.Handle, 0x0202, IntPtr.Zero, inside);
                    });
                    Pump(0.1);
                    Check(ours && !still, "Windows hands a click on a key to the player only while the pointer is on it (" + ours + ", " + still + ")");
                    Check(calm && Native.GetForegroundWindow() == front, "and the click leaves your game in front, with the keyboard");
                    Say("    clicks that got to the button: " + clicks);
                }
                finally { Ui(() => tiny.Close()); }
            }
            finally { Pointer.Test = null; MusicMonitor.TestControl = controlWas; }
        }
        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        static void MusicPageTest(Core core)
        {
            string[] dark = { "#5117A0", "#000000", "#0000FF", "#400000", "#7A0000", "#123456" }, fine = { "#5AB4FF", "#7BCCFF", "#FF8A4C", "#FFFFFF" };
            Func<string, string> readable = c => "#" + MusicPanel.Words(Ink.Hex(c)).ToString().Substring(3);
            Check(dark.All(c => Contrast(readable(c), "#1E1E1E") >= 4.5) && fine.All(c => readable(c) == c),
                "the line being sung can be read in any colour, and a light one stays as it is: " + string.Join(", ", dark.Select(c => c + " > " + readable(c)).ToArray()));

            var S = core.S;
            string[] keep = { S.SourceOrder, S.SourceLocks, S.Covers, S.LookSet, S.OverlayPresets, S.MusicLook, S.SongAt, S.LyricsAt, S.BarsAt };
            bool[] keepOn = { S.InputOverlay, S.HandCam, S.StatsOverlay, S.SongOverlay, S.LyricsOverlay, S.KeyboardOverlay, S.WasdOverlay, S.MouseOverlay, S.BarsOverlay, S.LyricsOn };
            var ovWas = core.Overlays; var crossWas = core.Crosshair; var musicWas = core.Music; var boundsWas = OverlayScreen.Bounds;
            MainWindow w = null;
            SongInfo now = new SongInfo { App = "Spotify", Title = "Paper Lanterns", Artist = "The Night Shift", Length = TimeSpan.FromSeconds(200), Position = TimeSpan.FromSeconds(43), Playing = false };
            MusicMonitor.TestSource = () => now == null ? null : now.Copy();
            MusicMonitor.TestLyrics = x => new Lyrics { Lines = Lyrics.ParseLrc(Core.SampleLrc) };
            try
            {
                Overlays ov = null;
                Ui(() =>
                {
                    S.InputOverlay = S.HandCam = S.StatsOverlay = S.SongOverlay = S.BarsOverlay = S.LyricsOverlay = S.KeyboardOverlay = S.WasdOverlay = S.MouseOverlay = false;
                    S.Covers = S.LookSet = S.SourceOrder = S.SourceLocks = S.OverlayPresets = S.SongAt = S.BarsAt = S.LyricsAt = ""; S.MusicLook = MusicPanel.Names; S.LyricsOn = true;
                    core.Overlays = ov = new Overlays(core) { Live = false };
                    core.Crosshair = new Crosshairs(core) { Live = false };
                    core.Music = new MusicMonitor(core);
                    w = new MainWindow(core) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, Width = 1194, Height = 770, ShowActivated = false, ShowInTaskbar = false };
                    w.Show();
                    w.Navigate("music");
                    w.UpdateLayout();
                });
                WaitFor(() => core.Music.Song != null && core.Music.Lyrics != null, 5000);
                Ui(() =>
                {
                    w.Panels.Step(true);
                    Check(w.Panels.Song.TitleText == "Paper Lanterns" && w.Panels.Lyrics.Line == "Every wave a way to mend" && !w.Panels.Example, "the Music page has the song and the line being sung (" + w.Panels.Song.TitleText + ", \"" + w.Panels.Lyrics.Line + "\")");
                    Action<string> press = k => { w.Panels.Song.KeyOf(k).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); w.UpdateLayout(); };
                    press("bars"); bool bars = S.BarsOverlay && w.Panels.Song.IsLit("bars");
                    press("lyrics"); bool words = S.LyricsOverlay && w.Panels.Song.IsLit("lyrics");
                    press("bars");
                    Check(bars && words && !S.BarsOverlay && !w.Panels.Song.IsLit("bars") && S.LyricsOverlay, "its visualizer and lyrics keys put those on your screen and take them off");
                    w.Hide(); bool rests = !w.Panels.Running;
                    w.Show(); w.UpdateLayout();
                    Check(rests && w.Panels.Running, "with the window hidden they stand still, and go on when it's back");
                    var first = w.Panels;
                    ov.SetMusicLook(MusicPanel.Shine);
                    w.Navigate("music"); w.UpdateLayout();
                    Check(w.Panels != first && w.Panels.Width == MusicPanel.SizeOf(Overlays.LyricsId, MusicPanel.Shine).Width, "the other look is there at once");
                });

                // ---- a song without lyrics: it says so, and that's all
                {
                    MusicMonitor.TestLyrics = x => null;
                    now = new SongInfo { App = "BraveBeta", Title = "Made Up - Some & Song (Prod Xy)", Artist = "An Uploader", Length = TimeSpan.FromSeconds(130), Playing = false };
                    WaitFor(() => core.Music.LyricsStatus.StartsWith(LyricsSource.NotThere), 5000);
                    Ui(() =>
                    {
                        w.UpdateLayout();
                        Check(core.Music.LyricsStatus.StartsWith(LyricsSource.NotThere) && !Under<System.Windows.Controls.Button>(w).Any(b => b.IsVisible && ((b.ToolTip as string ?? "") + string.Join(" ", Under<System.Windows.Controls.TextBlock>(b).Select(t => t.Text).ToArray())).Contains("Genius")),
                            "a song without lyrics only says so, without a button (" + core.Music.LyricsStatus + ")");
                    });
                    Func<bool> guess = () => { bool on = false; Ui(() => on = Under<System.Windows.Controls.TextBlock>(w).Any(t => t.IsVisible && t.Text.Contains("it's a guess"))); return on; };
                    bool sure = !guess();
                    MusicMonitor.TestLyrics = x => new Lyrics { Lines = Lyrics.Spread("One made-up line\nAnother made-up line", x.Length), Guessed = true };
                    now = new SongInfo { App = "Spotify", Title = "Words Only", Artist = "The Night Shift", Length = TimeSpan.FromSeconds(200), Playing = false };
                    WaitFor(guess, 5000);
                    Check(sure && guess(), "words that came without times are shown, and the page says the timing is a guess");
                    MusicMonitor.TestLyrics = x => new Lyrics { Lines = Lyrics.ParseLrc(Core.SampleLrc) };
                    now = new SongInfo { App = "Spotify", Title = "Another One", Artist = "The Night Shift", Length = TimeSpan.FromSeconds(200), Playing = false };
                    WaitFor(() => !guess(), 5000);
                    Check(!guess(), "and with times it doesn't");
                }
                now = null;
                WaitFor(() => core.Music.Song == null, 5000);
                Ui(() =>
                {
                    w.Panels.Step(true);
                    Check(w.Panels.Song.TitleText == "Nothing's playing" && !w.Panels.Song.KeyOf("toggle").IsEnabled && w.Panels.Bars.Now.All(x => x < 0.01), "with nothing playing it says so");
                    w.OpenKind(Overlays.BarsId); w.UpdateLayout();
                    Check(w.OverlayView == Overlays.MusicKind && w.SelectedSource == Overlays.BarsId, "one card on the Overlays page has all three");
                    w.OpenKind("cards");
                });

                // ---- the real windows, off to the side of your screen where nobody sees them
                Func<string, double> seen = id => ov.MusicPanelOf(id) == null ? -1 : ov.MusicPanelOf(id).Opacity;
                Func<string> all = () => string.Join(" ", Overlays.MusicIds.Select(id => seen(id) < 0 ? "none" : seen(id) > 0 ? "on" : "empty"));
                Ui(() =>
                {
                    OverlayScreen.Bounds = new Rect(-30000, 0, 1920, 1080);
                    S.MusicLook = MusicPanel.Names; S.SongAt = S.BarsAt = S.LyricsAt = "";
                    foreach (string id in Overlays.MusicIds) ov.SetOn(id, true);
                    ov.ApplyMusic();
                });
                Thread.Sleep(1300);
                Ui(() => Check(all() == "empty empty empty" && ov.MusicPace > 100, "on your screen: three panels, empty while nothing plays (" + all() + ", every " + ov.MusicPace + " ms)"));
                now = new SongInfo { App = "Spotify", Title = "Paper Lanterns", Artist = "The Night Shift", Length = TimeSpan.FromSeconds(200), Position = TimeSpan.FromSeconds(42.2), PositionAt = DateTime.UtcNow, Playing = true, CanSeek = true };
                WaitFor(() => { string s = ""; Ui(() => s = all()); return s == "on on on"; }, 5000);
                string sung = ""; Ui(() => sung = ((LyricsVisual)ov.MusicPanelOf(Overlays.LyricsId)).Line);
                Func<double> uses = () => { Thread.Sleep(400); return CoreUse(1800); };
                Ui(() => w.Hide());      // as it is while you play
                uses();
                double used = uses();
                Ui(() => { ov.SetOn(Overlays.BarsId, false); ov.ApplyMusic(); });
                double two = uses();
                Ui(() => { foreach (string id in Overlays.MusicIds) ov.SetOn(id, false); ov.ApplyMusic(); });
                double none = uses();
                Ui(() => { foreach (string id in Overlays.MusicIds) ov.SetOn(id, true); ov.ApplyMusic(); w.Show(); });
                Thread.Sleep(300);
                Ui(() =>
                {
                    var at = Overlays.MusicIds.Select(ov.WindowOf).Select(x => new Rect(x.Left, x.Top, x.Width, x.Height)).ToList();
                    bool under = at[1].Top > at[0].Bottom && at[2].Top > at[1].Bottom && at.All(r => Math.Abs(r.Left - at[0].Left) < 1);
                    Check(all() == "on on on" && ov.MusicPace < 40 && under && ((SongVisual)ov.MusicPanelOf(Overlays.SongId)).TitleText == "Paper Lanterns" && sung == "Every wave a way to mend" && ((BarsVisual)ov.MusicPanelOf(Overlays.BarsId)).Now.Any(x => x > 0.2),
                        "a song starts: all three show it, under each other, the bars 30 times a second (" + all() + ", every " + ov.MusicPace + " ms)");
                    Say("    of one processor core: all three " + used.ToString("0.0", CultureInfo.InvariantCulture) + "%, without the bars " + two.ToString("0.0", CultureInfo.InvariantCulture) + "%, none " + none.ToString("0.0", CultureInfo.InvariantCulture) + "%");
                    ov.SetMusicLook(MusicPanel.Shine); ov.ApplyMusic();
                    Check(ov.MusicPanelOf(Overlays.BarsId).Width == MusicPanel.SizeOf(Overlays.BarsId, MusicPanel.Shine).Width && all() == "on on on", "the other look: the windows change with it at once");
                });
                PlayerKeys(ov);
                Ui(() =>
                {
                    ov.SetOn(Overlays.BarsId, false); ov.ApplyMusic();
                    Check(all() == "on none on", "one taken off: the other two stay (" + all() + ")");
                });
                WaitFor(() => { bool slow = false; Ui(() => slow = ov.MusicPace > 100); return slow; }, 2000);
                Ui(() =>
                {
                    Check(ov.MusicPace > 100, "without the bars it's drawn 8 times a second");
                    ov.SetOn(Overlays.SongId, false); ov.SetOn(Overlays.LyricsId, false); ov.ApplyMusic();
                    Check(all() == "none none none" && ov.MusicPace == 0, "all off: nothing left running");
                });
                now = null;
                Thread.Sleep(1300);
                Check(!core.Music.Running && !core.Sound.Listening, "off that page, nothing looks at what's playing any more");
            }
            finally
            {
                Ui(() => { if (w != null) w.Close(); foreach (string id in Overlays.MusicIds) core.Overlays.SetOn(id, false); core.Overlays.ApplyMusic(); OverlayScreen.Bounds = boundsWas; core.Overlays = ovWas; core.Crosshair = crossWas; core.Music = musicWas; });
                MusicMonitor.TestSource = null; MusicMonitor.TestLyrics = null;
                S.SourceOrder = keep[0]; S.SourceLocks = keep[1]; S.Covers = keep[2]; S.LookSet = keep[3]; S.OverlayPresets = keep[4]; S.MusicLook = keep[5]; S.SongAt = keep[6]; S.LyricsAt = keep[7]; S.BarsAt = keep[8];
                S.InputOverlay = keepOn[0]; S.HandCam = keepOn[1]; S.StatsOverlay = keepOn[2]; S.SongOverlay = keepOn[3]; S.LyricsOverlay = keepOn[4]; S.KeyboardOverlay = keepOn[5]; S.WasdOverlay = keepOn[6]; S.MouseOverlay = keepOn[7]; S.BarsOverlay = keepOn[8]; S.LyricsOn = keepOn[9];
            }
        }

        // ------------------------------------------------------------ keyboard, WASD and mouse on their own
        static void PiecesTest(Core core)
        {
            Ui(() =>
            {
                var both = new InputVisual(true, true, Colors.Cyan, null);
                var keys = new InputVisual("full", false, Colors.Cyan, null);
                var wasd = new InputVisual("wasd", false, Colors.Cyan, null);
                var mouse = new InputVisual(null, true, Colors.Cyan, null);
                Check(keys.KeyCount == both.KeyCount && wasd.KeyCount == 5 && mouse.KeyCount == 0, "the keys piece has all " + keys.KeyCount + " keys, WASD has 5, the mouse none");
                Check(wasd.Width < keys.Width && wasd.Height < keys.Height && Math.Abs(mouse.Height - both.Height) < 0.5 && keys.Width + mouse.Width < both.Width + 1,
                    "sizes: keys " + Math.Round(keys.Width) + "×" + Math.Round(keys.Height) + ", WASD " + Math.Round(wasd.Width) + "×" + Math.Round(wasd.Height) + ", mouse " + Math.Round(mouse.Width) + "×" + Math.Round(mouse.Height));
                var hub = new InputHub { Views = new List<IInputView> { both, keys, wasd, mouse } };
                var raw = new RawInput { Key = hub.Key, Button = hub.Button, Wheel = hub.Wheel };
                raw.Feed(RawKey(0x11, 0, 0x57));   // W down
                Check(both.KeyLevel(0x57) == 1 && keys.KeyLevel(0x57) == 1 && wasd.KeyLevel(0x57) == 1 && mouse.KeyLevel(0x57) == -1, "one W press lights W on every piece that has it");
                raw.Feed(RawKey(0x10, 0, 0x51));   // Q down
                Check(keys.KeyLevel(0x51) == 1 && wasd.KeyLevel(0x51) == -1, "Q only where there's a Q");
                raw.Feed(RawKey(0x39, 0, 0x20));   // space down
                Check(wasd.KeyLevel(0x20) == 1, "space lights on WASD");
                raw.Feed(RawMouse(0x0001, 0));     // left button down
                Check(both.ButtonLevel(0) == 1 && mouse.ButtonLevel(0) == 1 && keys.ButtonLevel(0) == -1 && wasd.ButtonLevel(0) == -1, "a click lights the mouse pieces only");
                raw.Feed(RawMouse(0x0400, 120));   // the wheel: no mouse, nothing happens
                Check(true, "the wheel on pieces without a mouse does nothing (no error)");
            });

            // the list of sources (made-up settings, put back afterwards)
            var S = core.S;
            string[] keep = { S.SourceOrder, S.SourceLocks, S.Covers, S.LookSet, S.KeyboardPlace, S.WasdPlace, S.MousePlace, S.OverlayPresets };
            bool[] keepOn = { S.InputOverlay, S.HandCam, S.StatsOverlay, S.KeyboardOverlay, S.WasdOverlay, S.MouseOverlay };
            try
            {
                Ui(() =>
                {
                    var ov = new Overlays(core) { Live = false };
                    S.InputOverlay = true; S.HandCam = false; S.StatsOverlay = false; S.KeyboardOverlay = false; S.WasdOverlay = false; S.MouseOverlay = false;
                    S.Covers = ""; S.LookSet = ""; S.SourceOrder = "input"; S.SourceLocks = ""; S.KeyboardPlace = S.WasdPlace = S.MousePlace = ""; S.OverlayPresets = "";
                    Func<string> order = () => string.Join(" ", ov.Order());
                    ov.Add(Overlays.KeysId); ov.Add(Overlays.WasdId); ov.Add(Overlays.MouseId);
                    Check(order() == "mouse wasd keys input" && S.KeyboardOverlay && S.WasdOverlay && S.MouseOverlay, "each piece is its own source (" + order() + ")");
                    Check(ov.NameOf(Overlays.KeysId) == "Keyboard" && ov.NameOf(Overlays.WasdId) == "WASD" && ov.NameOf(Overlays.MouseId) == "Mouse", "called Keyboard, WASD and Mouse");
                    var place = new OverlayPlace(0.5, 0.5, 0.1);
                    ov.SetPlace(Overlays.WasdId, place);
                    Check(S.WasdPlace == place.ToString() && S.KeyboardPlace == "" && ov.PlaceOf(Overlays.KeysId).ToString() == Overlays.DefaultPiece(Overlays.KeysId).ToString(), "each has a place of its own");
                    ov.SetOn(Overlays.KeysId, false);
                    Check(!S.KeyboardOverlay && order() == "mouse wasd keys input", "hidden, it stays on the list");
                    ov.Remove(Overlays.MouseId);
                    Check(!S.MouseOverlay && order() == "wasd keys input", "removed, it's gone");
                });
            }
            finally
            {
                S.SourceOrder = keep[0]; S.SourceLocks = keep[1]; S.Covers = keep[2]; S.LookSet = keep[3]; S.KeyboardPlace = keep[4]; S.WasdPlace = keep[5]; S.MousePlace = keep[6]; S.OverlayPresets = keep[7];
                S.InputOverlay = keepOn[0]; S.HandCam = keepOn[1]; S.StatsOverlay = keepOn[2]; S.KeyboardOverlay = keepOn[3]; S.WasdOverlay = keepOn[4]; S.MouseOverlay = keepOn[5];
            }
        }

        // ------------------------------------------------------------ the performance overlay
        static void StatsTest(Core core)
        {
            var held = new StatsMonitor.Held();
            string shown = string.Join(" ", new double[] { -1, 7, -1, 0, -1, -1, -1, -1, -1, 5 }.Select(v => held.Take(v).ToString("0")));
            Check(shown == "-1 7 7 0 0 0 0 -1 -1 5", "a second without a reading keeps the last number, three at most (" + shown + ")");
            var S = core.S;
            var d = Displays.Resolve(S.Display);
            var proc = Process.GetCurrentProcess();
            var mon = new StatsMonitor(d.OutputIndex) { PingHost = "127.0.0.1" };   // this PC only: nothing goes out
            try
            {
                proc.Refresh();
                var cpu0 = proc.TotalProcessorTime;
                var sw = Stopwatch.StartNew();
                mon.Start();
                Thread.Sleep(3600);
                var r = mon.Read();
                Check(r.Cpu >= 0 && r.Cpu <= 100, "processor use reads (" + r.Cpu.ToString("0.0") + " %)");
                Check(r.RamGb > 0.3 && r.RamGb < r.RamTotalGb, "memory in use reads (" + r.RamGb.ToString("0.0") + " of " + r.RamTotalGb.ToString("0.0") + " GB)");
                Check(r.Gpu >= 0 && r.Gpu <= 100, "graphics card use reads (" + r.Gpu.ToString("0.0") + " %)");
                Check(r.VramGb > 0 && r.VramGb < 128, "graphics memory in use reads (" + r.VramGb.ToString("0.00") + " GB)");
                Check(r.Fps >= 0 && r.Fps < 1000 && mon.FpsProblem.Length == 0, "frames on the screen are counted (" + r.Fps.ToString("0.0") + " fps" + (mon.FpsProblem.Length > 0 ? ", " + mon.FpsProblem : "") + ")");
                Check(r.PingMs >= 0 && r.PingMs < 50 && !r.PingLost, "a ping to this PC answers (" + r.PingMs + " ms)");
                mon.PingHost = "";
                Thread.Sleep(1300);
                r = mon.Read();
                Check(r.PingMs == -1 && !r.PingLost, "no address: no pings, a dash");
                Say("  (getting started took " + mon.MainCpu.TotalMilliseconds.ToString("0") + " ms for the counters, " + mon.FramesCpu.TotalMilliseconds.ToString("0") + " ms for FPS, " + mon.PingCpu.TotalMilliseconds.ToString("0") + " ms for ping)");

                // the graphics card's query is made again every 10 s (to see games that start later): no gaps.
                // What it costs once it's running, over those 12 s, part by part:
                TimeSpan m0 = mon.MainCpu, f0 = mon.FramesCpu, p0 = mon.PingCpu;
                proc.Refresh();
                cpu0 = proc.TotalProcessorTime;
                sw.Restart();
                var seen = new List<double>();
                for (int i = 0; i < 12; i++) { Thread.Sleep(1000); seen.Add(mon.Read().Gpu); }
                Check(seen.All(g => g >= 0), "graphics card use keeps reading while its query is renewed (" + string.Join(" ", seen.Select(g => g.ToString("0"))) + ")");
                proc.Refresh();
                double secs = sw.Elapsed.TotalSeconds;
                double perSecond = (proc.TotalProcessorTime - cpu0).TotalMilliseconds / secs;
                Func<TimeSpan, TimeSpan, string> part = (a, b) => ((b - a).TotalMilliseconds / secs).ToString("0.0");
                Check(perSecond < 40, "it costs " + perSecond.ToString("0.0") + " ms of processor time a second, under 4 % of one core (counters " + part(m0, mon.MainCpu)
                    + ", FPS " + part(f0, mon.FramesCpu) + ", ping " + part(p0, mon.PingCpu) + ")");
            }
            finally { mon.Dispose(); }

            Ui(() =>
            {
                var v = new StatsVisual("fps,cpu,gpu,vram,ram,ping,time", false, true, Colors.Cyan);
                double w = v.Width, h = v.Height;
                var max = new StatsReading { Fps = 2400, Cpu = 100, Gpu = 100, VramGb = 99.94, RamGb = 512, PingMs = 4000 };
                Check(v.Fits(max) && v.Fits(new StatsReading()) && v.Fits(new StatsReading { PingLost = true }), "the biggest numbers fit their space, so the box never changes size");
                v.Show(new StatsReading { Fps = 143.6, Cpu = 23.4, Gpu = 87.5, VramGb = 5.43, RamGb = 11.26, PingMs = 18 });
                string got = string.Join(" ", v.Keys.Where(k => k != "time").Select(k => v.ValueText(k)));
                string point = (1.5).ToString("0.0").Substring(1, 1);
                Check(got == "144 23% 88% 5" + point + "4 GB 11" + point + "3 GB 18 ms", "numbers read as " + got);
                v.Show(max);
                Check(v.ValueText("fps") == "999" && v.ValueText("ram") == "512 GB" && v.ValueText("ping") == "999 ms", "very big numbers stop at 999 (" + v.ValueText("fps") + ", " + v.ValueText("ping") + ")");
                v.Show(new StatsReading { PingLost = true });
                Check(v.ValueText("fps") == "—" && v.ValueText("ping") == "Lost", "what Sovereign can't tell is a dash, and a ping with no answer says Lost");
                v.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Check(v.DesiredSize.Width <= w + 0.5 && v.DesiredSize.Height <= h + 0.5, "its size stays " + Math.Round(w) + "×" + Math.Round(h));
                Check(string.Join(",", StatsVisual.Parse("ram, bogus,fps")) == "fps,ram", "it shows them in its own order and skips names it doesn't know");
                var list = new StatsVisual("fps,cpu,gpu,ram", true, false, Colors.Cyan);
                Check(list.Height > list.Width * 0.5 && w > h * 4, "in a list it's tall, in a row it's wide (" + Math.Round(list.Width) + "×" + Math.Round(list.Height) + ")");
            });

            // the plain look, and what happens to the overlay you had
            Ui(() =>
            {
                var v = new StatsVisual("fps,cpu,gpu", Colors.White);
                double w = v.Width, h = v.Height;
                Func<string> line = () => string.Join(" ", ((System.Windows.Controls.StackPanel)v.Child).Children.OfType<System.Windows.Controls.TextBlock>().Select(t => t.Text));
                Check(line() == "FPS N/A GPU N/A CPU N/A", "plain, before there are any numbers: " + line());
                v.Show(new StatsReading { Fps = 143.6, Cpu = 23.4, Gpu = 1.2 });
                Check(line() == "FPS 144 GPU 1% CPU 23%", "plain, one line: " + line());
                var biggest = new StatsReading { Fps = 2400, Cpu = 100, Gpu = 100, VramGb = 99.94, RamGb = 512, PingMs = 4000 };
                var full = new StatsVisual("fps,cpu,gpu,vram,ram,ping,time", Colors.White);
                Check(full.Fits(biggest) && full.Fits(new StatsReading()) && full.Fits(new StatsReading { PingLost = true }) && v.Width == w, "nothing in it moves as the numbers change");
                // is there really nothing behind it? every pixel is the white text or its black edge
                v.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); v.Arrange(new Rect(0, 0, w, h)); v.UpdateLayout();
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(v);
                var px = new byte[(int)w * (int)h * 4];
                rtb.CopyPixels(px, (int)w * 4, 0);
                int clear = 0, grey = 0;
                for (int i = 0; i < px.Length; i += 4) { if (px[i + 3] == 0) clear++; if (Math.Abs(px[i] - px[i + 1]) < 3 && Math.Abs(px[i + 1] - px[i + 2]) < 3) grey++; }
                double seeThrough = clear * 400.0 / px.Length;
                Check(v.Background == null && v.BorderThickness == new Thickness(0) && seeThrough > 40 && grey == px.Length / 4, "there's nothing behind it (" + seeThrough.ToString("0") + "% of it is clear), and it's all white and grey");
                double box = new StatsVisual("fps,cpu,gpu,ram", false, true, Colors.White).Width;
                Check(Math.Abs(w / box - StatsVisual.PlainToBox) < 0.03, "it's " + (w / box).ToString("0.000") + " as wide as the box was (" + w + " and " + box + ")");

                var fresh = AppSettings.Read(new string[0]);
                Check(fresh.StatsLook == "plain" && fresh.StatsShow == "fps,cpu,gpu", "a new copy of Sovereign starts with it");
                var s1 = AppSettings.Read(new[] { "StatsShow=fps,cpu,gpu,ram", "StatsLayout=row", "StatsPlate=True", "StatsPlace=0.012,0.0565,0.2063" });
                Check(s1.StatsLook == "plain" && s1.StatsShow == "fps,cpu,gpu" && s1.StatsPlace == "0.012,0.0565,0.1547", "the overlay as it came turns plain, where it was: " + s1.StatsShow + " at " + s1.StatsPlace);
                s1.Normalize();
                Check(s1.StatsPlace == "0.012,0.0565,0.1547", "only once");
                var s2 = AppSettings.Read(new[] { "StatsShow=fps,cpu,gpu,ram", "StatsLayout=list", "StatsPlate=True", "StatsPlace=0.1,0.1,0.1" });
                var s3 = AppSettings.Read(new[] { "StatsShow=fps,ping", "StatsLayout=row", "StatsPlate=True" });
                var s4 = AppSettings.Read(new[] { "StatsShow=fps,cpu,gpu,ram", "StatsLayout=row", "StatsPlate=False" });
                Check(s2.StatsLook == "box" && s2.StatsLayout == "list" && s2.StatsPlace == "0.1,0.1,0.1" && s3.StatsLook == "box" && s3.StatsShow == "fps,ping" && s4.StatsLook == "box" && !s4.StatsPlate, "one you had changed stays as you had it");
                var s5 = new AppSettings(); s5.Normalize();
                Configs.Apply(s5, new Dictionary<string, string> { { "StatsLayout", "list" }, { "StatsPlate", "True" }, { "StatsShow", "fps,cpu" } });
                bool old = s5.StatsLook == "box" && s5.StatsLayout == "list";
                Configs.Apply(s5, new Dictionary<string, string> { { "StatsLook", "plain" }, { "StatsLayout", "list" } });
                Check(old && s5.StatsLook == "plain", "and so does one in an older config");
            });
            string[] keepLooks = { S.StatsLook, S.StatsShow, S.StatsPlace, S.StatsLayout };
            bool keepOne = S.OneColour, keepShown = S.StatsOverlay;
            try
            {
                Ui(() =>
                {
                    S.StatsLook = "plain"; S.OneColour = false; S.StatsShow = "fps,cpu,gpu";
                    Func<Color> label = () => ((SolidColorBrush)((System.Windows.Controls.StackPanel)StatsVisual.Of(S, Colors.Red).Child).Children.OfType<System.Windows.Controls.TextBlock>().First().Foreground).Color;
                    var white = label(); string sig = StatsVisual.SigOf(S, Colors.Red);
                    S.OneColour = true;
                    Check(white.R == white.G && white.G == white.B && label() == Colors.Red && StatsVisual.SigOf(S, Colors.Red) != sig, "it's white, until you pick one colour for all your overlays");
                });
            }
            finally { S.StatsLook = keepLooks[0]; S.StatsShow = keepLooks[1]; S.StatsPlace = keepLooks[2]; S.StatsLayout = keepLooks[3]; S.OneColour = keepOne; S.StatsOverlay = keepShown; }

            // the list of sources (made-up settings, put back afterwards)
            string[] keep = { S.SourceOrder, S.SourceLocks, S.Covers, S.LookSet, S.StatsPlace, S.OverlayPresets };
            bool keepStats = S.StatsOverlay, keepInput = S.InputOverlay, keepCam = S.HandCam;
            try
            {
                Ui(() =>
                {
                    var ov = new Overlays(core) { Live = false };
                    S.StatsOverlay = false; S.InputOverlay = true; S.HandCam = false; S.Covers = ""; S.LookSet = ""; S.SourceOrder = "input"; S.SourceLocks = ""; S.StatsPlace = ""; S.OverlayPresets = "";
                    Func<string> order = () => string.Join(" ", ov.Order());
                    ov.Add(Overlays.StatsId);
                    Check(order() == "stats input" && ov.IsOn(Overlays.StatsId) && S.StatsOverlay && ov.NameOf(Overlays.StatsId) == "Performance", "it's added on top of the list, showing, called Performance (" + order() + ")");
                    ov.SetOn(Overlays.StatsId, false);
                    Check(order() == "stats input" && !S.StatsOverlay, "hidden, it stays on the list");
                    var p = ov.PlaceOf(Overlays.StatsId);
                    Check(p.X < 0.05 && p.Y < 0.05 && p.W > 0.05 && p.W < 0.5, "it starts at the top left (" + p + ")");
                    ov.Remove(Overlays.StatsId);
                    Check(order() == "input" && !S.StatsOverlay, "removed, it's gone from the list");
                });
            }
            finally
            {
                S.SourceOrder = keep[0]; S.SourceLocks = keep[1]; S.Covers = keep[2]; S.LookSet = keep[3]; S.StatsPlace = keep[4]; S.OverlayPresets = keep[5];
                S.StatsOverlay = keepStats; S.InputOverlay = keepInput; S.HandCam = keepCam;
            }
        }

        /// <summary>FPS with something moving on your screen for a few seconds (only when asked for: only:stats-live).</summary>
        static void StatsLive(Core core)
        {
            var d = Displays.Resolve(core.S.Display);
            var mon = new StatsMonitor(d.OutputIndex);
            Window w = null;
            EventHandler tick = null;
            try
            {
                mon.Start();
                Ui(() =>
                {
                    OverlayScreen.Update(core.S.Display);
                    var box = new System.Windows.Shapes.Rectangle { Fill = Brushes.Black };
                    w = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Width = 120, Height = 120, Content = box, Title = "Sovereign FPS test", WindowStartupLocation = WindowStartupLocation.Manual };
                    w.Left = OverlayScreen.Bounds.Right - 140; w.Top = OverlayScreen.Bounds.Top + 20;
                    int n = 0;
                    tick = (s, e) => { n++; box.Fill = new SolidColorBrush(Color.FromRgb((byte)(n * 7), (byte)(n * 13), (byte)(n * 3))); };
                    System.Windows.Media.CompositionTarget.Rendering += tick;
                    w.Show();
                });
                Thread.Sleep(3500);
                var r = mon.Read();
                Check(r.Fps >= 20 && r.Fps < 1000, "with a box changing colour every frame it counts " + r.Fps.ToString("0.0") + " fps" + (mon.FpsProblem.Length > 0 ? " (" + mon.FpsProblem + ")" : ""));
            }
            finally
            {
                Ui(() =>
                {
                    if (tick != null) System.Windows.Media.CompositionTarget.Rendering -= tick;
                    if (w != null) w.Close();
                });
                mon.Dispose();
            }
        }

        // ------------------------------------------------------------ the colour set in Sources
        static void LookTest(Core core)
        {
            var S = core.S;
            var CI = CultureInfo.InvariantCulture;
            string[] keep = { S.LookSet, S.SourceOrder, S.SourceLocks, S.Covers, S.OverlayPresets };
            bool keepOn = S.LookOn, keepInput = S.InputOverlay, keepCam = S.HandCam;
            int keepStrength = S.LookStrength, keepTries = LookQueue.SwapTries, keepWait = LookQueue.SwapWaitMs;
            string lib = Path.Combine(dir, "look-sets"), realLib = ColorSets.Folder;
            try { if (Directory.Exists(lib)) Directory.Delete(lib, true); } catch { }
            ColorSets.Folder = lib;   // never touches your own colour sets
            try
            {
                string err;
                string warmFile = Path.Combine(dir, "Look warm.cube");
                Lut.Write(warmFile, 33, "Warm", (r, g, b) => new[] { Math.Min(1, r * 1.12 + 0.04), Math.Min(1, g * 1.02 + 0.01), b * 0.8 });
                var warm = ColorSets.Add(warmFile, out err);
                Check(warm != null, "a colour set to test with" + (err != null ? ": " + err : ""));
                if (warm == null) return;
                var lut = ColorSets.Load(warm, out err);

                // ---- the list (made-up settings, put back afterwards)
                var ov = new Overlays(core) { Live = false };
                S.Covers = CoverFiles.Format(new List<Cover> { new Cover { File = "a.png", Place = Overlays.DefaultCover, Opacity = 100, On = true } });
                S.InputOverlay = true; S.HandCam = false; S.SourceOrder = "input|cover:a.png"; S.SourceLocks = "";
                S.LookSet = ""; S.LookOn = false; S.OverlayPresets = ""; S.LookStrength = 100;
                Func<string> list = () => string.Join(" ", ov.Order());
                double st;
                Check(list() == "input cover:a.png" && LookQueue.Active(S, out st) == null, "no colour set until one is added (" + list() + ")");
                S.LookSet = warm.Name;
                ov.Add(Overlays.LookId);
                Check(list() == "input cover:a.png look" && S.LookOn, "added, it goes at the bottom and shows (" + list() + ")");
                Check(!S.SourceOrder.Contains("look"), "its place isn't saved: it's always last (" + S.SourceOrder + ")");
                Check(ov.NameOf(Overlays.LookId) == "Look warm" && ov.IsOn(Overlays.LookId), "it's called by its colour set's name (" + ov.NameOf(Overlays.LookId) + ")");
                Check(!ov.Move(Overlays.LookId, 1) && !ov.Move("cover:a.png", -1) && list() == "input cover:a.png look", "it can't move up, and nothing moves under it (" + list() + ")");
                ov.ToEdge("input", false);
                ov.ToEdge(Overlays.LookId, true);
                Check(list() == "cover:a.png input look", "sent to the back, an overlay stops just above it; it can't be brought to the front (" + list() + ")");
                Check(ov.WindowOf(Overlays.LookId) == null && !ov.IsLocked(Overlays.LookId), "it's nothing on your screen to move or lock");
                Check(LookQueue.Active(S, out st) != null && Math.Abs(st - 1) < 1e-9, "showing at 100 %, what you save gets it");
                ov.SetOn(Overlays.LookId, false);
                Check(!S.LookOn && LookQueue.Active(S, out st) == null && list().EndsWith(" look"), "hidden with its eye, it stays on the list and nothing gets it");
                ov.SetOn(Overlays.LookId, true);
                S.LookStrength = 0;
                Check(LookQueue.Active(S, out st) == null, "at 0 %, nothing gets it");
                S.LookStrength = 140; S.Normalize();
                Check(S.LookStrength == 100, "its strength stays between 0 and 100");
                S.LookSet = "Not there";
                Check(LookQueue.Active(S, out st) == null, "a colour set that's gone puts nothing on");
                S.LookSet = warm.Name;
                ov.Remove(Overlays.LookId);
                Check(list() == "cover:a.png input" && S.LookSet == "" && !S.LookOn && ColorSets.Find(warm.Name) != null, "removed, it's off the list and the colour set stays for the player (" + list() + ")");
                S.LookSet = warm.Name;
                ov.Add(Overlays.LookId);

                // ---- the live previews: one look-up a pixel, close to the exact look
                string src = Path.Combine(dir, "look-src.mp4"), o;
                int code = Engine.Run(Ff, "-hide_banner -loglevel error -y -f lavfi -i testsrc2=s=1280x720:r=30:d=2 -f lavfi -i sine=f=440:d=2 -f lavfi -i sine=f=660:d=2 -map 0 -map 1 -map 2 -c:v libx264 -pix_fmt yuv420p -c:a aac -shortest \"" + src + "\"", 60000, out o);
                if (code != 0 || !File.Exists(src)) { Check(false, "made a test clip: " + o.Trim()); return; }
                S.LookStrength = 60;
                LiveLook.Update(S);
                var wait = Stopwatch.StartNew();
                while ((LiveLook.Table == null || LiveLook.Busy) && wait.ElapsedMilliseconds < 15000) Thread.Sleep(10);
                var table = LiveLook.Table;
                Check(table != null, "the previews' table is made (" + wait.ElapsedMilliseconds + " ms)");
                if (table != null && lut != null)
                {
                    var rnd = new Random(7);
                    const int n = 1280 * 720;
                    var px = new int[n];
                    var exact = new byte[n * 3];
                    for (int i = 0; i < n; i++)
                    {
                        int b = rnd.Next(256), g = rnd.Next(256), r = rnd.Next(256);
                        px[i] = b | g << 8 | r << 16 | unchecked((int)0xFF000000);
                        exact[i * 3] = (byte)b; exact[i * 3 + 1] = (byte)g; exact[i * 3 + 2] = (byte)r;
                    }
                    lut.Apply(exact, n, 0.6);
                    var sw = Stopwatch.StartNew();
                    LiveLook.Apply(px, n, table);
                    double noisy = sw.Elapsed.TotalMilliseconds;
                    int worst = 0;
                    for (int i = 0; i < n; i++) for (int c = 0; c < 3; c++) worst = Math.Max(worst, Math.Abs(((px[i] >> (8 * c)) & 255) - exact[i * 3 + c]));
                    Check(worst <= 3, "every colour on the preview is within " + worst + " levels of the saved look");
                    // a real picture's colours sit close together, so it's quicker than random noise
                    byte[] frame = ColorSets.Frame(src, 1, 1280, 720);
                    if (frame != null)
                    {
                        for (int i = 0; i < n; i++) px[i] = frame[i * 3] | frame[i * 3 + 1] << 8 | frame[i * 3 + 2] << 16;
                        double best = double.MaxValue;
                        for (int k = 0; k < 5; k++) { sw.Restart(); LiveLook.Apply(px, n, table); best = Math.Min(best, sw.Elapsed.TotalMilliseconds); }
                        Check(best < 12, "a 1280 x 720 preview picture is coloured in " + best.ToString("0.0", CI) + " ms (random noise: " + noisy.ToString("0.0", CI) + " ms)");
                    }
                }
                S.LookOn = false; LiveLook.Update(S);
                Check(LiveLook.Table == null, "hidden, the previews show the picture as it is");
                S.LookOn = true;

                // ---- a saved clip: coloured, then swapped in under its own name, keeping the time it was saved
                string codec = Engine.EditCodec(core.Engine.EditPipelineId);
                string clip = Path.Combine(dir, "look-clip.mp4"), savedAs;
                File.Copy(src, clip, true);
                var when = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
                File.SetLastWriteTimeUtc(clip, when);
                var sw2 = Stopwatch.StartNew();
                bool ok = LookQueue.Recolour(clip, warm, 0.6, codec, false, 2, out savedAs, out err);
                Check(ok && savedAs == clip, "a 2 s clip is coloured in place (" + sw2.Elapsed.TotalSeconds.ToString("0.0", CI) + " s)" + (err.Length > 0 ? ": " + err : ""));
                Check(!File.Exists(clip + ".look") && !File.Exists(clip + ".look.part"), "nothing is left beside it");
                Check(File.GetLastWriteTimeUtc(clip) == when, "it keeps the time it was saved, so it stays in its place in Clips");
                Check(AudioStreams(clip) == 2, "both its sound tracks are kept (" + AudioStreams(clip) + ")");
                double ds = ClipSeconds(src), dc = ClipSeconds(clip);
                Check(Math.Abs(ds - dc) < 0.15, "it's as long as before (" + dc.ToString("0.00", CI) + " s vs " + ds.ToString("0.00", CI) + " s)");
                byte[] a = ColorSets.Frame(src, 1, 640, 360), bb = ColorSets.Frame(clip, 1, 640, 360);
                if (a != null && bb != null && lut != null)
                {
                    var want = (byte[])a.Clone();
                    lut.Apply(want, 640 * 360, 0.6);
                    double changed = MeanDiff(a, bb), match = MeanDiff(want, bb);
                    Check(changed > 4 && match < 2.5, "it has the look (" + match.ToString("0.00", CI) + " levels off it, " + changed.ToString("0.0", CI) + " from the original)");
                }

                // ---- the graphics card decodes; if it can't, the processor does
                Check(ColorSets.HwDecode("h264_nvenc -preset p5") == "-hwaccel cuda " && ColorSets.HwDecode("h264_amf -quality quality") == "-hwaccel d3d11va "
                    && ColorSets.HwDecode("h264_qsv -global_quality 20") == "-hwaccel d3d11va " && ColorSets.HwDecode("libx264 -preset veryfast") == "",
                    "the graphics card that encodes also decodes (" + codec.Split(' ')[0] + ": " + (ColorSets.HwDecode(codec).Trim().Length > 0 ? ColorSets.HwDecode(codec).Trim() : "the processor") + ")");
                string fb = Path.Combine(dir, "look-fallback.mp4");
                try { File.Delete(fb); } catch { }
                ColorSets.TestHw = "-hwaccel nothing_like_it ";
                try { ok = ColorSets.Render(src, fb, ".mp4", warm, 0.6, 0, 0, 0, codec, 160, 120000, true, out err); }
                finally { ColorSets.TestHw = null; }
                Check(ok && File.Exists(fb) && Math.Abs(ClipSeconds(fb) - ds) < 0.15, "when the graphics card can't decode, the processor does it instead" + (err.Length > 0 ? ": " + err : ""));

                // ---- open in the player: after waiting, the coloured one goes beside it and the clip stays as it was
                LookQueue.SwapTries = 2; LookQueue.SwapWaitMs = 150;
                string open = Path.Combine(dir, "look-open.mp4");
                foreach (string old in Directory.GetFiles(dir, "look-open*")) File.Delete(old);
                File.Copy(src, open, true);
                long size = new FileInfo(open).Length;
                using (new FileStream(open, FileMode.Open, FileAccess.Read, FileShare.Read))
                    ok = LookQueue.Recolour(open, warm, 1, codec, false, 2, out savedAs, out err);
                Check(ok && savedAs != null && Path.GetFileName(savedAs) == "look-open (Look warm).mp4" && File.Exists(savedAs), "while it's open, the coloured one is saved beside it (" + (savedAs == null ? err : Path.GetFileName(savedAs)) + ")");
                Check(new FileInfo(open).Length == size && !File.Exists(open + ".look"), "and the open clip is left as it was");

                // ---- a screenshot: exactly the look
                string shot = Path.Combine(dir, "look-shot.png");
                Engine.Run(Ff, "-hide_banner -loglevel error -y -f lavfi -i testsrc2=s=160x90 -frames:v 1 \"" + shot + "\"", 30000, out o);
                byte[] before = ColorSets.Frame(shot, 0, 160, 90);
                bool shotOk = false; string shotErr = "";
                var th = new Thread(() => { string sa, e2; shotOk = LookQueue.Recolour(shot, warm, 0.6, codec, false, 0, out sa, out e2); shotErr = e2; });
                th.SetApartmentState(ApartmentState.STA);
                th.Start();
                th.Join();
                byte[] after = ColorSets.Frame(shot, 0, 160, 90);
                if (before != null && after != null && lut != null)
                {
                    var want = (byte[])before.Clone();
                    lut.Apply(want, 160 * 90, 0.6);
                    double d = MeanDiff(want, after);
                    Check(shotOk && d < 0.01, "a screenshot gets exactly the look (" + d.ToString("0.000", CI) + " levels off)" + (shotErr.Length > 0 ? ": " + shotErr : ""));
                }
                else Check(false, "a screenshot to colour: " + shotErr);

                // ---- the queue: a recording in two parts gets it on both, one after the other
                LookQueue.SwapTries = 30; LookQueue.SwapWaitMs = 2000;
                var q = new LookQueue(core);
                string p1 = Path.Combine(dir, "look-part1.mp4"), p2 = Path.Combine(dir, "look-part2.mp4");
                File.Copy(src, p1, true);
                File.Copy(src, p2, true);
                long s1 = new FileInfo(p1).Length, s2 = new FileInfo(p2).Length;
                string firstPath = "unset";
                var finished = new ManualResetEvent(false);
                var rec = new SaveResult { Ok = true, Kind = "Recording", Path = p1, Files = new List<string> { p1, p2 }, Parts = 2, Seconds = 4 };
                S.LookOn = false;
                Check(!q.Add(rec, x => { }), "hidden, nothing is queued");
                S.LookOn = true;
                Check(q.Add(rec, x => { firstPath = x; finished.Set(); }), "showing, a save is queued");
                bool came = finished.WaitOne(120000);
                Check(came && firstPath == p1 && new FileInfo(p1).Length != s1 && new FileInfo(p2).Length != s2 && q.Waiting == 0,
                    "both parts of a recording are coloured, then it says so (" + q.Last + ")");
            }
            finally
            {
                S.LookSet = keep[0]; S.SourceOrder = keep[1]; S.SourceLocks = keep[2]; S.Covers = keep[3]; S.OverlayPresets = keep[4];
                S.LookOn = keepOn; S.LookStrength = keepStrength; S.InputOverlay = keepInput; S.HandCam = keepCam;
                LookQueue.SwapTries = keepTries; LookQueue.SwapWaitMs = keepWait;
                ColorSets.Folder = realLib;
                LiveLook.Update(S);
            }
        }

        static void Pump()
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() => frame.Continue = false));
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }

        static T Find<T>(DependencyObject root) where T : DependencyObject
        {
            foreach (object o in LogicalTreeHelper.GetChildren(root))
            {
                var d = o as DependencyObject;
                if (d == null) continue;
                if (d is T) return (T)d;
                var f = Find<T>(d);
                if (f != null) return f;
            }
            return null;
        }

        /// <summary>Writes a small test picture (a gradient with a white circle); a .jpg can carry a photo orientation.</summary>
        internal static void TestPicture(string path, int w, int h, int orientation)
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x5A, 0xB4, 0xFF), Color.FromRgb(0x8B, 0x7C, 0xFF), 45), null, new Rect(0, 0, w, h));
                double rad = Math.Min(w, h) * 0.24;
                dc.DrawEllipse(Brushes.White, null, new Point(w / 2.0, h * 0.42), rad, rad);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x0E, 0x12, 0x1B)), null, new Rect(0, h * 0.82, w, h * 0.18));
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            BitmapEncoder enc;
            if (path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
            {
                var meta = new BitmapMetadata("jpg");
                if (orientation != 1) meta.SetQuery("/app1/ifd/{ushort=274}", (ushort)orientation);
                enc = new JpegBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(rtb, PixelFormats.Bgr24, null, 0), null, meta, null));
            }
            else
            {
                enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
            }
            using (var fs = File.Create(path)) enc.Save(fs);
        }
    }
}
