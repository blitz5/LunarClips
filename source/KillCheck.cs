using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using System.Text;
using System.Threading;

namespace Sovereign
{
    // Self-test: kills and deaths (from made-up games) and saving by voice (from Windows' own voices, not played aloud).
    static partial class SelfCheck
    {
        static string CsPost(string token, string me, string who, string map, string phase, int round, int kills, int deaths, int heads)
        {
            return "{\"provider\":{\"name\":\"Counter-Strike: Global Offensive\",\"appid\":730,\"version\":14000,\"steamid\":\"" + me + "\",\"timestamp\":1700000000},\"map\":{\"mode\":\"competitive\",\"name\":\"" + map + "\",\"phase\":\"" + phase +
                "\",\"round\":" + round + "},\"player\":{\"steamid\":\"" + who + "\",\"name\":\"tester\",\"match_stats\":{\"kills\":" + kills + ",\"assists\":0,\"deaths\":" + deaths + ",\"mvps\":0,\"score\":0},\"state\":{\"health\":100,\"round_kills\":1,\"round_killhs\":" + heads + "}},\"auth\":{\"token\":\"" + token + "\"}}";
        }

        static int HttpPost(int port, string body, string header)
        {
            using (var c = new TcpClient("127.0.0.1", port))
            {
                byte[] b = Encoding.UTF8.GetBytes(body), h = Encoding.ASCII.GetBytes("POST / HTTP/1.1\r\nHost: 127.0.0.1\r\n" + header + "Content-Length: " + b.Length + "\r\n\r\n");
                var s = c.GetStream(); s.ReadTimeout = 4000;
                s.Write(h, 0, h.Length); s.Write(b, 0, b.Length);
                var r = new StreamReader(s).ReadLine() ?? "";
                return r.Contains(" 200 ") ? 200 : r.Contains(" 403 ") ? 403 : 0;
            }
        }

