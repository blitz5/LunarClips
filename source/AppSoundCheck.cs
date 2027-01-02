using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Sovereign
{
    // Self-test: any app on its own sound track.
    static partial class SelfCheck
    {
        static float[] Pcm(string file, int track)
        {
            byte[] b = Decode("-i \"" + file + "\" -map 0:a:" + track + " -af pan=mono|c0=c0 -ar 48000 -f f32le", Path.Combine(dir, "apps.f32"));
            var f = new float[b.Length / 4];
            Buffer.BlockCopy(b, 0, f, 0, f.Length * 4);
            return f;
        }

        static void AppSoundTest()
        {
            var list = AppSound.Parse("spotify*Spotify*own|chrome*Google Chrome*both||chrome*again*own|vlc");
            Check(list.Count == 3 && list[0].Title == "Spotify (own track)" && list[1].Title == "Google Chrome" && list[2].Name == "Vlc" && list[2].InMix, "the list of apps reads back: " + string.Join(", ", list.Select(a => a.Title)));
            Check(AppSound.Join(AppSound.Parse(AppSound.Join(list))) == AppSound.Join(list) && AppSound.Parse("").Count == 0, "and saves the same");
            Check(AudioRouting.AppsOf(new AppSettings()).Count == 0, "no app has its own track unless you add one");

            // families of programs: explorer 10 > steam 20 > steamweb 21, game 30 (left out) ; browser 40 > 41 > 42 ; voice 50 > 51
            Func<int, int, string, Native.Proc> p = (pid, parent, exe) => new Native.Proc { Pid = pid, Parent = parent, Exe = exe };
            var tree = new ProcTree(new List<Native.Proc> { p(10, 5, "explorer"), p(20, 10, "steam"), p(21, 20, "steamweb"), p(30, 20, "game"), p(40, 10, "browser"), p(41, 40, "browser"), p(42, 41, "browser"), p(50, 10, "voice"), p(51, 50, "voice"), p(60, 61, "loop"), p(61, 60, "loop") });
            Check(tree.Top(42) == 40 && tree.Top(51) == 50 && tree.Find("browser") == 40 && tree.Top(999) == 0 && tree.Top(60) != 0, "an app is found by its first process");
            Func<int[], int[], string> others = (playing, leave) => string.Join(" ", SoundSessions.Others(tree, playing, leave).OrderBy(x => x));
            Check(others(new[] { 42, 51, 21, 30 }, new[] { 30, 50 }) == "21 40", "two apps left out: the others are recorded one by one, not the left-out ones: " + others(new[] { 42, 51, 21, 30 }, new[] { 30, 50 }));
            Check(others(new[] { 20, 42 }, new[] { 30, 50 }) == "40", "a program that would bring a left-out app along isn't");
            Check(others(new[] { 10, 42, 21 }, new int[0]) == "10", "nothing is recorded twice");

            // the tracks: a different tone on each pair of channels
            var cfg = new AppSettings { DesktopAudio = true, MicAudio = true, SeparateTracks = true, AppSounds = "a*Music*both|b*Browser*own", VoiceChat = "track" };
            var titles = new List<string>(); var maps = new List<string>();
            string fc = Engine.AudioGraph(cfg, 10, 0, titles, maps);
            Check(string.Join(", ", titles) == "All audio, Game and desktop, Microphone, Voice chat, Music, Browser (own track)", "the tracks: " + string.Join(", ", titles));
            string f = Path.Combine(dir, "apps.mka"), err;
            double[] hz = { 400, 600, 800, 1000, 1200 };   // desktop, mic, voice, Music, Browser
            string src = "aevalsrc='" + string.Join("|", Enumerable.Range(0, 10).Select(i => "0.1*sin(2*PI*" + hz[i / 2] + "*t)")) + "':s=48000:c=10c:d=1";
            int code = Engine.Run(Ff, "-hide_banner -loglevel error -y -f lavfi -i \"" + src + "\" -filter_complex \"" + fc + "\" " + string.Join(" ", maps.Select(m => "-map \"" + m + "\"")) + " -c:a pcm_f32le \"" + f + "\"", 30000, out err);
            Check(code == 0, "ffmpeg takes ten channels" + (code == 0 ? "" : ": " + err.Trim()));
            if (code == 0)
            {
                string[] want = { "400 600 1000", "400", "600", "800", "1000", "1200" };
                for (int t = 0; t < titles.Count; t++)
                {
                    float[] x = Pcm(f, t);
                    string got = string.Join(" ", hz.Where(h => Tone(x, h, 0.2, 0.7) > 0.05));
                    Check(got == want[t], titles[t] + " has the right sounds in it (" + got + ")");
                }
            }
            cfg = new AppSettings { DesktopAudio = true, MicAudio = false, SeparateTracks = false, AppSounds = "a*Music*both" };
            titles.Clear(); maps.Clear(); Engine.AudioGraph(cfg, 6, 0, titles, maps);
            Check(string.Join(", ", titles) == "All audio, Game and desktop, Music", "with one app apart, the first track still has everything: " + string.Join(", ", titles));
            var s = EditRender.SoundsOf(new MediaInfo { Audio = { "aac", "aac", "aac", "aac" }, AudioTitles = { "All audio", "Game and desktop", "Music", "Browser (own track)" } });
            Check(s.HasMix && s.Streams.Count == 3 && s.MixDefaults[0] && s.MixDefaults[1] && !s.MixDefaults[2], "the editor knows which of them you hear");
        }

        /// <summary>Two other programs and this one play a different soft tone; two of them have their own track.</summary>
        static bool loud;     // the last try couldn't be measured
        /// <summary>How loud a tone is, with a soft window so loud music elsewhere doesn't spill into it.</summary>
        static double Pure(float[] x, double hz, double from, double to)
        {
            int a = (int)(from * 48000), b = Math.Min(x.Length, (int)(to * 48000));
            double re = 0, im = 0, sum = 0, w = 2 * Math.PI * hz / 48000;
            for (int i = a; i < b; i++) { double h = 0.5 - 0.5 * Math.Cos(2 * Math.PI * (i - a) / (b - a)); re += x[i] * h * Math.Cos(w * i); im += x[i] * h * Math.Sin(w * i); sum += h; }
            return sum == 0 ? 0 : 2 * Math.Sqrt(re * re + im * im) / sum;
        }
        /// <summary>What other programs are playing right around a tone (someone may be on a call or listening to music).</summary>
        static double Around(float[] x, double hz, double from, double to) { return new[] { -31.0, -23, -17, -11, 11, 17, 23, 31 }.Select(d => Pure(x, hz + d, from, to)).OrderBy(v => v).ElementAt(4); }

        static void AppSoundPipe(Core core)
        {
            if (!AudioRouting.Supported) { Say("  not on this Windows"); return; }
            double[] hz = { 500, 900, 1300 };
            string log = Path.Combine(dir, "apps-pid-");
            Action<int> child = i =>
            {
                string wav = Path.Combine(dir, "tone-" + i + ".wav");
                File.WriteAllBytes(wav, Tone(9, hz[i], Amp));
                // through cmd, which leaves at once: so they don't count as part of this program
                string ps = "[IO.File]::WriteAllText('" + log + i + "', $PID); (New-Object Media.SoundPlayer '" + wav + "').PlaySync()";
                var psi = new ProcessStartInfo("cmd.exe", "/c start \"\" /b powershell -NoProfile -WindowStyle Hidden -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(ps))) { UseShellExecute = false, CreateNoWindow = true };
                Process.Start(psi).WaitForExit(5000);
            };
            for (int i = 0; i < 2; i++) { try { File.Delete(log + i); } catch { } child(i); }
            var pids = new int[2];
            if (!WaitFor(() => { for (int i = 0; i < 2; i++) if (pids[i] == 0) try { pids[i] = int.Parse(File.ReadAllText(log + i)); } catch { } return pids[0] != 0 && pids[1] != 0; }, 8000)) { Check(false, "the two test programs start"); return; }
            var own = new System.Media.SoundPlayer(new MemoryStream(Tone(9, hz[2], Amp)));
            own.Load(); own.Play();

            var cfg = AppSettings.Load();   // a copy: never saved
            cfg.DesktopAudio = true; cfg.MicAudio = false; cfg.SeparateTracks = true; cfg.DesktopMuted = false; cfg.DesktopVolume = 100; cfg.AudioOffsetMs = 0; cfg.AudioCapture = "all"; cfg.VoiceChat = "mix";
            cfg.AppSounds = "one*One*both|two*Two*own";
            var route = new AudioRouting(cfg, core.Games) { FindApp = exe => exe == "one" ? pids[0] : exe == "two" ? pids[1] : 0 };
            Check(route.Desktop() != null && route.Desktop().Pid == LoopTarget.Split, "two apps apart: every other program is recorded by itself");
            string f = Path.Combine(dir, "apps-pipe.mka");
            using (var pipe = new AudioPipe(cfg, route))
            {
                pipe.Start();
                var titles = new List<string>(); var maps = new List<string>();
                string fc = Engine.AudioGraph(cfg, pipe.Channels, 0, titles, maps), err = ""; int code = -1;
                string a = "-hide_banner -loglevel error -y -probesize 32 -analyzeduration 0 -f f32le -sample_rate 48000 -ch_layout " + AudioPipe.Layout(pipe.Channels) + " -i \"" + pipe.FfmpegPath + "\" -filter_complex \"" + fc + "\" " + string.Join(" ", maps.Select(m => "-map \"" + m + "\"")) + " -t 5 -c:a pcm_f32le \"" + f + "\"";
                code = Engine.Run(Ff, a, 30000, out err);
                own.Stop();
                Check(code == 0, "ffmpeg recorded " + pipe.Channels + " channels" + (code == 0 ? "" : ": " + err.Trim()));
                if (code != 0) return;
                string[] want = { "500 1300", "1300", "500", "900" };
                loud = false;
                for (int t = 0; t < titles.Count; t++)
                {
                    float[] x = Pcm(f, t);
                    double end = x.Length / 48000.0 - 0.2;
                    var level = hz.Select(h => Pure(x, h, 2, end)).ToArray(); var near = hz.Select(h => Around(x, h, 2, end)).ToArray();
                    if (near.Max() > Amp / 4) { Say("  note: other programs are too loud right now to measure " + titles[t]); loud = true; continue; }
                    string got = string.Join(" ", hz.Where((h, i) => level[i] > Math.Max(Amp * 0.15, 3 * near[i])));
                    Check(got == want[t], titles[t] + ": " + (got == "" ? "silent" : got + " Hz") + "  (" + string.Join(" ", level.Select(l => (l / Amp * 100).ToString("0", CultureInfo.InvariantCulture) + "%")) + ")");
                    // how soon a program is heard after its sound starts being followed, and whether it has gaps
                    if (t < 2) { double from = 0; while (from < 4 && Tone(x, 1300, from, from + 0.05) < Amp * 0.15) from += 0.05; Say("    this program is heard from " + from.ToString("0.00", CultureInfo.InvariantCulture) + " s on"); }
                }
            }
        }
    }
}
