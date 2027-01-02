using System;

namespace Sovereign
{
    /// <summary>How loud each pitch is right now, from bass to treble, for the visualizer. It listens to the player's own
    /// sound where Windows can do that, so a game or a call doesn't move the bars, and otherwise to everything you hear.
    /// Nothing is kept or saved. It only listens while something asks for it and a song is playing.</summary>
    class SoundBars
    {
        const int N = 2048;                                     // how many samples it looks at: the last 43 ms
        const double Low = 45, High = 15000, Range = 40;        // the pitches it shows (Hz), and how much quieter than the loudest still shows (dB)
        static readonly double[] window = new double[N], cos = new double[N / 2], sin = new double[N / 2];

        readonly object gate = new object();
        readonly float[] last = new float[N];
        int at;
        DateTime heardAt = DateTime.MinValue, askedAt = DateTime.MinValue, readAt = DateTime.MinValue;
        AudioSource source;
        internal Func<string, int> Find = exe => ProcTree.Now.Find(exe);
        volatile string player = "";
        string alone = "";                                      // the player it's listening to on its own, and since when
        DateTime aloneAt, soundAt = DateTime.MinValue, deafUntil = DateTime.MinValue;
        double top = -24;                                       // how loud the loudest has been lately: a quiet player still fills the panel

        static SoundBars()
        {
            for (int i = 0; i < N; i++) window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (N - 1));
            for (int i = 0; i < N / 2; i++) { cos[i] = Math.Cos(2 * Math.PI * i / N); sin[i] = -Math.Sin(2 * Math.PI * i / N); }
        }

        public bool Listening { get { lock (gate) return source != null; } }

        /// <summary>The bars for what you hear now, 0 to 1 each. All 0 while nothing plays.</summary>
        public double[] Read(SongInfo song, int count)
        {
            if (MusicMonitor.TestSource != null) return song != null && song.Playing ? Made(count, 1.3) : new double[count];   // snapshots and the self-test never listen
            bool playing = song != null && song.Playing;
            var now = DateTime.UtcNow;
            lock (gate)
            {
                if (playing)
                {
                    askedAt = now;
                    player = song.Exe;
                    if (source == null) Start();
                }
                else if (source != null && (now - askedAt).TotalSeconds > 3) Stop();
                if (!playing || (now - heardAt).TotalMilliseconds > 150) return new double[count];
            }
            return Levels(count, now);
        }

        void Start()
        {
            source = new AudioSource(true, "", () => 1f, () => false, 1) { Label = "Visualizer", Target = Listen, Tries = new AudioSource.PerApp() };
            source.Heard = Hear;
            source.Start();
        }

        void Stop() { if (source != null) source.Stop(); source = null; alone = ""; }

        /// <summary>What to listen to, asked once a second: the player, or everything (null). When nobody has looked at the
        /// bars for a while, it stops.</summary>
        LoopTarget Listen()
        {
            lock (gate) if ((DateTime.UtcNow - askedAt).TotalSeconds > 3) { Stop(); return null; }
            string exe = player;
            int pid = exe.Length > 0 && AudioRouting.Supported ? Find(exe) : 0;
            lock (gate) return pid != 0 && Alone(exe, DateTime.UtcNow) ? new LoopTarget { Pid = pid, Include = true, Name = exe } : null;
        }

        /// <summary>Whether to listen to the player on its own. Not when that was silent for five seconds while a song played
        /// (its sound may come from another program): then a minute of everything you hear, and another try.</summary>
        internal bool Alone(string exe, DateTime now)
        {
            if (exe != alone) { alone = exe; aloneAt = now; deafUntil = DateTime.MinValue; }
            if (now < deafUntil) return false;
            if (deafUntil != DateTime.MinValue) { deafUntil = DateTime.MinValue; aloneAt = now; }
            if ((now - (soundAt > aloneAt ? soundAt : aloneAt)).TotalSeconds <= 5) return true;
            deafUntil = now.AddMinutes(1);
            return false;
        }

        /// <summary>The next bit of sound: left and right at 48,000 a second.</summary>
        internal void Hear(float[] stereo, int frames)
        {
            lock (gate)
            {
                bool any = false;
                for (int i = Math.Max(0, frames - N); i < frames; i++) { float x = (stereo[i * 2] + stereo[i * 2 + 1]) * 0.5f; last[at] = x; at = (at + 1) % N; if (x > 0.0001f || x < -0.0001f) any = true; }
                heardAt = DateTime.UtcNow;
                if (any) soundAt = heardAt;
            }
        }

        internal double[] Levels(int count, DateTime now)
        {
            var re = new double[N];
            var im = new double[N];
            lock (gate) for (int i = 0; i < N; i++) re[i] = last[(at + i) % N] * window[i];
            Fourier(re, im);
            var size = new double[N / 2];
            for (int i = 0; i < N / 2; i++) size[i] = Math.Sqrt(re[i] * re[i] + im[i] * im[i]) * 4 / N;
            double bin = AudioSource.Rate / (double)N, loudest = -120;
            var db = new double[count];
            for (int b = 0; b < count; b++)
            {
                double from = Low * Math.Pow(High / Low, b / (double)count) / bin, to = Low * Math.Pow(High / Low, (b + 1) / (double)count) / bin, most = 0;
                if (to - from < 1.5)
                {
                    double mid = (from + to) / 2;       // bass: narrower than it can tell apart, so in between the two next to it
                    int k = (int)mid;
                    most = size[k] + (size[k + 1] - size[k]) * (mid - k);
                }
                else for (int k = (int)Math.Ceiling(from); k <= to && k < N / 2; k++) most = Math.Max(most, size[k]);
                // music has less and less in it the higher it goes: evened out a little, so the right side moves too
                db[b] = 20 * Math.Log10(most + 1e-7) + 3 * Math.Log((from + to) / 2 * bin / 1000, 2);
                loudest = Math.Max(loudest, db[b]);
            }
            double passed = Math.Max(0, Math.Min(0.2, (now - readAt).TotalSeconds));
            readAt = now;
            top = Math.Max(-54, loudest > top ? top + (loudest - top) * Math.Min(1, passed * 12) : top - passed * 3);
            for (int b = 0; b < count; b++) db[b] = Math.Max(0, Math.Min(1, (db[b] - top + Range) / Range));
            return db;
        }

        /// <summary>A Fourier transform, in place.</summary>
        static void Fourier(double[] re, double[] im)
        {
            for (int i = 1, j = 0; i < N; i++)
            {
                int bit = N >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
            }
            for (int len = 2; len <= N; len <<= 1)
            {
                int half = len / 2, step = N / len;
                for (int i = 0; i < N; i += len)
                    for (int k = 0; k < half; k++)
                    {
                        double c = cos[k * step], s = sin[k * step];
                        int a = i + k, b = a + half;
                        double x = re[b] * c - im[b] * s, y = re[b] * s + im[b] * c;
                        re[b] = re[a] - x; im[b] = im[a] - y;
                        re[a] += x; im[a] += y;
                    }
            }
        }

        /// <summary>Made-up bars, for pictures and examples.</summary>
        public static double[] Made(int count, double time)
        {
            var v = new double[count];
            for (int i = 0; i < count; i++)
            {
                double x = i / (double)Math.Max(1, count - 1);
                double wave = 0.55 + 0.25 * Math.Sin(i * 1.7 + time * 4.1) + 0.2 * Math.Sin(i * 0.63 - time * 2.7);
                v[i] = Math.Max(0, Math.Min(1, wave * (0.95 - x * 0.35) * Math.Exp(-x * x * 2.2)));
            }
            return v;
        }
    }
}
