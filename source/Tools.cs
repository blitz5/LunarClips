using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Sovereign
{
    /// <summary>What ffprobe says about a video: its length, picture, and the kind of each stream.</summary>
    public class MediaInfo
    {
        public double Duration, Fps;
        public int W, H;
        public string VCodec = "";
        public List<string> Audio = new List<string>();   // each sound track's codec, in order
        public List<string> AudioTitles = new List<string>();   // and its name, or ""
        public bool HasVideo { get { return W > 0 && H > 0; } }
        /// <summary>Two videos with the same signature can be joined without re-encoding.</summary>
        public string Signature { get { return W + "x" + H + "|" + VCodec + "|" + Math.Round(Fps) + "|" + string.Join(",", Audio); } }
    }

    /// <summary>One utility running: how far it is, and how it ended.</summary>
    public class ToolJob
    {
        public volatile bool Cancel;
        public double Progress = -1;   // 0..1, or -1 while it can't tell
        public volatile bool Done;
        public bool Ok, CanCancel = true;
        public string Output = "", Error = "", Note = "";
        public long Bytes;
        public string What = "";
        public readonly Stopwatch Clock = Stopwatch.StartNew();
    }

    /// <summary>The Utilities page's jobs, all with ffmpeg: each makes a new file next to the original (or in your clips
    /// folder when that folder can't be written to); the original is never changed.</summary>
    static class MediaTools
    {
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        public const int MaxJoin = 20, MaxGifSeconds = 30;

        public static MediaInfo Probe(string path)
        {
            var info = new MediaInfo();
            string fp = Paths.FFprobe;
            if (fp == null || !File.Exists(path)) return info;
            string outp;
            Engine.Run(fp, "-v error -show_entries stream=codec_type,codec_name,width,height,avg_frame_rate:stream_tags=title,name,handler_name:format=duration -of json \"" + path + "\"", 20000, out outp);
            try
            {
                int start = outp.IndexOf('{');
                if (start < 0) return info;
                var root = new JavaScriptSerializer().DeserializeObject(outp.Substring(start)) as Dictionary<string, object>;
                if (root == null) return info;
                object o;
                if (root.TryGetValue("format", out o) && o is Dictionary<string, object>)
                {
                    object d;
                    if (((Dictionary<string, object>)o).TryGetValue("duration", out d)) double.TryParse(Convert.ToString(d, CI), NumberStyles.Float, CI, out info.Duration);
                }
                if (root.TryGetValue("streams", out o) && o is object[])
                {
                    foreach (var so in (object[])o)
                    {
                        var st = so as Dictionary<string, object>;
                        if (st == null) continue;
                        string type = Get(st, "codec_type"), codec = Get(st, "codec_name").ToLowerInvariant();
                        if (type == "video" && !info.HasVideo && codec != "mjpeg" && codec != "png")   // not a cover picture
                        {
                            int.TryParse(Get(st, "width"), out info.W);
                            int.TryParse(Get(st, "height"), out info.H);
                            info.VCodec = codec;
                            string[] f = Get(st, "avg_frame_rate").Split('/');
                            double n, dd;
                            if (f.Length == 2 && double.TryParse(f[0], NumberStyles.Float, CI, out n) && double.TryParse(f[1], NumberStyles.Float, CI, out dd) && dd > 0) info.Fps = n / dd;
                        }
                        else if (type == "audio")
                        {
                            info.Audio.Add(codec);
                            object tg;
                            var tags = st.TryGetValue("tags", out tg) ? tg as Dictionary<string, object> : null;
                            string title = "";
                            if (tags != null) foreach (string k in new[] { "title", "name", "handler_name" }) if (title == "") title = Get(tags, k);
                            info.AudioTitles.Add(title == "SoundHandler" ? "" : title);
                        }
                    }
                }
            }
            catch (Exception ex) { Log.Write("Probe: " + ex.Message); }
            return info;
        }

        static string Get(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CI) : ""; }

        /// <summary>Where a new file goes: "name (tag).ext" beside the original, numbered if that's taken.</summary>
        public static string OutputFor(AppSettings s, string src, string tag, string ext)
        {
            string dir = Path.GetDirectoryName(src);
            if (!CanWrite(dir)) { dir = s.ClipsFolder; try { Directory.CreateDirectory(dir); } catch { } }
            string name = Path.GetFileNameWithoutExtension(src) + (s.NoSpaces ? "_" + tag.Replace(' ', '_') : " (" + tag + ")");
            string p = Path.Combine(dir, name + ext);
            for (int i = 2; File.Exists(p) || File.Exists(p + ".part"); i++) p = Path.Combine(dir, name + (s.NoSpaces ? "_" : " ") + i + ext);
            return p;
        }

        static bool CanWrite(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
                string t = Path.Combine(dir, ".sovereign-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                File.WriteAllText(t, "");
                File.Delete(t);
                return true;
            }
            catch { return false; }
        }

        /// <summary>Runs ffmpeg into dst (written as dst.part, then renamed), following its progress through the job.</summary>
        static bool Ff(ToolJob job, string args, string dst, double duration)
        {
            string ff = Paths.FFmpeg;
            if (ff == null) { job.Error = "Sovereign's video tools are missing"; return false; }
            string part = dst + ".part";
            var psi = new ProcessStartInfo(ff, "-hide_banner -loglevel error -nostats -progress pipe:1 -y " + args + " \"" + part + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            var err = new StringBuilder();
            int code;
            using (var p = Process.Start(psi))
            {
                try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
                p.OutputDataReceived += (s, e) =>
                {
                    if (e.Data == null || duration <= 0) return;
                    long us;
                    if (e.Data.StartsWith("out_time_us=") && long.TryParse(e.Data.Substring(12), out us)) job.Progress = Math.Max(0, Math.Min(0.99, us / 1e6 / duration));
                };
                p.BeginErrorReadLine();
                p.BeginOutputReadLine();
                while (!p.WaitForExit(100))
                {
                    if (job.Cancel || job.Clock.Elapsed.TotalMinutes > 60) { try { p.Kill(); } catch { } p.WaitForExit(3000); break; }
                }
                p.WaitForExit();
                code = p.HasExited ? p.ExitCode : -1;
            }
            if (job.Cancel) { TryDelete(part); job.Error = "Stopped"; return false; }
            if (code != 0 || !File.Exists(part) || new FileInfo(part).Length == 0)
            {
                TryDelete(part);
                string e1;
                lock (err) e1 = err.ToString().Trim();
                Log.Write("Utility failed (" + code + "): " + e1);
                job.Error = e1.Length > 0 ? "ffmpeg: " + e1.Split('\n')[0].Trim() : "The encoder stopped";
                if (job.Error.Length > 160) job.Error = job.Error.Substring(0, 160) + "…";
                return false;
            }
            try { File.Move(part, dst); }
            catch (Exception ex) { TryDelete(part); job.Error = ex.Message; return false; }
            job.Output = dst;
            job.Bytes = new FileInfo(dst).Length;
            job.Progress = 1;
            job.Ok = true;
            return true;
        }

        static void TryDelete(string f) { try { if (File.Exists(f)) File.Delete(f); } catch { } }

        static string Q(string path) { return "\"" + path + "\""; }

        /// <summary>A GIF of part of a video: "last", "first" or "all" (up to 30 s), width in pixels, frames a second.</summary>
        public static void Gif(AppSettings s, ToolJob job, string src, string part, int seconds, int width, int fps)
        {
            var info = Probe(src);
            if (!info.HasVideo || info.Duration <= 0) { job.Error = "Couldn't read this video"; return; }
            double len = Math.Min(part == "all" ? MaxGifSeconds : seconds, info.Duration);
            double start = part == "last" ? Math.Max(0, info.Duration - len) : 0;
            int w = Math.Min(width, info.W);
            int f = (int)Math.Max(1, Math.Min(fps, Math.Round(info.Fps > 0 ? info.Fps : fps)));
            string vf = string.Format(CI, "fps={0},scale={1}:-1:flags=lanczos,split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=sierra2_4a:diff_mode=rectangle", f, w);
            string dst = OutputFor(s, src, "gif", ".gif");
            Ff(job, string.Format(CI, "-ss {0:0.000} -t {1:0.000} -i {2} -an -vf \"{3}\" -loop 0 -f gif", start, len, Q(src), vf), dst, len);
            if (job.Ok) job.Note = string.Format(CI, "{0:0.#} s, {1} px wide, {2} fps", len, w, f);
        }

        /// <summary>The sound of a video (its first track: in Sovereign's clips that's everything mixed) as an MP3.</summary>
        public static void Mp3(AppSettings s, ToolJob job, string src, int kbps)
        {
            var info = Probe(src);
            if (info.Audio.Count == 0) { job.Error = info.Duration > 0 ? "This video has no sound" : "Couldn't read this file"; return; }
            string dst = OutputFor(s, src, "sound", ".mp3");
            Ff(job, string.Format(CI, "-i {0} -map 0:a:0 -vn -c:a libmp3lame -b:a {1}k -f mp3", Q(src), kbps), dst, info.Duration);
            if (job.Ok) job.Note = kbps + " kbps";
        }

        /// <summary>Any video as an MP4 that plays everywhere: the picture and sound copied as they are when an MP4 can
        /// hold them (fast, nothing lost), otherwise made again as H.264 and AAC.</summary>
        public static void ToMp4(AppSettings s, ToolJob job, string src)
        {
            var info = Probe(src);
            if (!info.HasVideo) { job.Error = info.Duration > 0 ? "There's no picture in this file. For sound only, use MP3." : "Couldn't read this video"; return; }
            bool copyV = info.VCodec == "h264" || info.VCodec == "hevc";
            bool copyA = info.Audio.All(x => x == "aac" || x == "mp3");
            if (copyV && copyA && Path.GetExtension(src).Equals(".mp4", StringComparison.OrdinalIgnoreCase)) { job.Error = "It's already an MP4 that plays everywhere"; return; }
            string dst = OutputFor(s, src, "mp4", ".mp4");
            string v = copyV ? "-c:v copy" + (info.VCodec == "hevc" ? " -tag:v hvc1" : "") : "-c:v libx264 -crf 20 -preset medium -pix_fmt yuv420p";
            string a = info.Audio.Count == 0 ? "" : copyA ? " -c:a copy" : " -c:a aac -b:a 192k";
            Ff(job, "-i " + Q(src) + " -map 0:v:0 -map 0:a? " + v + a + " -movflags +faststart -f mp4", dst, info.Duration);
            if (job.Ok) job.Note = copyV && copyA ? "copied as it was, nothing lost" : copyV ? "picture copied, sound made again" : "made again as H.264";
        }

        /// <summary>Videos one after another, in the order given: copied together when they're alike (instant, nothing
        /// lost), otherwise each made again to match the first one's size and frame rate.</summary>
        public static void Join(AppSettings s, ToolJob job, IList<string> files)
        {
            if (files.Count < 2) { job.Error = "Pick two or more videos"; return; }
            if (files.Count > MaxJoin) { job.Error = "Up to " + MaxJoin + " videos at a time"; return; }
            var infos = files.Select(Probe).ToList();
            int bad = infos.FindIndex(i => !i.HasVideo || i.Duration <= 0);
            if (bad >= 0) { job.Error = "Couldn't read " + Path.GetFileName(files[bad]); return; }
            double total = infos.Sum(i => i.Duration);
            string dst = OutputFor(s, files[0], "joined", ".mp4");
            bool alike = infos.All(i => i.Signature == infos[0].Signature) && (infos[0].VCodec == "h264" || infos[0].VCodec == "hevc") && infos[0].Audio.All(a => a == "aac" || a == "mp3");
            if (alike)
            {
                string list = Path.Combine(Path.GetTempPath(), "sovereign-join-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".txt");
                try
                {
                    File.WriteAllText(list, string.Join("\n", files.Select(f => "file '" + f.Replace("'", "'\\''") + "'")), new UTF8Encoding(false));
                    Ff(job, "-f concat -safe 0 -i " + Q(list) + " -map 0 -c copy" + (infos[0].VCodec == "hevc" ? " -tag:v hvc1" : "") + " -movflags +faststart -f mp4", dst, total);
                }
                finally { TryDelete(list); }
                if (job.Ok) { job.Note = files.Count + " videos, copied together"; return; }
                if (job.Cancel) return;
                job.Error = ""; job.Progress = -1;   // copying didn't work: make them again instead
            }
            var first = infos[0];
            int W = first.W / 2 * 2, H = first.H / 2 * 2;
            int F = (int)Math.Max(1, Math.Min(60, Math.Round(first.Fps > 0 ? first.Fps : 30)));
            var inputs = new StringBuilder();
            var fc = new StringBuilder();
            var cat = new StringBuilder();
            for (int i = 0; i < files.Count; i++)
            {
                inputs.Append("-i ").Append(Q(files[i])).Append(' ');
                fc.AppendFormat(CI, "[{0}:v:0]scale={1}:{2}:force_original_aspect_ratio=decrease,pad={1}:{2}:(ow-iw)/2:(oh-ih)/2,setsar=1,fps={3},format=yuv420p[v{0}];", i, W, H, F);
                if (infos[i].Audio.Count > 0) fc.AppendFormat(CI, "[{0}:a:0]aformat=sample_rates=48000:channel_layouts=stereo[a{0}];", i);
                else fc.AppendFormat(CI, "anullsrc=r=48000:cl=stereo,atrim=0:{1:0.000}[a{0}];", i, infos[i].Duration);
                cat.AppendFormat(CI, "[v{0}][a{0}]", i);
            }
            fc.Append(cat).AppendFormat(CI, "concat=n={0}:v=1:a=1[v][a]", files.Count);
            Ff(job, inputs + "-filter_complex \"" + fc + "\" -map [v] -map [a] -c:v libx264 -crf 20 -preset medium -c:a aac -b:a 192k -movflags +faststart -f mp4", dst, total);
            if (job.Ok) job.Note = files.Count + " videos, made again at " + H + "p " + F + " fps";
        }

        /// <summary>A copy small enough for Discord (Sovereign's Copy for Discord, kept as a file beside the original).</summary>
        public static void Shrink(Core core, ToolJob job, string src)
        {
            job.CanCancel = false;
            var r = Share.Make(core, src, 0, 0, false);
            if (!r.Ok) { job.Error = r.Error ?? "Couldn't make it smaller"; return; }
            if (r.Original) { job.Ok = true; job.Output = src; job.Bytes = r.Bytes; job.Note = "it already fits under " + core.S.ShareLimitMB + " MB: nothing to do"; return; }
            string dst = OutputFor(core.S, src, "small", ".mp4");
            try { File.Copy(r.Path, dst); }
            catch (Exception ex) { job.Error = ex.Message; return; }
            job.Ok = true; job.Output = dst; job.Bytes = new FileInfo(dst).Length; job.Progress = 1;
            job.Note = r.Detail;
        }

        public const string VideoFilter = "Videos|*.mp4;*.mkv;*.mov;*.webm;*.avi;*.m4v;*.wmv;*.flv;*.ts;*.mts;*.m2ts;*.3gp|All files|*.*";

        public static bool LooksLikeVideo(string path)
        {
            string e = Path.GetExtension(path).ToLowerInvariant();
            return new[] { ".mp4", ".mkv", ".mov", ".webm", ".avi", ".m4v", ".wmv", ".flv", ".ts", ".mts", ".m2ts", ".3gp" }.Contains(e);
        }
    }

    partial class MainWindow
    {
        static readonly Dictionary<string, ToolJob> toolJobs = new Dictionary<string, ToolJob>();
        static string gifPart = "last", gifSize = "480", mp3Rate = "192";

        /// <summary>The snapshot: one job done, one part-way (made up: no files are made).</summary>
        public static void SnapshotTools()
        {
            toolJobs["gif"] = new ToolJob { Done = true, Ok = true, Output = "C:\\Clips\\Clutch 1v3 (gif).gif", Bytes = 2460000, Note = "5 s, 480 px wide, 15 fps", What = "Clutch 1v3.mp4" };
            toolJobs["mp4"] = new ToolJob { Progress = 0.46, What = "Old capture.mkv" };
        }

        /// <summary>Utilities: quick jobs for any video, each one a row you can also drop files on.</summary>
        FrameworkElement UtilitiesPage()
        {
            var S = core.S;
            StackPanel body;
            var page = Page("Utilities", "Quick jobs for any video on your PC, Sovereign's clips or anything else. Each one makes a new file next to the original, which is never changed. You can drop files on a row too.", out body);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            var updates = new List<Action>();
            timer.Tick += (s, e) => { foreach (var u in updates) u(); };
            page.Loaded += (s, e) => timer.Start();
            page.Unloaded += (s, e) => timer.Stop();

            body.Children.Add(ToolRow(updates, "shrink", "\uE72D", "Shrink for Discord", null,
                UI.Segmented(new[] { new[] { "10", "10 MB" }, new[] { "50", "50 MB" }, new[] { "500", "500 MB" } }, S.ShareLimitMB.ToString(CultureInfo.InvariantCulture), v => { S.ShareLimitMB = int.Parse(v); Changed(); Reload(); }),
                false, (job, files) => MediaTools.Shrink(core, job, files[0])));
            body.Children.Add(ToolRow(updates, "gif", "\uF4A9", "Make a GIF", "?Up to " + MediaTools.MaxGifSeconds + " seconds",
                UI.HStack(UI.Combo(new[] { new[] { "last", "The last 5 s" }, new[] { "last10", "The last 10 s" }, new[] { "first", "The first 10 s" }, new[] { "all", "All of it" } }, gifPart, v => gifPart = v, 140),
                          UI.Combo(new[] { new[] { "320", "Small" }, new[] { "480", "Medium" }, new[] { "640", "Large" } }, gifSize, v => gifSize = v, 100)),
                false, (job, files) =>
                {
                    string p = gifPart == "last10" ? "last" : gifPart;
                    int secs = gifPart == "last" ? 5 : 10;
                    int w = int.Parse(gifSize);
                    MediaTools.Gif(core.S, job, files[0], p, secs, w, w >= 640 ? 20 : 15);
                }));
            body.Children.Add(ToolRow(updates, "mp4", "\uE8AB", "Convert to MP4", "?MKV, MOV, WebM, AVI and others",
                null, false, (job, files) => MediaTools.ToMp4(core.S, job, files[0])));
            body.Children.Add(ToolRow(updates, "join", "\uE71B", "Join videos", "?One after another, oldest first",
                null, true, (job, files) => MediaTools.Join(core.S, job, files.OrderBy(f => { try { return File.GetLastWriteTimeUtc(f); } catch { return DateTime.MinValue; } }).ToList())));
            body.Children.Add(ToolRow(updates, "mp3", "\uE8D6", "Get the sound as MP3", null,
                UI.Combo(new[] { new[] { "128", "128 kbps" }, new[] { "192", "192 kbps" }, new[] { "320", "320 kbps" } }, mp3Rate, v => mp3Rate = v, 120),
                false, (job, files) => MediaTools.Mp3(core.S, job, files[0], int.Parse(mp3Rate))));
            return page;
        }

        /// <summary>One utility: its options, a button to pick files, and (once it's run) how it's going or what it made.</summary>
        Border ToolRow(List<Action> updates, string key, string glyph, string title, string desc, FrameworkElement options, bool many, Action<ToolJob, List<string>> work)
        {
            ToolJob job;
            toolJobs.TryGetValue(key, out job);
            Action<List<string>> start = null;
            var pick = UI.Btn(many ? "Choose videos" : "Choose a video", "Btn", () =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = MediaTools.VideoFilter, Multiselect = many };
                try { if (Directory.Exists(core.S.ClipsFolder)) dlg.InitialDirectory = core.S.ClipsFolder; } catch { }
                if (dlg.ShowDialog(this) == true) start(dlg.FileNames.ToList());
            }, "\uE8E5");
            pick.ToolTip = "Or drop it on this row. The original never changes";
            var controls = options != null ? UI.HStack(options, pick) : UI.HStack(pick);
            var row = UI.Row(title, desc, controls);
            var top = row.Child;
            row.Child = null;

            // how it's going, or what it made
            var bar = new Border { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            bar.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            var barBack = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = UI.B("SoftLineBrush"), Child = bar, Width = 220, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            var status = new TextBlock { FontSize = 12.5, Foreground = UI.B("DimBrush"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var cancel = UI.Btn("Stop", "Btn", () => { ToolJob j; if (toolJobs.TryGetValue(key, out j)) j.Cancel = true; });
            var show = UI.Btn("Show in folder", "Btn", () => { ToolJob j; if (toolJobs.TryGetValue(key, out j) && File.Exists(j.Output)) Core.Reveal(j.Output); }, "\uE838");
            var copy = UI.Btn(null, "Btn", () => { ToolJob j; if (toolJobs.TryGetValue(key, out j) && File.Exists(j.Output)) { core.CopyToClipboard(j.Output); Toast.Show(core, "Copied", "Paste it into Discord or a folder", null, null, false, "\uE8C8"); } }, "\uE8C8");
            copy.ToolTip = "Copy the file, to paste in Discord or a folder";
            var line = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = true };
            var right = UI.HStack(cancel, show, copy);
            DockPanel.SetDock(right, Dock.Right);
            DockPanel.SetDock(barBack, Dock.Left);
            line.Children.Add(right);
            line.Children.Add(barBack);
            line.Children.Add(status);

            Action update = () =>
            {
                ToolJob j;
                if (!toolJobs.TryGetValue(key, out j)) { line.Visibility = Visibility.Collapsed; pick.IsEnabled = true; return; }
                line.Visibility = Visibility.Visible;
                bool running = !j.Done;
                pick.IsEnabled = !running;
                barBack.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
                cancel.Visibility = running && j.CanCancel ? Visibility.Visible : Visibility.Collapsed;
                show.Visibility = copy.Visibility = !running && j.Ok && File.Exists(j.Output) ? Visibility.Visible : Visibility.Collapsed;
                if (running)
                {
                    double p = j.Progress;
                    bar.Width = p >= 0 ? p * 220 : 0;
                    if (p < 0) { bar.Width = 50; bar.Margin = new Thickness(((j.Clock.ElapsedMilliseconds / 8) % 220) - 25, 0, 0, 0); } else bar.Margin = new Thickness(0);
                    status.Text = j.What + (p >= 0 ? "  ·  " + Math.Round(p * 100) + " %" : "  ·  " + Math.Round(j.Clock.Elapsed.TotalSeconds) + " s");
                    status.Foreground = UI.B("DimBrush");
                }
                else if (j.Ok)
                {
                    status.Text = "Made " + Path.GetFileName(j.Output) + "  ·  " + Fmt.Size(j.Bytes) + (j.Note.Length > 0 ? "  ·  " + j.Note : "");
                    status.Foreground = UI.B("TextBrush");
                }
                else
                {
                    status.Text = j.Error.Length > 0 ? j.Error : "It didn't work";
                    status.Foreground = j.Error == "Stopped" ? UI.B("DimBrush") : UI.B("DangerBrush");
                }
                status.ToolTip = status.Text;
            };
            updates.Add(update);

            start = files =>
            {
                ToolJob old;
                if (toolJobs.TryGetValue(key, out old) && !old.Done) return;
                files = files.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (files.Count == 0) return;
                if (!many) files = files.Take(1).ToList();
                var j = new ToolJob { What = many ? files.Count + " videos" : Path.GetFileName(files[0]) };
                toolJobs[key] = j;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try { work(j, files); }
                    catch (Exception ex) { j.Error = ex.Message; Log.Write("Utility " + key + ": " + ex); }
                    j.Done = true;
                });
                update();
            };

            // drop files on the row
            row.AllowDrop = true;
            row.DragOver += (s, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            row.Drop += (s, e) =>
            {
                var dropped = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (dropped != null && pick.IsEnabled) start(dropped.Where(MediaTools.LooksLikeVideo).ToList());
            };

            var stack = new StackPanel();
            stack.Children.Add(top);
            stack.Children.Add(line);
            row.Child = stack;
            update();
            return row;
        }
    }
}
