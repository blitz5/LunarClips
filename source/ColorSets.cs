using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace Sovereign
{
    /// <summary>A colour look read from a .cube file (a 3D LUT, as DaVinci Resolve, Premiere and others export them).</summary>
    class Lut
    {
        public int N;
        public float[] Data;   // N*N*N RGB triples in file order: red changes fastest, then green, then blue
        public readonly float[] Min = { 0, 0, 0 }, Max = { 1, 1, 1 };
        public string Title = "";

        public static Lut Load(string path, out string error)
        {
            error = null;
            try
            {
                var lut = new Lut();
                int filled = 0;
                var sep = new[] { ' ', '\t' };
                using (var r = new StreamReader(path, Encoding.UTF8, true, 1 << 16))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        line = line.Trim();
                        if (line.Length == 0 || line[0] == '#') continue;
                        char c0 = line[0];
                        if ((c0 >= '0' && c0 <= '9') || c0 == '-' || c0 == '.' || c0 == '+')
                        {
                            if (lut.Data == null) { error = "its colour values start before the LUT_3D_SIZE line"; return null; }
                            if (filled >= lut.Data.Length) { error = "it has more colour values than its LUT_3D_SIZE says"; return null; }
                            string[] p = line.Split(sep, StringSplitOptions.RemoveEmptyEntries);
                            if (p.Length < 3) { error = "a line of colour values is cut short"; return null; }
                            for (int k = 0; k < 3; k++)
                            {
                                float v;
                                if (!float.TryParse(p[k], NumberStyles.Float, CultureInfo.InvariantCulture, out v) || float.IsNaN(v) || float.IsInfinity(v)) { error = "it has a colour value that isn't a number"; return null; }
                                lut.Data[filled++] = v;
                            }
                            continue;
                        }
                        string[] w = line.Split(sep, 2, StringSplitOptions.RemoveEmptyEntries);
                        string key = w[0].ToUpperInvariant(), rest = w.Length > 1 ? w[1].Trim() : "";
                        if (key == "LUT_3D_SIZE")
                        {
                            int n;
                            if (lut.Data != null || !int.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) || n < 2 || n > 256) { error = "its LUT_3D_SIZE isn't a size between 2 and 256"; return null; }
                            lut.N = n;
                            lut.Data = new float[n * n * n * 3];
                        }
                        else if (key == "LUT_1D_SIZE") { error = "it's a 1D LUT, and colour sets need a 3D one (LUT_3D_SIZE)"; return null; }
                        else if (key == "TITLE") lut.Title = rest.Trim('"');
                        else if (key == "DOMAIN_MIN" || key == "DOMAIN_MAX")
                        {
                            string[] p = rest.Split(sep, StringSplitOptions.RemoveEmptyEntries);
                            float[] dst = key == "DOMAIN_MIN" ? lut.Min : lut.Max;
                            for (int k = 0; k < 3; k++)
                                if (p.Length < 3 || !float.TryParse(p[k], NumberStyles.Float, CultureInfo.InvariantCulture, out dst[k])) { error = "its " + key + " line isn't three numbers"; return null; }
                        }
                        // other keywords (LUT_3D_INPUT_RANGE and the like) don't change anything here
                    }
                }
                if (lut.Data == null) { error = "it has no LUT_3D_SIZE line, so it isn't a 3D .cube file"; return null; }
                if (filled != lut.Data.Length) { error = "it has " + filled / 3 + " colour values but its size needs " + lut.Data.Length / 3; return null; }
                for (int k = 0; k < 3; k++) if (!(lut.Max[k] > lut.Min[k])) { error = "its DOMAIN_MAX isn't above its DOMAIN_MIN"; return null; }
                return lut;
            }
            catch (Exception ex) { error = ex.Message; return null; }
        }

        /// <summary>Colours BGR24 pixels in place the way ffmpeg's lut3d does (tetrahedral), blended in at
        /// <paramref name="strength"/> (0..1) over the original as ffmpeg's blend filter does.</summary>
        public void Apply(byte[] px, int pixels, double strength)
        {
            int n1 = N - 1;
            var lo = new int[3][];
            var fr = new float[3][];
            for (int c = 0; c < 3; c++)
            {
                lo[c] = new int[256]; fr[c] = new float[256];
                for (int v = 0; v < 256; v++)
                {
                    double x = (v / 255.0 - Min[c]) / (Max[c] - Min[c]) * n1;
                    if (x < 0) x = 0; if (x > n1) x = n1;
                    int i = Math.Min((int)x, n1 - 1);
                    lo[c][v] = i; fr[c][v] = (float)(x - i);
                }
            }
            float s = (float)Math.Max(0, Math.Min(1, strength));
            int dr = 3, dg = N * 3, db = N * N * 3;
            float[] d = Data;
            var o = new float[3];
            for (int p = 0, at = 0; p < pixels; p++, at += 3)
            {
                int B = px[at], G = px[at + 1], R = px[at + 2];
                float fx = fr[0][R], fy = fr[1][G], fz = fr[2][B];
                int b0 = lo[2][B] * db + lo[1][G] * dg + lo[0][R] * dr;
                int b111 = b0 + dr + dg + db;
                // the cube cell is split into six tetrahedra; the order of the three fractions picks one
                int i1, i2; float w0, w1, w2, w3;
                if (fx > fy)
                {
                    if (fy > fz) { i1 = b0 + dr; i2 = b0 + dr + dg; w0 = 1 - fx; w1 = fx - fy; w2 = fy - fz; w3 = fz; }
                    else if (fx > fz) { i1 = b0 + dr; i2 = b0 + dr + db; w0 = 1 - fx; w1 = fx - fz; w2 = fz - fy; w3 = fy; }
                    else { i1 = b0 + db; i2 = b0 + dr + db; w0 = 1 - fz; w1 = fz - fx; w2 = fx - fy; w3 = fy; }
                }
                else
                {
                    if (fz > fy) { i1 = b0 + db; i2 = b0 + dg + db; w0 = 1 - fz; w1 = fz - fy; w2 = fy - fx; w3 = fx; }
                    else if (fz > fx) { i1 = b0 + dg; i2 = b0 + dg + db; w0 = 1 - fy; w1 = fy - fz; w2 = fz - fx; w3 = fx; }
                    else { i1 = b0 + dg; i2 = b0 + dr + dg; w0 = 1 - fy; w1 = fy - fx; w2 = fx - fz; w3 = fz; }
                }
                for (int c = 0; c < 3; c++) o[c] = w0 * d[b0 + c] + w1 * d[i1 + c] + w2 * d[i2 + c] + w3 * d[b111 + c];
                px[at + 2] = Mix(R, o[0], s);
                px[at + 1] = Mix(G, o[1], s);
                px[at] = Mix(B, o[2], s);
            }
        }

        /// <summary>The look as a table for the live previews: 128 steps a channel, BGR32 in and out, so colouring a
        /// pixel is one look-up (see LiveLook.Apply). Each step is worked out exactly as Apply does it.</summary>
        public int[] Table(double strength)
        {
            const int n = 128;
            var px = new byte[n * n * n * 3];
            for (int i = 0, at = 0; i < n * n * n; i++, at += 3)
            {
                px[at] = (byte)((i & 127) * 2 + 1);              // blue
                px[at + 1] = (byte)(((i >> 7) & 127) * 2 + 1);   // green
                px[at + 2] = (byte)((i >> 14) * 2 + 1);          // red
            }
            Apply(px, n * n * n, strength);
            var t = new int[n * n * n];
            for (int i = 0, at = 0; i < t.Length; i++, at += 3) t[i] = px[at] | px[at + 1] << 8 | px[at + 2] << 16;
            return t;
        }

        static byte Mix(int orig, float lut, float s)
        {
            float v = lut * 255f;
            if (v < 0) v = 0; else if (v > 255) v = 255;
            v = (int)v;                       // lut3d truncates to whole levels
            v = v * s + orig * (1 - s);       // blend: the look on top at this opacity (it truncates too)
            return (byte)(v < 0 ? 0 : v > 255 ? 255 : (int)(v + 0.0001f));
        }

        /// <summary>This look mixed with the original colours at <paramref name="strength"/>, written as a .cube file.
        /// The look is worked out between its points in straight lines, so this is the same as laying the look over the
        /// picture at that strength, in one pass instead of two.</summary>
        public void WriteMixed(string path, double strength)
        {
            var ci = CultureInfo.InvariantCulture;
            double s = Math.Max(0, Math.Min(1, strength));
            var sb = new StringBuilder();
            sb.Append("TITLE \"").Append(Title.Replace("\"", "")).Append(" mixed\"\nLUT_3D_SIZE ").Append(N).Append('\n');
            if (Min[0] != 0 || Min[1] != 0 || Min[2] != 0 || Max[0] != 1 || Max[1] != 1 || Max[2] != 1)
                sb.AppendFormat(ci, "DOMAIN_MIN {0:R} {1:R} {2:R}\nDOMAIN_MAX {3:R} {4:R} {5:R}\n", Min[0], Min[1], Min[2], Max[0], Max[1], Max[2]);
            var at = new int[3];
            int k = 0;
            for (at[2] = 0; at[2] < N; at[2]++)
                for (at[1] = 0; at[1] < N; at[1]++)
                    for (at[0] = 0; at[0] < N; at[0]++, k += 3)
                    {
                        for (int c = 0; c < 3; c++)
                        {
                            double orig = Min[c] + (Max[c] - Min[c]) * at[c] / (N - 1);   // where this point is: the colour as it was
                            sb.Append((s * Data[k + c] + (1 - s) * orig).ToString("0.000000", ci)).Append(c < 2 ? ' ' : '\n');
                        }
                    }
            File.WriteAllText(path, sb.ToString());
        }

        /// <summary>Writes a .cube file of size n whose colours come from f (red, green, blue in 0..1).</summary>
        public static void Write(string path, int n, string title, Func<double, double, double, double[]> f)
        {
            var sb = new StringBuilder();
            sb.Append("TITLE \"").Append(title).Append("\"\nLUT_3D_SIZE ").Append(n).Append('\n');
            for (int b = 0; b < n; b++)
                for (int g = 0; g < n; g++)
                    for (int r = 0; r < n; r++)
                    {
                        double[] o = f(r / (double)(n - 1), g / (double)(n - 1), b / (double)(n - 1));
                        sb.AppendFormat(CultureInfo.InvariantCulture, "{0:0.000000} {1:0.000000} {2:0.000000}\n", o[0], o[1], o[2]);
                    }
            File.WriteAllText(path, sb.ToString());
        }
    }

    public class ColorSet
    {
        public string Name, Path;
    }

    /// <summary>The colour sets you've uploaded (copies of your .cube files), and putting one over a clip.</summary>
    static class ColorSets
    {
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        static string folder;
        static readonly object cacheGate = new object();
        static readonly Dictionary<string, Tuple<DateTime, Lut>> cache = new Dictionary<string, Tuple<DateTime, Lut>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Where the copies live (a self-test points this somewhere else).</summary>
        public static string Folder { get { return folder ?? System.IO.Path.Combine(Paths.Roaming, "colorsets"); } set { folder = value; } }

        public static List<ColorSet> List()
        {
            var list = new List<ColorSet>();
            try { if (Directory.Exists(Folder)) foreach (string f in Directory.GetFiles(Folder, "*.cube")) if (!System.IO.Path.GetFileName(f).StartsWith("~")) list.Add(new ColorSet { Name = NameOf(f), Path = f }); }
            catch (Exception ex) { Log.Write("Colour sets: " + ex.Message); }
            return list.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        static string NameOf(string file) { return System.IO.Path.GetFileNameWithoutExtension(file).Replace('_', ' '); }

        /// <summary>Keeps a copy of a .cube file. Null (and why) if it can't be used.</summary>
        public static ColorSet Add(string source, out string error)
        {
            error = null;
            string why;
            if (Lut.Load(source, out why) == null) { error = "That .cube file can't be used: " + why + "."; return null; }
            // a plain file name: ffmpeg is handed just the name, so no path ever needs escaping
            string safe = new string(System.IO.Path.GetFileNameWithoutExtension(source).Select(ch => ch < 128 && char.IsLetterOrDigit(ch) || ch == '-' ? ch : '_').ToArray()).Trim('_');
            if (safe.Length == 0) safe = "Colour_set";
            if (safe.Length > 40) safe = safe.Substring(0, 40);
            try
            {
                Directory.CreateDirectory(Folder);
                long size = new FileInfo(source).Length;
                string dst = System.IO.Path.Combine(Folder, safe + ".cube");
                for (int i = 2; File.Exists(dst); i++)
                {
                    if (new FileInfo(dst).Length == size && File.ReadAllBytes(dst).SequenceEqual(File.ReadAllBytes(source))) return new ColorSet { Name = NameOf(dst), Path = dst };   // already added
                    dst = System.IO.Path.Combine(Folder, safe + "_" + i + ".cube");
                }
                File.Copy(source, dst);
                string err;
                if (Engine.Run(Paths.FFmpeg, "-hide_banner -loglevel error -f lavfi -i color=c=gray:s=16x16:d=0.04 -vf \"format=gbrp," + LutFilter(dst) + "\" -frames:v 1 -f null -", 30000, out err, Folder) != 0)
                {
                    try { File.Delete(dst); } catch { }
                    error = "ffmpeg can't read that .cube file: " + (err ?? "").Trim().Split('\n')[0];
                    return null;
                }
                Log.Write("Colour set added: " + NameOf(dst));
                return new ColorSet { Name = NameOf(dst), Path = dst };
            }
            catch (Exception ex) { error = "Couldn't add it: " + ex.Message; return null; }
        }

        /// <summary>One of your colour sets by its name (null if there's none by that name).</summary>
        public static ColorSet Find(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            return List().FirstOrDefault(x => x.Name == name);
        }

        public static void Remove(ColorSet set)
        {
            try { File.Delete(set.Path); Log.Write("Colour set removed: " + set.Name); } catch (Exception ex) { Log.Write("Colour set remove: " + ex.Message); }
            lock (cacheGate) cache.Remove(set.Path);
        }

        /// <summary>The look itself, read once and kept while the file stays the same.</summary>
        public static Lut Load(ColorSet set, out string error)
        {
            error = null;
            DateTime stamp;
            try { stamp = File.GetLastWriteTimeUtc(set.Path); } catch { error = "it's gone"; return null; }
            lock (cacheGate) { Tuple<DateTime, Lut> hit; if (cache.TryGetValue(set.Path, out hit) && hit.Item1 == stamp) return hit.Item2; }
            var lut = Lut.Load(set.Path, out error);
            if (lut != null) lock (cacheGate) { if (cache.Count > 6) cache.Clear(); cache[set.Path] = Tuple.Create(stamp, lut); }
            return lut;
        }

        static string LutFilter(string path) { return "lut3d=file=" + System.IO.Path.GetFileName(path); }

        /// <summary>The video filter: the look at full strength, or blended over the original.</summary>
        public static string Filter(ColorSet set, double strength)
        {
            if (strength >= 0.995) return "format=gbrp," + LutFilter(set.Path) + ",format=yuv420p";
            return string.Format(CI, "format=gbrp,split[a][b];[b]{0}[l];[l][a]blend=all_mode=normal:all_opacity={1:0.###},format=yuv420p", LutFilter(set.Path), Math.Max(0, strength));
        }

        /// <summary>How many frames are mixed into one when the graphics card can't do the blur: as many as the shutter is open for.</summary>
        public static int BlurFrames(double fps, int blur) { return Math.Max(2, Math.Min(16, (int)Math.Round(Blur.Shutter(blur) * fps))); }

        /// <summary>The video filter for a save without the graphics card's blur: neighbouring frames mixed, then the colour look, if any.</summary>
        public static string Effects(ColorSet set, double strength, int blur, double fps)
        {
            var parts = new List<string>();
            if (blur > 0) parts.Add("tmix=frames=" + BlurFrames(fps, blur));
            parts.Add(set != null ? Filter(set, strength) : "format=yuv420p");
            return string.Join(",", parts);
        }

        /// <summary>A clip's frame rate (0 if ffprobe can't tell).</summary>
        public static double VideoFps(string clip)
        {
            string o;
            if (Paths.FFprobe == null || Engine.Run(Paths.FFprobe, "-v error -select_streams v:0 -show_entries stream=avg_frame_rate,r_frame_rate -of csv=p=0 \"" + clip + "\"", 15000, out o) != 0) return 0;
            foreach (string f in o.Trim().Split('\n')[0].Split(','))
            {
                var nd = f.Trim().Split('/');
                double n, d = 1;
                if (double.TryParse(nd[0], NumberStyles.Float, CI, out n) && (nd.Length < 2 || double.TryParse(nd[1], NumberStyles.Float, CI, out d)) && n > 0 && d > 0) return n / d;
            }
            return 0;
        }

        /// <summary>Saves the clip (or the part from a to b seconds, when b &gt; a) with motion blur and/or the look, as dst.</summary>
        public static bool Render(string src, string dst, ColorSet set, double strength, int blur, double a, double b, string vcodec, int audioKbps, out string error)
        {
            return Render(src, dst, System.IO.Path.GetExtension(dst), set, strength, blur, a, b, vcodec, audioKbps, 20 * 60 * 1000, false, out error);
        }

        /// <summary>The same, made as a <paramref name="kind"/> file (.mp4, .mkv or .mov) whatever dst is called, stopped
        /// after <paramref name="timeoutMs"/>, and below normal priority when <paramref name="low"/>.</summary>
        public static bool Render(string src, string dst, string kind, ColorSet set, double strength, int blur, double a, double b, string vcodec, int audioKbps, int timeoutMs, bool low, out string error)
        {
            return Render(src, dst, kind, set, strength, blur, a, b, vcodec, audioKbps, timeoutMs, low, null, out error);
        }

        internal const string Stopped = "stopped";

        /// <summary>The same; with motion blur <paramref name="rest"/> is asked before every frame, and may wait or say stop (false; the error is Stopped then).</summary>
        internal static bool Render(string src, string dst, string kind, ColorSet set, double strength, int blur, double a, double b, string vcodec, int audioKbps, int timeoutMs, bool low, Func<bool> rest, out string error)
        {
            error = "";
            string ff = Paths.FFmpeg;
            if (ff == null) { error = "ffmpeg.exe is missing"; return false; }
            if (set == null && blur <= 0) { error = "Pick a colour set or some motion blur first"; return false; }
            if (set != null && !File.Exists(set.Path)) { error = "The colour set " + set.Name + " is gone"; return false; }
            var film = blur > 0 ? Blur.Look(src) : null;
            // under full strength, the look is mixed into a copy of the colour set first (a second pass costs a fifth more time)
            string mixed = null;
            if (set != null && strength < 0.995)
            {
                string why;
                var lut = Load(set, out why);
                if (lut != null)
                    try
                    {
                        mixed = System.IO.Path.Combine(Folder, "~mix-" + Guid.NewGuid().ToString("N").Substring(0, 12) + ".cube");
                        lut.WriteMixed(mixed, strength);
                        set = new ColorSet { Name = set.Name, Path = mixed };
                        strength = 1;
                    }
                    catch (Exception ex) { Log.Write("Colour set mix: " + ex.Message); try { File.Delete(mixed); } catch { } mixed = null; }
            }
            try { return RenderWith(src, dst, kind, set, strength, blur, film, rest, a, b, vcodec, audioKbps, timeoutMs, low, out error); }
            finally { if (mixed != null) try { File.Delete(mixed); } catch { } }
        }

        static bool RenderWith(string src, string dst, string kind, ColorSet set, double strength, int blur, Blur.Film film, Func<bool> rest, double a, double b, string vcodec, int audioKbps, int timeoutMs, bool low, out string error)
        {
            error = "";
            string ff = Paths.FFmpeg;
            string ext = kind ?? "";
            string fmt = ext.Equals(".mkv", StringComparison.OrdinalIgnoreCase) ? "matroska" : ext.Equals(".mov", StringComparison.OrdinalIgnoreCase) ? "mov" : "mp4";
            bool part = b > a;
            // the graphics card that encodes also decodes (on 120 fps clips that's most of the time saved); if it won't, the processor does
            string hw = TestHw ?? HwDecode(vcodec);
            double fps = film != null && film.Fps > 0 ? film.Fps : 60;
            if (blur > 0)
            {
                // the graphics card works out the blur; it reads and writes the clip through ffmpeg
                vcodec = Blur.Codec(vcodec, Blur.Busy());
                var sw = Stopwatch.StartNew();
                foreach (string h in hw.Length > 0 ? new[] { hw, "" } : new[] { "" })
                {
                    var r = Blur.Make(src, dst + ".part", fmt, film, blur, set != null ? Filter(set, strength) : null, h, a, b, vcodec, audioKbps, rest ?? (() => true), out error);
                    if (r == Blur.Result.Done)
                    {
                        File.Move(dst + ".part", dst);
                        Log.Write("Saved " + src + " with " + (set != null ? set.Name + " and " : "") + "motion blur at " + blur + "% (" + film.Rate + " a second, " + sw.Elapsed.TotalSeconds.ToString("0.0", CI) + " s, " + vcodec.Split(' ')[0] + ") -> " + dst);
                        return true;
                    }
                    try { File.Delete(dst + ".part"); } catch { }
                    if (r == Blur.Result.Stopped) { error = Stopped; return false; }
                    Log.Write("Motion blur (" + (h.Length > 0 ? h.Trim() : "read by the processor") + "): " + r + ": " + error);
                    if (r == Blur.Result.NoCard) break;
                }
                error = "";   // without it, neighbouring frames are mixed instead
            }
            var args = new StringBuilder("-hide_banner -loglevel error -y ");
            int hwAt = args.Length;
            args.Append(hw);
            if (part) args.AppendFormat(CI, "-ss {0:0.000} ", a);
            args.Append("-i \"").Append(src).Append("\" ");
            if (part) args.AppendFormat(CI, "-t {0:0.000} ", b - a);
            args.Append("-map 0:v:0 -map 0:a? -vf \"").Append(Effects(set, strength, blur, fps)).Append(film != null && film.Tags != "" ? ",setparams=" + film.Tags : "").Append("\" -c:v ").Append(vcodec).Append(" -pix_fmt yuv420p ");
            // the whole clip keeps its sound exactly; a part is cut on the frame, so its sound is re-encoded
            args.Append(part ? "-c:a aac -b:a " + audioKbps + "k " : "-c:a copy ");
            args.Append("-map_metadata 0 ").Append(fmt == "matroska" ? "" : "-movflags +faststart ").Append("-f ").Append(fmt).Append(" \"").Append(dst).Append(".part\"");
            string err;
            int code = Engine.Run(ff, args.ToString(), timeoutMs, out err, Folder, low, rest);
            if ((code != 0 || !File.Exists(dst + ".part")) && hw.Length > 0 && code != -1 && code != -2)
            {
                Log.Write("Colour set render: decoding on the graphics card failed (" + code + "), trying again on the processor: " + (err ?? "").Trim().Split('\n')[0]);
                try { File.Delete(dst + ".part"); } catch { }
                args.Remove(hwAt, hw.Length);
                code = Engine.Run(ff, args.ToString(), timeoutMs, out err, Folder, low, rest);
            }
            if (code == -2) { try { File.Delete(dst + ".part"); } catch { } error = Stopped; return false; }
            if (code != 0 || !File.Exists(dst + ".part"))
            {
                try { File.Delete(dst + ".part"); } catch { }
                Log.Write("Colour set render failed (" + code + "): " + err);
                error = string.IsNullOrWhiteSpace(err) ? "ffmpeg failed" : err.Trim().Split('\n')[0];
                return false;
            }
            File.Move(dst + ".part", dst);
            Log.Write("Saved " + src + " with " + (set != null ? set.Name + (strength < 0.995 ? " at " + Math.Round(strength * 100) + "%" : "") : "") + (set != null && blur > 0 ? " and " : "")
                + (blur > 0 ? "motion blur at " + blur + "% (" + BlurFrames(fps, blur) + " frames mixed, " + Math.Round(fps) + " fps clip)" : "") + " -> " + dst);
            return true;
        }

        internal static string TestHw;   // a self-test makes the graphics card's decoding fail

        /// <summary>Decoding on the graphics card that the edit encoder uses: CUDA on NVIDIA, Direct3D 11 on AMD and Intel.</summary>
        public static string HwDecode(string vcodec)
        {
            string v = vcodec ?? "";
            return v.StartsWith("h264_nvenc") ? "-hwaccel cuda " : v.StartsWith("h264_amf") || v.StartsWith("h264_qsv") ? "-hwaccel d3d11va " : "";
        }

        /// <summary>The clip's picture size (0 x 0 if ffprobe can't tell).</summary>
        public static Size VideoSize(string clip)
        {
            string o;
            if (Paths.FFprobe == null || Engine.Run(Paths.FFprobe, "-v error -select_streams v:0 -show_entries stream=width,height -of csv=p=0 \"" + clip + "\"", 15000, out o) != 0) return new Size(0, 0);
            string[] p = o.Trim().Split('\n')[0].Split(',');
            int w, h;
            return p.Length >= 2 && int.TryParse(p[0].Trim(), out w) && int.TryParse(p[1].Trim(), out h) ? new Size(w, h) : new Size(0, 0);
        }

        /// <summary>One frame of a clip as BGR24 pixels, w x h (null if ffmpeg can't get it).</summary>
        public static byte[] Frame(string clip, double sec, int w, int h)
        {
            string ff = Paths.FFmpeg;
            if (ff == null) return null;
            try
            {
                var psi = new ProcessStartInfo(ff, string.Format(CI, "-hide_banner -loglevel error -ss {0:0.000} -i \"{1}\" -frames:v 1 -vf scale={2}:{3}:flags=bicubic -pix_fmt bgr24 -f rawvideo pipe:1", Math.Max(0, sec), clip, w, h))
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    p.ErrorDataReceived += (s, e) => { };
                    p.BeginErrorReadLine();
                    var ms = new MemoryStream();
                    p.StandardOutput.BaseStream.CopyTo(ms);
                    if (!p.WaitForExit(20000)) { try { p.Kill(); } catch { } return null; }
                    byte[] px = ms.ToArray();
                    return px.Length == w * h * 3 ? px : null;
                }
            }
            catch (Exception ex) { Log.Write("Colour preview frame: " + ex.Message); return null; }
        }

        /// <summary>Where a copy with effects goes: "name (set).mp4", "name (set blur).mp4" or "name (motion blur).mp4".</summary>
        public static string CopyName(string src, ColorSet set, int blur, bool noSpaces)
        {
            return CopyName(src, set != null ? set.Name + (blur > 0 ? " blur" : "") : "motion blur", noSpaces);
        }

        /// <summary>Where a coloured copy of a clip goes: "name (set).mp4", numbered if that's taken.</summary>
        public static string CopyName(string src, string setName, bool noSpaces)
        {
            string dir = System.IO.Path.GetDirectoryName(src), ext = System.IO.Path.GetExtension(src);
            string bad = new string(System.IO.Path.GetInvalidFileNameChars());
            string tag = new string(setName.Where(ch => bad.IndexOf(ch) < 0).ToArray()).Trim();
            if (tag.Length == 0) tag = "colour";
            string name = System.IO.Path.GetFileNameWithoutExtension(src) + (noSpaces ? "_" + tag.Replace(' ', '_') : " (" + tag + ")");
            string dst = System.IO.Path.Combine(dir, name + ext);
            for (int i = 2; File.Exists(dst); i++) dst = System.IO.Path.Combine(dir, name + (noSpaces ? "_" : " ") + i + ext);
            return dst;
        }
    }

    /// <summary>The colour set in Sources as a table the live previews colour their picture with (one look-up a pixel).</summary>
    static class LiveLook
    {
        static readonly object gate = new object();
        static ColorSet wantSet;
        static int wantStrength;
        static string want = "", built = "";
        static bool building;
        static volatile int[] table;

        /// <summary>Null while there's no look to show: none added, hidden, at 0 %, unreadable, or still being made.</summary>
        public static int[] Table { get { return table; } }

        public static bool Busy { get { lock (gate) return building; } }

        /// <summary>Follows the settings: makes the table in the background when the look changes, drops it when it's off.</summary>
        public static void Update(AppSettings S)
        {
            double strength;
            var set = LookQueue.Active(S, out strength);
            lock (gate)
            {
                wantSet = set;
                wantStrength = S.LookStrength;
                want = set == null ? "" : set.Path + "|" + S.LookStrength;
                if (want.Length == 0) { table = null; built = ""; return; }
                if (want == built || building) return;
                building = true;
            }
            ThreadPool.QueueUserWorkItem(_ => Build());
        }

        static void Build()
        {
            while (true)
            {
                ColorSet set; int strength; string sig;
                lock (gate)
                {
                    if (want == built || want.Length == 0) { building = false; return; }
                    set = wantSet; strength = wantStrength; sig = want;
                }
                int[] t = null;
                try
                {
                    string err;
                    var lut = ColorSets.Load(set, out err);
                    if (lut != null) t = lut.Table(strength / 100.0);
                    else Log.Write("Colour set on the preview: " + err);
                }
                catch (Exception ex) { Log.Write("Colour set on the preview: " + ex.Message); }
                // one that can't be read shows nothing, and isn't tried again until it changes
                lock (gate) { if (sig == want) { table = t; built = sig; } }
            }
        }

        /// <summary>Colours BGR32 pixels in place with a table from Lut.Table.</summary>
        public static void Apply(int[] px, int count, int[] t)
        {
            for (int i = 0; i < count; i++)
            {
                int p = px[i];
                px[i] = t[((p >> 3) & 0x1FC000) | ((p >> 2) & 0x3F80) | ((p >> 1) & 0x7F)];
            }
        }
    }

    /// <summary>The colour set in Sources on what you save: each clip, recording and screenshot is coloured in the
    /// background, one at a time and below normal priority, then swapped in under its own name.</summary>
    public class LookQueue
    {
        readonly Core core;
        readonly BlockingCollection<Action> jobs = new BlockingCollection<Action>();
        int waiting;
        public string Last = "";   // how the last one went, for the colour set's properties
        public int Waiting { get { return waiting; } }
        public static int SwapTries = 30, SwapWaitMs = 2000;   // how long a file that's open somewhere is waited for (a minute)
        static readonly string[] Pictures = { ".png", ".jpg", ".jpeg", ".bmp" };
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        public LookQueue(Core core)
        {
            this.core = core;
            var t = new Thread(() =>
            {
                foreach (var job in jobs.GetConsumingEnumerable())
                    try { job(); } catch (Exception ex) { Log.Write("Colour set after a save: " + ex); }
            }) { IsBackground = true, Name = "Colour set after a save", Priority = ThreadPriority.BelowNormal };
            t.SetApartmentState(ApartmentState.STA);   // screenshots are read and written on it
            t.Start();
        }

        /// <summary>The colour set to put on what saves now: null when none is added, it's hidden, at 0 % or gone.</summary>
        public static ColorSet Active(AppSettings S, out double strength)
        {
            strength = Math.Max(0, Math.Min(100, S.LookStrength)) / 100.0;
            if (!S.LookOn || strength <= 0) return null;
            return ColorSets.Find(S.LookSet);
        }

        /// <summary>Queues what just saved, if a colour set is showing (false if not). <paramref name="done"/> runs on the
        /// UI thread afterwards with where the first file ended up: its own path, a copy beside it, or null if it failed.</summary>
        public bool Add(SaveResult r, Action<string> done)
        {
            double strength;
            var set = Active(core.S, out strength);
            if (set == null || r == null || !r.Ok || string.IsNullOrEmpty(r.Path)) return false;
            var files = r.Files != null && r.Files.Count > 0 ? new List<string>(r.Files) : new List<string> { r.Path };
            string vcodec = Engine.EditCodec(core.Engine.EditPipelineId);
            bool noSpaces = core.S.NoSpaces, toasts = core.S.Toasts;
            double each = r.Seconds / files.Count;
            string what = r.Kind == "Screenshot" ? "screenshot" : r.Kind == "Recording" ? "recording" : "clip";
            var ui = Application.Current.Dispatcher;
            Interlocked.Add(ref waiting, files.Count);
            jobs.Add(() =>
            {
                string first = null, failed = null, copied = null;
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < files.Count; i++)
                {
                    string savedAs, err;
                    bool ok = Recolour(files[i], set, strength, vcodec, noSpaces, each, out savedAs, out err);
                    Interlocked.Decrement(ref waiting);
                    if (i == 0) first = ok ? savedAs : null;
                    if (!ok && failed == null) failed = err;
                    if (ok && savedAs != files[i] && copied == null) copied = savedAs;
                }
                Last = failed != null ? "Last " + what + ": the colour set couldn't go on (" + failed + ")."
                    : copied != null ? "Last " + what + ": it was open, so the coloured one is next to it."
                    : "Last " + what + ": coloured in " + sw.Elapsed.TotalSeconds.ToString("0.#", CI) + " s.";
                ui.BeginInvoke(new Action(() =>
                {
                    if (failed != null) Toast.Show(core, "Couldn't add the colour set", failed + ". The " + what + " is saved as it was.", null, null, true);
                    else if (copied != null && toasts) Toast.Show(core, "Saved a coloured copy", "The " + what + " was open, so " + System.IO.Path.GetFileName(copied) + " is next to it.", copied, copied, false, "\uE790");
                    done(first);
                }));
            });
            return true;
        }

        /// <summary>Puts the look on one saved file and swaps it in under the same name, keeping the time it was saved.
        /// If the file stays open somewhere (the player, an upload) for a minute, the coloured one goes beside it instead:
        /// savedAs says where it ended up.</summary>
        public static bool Recolour(string path, ColorSet set, double strength, string vcodec, bool noSpaces, double seconds, out string savedAs, out string error)
        {
            savedAs = null;
            error = "";
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            string tmp = path + ".look";   // not a clip's name, so Clips never lists it
            try
            {
                if (!File.Exists(path)) { error = "the file is gone"; return false; }
                DateTime saved = File.GetLastWriteTimeUtc(path);
                try { File.Delete(tmp); } catch { }
                if (Array.IndexOf(Pictures, ext) >= 0)
                {
                    if (!RecolourPicture(path, tmp, set, strength, out error)) return false;
                }
                else
                {
                    int limit = (int)Math.Min(int.MaxValue - 1, 10 * 60 * 1000 + Math.Max(0, seconds) * 5000);
                    if (!ColorSets.Render(path, tmp, ext, set, strength, 0, 0, 0, vcodec, 160, limit, true, out error)) return false;
                }
                for (int i = 0; ; i++)
                {
                    try
                    {
                        File.Replace(tmp, path, null);
                        try { File.SetLastWriteTimeUtc(path, saved); } catch { }   // it keeps its place in Clips
                        savedAs = path;
                        Log.Write("Colour set " + set.Name + " (" + Math.Round(strength * 100) + " %) put on " + path);
                        return true;
                    }
                    catch (Exception ex)
                    {
                        if (i < SwapTries) { Thread.Sleep(SwapWaitMs); continue; }
                        Log.Write("Colour set: couldn't swap in " + path + ": " + ex.Message);
                    }
                    break;
                }
                string dst = ColorSets.CopyName(path, set.Name, noSpaces);
                File.Move(tmp, dst);
                savedAs = dst;
                Log.Write("Colour set " + set.Name + ": " + path + " was open, so the coloured one is " + dst);
                return true;
            }
            catch (Exception ex)
            {
                try { File.Delete(tmp); } catch { }
                error = ex.Message;
                return false;
            }
        }

        static bool RecolourPicture(string path, string tmp, ColorSet set, double strength, out string error)
        {
            var lut = ColorSets.Load(set, out error);
            if (lut == null) return false;
            BitmapSource src;
            using (var fs = File.OpenRead(path)) src = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
            var bgr = new FormatConvertedBitmap(src, PixelFormats.Bgr24, null, 0);
            int w = bgr.PixelWidth, h = bgr.PixelHeight, stride = w * 3;
            var px = new byte[stride * h];
            bgr.CopyPixels(px, stride, 0);
            lut.Apply(px, w * h, strength);
            var done = BitmapSource.Create(w, h, src.DpiX > 0 ? src.DpiX : 96, src.DpiY > 0 ? src.DpiY : 96, PixelFormats.Bgr24, null, px, stride);
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            BitmapEncoder enc = ext == ".jpg" || ext == ".jpeg" ? new JpegBitmapEncoder { QualityLevel = 95 } : ext == ".bmp" ? (BitmapEncoder)new BmpBitmapEncoder() : new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(done));
            using (var fs = File.Create(tmp)) enc.Save(fs);
            error = "";
            return true;
        }
    }

    /// <summary>The Colour panel beside the player: pick one of your colour sets, set how strong it is, see it on the
    /// paused frame (hold the picture to compare with the original), and save a coloured copy as a new clip.</summary>
    class ColourTool
    {
        public readonly Border Panel;     // beside the video
        public readonly Grid Look;        // over the video: the coloured frame
        readonly Core core;
        readonly ClipItem clip;
        readonly MediaElement media;
        readonly Image lookImage;
        readonly StackPanel list;
        readonly TextBlock status, saveText;
        readonly Button saveBtn;
        readonly DispatcherTimer poll;
        ColorSet selected;
        double strength;
        int blur;
        byte[] frame; int fw, fh; double frameAt = -1;
        Lut lastLut; ColorSet lastLutFor;
        bool busy, again, wantNewFrame, saving;
        Size videoSize;

        public Func<bool> Playing = () => false;
        public Action Pause = () => { };
        public Func<double> RangeA = () => 0, RangeB = () => 0;
        public Action Saved = () => { };
        public bool IsOpen { get; private set; }

        public ColourTool(Core core, ClipItem clip, MediaElement media)
        {
            this.core = core;
            this.clip = clip;
            this.media = media;
            strength = Math.Max(0, Math.Min(100, core.S.ColorStrength)) / 100.0;
            blur = Math.Max(0, Math.Min(100, core.S.MotionBlur));

            // ---- over the video
            Look = new Grid { Visibility = Visibility.Collapsed, Cursor = Cursors.Hand, Background = Brushes.Transparent, ToolTip = "Hold to see the original" };
            lookImage = new Image { Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(lookImage, BitmapScalingMode.HighQuality);
            Look.Children.Add(lookImage);
            var badge = new Border { CornerRadius = new CornerRadius(8), Background = UI.Hex("#B3070708"), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(12), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
            var badgeRow = new StackPanel { Orientation = Orientation.Horizontal };
            var bg = UI.Glyph("\uE790", 12);
            bg.Foreground = UI.B("AccentBrush");
            bg.Margin = new Thickness(0, 0, 7, 0);
            badgeRow.Children.Add(bg);
            var badgeText = new TextBlock { Text = "Preview  ·  hold to compare", FontSize = 12, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
            badgeRow.Children.Add(badgeText);
            badge.Child = badgeRow;
            Look.Children.Add(badge);
            Look.MouseLeftButtonDown += (s, e) => { lookImage.Opacity = 0; badgeText.Text = "Original"; Look.CaptureMouse(); e.Handled = true; };
            MouseButtonEventHandler up = (s, e) => { lookImage.Opacity = 1; badgeText.Text = "Preview  ·  hold to compare"; Look.ReleaseMouseCapture(); e.Handled = true; };
            Look.MouseLeftButtonUp += up;
            Look.LostMouseCapture += (s, e) => { lookImage.Opacity = 1; badgeText.Text = "Preview  ·  hold to compare"; };

            // ---- beside the video
            var body = new StackPanel();
            var title = new StackPanel { Orientation = Orientation.Horizontal };
            var tg = UI.Glyph("\uE790", 15);
            tg.Foreground = UI.B("AccentBrush");
            tg.Margin = new Thickness(0, 0, 9, 0);
            title.Children.Add(tg);
            title.Children.Add(UI.T("Colour sets", "H2"));
            body.Children.Add(title);
            title.Margin = new Thickness(0, 0, 0, 12);

            list = new StackPanel();
            body.Children.Add(list);
            var upload = UI.Btn("Upload a .cube file", "Btn", Upload, "\uE898");
            upload.HorizontalAlignment = HorizontalAlignment.Stretch;
            upload.Margin = new Thickness(0, 8, 0, 0);
            upload.ToolTip = "Colour looks (3D LUTs) from DaVinci Resolve, Premiere, Photoshop and most LUT packs. Sovereign keeps its own copy.";
            body.Children.Add(upload);

            body.Children.Add(UI.T("Strength", "Body", new Thickness(0, 18, 0, 4)));
            var slider = UI.SliderBox(0, 100, Math.Round(strength * 100), 5, v => v.ToString("0", CultureInfo.InvariantCulture) + " %", v =>
            {
                strength = v / 100.0;
                core.S.ColorStrength = (int)v;
                core.Changed();
                Refresh(false);
            }, 150);
            body.Children.Add(slider);

            var blurTitle = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 22, 0, 0) };
            var bgl = UI.Glyph("\uE7C2", 14);
            bgl.Foreground = UI.B("AccentBrush");
            bgl.Margin = new Thickness(0, 0, 9, 0);
            blurTitle.Children.Add(bgl);
            blurTitle.Children.Add(UI.T("Motion blur", "H2"));
            body.Children.Add(blurTitle);
            var blurIntro = UI.T("Shows in the saved clip, not here.", "Dim", new Thickness(0, 4, 0, 6));
            blurIntro.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(blurIntro);
            body.Children.Add(UI.SliderBox(0, 100, blur, 5, v => v < 1 ? "Off" : v.ToString("0", CultureInfo.InvariantCulture) + " %", v =>
            {
                blur = (int)v;
                core.S.MotionBlur = blur;
                core.Changed();
                RangeChanged();
            }, 150));

            saveBtn = UI.Btn("Save with colour", "PrimaryBtn", Save, "\uE74E");
            saveText = ((StackPanel)saveBtn.Content).Children[1] as TextBlock;
            saveBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            saveBtn.Margin = new Thickness(0, 20, 0, 0);
            saveBtn.ToolTip = "Saves a coloured copy as a new clip. The original stays as it is.";
            body.Children.Add(saveBtn);
            status = UI.T("", "Dim", new Thickness(0, 10, 0, 0));
            status.TextWrapping = TextWrapping.Wrap;
            status.FontSize = 12;
            body.Children.Add(status);

            Panel = new Border
            {
                Width = 272, Margin = new Thickness(12, 0, 0, 0), Padding = new Thickness(16, 16, 16, 16), CornerRadius = new CornerRadius(10),
                Background = UI.B("CardBrush"), BorderBrush = UI.B("LineBrush"), BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed,
                Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body }
            };

            selected = ColorSets.List().FirstOrDefault(x => x.Name == core.S.ColorSet);
            Rebuild();

            // the preview follows the paused frame: after a seek, a drag of the trim handles, or a pause
            poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            poll.Tick += (s, e) =>
            {
                if (!IsOpen) return;
                if (Playing()) { Look.Visibility = Visibility.Collapsed; return; }
                if (selected != null && Math.Abs(media.Position.TotalSeconds - frameAt) > 0.0005) Refresh(true);
                RangeChanged();
            };
        }

        public void Toggle()
        {
            IsOpen = !IsOpen;
            Panel.Visibility = IsOpen ? Visibility.Visible : Visibility.Collapsed;
            if (IsOpen) { Pause(); Rebuild(); RangeChanged(); Refresh(true); poll.Start(); }
            else { poll.Stop(); Look.Visibility = Visibility.Collapsed; }
        }

        public void Close() { poll.Stop(); IsOpen = false; }

        void RangeChanged()
        {
            bool part = RangeB() > RangeA();
            string what = selected != null && blur > 0 ? "with colour and blur" : blur > 0 ? "with motion blur" : "with colour";
            if (saveText != null) saveText.Text = (part ? "Save this part " : "Save ") + what;
            saveBtn.IsEnabled = (selected != null || blur > 0) && !saving;
        }

        void Rebuild()
        {
            list.Children.Clear();
            var sets = ColorSets.List();
            if (selected != null && !sets.Any(x => x.Path == selected.Path)) selected = null;
            list.Children.Add(Item(null, "None", false));
            foreach (var set in sets) list.Children.Add(Item(set, set.Name, true));
            if (sets.Count == 0)
            {
                var hint = UI.T("None yet", "Dim", new Thickness(4, 6, 0, 0));
                hint.TextWrapping = TextWrapping.Wrap;
                hint.FontSize = 12;
                list.Children.Add(hint);
            }
            RangeChanged();
        }

        FrameworkElement Item(ColorSet set, string name, bool removable)
        {
            bool on = set == null ? selected == null : selected != null && selected.Path == set.Path;
            var row = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 7, 6, 7), Margin = new Thickness(0, 0, 0, 4), Cursor = Cursors.Hand, ToolTip = set == null ? "No colour set: the clip as it is" : "Use " + name };
            row.Background = on ? UI.B("AccentSoftBrush") : Brushes.Transparent;
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var dot = new Ellipse { Width = 12, Height = 12, StrokeThickness = on ? 4 : 1.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            dot.Stroke = on ? UI.B("AccentBrush") : UI.B("MutedBrush");
            g.Children.Add(dot);
            var label = new TextBlock { Text = Lang.Own(name), Style = UI.S("Body"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            if (on) label.FontWeight = FontWeights.SemiBold;
            Grid.SetColumn(label, 1);
            g.Children.Add(label);
            if (removable)
            {
                var x = UI.Btn(null, "GhostBtn", () =>
                {
                    if (selected != null && selected.Path == set.Path) { selected = null; Look.Visibility = Visibility.Collapsed; }
                    ColorSets.Remove(set);
                    status.Text = name + " removed from Sovereign (your own file is untouched).";
                    status.ClearValue(TextBlock.ForegroundProperty);
                    Rebuild();
                }, "\uE711");
                x.Padding = new Thickness(6, 4, 6, 4);
                ((TextBlock)x.Content).FontSize = 10;
                x.ToolTip = "Remove " + name + " from Sovereign";
                Grid.SetColumn(x, 2);
                g.Children.Add(x);
            }
            row.Child = g;
            row.MouseEnter += (s, e) => { if (!on) row.Background = UI.B("CardHoverBrush"); };
            row.MouseLeave += (s, e) => { if (!on) row.Background = Brushes.Transparent; };
            row.MouseLeftButtonUp += (s, e) =>
            {
                if (e.OriginalSource is DependencyObject && FindButton((DependencyObject)e.OriginalSource)) return;
                selected = set;
                core.S.ColorSet = set == null ? "" : set.Name;
                core.Changed();
                Rebuild();
                if (selected == null) Look.Visibility = Visibility.Collapsed; else { Pause(); Refresh(false); }
            };
            return row;
        }

        static bool FindButton(DependencyObject d)
        {
            for (; d != null; d = VisualTreeHelper.GetParent(d)) if (d is Button) return true;
            return false;
        }

        void Upload()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Upload a colour set", Filter = "Colour sets (.cube)|*.cube" };
            if (dlg.ShowDialog(Window.GetWindow(Panel)) != true) return;
            status.Text = "Adding " + System.IO.Path.GetFileNameWithoutExtension(dlg.FileName) + "…";
            status.ClearValue(TextBlock.ForegroundProperty);
            string file = dlg.FileName;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err;
                var set = ColorSets.Add(file, out err);
                Panel.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (set == null) { status.Text = err; status.Foreground = UI.B("DangerBrush"); return; }
                    status.Text = set.Name + " added.";
                    selected = set;
                    core.S.ColorSet = set.Name;
                    core.Changed();
                    Rebuild();
                    Pause();
                    Refresh(false);
                }));
            });
        }

        /// <summary>Redraws the preview: a new frame from the clip when the position moved, otherwise just the look again.</summary>
        void Refresh(bool newFrame)
        {
            if (!IsOpen || selected == null) { Look.Visibility = Visibility.Collapsed; return; }
            if (newFrame) wantNewFrame = true;
            if (busy) { again = true; return; }
            busy = true;
            bool takeFrame = wantNewFrame || frame == null;
            wantNewFrame = false;
            double pos = media.Position.TotalSeconds;
            var set = selected;
            double s = strength;
            byte[] have = frame;
            int haveW = fw, haveH = fh;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                byte[] f = have; int w = haveW, h = haveH;
                string err = null;
                BitmapSource bmp = null;
                try
                {
                    if (takeFrame)
                    {
                        if (videoSize.Width <= 0) videoSize = ColorSets.VideoSize(clip.Path);
                        double vw = videoSize.Width > 0 ? videoSize.Width : 1920, vh = videoSize.Height > 0 ? videoSize.Height : 1080;
                        w = (int)Math.Min(1280, vw) & ~1;
                        h = (int)Math.Round(vh * w / vw) & ~1;
                        f = ColorSets.Frame(clip.Path, pos, w, h) ?? ColorSets.Frame(clip.Path, Math.Max(0, pos - 0.1), w, h);
                    }
                    Lut lut = null;
                    if (lastLutFor != null && lastLutFor.Path == set.Path) lut = lastLut;
                    if (lut == null) { lut = ColorSets.Load(set, out err); lastLut = lut; lastLutFor = lut == null ? null : set; }
                    if (f != null && lut != null)
                    {
                        var px = (byte[])f.Clone();
                        lut.Apply(px, w * h, s);
                        bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr24, null, px, w * 3);
                        bmp.Freeze();
                    }
                }
                catch (Exception ex) { err = ex.Message; }
                Panel.Dispatcher.BeginInvoke(new Action(() =>
                {
                    busy = false;
                    if (takeFrame) frameAt = pos;   // even when it failed: don't ask ffmpeg again for the same spot
                    if (f != null) { frame = f; fw = w; fh = h; }
                    if (again) { again = false; Refresh(false); return; }
                    if (!IsOpen || selected == null || Playing()) { Look.Visibility = Visibility.Collapsed; return; }
                    if (bmp == null)
                    {
                        if (err != null) { status.Text = "Couldn't read " + set.Name + ": " + err; status.Foreground = UI.B("DangerBrush"); }
                        Look.Visibility = Visibility.Collapsed;
                        return;
                    }
                    lookImage.Source = bmp;
                    Look.Visibility = Visibility.Visible;
                }));
            });
        }

        void Save()
        {
            var set = selected;
            int bl = blur;
            if ((set == null && bl <= 0) || saving) return;
            double a = RangeA(), b = RangeB(), s = strength;
            string dst = ColorSets.CopyName(clip.Path, set, bl, core.S.NoSpaces);
            string label = (set != null ? set.Name + (bl > 0 ? " and " : "") : "") + (bl > 0 ? "motion blur" : "");
            string vcodec = Engine.EditCodec(core.Engine.EditPipelineId);
            int kbps = core.S.AudioBitrate;
            saving = true;
            RangeChanged();
            status.Text = "Saving with " + label + "… you can keep watching.";
            status.ClearValue(TextBlock.ForegroundProperty);
            Toast.Show(core, set != null ? "Adding colour…" : "Adding motion blur…", label + "  ·  " + clip.Name, null, null, false, "\uE790");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err;
                bool ok = ColorSets.Render(clip.Path, dst, set, s, bl, a, b, vcodec, kbps, out err);
                Panel.Dispatcher.BeginInvoke(new Action(() =>
                {
                    saving = false;
                    RangeChanged();
                    if (ok)
                    {
                        status.Text = "Saved as " + System.IO.Path.GetFileName(dst);
                        Toast.Show(core, set != null && bl > 0 ? "Saved with colour and blur" : set != null ? "Saved with colour" : "Saved with motion blur", System.IO.Path.GetFileName(dst), dst, dst, false);
                        Saved();
                    }
                    else
                    {
                        status.Text = "Couldn't save it: " + err;
                        status.Foreground = UI.B("DangerBrush");
                        Toast.Show(core, "Couldn't save it", err, null, null, true);
                    }
                }));
            });
        }
    }
}
