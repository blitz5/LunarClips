using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Sovereign
{
    /// <summary>Plays a clip's sounds together in the editor, each at the volume its lane says, so a change is heard at once.
    /// The sounds are unpacked to temporary files first; the picture is the clock, and this follows it.</summary>
    sealed class MixPlayer : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, Pack = 2)] struct WAVEFORMATEX { public ushort Tag, Channels; public uint Rate, Bytes; public ushort Align, Bits, Extra; }
        [StructLayout(LayoutKind.Sequential)] struct WAVEHDR { public IntPtr Data; public uint Length, Recorded; public IntPtr User; public uint Flags, Loops; public IntPtr Next, Reserved; }
        [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, uint device, ref WAVEFORMATEX f, IntPtr callback, IntPtr inst, uint flags);
        [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);

        public const int Rate = 48000;
        const int Block = 960, Blocks = 4;   // 20 ms each: 80 ms ahead

        readonly string folder;
        readonly List<FileStream> tracks = new List<FileStream>();
        readonly object gate = new object();
        Thread thread;
        volatile bool closing, playing, ready;
        long next;                       // the next sample to hand to Windows
        double wantFrom = -1;            // jump here first
        float peakL, peakR;
        public volatile float Volume = 0.85f;
        /// <summary>The edit as it is right now. Swapped whole, never changed in place while playing.</summary>
        public ClipEdit Edit;
        public bool Ready { get { return ready; } }
        public string Error = "";
        public float[][] Peaks = new float[0][];      // for drawing: the loudest sample of every 1/200 s, per lane
        public const int PeaksPerSecond = 200;

        bool small;                      // a long clip: unpacked at half the rate, one channel, a quarter of the space

        public MixPlayer(string folder) { this.folder = folder; }

        /// <summary>Unpacks every lane's sound (in the background) and says when it's done.</summary>
        public void Load(string src, IList<int> streams, bool longClip, Action done)
        {
            small = longClip;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    Directory.CreateDirectory(folder);
                    var files = new List<string>();
                    var a = new System.Text.StringBuilder("-hide_banner -loglevel error -y -i \"" + src + "\" ");
                    for (int i = 0; i < streams.Count; i++)
                    {
                        string f = Path.Combine(folder, "lane" + i + ".pcm");
                        files.Add(f);
                        a.Append("-map 0:a:").Append(streams[i]).Append(small ? " -af aresample=24000:async=1:first_pts=0 -ac 1" : " -af aresample=48000:async=1:first_pts=0 -ac 2").Append(" -f s16le \"").Append(f).Append("\" ");
                    }
                    if (streams.Count > 0)
                    {
                        string err;
                        int code = Engine.Run(Paths.FFmpeg, a.ToString(), 5 * 60 * 1000, out err);
                        if (code != 0) { Error = err.Trim(); Log.Write("Editor sound: " + Error); }
                    }
                    var peaks = new List<float[]>();
                    foreach (string f in files) if (!closing) peaks.Add(File.Exists(f) ? PeaksOf(f) : new float[0]);
                    lock (gate)
                    {
                        if (closing) { Clean(); return; }
                        foreach (string f in files) tracks.Add(File.Exists(f) ? new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16) : null);
                        Peaks = peaks.ToArray();
                        ready = Error == "" && streams.Count > 0;
                    }
                }
                catch (Exception ex) { Error = ex.Message; Log.Write("Editor sound: " + ex.Message); }
                if (!closing && done != null) done();
            });
        }

        float[] PeaksOf(string file)
        {
            int per = (small ? Rate / 4 : Rate) / PeaksPerSecond;   // in groups of 4 bytes
            var l = new List<float>();
            var buf = new byte[per * 4 * 200];
            using (var f = File.OpenRead(file))
            {
                int n;
                while ((n = Fill(f, buf, buf.Length)) > 0)
                    for (int at = 0; at < n; at += per * 4)
                    {
                        int top = 0;
                        for (int i = at; i + 1 < Math.Min(n, at + per * 4); i += 2) { int v = Math.Abs((int)(short)(buf[i] | buf[i + 1] << 8)); if (v > top) top = v; }
                        l.Add(top / 32768f);
                    }
            }
            return l.ToArray();
        }

        static int Fill(Stream s, byte[] buf, int want) { int got = 0, r; while (got < want && (r = s.Read(buf, got, want - got)) > 0) got += r; return got; }

        /// <summary>Mixes n samples from a position: what you hear, and what the self-test checks.</summary>
        internal void Mix(long at, int n, float[] stereo)
        {
            Array.Clear(stereo, 0, n * 2);
            var e = Edit;
            if (e == null) return;
            var raw = new byte[n * 4];
            for (int k = 0; k < tracks.Count && k < e.Lanes.Count; k++)
            {
                var l = e.Lanes[k];
                if (tracks[k] == null || !l.InMix || l.Muted) continue;
                if ((small ? at : at * 4) >= tracks[k].Length) continue;
                tracks[k].Position = small ? at / 2 * 2 : at * 4;
                int got = small ? Fill(tracks[k], raw, n / 2 * 2) : Fill(tracks[k], raw, raw.Length) / 4;
                double g0 = ClipEdit.Gain(l, at / (double)Rate), g1 = ClipEdit.Gain(l, (at + n) / (double)Rate);
                for (int i = 0; i < got; i++)
                {
                    float g = (float)((g0 + (g1 - g0) * i / n) / 32768);
                    int a = small ? i / 2 * 2 : i * 4, b = small ? a : a + 2;
                    stereo[i * 2] += (short)(raw[a] | raw[a + 1] << 8) * g;
                    stereo[i * 2 + 1] += (short)(raw[b] | raw[b + 1] << 8) * g;
                }
            }
        }

        public void Play(double from)
        {
            lock (gate) { wantFrom = from; }
            playing = true;
            if (thread != null || !ready) return;
            thread = new Thread(Run) { IsBackground = true, Name = "Editor sound", Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }

        public void Pause() { playing = false; peakL = peakR = 0; }

        /// <summary>Called with the picture's position: more than a twelfth of a second apart, the sound jumps to it.</summary>
        public void Follow(double picture)
        {
            if (!playing) return;
            double heard = (Interlocked.Read(ref next) - Block * (Blocks - 1)) / (double)Rate;
            lock (gate) if (wantFrom < 0 && Math.Abs(heard - picture) > 0.085) wantFrom = picture;
        }

        public void TakePeak(out float l, out float r) { l = peakL; r = peakR; peakL *= 0.8f; peakR *= 0.8f; }

        void Run()
        {
            IntPtr dev = IntPtr.Zero;
            var evt = new AutoResetEvent(false);
            var data = new IntPtr[Blocks]; var hdr = new IntPtr[Blocks];
            int hs = Marshal.SizeOf(typeof(WAVEHDR));
            try
            {
                var f = new WAVEFORMATEX { Tag = 1, Channels = 2, Rate = Rate, Bytes = Rate * 4, Align = 4, Bits = 16 };
                int rc = waveOutOpen(out dev, 0xFFFFFFFF, ref f, evt.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 0x50000);
                if (rc != 0) { Error = "Windows couldn't open your speakers (" + rc + ")"; Log.Write("Editor sound: " + Error); return; }
                for (int i = 0; i < Blocks; i++)
                {
                    data[i] = Marshal.AllocHGlobal(Block * 4);
                    hdr[i] = Marshal.AllocHGlobal(hs);
                    Marshal.StructureToPtr(new WAVEHDR { Data = data[i], Length = Block * 4 }, hdr[i], false);
                    waveOutPrepareHeader(dev, hdr[i], hs);
                }
                var mix = new float[Block * 2];
                var bytes = new byte[Block * 4];
                var queued = new bool[Blocks];
                float level = 0;
                while (!closing)
                {
                    evt.WaitOne(10);
                    for (int i = 0; i < Blocks && !closing; i++)
                    {
                        var h = (WAVEHDR)Marshal.PtrToStructure(hdr[i], typeof(WAVEHDR));
                        if (queued[i] && (h.Flags & 1) == 0) continue;   // still playing
                        if (!playing && level <= 0) { queued[i] = false; continue; }
                        lock (gate)
                        {
                            if (wantFrom >= 0 && level <= 0) { Interlocked.Exchange(ref next, (long)(wantFrom * Rate)); wantFrom = -1; }
                            // fade over one block when it stops, starts or jumps, so it never clicks
                            float to = playing && wantFrom < 0 ? 1 : 0;
                            Mix(Interlocked.Read(ref next), Block, mix);
                            float pl = 0, pr = 0;
                            for (int s = 0; s < Block; s++)
                            {
                                float g = (level + (to - level) * s / Block);
                                float l = mix[s * 2] * g, r = mix[s * 2 + 1] * g;
                                pl = Math.Max(pl, Math.Abs(l)); pr = Math.Max(pr, Math.Abs(r));
                                Put(bytes, s * 4, l * Volume); Put(bytes, s * 4 + 2, r * Volume);
                            }
                            level = to;
                            peakL = Math.Max(peakL, pl); peakR = Math.Max(peakR, pr);
                            Interlocked.Add(ref next, Block);
                        }
                        Marshal.Copy(bytes, 0, data[i], bytes.Length);
                        waveOutWrite(dev, hdr[i], hs);
                        queued[i] = true;
                    }
                }
            }
            catch (Exception ex) { Log.Write("Editor sound: " + ex.Message); }
            finally
            {
                if (dev != IntPtr.Zero)
                {
                    waveOutReset(dev);
                    for (int i = 0; i < Blocks; i++) if (hdr[i] != IntPtr.Zero) waveOutUnprepareHeader(dev, hdr[i], hs);
                    waveOutClose(dev);
                }
                for (int i = 0; i < Blocks; i++) { if (hdr[i] != IntPtr.Zero) Marshal.FreeHGlobal(hdr[i]); if (data[i] != IntPtr.Zero) Marshal.FreeHGlobal(data[i]); }
                evt.Dispose();
                lock (gate) Clean();
            }
        }

        static void Put(byte[] b, int at, float v)
        {
            int i = (int)(Math.Max(-1f, Math.Min(1f, v)) * 32767);
            b[at] = (byte)i; b[at + 1] = (byte)(i >> 8);
        }

        void Clean()
        {
            foreach (var t in tracks) if (t != null) t.Dispose();
            tracks.Clear();
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch { }
        }

        public void Dispose()
        {
            playing = false; ready = false; closing = true;
            if (thread == null) lock (gate) Clean();
        }
    }
}