        static void KillTest(Core core)
        {
            var plain = new AppSettings();
            Check(!plain.GameMarks && !plain.VoiceSave && plain.GameToken == "", "kill marks and voice are off until you turn them on");
            string d = Path.Combine(dir, "kills"), notesWas = ClipNotes.FileName, urlWas = GameEvents.LeagueUrl;
            if (Directory.Exists(d)) Directory.Delete(d, true);
            Directory.CreateDirectory(d);
            LocalServer gsi = null, league = null;
            try
            {
                ClipNotes.FileName = Path.Combine(d, "clips.json");
                GameEvents.Clear(); GameEvents.Forget();
                const string T = "secret0123", Me = "76561190000000001", Mate = "76561190000000002";
                DateTime from = DateTime.UtcNow;
                gsi = new LocalServer(0, b => GameEvents.Post(b, T, DateTime.UtcNow));
                int port = gsi.Port;
                Func<string, int> post = b => { int r = HttpPost(port, b, ""); Thread.Sleep(15); return r; };
                Func<int> n = () => GameEvents.Between(from, DateTime.UtcNow.AddSeconds(1)).Count;

                // ---- CS2
                Check(post(CsPost(T, Me, Me, "de_mirage", "live", 3, 7, 4, 0)) == 200 && n() == 0, "CS2 posts are taken; what happened before Sovereign listened doesn't count");
                Check(post(CsPost("wrong", Me, Me, "de_mirage", "live", 3, 9, 4, 0)) == 403 && HttpPost(port, CsPost(T, Me, Me, "de_mirage", "live", 3, 9, 4, 0), "Origin: http://example.com\r\n") == 403 && post("{ nonsense") == 403 && n() == 0, "posts without the right word, from web pages, or broken ones are refused");
                post(CsPost(T, Me, Me, "de_mirage", "live", 3, 8, 4, 0)); post(CsPost(T, Me, Me, "de_mirage", "live", 3, 9, 4, 1)); post(CsPost(T, Me, Me, "de_mirage", "live", 3, 10, 4, 1));
                var l = GameEvents.Between(from, DateTime.UtcNow);
                Check(l.Count == 3 && l.All(e => e.Kind == "kill") && l.Select(e => e.Text).SequenceEqual(new[] { "Kill", "Headshot", "Kill" }), "three kills, one a headshot");
                post(CsPost(T, Me, Mate, "de_mirage", "live", 3, 25, 1, 0));
                Check(n() == 3, "someone you're watching isn't you");
                post(CsPost(T, Me, Me, "de_mirage", "live", 3, 10, 5, 0)); post(CsPost(T, Me, Me, "de_mirage", "live", 4, 11, 5, 0));
                Check(n() == 5 && GameEvents.Title(GameEvents.Between(from, DateTime.UtcNow)) == "3 kills on Mirage", "the best run names it: " + GameEvents.Title(GameEvents.Between(from, DateTime.UtcNow)));
                post(CsPost(T, Me, Me, "de_dust2", "warmup", 0, 0, 0, 0)); post(CsPost(T, Me, Me, "de_dust2", "warmup", 0, 6, 0, 0)); post(CsPost(T, Me, Me, "de_dust2", "live", 0, 0, 0, 0));
                Check(n() == 5, "a new match and its warm-up count for nothing");

                // ---- titles
                Func<string, int, double, string, GameEvent> ev = (k, r, t, w) => new GameEvent { Kind = k, Round = r, Utc = from.AddSeconds(t), Where = w, Text = k == "kill" ? "Kill" : "Death" };
                Check(GameEvents.Title(new[] { ev("kill", 2, 0, "on Nuke"), ev("kill", 2, 30, "on Nuke"), ev("kill", 2, 60, "on Nuke"), ev("kill", 2, 61, "on Nuke"), ev("kill", 2, 62, "on Nuke") }) == "Ace on Nuke"
                    && GameEvents.Title(new[] { ev("kill", 0, 0, ""), ev("kill", 0, 9, ""), ev("kill", 0, 18, ""), ev("kill", 0, 60, "") }) == "Triple kill"
                    && GameEvents.Title(new[] { ev("death", 0, 0, "") }) == "" && GameEvents.Title(new[] { ev("kill", 0, 0, "") }) == "Kill"
                    && GameEvents.MapName("de_dust2") == "Dust 2" && GameEvents.MapName("workshop/123/de_cache") == "Cache", "aces, triple kills, single kills and map names read right");

                // ---- Dota 2
                Func<int, int, string> dota = (k, x) => "{\"provider\":{\"name\":\"Dota 2\",\"appid\":570,\"version\":47,\"timestamp\":1700000000},\"map\":{\"name\":\"start\",\"matchid\":\"777\",\"clock_time\":600},\"player\":{\"steamid\":\"" + Me + "\",\"kills\":" + k + ",\"deaths\":" + x + "},\"hero\":{\"id\":2,\"name\":\"npc_dota_hero_crystal_maiden\"},\"auth\":{\"token\":\"" + T + "\"}}";
                DateTime f2 = DateTime.UtcNow;
                post(dota(2, 1)); post(dota(3, 1)); post(dota(5, 1)); post(dota(5, 2));
                l = GameEvents.Between(f2, DateTime.UtcNow);
                Check(l.Count == 4 && GameEvents.Title(l) == "3 kills as Crystal Maiden", "Dota 2: " + l.Count + " events, " + GameEvents.Title(l));

                // ---- League, over an address it signs itself
                var cert = OwnCertificate();
                double clock = 100; bool second = false;
                league = new LocalServer(0, null)
                {
                    Wrap = s => { var x = new SslStream(s, false); x.AuthenticateAsServer(cert, false, SslProtocols.Tls12, false); return x; },
                    Get = p => p.EndsWith("activeplayername") ? "\"Test Player#EUW\"" : p.EndsWith("gamestats") ? "{\"gameMode\":\"CLASSIC\",\"gameTime\":" + clock.ToString(CultureInfo.InvariantCulture) + "}" : p.EndsWith("eventdata") ?
                        "{\"Events\":[{\"EventID\":0,\"EventName\":\"GameStart\",\"EventTime\":0.02},{\"EventID\":1,\"EventName\":\"ChampionKill\",\"EventTime\":90.0,\"Assisters\":[],\"KillerName\":\"Test Player\",\"VictimName\":\"Other\"},{\"EventID\":2,\"EventName\":\"ChampionKill\",\"EventTime\":95.5,\"Assisters\":[\"Test Player\"],\"KillerName\":\"Mate\",\"VictimName\":\"Other\"}" +
                        (second ? ",{\"EventID\":3,\"EventName\":\"ChampionKill\",\"EventTime\":104.0,\"Assisters\":[],\"KillerName\":\"Other\",\"VictimName\":\"Test Player\"}" : "") + "]}" : null
                };
                GameEvents.LeagueUrl = "https://127.0.0.1:" + league.Port + "/liveclientdata/";
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                GameEvents.Clear();
                var lol = new GameEvents.League();
                DateTime t0 = DateTime.UtcNow;
                lol.Look(GameEvents.Ask); clock = 105; second = true; lol.Look(GameEvents.Ask); lol.Look(GameEvents.Ask);
                l = GameEvents.Between(t0.AddSeconds(-60), DateTime.UtcNow);
                Check(l.Count == 2 && l[0].Kind == "kill" && l[1].Kind == "death" && Math.Abs((l[0].Utc - t0).TotalSeconds + 10) < 1.5, "League: your kill and your death, once each, at the time the game says" + (l.Count == 2 ? "" : " (" + l.Count + ")"));

                // ---- on a clip
                GameEvents.Clear(); GameEvents.Forget();
                string clip = Path.Combine(d, "Counter-Strike 2 2026-12-29 21-53-18.mp4"); File.WriteAllText(clip, "x");
                GameEvents.Add(ev("kill", 1, 4, "on Inferno")); GameEvents.Add(ev("kill", 1, 6.5, "on Inferno")); GameEvents.Add(ev("death", 1, 8, "on Inferno")); GameEvents.Add(ev("kill", 2, 99, "on Inferno"));
                string title = GameEvents.Mark(clip, from.AddSeconds(2), 10);
                var note = ClipNotes.Get(clip);
                Check(title == "2 kills on Inferno" && note.Title == title && string.Join(" ", note.Marks.Select(m => m.Kind + m.T.ToString("0.0", CultureInfo.InvariantCulture))) == "kill2.0 kill4.5 death6.0", "a clip gets its marks at the right moments, and a title");

                // ---- the file for the games
                string lib = Path.Combine(d, "steam"), cfg = Path.Combine(lib, @"steamapps\common\Counter-Strike Global Offensive\game\csgo\cfg"), dcfg = Path.Combine(lib, @"steamapps\common\dota 2 beta\game\dota\cfg");
                Directory.CreateDirectory(cfg); Directory.CreateDirectory(dcfg);
                File.WriteAllText(Path.Combine(cfg, "autoexec.cfg"), "mine");
                string a = GameEvents.CfgFolder(new[] { d, lib }, false), b2 = GameEvents.CfgFolder(new[] { d, lib }, true);
                bool put = GameEvents.SetUp(a, T, true) == "" && GameEvents.SetUp(b2, T, true) == "";
                string text = File.ReadAllText(Path.Combine(cfg, GameEvents.CfgName));
                Check(put && a == cfg && b2 == Path.Combine(dcfg, "gamestate_integration") && text.Contains(T) && text.Contains("127.0.0.1:" + GameEvents.Port) && text.Count(c => c == '{') == text.Count(c => c == '}') && text.Count(c => c == '"') % 2 == 0, "both games are found and get the file");
                GameEvents.SetUp(a, T, false); GameEvents.SetUp(b2, T, false);
                Check(Directory.GetFiles(cfg).Length == 1 && File.ReadAllText(Path.Combine(cfg, "autoexec.cfg")) == "mine" && !File.Exists(Path.Combine(b2, GameEvents.CfgName)), "turned off, only that file goes");
            }
            finally
            {
                if (gsi != null) gsi.Dispose(); if (league != null) league.Dispose();
                ClipNotes.FileName = notesWas; GameEvents.LeagueUrl = urlWas; GameEvents.Clear(); GameEvents.Forget();
                try { Directory.Delete(d, true); } catch { }
            }
        }

