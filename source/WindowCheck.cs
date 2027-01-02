using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace Sovereign
{
    // Self-test: recording only the game's window.
    static partial class SelfCheck
    {
        /// <summary>A small stand-in for a game: a purple window with a bar that moves, and a green one lying over its corner.</summary>
        sealed class FakeGame : IDisposable
        {
            sealed class Quiet : WF.Form { protected override bool ShowWithoutActivation { get { return true; } } public Quiet() { DoubleBuffered = true; } }
            public static readonly SD.Color Back = SD.Color.FromArgb(160, 32, 160);
            Quiet game, cover;
            readonly Thread thread;
            readonly ManualResetEvent ready = new ManualResetEvent(false);
            public volatile bool Moving = true;
            public IntPtr Handle;
            int step;

            public FakeGame(int w, int h)
            {
                thread = new Thread(() =>
                {
                    var at = WF.Screen.PrimaryScreen.WorkingArea;
                    game = new Quiet { Text = "Sovereign self-test", FormBorderStyle = WF.FormBorderStyle.FixedSingle, StartPosition = WF.FormStartPosition.Manual, BackColor = Back, ShowInTaskbar = false, TopMost = true, Location = new SD.Point(at.X + 60, at.Y + 60) };
                    game.ClientSize = new SD.Size(w, h);
                    game.Paint += (s, e) => e.Graphics.FillRectangle(SD.Brushes.White, step * 3 % w, h / 2, 20, 20);
                    cover = new Quiet { FormBorderStyle = WF.FormBorderStyle.None, StartPosition = WF.FormStartPosition.Manual, BackColor = SD.Color.Lime, ShowInTaskbar = false, TopMost = true, Location = new SD.Point(at.X + 40, at.Y + 40), Size = new SD.Size(160, 140) };
                    var tick = new WF.Timer { Interval = 15 };
                    tick.Tick += (s, e) => { if (Moving) { step++; game.Invalidate(); } };
                    game.Show(); cover.Show();
                    Handle = game.Handle;
                    tick.Start(); ready.Set();
                    WF.Application.Run();
                }) { IsBackground = true };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start(); ready.WaitOne(5000);
            }

            void Do(Action a) { try { game.Invoke(a); } catch { } }
            public void Minimise(bool on) { Do(() => { game.WindowState = on ? WF.FormWindowState.Minimized : WF.FormWindowState.Normal; }); }
            public void Cover(bool on) { Do(() => cover.Visible = on); }
            public void Resize(int w, int h) { Do(() => game.ClientSize = new SD.Size(w, h)); }
            public void Close() { Do(() => { Handle = IntPtr.Zero; cover.Close(); game.Close(); }); }
            public void Dispose() { Close(); try { game.BeginInvoke((Action)WF.Application.ExitThread); } catch { } }
        }

        static void WindowTest(Core core)
        {
            var cfg = AppSettings.Load();   // a copy: never saved
            cfg.Height = 0; cfg.ScreenCapture = "windows"; cfg.CaptureArea = "screen";
            var eng = new Engine(cfg, core.Games);
            eng.Display = Displays.Resolve(cfg.Display);
            IntPtr hwnd = new IntPtr(123456);
            Check(new AppSettings().CaptureArea == "screen", "recording the whole screen stays the default");
            eng.FindGame = () => { throw new Exception("looked for a game"); };
            Check(eng.PickWindow(true) == null, "and then no game window is ever looked for");
            var t = new WindowTarget { Hwnd = hwnd, W = 1283, H = 721 };
            string g = eng.VideoGraph("nvenc:d3d:h264", eng.Display, true, t);
            Check(g.StartsWith("gfxcapture=hwnd=123456:width=1282:height=720:") && !g.Contains("hwdownload"), "a window: " + g);
            t = new WindowTarget { Hwnd = hwnd, W = 5120, H = 1440 };
            Check(string.Join("x", eng.OutSize(t, eng.Display)) == "4096x1152", "a very wide window is fitted into what video encoders take");
            cfg.Height = 720; t = new WindowTarget { Hwnd = hwnd, W = 1920, H = 1080 };
            Check(string.Join("x", eng.OutSize(t, eng.Display)) == "1280x720", "the chosen resolution counts for windows too");
            cfg.Height = 0;
            var s = eng.Display;
            t = new WindowTarget { Hwnd = hwnd, W = 640, H = 400, X = 100, Y = 50, Screen = s, Kind = WindowTarget.How.Piece };
            string a = eng.VideoGraph("nvenc:d3d:h264", s, true, t), b = eng.VideoGraph("nvenc:d3d:h264", s, false, t);
            Check(a.Contains(":crop_left=100:crop_top=50:crop_right=" + (s.Width - 740) + ":crop_bottom=" + (s.Height - 450)) && b.Contains(":offset_x=100:offset_y=50:video_size=640x400"), "its piece of the screen, both ways");
            t.Kind = WindowTarget.How.Black;
            string err; int code = Engine.Run(Ff, "-hide_banner -loglevel error -f lavfi -i \"" + eng.VideoGraph("x264:dl:h264", s, true, t) + "\" -frames:v 5 -f null -", 20000, out err);
            Check(code == 0, "black while it can't be seen" + (err.Trim().Length > 0 ? ": " + err.Trim() : ""));
            eng.FindGame = () => IntPtr.Zero; cfg.CaptureArea = "game";
            Check(eng.PickWindow(true) == null, "with no game open it's the whole screen");
        }

        /// <summary>What a clip shows, picture by picture: share of pictures that are the purple window, black, or something else, and whether any green shows.</summary>
        static void Look(string file, int w, int h, out int purple, out int black, out int other, out bool green)
        {
            byte[] v = Decode("-i \"" + file + "\" -map 0:v:0 -vf \"fps=20,scale=32:20:flags=area,format=rgb24\" -f rawvideo", Path.Combine(dir, "window.raw"));
            purple = black = other = 0; green = false;
            for (int f = 0; f + 1920 <= v.Length; f += 1920)
            {
                int p = 0, k = 0;
                for (int i = 0; i < 640; i++)
                {
                    int r = v[f + i * 3], g = v[f + i * 3 + 1], b = v[f + i * 3 + 2];
                    if (Math.Abs(r - 160) < 25 && Math.Abs(g - 32) < 25 && Math.Abs(b - 160) < 25) p++;
                    if (r + g + b < 40) k++;
                    if (g > 200 && r < 90 && b < 90) green = true;
                }
                if (p > 560) purple++; else if (k > 600) black++; else other++;
            }
        }

        static void WindowLive(Core core)
        {
            string buf = Path.Combine(dir, "window-buffer");
            Engine eng = null;
            var game = new FakeGame(640, 400);
            bool front = true;
            Func<string, WindowTarget.How?, double, bool> until = (what, kind, sec) =>
            {
                var sw = Stopwatch.StartNew();
                while (sw.Elapsed.TotalSeconds < sec)
                {
                    var w = eng.WindowNow;
                    if (eng.IsRunning && (kind == null ? w == null : w != null && w.Kind == kind)) { Check(true, what + " (after " + sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s)"); return true; }
                    Thread.Sleep(50);
                }
                Check(false, what + ": " + eng.AreaText); return false;
            };
            Func<string, SaveResult> clip = name =>
            {
                var r = eng.SaveReplay(DateTime.UtcNow);
                if (!r.Ok) { Check(false, name + " saves: " + r.Error); return r; }
                foreach (string f in r.Files ?? new List<string> { r.Path })
                {
                    int p, k, o; bool g;
                    Look(f, 640, 400, out p, out k, out o, out g);
                    var info = MediaTools.Probe(f);
                    Say("  " + name + ": " + info.W + "x" + info.H + ", " + info.Duration.ToString("0.0", CultureInfo.InvariantCulture) + " s; pictures of the window " + p + ", black " + k + ", other " + o + (g ? ", GREEN" : ""));
                }
                return r;
            };
            try
            {
                eng = LiveEngine(core, "auto", 60, buf, e => { e.Cfg.CaptureArea = "game"; e.FindGame = () => game.Handle; e.IsFront = h => front; });
                until("it records the window", WindowTarget.How.Window, 1);
                Thread.Sleep(4000);
                var r = clip("the window, with another over its corner");
                int purple, black, other; bool green;
                if (r.Ok)
                {
                    Look(r.Path, 640, 400, out purple, out black, out other, out green);
                    var info = MediaTools.Probe(r.Path);
                    Check(info.W == 640 && info.H == 400, "the clip has the window's size");
                    Check(purple > 60 && other == 0 && !green, "only the window is in it, not what lies over it");
                    File.Delete(r.Path);
                }
                front = false; game.Minimise(true);
                until("minimised: black", WindowTarget.How.Black, 4);
                Thread.Sleep(2500);
                front = true; game.Minimise(false);
                until("back up: the window again", WindowTarget.How.Window, 5);
                Thread.Sleep(3000);
                r = clip("across minimising");
                if (r.Ok)
                {
                    Check(r.Parts <= 1 && (r.Files == null || r.Files.Count == 1), "it's still one clip");
                    Look(r.Path, 640, 400, out purple, out black, out other, out green);
                    Check(purple > 60 && black > 20 && other <= 2, "window, then black, then window: never the desktop");
                    foreach (string f in r.Files ?? new List<string> { r.Path }) File.Delete(f);
                }
                game.Cover(false); game.Moving = false;
                until("nothing new in the window: its part of the screen", WindowTarget.How.Piece, 12);
                Thread.Sleep(3500);
                long f0 = Interlocked.Read(ref eng.FramesOut); Thread.Sleep(2000);
                long fr = Interlocked.Read(ref eng.FramesOut) - f0;
                Check(fr > 90, "and the recording keeps going there: " + fr + " pictures in 2 s");
                r = clip("the still window");
                if (r.Ok) { Look(r.Files == null ? r.Path : r.Files.Last(), 640, 400, out purple, out black, out other, out green); Check(purple > 40 && other <= 2, "showing the window"); foreach (string f in r.Files ?? new List<string> { r.Path }) File.Delete(f); }
                game.Moving = true; front = false;
                until("you leave it: the window on its own again", WindowTarget.How.Window, 5);
                game.Resize(800, 450);
                var sz = Stopwatch.StartNew();
                while (sz.Elapsed.TotalSeconds < 6 && (eng.WindowNow == null || eng.WindowNow.W != 800 || !eng.IsRunning)) Thread.Sleep(50);
                Check(eng.WindowNow != null && eng.WindowNow.W == 800 && eng.WindowNow.H == 450, "a new size is picked up");
                game.Close();
                until("closed: the whole screen", null, 6);
            }
            finally { game.Dispose(); if (eng != null) eng.Stop(); Thread.Sleep(700); try { Directory.Delete(buf, true); } catch { } }
        }
    }
}
