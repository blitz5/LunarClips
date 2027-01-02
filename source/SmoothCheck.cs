using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace Sovereign
{
    // Self-test: how many of the screen's pictures end up in a clip, and what happens on a still screen.
    static partial class SelfCheck
    {
        static void SmoothTest(Core core)
        {
            string hz = string.Join(" ", new[] { 0, 1, 59, 60, 74, 75, 119, 120, 143, 144, 164, 165, 179, 180, 239, 240, 359 }.Select(h => Displays.Nominal(h)));
            Check(hz == "0 0 60 60 75 75 120 120 144 144 165 165 180 180 240 240 360", "refresh rates read as what the screen is sold as: " + hz);
            var d = Displays.Resolve(core.S.Display);
            Check(d.Hz >= 24 && d.Monitor != IntPtr.Zero && d.Mode.EndsWith("@" + d.Hz), "this screen: " + d.Label + ", " + d.Mode);


            var cfg = AppSettings.Load();   // a copy: never saved
            cfg.Fps = 240; cfg.Speed = 2;
            Func<int, string> steps = h => { var l = new List<string>(); for (int e = Engine.NextEase(cfg, 0, h); e != 0; e = Engine.NextEase(cfg, e, h)) l.Add(e.ToString()); return string.Join(" ", l); };
            Check(steps(180) == "1 2 3" && steps(60) == "1 3", "easing off skips a step that changes nothing on a 60 Hz screen: " + steps(180) + " and " + steps(60));
            Check(Engine.EaseText(cfg, 1, 180) == "recording at 180 FPS for now" && Engine.EaseText(cfg, 2, 180).StartsWith("recording at 60 FPS") && Engine.EaseText(cfg, 1, 0).StartsWith("still 240 FPS"), "and it names the rate it really records at");
            // your frame rate is never held to the screen's: it was from 1.4.7 to 1.5.5
            foreach (int f in new[] { 30, 60, 240, 360 })
            {
                cfg.Fps = f;
                var own = new Engine(cfg, core.Games);
                string line = own.EncoderArgs("nvenc:d3d:h264");
                Check(own.WantedFps == f && own.TargetFps == f && line.Contains(" -r " + f + " "), f + " FPS picked records " + f + " on this " + d.Hz + " Hz screen");
            }
            Check(Engine.Rate(cfg, 0, 60) == 360 && Engine.Rate(cfg, 1, 180) == 180 && Engine.Rate(cfg, 1, 0) == 360 && Engine.Rate(cfg, 3, 180) == 30, "only a full encoder drops the repeated pictures, first of all");
            cfg.Fps = 500; cfg.Normalize(); Check(cfg.Fps == 500, "a 500 Hz screen's own rate can be picked too");
            cfg.Fps = 240; cfg.Speed = 2;

            // back up again: the bug in 1.4.6 was that it never did
            Func<int, bool, double, double, int> up = (level, game, min, hold) => Engine.GoBackUp(cfg, level, 180, game, min, hold);
            Check(up(3, false, 2.1, 5) == 0 && up(1, false, 2.1, 240) == 0, "no game in front for 2 minutes: straight back to your own settings");
            Check(up(3, false, 1, 5) == -1 && up(0, false, 99, 5) == -1, "not sooner, and not when it never eased off");
            Check(up(3, true, 4, 5) == -1 && up(3, true, 5.1, 5) == 2 && up(2, true, 5.1, 5) == 1 && up(1, true, 5.1, 5) == 0, "during a game: one step at a time, after 5 minutes each");
            Check(up(3, true, 9, 10) == -1, "and later once going back up turned out to be too soon");

            var eng = new Engine(cfg, core.Games);
            cfg.ScreenCapture = "windows"; string a = eng.VideoGraph("nvenc:d3d:h264", d);
            cfg.ScreenCapture = "duplication"; string b = eng.VideoGraph("nvenc:d3d:h264", d);
            cfg.ScreenCapture = "auto"; bool pick = eng.PickWindowsCapture(d);
            Check(a.StartsWith("gfxcapture=hmonitor=") && b.StartsWith("ddagrab=") && b.Contains(":framerate=240:"), "each way of reading the screen: " + a + "  |  " + b);
            // standing still isn't falling behind (this would have dropped a locked PC to 30 FPS)
            Func<bool, double, double, bool> over = (windows, still, speed) =>
            {
                cfg.Fps = 60;
                var e = new Engine(cfg, core.Games);
                var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                bool any = false; double f = 0;
                for (int i = 0; i < 240; i++)   // a minute, four reports a second
                {
                    t = t.AddSeconds(0.25);
                    double at = i * 0.25;
                    if (at >= 20 && at < 20 + still) { any |= e.Moved(t, (long)f, windows); continue; }
                    f = speed < 1 ? f + 15 * speed : (at + 0.25) * 60;   // after standing still it catches up at once
                    any |= e.Moved(t, (long)f, windows);
                }
                cfg.Fps = 240;
                return any;
            };
            Check(!over(true, 4, 1) && !over(true, 30, 1), "the screen standing still for 4 or 30 s isn't an overloaded encoder");
            Check(over(true, 0, 0.6), "an encoder at 60% speed still is");

            // the lock screen or an admin prompt: wait for it, without counting it as a failure
            Check(Native.DesktopVisible(), "Sovereign can tell that your desktop is showing");
            var locked = new Engine(cfg, core.Games);
            string problems = "";
            locked.Problem += m => problems += m + "  ";
            locked.CanSee = () => false;
            locked.Start();
            Thread.Sleep(2500);
            Check(!locked.IsRunning && !locked.Starting && problems == "", "on a locked screen it waits, with no error" + (problems == "" ? "" : ": " + problems));
            locked.Stop();
            Check(pick == (Native.WindowsBuild() >= 22000), "automatic picks " + (pick ? "Windows' own capture" : "Desktop Duplication") + " on Windows build " + Native.WindowsBuild());
        }

        /// <summary>A strip in the corner of the screen with a bar that moves 2 px each time the screen refreshes, and a block
        /// that flashes with a soft beep; or a still cover over the whole screen. Clicks go through both.</summary>
        sealed class Stage : WF.Form
        {
            [DllImport("dwmapi.dll")] static extern int DwmFlush();
            [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, int key, byte alpha, int flags);
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override WF.CreateParams CreateParams { get { var c = base.CreateParams; c.ExStyle |= 0x08000000 | 0x80 | 0x8 | 0x20 | 0x80000; return c; } }
            public const int W = 512, H = 24, Block = 64;

            static Stage Make(DisplayInfo d, int w, int h)
            {
                var f = new Stage { FormBorderStyle = WF.FormBorderStyle.None, StartPosition = WF.FormStartPosition.Manual, BackColor = SD.Color.Black, TopMost = true, ShowInTaskbar = false };
                f.Bounds = new SD.Rectangle(d.X, d.Y, w, h);
                f.Show();
                f.Bounds = new SD.Rectangle(d.X, d.Y, w, h);
                SetLayeredWindowAttributes(f.Handle, 0, 255, 2);
                return f;
            }

            static void OnThread(Action a)
            {
                var t = new Thread(() => { try { a(); } catch (Exception ex) { Say("  the test picture failed: " + ex.Message); } }) { IsBackground = true };
                t.SetApartmentState(ApartmentState.STA);
                t.Start(); t.Join();
            }

            /// <summary>Returns how many times a second the bar moved.</summary>
            public static double Moving(DisplayInfo d, double seconds, bool beeps)
            {
                double rate = 0;
                OnThread(() =>
                {
                    using (var beep = new System.Media.SoundPlayer(new MemoryStream(Tone(0.08, 3000, Amp))))
                    using (var f = Make(d, W + Block, H))
                    using (var g = f.CreateGraphics())
                    using (var bmp = new SD.Bitmap(W + Block, H))
                    using (var b = SD.Graphics.FromImage(bmp))
                    {
                        beep.Load();
                        var sw = Stopwatch.StartNew();
                        long n = 0; double flashOff = 0, next = 1.5;
                        while (sw.Elapsed.TotalSeconds < seconds)
                        {
                            DwmFlush(); n++;
                            double t = sw.Elapsed.TotalSeconds;
                            if (beeps && t >= next && t < seconds - 0.7) { beep.Play(); flashOff = t + 0.1; next = t + 1.3; }
                            b.Clear(SD.Color.Black);
                            b.FillRectangle(SD.Brushes.White, (int)(n * 2 % W), 0, 16, H);
                            if (t < flashOff) b.FillRectangle(SD.Brushes.White, W, 0, Block, H);
                            g.DrawImageUnscaled(bmp, 0, 0); g.Flush();
                            if (n % 30 == 0) WF.Application.DoEvents();
                        }
                        rate = n / sw.Elapsed.TotalSeconds;
                    }
                });
                return rate;
            }

            public static void Still(DisplayInfo d, double seconds)
            {
                OnThread(() =>
                {
                    using (var f = Make(d, d.Width, d.Height))
                    {
                        f.BackColor = SD.Color.FromArgb(24, 26, 32);
                        f.Controls.Add(new WF.Label { Text = "Sovereign is testing a still screen for " + seconds.ToString("0", CultureInfo.InvariantCulture) + " seconds", ForeColor = SD.Color.Gainsboro, Dock = WF.DockStyle.Fill, TextAlign = SD.ContentAlignment.MiddleCenter, Font = new SD.Font("Segoe UI", 20) });
                        f.Refresh();
                        var sw = Stopwatch.StartNew();
                        while (sw.Elapsed.TotalSeconds < seconds) { WF.Application.DoEvents(); Thread.Sleep(50); }
                    }
                });
            }
        }

        static Engine LiveEngine(Core core, string way, int fps, string buf, Action<Engine> first = null)
        {
            var cfg = AppSettings.Load();   // a copy: never saved
            Directory.CreateDirectory(buf);
            cfg.BufferFolder = buf; cfg.ClipsFolder = dir; cfg.ReplaySeconds = 12; cfg.OrganizeByGame = false; cfg.ReplayOnlyInGames = false;
            cfg.ScreenCapture = way; cfg.Fps = fps; cfg.Height = 0; cfg.Container = "mp4"; cfg.DesktopAudio = true; cfg.AudioCapture = "all"; cfg.SplitMinutes = 0;
            cfg.DesktopVolume = 100; cfg.DesktopMuted = false;
            var eng = new Engine(cfg, core.Games);
            if (first != null) first(eng);
            eng.Start();
            for (int i = 0; i < 150 && (!eng.IsRunning || Interlocked.Read(ref eng.FramesOut) < fps); i++) Thread.Sleep(100);
            return eng;
        }

        static byte[] Decode(string args, string raw)
        {
            string o;
            Engine.Run(Ff, "-hide_banner -loglevel error -y " + args + " \"" + raw + "\"", 60000, out o);
            byte[] b = File.Exists(raw) ? File.ReadAllBytes(raw) : new byte[0];
            try { File.Delete(raw); } catch { }
            if (o.Trim().Length > 0) Say("  ffmpeg: " + o.Trim());
            return b;
        }

        /// <summary>Records the moving strip. Returns the real pictures a second in the clip, and how late the sound is (ms).</summary>
        static double SmoothRun(Core core, string way, int fps, out double late)
        {
            late = double.NaN;
            string buf = Path.Combine(dir, "smooth-buffer");
            var eng = LiveEngine(core, way, fps, buf);
            try
            {
                Check(eng.IsRunning, "it records at " + eng.TargetFps + " FPS with " + (eng.UsesWindowsCapture ? "Windows' own capture" : "Desktop Duplication"));
                double moves = Stage.Moving(eng.Display, 7, true);
                var r = eng.SaveReplay(DateTime.UtcNow);
                if (!r.Ok) { Check(false, "a clip saves: " + r.Error); return 0; }
                const int row = Stage.W + Stage.Block;
                byte[] v = Decode("-i \"" + r.Path + "\" -map 0:v:0 -vf \"crop=" + row + ":8:0:8,scale=" + row + ":1:flags=area,format=gray\" -f rawvideo", Path.Combine(dir, "smooth.raw"));
                byte[] ab = Decode("-i \"" + r.Path + "\" -map 0:a:0 -ac 1 -ar 48000 -f f32le", Path.Combine(dir, "smooth.f32"));
                try { File.Delete(r.Path); } catch { }

                // where the bar is in each picture, found by its middle around the strip (it wraps)
                int frames = v.Length / row, seen = 0, fresh = 0, prev = -1;
                var flashes = new List<double>(); bool lit = false;
                for (int i = 0; i < frames; i++)
                {
                    double sx = 0, sy = 0; int white = 0;
                    for (int x = 0; x < Stage.W; x++) if (v[i * row + x] > 128) { white++; double t = x * Math.PI * 2 / Stage.W; sx += Math.Cos(t); sy += Math.Sin(t); }
                    int pos = -1;
                    if (white >= 12 && white <= 20) { double ang = Math.Atan2(sy, sx); if (ang < 0) ang += Math.PI * 2; pos = (int)Math.Round(ang * Stage.W / (Math.PI * 2) / 2) % (Stage.W / 2); }
                    if (pos >= 0 && prev >= 0) { seen++; if (pos != prev) fresh++; }
                    bool now = pos >= 0 && v[i * row + Stage.W + Stage.Block / 2] > 128;
                    if (now && !lit) flashes.Add(i / (double)eng.TargetFps);
                    lit = now; prev = pos;
                }
                double real = seen == 0 ? 0 : (double)fresh / seen * eng.TargetFps;
                Say("  the bar moved " + moves.ToString("0", CultureInfo.InvariantCulture) + " times a second; the clip has " + real.ToString("0", CultureInfo.InvariantCulture) + " real pictures a second of " + eng.TargetFps + " (" + seen + " looked at)");

                // the beeps: the moment 3 kHz comes up, next to the flash
                var a = new float[ab.Length / 4];
                Buffer.BlockCopy(ab, 0, a, 0, a.Length * 4);
                const int win = 240;   // 5 ms
                Func<int, double> power = at => { double re = 0, im = 0; for (int i = 0; i < win; i++) { double p = 2 * Math.PI * 3000 * i / 48000; re += a[at + i] * Math.Cos(p); im += a[at + i] * Math.Sin(p); } return 2 * Math.Sqrt(re * re + im * im) / win; };
                var lates = new List<double>();
                foreach (double f in flashes)
                    for (int at = Math.Max(0, (int)((f - 0.15) * 48000)); at + win < a.Length && at < (f + 0.5) * 48000; at += 48)
                        if (power(at) > Amp * 0.4) { lates.Add((at / 48000.0 - f) * 1000); break; }
                if (lates.Count >= 2) { lates.Sort(); late = lates[lates.Count / 2]; }
                Say("  flashes " + flashes.Count + ", beeps heard " + lates.Count + (lates.Count > 0 ? ": the sound comes " + string.Join(", ", lates.Select(l => l.ToString("0", CultureInfo.InvariantCulture))) + " ms after the picture" : ""));
                return real;
            }
            finally { eng.Stop(); Thread.Sleep(700); try { Directory.Delete(buf, true); } catch { } }
        }

        static void SmoothLive(Core core)
        {
            int hz = Displays.Resolve(core.S.Display).Hz, fps = Math.Min(120, hz);
            double lateNew, lateOld;
            double real = SmoothRun(core, "auto", fps, out lateNew);
            Check(real >= fps * 0.93, "at " + fps + " FPS nearly every picture is a real one");
            double old = SmoothRun(core, "duplication", fps, out lateOld);
            if (fps > 64) Check(real > old * 1.2, "far more than with Desktop Duplication: " + real.ToString("0", CultureInfo.InvariantCulture) + " against " + old.ToString("0", CultureInfo.InvariantCulture));
            if (double.IsNaN(lateNew) || double.IsNaN(lateOld)) Say("  (no beeps heard over the other sound: sound against picture not checked)");
            else Check(Math.Abs(lateNew - lateOld) < 40, "sound and picture line up as before: " + lateNew.ToString("0", CultureInfo.InvariantCulture) + " ms against " + lateOld.ToString("0", CultureInfo.InvariantCulture));
        }

        static void StillLive(Core core)
        {
            string buf = Path.Combine(dir, "still-buffer");
            int fps = Math.Min(60, Displays.Resolve(core.S.Display).Hz);
            var eng = LiveEngine(core, "windows", fps, buf);
            try
            {
                using (var tone = new System.Media.SoundPlayer(new MemoryStream(Tone(6, 440, Amp))))
                {
                    tone.Load(); tone.Play();
                    Thread.Sleep(300);
                    long f0 = Interlocked.Read(ref eng.FramesOut), n0 = eng.Nudges;
                    var sw = Stopwatch.StartNew();
                    Stage.Still(eng.Display, 5);
                    double s = sw.Elapsed.TotalSeconds;
                    long f = Interlocked.Read(ref eng.FramesOut) - f0, n = eng.Nudges - n0;
                    Check(n > 5, "the screen stood still and Sovereign nudged it (" + n + " blinks of one invisible pixel in " + s.ToString("0.0", CultureInfo.InvariantCulture) + " s)");
                    Check(f > fps * (s - 1), "the recording kept going: " + f + " pictures in " + s.ToString("0.0", CultureInfo.InvariantCulture) + " s at " + fps + " FPS");
                }
                var r = eng.SaveReplay(DateTime.UtcNow);
                Check(r.Ok && r.Parts == 1, "a clip saves: " + (r.Ok ? r.Seconds.ToString("0.0", CultureInfo.InvariantCulture) + " s in " + r.Parts + " file(s)" : r.Error));
                if (r.Ok)
                {
                    byte[] ab = Decode("-i \"" + r.Path + "\" -map 0:a:0 -ac 1 -ar 48000 -f f32le", Path.Combine(dir, "still.f32"));
                    try { File.Delete(r.Path); } catch { }
                    var x = new float[ab.Length / 4];
                    Buffer.BlockCopy(ab, 0, x, 0, x.Length * 4);
                    int best = 0, from = 0, zero = 0;
                    for (int i = 0; i < x.Length; i++)
                    {
                        if (Math.Abs(x[i]) <= 1e-5f) { if (++zero >= 96) from = i + 1; } else zero = 0;
                        if (zero == 0) best = Math.Max(best, i - from + 1);
                    }
                    Check(best > 48000 * 5, (best / 48000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s of unbroken sound across it");
                }
                long quiet = eng.Nudges;
                Stage.Moving(eng.Display, 3, false);
                long during = eng.Nudges - quiet;
                Check(during <= 25, "and once things move again it stops (" + during + " blinks in 3 s, most of them the end of the last burst)");

                // the way back up, for real
                eng.TestEased(2, 30);
                int to = eng.EaseLevel;
                for (int i = 0; i < 80 && eng.EaseLevel == 2; i++) Thread.Sleep(100);
                to = eng.EaseLevel;
                for (int i = 0; i < 100 && !eng.IsRunning; i++) Thread.Sleep(100);
                Check(to < 2 && eng.IsRunning, "eased off half an hour ago: it goes back up by itself, to level " + to + (to == 0 ? " (your own settings)" : " (a game is in front, so one step at a time)"));
            }
            finally { eng.Stop(); Thread.Sleep(700); try { Directory.Delete(buf, true); } catch { } }
        }
    }
}
