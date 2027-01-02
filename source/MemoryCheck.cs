using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace Sovereign
{
    // Self-test: the replay in memory.
    static partial class SelfCheck
    {
        static void MemoryTest()
        {
            Check(new AppSettings().ReplayStore == "disk", "the drive stays the default");
            string d = Path.Combine(dir, "memory");
            if (Directory.Exists(d)) Directory.Delete(d, true);
            Directory.CreateDirectory(d);
            // the same 11 s video: cut by ffmpeg as before, and as one stream through our pipe
            string enc = "-hide_banner -loglevel error -y -f lavfi -i \"testsrc2=s=640x360:r=30:d=11\" -f lavfi -i \"sine=f=440:r=48000:d=11\" -f lavfi -i \"sine=f=880:r=48000:d=11\" -map 0:v -map 1:a -map 2:a -c:v libx264 -preset ultrafast -threads 1 -crf 20 -g 60 -keyint_min 60 -force_key_frames \"expr:gte(t,n_forced*2)\" -c:a aac -b:a 128k ";
            string err1 = "", err2 = ""; int c1 = -1, c2 = -1;
            var store = new MemoryPieces { Folder = d };
            var reader = new PieceReader(store, 700, 2);
            var t = new Thread(() => c1 = Engine.Run(Ff, enc + "-f segment -segment_time 2 -segment_time_delta 0.05 -segment_format mpegts -reset_timestamps 0 \"" + Path.Combine(d, "disk_%03d.ts") + "\"", 60000, out err1));
            t.Start();
            c2 = Engine.Run(Ff, enc + "-f mpegts -flush_packets 1 -y \"" + reader.FfmpegPath + "\"", 60000, out err2);
            t.Join();
            Check(c1 == 0 && c2 == 0, "ffmpeg writes into the pipe" + (c1 == 0 && c2 == 0 ? "" : ": " + (err1 + err2).Trim()));
            WaitFor(() => store.List().All(p => p.Closed), 3000);
            string[] files = Directory.GetFiles(d, "disk_*.ts").OrderBy(f => f).ToArray();
            var mem = store.List();
            Check(mem.Count == files.Length && mem.Count == 6 && mem[0].Index == 700 && mem[5].Index == 705, "the same number of pieces as on the drive: " + mem.Count + " and " + files.Length);
            // picture for picture the same, alone and joined; pieces must also work without what came before
            Func<string, string, string> md5 = (file, map) => { string o; Engine.Run(Ff, "-hide_banner -loglevel error -i \"" + file + "\" -map " + map + " -f md5 -", 30000, out o); return o.Trim(); };
            string a = Path.Combine(d, "a.ts"), b = Path.Combine(d, "b.ts");
            using (var s = File.Create(a)) foreach (string f in files) { byte[] x = File.ReadAllBytes(f); s.Write(x, 0, x.Length); }
            using (var s = File.Create(b)) foreach (var p in mem) store.CopyTo(p, s);
            string va = md5(a, "0:v"), vb = md5(b, "0:v");
            Check(va == vb && va.StartsWith("MD5="), "joined, every picture is the same as with the drive");
            Check(md5(a, "0:a:0") == md5(b, "0:a:0") && md5(a, "0:a:1") == md5(b, "0:a:1"), "and every sample of both sound tracks");
            var alone = new List<string>();
            for (int i = 0; i < mem.Count; i++)
            {
                string f = Path.Combine(d, "one.ts");
                using (var s = File.Create(f)) store.CopyTo(mem[i], s);
                alone.Add(md5(f, "0:v") == md5(files[i], "0:v") ? "same" : "different");
            }
            Check(alone.All(x => x == "same"), "each piece plays by itself: " + string.Join(" ", alone));

            // to the drive: a recording, and what doesn't fit
            store.DiskFrom = mem[4].Created.Ticks; store.SpillNow();
            string seg = Path.Combine(d, "seg_0000000704.ts");
            Check(store.Count == 4 && File.Exists(seg) && Math.Abs((File.GetCreationTimeUtc(seg) - mem[4].Created).TotalMilliseconds) < 2, "during a recording the pieces go to the drive, with their own time");
            store.DiskFrom = long.MaxValue;
            store.Clear();
            store.Most = 40L << 20;
            var junk = new byte[188 * 1000];
            for (int i = 0; i < 30; i++) { var p = store.Open(1000 + i, DateTime.UtcNow); for (int k = 0; k < 16; k++) store.Append(p, junk, 0, junk.Length); p.Closed = true; store.SpillNow(); }
            int onDisk = Directory.GetFiles(d, "seg_0000001*.ts").Length;
            Check(store.Bytes <= 40L << 20 && store.Count + onDisk == 30 && store.List()[0].Index == 1000 + onDisk, "more than fits: the oldest " + onDisk + " of 30 pieces moved to the drive, the newest " + store.Count + " stayed in memory");
            store.Folder = Path.Combine(d, "nowhere"); store.Most = 20L << 20;
            store.SpillNow();
            Check(store.LastError != "" && store.Count + onDisk <= 30, "a drive that can't be written to doesn't stop anything");
            store.Clear();
            Check(store.Bytes == 0, "and it lets go of the memory");

            // how much it can take: a minute of 50 Mbit/s
            var fast = new MemoryPieces { Folder = d };
            var r2 = new PieceReader(fast, 1, 2, false);
            byte[] ts = File.ReadAllBytes(b);
            var sw = Stopwatch.StartNew(); long fed = 0;
            while (fed < 375L * 1000 * 1000) { for (int i = 0; i < ts.Length; i += 188 * 200) r2.Feed(i == 0 && ts.Length < 188 * 200 ? ts : Part(ts, i, 188 * 200), Math.Min(188 * 200, ts.Length - i)); fed += ts.Length; while (fast.Count > 5) fast.Drop(fast.List()[0]); }
            double mb = fed / 1e6 / sw.Elapsed.TotalSeconds;
            Check(mb > 200, "it handles " + mb.ToString("0", CultureInfo.InvariantCulture) + " MB a second; a recording needs about 5");
            fast.Clear();
            Directory.Delete(d, true);
        }

        static byte[] Part(byte[] b, int at, int n) { var r = new byte[Math.Min(n, b.Length - at)]; Buffer.BlockCopy(b, at, r, 0, r.Length); return r; }

        /// <summary>A real recording with the replay in memory.</summary>
        static void MemoryLive(Core core)
        {
            string buf = Path.Combine(dir, "memory-buffer");
            var eng = LiveEngine(core, "auto", 60, buf, e => { e.Cfg.ReplayStore = "memory"; e.Cfg.ReplaySeconds = 8; });
            try
            {
                Check(eng.IsRunning, "it records at " + eng.TargetFps + " FPS");
                using (var tone = new System.Media.SoundPlayer(new MemoryStream(Tone(10, 440, Amp))))
                {
                    tone.Load(); tone.Play();
                    double moves = Stage.Moving(eng.Display, 9, false);
                }
                Check(Directory.GetFiles(buf).Length == 0 && eng.Memory.Count >= 4, "nothing on the drive, " + eng.Memory.Count + " pieces and " + Fmt.Size(eng.Memory.Bytes) + " in memory");
                var r = eng.SaveReplay(DateTime.UtcNow);
                Check(r.Ok && r.Parts <= 1, "a clip saves" + (r.Ok ? "" : ": " + r.Error));
                if (r.Ok)
                {
                    var info = MediaTools.Probe(r.Path);
                    float[] x = Pcm(r.Path, 0);
                    int best = 0, from = 0, zero = 0;
                    for (int i = 0; i < x.Length; i++) { if (Math.Abs(x[i]) <= 1e-5f) { if (++zero >= 96) from = i + 1; } else zero = 0; if (zero == 0) best = Math.Max(best, i - from + 1); }
                    Check(info.Duration > 7 && info.Duration < 14 && best > 48000 * 6, info.Duration.ToString("0.0", CultureInfo.InvariantCulture) + " s long, " + (best / 48000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s of unbroken sound");
                    File.Delete(r.Path);
                }
                eng.StartRecording();
                Thread.Sleep(7500);
                int onDisk = Directory.GetFiles(buf, "seg_*.ts").Length;
                Check(onDisk >= 2, "a recording goes to the drive as it runs: " + onDisk + " pieces");
                r = eng.StopRecording();
                Check(r.Ok && r.Seconds > 6 && r.Seconds < 14, "and saves in one piece" + (r.Ok ? ", " + r.Seconds.ToString("0.0", CultureInfo.InvariantCulture) + " s" : ": " + r.Error));
                if (r.Ok) { var info = MediaTools.Probe(r.Path); Check(Math.Abs(info.Duration - r.Seconds) < 1.5, "with all of it in the file (" + info.Duration.ToString("0.0", CultureInfo.InvariantCulture) + " s)"); File.Delete(r.Path); }
            }
            finally { eng.Stop(); Thread.Sleep(700); try { Directory.Delete(buf, true); } catch { } }
        }
    }
}