        /// <summary>When a 3 kHz beep starts in a clip, to a hundredth of a second.</summary>
        static List<double> Beeps(string file)
        {
            float[] x = Pcm(file, 0);
            var l = new List<double>();
            for (double t = 0; t < x.Length / 48000.0 - 0.03; t += 0.01)
                if (Tone(x, 3000, t, t + 0.03) > Math.Max(Amp * 0.4, 3 * Math.Max(Tone(x, 2700, t, t + 0.03), Tone(x, 3300, t, t + 0.03))) && (l.Count == 0 || t > l[l.Count - 1] + 1)) l.Add(t);
            return l;
        }

        /// <summary>A kill during a real recording: a quiet beep plays at the same moment, so the mark can be checked against the clip.</summary>
        static void KillsLive(Core core)
        {
            foreach (string store in new[] { "disk", "memory" })
            {
                string buf = Path.Combine(dir, "kills-buffer"), notesWas = ClipNotes.FileName;
                Engine eng = null; string made = null;
                try
                {
                    ClipNotes.FileName = Path.Combine(dir, "kills-clips.json");
                    GameEvents.Clear();
                    eng = LiveEngine(core, "auto", 60, buf, e => { e.Cfg.ReplayStore = store; e.Cfg.ReplaySeconds = 8; e.Cfg.GameMarks = true; });
                    var at = new List<DateTime>();
                    Thread.Sleep(5000);
                    using (var beep = new System.Media.SoundPlayer(new MemoryStream(Tone(0.12, 3000, Amp))))
                    {
                        beep.Load(); beep.Play(); Thread.Sleep(1200);     // the first one wakes the sound device up
                        GameEvents.Clear();
                        for (int i = 0; i < 2; i++) { beep.Play(); GameEvents.Add(new GameEvent { Utc = DateTime.UtcNow, Kind = "kill", Text = "Kill", Where = "on Mirage", Round = 3 }); Thread.Sleep(1700); }
                    }
                    var r = eng.SaveReplay(DateTime.UtcNow);
                    Check(r.Ok && r.Spans.Count == 1, store + ": a clip saves" + (r.Ok ? "" : ": " + r.Error));
                    if (!r.Ok) continue;
                    made = r.Path;
                    Check(Path.GetFileNameWithoutExtension(r.Path).EndsWith(" - 2 kills on Mirage") || Path.GetFileNameWithoutExtension(r.Path).EndsWith("_-_2_kills_on_Mirage"), "its name ends with the moment: ..." + Path.GetFileName(r.Path).Substring(Math.Max(0, Path.GetFileName(r.Path).Length - 26)));
                    string title = GameEvents.Mark(r.Path, r.Spans[0].Key, r.Spans[0].Value);
                    var marks = ClipNotes.Get(r.Path).Marks;
                    var beeps = Beeps(r.Path);
                    // the last beep belongs to the last mark
                    var off = marks.Select((m, i) => beeps.Count < marks.Count ? 99 : beeps[beeps.Count - marks.Count + i] - m.T).ToArray();
                    Check(title == "2 kills on Mirage" && marks.Count == 2 && off.All(o => Math.Abs(o) < 0.3), "both marks sit where it happened: the beeps come " + string.Join(" and ", off.Select(o => o.ToString("0.00", CultureInfo.InvariantCulture))) + " s after them");

                    // what happens right before you press the key is what you want most: a beep 0.35 s before, at five moments of a piece
                    int has = 0; var left = new List<string>();
                    using (var beep = new System.Media.SoundPlayer(new MemoryStream(Tone(0.12, 3000, Amp))))
                    {
                        beep.Load();
                        for (int i = 0; i < 5; i++)
                        {
                            Thread.Sleep(1300 + i * 370);
                            beep.Play(); Thread.Sleep(350);
                            DateTime press = DateTime.UtcNow;
                            var s = eng.SaveReplay(press);
                            if (!s.Ok) { left.Add(s.Error); continue; }
                            var b = Beeps(s.Path); double length = MediaTools.Probe(s.Path).Duration;
                            double at2 = (press - s.Spans[0].Key).TotalSeconds - 0.35;       // where it should be
                            bool ok = b.Any(v => Math.Abs(v - at2) < 0.3);
                            if (ok) has++;
                            left.Add((ok ? "" : "missing, ") + (length - at2 - 0.35).ToString("0.0", CultureInfo.InvariantCulture) + " s");
                            File.Delete(s.Path);
                        }
                    }
                    Check(has == 5, "a beep right before the key press is in the clip: " + has + " of 5 (the clips go on after the press for " + string.Join(", ", left) + ")");
                }
                finally
                {
                    if (eng != null) eng.Stop();
                    ClipNotes.FileName = notesWas; GameEvents.Clear();
                    Thread.Sleep(700);
                    try { if (made != null) File.Delete(made); Directory.Delete(buf, true); } catch { }
                }
            }
        }

