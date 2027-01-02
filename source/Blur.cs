using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;

namespace Sovereign
{
    /// <summary>The little bit of Direct3D 11 the motion blur needs: compute shaders (Blur.hlsl) on textures.</summary>
    sealed class BlurCard : IDisposable
    {
        [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, int[] levels, uint levelCount, uint sdk, out IntPtr device, out int level, out IntPtr context);
        [DllImport("d3dcompiler_47.dll")] static extern int D3DCompile(byte[] src, IntPtr size, [MarshalAs(UnmanagedType.LPStr)] string name, IntPtr defines, IntPtr include, [MarshalAs(UnmanagedType.LPStr)] string entry, [MarshalAs(UnmanagedType.LPStr)] string target, uint flags1, uint flags2, out IntPtr code, out IntPtr errors);

        [StructLayout(LayoutKind.Sequential)] struct TexDesc { public int W, H, Mips, Array, Format, Samples, Quality, Usage, Bind, Cpu, Misc; }
        [StructLayout(LayoutKind.Sequential)] struct BufDesc { public int Size, Usage, Bind, Cpu, Misc, Stride; }
        [StructLayout(LayoutKind.Sequential)] struct ViewDesc { public int Format, Dim, A, B, C, D; }
        [StructLayout(LayoutKind.Sequential)] struct SampDesc { public int Filter, U, V, W; public float Bias; public int Aniso, Cmp; public float B0, B1, B2, B3, Min, Max; }
        [StructLayout(LayoutKind.Sequential)] struct Mapped { public IntPtr Data; public int Row, Depth; }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MakeTex(IntPtr self, ref TexDesc d, IntPtr init, out IntPtr r);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MakeBuf(IntPtr self, ref BufDesc d, IntPtr init, out IntPtr r);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MakeView(IntPtr self, IntPtr res, ref ViewDesc d, out IntPtr r);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MakeShader(IntPtr self, IntPtr code, IntPtr size, IntPtr linkage, out IntPtr r);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MakeSamp(IntPtr self, ref SampDesc d, out IntPtr r);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MapFn(IntPtr self, IntPtr res, int sub, int type, int flags, out Mapped m);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void UnmapFn(IntPtr self, IntPtr res, int sub);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void DispatchFn(IntPtr self, int x, int y, int z);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void CopyFn(IntPtr self, IntPtr dst, IntPtr src);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void UpdateFn(IntPtr self, IntPtr dst, int sub, IntPtr box, IntPtr data, int row, int depth);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void SetFn(IntPtr self, int start, int n, IntPtr[] views);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void SetUavFn(IntPtr self, int start, int n, IntPtr[] views, IntPtr counts);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void ShaderFn(IntPtr self, IntPtr shader, IntPtr inst, int n);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void GetFn(IntPtr self, out IntPtr x);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PriorityFn(IntPtr self, int p);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr BlobPtr(IntPtr self);

