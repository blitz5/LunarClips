using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace Sovereign
{
    /// <summary>What you can say. (Apart from the listener, so reading the settings doesn't load Windows' speech parts.)</summary>
    static class VoicePhrase
    {
        public const string Usual = "Sovereign, clip that", Before = "Lunar, clip that";

        /// <summary>Only the words: what the recogniser's list of words can hold.</summary>
        public static string Words(string s) { return Regex.Replace(Regex.Replace(s ?? "", @"[^\p{L}\p{N}' ]+", " "), " +", " ").Trim(); }

        /// <summary>One word is too easily heard in other talk.</summary>
        public static string Problem(string s)
        {
            string w = Words(s);
            return w.Split(' ').Length < 2 || w.Length < 7 ? "Use at least two words, so normal talk doesn't set it off" : w.Length > 60 ? "That's too long to say in a hurry" : "";
        }
    }

    /// <summary>Saves the replay when you say your phrase. Windows' own speech recogniser does the listening, on this PC.</summary>
    class VoiceListener : IDisposable
    {
        public const double Sure = 0.70;       // how sure the recogniser has to be. Talk that sounds like the phrase goes to the "talk" grammar, not to it at a lower number
        readonly SpeechRecognitionEngine engine;
        readonly Feed feed = new Feed();
        readonly AudioSource mic;
        volatile bool closing;
        readonly string phrase;
        public event Action Heard;
        /// <summary>What was heard last and how sure it was (for the self-test and the log).</summary>
        public Action<string, float> Any = null;

        public static RecognizerInfo Recognizer()
        {
            try
            {
                var all = SpeechRecognitionEngine.InstalledRecognizers();
                string mine = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                return all.FirstOrDefault(r => r.Culture.Name == CultureInfo.CurrentUICulture.Name) ?? all.FirstOrDefault(r => r.Culture.TwoLetterISOLanguageName == mine)
                    ?? all.FirstOrDefault(r => r.Culture.TwoLetterISOLanguageName == "en") ?? all.FirstOrDefault();
            }
            catch (Exception ex) { Log.Write("Voice: " + ex.Message); return null; }
        }

        public VoiceListener(string phrase, AudioSource mic)
        {
            this.phrase = VoicePhrase.Words(phrase); this.mic = mic;
            var info = Recognizer();
            if (info == null) throw new InvalidOperationException("Windows has no speech recogniser installed");
            engine = new SpeechRecognitionEngine(info);
            var own = new Grammar(new GrammarBuilder(this.phrase) { Culture = info.Culture }) { Name = "phrase", Priority = 10 };
            engine.LoadGrammar(own);
            // everything else you say goes here instead of being bent into the phrase
            try { engine.LoadGrammar(new DictationGrammar { Name = "talk", Weight = 0.6f }); } catch (Exception ex) { Log.Write("Voice, dictation: " + ex.Message); }
            engine.SpeechRecognized += (s, e) =>
            {
                if (Any != null) Any((e.Result.Grammar.Name == "phrase" ? "" : "talk: ") + e.Result.Text, e.Result.Confidence);
                if (closing || e.Result.Grammar.Name != "phrase" || e.Result.Confidence < Sure) return;
                var h = Heard; if (h != null) h();
            };
            engine.SetInputToAudioStream(feed, new SpeechAudioFormatInfo(16000, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
            if (mic != null)
            {
                mic.Begin(Stopwatch.GetTimestamp());
                mic.Start();
                new Thread(Listen) { IsBackground = true, Name = "Voice" }.Start();
            }
            engine.RecognizeAsync(RecognizeMode.Multiple);
        }

        void Listen()
        {
            var sw = Stopwatch.StartNew();
            var buf = new float[4800 * 2];
            long at = 0;
            while (!closing)
            {
                // a quarter of a second behind, so the sound has arrived
                while ((sw.Elapsed.TotalSeconds - 0.25) * 48000 >= at + 4800) { mic.ReadAt(at, 4800, buf); at += 4800; Give(buf, 4800); }
                Thread.Sleep(40);
            }
        }

        /// <summary>48000 a second in stereo to 16000 in mono, 16 bits.</summary>
        internal void Give(float[] st, int frames)
        {
            var o = new byte[frames / 3 * 2];
            for (int i = 0; i < frames / 3; i++)
            {
                float v = 0;
                for (int k = 0; k < 6; k++) v += st[i * 6 + k];
                short x = (short)Math.Max(-32768, Math.Min(32767, v / 6 * 32767));
                o[i * 2] = (byte)x; o[i * 2 + 1] = (byte)(x >> 8);
            }
            Given += o.Length;
            if (!Moving) foreach (byte b in o) if (b != 0) { Moving = true; break; }
            feed.Give(o);
        }
        internal int Waiting { get { return feed.Waiting; } }
        internal long Given;          // bytes so far
        internal bool Moving;         // anything but silence yet?

        public void Dispose()
        {
            closing = true;
            if (mic != null) mic.Stop();
            feed.Finish();
            ThreadPool.QueueUserWorkItem(_ => { try { engine.RecognizeAsyncCancel(); engine.Dispose(); } catch (Exception ex) { Log.Write("Voice: " + ex.Message); } });
        }

        /// <summary>Sound for the recogniser as it comes in: reading waits for more.</summary>
        class Feed : Stream
        {
            readonly Queue<byte[]> q = new Queue<byte[]>();
            int off, waiting; bool done;
            public int Waiting { get { lock (q) return waiting; } }
            public void Give(byte[] b)
            {
                lock (q)
                {
                    if (done) return;
                    q.Enqueue(b); waiting += b.Length;
                    while (waiting > 32000 * 20) { waiting -= q.Dequeue().Length - off; off = 0; }    // 20 s behind: forget the oldest
                    Monitor.PulseAll(q);
                }
            }
            public void Finish() { lock (q) { done = true; q.Clear(); waiting = 0; Monitor.PulseAll(q); } }
            public override int Read(byte[] b, int o, int n)
            {
                int got = 0;
                lock (q)
                    while (got < n)
                    {
                        while (q.Count == 0) { if (done) return got; Monitor.Wait(q); }
                        var f = q.Peek();
                        int k = Math.Min(n - got, f.Length - off);
                        Buffer.BlockCopy(f, off, b, o + got, k);
                        got += k; off += k; waiting -= k;
                        if (off == f.Length) { q.Dequeue(); off = 0; }
                    }
                return got;
            }
            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { return -1; } }
            public override long Position { get { return 0; } set { } }
            public override long Seek(long o, SeekOrigin w) { return 0; }
            public override void SetLength(long v) { }
            public override void Write(byte[] b, int o, int n) { }
            public override void Flush() { }
        }
    }

    /// <summary>Listens only while instant replay runs and your mic isn't muted in Sovereign.</summary>
    static class VoiceSave
    {
        static VoiceListener now;
        static string sig = "";
        static DateTime last = DateTime.MinValue, retry = DateTime.MinValue;
        public static string Trouble = "";
        public static bool Listening { get { return now != null; } }

        /// <summary>Once a second.</summary>
        public static void Tick(Core core)
        {
            var s = core.S;
            string want = s.VoiceSave && core.Engine.IsRunning && !s.MicMuted ? s.VoicePhrase + "|" + s.MicDevice : "";
            if (want == sig && (want == "" || now != null || DateTime.UtcNow < retry)) return;
            Stop();
            sig = want;
            if (want == "") return;
            try
            {
                now = new VoiceListener(s.VoicePhrase, new AudioSource(false, s.MicDevice, () => 1f, () => false) { Label = "Voice command" });
                now.Heard += () => core.RunOnUi(() =>
                {
                    if ((DateTime.UtcNow - last).TotalSeconds < 3) return;
                    last = DateTime.UtcNow;
                    Log.Write("Voice: saving the replay");
                    core.SaveReplay();
                });
                Trouble = "";
            }
            catch (Exception ex) { now = null; Trouble = ex.Message; retry = DateTime.UtcNow.AddMinutes(1); Log.Write("Voice: " + ex.Message); }
        }

        public static void Stop() { if (now != null) now.Dispose(); now = null; sig = ""; }
    }

    partial class MainWindow
    {
        void VoiceRow(StackPanel body)
        {
            var S = core.S;
            bool can = VoiceListener.Recognizer() != null;
            var box = new TextBox { Style = UI.S("Input"), Text = S.VoicePhrase, Width = 190 };
            var row = UI.Row("Save by voice", " ", UI.HStack(box, UI.Toggle(S.VoiceSave && can, v => { S.VoiceSave = v && can; Changed(); })));
            UI.Hint(row, "Say this to save a clip. It listens to your microphone only while instant replay is on, and on this PC only: no sound is sent anywhere.");
            var desc = UI.RowDesc(row);
            Action<string> say = p => { UI.Say(desc, !can ? "Windows has no speech recognition installed for your language." : p != "" ? p + "." : ""); };
            say("");
            box.TextChanged += (s, e) =>
            {
                string p = VoicePhrase.Problem(box.Text);
                say(p);
                if (p == "") { S.VoicePhrase = box.Text.Trim(); Changed(); }
            };
            body.Children.Add(row);
        }
    }
}
