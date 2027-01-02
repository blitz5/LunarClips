using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Sovereign
{
    /// <summary>The motion blur: against pictures whose right answer is known, on whole clips, and the queue that puts it on what you save.</summary>
    static partial class SelfCheck
    {
        // ------------------------------------------------------------ a made-up scene: a turning view, a box of its own, a crosshair that stands still
        const int BW = 640, BH = 360, BT = 512;
        static float[] blurTex;
        static float BlurTex(double x, double y)
        {
            x -= Math.Floor(x / BT) * BT; y -= Math.Floor(y / BT) * BT;
            int x0 = (int)x, y0 = (int)y; float fx = (float)(x - x0), fy = (float)(y - y0);
            x0 &= BT - 1; y0 &= BT - 1; int x1 = (x0 + 1) & (BT - 1), y1 = (y0 + 1) & (BT - 1);
            return (blurTex[y0 * BT + x0] * (1 - fx) + blurTex[y0 * BT + x1] * fx) * (1 - fy) + (blurTex[y1 * BT + x0] * (1 - fx) + blurTex[y1 * BT + x1] * fx) * fy;
        }
        static bool BlurStill(int x, int y) { return Math.Abs(x - BW / 2) <= 1 && Math.Abs(y - BH / 2) < 10 || Math.Abs(y - BH / 2) <= 1 && Math.Abs(x - BW / 2) < 10 || x > 20 && x < 120 && y > BH - 40 && y < BH - 20; }
        static void BlurScene(double t, float[] o, float w)
        {
            double cx = 700 * t + 200 * Math.Sin(t * 5), cy = 60 * Math.Cos(t * 7), bx = 130 + 350 * t, by = 100 + 60 * Math.Sin(t * 6);
            Parallel.For(0, BH, y =>
            {
                for (int x = 0; x < BW; x++)
                    o[y * BW + x] += w * (BlurStill(x, y) ? (x > 20 && x < 120 && ((x / 6 + y / 6) & 1) == 1 ? 0.1f : 1f)
                        : x >= bx && x < bx + 70 && y >= by && y < by + 50 ? BlurTex(x - bx + 300, y - by + 200) : BlurTex(x + cx, y + cy));
            });
        }
        static byte[] BlurNv(float[] f)
        {
            var b = new byte[BW * BH * 3 / 2];
            for (int i = 0; i < b.Length; i++) b[i] = i < f.Length ? (byte)Math.Max(0, Math.Min(255, f[i] * 219 + 16.5)) : (byte)128;
            return b;
        }
        /// <summary>How close two pictures are, in decibels (40 and up: you can't tell them apart).</summary>
        static double Close(byte[] a, byte[] b, Func<int, int, bool> where)
        {
            double s = 0; int n = 0;
            for (int y = 0; y < BH; y++) for (int x = 0; x < BW; x++) if (where == null || where(x, y)) { double d = a[y * BW + x] - b[y * BW + x]; s += d * d; n++; }
            return 10 * Math.Log10(255 * 255 / (s / n + 1e-9));
        }

        /// <summary>The blur is worked out on the processor while a game is open: the graphics card and most of the processor are the game's.</summary>
        static bool BlurQuietly()
        {
            if (System.Diagnostics.Process.GetProcessesByName("RobloxPlayerBeta").Length == 0) return false;
            BlurCard.Driver = 5;
            var me = System.Diagnostics.Process.GetCurrentProcess();
            me.ProcessorAffinity = new IntPtr(7L << Math.Max(0, Math.Min(60, Environment.ProcessorCount - 3))); me.PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal;
            Say("  a game is open: worked out on three cores of the processor instead of the graphics card");
            return true;
        }

        static void BlurPicture(Core core)
        {
            try
            {
                BlurQuietly();

                // ---- the picture itself
                var rnd = new Random(5);
                blurTex = new float[BT * BT];
                for (int oct = 0; oct < 5; oct++)
                {
                    int cell = 4 << oct, n = BT / cell; var g = Enumerable.Range(0, n * n).Select(_ => (float)rnd.NextDouble()).ToArray();
                    for (int y = 0; y < BT; y++) for (int x = 0; x < BT; x++)
                    {
                        int x0 = x / cell, y0 = y / cell, x1 = (x0 + 1) % n, y1 = (y0 + 1) % n; float fx = (float)(x % cell) / cell, fy = (float)(y % cell) / cell;
                        blurTex[y * BT + x] += ((g[y0 * n + x0] * (1 - fx) + g[y0 * n + x1] * fx) * (1 - fy) + (g[y1 * n + x0] * (1 - fx) + g[y1 * n + x1] * fx) * fy) * (oct + 1) / 15f;
                    }
                }
                bool card = true;
                foreach (int hz in new[] { 240, 180, 60 })
                {
                    int fps = Math.Max(hz, 60) == 60 ? 60 : 240, N = fps / 4 + 8;
                    double sh = Blur.Shutter(50);
                    var src = new List<byte[]>(); int lastK = -1;
                    for (int n = 0; n < N; n++)
                    {
                        int k = (int)Math.Floor(n * (double)hz / fps + 1e-6);
                        if (k != lastK) { var f = new float[BW * BH]; BlurScene(k / (double)hz, f, 1); src.Add(BlurNv(f)); lastK = k; } else src.Add(src[n - 1]);
                    }
                    var res = new List<byte[]>(); int at = 0, made;
                    try { made = Blur.Run(BW, BH, fps, sh, b => { if (at >= N) return false; Buffer.BlockCopy(src[at++], 0, b, 0, b.Length); return true; }, b => res.Add((byte[])b.Clone()), () => true); }
                    catch (Exception ex) { Check(!ex.Message.StartsWith("motion blur's"), "the shaders compile: " + ex.Message.Split('\n')[0]); Say("  this graphics card can't do it (" + ex.Message + "), frames are mixed instead"); card = false; break; }
                    Check(made == N && res.Count == N, hz + " pictures a second in a " + fps + " fps clip: as many frames come out as went in (" + made + " of " + N + ")");
                    if (res.Count != N) continue;
                    // pictures on a grid of their own come a little late on average; the same for all of them is what matters
                    double late = hz == 180 ? -1 / 3.0 : 0, ours = 0, mixed = 0, still = 0; int c = 0, mix = Math.Max(2, (int)Math.Round(sh * fps));
                    for (int n = 8; n < N - 8; n += fps == 60 ? 1 : 9)
                    {
                        var t = new float[BW * BH];
                        for (int i = 0; i < 32; i++) BlurScene((n + late) / fps + ((i + 0.5) / 32 - 0.5) * sh, t, 1f / 32);
                        var truth = BlurNv(t); var m = new byte[truth.Length];
                        for (int i = 0; i < BW * BH; i++) { int s = 0; for (int j = 0; j < mix; j++) s += src[n - j + mix / 2][i]; m[i] = (byte)(s / mix); }
                        ours += Close(res[n], truth, null); mixed += Close(m, truth, null); still += Close(res[n], truth, BlurStill); c++;
                    }
                    Check(ours / c > 36 && ours / c > mixed / c + 6, "  it's what a real shutter sees: " + F(ours / c) + " dB (mixing frames: " + F(mixed / c) + ")");
                    Check(still / c > 34, "  the crosshair and the numbers on the screen stay sharp (" + F(still / c) + " dB)");
                }
                // a cut to something else altogether: neither runs into the other
                if (card)
                {
                    var one = new float[BW * BH]; var two = new float[BW * BH];
                    BlurScene(0.1, one, 1); for (int i = 0; i < two.Length; i++) two[i] = 1 - one[two.Length - 1 - i] * 0.5f;
                    byte[] p1 = BlurNv(one), p2 = BlurNv(two); int at = 0; var res = new List<byte[]>();
                    Blur.Run(BW, BH, 60, Blur.Shutter(50), b => { if (at >= 20) return false; Buffer.BlockCopy(at++ < 10 ? p1 : p2, 0, b, 0, b.Length); return true; }, b => res.Add((byte[])b.Clone()), () => true);
                    Check(res.Count == 20 && Close(res[7], p1, null) > 45 && Close(res[12], p2, null) > 45, "a picture that stands still stays exactly as it was, right up to a cut");
                }

            }
            finally { BlurCard.Driver = 1; blurTex = null; }
        }

        /// <summary>Copies of real clips (in a folder "real" next to the test's own): how long they take and whether everything is still there.</summary>
        static void BlurReal(Core core)
        {
            string from = Path.Combine(Path.GetDirectoryName(dir.TrimEnd('\\')), "real"), err;
            if (!Directory.Exists(from) || System.Diagnostics.Process.GetProcessesByName("RobloxPlayerBeta").Length > 0) { Say("  no clips, or a game is open"); return; }
            var busyWas = Blur.Busy;
            try
            {
                Blur.Busy = () => true;
                foreach (string clip in Directory.GetFiles(from, "*.mp4"))
                {
                    string to = Path.Combine(dir, Path.GetFileName(clip));
                    Blur.Film a = Blur.Look(clip);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    bool ok = ColorSets.Render(clip, to, ".mp4", null, 1, 50, 0, 0, Engine.EditCodec(core.Engine.EditPipelineId), 160, 600000, true, null, out err);
                    double s = sw.Elapsed.TotalSeconds, len = ClipSeconds(clip);
                    Blur.Film b = ok ? Blur.Look(to) : null;
                    Check(ok && b.Rate == a.Rate && Math.Abs(b.Frames - a.Frames) <= 2 && b.W == a.W && b.H == a.H, a.W + "x" + a.H + ", " + a.Rate + ", " + F(len) + " s: done in " + F(s) + " s, " + (b == null ? err : b.Frames + " of " + a.Frames + " frames, " + b.Rate));
                    if (!ok) continue;
                    Check(b.Tags == a.Tags && Math.Abs(b.Late - a.Late) < 0.003 && Math.Abs(ClipSeconds(to) - len) < 0.05, "  colours, timing and length are the same (" + b.Tags + ", " + F(b.Late) + " / " + F(a.Late) + " s late, " + F(ClipSeconds(to)) + " s)");
                    Check(AudioStreams(to) == AudioStreams(clip), "  all " + AudioStreams(clip) + " sound tracks");
                    Say("  " + Fmt.Size(new FileInfo(clip).Length) + " before, " + Fmt.Size(new FileInfo(to).Length) + " after");
                }
            }
            finally { Blur.Busy = busyWas; }
        }

        static void BlurClips(Core core)
        {
            string d = Path.Combine(dir, "blur"), listWas = BlurQueue.FileName, err, o;
            var busyWas = Blur.Busy;
            int blurWas = core.S.ClipBlur, triesWas = BlurQueue.SwapTries, waitWas = BlurQueue.SwapWaitMs, goWas = BlurQueue.LetGoMs;
            bool toasts = core.S.Toasts, playing = BlurQuietly();
            int cw = playing ? 320 : 640, ch = playing ? 180 : 360, len = playing ? 1 : 2;
            try
            {
                if (Directory.Exists(d)) Directory.Delete(d, true);
                Directory.CreateDirectory(d);
                BlurQueue.FileName = Path.Combine(d, "blur.txt");
                Blur.Busy = () => true;      // the graphics card's encoder is left to the real Sovereign
                core.S.Toasts = false;

                // ---- whole clips: 180 pictures a second in 240 fps, two named sound tracks, the colours a screen clip has, the picture a little late
                string clip = Path.Combine(d, "clip.mp4"), out1 = Path.Combine(d, "out.mp4");
                string make = "-hide_banner -loglevel error -y -itsoffset 0.05 -f lavfi -i \"testsrc2=s=" + cw + "x" + ch + ":r=180:d=" + len + ",scroll=h=0.01,fps=240,setparams=range=tv:colorspace=bt470bg:color_trc=iec61966-2-1:color_primaries=bt709\" -f lavfi -i sine=f=440:d=" + len + " -f lavfi -i sine=f=880:d=" + len + " -map 0:v -map 1:a -map 2:a "
                    + "-metadata:s:a:0 title=\"All audio\" -metadata:s:a:1 title=Microphone -metadata title=Test -c:v libx264 -preset veryfast -crf 18 -pix_fmt yuv420p -c:a aac ";
                Engine.Run(Paths.FFmpeg, make + "\"" + clip + "\"", 60000, out err);
                Func<string, Blur.Film> look = f => Blur.Look(f) ?? new Blur.Film();
                Func<string, string> sound = f => { string m; Engine.Run(Paths.FFmpeg, "-v error -i \"" + f + "\" -map 0:a -c copy -f streamhash -hash md5 -", 20000, out m); return m.Trim(); };
                Func<string, string> names = f => { string m; Engine.Run(Paths.FFprobe, "-v error -show_entries stream_tags=title,handler_name:format_tags=title -of csv=p=0 \"" + f + "\"", 20000, out m); return m.Replace("\r", "").Trim(); };
                Blur.Film a = look(clip);
                Check(a.Frames > 235 * len && Math.Abs(a.Fps - 240) < 0.01 && a.Late > 0.02 && a.Tags.Contains("bt470bg"), "a 240 fps clip to work on (" + a.Frames + " frames, " + a.Rate + ", " + a.Tags + ", " + F(a.Late) + " s late)");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                string vcodec = Engine.EditCodec(core.Engine.EditPipelineId);
                Check(ColorSets.Render(clip, out1, null, 1, 50, 0, 0, vcodec, 160, out err), "motion blur on it (" + F(sw.Elapsed.TotalSeconds) + " s)" + (err != "" ? ": " + err : ""));
                Blur.Film b1 = look(out1);
                Check(b1.Rate == a.Rate && Math.Abs(b1.Frames - a.Frames) <= 1 && b1.W == a.W && b1.H == a.H, "it's still 240 fps, every frame of it (" + b1.Frames + " of " + a.Frames + ", " + b1.Rate + ")");
                Check(b1.Tags == a.Tags && Math.Abs(b1.Late - a.Late) < 0.003, "its colours and its timing are the same (" + b1.Tags + ", " + F(b1.Late) + " s)");
                Check(sound(out1) == sound(clip) && sound(clip).Length > 40, "the sound is copied exactly, both tracks");
                Check(names(out1) == names(clip), "with their names (" + names(out1).Replace("\n", " / ") + ")");
                double diff = MeanDiff(ColorSets.Frame(clip, 0.5, BW, BH), ColorSets.Frame(out1, 0.5, BW, BH));
                Check(diff > 0.3, "and the moving parts are blurred (" + F(diff) + " levels)");

                foreach (string ext in new[] { ".mkv", ".mov" })
                {
                    string c2 = Path.Combine(d, "clip" + ext), o2 = Path.Combine(d, "out" + ext);
                    Engine.Run(Paths.FFmpeg, "-v error -y -i \"" + clip + "\" -map 0 -c copy \"" + c2 + "\"", 20000, out o);
                    bool ok = ColorSets.Render(c2, o2, null, 1, 25, 0, 0, vcodec, 160, out err);
                    Check(ok && Math.Abs(look(o2).Fps - 240) < 0.5 && AudioStreams(o2) == 2 && Math.Abs(ClipSeconds(o2) - ClipSeconds(c2)) < 0.05, "the same for " + ext.Substring(1).ToUpperInvariant() + " (" + look(o2).Rate + ", " + F(ClipSeconds(o2)) + " of " + F(ClipSeconds(c2)) + " s)" + (err != "" ? ": " + err : ""));
                }
                string part = Path.Combine(d, "part.mp4");
                Check(ColorSets.Render(clip, part, null, 1, 100, 0.1, 0.9, vcodec, 160, out err) && Math.Abs(ClipSeconds(part) - 0.8) < 0.06 && look(part).Rate == "240/1" && AudioStreams(part) == 2, "a marked part of it: " + F(ClipSeconds(part)) + " s");

                // ---- no graphics card for it: frames are mixed, still at the clip's own rate
                Blur.TestNoCard = true;
                string plain = Path.Combine(d, "plain.mp4");
                try { Check(ColorSets.Render(clip, plain, null, 1, 50, 0, 0, vcodec, 160, out err) && look(plain).Rate == "240/1" && Math.Abs(look(plain).Frames - a.Frames) <= 2, "without a graphics card for it, frames are mixed and it's still 240 fps" + (err != "" ? ": " + err : "")); }
                finally { Blur.TestNoCard = false; }

                // ---- told to stop half way: nothing is left behind
                int asked = 0; string half = Path.Combine(d, "half.mp4");
                Check(!ColorSets.Render(clip, half, ".mp4", null, 1, 50, 0, 0, vcodec, 160, 60000, true, () => ++asked < 100, out err) && err == ColorSets.Stopped && !File.Exists(half) && !File.Exists(half + ".part"), "told to stop, it stops at once and leaves nothing");

                // ---- the queue
                BlurQueue.SwapTries = 40; BlurQueue.SwapWaitMs = 100; BlurQueue.LetGoMs = 1500;
                bool game = true;
                Func<Func<bool>, int, bool> soon = (f, ms) => { for (int i = 0; i < ms / 50; i++) { if (f()) return true; Thread.Sleep(50); } return f(); };
                var when = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
                Func<string, string> fresh = n => { string p = Path.Combine(d, n); File.Copy(clip, p, true); File.SetLastWriteTimeUtc(p, when); return p; };
                long size = new FileInfo(clip).Length;
                Func<string, bool> blurred = p => File.Exists(p) && new FileInfo(p).Length != size;
                string q1 = fresh("q1.mp4"), q2 = fresh("q2.mp4"), q3 = fresh("q3.mp4");
                var q = new BlurQueue(core, () => game);
                core.S.ClipBlur = 0;
                Check(!q.Add(q1) && q.Left == 0, "switched off, a clip is left alone");
                core.S.ClipBlur = 50;
                Check(q.Add(q1) && q.Add(q2) && q.Add(q3) && q.Add(q1) && q.Left == 3, "switched on, clips wait their turn, each once");
                Thread.Sleep(600);
                Check(!blurred(q1) && q.Left == 3 && q.Waiting && File.ReadAllLines(BlurQueue.FileName).Length == 3, "in a game nothing starts, and the list is kept for the next start");
                string moved = Path.Combine(d, "q2 renamed.mp4");
                q.Free(q2); File.Move(q2, moved); q.Moved(q2, moved);
                q.Free(q3); q.Drop(q3); File.Delete(q3);
                // the app closes and opens again
                var list = File.ReadAllLines(BlurQueue.FileName);
                Check(list.Length == 2 && list.Any(l => l == "50|" + moved), "a renamed clip is followed, a deleted one is forgotten");
                game = false;
                bool first = soon(() => blurred(q1), 25000);
                Check(first && File.GetLastWriteTimeUtc(q1) == when && look(q1).Rate == "240/1", "after the game it goes on by itself, in place, and the clip keeps the time it was saved");
                Check(soon(() => q.Left == 0, 30000) && blurred(moved) && !File.Exists(BlurQueue.FileName), "the renamed one too, and then the list is empty");
                Check(Directory.GetFiles(d, "*.blur*").Length == 0, "nothing is left beside them");

                File.WriteAllLines(BlurQueue.FileName, new[] { "50|" + fresh("q4.mp4"), "25|" + Path.Combine(d, "gone.mp4"), "nonsense" });
                var open = new FileStream(Path.Combine(d, "q4.mp4"), FileMode.Open, FileAccess.Read, FileShare.Read);
                var again = new BlurQueue(core, () => false);
                Check(again.Left == 1, "what was left is picked up at the next start");
                bool ready = soon(() => File.Exists(Path.Combine(d, "q4.mp4.blur")), 25000);
                Thread.Sleep(300);
                Check(ready && !blurred(Path.Combine(d, "q4.mp4")), "a clip that's open in the player is left alone while it is");
                open.Dispose();
                Check(soon(() => again.Left == 0, 15000) && blurred(Path.Combine(d, "q4.mp4")), "and gets it once it's closed");

                // ---- letting go of a clip in the middle of it
                string q5 = Path.Combine(d, "q5.mp4");
                Engine.Run(Paths.FFmpeg, "-v error -y -stream_loop 9 -i \"" + clip + "\" -map 0 -c copy \"" + q5 + "\"", 30000, out o);
                again.Add(q5);
                Check(soon(() => again.Working && File.Exists(q5 + ".blur.part"), 15000), "a longer one is being worked on");
                sw.Restart(); again.Free(q5);
                string q5b = Path.Combine(d, "q5 b.mp4"); string why = "";
                try { File.Move(q5, q5b); again.Moved(q5, q5b); } catch (Exception ex) { why = ex.Message; }
                Check(why == "" && sw.Elapsed.TotalSeconds < 3, "renaming it works right away (" + F(sw.Elapsed.TotalSeconds) + " s)" + (why != "" ? ": " + why : ""));
                again.Free(q5b); again.Drop(q5b);

                Blur.TestNoCard = true;
                int asked2 = 0;
                try { Check(!ColorSets.Render(q5b, half, ".mp4", null, 1, 50, 0, 0, vcodec, 160, 60000, true, () => ++asked2 < 4, out err) && err == ColorSets.Stopped && !File.Exists(half + ".part"), "without a graphics card for it, it stops just as well"); }
                finally { Blur.TestNoCard = false; }

                // ---- the setting
                core.S.ClipBlur = 500; core.S.Normalize();
                Check(core.S.ClipBlur == 100 && Configs.Capture(core.S)["ClipBlur"] == "100" && !Configs.NotShared.Contains("ClipBlur"), "the setting stays within its range, and is in your configs");
                Check(new AppSettings().ClipBlur == 0, "it's off until you switch it on");
            }
            finally
            {
                BlurCard.Driver = 1;
                BlurQueue.FileName = listWas; Blur.Busy = busyWas; Blur.TestNoCard = false;
                core.S.ClipBlur = blurWas; core.S.Toasts = toasts;
                BlurQueue.SwapTries = triesWas; BlurQueue.SwapWaitMs = waitWas; BlurQueue.LetGoMs = goWas;
            }
        }
    }
}