        const int R8 = 61, RG8 = 49, RG16F = 34, SRV = 8, UAV = 128;
        static T M<T>(IntPtr obj, int slot) where T : class
        {
            return (T)(object)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), slot * IntPtr.Size), typeof(T));
        }
        static void Ok(int hr, string what) { if (hr < 0) throw new InvalidOperationException(what + " (0x" + hr.ToString("X8") + ")"); }

        readonly List<IntPtr> all = new List<IntPtr>();
        IntPtr dev, ctx, cb, samp;
        readonly MapFn map; readonly UnmapFn unmap; readonly DispatchFn dispatch; readonly CopyFn copy; readonly UpdateFn update;
        readonly SetFn setSrv, setSamp, setCb; readonly SetUavFn setUav; readonly ShaderFn setShader;
        readonly Dictionary<string, IntPtr> shaders = new Dictionary<string, IntPtr>();
        static readonly Dictionary<string, byte[]> compiled = new Dictionary<string, byte[]>();

        internal static int Driver = 1;     // 5: worked out by the processor, for a self-test while a game is open

        public readonly int W, H, Ring;
        IntPtr luma, chroma, flow, lumaAll, chromaAll, flowAll, flowOut;
        IntPtr[,] bigger, smaller;      // each frame's sizes of the picture, one to read and the next to write
        int levels;
        class Cells { public int W, H; public IntPtr[] Tex = new IntPtr[2], Read = new IntPtr[2], Write = new IntPtr[2]; }
        readonly Cells[] cells = new Cells[6];
        IntPtr outY, outUV, outYw, outUVw, raw, rawRead, rawWrite;
        class Back { public IntPtr Y, UV; }
        readonly Back[] backs = new Back[3];
        int sent, got;
        readonly int[] con = new int[12 + 64 + 64];

        IntPtr Keep(IntPtr p) { all.Add(p); return p; }

        public BlurCard(int w, int h, int ring)
        {
            W = w; H = h; Ring = ring;
            int level;
            Ok(D3D11CreateDevice(IntPtr.Zero, Driver, IntPtr.Zero, 0, new[] { 0xB000 }, 1, 7, out dev, out level, out ctx), "the graphics card didn't start");
            try
            {
                // behind everything else that draws
                Guid dx = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c"); IntPtr dxgi;
                if (Marshal.QueryInterface(dev, ref dx, out dxgi) == 0) { M<PriorityFn>(dxgi, 10)(dxgi, -7); Marshal.Release(dxgi); }
                map = M<MapFn>(ctx, 14); unmap = M<UnmapFn>(ctx, 15); dispatch = M<DispatchFn>(ctx, 41); copy = M<CopyFn>(ctx, 47); update = M<UpdateFn>(ctx, 48);
                setSrv = M<SetFn>(ctx, 67); setUav = M<SetUavFn>(ctx, 68); setShader = M<ShaderFn>(ctx, 69); setSamp = M<SetFn>(ctx, 70); setCb = M<SetFn>(ctx, 71);

                foreach (string s in new[] { "Half", "Search", "Median", "Refine", "Tidy", "BlurY", "BlurUV" })
                {
                    byte[] code = Compile(s);
                    var pin = GCHandle.Alloc(code, GCHandleType.Pinned);
                    IntPtr sh;
                    try { Ok(M<MakeShader>(dev, 18)(dev, pin.AddrOfPinnedObject(), (IntPtr)code.Length, IntPtr.Zero, out sh), s); } finally { pin.Free(); }
                    shaders[s] = Keep(sh);
                }

                levels = 6;
                while (levels > 2 && (Math.Min(W, H) >> (levels - 1)) < 24) levels--;
                luma = Tex(W, H, levels, Ring, R8, 0, SRV | UAV, 0, 0);
                chroma = Tex(W / 2, H / 2, 1, Ring, RG8, 0, SRV, 0, 0);
                flow = Tex(W, H, 1, Ring, RG16F, 0, SRV | UAV, 0, 0);
                lumaAll = Srv(luma, R8, levels, 0, Ring); chromaAll = Srv(chroma, RG8, 1, 0, Ring); flowAll = Srv(flow, RG16F, 1, 0, Ring);
                bigger = new IntPtr[Ring, levels]; smaller = new IntPtr[Ring, levels];
                for (int i = 0; i < Ring; i++) for (int l = 1; l < levels; l++)
                {
                    var from = new ViewDesc { Format = R8, Dim = 5, A = l - 1, B = 1, C = i, D = 1 }; var to = new ViewDesc { Format = R8, Dim = 5, A = l, B = i, C = 1 };
                    Ok(M<MakeView>(dev, 7)(dev, luma, ref from, out bigger[i, l]), "a view"); Keep(bigger[i, l]);
                    Ok(M<MakeView>(dev, 8)(dev, luma, ref to, out smaller[i, l]), "a view"); Keep(smaller[i, l]);
                }
                flowOut = Uav(flow, RG16F, true);
                for (int l = 1; l < levels; l++)
                {
                    var c = cells[l] = new Cells { W = Math.Max(1, ((W >> l) + 3) / 4), H = Math.Max(1, ((H >> l) + 3) / 4) };
                    for (int i = 0; i < 2; i++) { c.Tex[i] = Tex(c.W, c.H, 1, 1, RG16F, 0, SRV | UAV, 0, 0); c.Read[i] = Srv(c.Tex[i], RG16F, 1, -1, 1); c.Write[i] = Uav(c.Tex[i], RG16F, false); }
                }
                raw = Tex(W, H, 1, 1, RG16F, 0, SRV | UAV, 0, 0); rawRead = Srv(raw, RG16F, 1, -1, 1); rawWrite = Uav(raw, RG16F, false);
                outY = Tex(W, H, 1, 1, R8, 0, UAV, 0, 0); outYw = Uav(outY, R8, false);
                outUV = Tex(W / 2, H / 2, 1, 1, RG8, 0, UAV, 0, 0); outUVw = Uav(outUV, RG8, false);
                for (int i = 0; i < backs.Length; i++) backs[i] = new Back { Y = Tex(W, H, 1, 1, R8, 3, 0, 0x20000, 0), UV = Tex(W / 2, H / 2, 1, 1, RG8, 3, 0, 0x20000, 0) };

                var bd = new BufDesc { Size = con.Length * 4, Bind = 4 };
                Ok(M<MakeBuf>(dev, 3)(dev, ref bd, IntPtr.Zero, out cb), "a buffer"); Keep(cb);
                var sd = new SampDesc { Filter = 0x14, U = 3, V = 3, W = 3, Cmp = 1, Max = float.MaxValue, Aniso = 1 };   // linear within a size of the picture
                Ok(M<MakeSamp>(dev, 23)(dev, ref sd, out samp), "a sampler"); Keep(samp);
                setCb(ctx, 0, 1, new[] { cb }); setSamp(ctx, 0, 1, new[] { samp });
            }
            catch { Dispose(); throw; }
        }

        static byte[] Compile(string entry)
        {
            lock (compiled)
            {
                byte[] r;
                if (compiled.TryGetValue(entry, out r)) return r;
                byte[] src;
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Blur.hlsl")) { src = new byte[s.Length]; s.Read(src, 0, src.Length); }
                IntPtr code, err;
                int hr = D3DCompile(src, (IntPtr)src.Length, "Blur.hlsl", IntPtr.Zero, IntPtr.Zero, entry, "cs_5_0", 1 << 15, 0, out code, out err);
                string why = err != IntPtr.Zero ? Marshal.PtrToStringAnsi(M<BlobPtr>(err, 3)(err)) : "";
                if (err != IntPtr.Zero) Marshal.Release(err);
                if (hr < 0) throw new InvalidOperationException("motion blur's " + entry + ": " + why);
                r = new byte[(int)M<BlobPtr>(code, 4)(code)];
                Marshal.Copy(M<BlobPtr>(code, 3)(code), r, 0, r.Length);
                Marshal.Release(code);
                return compiled[entry] = r;
            }
        }

        IntPtr Tex(int w, int h, int m, int array, int format, int usage, int bind, int cpu, int misc)
        {
            var d = new TexDesc { W = w, H = h, Mips = m, Array = array, Format = format, Samples = 1, Usage = usage, Bind = bind, Cpu = cpu, Misc = misc };
            IntPtr r; Ok(M<MakeTex>(dev, 5)(dev, ref d, IntPtr.Zero, out r), "no room on the graphics card"); return Keep(r);
        }
        IntPtr Srv(IntPtr t, int format, int m, int first, int n)
        {
            var d = first < 0 ? new ViewDesc { Format = format, Dim = 4, A = 0, B = m } : new ViewDesc { Format = format, Dim = 5, A = 0, B = m, C = first, D = n };
            IntPtr r; Ok(M<MakeView>(dev, 7)(dev, t, ref d, out r), "a view"); return Keep(r);
        }
        IntPtr Uav(IntPtr t, int format, bool array)
        {
            var d = array ? new ViewDesc { Format = format, Dim = 5, A = 0, B = 0, C = Ring } : new ViewDesc { Format = format, Dim = 4, A = 0 };
            IntPtr r; Ok(M<MakeView>(dev, 8)(dev, t, ref d, out r), "a view"); return Keep(r);
        }

        static readonly IntPtr[] None = new IntPtr[4];
        void Pass(string shader, int x, int y, IntPtr[] read, IntPtr[] write)
        {
            setSrv(ctx, 0, 4, None); setUav(ctx, 0, 3, None, IntPtr.Zero);
            var pin = GCHandle.Alloc(con, GCHandleType.Pinned);
            try { update(ctx, cb, 0, IntPtr.Zero, pin.AddrOfPinnedObject(), 0, 0); } finally { pin.Free(); }
            setUav(ctx, 0, 3, write, IntPtr.Zero); setSrv(ctx, 0, 4, read);
            setShader(ctx, shaders[shader], IntPtr.Zero, 0);
            dispatch(ctx, (x + 7) / 8, (y + 7) / 8, 1);
        }

        /// <summary>A frame (NV12) into one of the places on the card.</summary>
        public void Upload(byte[] nv12, int slice)
        {
            var pin = GCHandle.Alloc(nv12, GCHandleType.Pinned);
            try
            {
                setSrv(ctx, 0, 4, None);
                update(ctx, luma, slice * levels, IntPtr.Zero, pin.AddrOfPinnedObject(), W, 0);
                update(ctx, chroma, slice, IntPtr.Zero, IntPtr.Add(pin.AddrOfPinnedObject(), W * H), W, 0);
            }
            finally { pin.Free(); }
            // its smaller sizes, for the search (made here: not every driver does it by itself)
            Array.Clear(con, 0, con.Length);
            for (int l = 1; l < levels; l++)
            {
                con[0] = Math.Max(1, W >> l); con[1] = Math.Max(1, H >> l);
                Pass("Half", con[0], con[1], new[] { bigger[slice, l], IntPtr.Zero, IntPtr.Zero, IntPtr.Zero }, new[] { IntPtr.Zero, IntPtr.Zero, smaller[slice, l] });
            }
        }

        /// <summary>How everything moved from the frame at a to the one at b.</summary>
        public void Track(int a, int b)
        {
            Array.Clear(con, 0, con.Length);
            con[0] = W; con[1] = H; con[8] = a; con[9] = b;
            for (int l = levels - 1; l >= 1; l--)
            {
                var c = cells[l]; var up = l + 1 < levels ? cells[l + 1] : null;
                con[2] = c.W; con[3] = c.H; con[4] = up != null ? up.W : 0; con[5] = up != null ? up.H : 0; con[6] = l; con[7] = up == null ? 1 : 0; con[10] = l == 1 ? 1 : 0;
                Pass("Search", c.W, c.H, new[] { lumaAll, IntPtr.Zero, IntPtr.Zero, up != null ? up.Read[1] : IntPtr.Zero }, new[] { c.Write[0], IntPtr.Zero, IntPtr.Zero });
                Pass("Median", c.W, c.H, new[] { IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, c.Read[0] }, new[] { c.Write[1], IntPtr.Zero, IntPtr.Zero });
            }
            Pass("Refine", W, H, new[] { lumaAll, IntPtr.Zero, IntPtr.Zero, cells[1].Read[1] }, new[] { rawWrite, IntPtr.Zero, IntPtr.Zero });
            Pass("Tidy", W, H, new[] { IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, rawRead }, new[] { IntPtr.Zero, flowOut, IntPtr.Zero });
        }

        public struct Part { public int A, B; public double From, To, Weight; }

        static int Bits(double d) { return BitConverter.ToInt32(BitConverter.GetBytes((float)d), 0); }

        /// <summary>Adds up what the shutter sees and sends it on its way back.</summary>
        public void Blur(List<Part> parts)
        {
            Array.Clear(con, 0, con.Length);
            con[0] = W; con[1] = H; con[11] = Math.Min(16, parts.Count);
            for (int i = 0; i < con[11]; i++)
            {
                con[12 + 4 * i] = Bits(parts[i].From); con[13 + 4 * i] = Bits(parts[i].To); con[14 + 4 * i] = Bits(parts[i].Weight);
                con[76 + 4 * i] = parts[i].A; con[77 + 4 * i] = parts[i].B;
            }
            var read = new[] { lumaAll, chromaAll, flowAll, IntPtr.Zero };
            Pass("BlurY", W, H, read, new[] { IntPtr.Zero, IntPtr.Zero, outYw });
            Pass("BlurUV", W / 2, H / 2, read, new[] { outUVw, IntPtr.Zero, IntPtr.Zero });
            setUav(ctx, 0, 3, None, IntPtr.Zero);
            var b = backs[sent++ % backs.Length];
            copy(ctx, b.Y, outY); copy(ctx, b.UV, outUV);
        }

        public int Under { get { return sent - got; } }
        public bool Full { get { return Under >= backs.Length; } }

        /// <summary>The oldest blurred frame, back in memory.</summary>
        public void Take(byte[] nv12)
        {
            var b = backs[got++ % backs.Length];
            Read(b.Y, nv12, 0, H); Read(b.UV, nv12, W * H, H / 2);
        }
        void Read(IntPtr t, byte[] to, int at, int rows)
        {
            Mapped m; Ok(map(ctx, t, 0, 1, 0, out m), "the graphics card stopped");
            if (m.Row == W) Marshal.Copy(m.Data, to, at, W * rows);
            else for (int y = 0; y < rows; y++) Marshal.Copy(IntPtr.Add(m.Data, y * m.Row), to, at + y * W, W);
            unmap(ctx, t, 0);
        }

        public void Dispose()
        {
            for (int i = all.Count - 1; i >= 0; i--) if (all[i] != IntPtr.Zero) Marshal.Release(all[i]);
            all.Clear();
            if (ctx != IntPtr.Zero) { Marshal.Release(ctx); ctx = IntPtr.Zero; }
            if (dev != IntPtr.Zero) { Marshal.Release(dev); dev = IntPtr.Zero; }
        }
    }

    /// <summary>Motion blur like a camera's: what moved while the shutter was open is smeared along its way, at the clip's
    /// own frame rate. Frames that only repeat the one before (a clip faster than the screen) are found and filled in.</summary>
    static class Blur
    {
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        /// <summary>How long the shutter is open at 100 %.</summary>
        public const double Longest = 1 / 60.0;
        public static double Shutter(int percent) { return Math.Max(0, Math.Min(100, percent)) / 100.0 * Longest; }

        internal class Real { public int At; public double When; public byte[] Data; public int Slice = -1; }

        /// <summary>Does this frame only repeat that one? Compared in squares, so one small thing moving is enough to count as new.</summary>
        internal static bool Same(byte[] a, byte[] b, int w, int h)
        {
            const int Sq = 32, Step = 3;
            for (int y0 = 0; y0 < h; y0 += Sq)
                for (int x0 = 0; x0 < w; x0 += Sq)
                {
                    int sum = 0, n = 0;
                    for (int y = y0; y < y0 + Sq && y < h; y += Step)
                    {
                        int row = y * w;
                        for (int x = x0; x < x0 + Sq && x < w; x += Step) { int d = a[row + x] - b[row + x]; sum += d < 0 ? -d : d; n++; }
                    }
                    if (sum > n * 1.2) return false;
                }
            return true;
        }

        /// <summary>When each real frame was really there. In the clip they sit on its own grid (one, one, two apart for 180 in
        /// 240): a straight line through the ones around it gives the even pace back.</summary>
        internal static double Smooth(IList<Real> f, int i, int gap)
        {
            int a = i, b = i;
            while (a > 0 && i - a < 6 && f[a].At - f[a - 1].At <= gap) a--;
            while (b < f.Count - 1 && b - i < 6 && f[b + 1].At - f[b].At <= gap) b++;
            if (b - a < 3) return f[i].At;
            double sw = 0, sx = 0, sy = 0, sxx = 0, sxy = 0;
            for (int j = a; j <= b; j++)
            {
                double x = j - i, y = f[j].At - f[i].At, w = Math.Exp(-x * x / 18);
                sw += w; sx += w * x; sy += w * y; sxx += w * x * x; sxy += w * x * y;
            }
            double d = sw * sxx - sx * sx;
            return f[i].At + Math.Max(-1, Math.Min(1, d > 1e-9 ? (sy * sxx - sx * sxy) / d : 0));
        }

        static bool Fill(Stream s, byte[] b) { int at = 0; while (at < b.Length) { int n = s.Read(b, at, b.Length - at); if (n <= 0) return false; at += n; } return true; }

        /// <summary>Takes frames from <paramref name="next"/> (false at the end), gives as many blurred ones to <paramref name="give"/>.
        /// <paramref name="rest"/> is asked before every frame: it may wait (a game is on) or say stop (false).</summary>
        internal static int Run(int w, int h, double fps, double shutter, Func<byte[], bool> next, Action<byte[]> give, Func<bool> rest)
        {
            double s = Math.Max(0.02, shutter * fps);
            int gap = Math.Max(2, (int)Math.Round(fps / 60) + 1), size = w * h * 3 / 2, done = 0;
            using (var card = new BlurCard(w, h, (int)Math.Ceiling(s) + 5))
            {
                var real = new List<Real>();
                var free = new Stack<byte[]>();
                Func<byte[]> buf = () => free.Count > 0 ? free.Pop() : new byte[size];
                byte[] outBuf = new byte[size], last = null;
                int read = 0, slices = 0, total = -1;
                // reads on until frame i is known with the six after it (they set its time), or the clip ends
                Func<int, bool> know = i =>
                {
                    while (total < 0 && real.Count <= i + 7)
                    {
                        var d = buf();
                        if (!next(d)) { total = read; free.Push(d); break; }
                        int at = read++;
                        if (real.Count > 0 && at - real[real.Count - 1].At < gap && Same(last, d, w, h)) { free.Push(d); continue; }
                        real.Add(new Real { At = at, Data = d });
                        last = d;
                    }
                    return i < real.Count;
                };
                Action<int> load = i =>
                {
                    var r = real[i];
                    if (r.Slice >= 0) return;
                    r.When = Smooth(real, i, gap);
                    if (i > 0) r.When = Math.Max(r.When, real[i - 1].When + 0.2);
                    r.Slice = slices++ % card.Ring;
                    card.Upload(r.Data, r.Slice);
                    if (i > 0) { card.Track(real[i - 1].Slice, r.Slice); if (real[i - 1].Data != last) free.Push(real[i - 1].Data); real[i - 1].Data = null; }
                };
                if (!know(0)) return 0;
                load(0);
                int first = 0;
                var parts = new List<BlurCard.Part>();
                for (int n = 0; ; n++)
                {
                    if (total >= 0 && n >= total) break;
                    if (!rest()) return -1;
                    double a = n - s / 2, b = n + s / 2;
                    // every pair of real frames the open shutter sees something of
                    int k = first;
                    while (know(k + 1)) { load(k + 1); if (real[k + 1].When >= b) break; k++; }
                    if (total >= 0 && n >= total) break;
                    while (first + 1 < real.Count && real[first + 1].Slice >= 0 && real[first + 1].When <= a) { real[first].Data = null; first++; }
                    parts.Clear();
                    for (int i = first; i + 1 < real.Count && real[i + 1].Slice >= 0 && real[i].When < b; i++)
                    {
                        double t0 = real[i].When, g = real[i + 1].When - t0, f0 = Math.Max(0, (a - t0) / g), f1 = Math.Min(1, (b - t0) / g);
                        if (f1 - f0 > 1e-6) parts.Add(new BlurCard.Part { A = real[i].Slice, B = real[i + 1].Slice, From = f0, To = f1, Weight = (f1 - f0) * g });
                    }
                    if (parts.Count == 0) { int sl = real[b <= real[first].When ? first : LastLoaded(real)].Slice; parts.Add(new BlurCard.Part { A = sl, B = sl, From = 0, To = 1, Weight = 1 }); }
                    if (card.Full) { card.Take(outBuf); give(outBuf); done++; }
                    card.Blur(parts);
                }
                while (card.Under > 0) { card.Take(outBuf); give(outBuf); done++; }
            }
            return done;
        }
        /// <summary>Is the graphics card's video encoder taken by the replay?</summary>
        internal static Func<bool> Busy = () => false;

        static int LastLoaded(List<Real> r) { int i = r.Count - 1; while (r[i].Slice < 0) i--; return i; }

        // ------------------------------------------------------------ a whole clip
        /// <summary>What a clip is made of, as far as the blur has to know.</summary>
        internal class Film
        {
            public int W, H;
            public string Rate = "";            // as ffmpeg writes it: 240/1
            public double Fps, Late;            // the picture starts this long after the sound
            public string Tags = "";            // its colours, for setparams
            public long Frames;
        }

        internal static Film Look(string clip)
        {
            string o;
            if (Paths.FFprobe == null || Engine.Run(Paths.FFprobe, "-v error -select_streams v:0 -show_entries stream=width,height,avg_frame_rate,r_frame_rate,start_time,nb_frames,color_range,color_space,color_transfer,color_primaries:format=start_time -of default=nw=0 \"" + clip + "\"", 15000, out o) != 0) return null;
            var f = new Film();
            var got = new Dictionary<string, string>();
            string part = "";
            foreach (string line in o.Replace("\r", "").Split('\n'))
            {
                if (line.StartsWith("[")) { part = line; continue; }
                int eq = line.IndexOf('=');
                if (eq > 0) { string k = part + line.Substring(0, eq); if (!got.ContainsKey(k)) got[k] = line.Substring(eq + 1).Trim(); }
            }
            Func<string, string> s = k => { string v; return got.TryGetValue("[STREAM]" + k, out v) && v != "N/A" && v != "unknown" ? v : ""; };
            int.TryParse(s("width"), out f.W); int.TryParse(s("height"), out f.H); long.TryParse(s("nb_frames"), out f.Frames);
            // the clip's own rate; a few clips only have a useful average
            foreach (string k in new[] { "r_frame_rate", "avg_frame_rate" })
            {
                var nd = s(k).Split('/');
                double n, d;
                if (nd.Length == 2 && double.TryParse(nd[0], NumberStyles.Float, CI, out n) && double.TryParse(nd[1], NumberStyles.Float, CI, out d) && n > 0 && d > 0 && n / d <= 1000 && n / d >= 5) { f.Rate = s(k); f.Fps = n / d; break; }
            }
            double vs, fs; string whole;
            if (double.TryParse(s("start_time"), NumberStyles.Float, CI, out vs) && got.TryGetValue("[FORMAT]start_time", out whole) && double.TryParse(whole, NumberStyles.Float, CI, out fs)) f.Late = Math.Max(0, Math.Min(5, vs - fs));
            var tags = new List<string>();
            if (s("color_range") != "") tags.Add("range=" + s("color_range"));
            if (s("color_space") != "") tags.Add("colorspace=" + s("color_space"));
            if (s("color_transfer") != "") tags.Add("color_trc=" + s("color_transfer"));
            if (s("color_primaries") != "") tags.Add("color_primaries=" + s("color_primaries"));
            f.Tags = string.Join(":", tags);
            return f;
        }

        /// <summary>The video encoder for a blurred clip. While your clips are being kept the graphics card's encoder is busy with
        /// them, and a second job on it could make them stutter: the processor does this one then, behind everything else.</summary>
        internal static string Codec(string edit, bool busy)
        {
            return busy && !edit.StartsWith("libx264") ? "libx264 -preset faster -crf 17 -threads " + Math.Max(2, Environment.ProcessorCount * 2 / 3) : edit;
        }

        static Process Tool(string args, bool feed, StringBuilder said)
        {
            var p = new Process { StartInfo = new ProcessStartInfo(Paths.FFmpeg, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardInput = true, RedirectStandardOutput = !feed } };
            if (Directory.Exists(ColorSets.Folder)) p.StartInfo.WorkingDirectory = ColorSets.Folder;   // the colour sets are named without their folder
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (said) if (said.Length < 4000) said.AppendLine(e.Data); };
            p.Start();
            try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
            p.BeginErrorReadLine();
            return p;
        }
        static void End(Process p) { if (p == null) return; try { if (!p.HasExited) { p.Kill(); p.WaitForExit(5000); } } catch { } p.Dispose(); }

        internal enum Result { Done, Stopped, NoCard, Failed }
        internal static bool TestNoCard;    // a self-test makes the graphics card fail

        /// <summary>Makes <paramref name="dst"/> out of <paramref name="src"/> (or its part a to b) with the blur, and the filter after
        /// it if there is one. The frame rate, the length, every sound track and the colours stay as they are.</summary>
        internal static Result Make(string src, string dst, string format, Film f, int percent, string filter, string hw, double a, double b, string vcodec, int audioKbps, Func<bool> rest, out string error)
        {
            error = "";
            if (f == null || f.W < 64 || f.H < 64 || f.W % 2 != 0 || f.H % 2 != 0 || f.Fps <= 0) { error = "its size or frame rate isn't one the graphics card can do"; return Result.NoCard; }
            bool part = b > a;
            string seek = part ? string.Format(CI, "-ss {0:0.000} ", a) : "", len = part ? string.Format(CI, "-t {0:0.000} ", b - a) : "";
            var saidIn = new StringBuilder(); var saidOut = new StringBuilder();
            Process dec = null, enc = null;
            int size = f.W * f.H * 3 / 2, done = 0;
            try
            {
                if (TestNoCard) throw new InvalidOperationException("no graphics card (test)");
                dec = Tool("-hide_banner -loglevel error -nostdin " + hw + seek + "-i \"" + src + "\" " + len + "-map 0:v:0 -an -sn -dn -vf fps=" + f.Rate + " -fps_mode passthrough -pix_fmt nv12 -f rawvideo pipe:1", false, saidIn);
                var from = dec.StandardOutput.BaseStream;
                Stream to = null;
                var vf = new List<string>();
                if (f.Tags != "") vf.Add("setparams=" + f.Tags);
                vf.Add(filter ?? "format=yuv420p");
                Action open = () =>
                {
                    enc = Tool("-hide_banner -loglevel error -y -f rawvideo -pix_fmt nv12 -video_size " + f.W + "x" + f.H + " -framerate " + f.Rate + " " + (part || f.Late < 0.0005 ? "" : string.Format(CI, "-itsoffset {0:0.000000} ", f.Late)) + "-i pipe:0 "
                        + seek + len + "-i \"" + src + "\" -map 0:v:0 -map 1:a? -map_metadata 1 -map_chapters 1 -vf \"" + string.Join(",", vf) + "\" -c:v " + vcodec + " -pix_fmt yuv420p "
                        + (part ? "-c:a aac -b:a " + audioKbps + "k " : "-c:a copy ") + (format == "matroska" ? "" : "-movflags +faststart ") + "-f " + format + " \"" + dst + "\"", true, saidOut);
                    to = enc.StandardInput.BaseStream;
                };
                done = Run(f.W, f.H, f.Fps, Shutter(percent), d => Fill(from, d), d => { if (to == null) open(); to.Write(d, 0, size); }, rest);
                if (done < 0) return Result.Stopped;
                bool whole = dec.WaitForExit(20000) && dec.ExitCode == 0;
                if (done == 0 || !whole) { lock (saidIn) error = saidIn.Length > 0 ? saidIn.ToString().Trim().Split('\n')[0] : "it couldn't be read to the end"; return Result.Failed; }
                to.Flush(); to.Close();
                if (!enc.WaitForExit(120000) || enc.ExitCode != 0) { lock (saidOut) error = saidOut.Length > 0 ? saidOut.ToString().Trim().Split('\n')[0] : "it couldn't be written"; return Result.Failed; }
                // all of it, or none of it
                if (!part && f.Frames > 0 && done < f.Frames * 0.98 - 3) { error = "only " + done + " of " + f.Frames + " pictures came out of it"; return Result.Failed; }
                return Result.Done;
            }
            catch (IOException ex) { lock (saidOut) error = saidOut.Length > 0 ? saidOut.ToString().Trim().Split('\n')[0] : ex.Message; return Result.Failed; }
            catch (Exception ex) { error = ex.Message; return Result.NoCard; }
            finally { End(dec); End(enc); }
        }
    }

    /// <summary>"Motion blur" on the Clipping page: every clip you save gets it in the background, one at a time, and is swapped in
    /// under its own name. It waits while you're in a game or recording, and what's left is kept for the next start.</summary>
    public class BlurQueue
    {
        class Item { public string Path; public int Percent; public DateTime After; public int Tries; }

        readonly Core core;
        readonly List<Item> items = new List<Item>();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Func<bool> held;
        string now;                 // the clip it's on
        volatile bool let;          // let go of that clip
        DateTime gameUtc = DateTime.MinValue, heldSince = DateTime.MinValue;
        int done; string lastDone;
        public static string FileName = "blur.txt";
        public static int SwapTries = 300, SwapWaitMs = 2000, LetGoMs = 20000;

        /// <summary>For whoever moves or replaces a clip's file.</summary>
        internal static Action<string> LetGo = p => { };

        static string ListFile { get { return Path.IsPathRooted(FileName) ? FileName : Path.Combine(Paths.Roaming, FileName); } }
        public int Left { get { lock (items) return items.Count; } }
        public bool Working { get { lock (items) return now != null; } }

        public BlurQueue(Core core) : this(core, null) { }
        internal BlurQueue(Core core, Func<bool> held)
        {
            this.core = core;
            this.held = held ?? InGame;
            try
            {
                if (File.Exists(ListFile))
                    foreach (string l in File.ReadAllLines(ListFile, Encoding.UTF8))
                    {
                        int bar = l.IndexOf('|'), p;
                        if (bar > 0 && int.TryParse(l.Substring(0, bar), out p) && p > 0 && File.Exists(l.Substring(bar + 1))) items.Add(new Item { Path = l.Substring(bar + 1), Percent = p });
                    }
            }
            catch (Exception ex) { Log.Write("Motion blur list: " + ex.Message); }
            LetGo = Free;
            new Thread(Work) { IsBackground = true, Name = "Motion blur", Priority = ThreadPriority.BelowNormal }.Start();
        }

        void Keep()
        {
            try
            {
                if (items.Count == 0) { File.Delete(ListFile); return; }
                Directory.CreateDirectory(Path.GetDirectoryName(ListFile));
                File.WriteAllLines(ListFile, items.Select(i => i.Percent + "|" + i.Path).ToArray(), Encoding.UTF8);
            }
            catch (Exception ex) { Log.Write("Motion blur list: " + ex.Message); }
        }

        /// <summary>A clip that just saved. False when motion blur is off.</summary>
        public bool Add(string path)
        {
            int p = core.S.ClipBlur;
            if (p <= 0 || string.IsNullOrEmpty(path)) return false;
            lock (items) { if (items.Any(i => Is(i, path))) return true; items.Add(new Item { Path = path, Percent = p }); Keep(); }
            wake.Set();
            return true;
        }

        static bool Is(Item i, string path) { return string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase); }

        /// <summary>You're renaming, editing or deleting this clip: let go of it now, and look again in a bit.</summary>
        public void Free(string path)
        {
            lock (items)
            {
                foreach (var i in items.Where(i => Is(i, path))) i.After = DateTime.UtcNow.AddSeconds(8);
                if (now == null || !string.Equals(now, path, StringComparison.OrdinalIgnoreCase)) return;
                let = true;
            }
            for (int i = 0; i < 60; i++) { lock (items) if (now == null || !string.Equals(now, path, StringComparison.OrdinalIgnoreCase)) return; Thread.Sleep(50); }
        }
        public void Moved(string from, string to) { lock (items) { bool any = false; foreach (var i in items.Where(i => Is(i, from))) { i.Path = to; any = true; } if (any) Keep(); } }
        public void Drop(string path) { lock (items) if (items.RemoveAll(i => Is(i, path)) > 0) Keep(); }

        /// <summary>In a game (and a few seconds after looking away from it), or recording.</summary>
        bool InGame()
        {
            try
            {
                if (core.Engine != null && core.Engine.Recording) return true;
                int game = core.Games != null ? core.Games.RunningGamePid : 0;
                uint pid = 0;
                if (game != 0) Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out pid);
                if (game != 0 && pid == game) gameUtc = DateTime.UtcNow;
                return (DateTime.UtcNow - gameUtc).TotalSeconds < 3;
            }
            catch { return false; }
        }
        public bool Waiting { get { return Left > 0 && held(); } }

        int asked; bool last;
        /// <summary>Before every frame: wait while you're playing; after a while let go of the file altogether.</summary>
        bool Rest()
        {
            if (let) return false;
            int t = Environment.TickCount;
            if (t - asked < 100 && asked != 0) return true;
            asked = t;
            var from = DateTime.UtcNow;
            while (held()) { if (let || (DateTime.UtcNow - from).TotalMilliseconds > LetGoMs) return false; Thread.Sleep(200); }
            return true;
        }

        void Work()
        {
            while (true)
            {
                Item it;
                lock (items) it = items.FirstOrDefault(i => i.After <= DateTime.UtcNow);
                if (it == null) { bool any; lock (items) any = items.Count > 0; wake.WaitOne(any ? 1000 : Timeout.Infinite); continue; }
                if (held()) { Thread.Sleep(1000); continue; }
                string path;
                lock (items) { path = now = it.Path; let = false; }
                bool over = true;
                try { over = One(path, it); }
                catch (Exception ex) { Log.Write("Motion blur: " + ex); }
                bool empty;
                lock (items)
                {
                    now = null;
                    if (over) { items.Remove(it); Keep(); }
                    empty = items.Count == 0;
                }
                if (empty && done > 0) Tell();
            }
        }

        void Tell()
        {
            int n = done; string clip = lastDone;
            done = 0;
            if (!core.S.Toasts || Application.Current == null) return;
            Application.Current.Dispatcher.BeginInvoke(new Action(() => Toast.Show(core, "Motion blur added", n == 1 ? Path.GetFileNameWithoutExtension(clip) : n + " clips", clip, clip, false, "\uE790")));
        }

        /// <summary>One clip. False: not over yet, try again later.</summary>
        bool One(string path, Item it)
        {
            string tmp = path + ".blur", err;     // not a clip's name, so Clips never lists it
            foreach (string f in new[] { tmp, tmp + ".part" }) try { File.Delete(f); } catch { }
            if (!File.Exists(path)) return true;
            DateTime saved = File.GetLastWriteTimeUtc(path);
            long size = new FileInfo(path).Length;
            var sw = Stopwatch.StartNew();
            bool ok = ColorSets.Render(path, tmp, Path.GetExtension(path).ToLowerInvariant(), null, 1, it.Percent, 0, 0, Engine.EditCodec(core.Engine.EditPipelineId), core.S.AudioBitrate, int.MaxValue - 1, true, Rest, out err);
            if (!ok)
            {
                foreach (string f in new[] { tmp, tmp + ".part" }) try { File.Delete(f); } catch { }
                if (err == ColorSets.Stopped) return false;
                if (!File.Exists(path)) return true;
                it.After = DateTime.UtcNow.AddSeconds(30);
                if (++it.Tries < 3) return false;
                Log.Write("Motion blur: gave up on " + path + ": " + err);
                Application.Current.Dispatcher.BeginInvoke(new Action(() => Toast.Show(core, "Couldn't add the motion blur", err + ". The clip is saved as it was.", null, null, true)));
                return true;
            }
            double took = sw.Elapsed.TotalSeconds;
            // it may be open in the player: wait for it, for as long as it takes
            for (int i = 0; ; i++)
            {
                string why;
                try
                {
                    if (!File.Exists(path) || let || File.GetLastWriteTimeUtc(path) != saved || new FileInfo(path).Length != size) why = "it changed meanwhile";   // edited, renamed or gone: start over
                    else
                    {
                        File.Replace(tmp, path, null);
                        try { File.SetLastWriteTimeUtc(path, saved); } catch { }   // it keeps its place in Clips
                        Log.Write("Motion blur at " + it.Percent + " % put on " + path + " in " + took.ToString("0.0", CultureInfo.InvariantCulture) + " s");
                        done++; lastDone = path;
                        return true;
                    }
                }
                catch (Exception ex) { why = ex.Message; if (i < SwapTries) { Thread.Sleep(SwapWaitMs); continue; } }
                Log.Write("Motion blur: " + path + ": " + why);
                try { File.Delete(tmp); } catch { }
                it.After = DateTime.UtcNow.AddSeconds(10);
                lock (items) return !File.Exists(it.Path);      // (renamed: the item knows its new name)
            }
        }
    }
}
