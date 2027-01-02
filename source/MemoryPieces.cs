using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Sovereign
{
    /// <summary>One piece of the replay (2 seconds) held in memory.</summary>
    class MemPiece
    {
        public int Index;
        public DateTime Created;
        public double First = double.NaN;     // its first picture's time on the video's own clock
        public long Length;
        public bool Closed;
        public readonly List<byte[]> Blocks = new List<byte[]>();
        public bool Gone;
        public bool Writing;     // on its way to the disk
    }

    /// <summary>The replay in memory instead of on the disk. ffmpeg writes one long MPEG-TS stream into a pipe; it's cut into pieces
    /// at the same pictures the disk version would cut it. What doesn't fit, and every recording you started yourself, goes to
    /// the disk after all, under the names the disk version uses.</summary>
    class MemoryPieces
    {
        public const int BlockSize = 1 << 20;
        readonly object gate = new object();
        readonly List<MemPiece> pieces = new List<MemPiece>();
        readonly Stack<byte[]> free = new Stack<byte[]>();   // used again and again, so the garbage collector has nothing to do
        long held;                                           // bytes in blocks
        readonly object diskGate = new object();
        int spilling;

        /// <summary>The most memory it takes.</summary>
        public long Most = DefaultMost();
        /// <summary>Pieces from this moment on are also wanted on the disk (a recording is running), ticks.</summary>
        public long DiskFrom = long.MaxValue;
        public string Folder = "";
        public string LastError = "";

        [StructLayout(LayoutKind.Sequential)] class MEM { public uint Length = 64, Load; public ulong Total, Free, a, b, c, d, e; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In, Out] MEM m);
        /// <summary>A quarter of this PC's memory, 8 GB at most.</summary>
        public static long DefaultMost()
        {
            var m = new MEM();
            long total = GlobalMemoryStatusEx(m) ? (long)m.Total : 8L << 30;
            return Math.Max(256L << 20, Math.Min(8L << 30, total / 4));
        }
        static long FreeMemory() { var m = new MEM(); return GlobalMemoryStatusEx(m) ? (long)m.Free : long.MaxValue; }

        public long Bytes { get { lock (gate) return pieces.Sum(p => p.Length); } }
        public int Count { get { lock (gate) return pieces.Count; } }
        public List<MemPiece> List() { lock (gate) return pieces.ToList(); }

        void Release(MemPiece p)   // inside the lock
        {
            p.Gone = true;
            foreach (var b in p.Blocks) { held -= b.Length; if (free.Count < 24) free.Push(b); }
            p.Blocks.Clear();
        }

        public void Drop(MemPiece p) { lock (gate) { if (p.Gone) return; pieces.Remove(p); Release(p); } }
        public void Clear() { lock (gate) { foreach (var p in pieces) Release(p); pieces.Clear(); free.Clear(); } }

        /// <summary>Copies a piece out, a block at a time. False when it was dropped meanwhile.</summary>
        public bool CopyTo(MemPiece p, Stream to)
        {
            var buf = new byte[BlockSize];
            long at = 0;
            while (true)
            {
                int n;
                lock (gate)
                {
                    if (p.Gone) return false;
                    n = (int)Math.Min(BlockSize, p.Length - at);
                    if (n > 0) Buffer.BlockCopy(p.Blocks[(int)(at / BlockSize)], 0, buf, 0, n);
                }
                if (n <= 0) return true;
                to.Write(buf, 0, n);
                at += n;
            }
        }

        internal MemPiece Open(int index, DateTime created)
        {
            var p = new MemPiece { Index = index, Created = created };
            lock (gate) pieces.Add(p);
            return p;
        }

        internal void Append(MemPiece p, byte[] b, int off, int n)
        {
            lock (gate)
            {
                if (p.Gone) return;
                while (n > 0)
                {
                    int at = (int)(p.Length % BlockSize);
                    if (at == 0) { p.Blocks.Add(free.Count > 0 ? free.Pop() : new byte[BlockSize]); held += BlockSize; }
                    int k = Math.Min(n, BlockSize - at);
                    Buffer.BlockCopy(b, off, p.Blocks[p.Blocks.Count - 1], at, k);
                    p.Length += k; off += k; n -= k;
                }
            }
        }

        internal void Close(MemPiece p)
        {
            lock (gate) p.Closed = true;
            Spill();
        }

        /// <summary>Moves to the disk what has to be there: a running recording, and the oldest pieces when memory is full.</summary>
        public void Spill()
        {
            if (Interlocked.CompareExchange(ref spilling, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(_ => { try { SpillNow(); } finally { Interlocked.Exchange(ref spilling, 0); } });
        }

        internal void SpillNow()
        {
            lock (diskGate)
                while (true)
                {
                    MemPiece p;
                    lock (gate)
                    {
                        long from = Interlocked.Read(ref DiskFrom);
                        p = pieces.FirstOrDefault(x => x.Closed && !x.Writing && x.Created.Ticks >= from);
                        if (p == null && (held > Most || (held > 64L << 20 && FreeMemory() < 1L << 30))) p = pieces.FirstOrDefault(x => x.Closed && !x.Writing);
                        if (p == null) return;
                        p.Writing = true;
                    }
                    string f = Path.Combine(Folder, "seg_" + p.Index.ToString("0000000000", CultureInfo.InvariantCulture) + ".ts"), tmp = f + ".tmp";
                    try
                    {
                        bool ok;
                        using (var s = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.Read)) ok = CopyTo(p, s);
                        if (!ok) { File.Delete(tmp); continue; }
                        File.SetCreationTimeUtc(tmp, p.Created);   // the disk version goes by this
                        lock (gate)
                        {
                            if (p.Gone) { File.Delete(tmp); continue; }
                            File.Delete(f); File.Move(tmp, f);
                            pieces.Remove(p); Release(p);
                        }
                    }
                    catch (Exception ex)
                    {
                        // a full disk, say: keep it in memory, unless that's full too
                        LastError = ex.Message;
                        Log.Write("The replay couldn't move to the disk: " + ex.Message);
                        try { File.Delete(tmp); } catch { }
                        lock (gate) { if (held > Most + Most / 4) { pieces.Remove(p); Release(p); } else p.Writing = false; }
                        return;
                    }
                }
        }
    }

    /// <summary>The pipe one capture process writes into, and the cutting.</summary>
    class PieceReader : IDisposable
    {
        const int Ts = 188;
        static int counter;
        public readonly string PipeName = "Sovereign_video_" + System.Diagnostics.Process.GetCurrentProcess().Id + "_" + Interlocked.Increment(ref counter);
        readonly MemoryPieces store;
        readonly double seconds;
        readonly NamedPipeServerStream pipe;
        int next;
        volatile bool closing;

        // the stream
        readonly byte[] pat = new byte[Ts], pmt = new byte[Ts];
        bool havePat, havePmt;
        int pmtPid = -1, videoPid = -1;
        MemPiece piece;
        double start = double.NaN;     // the first picture's time in this piece

        public PieceReader(MemoryPieces store, int firstIndex, double seconds) : this(store, firstIndex, seconds, true) { }
        internal PieceReader(MemoryPieces store, int firstIndex, double seconds, bool withPipe)
        {
            this.store = store; next = firstIndex; this.seconds = seconds;
            if (!withPipe) return;
            pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4 << 20, 0);
            new Thread(Run) { IsBackground = true, Name = "Replay in memory", Priority = ThreadPriority.AboveNormal }.Start();
        }

        public string FfmpegPath { get { return @"\\.\pipe\" + PipeName; } }

        void Run()
        {
            try
            {
                IAsyncResult ar = pipe.BeginWaitForConnection(null, null);
                while (!ar.AsyncWaitHandle.WaitOne(200)) if (closing) return;
                pipe.EndWaitForConnection(ar);
                var buf = new byte[Ts * 1400];
                int have = 0, n;
                while ((n = pipe.Read(buf, have, buf.Length - have)) > 0)
                {
                    have += n;
                    int whole = have / Ts * Ts;
                    Feed(buf, whole);
                    Buffer.BlockCopy(buf, whole, buf, 0, have - whole);
                    have -= whole;
                }
            }
            catch (Exception ex) { if (!closing) Log.Write("Replay in memory: " + ex.Message); }
            finally { End(); try { pipe.Dispose(); } catch { } }
        }

        /// <summary>Whole packets of 188 bytes.</summary>
        internal void Feed(byte[] b, int len)
        {
            int from = 0;
            for (int i = 0; i + Ts <= len; i += Ts)
            {
                if (b[i] != 0x47) continue;
                int pid = (b[i + 1] & 0x1F) << 8 | b[i + 2];
                bool first = (b[i + 1] & 0x40) != 0;
                int body = i + 4;
                bool random = false;
                if ((b[i + 3] & 0x20) != 0) { int al = b[i + 4]; random = al > 0 && (b[i + 5] & 0x40) != 0; body = i + 5 + al; }
                if (pid == 0 && first)
                {
                    Buffer.BlockCopy(b, i, pat, 0, Ts); havePat = true;
                    int t = body + 1 + b[body];                       // the table
                    if (t + 12 <= i + Ts) pmtPid = (b[t + 10] & 0x1F) << 8 | b[t + 11];
                }
                else if (pid == pmtPid && first)
                {
                    Buffer.BlockCopy(b, i, pmt, 0, Ts); havePmt = true;
                    int t = body + 1 + b[body];
                    if (t + 12 <= i + Ts) { int info = (b[t + 10] & 0x0F) << 8 | b[t + 11], s = t + 12 + info; if (s + 3 <= i + Ts) videoPid = (b[s + 1] & 0x1F) << 8 | b[s + 2]; }   // the picture is always the first stream
                }
                else if (pid == videoPid && first && random && havePat && havePmt)
                {
                    double at = Time(b, body, i + Ts);
                    double since = double.IsNaN(at) || double.IsNaN(start) ? double.NaN : at - start;
                    if (since < -1) since += 8589934592.0 / 90000;    // the clock starts over after 26.5 hours
                    if (piece == null || double.IsNaN(since) || since >= seconds - 0.1)
                    {
                        if (piece != null) { store.Append(piece, b, from, i - from); store.Close(piece); }
                        from = i;
                        piece = store.Open(next++, DateTime.UtcNow);
                        store.Append(piece, pat, 0, Ts); store.Append(piece, pmt, 0, Ts);
                        start = piece.First = at;
                    }
                }
                if (piece == null) from = i + Ts;                     // nothing to show before the first whole picture
            }
            if (piece != null && len > from) store.Append(piece, b, from, len - from);
        }

        /// <summary>The time of the first picture in a piece, on the video's own clock, or NaN.</summary>
        internal static double FirstPicture(byte[] b, int len)
        {
            int pmtPid = -1, videoPid = -1;
            for (int i = 0; i + Ts <= len; i += Ts)
            {
                if (b[i] != 0x47) return double.NaN;
                if ((b[i + 1] & 0x40) == 0) continue;
                int pid = (b[i + 1] & 0x1F) << 8 | b[i + 2], body = (b[i + 3] & 0x20) != 0 ? i + 5 + b[i + 4] : i + 4;
                if (body >= i + Ts) continue;
                if (pid == videoPid) return Time(b, body, i + Ts);
                if (pid != 0 && pid != pmtPid) continue;
                int t = body + 1 + b[body];
                if (t + 12 > i + Ts) continue;
                if (pid == 0) pmtPid = (b[t + 10] & 0x1F) << 8 | b[t + 11];
                else { int s = t + 12 + ((b[t + 10] & 0x0F) << 8 | b[t + 11]); if (s + 3 <= i + Ts) videoPid = (b[s + 1] & 0x1F) << 8 | b[s + 2]; }
            }
            return double.NaN;
        }

        static double Time(byte[] b, int p, int end)
        {
            if (p + 14 > end || b[p] != 0 || b[p + 1] != 0 || b[p + 2] != 1 || (b[p + 7] & 0x80) == 0) return double.NaN;
            long t = (b[p + 9] >> 1 & 7) * (1L << 30) + b[p + 10] * (1L << 22) + (b[p + 11] >> 1) * (1L << 15) + b[p + 12] * 128L + (b[p + 13] >> 1);
            return t / 90000.0;
        }

        internal void End() { var p = piece; piece = null; if (p != null) store.Close(p); }

        public void Dispose() { closing = true; }
    }
}
