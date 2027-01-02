using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace Sovereign
{
    /// <summary>
    /// Makes a copy of a clip (or part of one) that fits a chat app's upload limit: 10 MB on Discord without Nitro.
    /// It picks the sharpest size and frame rate the limit allows, encodes to exactly that budget, checks the result
    /// and squeezes again if it came out too big. The copies live in %LOCALAPPDATA%\Sovereign\share and are tidied after two days.
    /// </summary>
    static class Share
    {
        static readonly object gate = new object();   // one at a time: they all want the same CPU or GPU

        public class Result
        {
            public bool Ok, Original;
            public string Path, Error = "", Detail = "";
            public long Bytes;
        }

        public static string Folder { get { return Path.Combine(Paths.Local, "share"); } }
        public static long LimitBytes(AppSettings s) { return (long)s.ShareLimitMB * 1000 * 1000; }

        /// <summary>Can this file go to Discord as it is? (small enough, and an MP4 that plays in the embed)</summary>
        public static bool Fits(AppSettings s, string path)
        {
            try { return new FileInfo(path).Length <= LimitBytes(s) * 0.98 && System.IO.Path.GetExtension(path).Equals(".mp4", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        public static Result Make(Core core, string src, double a, double b, bool background)
        {
            lock (gate)
            {
                try { return MakeLocked(core, src, a, b, background); }
                catch (Exception ex) { Log.Write("Share failed: " + ex); return new Result { Error = ex.Message }; }
            }
        }

        static Result MakeLocked(Core core, string src, double a, double b, bool background)
        {
            var s = core.S;
            string ff = Paths.FFmpeg;
            if (ff == null) return new Result { Error = "Sovereign's recording tools are missing" };
            CleanOld();

            double dur, fps; int w, h; string vcodec;
            Probe(src, out dur, out w, out h, out fps, out vcodec);
            if (dur <= 0 || w <= 0 || h <= 0) return new Result { Error = "Couldn't read this clip" };
            bool trimmed = b > a && (a > 0.05 || b < dur - 0.05);
            if (!trimmed) { a = 0; b = dur; }
            double len = b - a;
            long limit = LimitBytes(s);
            long size = new FileInfo(src).Length;

            // already small enough, and H.264 in MP4 so it plays right in the chat
            if (!trimmed && size <= limit * 0.98 && vcodec == "h264" && System.IO.Path.GetExtension(src).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
                return new Result { Ok = true, Original = true, Path = src, Bytes = size, Detail = "Already fits" };

            double totalKbps = limit * 0.92 * 8 / len / 1000;
            if (totalKbps < 300)
            {
                int most = (int)(limit * 0.92 * 8 / 400000);
                return new Result { Error = "This clip is too long to fit in " + s.ShareLimitMB + " MB. Trim it to about " + MainWindow.LengthText(most) + " or less first." };
            }
            int aKbps = totalKbps >= 2000 ? 128 : totalKbps >= 800 ? 96 : 64;
            double vKbps = totalKbps * 0.97 - aKbps;

            // the biggest picture and smoothest motion the budget can carry (about 0.045 bits per pixel)
            int[][] options = { new[] { 1080, 60 }, new[] { 720, 60 }, new[] { 1080, 30 }, new[] { 720, 30 }, new[] { 540, 30 }, new[] { 480, 30 }, new[] { 360, 30 } };
            int outH = Math.Min(360, h), outF = (int)Math.Min(30, Math.Round(fps));
            foreach (var o in options)
            {
                if (o[0] > h || o[1] > fps + 1) continue;
                double ow = Math.Round(w * o[0] / (double)h / 2) * 2;
                if (vKbps * 1000 / (ow * o[0] * o[1]) >= 0.045) { outH = o[0]; outF = o[1]; break; }
            }
            if (outF <= 0) outF = 30;

            var vf = new StringBuilder();
            if (outH < h) vf.Append("scale=-2:").Append(outH).Append(":flags=lanczos");
            if (outF < fps - 1) vf.Append(vf.Length > 0 ? "," : "").Append("fps=").Append(outF);
            string filters = vf.Length > 0 ? "-vf \"" + vf + "\" " : "";

            Directory.CreateDirectory(Folder);
            string name = System.IO.Path.GetFileNameWithoutExtension(src) + (trimmed ? (s.NoSpaces ? "_clip" : " (clip)") : "");
            string dst = System.IO.Path.Combine(Folder, name + ".mp4");
            string part = dst + ".part";
            string log = System.IO.Path.Combine(Folder, "pass-" + Process.GetCurrentProcess().Id);
            string pid = core.Engine.PipelineId ?? "";
            bool hw = background && (pid.StartsWith("nvenc") || pid.StartsWith("amf") || pid.StartsWith("qsv"));
            string input = string.Format(CultureInfo.InvariantCulture, "-hide_banner -loglevel error -y -ss {0:0.000} -i \"{1}\" -t {2:0.000} ", a, src, len);
            string audio = string.Format(CultureInfo.InvariantCulture, "-c:a aac -b:a {0}k -ac 2 -ar 48000 ", aKbps);

            long got = 0;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                int v = Math.Max(150, (int)vKbps);
                string rate = string.Format(CultureInfo.InvariantCulture, "-b:v {0}k -maxrate {1}k -bufsize {2}k ", v, (int)(v * 1.5), v * 2);
                string err; int code;
                var sw = Stopwatch.StartNew();
                if (hw)
                {
                    // while you play: the graphics card's encoder, one pass, at a constant bit rate (so the size is exact)
                    string enc = pid.StartsWith("nvenc") ? "-c:v h264_nvenc -preset p6 -tune hq -rc cbr -multipass fullres " + (pid.EndsWith(":basic") ? "" : "-spatial-aq 1 -bf 3 ")
                        : pid.StartsWith("amf") ? "-c:v h264_amf -quality quality -rc cbr "
                        : "-c:v h264_qsv -preset slow ";
                    rate = string.Format(CultureInfo.InvariantCulture, "-b:v {0}k -maxrate {0}k -bufsize {1}k ", v, v * 2);
                    code = Run(ff, input + "-map 0:v:0 -map 0:a:0? " + filters + enc + rate + "-pix_fmt yuv420p " + audio + "-movflags +faststart -f mp4 \"" + part + "\"", out err);
                }
                else
                {
                    // otherwise x264 in two passes: the best picture for a fixed size
                    string preset = len > 90 ? "faster" : "medium";
                    string x = "-c:v libx264 -preset " + preset + " " + rate + "-passlogfile \"" + log + "\" ";
                    code = Run(ff, input + "-map 0:v:0 " + filters + x + "-pass 1 -an -f null NUL", out err);
                    if (code == 0) code = Run(ff, input + "-map 0:v:0 -map 0:a:0? " + filters + x + "-pass 2 -pix_fmt yuv420p " + audio + "-movflags +faststart -f mp4 \"" + part + "\"", out err);
                }
                if (code != 0 || !File.Exists(part))
                {
                    Log.Write("Share encode failed (" + code + "): " + err);
                    TryDelete(part); CleanPass(log);
                    return new Result { Error = string.IsNullOrWhiteSpace(err) ? "The encoder stopped" : err.Trim().Split('\n')[0].Trim() };
                }
                got = new FileInfo(part).Length;
                Log.Write(string.Format(CultureInfo.InvariantCulture, "Share: {0} -> {1}p{2} at {3} kbps, {4} ({5:0.0} s, {6})", System.IO.Path.GetFileName(src), outH, outF, v, Fmt.Size(got), sw.Elapsed.TotalSeconds, hw ? "GPU" : "x264"));
                if (got <= limit * 0.985) break;
                vKbps = v * (limit * 0.92 / got) - 20;   // came out too big: aim lower by exactly the overshoot
            }
            CleanPass(log);
            if (got > limit) { TryDelete(part); return new Result { Error = "Couldn't get it under " + s.ShareLimitMB + " MB. Try a shorter part." }; }

            try { if (File.Exists(dst)) File.Delete(dst); }
            catch { dst = System.IO.Path.Combine(Folder, name + " " + DateTime.Now.ToString("HHmmss") + ".mp4"); }   // the old copy is still uploading somewhere
            File.Move(part, dst);
            return new Result { Ok = true, Path = dst, Bytes = got, Detail = outH + "p " + outF + " fps" };
        }

        static void Probe(string path, out double dur, out int w, out int h, out double fps, out string codec)
        {
            dur = 0; w = 0; h = 0; fps = 30; codec = "";
            string fp = Paths.FFprobe;
            if (fp == null) return;
            string outp;
            Engine.Run(fp, "-v error -select_streams v:0 -show_entries stream=codec_name,width,height,avg_frame_rate:format=duration -of default=nw=1 \"" + path + "\"", 15000, out outp);
            foreach (string raw in outp.Split('\n'))
            {
                string line = raw.Trim();
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq), v = line.Substring(eq + 1);
                if (k == "width") int.TryParse(v, out w);
                else if (k == "height") int.TryParse(v, out h);
                else if (k == "codec_name") codec = v.ToLowerInvariant();
                else if (k == "duration") double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out dur);
                else if (k == "avg_frame_rate")
                {
                    string[] f = v.Split('/');
                    double n, d;
                    if (f.Length == 2 && double.TryParse(f[0], NumberStyles.Float, CultureInfo.InvariantCulture, out n) && double.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d > 0 && n > 0) fps = n / d;
                }
            }
        }

        /// <summary>Runs ffmpeg below normal priority, so a game in front keeps its frame rate.</summary>
        static int Run(string exe, string args, out string stderr)
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, WorkingDirectory = Folder };
            using (var p = Process.Start(psi))
            {
                try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                var errSb = new StringBuilder();
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (errSb) errSb.AppendLine(e.Data); };
                p.OutputDataReceived += (s, e) => { };
                p.BeginErrorReadLine();
                p.BeginOutputReadLine();
                if (!p.WaitForExit(15 * 60 * 1000)) { try { p.Kill(); } catch { } stderr = "timed out"; return -1; }
                p.WaitForExit();
                lock (errSb) stderr = errSb.ToString();
                return p.ExitCode;
            }
        }

        static void CleanOld()
        {
            try
            {
                if (!Directory.Exists(Folder)) return;
                foreach (string f in Directory.GetFiles(Folder))
                    if ((DateTime.Now - File.GetLastWriteTime(f)).TotalDays > 2) TryDelete(f);
            }
            catch { }
        }

        static void CleanPass(string log) { TryDelete(log + "-0.log"); TryDelete(log + "-0.log.mbtree"); TryDelete(log + "-0.log.temp"); TryDelete(log + "-0.log.mbtree.temp"); }
        static void TryDelete(string f) { try { if (File.Exists(f)) File.Delete(f); } catch { } }
    }
}
