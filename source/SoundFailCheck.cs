using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Sovereign
{
    // Self-test: Windows refusing a write to the sound pipe (it happened on a real PC, "Insufficient system resources").
    static partial class SelfCheck
    {
        static IOException Refused() { return new IOException("Insufficient system resources exist to complete the requested service.", unchecked((int)0x800705AA)); }

        /// <summary>A small made-up video with the real sound pipe beside it, put together the way instant replay does.</summary>
        static void SoundFailTest(Core core)
        {
            var cfg = AppSettings.Load();   // a copy: never saved
            cfg.DesktopAudio = true; cfg.MicAudio = false; cfg.VoiceChat = "off"; cfg.AudioCapture = "all"; cfg.AudioOffsetMs = 0;
            try
            {
                foreach (bool refuse in new[] { true, false })
                {
                    string file = Path.Combine(dir, refuse ? "refused.mkv" : "ended.mkv");
                    long failedAt = 0; bool once = false;
                    AudioPipe.TestWrite = at => { if (refuse && !once && at >= 3 * 48000) { once = true; Interlocked.Exchange(ref failedAt, Stopwatch.GetTimestamp()); throw Refused(); } };
                    using (var pipe = new AudioPipe(cfg, new AudioRouting(cfg, core.Games)))
                    {
                        pipe.Start();
                        string args = "-hide_banner -loglevel error -y -re -f lavfi -i testsrc2=size=320x180:rate=30 -probesize 32 -analyzeduration 0 -f f32le -sample_rate 48000 -ch_layout " + AudioPipe.Layout(pipe.Channels)
                            + " -i \"" + pipe.FfmpegPath + "\" -map 0:v -map 1:a -c:v libx264 -preset ultrafast -c:a aac -ac 2 " + Engine.Shortest + (refuse ? "" : "-t 2 ") + "\"" + file + "\"";
                        string err = ""; int code = -1; long ended = 0;
                        var t = new Thread(() => { code = Engine.Run(Ff, args, 15000, out err); ended = Stopwatch.GetTimestamp(); }) { IsBackground = true };
                        t.Start(); t.Join(20000);
                        double length = File.Exists(file) ? MediaTools.Probe(file).Duration : 0;
                        if (refuse)
                        {
                            double after = failedAt == 0 || ended == 0 ? 99 : (ended - failedAt) / (double)Stopwatch.Frequency;
                            Check(once && pipe.Failed != null, "a refused piece of sound is noticed");
                            Check(code == 0 && after < 2.5, "ffmpeg ends by itself " + after.ToString("0.0", CultureInfo.InvariantCulture) + " s later, not waiting for sound that won't come" + (code == 0 ? "" : " (" + code + " " + err.Trim() + ")"));
                            Check(length > 2.4 && length < 4, "and what was recorded until then is kept: " + length.ToString("0.0", CultureInfo.InvariantCulture) + " s");
                        }
                        else { Thread.Sleep(300); Check(code == 0 && length > 1.5 && pipe.Failed == null, "ffmpeg ending by itself isn't taken for a refusal"); }
                    }
                }
            }
            finally { AudioPipe.TestWrite = null; }
        }

        /// <summary>The whole way: a real capture, one refused piece of sound, and how long until it records again.</summary>
        static void SoundFailLive(Core core)
        {
            string buf = Path.Combine(dir, "soundfail-buffer"); Engine eng = null;
            try
            {
                eng = LiveEngine(core, "auto", 60, buf);
                Thread.Sleep(6000);
                bool once = false; var sw = new Stopwatch();
                AudioPipe.TestWrite = at => { if (!once) { once = true; sw.Start(); throw Refused(); } };
                bool down = WaitFor(() => once && !eng.IsRunning, 6000); double gone = sw.Elapsed.TotalSeconds;
                bool back = WaitFor(() => eng.IsRunning && Interlocked.Read(ref eng.FramesOut) > 5, 15000); double again = sw.Elapsed.TotalSeconds;
                Check(down && back && again < 6, "recording again " + again.ToString("0.0", CultureInfo.InvariantCulture) + " s after the sound was refused (the old capture ended after " + gone.ToString("0.0", CultureInfo.InvariantCulture) + " s)");
                Thread.Sleep(7000);
                var r = eng.SaveReplay(DateTime.UtcNow);
                double length = r.Ok ? MediaTools.Probe(r.Path).Duration : 0;
                Check(r.Ok && length > 4, "and a clip saves, with what came before it too: " + (r.Ok ? length.ToString("0.0", CultureInfo.InvariantCulture) + " s" : r.Error));
                if (r.Ok) Check(AudioStreams(r.Path) > 0, "with its sound");
                if (r.Ok) File.Delete(r.Path);
            }
            finally
            {
                AudioPipe.TestWrite = null;
                if (eng != null) eng.Stop();
                Thread.Sleep(700);
                try { Directory.Delete(buf, true); } catch { }
            }
        }
    }
}