        /// <summary>The listener on the real microphone for five seconds: does sound get to the recogniser in time? What's said isn't kept or shown.</summary>
        static void VoiceLive(Core core)
        {
            if (VoiceListener.Recognizer() == null) { Say("  no speech recogniser on this PC, nothing to test"); return; }
            using (var li = new VoiceListener("purple elephant umbrella", new AudioSource(false, core.S.MicDevice, () => 1f, () => false) { Label = "Voice command" }))
            {
                Thread.Sleep(5000);
                Check(li.Given > 32000 * 4.2 && li.Given < 32000 * 5.2, "sound reaches it as fast as it comes in: " + (li.Given / 32000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s in 5");
                Check(li.Moving, "it's the microphone's sound, not silence");
                Check(li.Waiting < 32000, "and it keeps up (" + li.Waiting / 32 + " ms waiting)");
            }
        }

        static X509Certificate2 OwnCertificate()
        {
            using (var rsa = new RSACng(2048))
            {
                var r = new CertificateRequest("CN=test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using (var c = r.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1)))
                    return new X509Certificate2(c.Export(X509ContentType.Pfx, "t"), "t");
            }
        }

        // ------------------------------------------------------------ voice
        static float[] Spoken(string voice, int rate, string text)
        {
            using (var s = new SpeechSynthesizer()) using (var ms = new MemoryStream())
            {
                s.SelectVoice(voice); s.Rate = rate;
                s.SetOutputToAudioStream(ms, new SpeechAudioFormatInfo(48000, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
                s.Speak(text);
                byte[] b = ms.ToArray();
                var x = new float[b.Length / 2 * 2];
                for (int i = 0; i < b.Length / 2; i++) x[i * 2] = x[i * 2 + 1] = BitConverter.ToInt16(b, i * 2) / 32768f;
                return x;
            }
        }

        static void VoiceTest()
        {
            Check(VoicePhrase.Problem("clip") != "" && VoicePhrase.Problem("") != "" && VoicePhrase.Problem(VoicePhrase.Usual) == "" && VoicePhrase.Words("  Sovereign, clip  that! ") == "Sovereign clip that", "a phrase needs at least two words");
            if (VoiceListener.Recognizer() == null) { Say("  no speech recogniser on this PC, nothing to test"); return; }
            string[] voices;
            using (var s = new SpeechSynthesizer()) voices = s.GetInstalledVoices().Where(v => v.Enabled && v.VoiceInfo.Culture.TwoLetterISOLanguageName == "en").Select(v => v.VoiceInfo.Name).ToArray();
            int heard = 0; var log = new List<string>();
            var li = new VoiceListener(VoicePhrase.Usual, null);
            li.Heard += () => Interlocked.Increment(ref heard);
            li.Any = (t, c) => { lock (log) log.Add(t + " " + c.ToString("0.00", CultureInfo.InvariantCulture)); };
            var rnd = new Random(5);
            Action<float[], double, float, float> play = (x, tail, gain, noise) =>
            {
                var y = new float[(x.Length / 2 + (int)(48000 * tail)) / 3 * 3 * 2];
                for (int i = 0; i < y.Length; i++) y[i] = (i < x.Length ? x[i] * gain : 0) + (float)(rnd.NextDouble() - 0.5) * 2 * noise;
                li.Give(y, y.Length / 2);
            };
            Action wait = () => { WaitFor(() => li.Waiting < 3200, 15000); Thread.Sleep(900); };
            try
            {
                var missed = new List<string>(); int tries = 0;
                foreach (string v in voices)
                    foreach (var how in new[] { new[] { 0, 1f, 0.0005f }, new[] { 2, 0.4f, 0.0005f }, new[] { 0, 0.6f, 0.012f } })
                    {
                        int was = heard; tries++;
                        play(new float[0], 0.6, 0, how[2]); play(Spoken(v, (int)how[0], "Sovereign, clip that"), 1.2, how[1], how[2]); wait();
                        if (heard != was + 1) missed.Add(v + " rate " + how[0] + " gain " + how[1] + " noise " + how[2] + ": " + (heard - was) + " times");
                    }
                lock (log) Say("  heard: " + string.Join(", ", log));
                Check(missed.Count == 0, "the phrase is heard every time, once: " + (tries - missed.Count) + " of " + tries + " (two voices, faster, quieter, with noise)" + (missed.Count == 0 ? "" : ": " + string.Join("; ", missed)));
                lock (log) log.Clear();
                int before = heard;
                string[] talk = { "Sovereign.", "Clip that.", "Did you clip that?", "He is a sovereign, clip his wings.", "The sovereign clapped at that.", "Severing the clip, that was hard.", "Sovereign looks nice, I can clip that later.", "Several clips of that.", "Nice, did you clip that one? That was so good.", "I think we should go left, there are two of them behind the wall.", "Can you clip that for me later please.", "The moon is lunar and the sun is solar, that is what they said.", "Okay okay, I have no ammo, cover me while I reload.", "Clip it, clip it, somebody clip it!", "Sovereign is recording right now, I will save it in a minute." };
                foreach (string v in voices) foreach (string t in talk) play(Spoken(v, 0, t), 0.9, 0.8f, 0.0005f);
                WaitFor(() => li.Waiting < 3200, 60000); Thread.Sleep(1500);
                lock (log) Say("  heard: " + string.Join(", ", log));
                lock (log) { var near = log.Where(x => !x.StartsWith("talk: ")).ToList(); Say("  taken for the phrase, how sure: " + (near.Count == 0 ? "never" : string.Join(", ", near))); }
                Check(heard == before, "ordinary talk, even about clipping, doesn't set it off (" + (heard - before) + " of " + talk.Length * voices.Length + ")");
            }
            finally { li.Dispose(); }
        }
    }
}
