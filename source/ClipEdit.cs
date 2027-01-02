using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Sovereign
{
    /// <summary>What you did to a clip in the editor: which parts stay, how loud each sound is, and the crop.
    /// Times are seconds in the original file, which is never changed.</summary>
    public class ClipEdit
    {
        public class Part { public double A, B; [ScriptIgnore] public double Length { get { return B - A; } } }
        public class Dot { public double T, Db; }
        public class Lane
        {
            public double Db;                               // the whole sound, louder or quieter
            public bool Muted, InMix = true;                // InMix: part of the sound a player hears first
            public List<Dot> Dots = new List<Dot>();        // volume over time, on top of Db; empty: the same all the way
        }

        public const double Silent = -48, Loudest = 12, MinPart = 0.1;
        public double Duration, Fps = 60;
        public List<Part> Parts = new List<Part>();         // what stays, in order; two that touch are a split
        public List<Lane> Lanes = new List<Lane>();
        public double CropX, CropY, CropW = 1, CropH = 1;   // of the picture, 0..1
        public string Shape = "";                           // the crop's shape: "", 16:9, 4:3, 1:1, 9:16 or free

        public static ClipEdit New(double duration, double fps, int lanes)
        {
            var e = new ClipEdit { Duration = duration, Fps = fps > 0 ? fps : 60 };
            e.Parts.Add(new Part { A = 0, B = duration });
            for (int i = 0; i < lanes; i++) e.Lanes.Add(new Lane());
            return e;
        }

        public ClipEdit Clone() { return FromJson(ToJson()); }
        public string ToJson() { return new JavaScriptSerializer().Serialize(this); }
        public static ClipEdit FromJson(string s) { return new JavaScriptSerializer().Deserialize<ClipEdit>(s); }

        /// <summary>Is this an edit this clip can have? (it may come from a file someone else wrote)</summary>
        public bool Sane(double duration, int lanes)
        {
            if (Parts == null || Lanes == null || Parts.Count == 0 || Parts.Count > 200 || Lanes.Count != lanes) return false;
            double at = -0.001;
            foreach (var p in Parts) { if (p == null || !(p.A >= at) || !(p.B > p.A) || !(p.B <= duration + 0.1)) return false; at = p.B - 0.0005; }
            foreach (var l in Lanes)
            {
                if (l == null || l.Dots == null || l.Dots.Count > 500 || double.IsNaN(l.Db)) return false;
                foreach (var d in l.Dots) if (d == null || double.IsNaN(d.T) || double.IsNaN(d.Db)) return false;
            }
            return CropX >= 0 && CropY >= 0 && CropW > 0.02 && CropH > 0.02 && CropX + CropW <= 1.001 && CropY + CropH <= 1.001;
        }

        // ------------------------------------------------------------ parts
        [ScriptIgnore] public double Kept { get { return Parts.Sum(p => p.Length); } }

        /// <summary>Where a moment of the recording is in the edited clip, or -1 when it was cut out.</summary>
        public double ToEdited(double t)
        {
            double at = 0;
            foreach (var p in Parts) { if (t >= p.A - 1e-6 && t <= p.B + 1e-6) return at + t - p.A; at += p.Length; }
            return -1;
        }
        public double FromEdited(double t)
        {
            foreach (var p in Parts) { if (t <= p.Length) return p.A + t; t -= p.Length; }
            return Parts[Parts.Count - 1].B;
        }
        public double Snap(double t) { return Math.Max(0, Math.Min(Duration, Math.Round(t * Fps) / Fps)); }
        public int PartAt(double t) { for (int i = 0; i < Parts.Count; i++) if (t >= Parts[i].A - 1e-6 && t < Parts[i].B - 1e-6) return i; return -1; }

        /// <summary>Where playing goes on from here: here, the next part if this is cut out, or -1 past the last one.</summary>
        public double Next(double t)
        {
            foreach (var p in Parts) { if (t < p.A - 1e-6) return p.A; if (t < p.B - 0.5 / Fps) return t; }
            return -1;
        }

        public bool Split(double t)
        {
            t = Snap(t);
            int i = PartAt(t);
            if (i < 0 || t - Parts[i].A < MinPart || Parts[i].B - t < MinPart) return false;
            Parts.Insert(i + 1, new Part { A = t, B = Parts[i].B });
            Parts[i].B = t;
            return true;
        }

        public bool Remove(int i) { if (i < 0 || i >= Parts.Count || Parts.Count < 2) return false; Parts.RemoveAt(i); return true; }

        /// <summary>The stretch that's cut out around t (a and b), or false when t is in a part that stays.</summary>
        public bool GapAt(double t, out double a, out double b)
        {
            a = 0; b = Duration;
            foreach (var p in Parts)
            {
                if (t >= p.A && t < p.B) return false;
                if (p.B <= t) a = Math.Max(a, p.B);
                if (p.A > t) b = Math.Min(b, p.A);
            }
            return b - a > 0.001;
        }

        public bool BringBack(double t)
        {
            double a, b;
            if (!GapAt(t, out a, out b)) return false;
            Parts.Add(new Part { A = a, B = b });
            Parts = Parts.OrderBy(p => p.A).ToList();
            return true;
        }

        /// <summary>Drags one end of a part. It stops at its neighbours, and at a tenth of a second.</summary>
        public double MoveEnd(int i, bool start, double t)
        {
            t = Snap(t);
            var p = Parts[i];
            if (start) return p.A = Math.Max(i > 0 ? Parts[i - 1].B : 0, Math.Min(p.B - MinPart, t));
            return p.B = Math.Min(i + 1 < Parts.Count ? Parts[i + 1].A : Duration, Math.Max(p.A + MinPart, t));
        }

        /// <summary>I and O: everything before (or after) this moment is cut out.</summary>
        public bool TrimTo(double t, bool start)
        {
            t = Snap(t);
            var keep = new List<Part>();
            foreach (var p in Parts)
            {
                double a = start ? Math.Max(p.A, t) : p.A, b = start ? p.B : Math.Min(p.B, t);
                if (b - a >= MinPart) keep.Add(new Part { A = a, B = b });
            }
            if (keep.Count == 0) return false;
            // on a moment that's already cut out: open it up again to there
            if (start && keep[0].A > t) keep[0].A = t;
            if (!start && keep[keep.Count - 1].B < t) keep[keep.Count - 1].B = t;
            Parts = keep;
            return true;
        }

        /// <summary>Splits that nothing was cut out of make no difference to the file: joined up again.</summary>
        public List<Part> Joined()
        {
            var l = new List<Part>();
            foreach (var p in Parts)
                if (l.Count > 0 && p.A - l[l.Count - 1].B < 0.0005) l[l.Count - 1].B = p.B; else l.Add(new Part { A = p.A, B = p.B });
            return l;
        }

        // ------------------------------------------------------------ sound
        public static double DotsAt(Lane l, double t)
        {
            var d = l.Dots;
            if (d.Count == 0) return 0;
            if (t <= d[0].T) return d[0].Db;
            for (int i = 1; i < d.Count; i++)
                if (t < d[i].T) { double w = d[i].T - d[i - 1].T; return w < 1e-6 ? d[i].Db : d[i - 1].Db + (d[i].Db - d[i - 1].Db) * (t - d[i - 1].T) / w; }
            return d[d.Count - 1].Db;
        }
        public static double DbAt(Lane l, double t) { return Math.Min(Loudest, l.Db + DotsAt(l, t)); }
        /// <summary>What to multiply the sound by at t.</summary>
        public static double Gain(Lane l, double t)
        {
            if (l.Muted) return 0;
            double db = DbAt(l, t);
            return db <= Silent + 0.01 ? 0 : Math.Pow(10, db / 20);
        }
        public static bool Flat(Lane l) { return !l.Muted && l.Dots.Count == 0 && Math.Abs(l.Db) < 0.05; }

        // ------------------------------------------------------------ what it comes down to
        [ScriptIgnore] public bool Cropped { get { return Shape != "" && (CropX > 0.001 || CropY > 0.001 || CropW < 0.999 || CropH < 0.999); } }
        [ScriptIgnore] public bool Whole { get { var j = Joined(); return j.Count == 1 && j[0].A < 0.5 / Fps && j[0].B > Duration - 0.5 / Fps; } }
        /// <summary>Any sound changed? defaults: how each lane starts out.</summary>
        public bool SoundChanged(IList<bool> mixDefaults)
        {
            for (int i = 0; i < Lanes.Count; i++) if (!Flat(Lanes[i]) || (i < mixDefaults.Count && Lanes[i].InMix != mixDefaults[i])) return true;
            return false;
        }

        /// <summary>The biggest crop of this shape that fits, around the middle.</summary>
        public void SetShape(string shape, int w, int h)
        {
            Shape = shape;
            double r = Ratio(shape);
            if (r <= 0) { if (shape == "") { CropX = CropY = 0; CropW = CropH = 1; } return; }
            double pic = w / (double)h;
            CropW = r < pic ? r / pic : 1;
            CropH = r < pic ? 1 : pic / r;
            CropX = (1 - CropW) / 2; CropY = (1 - CropH) / 2;
        }
        public static double Ratio(string shape)
        {
            string[] p = (shape ?? "").Split(':');
            double a, b;
            return p.Length == 2 && double.TryParse(p[0], out a) && double.TryParse(p[1], out b) && b > 0 ? a / b : 0;
        }
        /// <summary>The crop in pixels: even numbers, inside the picture.</summary>
        public int[] CropPixels(int w, int h)
        {
            int cw = Math.Max(16, (int)Math.Round(CropW * w / 2) * 2), ch = Math.Max(16, (int)Math.Round(CropH * h / 2) * 2);
            cw = Math.Min(cw, w / 2 * 2); ch = Math.Min(ch, h / 2 * 2);
            int x = Math.Max(0, Math.Min(w - cw, (int)Math.Round(CropX * w / 2) * 2)), y = Math.Max(0, Math.Min(h - ch, (int)Math.Round(CropY * h / 2) * 2));
            return new[] { cw, ch, x, y };
        }
    }

    /// <summary>A moment in a clip: one you marked, or something that happened in the game.</summary>
    public class ClipMark { public double T; public string Text = "", Kind = ""; }

    /// <summary>What Sovereign knows about one clip besides the file itself.</summary>
    public class ClipNote
    {
        public string Original = "";      // the untouched recording, once an edit took its place
        public ClipEdit Edit;             // the edit that made the clip from it
        public ClipEdit Draft;            // changes in the editor that aren't saved yet
        public List<ClipMark> Marks = new List<ClipMark>();
        public List<string> Collections = new List<string>();
        public string Title = "";         // what the game said happened: "3 kills on Mirage"
        [ScriptIgnore] public bool Empty { get { return Original == "" && Edit == null && Draft == null && Title == "" && Marks.Count == 0 && Collections.Count == 0; } }
    }

    /// <summary>The notes on your clips, by path, in clips.json next to the settings.</summary>
    static class ClipNotes
    {
        static readonly object gate = new object();
        static Dictionary<string, ClipNote> all;
        static string file;
        public static string FileName { get { return file ?? Path.Combine(Paths.Roaming, "clips.json"); } set { lock (gate) { file = value; all = null; } } }   // the self-test points this elsewhere

        static string Key(string p) { try { return Path.GetFullPath(p).ToLowerInvariant(); } catch { return (p ?? "").ToLowerInvariant(); } }

        static Dictionary<string, ClipNote> Load()
        {
            if (all != null) return all;
            var d = new Dictionary<string, ClipNote>();
            try
            {
                if (File.Exists(FileName))
                    foreach (var kv in new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 }.Deserialize<Dictionary<string, ClipNote>>(File.ReadAllText(FileName, Encoding.UTF8)) ?? new Dictionary<string, ClipNote>())
                    {
                        if (kv.Value == null) continue;
                        kv.Value.Marks = kv.Value.Marks ?? new List<ClipMark>();
                        kv.Value.Collections = kv.Value.Collections ?? new List<string>();
                        kv.Value.Original = kv.Value.Original ?? "";
                        d[kv.Key] = kv.Value;
                    }
            }
            catch (Exception ex)
            {
                Log.Write("clips.json: " + ex.Message);
                try { File.Copy(FileName, FileName + ".bad", true); } catch { }   // never write over notes that couldn't be read
            }
            return all = d;
        }

        static void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                string tmp = FileName + ".new";
                File.WriteAllText(tmp, new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024 }.Serialize(all), Encoding.UTF8);
                if (File.Exists(FileName)) File.Replace(tmp, FileName, null); else File.Move(tmp, FileName);
            }
            catch (Exception ex) { Log.Write("clips.json: " + ex.Message); }
        }

        static readonly ClipNote none = new ClipNote();
        /// <summary>For reading only: a clip without notes gives an empty one.</summary>
        public static ClipNote Get(string path) { lock (gate) { ClipNote n; return Load().TryGetValue(Key(path), out n) ? n : none; } }

        public static void Change(string path, Action<ClipNote> change)
        {
            lock (gate)
            {
                ClipNote n;
                string k = Key(path);
                if (!Load().TryGetValue(k, out n)) n = new ClipNote();
                change(n);
                if (n.Empty) all.Remove(k); else all[k] = n;
                Save();
            }
        }

        public static void Moved(string from, string to)
        {
            lock (gate) { ClipNote n; string k = Key(from); if (Load().TryGetValue(k, out n)) { all.Remove(k); all[Key(to)] = n; Save(); } }
        }

        /// <summary>The whole clips folder got another name.</summary>
        public static void FolderMoved(string from, string to)
        {
            lock (gate)
            {
                bool any = false;
                var d = new Dictionary<string, ClipNote>();
                foreach (var kv in Load())
                {
                    string key = Rename.InNew(kv.Key, from, to).ToLowerInvariant(), kept = Rename.InNew(kv.Value.Original, from, to);
                    any |= key != kv.Key || kept != kv.Value.Original;
                    kv.Value.Original = kept;
                    d[key] = kv.Value;
                }
                if (!any) return;
                all = d;
                Save();
            }
        }

        public static void Forget(string path) { lock (gate) { if (Load().Remove(Key(path))) Save(); } }

        // ---- collections: a clip can be in several
        public static List<string> Collections()
        {
            lock (gate) return Load().Values.SelectMany(n => n.Collections).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
        }
        const string MadeKey = ":collections";   // not a path: the collections you made by name, so one without clips is kept too
        /// <summary>Makes a collection with nothing in it yet.</summary>
        public static void AddCollection(string name)
        {
            lock (gate)
            {
                ClipNote n;
                if (!Load().TryGetValue(MadeKey, out n)) all[MadeKey] = n = new ClipNote();
                if (!n.Collections.Contains(name, StringComparer.OrdinalIgnoreCase)) n.Collections.Add(name);
                Save();
            }
        }
        /// <summary>Did you make it by name? Then it shows even when it's empty.</summary>
        public static bool Made(string name) { lock (gate) { ClipNote n; return Load().TryGetValue(MadeKey, out n) && n.Collections.Contains(name, StringComparer.OrdinalIgnoreCase); } }
        public static bool In(string path, string collection) { lock (gate) return Get(path).Collections.Contains(collection, StringComparer.OrdinalIgnoreCase); }
        public static void Put(string path, string collection, bool on)
        {
            Change(path, n =>
            {
                n.Collections.RemoveAll(c => c.Equals(collection, StringComparison.OrdinalIgnoreCase));
                if (on) n.Collections.Add(collection);
            });
        }
        public static void RenameCollection(string from, string to)
        {
            lock (gate)
            {
                foreach (var kv in Load().ToList())
                    if (kv.Value.Collections.RemoveAll(c => c.Equals(from, StringComparison.OrdinalIgnoreCase)) > 0 && to != null && !kv.Value.Collections.Contains(to, StringComparer.OrdinalIgnoreCase)) kv.Value.Collections.Add(to);
                foreach (string k in all.Where(kv => kv.Value.Empty).Select(kv => kv.Key).ToList()) all.Remove(k);
                Save();
            }
        }
    }

    /// <summary>Turns an edit into a file. The recording it came from is kept in a hidden ".lunar" folder beside the clip.</summary>
    static class EditRender
    {
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        public const string HiddenFolder = ".lunar";
        static string N(double v) { return v.ToString("0.######", CI); }

        /// <summary>A clip's sounds as the editor shows them. When Sovereign saved separate tracks, the first one is just the
        /// others mixed together: it isn't a lane, it is made again from them.</summary>
        public class Sounds
        {
            public List<int> Streams = new List<int>();        // which sound track of the file each lane is
            public List<string> Names = new List<string>();
            public List<bool> MixDefaults = new List<bool>();  // in the mix unless you change it
            public bool HasMix;
        }

        public static Sounds SoundsOf(MediaInfo info)
        {
            var s = new Sounds();
            int n = info.Audio.Count;
            s.HasMix = n >= 2 && info.AudioTitles.Count == n && info.AudioTitles[0] == "All audio";
            for (int i = s.HasMix ? 1 : 0; i < n; i++)
            {
                string t = i < info.AudioTitles.Count ? info.AudioTitles[i] : "";
                s.Streams.Add(i);
                s.Names.Add(t != "" ? t : n == 1 ? "Sound" : "Track " + (i + 1));
                // your call is never in the mix by itself, and an extra track in a file from another app is only heard there if you say so
                s.MixDefaults.Add(s.HasMix ? t != "Voice chat" && !t.EndsWith(" (own track)", StringComparison.Ordinal) : i == 0);
            }
            return s;
        }

        static string VolumeFilter(ClipEdit.Lane l, double from)
        {
            if (ClipEdit.Flat(l)) return "";
            if (l.Muted) return ",volume=0";
            if (l.Dots.Count == 0) return ",volume=" + N(ClipEdit.Gain(l, 0));
            // straight lines in dB between the dots, worked out every 256 samples (5 ms)
            Func<double, double> db = v => Math.Max(ClipEdit.Silent - 40, Math.Min(ClipEdit.Loudest, l.Db + v));
            var x = new StringBuilder(N(db(l.Dots[l.Dots.Count - 1].Db)));
            for (int i = l.Dots.Count - 1; i > 0; i--)
            {
                var a = l.Dots[i - 1]; var b = l.Dots[i];
                double w = Math.Max(0.001, b.T - a.T);
                x.Insert(0, "if(lt(t," + N(b.T - from) + ")," + N(db(a.Db)) + "+(" + N(db(b.Db) - db(a.Db)) + ")*(t-(" + N(a.T - from) + "))/" + N(w) + ",").Append(')');
            }
            x.Insert(0, "if(lt(t," + N(l.Dots[0].T - from) + ")," + N(db(l.Dots[0].Db)) + ",").Append(')');
            return ",asetnsamples=n=256:p=0,volume=eval=frame:volume='pow(10,(" + x + ")/20)'";
        }

        /// <summary>ffmpeg's arguments for an edit, or null when it changes nothing.</summary>
        public static string Args(string src, MediaInfo info, ClipEdit e, string vcodec, int audioKbps, string format, string dst) { return Args(src, info, e, vcodec, audioKbps, format, dst, 0, 0); }

        /// <summary>outH and outFps: a smaller copy (0: as big and as smooth as the recording).</summary>
        public static string Args(string src, MediaInfo info, ClipEdit e, string vcodec, int audioKbps, string format, string dst, int outH, int outFps)
        {
            var parts = e.Joined();
            var snd = SoundsOf(info);
            bool whole = e.Whole, crop = e.Cropped, sound = e.SoundChanged(snd.MixDefaults);
            int[] cp = e.CropPixels(info.W, info.H);
            int side = Math.Min(crop ? cp[0] : info.W, crop ? cp[1] : info.H);
            bool scale = outH > 0 && outH < side, slower = outFps > 0 && outFps < info.Fps - 1;
            if (whole && !crop && !sound && !scale && !slower) return null;
            double from = whole ? 0 : parts[0].A, h = 0.5 / e.Fps;
            var fc = new StringBuilder();
            var maps = new StringBuilder();
            bool copyVideo = whole && !crop && !scale && !slower;

            if (copyVideo) maps.Append("-map 0:v:0 ");
            else
            {
                var v = new StringBuilder();
                if (parts.Count > 1)
                {
                    // keep the pictures inside the parts, and move each part back by what was cut out before it
                    v.Append("select='").Append(string.Join("+", parts.Select(p => "gte(t," + N(p.A - from - h) + ")*lt(t," + N(p.B - from - h) + ")"))).Append("',setpts='PTS-(0");
                    for (int i = 1; i < parts.Count; i++) v.Append("+gte(T,").Append(N(parts[i].A - from - h)).Append(")*").Append(N(parts[i].A - parts[i - 1].B));
                    v.Append(")/TB'");
                }
                if (crop) v.Append(v.Length > 0 ? "," : "").Append("crop=").Append(string.Join(":", cp)).Append(",setsar=1");
                if (slower) v.Append(v.Length > 0 ? "," : "").Append("fps=").Append(outFps);
                if (scale) v.Append(v.Length > 0 ? "," : "").Append((crop ? cp[0] < cp[1] : info.W < info.H) ? "scale=" + outH + ":-2" : "scale=-2:" + outH).Append(":flags=lanczos");
                if (v.Length == 0) maps.Append("-map 0:v:0 ");
                else { fc.Append("[0:v:0]").Append(v).Append("[v]"); maps.Append("-map \"[v]\" "); }
            }

            bool copySound = whole && !sound;
            if (copySound) maps.Append("-map 0:a? ");
            else if (info.Audio.Count > 0)
            {
                bool mix = sound && (snd.HasMix || e.Lanes.Count(l => l.InMix) != 1 || !e.Lanes[0].InMix || e.Lanes.Count > 1);
                // each output track: the lanes in it. Without a volume change every track is simply cut as it is
                var outs = new List<KeyValuePair<string, List<int>>>();
                if (!sound) for (int i = 0; i < info.Audio.Count; i++) outs.Add(new KeyValuePair<string, List<int>>(i < info.AudioTitles.Count ? info.AudioTitles[i] : "", new List<int> { -1 - i }));
                else
                {
                    if (mix) outs.Add(new KeyValuePair<string, List<int>>("All audio", Enumerable.Range(0, e.Lanes.Count).Where(i => e.Lanes[i].InMix).ToList()));
                    for (int i = 0; i < e.Lanes.Count; i++) outs.Add(new KeyValuePair<string, List<int>>(snd.Names[i], new List<int> { i }));
                }
                double total = parts.Sum(p => p.Length);
                for (int o = 0; o < outs.Count; o++)
                {
                    var ins = outs[o].Value;
                    string pre = "o" + o;
                    Action<string> add = s2 => { if (fc.Length > 0) fc.Append(';'); fc.Append(s2); };
                    if (ins.Count == 0) add("anullsrc=r=48000:cl=stereo,atrim=end=" + N(whole ? e.Duration : total) + "[" + pre + "]");
                    else
                    {
                        for (int k = 0; k < ins.Count; k++)
                        {
                            int stream = ins[k] < 0 ? -1 - ins[k] : snd.Streams[ins[k]];
                            string vol = ins[k] < 0 ? "" : VolumeFilter(e.Lanes[ins[k]], from);
                            string head = "[0:a:" + stream + "]aresample=48000:async=1:first_pts=0,aformat=channel_layouts=stereo" + vol;
                            string done = ins.Count == 1 ? pre : pre + "i" + k;
                            if (parts.Count == 1) { add(head + "[" + done + "]"); continue; }
                            add(head + ",asplit=" + parts.Count + string.Concat(Enumerable.Range(0, parts.Count).Select(i => "[" + pre + "s" + k + "_" + i + "]")));
                            var cat = new StringBuilder();
                            for (int i = 0; i < parts.Count; i++)
                            {
                                double len = parts[i].Length;
                                // 5 ms fades, so a cut doesn't click
                                add("[" + pre + "s" + k + "_" + i + "]atrim=start=" + N(parts[i].A - from) + ":end=" + N(parts[i].B - from) + ",asetpts=PTS-STARTPTS"
                                    + (i > 0 ? ",afade=t=in:d=0.005" : "") + (i + 1 < parts.Count ? ",afade=t=out:st=" + N(Math.Max(0, len - 0.005)) + ":d=0.005" : "") + "[" + pre + "p" + k + "_" + i + "]");
                                cat.Append("[").Append(pre).Append("p").Append(k).Append("_").Append(i).Append("]");
                            }
                            add(cat + "concat=n=" + parts.Count + ":v=0:a=1[" + done + "]");
                        }
                        if (ins.Count > 1) add(string.Concat(Enumerable.Range(0, ins.Count).Select(k => "[" + pre + "i" + k + "]")) + "amix=inputs=" + ins.Count + ":duration=longest:dropout_transition=0:normalize=0," + Engine.Limiter + "[" + pre + "]");
                    }
                    maps.Append("-map \"[").Append(pre).Append("]\" ");
                    if (outs[o].Key != "") maps.Append("-metadata:s:a:").Append(o).Append(" title=\"").Append(outs[o].Key.Replace("\"", "'")).Append("\" -metadata:s:a:").Append(o).Append(" handler_name=\"").Append(outs[o].Key.Replace("\"", "'")).Append("\" ");
                }
            }

            var a = new StringBuilder("-hide_banner -loglevel error -y ");
            if (from > 0) a.Append("-ss ").Append(N(from)).Append(' ');
            if (!whole) a.Append("-t ").Append(N(parts[parts.Count - 1].B - from)).Append(' ');
            a.Append("-i \"").Append(src).Append("\" ");
            if (fc.Length > 0) a.Append("-filter_complex \"").Append(fc).Append("\" ");
            a.Append(maps);
            a.Append(copyVideo ? "-c:v copy " : "-c:v " + vcodec + " -pix_fmt yuv420p ");
            if (info.Audio.Count > 0) a.Append(copySound ? "-c:a copy " : "-c:a aac -b:a " + audioKbps + "k -ar 48000 ");
            a.Append("-map_metadata 0 ").Append(format == "matroska" ? "" : "-movflags +faststart ").Append("-f ").Append(format).Append(" \"").Append(dst).Append('"');
            return a.ToString();
        }

        public static string FormatOf(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".mkv" ? "matroska" : ext == ".mov" ? "mov" : "mp4";
        }

        /// <summary>Makes the edited video at dst. Returns "" or what went wrong.</summary>
        public static string Make(string src, MediaInfo info, ClipEdit e, string pipeline, int audioKbps, string dst) { return Make(src, info, e, pipeline, audioKbps, dst, 0, 0); }
        public static string Make(string src, MediaInfo info, ClipEdit e, string pipeline, int audioKbps, string dst, int outH, int outFps)
        {
            string ff = Paths.FFmpeg;
            if (ff == null) return "Sovereign's recording tools are missing";
            string err = "";
            foreach (string codec in new[] { Engine.EditCodec(pipeline), Engine.EditCodec("") }.Distinct())
            {
                string args = Args(src, info, e, codec, audioKbps, FormatOf(dst), dst + ".part", outH, outFps);
                if (args == null) return "Nothing to change";
                int code = Engine.Run(ff, args, 60 * 60 * 1000, out err);
                if (code == 0 && File.Exists(dst + ".part") && new FileInfo(dst + ".part").Length > 0)
                {
                    try { Swap(dst + ".part", dst); return ""; }
                    catch (Exception ex) { err = ex.Message; break; }
                }
                Log.Write("Edit failed (" + code + "): " + err + "\n  " + args);
            }
            try { File.Delete(dst + ".part"); } catch { }
            err = (err ?? "").Trim();
            return err == "" ? "The encoder stopped" : err.Split('\n')[0].Trim();
        }

        /// <summary>Moves a finished file into place. The player may take a moment to let go of the old one.</summary>
        static void Swap(string part, string dst)
        {
            for (int i = 0; ; i++)
            {
                try { if (File.Exists(dst)) File.Delete(dst); File.Move(part, dst); return; }
                catch { if (i >= 20) throw; Thread.Sleep(250); }
            }
        }

        static void Move(string from, string to)
        {
            for (int i = 0; ; i++)
            {
                try { File.Move(from, to); return; }
                catch { if (i >= 20 || !File.Exists(from)) throw; Thread.Sleep(250); }
            }
        }

        /// <summary>The file an edit starts from: the untouched recording if there is one, else the clip.</summary>
        public static string SourceOf(string clip)
        {
            string o = ClipNotes.Get(clip).Original;
            return o != "" && File.Exists(o) ? o : clip;
        }

        /// <summary>Saves an edit in the clip's place. The recording moves to the hidden folder, so Revert can bring it back.</summary>
        public static string Apply(string clip, MediaInfo info, ClipEdit e, string pipeline, int audioKbps)
        {
            string src = SourceOf(clip);
            bool first = src == clip;
            if (Args(src, info, e, "x", 1, "mp4", "x") == null)
            {
                if (first) { ClipNotes.Change(clip, n => n.Edit = null); return ""; }
                return Revert(clip);   // everything put back by hand
            }
            DateTime when = File.GetLastWriteTimeUtc(clip);
            string kept = src, tmp = "";
            try
            {
                // made in the hidden folder first: the clip stays as it is until the new one is ready
                string dir = Path.Combine(Path.GetDirectoryName(clip), HiddenFolder), id = Guid.NewGuid().ToString("N").Substring(0, 8);
                var di = Directory.CreateDirectory(dir);
                try { di.Attributes |= FileAttributes.Hidden; } catch { }
                tmp = Path.Combine(dir, "new-" + id + Path.GetExtension(clip));
                string err = Make(src, info, e, pipeline, audioKbps, tmp);
                if (err != "") { RemoveIfEmpty(dir); return err; }
                BlurQueue.LetGo(clip);
                if (first)
                {
                    kept = Path.Combine(dir, Path.GetFileNameWithoutExtension(clip) + "-" + id + Path.GetExtension(clip));
                    Move(clip, kept);
                    ClipNotes.Change(clip, n => { n.Original = kept; n.Edit = e.Clone(); });
                }
                else ClipNotes.Change(clip, n => n.Edit = e.Clone());
                Swap(tmp, clip);
                try { File.SetLastWriteTimeUtc(clip, when); } catch { }   // it keeps its place in Clips
                Log.Write("Edited " + clip);
                return "";
            }
            catch (Exception ex)
            {
                Log.Write("Edit: " + ex.Message);
                // never leave the clip missing: put the recording back
                try { if (first && !File.Exists(clip) && File.Exists(kept)) { File.Move(kept, clip); ClipNotes.Change(clip, n => { n.Original = ""; n.Edit = null; }); } } catch { }
                try { File.Delete(tmp); } catch { }
                return ex.Message;
            }
        }

        /// <summary>Puts the untouched recording back in the clip's place.</summary>
        public static string Revert(string clip)
        {
            var n = ClipNotes.Get(clip);
            if (n.Original == "" || !File.Exists(n.Original)) return "The original isn't there any more";
            string kept = n.Original, aside = clip + ".old";
            try
            {
                DateTime when = File.Exists(clip) ? File.GetLastWriteTimeUtc(clip) : File.GetLastWriteTimeUtc(kept);
                try { File.Delete(aside); } catch { }
                BlurQueue.LetGo(clip);
                if (File.Exists(clip)) Move(clip, aside);
                try { File.Move(kept, clip); }
                catch { if (File.Exists(aside)) File.Move(aside, clip); throw; }
                try { File.Delete(aside); } catch { }
                try { File.SetLastWriteTimeUtc(clip, when); } catch { }
                ClipNotes.Change(clip, x => { x.Original = ""; x.Edit = null; x.Draft = null; });
                RemoveIfEmpty(Path.GetDirectoryName(kept));
                return "";
            }
            catch (Exception ex) { Log.Write("Revert: " + ex.Message); return ex.Message; }
        }

        /// <summary>Keeps the edited clip and sends the recording it came from to the Recycle Bin.</summary>
        public static void FreeUp(string clip)
        {
            string o = ClipNotes.Get(clip).Original;
            if (o == "") return;
            try
            {
                if (File.Exists(o)) Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(o, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                // the marks were times in the recording: from now on they are times in this clip
                ClipNotes.Change(clip, n => { n.Marks = MarksIn(n); n.Original = ""; n.Edit = null; n.Draft = null; });
                RemoveIfEmpty(Path.GetDirectoryName(o));
            }
            catch (Exception ex) { Log.Write("Free up: " + ex.Message); }
        }

        /// <summary>A clip's marks as times in the clip as it plays (they are kept as times in the recording).</summary>
        public static List<ClipMark> MarksIn(ClipNote n) { return Moved(n.Marks, n.Original != "" ? n.Edit : null); }
        static List<ClipMark> Moved(List<ClipMark> marks, ClipEdit e)
        {
            if (e == null) return marks.ToList();
            return marks.Select(m => new ClipMark { T = e.ToEdited(m.T), Text = m.Text, Kind = m.Kind }).Where(m => m.T >= 0).ToList();
        }

        /// <summary>A new clip made from another: it gets the marks that are still in it, and the same collections.</summary>
        public static void CopyNotes(string from, string to, ClipEdit e)
        {
            var n = ClipNotes.Get(from);
            var marks = Moved(n.Marks, e);
            if (marks.Count > 0 || n.Collections.Count > 0) ClipNotes.Change(to, x => { x.Marks = marks; x.Collections = n.Collections.ToList(); });
            if (Recordings.Has(from)) Recordings.Set(to, true);
        }

        /// <summary>The untouched recordings kept for edited clips count too, for the storage limit and when a clip is deleted.</summary>
        public static long OriginalSize(string clip)
        {
            string o = ClipNotes.Get(clip).Original;
            try { return o != "" && File.Exists(o) ? new FileInfo(o).Length : 0; } catch { return 0; }
        }

        static void RemoveIfEmpty(string dir)
        {
            try { if (Path.GetFileName(dir) == HiddenFolder && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch { }
        }
    }
}
