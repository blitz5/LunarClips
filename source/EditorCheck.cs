using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Sovereign
{
    // Self-test: the clip editor, on a made-up video whose every picture says which one it is.
    static partial class SelfCheck
    {
        static string EdFf(string args) { string err; int c = Engine.Run(Paths.FFmpeg, "-hide_banner -loglevel error -y " + args, 120000, out err); return c == 0 ? "" : "(" + c + ") " + err.Trim(); }

        /// <summary>A video at 60 FPS where the left half's grey is the frame number mod 16 and the right half's the rest,
        /// with a mix, a game track (440 Hz, a click-free 2 kHz beep at 4.0 s) and a mic track (1 kHz).</summary>
        static string EditSample(string file, double seconds)
        {
            string s = seconds.ToString(CultureInfo.InvariantCulture);
            return EdFf("-f lavfi -i \"nullsrc=s=320x180:r=60:d=" + s + ",geq=lum='if(lt(X,160),16+14*mod(N,16),16+9*floor(N/16))':cb=128:cr=128,format=yuv420p\" "
                + "-f lavfi -i \"aevalsrc='0.1*sin(2*PI*440*t)+0.4*between(t,4,4.05)*sin(2*PI*2000*t)':s=48000:d=" + s + "\" -f lavfi -i \"aevalsrc='0.1*sin(2*PI*1000*t)':s=48000:d=" + s + "\" "
                + "-filter_complex \"[1:a]aformat=channel_layouts=stereo,asplit[g1][g2];[2:a]aformat=channel_layouts=stereo,asplit[m1][m2];[g1][m1]amix=2:normalize=0[mix]\" -map 0:v -map \"[mix]\" -map \"[g2]\" -map \"[m2]\" "
                + "-c:v libx264 -preset ultrafast -crf 12 -g 120 -c:a aac -b:a 192k -metadata:s:a:0 title=\"All audio\" -metadata:s:a:1 title=\"Game and desktop\" -metadata:s:a:2 title=\"Microphone\" \"" + file + "\"");
        }

        /// <summary>Which picture each frame of a video made from EditSample is.</summary>
        static List<int> EditFrames(string file)
        {
            string raw = file + ".gray";
            EdFf("-i \"" + file + "\" -an -fps_mode passthrough -vf \"scale=2:1:flags=area\" -pix_fmt gray -f rawvideo \"" + raw + "\"");
            var l = new List<int>();
            if (!File.Exists(raw)) return l;
            byte[] b = File.ReadAllBytes(raw);
            for (int i = 0; i + 1 < b.Length; i += 2) l.Add((int)Math.Round((Lum(b[i + 1]) - 16) / 9.0) * 16 + (int)Math.Round((Lum(b[i]) - 16) / 14.0));
            File.Delete(raw);
            return l;
        }
        static double Lum(byte full) { return 16 + full * 219.0 / 255; }   // back from 0..255 to video levels

        static float[] EditSound(string file, int track)
        {
            string raw = file + ".f32";
            EdFf("-i \"" + file + "\" -map 0:a:" + track + " -ac 1 -ar 48000 -f f32le \"" + raw + "\"");
            if (!File.Exists(raw)) return new float[0];
            byte[] b = File.ReadAllBytes(raw);
            File.Delete(raw);
            var f = new float[b.Length / 4];
            Buffer.BlockCopy(b, 0, f, 0, f.Length * 4);
            return f;
        }

        /// <summary>How strong one tone is between two times (its amplitude).</summary>
        static double Tone(float[] x, double hz, double a, double b)
        {
            int i0 = Math.Max(0, (int)(a * 48000)), i1 = Math.Min(x.Length, (int)(b * 48000));
            double c = 0, s = 0, w = 2 * Math.PI * hz / 48000;
            for (int i = i0; i < i1; i++) { c += x[i] * Math.Cos(w * i); s += x[i] * Math.Sin(w * i); }
            return i1 > i0 ? 2 * Math.Sqrt(c * c + s * s) / (i1 - i0) : 0;
        }

        /// <summary>When the 2 kHz beep starts, to about a millisecond.</summary>
        static double Beep(float[] x)
        {
            for (double t = 0; t < x.Length / 48000.0 - 0.004; t += 0.001) if (Tone(x, 2000, t, t + 0.004) > 0.2) return t + 0.002;
            return -1;
        }

        static string Hash(string f) { using (var m = MD5.Create()) using (var s = File.OpenRead(f)) return BitConverter.ToString(m.ComputeHash(s)).Replace("-", ""); }
        static string PacketHash(string f) { string o = f + ".md5"; EdFf("-i \"" + f + "\" -map 0:v -c copy -bsf:v h264_mp4toannexb -f md5 \"" + o + "\""); string s = File.Exists(o) ? File.ReadAllText(o).Trim() : "?"; try { File.Delete(o); } catch { } return s; }
        static string Runs(List<int> f)
        {
            var l = new List<string>();
            for (int i = 0; i < f.Count; ) { int j = i; while (j + 1 < f.Count && f[j + 1] == f[j] + 1) j++; l.Add(f[i] + "-" + f[j]); i = j + 1; }
            return string.Join(" ", l.Take(12)) + (l.Count > 12 ? " \u2026" : "");
        }

        // what the editor is working in: your own Sovereign may have a clip open too
        static string[] editing = new string[0];
        static string[] EditFolders() { string d = Path.Combine(Paths.Local, "edit"); return Directory.Exists(d) ? Directory.GetDirectories(d) : new string[0]; }

        static void EditorTest(Core core)
        {
            editing = EditFolders();
            // ---- the edit itself
            var e = ClipEdit.New(10, 60, 2);
            Check(e.Whole && !e.Split(0.02) && e.Split(4) && e.Split(6.004) && e.Parts.Count == 3 && e.Whole, "splitting changes nothing by itself, and not at the very edge");
            Check(e.Remove(1) && !e.Whole && Math.Abs(e.Kept - 8) < 1e-6, "cutting out the middle leaves " + e.Kept + " of 10 s");
            double a, b;
            Check(e.GapAt(5, out a, out b) && a == 4 && b == 6 && !e.GapAt(3, out a, out b), "the cut is known: 4 to 6 s");
            Check(e.Next(3) == 3 && e.Next(4.5) == 6 && e.Next(4) == 6 && e.Next(9.999) == -1, "playing jumps over it and stops at the end");
            Check(Math.Abs(e.ToEdited(7) - 5) < 1e-6 && e.ToEdited(5) == -1 && Math.Abs(e.FromEdited(5) - 7) < 1e-6, "times map to the edited clip and back");
            Check(e.MoveEnd(0, false, 9) == 6 && e.MoveEnd(0, false, 5.003) == 5 && e.MoveEnd(1, true, 1) == 5, "an edge stops at its neighbour, and lands on a whole picture");
            e.MoveEnd(1, true, 6);
            Check(e.BringBack(5.5) && e.Joined().Count == 1 && e.Whole, "bringing a cut back makes it whole again");
            Check(e.TrimTo(2, true) && e.TrimTo(8, false) && Math.Abs(e.Kept - 6) < 1e-6 && e.TrimTo(1, true) && Math.Abs(e.Kept - 7) < 1e-6, "I and O trim, and open up again");
            e.Lanes[0].Dots.Add(new ClipEdit.Dot { T = 1, Db = 0 }); e.Lanes[0].Dots.Add(new ClipEdit.Dot { T = 3, Db = -12 });
            Check(Math.Abs(ClipEdit.DbAt(e.Lanes[0], 2) + 6) < 1e-9 && ClipEdit.DbAt(e.Lanes[0], 9) == -12 && ClipEdit.Gain(new ClipEdit.Lane { Db = -48 }, 0) == 0, "volume runs straight between points, and the bottom is silent");
            var back = ClipEdit.FromJson(e.ToJson());
            Check(back.ToJson() == e.ToJson() && back.Sane(10, 2) && !back.Sane(5, 2) && !back.Sane(10, 3), "it keeps through saving, and one that doesn't fit the clip is refused");
            back.Lanes[0].Db = double.NaN;
            Check(!back.Sane(10, 2), "so is one with nonsense in it");
            var c = ClipEdit.New(10, 60, 0);
            c.SetShape("9:16", 1920, 1080); int[] px = c.CropPixels(1920, 1080);
            Check(px[0] == 608 && px[1] == 1080 && px[2] == 656 && px[3] == 0, "9:16 out of 1920\u00D71080: " + string.Join(", ", px));
            c.SetShape("16:9", 1920, 1080);
            Check(!c.Cropped, "16:9 of a 16:9 video isn't a crop");

            // ---- made for real, on the processor
            string d = Path.Combine(dir, "editor"), notesWas = ClipNotes.FileName, recWas = Recordings.FileName;
            if (Directory.Exists(d)) Directory.Delete(d, true);
            Directory.CreateDirectory(d);
            ClipNotes.FileName = Path.Combine(d, "clips.json");
            Recordings.FileName = Path.Combine(d, "recordings.txt");
            try
            {
                string clip = Path.Combine(d, "Game 2026-12-29 12-00-00.mp4"), err = EditSample(clip, 6);
                var info = MediaTools.Probe(clip);
                var snd = EditRender.SoundsOf(info);
                Check(err == "" && info.Audio.Count == 3 && Math.Abs(info.Fps - 60) < 0.01, "a made-up clip: 6 s, 60 FPS, 3 sound tracks " + err);
                Check(string.Join("|", snd.Names) == "Game and desktop|Microphone" && snd.HasMix && snd.MixDefaults.All(m => m), "its sounds in the editor: " + string.Join(", ", snd.Names) + " (the mix is made from them)");
                Check(Runs(EditFrames(clip)) == "0-359", "and every picture can be told apart: " + Runs(EditFrames(clip)));
                Check(EditRender.Args(clip, info, ClipEdit.New(info.Duration, 60, 2), "x", 1, "mp4", "x") == null, "no change, nothing to make");

                var ed = ClipEdit.New(info.Duration, 60, 2);
                ed.TrimTo(0.5, true); ed.TrimTo(5, false); ed.Split(1.5); ed.Split(2.5); ed.Remove(1);
                string made = Path.Combine(d, "cut.mp4");
                err = EditRender.Make(clip, info, ed, "", 192, made);
                string runs = Runs(EditFrames(made));
                Check(err == "" && runs == "30-89 150-299", "a cut in the middle and both ends trimmed, exact to the picture: " + runs + " " + err);
                var i2 = MediaTools.Probe(made);
                double beep = Beep(EditSound(made, 1));
                Check(Math.Abs(beep - 2.5) < 0.012 && Math.Abs(i2.Duration - 3.5) < 0.06, "the sound moves with it: a beep at 4 s is now at " + F(beep) + " s of " + F(i2.Duration));
                Check(i2.Audio.Count == 3 && string.Join("|", i2.AudioTitles) == "All audio|Game and desktop|Microphone", "all three tracks are still there, with their names");

                // five parts, to be sure the sums add up
                var many = ClipEdit.New(info.Duration, 60, 2);
                foreach (double t in new[] { 0.5, 1.0, 1.75, 2.0, 3.1, 3.6, 4.5, 5.25 }) many.Split(t);
                foreach (int k in new[] { 7, 5, 3, 1 }) many.Remove(k);
                err = EditRender.Make(clip, info, many, "", 192, made);
                runs = Runs(EditFrames(made));
                Check(err == "" && runs == "0-29 60-104 120-185 216-269 315-359", "four cuts: " + runs + " " + err);

                // ---- volumes
                ed = ClipEdit.New(info.Duration, 60, 2);
                ed.Lanes[0].Db = 6; ed.Lanes[1].Muted = true;
                made = Path.Combine(d, "loud.mp4");
                err = EditRender.Make(clip, info, ed, "", 192, made);
                var mix = EditSound(made, 0);
                double g = Tone(mix, 440, 1, 3), m1 = Tone(mix, 1000, 1, 3);
                Check(err == "" && Math.Abs(g - 0.1995) < 0.01 && m1 < 0.001, "game +6 dB and the mic muted: 440 Hz is " + F(g) + " (it was 0.1), 1 kHz " + F(m1) + " " + err);
                Check(PacketHash(made) == PacketHash(clip), "only the sound was made again: the picture is copied, bit for bit");
                ed.Lanes[0].Db = 0; ed.Lanes[1].Muted = false;
                ed.Lanes[1].InMix = false;
                EditRender.Make(clip, info, ed, "", 192, made);
                Check(Tone(EditSound(made, 0), 1000, 1, 3) < 0.001 && Tone(EditSound(made, 2), 1000, 1, 3) > 0.09, "left out of the mix, the mic is still whole on its own track");
                ed.Lanes[1].InMix = true;
                ed.Lanes[1].Dots.Add(new ClipEdit.Dot { T = 1, Db = 0 }); ed.Lanes[1].Dots.Add(new ClipEdit.Dot { T = 3, Db = -20 }); ed.Lanes[1].Dots.Add(new ClipEdit.Dot { T = 4, Db = -20 }); ed.Lanes[1].Dots.Add(new ClipEdit.Dot { T = 4.2, Db = 6 });
                err = EditRender.Make(clip, info, ed, "", 192, made);
                var mic = EditSound(made, 2);
                double v0 = Tone(mic, 1000, 0.3, 0.8), v2 = Tone(mic, 1000, 1.98, 2.02), v3 = Tone(mic, 1000, 3.2, 3.8), v5 = Tone(mic, 1000, 4.5, 5.5);
                Check(err == "" && Near(v0, 0.1) && Near(v2, 0.0316) && Near(v3, 0.01) && Near(v5, 0.1995), "volume drawn over time: " + F(v0) + ", " + F(v2) + ", " + F(v3) + ", " + F(v5) + " " + err);
                // and with a trim in front, the points stay where they were drawn
                ed.TrimTo(2, true);
                EditRender.Make(clip, info, ed, "", 192, made);
                mic = EditSound(made, 2);
                Check(Near(Tone(mic, 1000, 1.2, 1.8), 0.01) && Near(Tone(mic, 1000, 2.5, 3.5), 0.1995), "and it stays with the picture when the start is trimmed");

                // ---- crop and smaller copies
                ed = ClipEdit.New(info.Duration, 60, 2);
                ed.SetShape("1:1", info.W, info.H);
                err = EditRender.Make(clip, info, ed, "", 192, made);
                i2 = MediaTools.Probe(made);
                Check(err == "" && i2.W == 180 && i2.H == 180, "cropped to a square: " + i2.W + "\u00D7" + i2.H + " " + err);
                ed = ClipEdit.New(info.Duration, 60, 2);
                err = EditRender.Make(clip, info, ed, "", 192, made, 90, 30);
                i2 = MediaTools.Probe(made);
                Check(err == "" && i2.H == 90 && i2.W == 160 && Math.Abs(i2.Fps - 30) < 0.01, "a smaller copy: " + i2.W + "\u00D7" + i2.H + " at " + i2.Fps + " FPS " + err);

                // ---- saving in the clip's place, and going back
                foreach (string f in Directory.GetFiles(d, "*.mp4")) if (f != clip) File.Delete(f);
                string was = Hash(clip);
                var when = new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
                File.SetLastWriteTimeUtc(clip, when);
                ClipNotes.Change(clip, n => { n.Marks.Add(new ClipMark { T = 1, Text = "gone" }); n.Marks.Add(new ClipMark { T = 4, Text = "beep" }); });
                ed = ClipEdit.New(info.Duration, 60, 2);
                ed.TrimTo(3, true);
                err = EditRender.Apply(clip, info, ed, "", 192);
                var note = ClipNotes.Get(clip);
                Check(err == "" && Runs(EditFrames(clip)) == "180-359" && note.Original != "" && Hash(note.Original) == was, "saved: the clip is the edit now, and the recording is kept, untouched " + err);
                Check(File.GetLastWriteTimeUtc(clip) == when && Library.Scan(d).Count == 1 && (new DirectoryInfo(Path.Combine(d, EditRender.HiddenFolder)).Attributes & FileAttributes.Hidden) != 0, "it keeps its date, and the recording doesn't show up as another clip");
                var marks = EditRender.MarksIn(note);
                Check(marks.Count == 1 && marks[0].Text == "beep" && Math.Abs(marks[0].T - 1) < 1e-6, "marks move with it, and one that was cut out is left out");
                Check(EditRender.OriginalSize(clip) == new FileInfo(note.Original).Length, "the storage limit counts it");
                string why, renamed = core.RenameClip(clip, "My best one", out why);
                Check(renamed != null && ClipNotes.Get(renamed).Original == note.Original && ClipNotes.Get(clip).Empty, "a rename takes its edit and marks along");
                clip = renamed;
                ed = ClipNotes.Get(clip).Edit.Clone();
                ed.TrimTo(1, true);
                err = EditRender.Apply(clip, info, ed, "", 192);
                Check(err == "" && Runs(EditFrames(clip)) == "60-359" && Directory.GetFiles(Path.Combine(d, EditRender.HiddenFolder)).Length == 1, "edited again: made from the recording, so cut parts come back and nothing gets worse");
                err = EditRender.Revert(clip);
                Check(err == "" && Hash(clip) == was && !Directory.Exists(Path.Combine(d, EditRender.HiddenFolder)) && ClipNotes.Get(clip).Original == "" && ClipNotes.Get(clip).Marks.Count == 2, "put back: the same file as before, byte for byte " + err);
                using (File.Open(clip, FileMode.Open, FileAccess.Read, FileShare.Read)) err = EditRender.Apply(clip, info, ed, "", 192);
                Check(err != "" && Hash(clip) == was && ClipNotes.Get(clip).Original == "", "if another program holds the clip, nothing is lost: " + err);

                // notes on disk
                ClipNotes.Put(clip, "Best", true); ClipNotes.Put(clip, "Funny", true);
                ClipNotes.FileName = ClipNotes.FileName;   // read it again
                Check(string.Join(",", ClipNotes.Collections()) == "Best,Funny" && ClipNotes.In(clip, "best") && ClipNotes.Get(clip).Marks.Count == 2, "marks and collections are kept");
                ClipNotes.RenameCollection("Funny", "Fails"); ClipNotes.RenameCollection("Best", null);
                Check(string.Join(",", ClipNotes.Collections()) == "Fails", "a collection can be renamed or taken away, the clips stay");
                File.WriteAllText(ClipNotes.FileName, "{ broken");
                ClipNotes.FileName = ClipNotes.FileName;
                Check(ClipNotes.Get(clip).Empty && File.Exists(ClipNotes.FileName + ".bad"), "a damaged file isn't written over: it is set aside");
                File.Delete(ClipNotes.FileName); ClipNotes.FileName = ClipNotes.FileName;

                // ---- what you hear in the editor
                foreach (bool small in new[] { false, true })
                {
                    var mp = new MixPlayer(Path.Combine(d, "mix"));
                    var ready = new ManualResetEvent(false);
                    mp.Load(clip, snd.Streams, small, () => ready.Set());
                    bool ok = ready.WaitOne(20000) && mp.Ready;
                    ed = ClipEdit.New(info.Duration, 60, 2);
                    ed.Lanes[0].Db = 6; ed.Lanes[1].Dots.Add(new ClipEdit.Dot { T = 1, Db = -48 }); ed.Lanes[1].Dots.Add(new ClipEdit.Dot { T = 3, Db = 0 });
                    mp.Edit = ed;
                    var buf = new float[48000 * 2];
                    // 50 ms at a time, whole waves of both tones; one channel of a mono sound spread over two is 3 dB down
                    Func<double, double, double> hear = (t, hz) => { mp.Mix((long)(t * 48000), 2400, buf); var part = new float[2400]; for (int i = 0; i < 2400; i++) part[i] = buf[i * 2]; return Tone(part, hz, 0, 0.05) * Math.Sqrt(2); };
                    double h1 = hear(2, 440), h2 = hear(0.5, 1000), h3 = hear(3.5, 1000);
                    Check(ok && Near(h1, 0.1995) && h2 < 0.002 && Near(h3, 0.1) && mp.Peaks.Length == 2 && Math.Abs(mp.Peaks[0].Length - 1200) < 12, (small ? "a long clip's smaller sound plays the same: " : "the live mix follows the volumes: ") + F(h1) + ", " + F(h2) + ", " + F(h3) + ", " + mp.Peaks[0].Length + " wave points");
                    mp.Dispose();
                    Check(!Directory.Exists(Path.Combine(d, "mix")), "and its temporary files are gone");
                }

                EditorWindowTest(core, clip, info, d);
            }
            finally { ClipNotes.FileName = notesWas; Recordings.FileName = recWas; }
        }

        static bool Near(double v, double want) { return Math.Abs(v - want) < want * 0.12 + 0.0005; }

        static void Pump(double seconds) { var sw = Stopwatch.StartNew(); while (sw.Elapsed.TotalSeconds < seconds) { Ui(() => { }); Thread.Sleep(15); } }

        static void Picture(FrameworkElement el, string file)
        {
            el.UpdateLayout();
            var rtb = new RenderTargetBitmap((int)el.ActualWidth, (int)el.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(el);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (var f = File.Create(Path.Combine(dir, file))) enc.Save(f);
        }

        static void EditorWindowTest(Core core, string clip, MediaInfo info, string d)
        {
            EditorPane pane = null; Window w = null;
            Ui(() =>
            {
                pane = new EditorPane(core, Library.Item(clip));
                w = new Window { Width = 1180, Height = 780, Left = -30000, Top = 0, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, WindowStyle = WindowStyle.None, Background = UI.Hex("#0A0E16"), Content = pane };
                w.Show();
                pane.Close = pane.Shut;
                pane.Open();
            });
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < 15 && !(pane.Loaded2 && pane.Mix != null && pane.Mix.Ready)) Pump(0.05);
            Pump(0.8);
            string first = "";
            try
            {
                Ui(() =>
                {
                    w.UpdateLayout();
                    var L = pane.Line;
                    Check(pane.Loaded2 && pane.Mix.Ready && L.ActualWidth > 600, "the editor opens in " + F(sw.Elapsed.TotalSeconds) + " s, with the sound ready");
                    first = pane.Now.ToJson();
                    Func<double, double, Point> at = (t, y) => new Point(L.X(t), y);
                    double v = EditTimeline.RulerH + EditTimeline.VideoH / 2;
                    // S, click the middle part, Delete
                    pane.SeekTo(2); pane.Press(Key.S, ModifierKeys.None);
                    pane.SeekTo(4); pane.Press(Key.S, ModifierKeys.None);
                    L.Down(at(3, v), 1); L.Up();
                    Check(pane.Now.Parts.Count == 3 && L.Part == 1, "S splits at the line, a click picks a part");
                    pane.Press(Key.Delete, ModifierKeys.None);
                    Check(pane.Now.Parts.Count == 2 && Math.Abs(pane.Now.Kept - 4) < 0.05, "Delete cuts it out: " + F(pane.Now.Kept) + " s left");
                    pane.Press(Key.Z, ModifierKeys.Control); bool u = pane.Now.Parts.Count == 3;
                    pane.Press(Key.Y, ModifierKeys.Control);
                    Check(u && pane.Now.Parts.Count == 2, "undo and redo");
                    // drag the cut's left edge from 2 to 1.5, then bring the cut back with a double-click
                    L.Down(at(2, v), 1); L.MoveTo(at(1.7, v)); L.MoveTo(at(1.5, v)); L.Up();
                    Check(Math.Abs(pane.Now.Parts[0].B - 1.5) < 0.02, "dragging an edge cuts more out: to " + F(pane.Now.Parts[0].B));
                    pane.Press(Key.Z, ModifierKeys.Control);
                    Check(Math.Abs(pane.Now.Parts[0].B - 2) < 0.02, "one undo takes the whole drag back");
                    L.Down(at(3, v), 1); L.Up(); L.Down(at(3, v), 2); L.Up();
                    Check(Math.Abs(pane.Now.Kept - pane.Now.Duration) < 0.01, "a double-click brings a cut back");
                    // pull a split open
                    L.Down(at(4, v), 1); L.MoveTo(at(4.3, v)); L.MoveTo(at(4.5, v)); L.Up();
                    Check(pane.Now.Parts.Count == 3 && Math.Abs(pane.Now.Parts[2].A - 4.5) < 0.02 && Math.Abs(pane.Now.Parts[1].B - 4) < 0.02, "pulling a split open to the right cuts out 4 to " + F(pane.Now.Parts[2].A));
                    // volume: the whole line, then a point
                    double y0 = EditTimeline.DbY(1, 0), yd = EditTimeline.DbY(1, -10);
                    L.Down(at(1, y0), 1); L.MoveTo(at(1, y0 + 4)); L.MoveTo(at(1, yd)); L.Up();
                    Check(Math.Abs(pane.Now.Lanes[1].Db + 10) < 0.6, "dragging the volume line: the mic at " + pane.Now.Lanes[1].Db + " dB");
                    L.Down(at(3, yd), 1); L.Up(); L.Down(at(3, yd), 2); L.MoveTo(at(3.5, EditTimeline.DbY(1, -30))); L.Up();
                    L.Down(at(1, EditTimeline.DbY(1, pane.Now.Lanes[1].Db + pane.Now.Lanes[1].Dots[0].Db)), 2); L.MoveTo(at(1.5, y0)); L.Up();
                    Check(pane.Now.Lanes[1].Dots.Count == 2 && pane.Now.Lanes[1].Dots[0].T < pane.Now.Lanes[1].Dots[1].T && Math.Abs(ClipEdit.DbAt(pane.Now.Lanes[1], 1.5)) < 0.6 && Math.Abs(ClipEdit.DbAt(pane.Now.Lanes[1], 3.5) + 30) < 1, "double-clicking it adds points to drag: " + F(ClipEdit.DbAt(pane.Now.Lanes[1], 1.5)) + " and " + F(ClipEdit.DbAt(pane.Now.Lanes[1], 3.5)) + " dB");
                    pane.SetShape("9:16");
                    var box = pane.Crop; var p = box.Picture;
                    double x0 = pane.Now.CropX;
                    box.Down(new Point(p.X + p.Width / 2, p.Y + p.Height / 2)); box.MoveTo(new Point(p.X + p.Width / 2 + 20, p.Y + p.Height / 2)); box.MoveTo(new Point(p.X + p.Width * 2, p.Y + p.Height / 2));
                    Check(pane.Now.CropX > x0 && Math.Abs(pane.Now.CropX + pane.Now.CropW - 1) < 0.001, "the crop drags, and stops at the edge");
                    pane.Press(Key.B, ModifierKeys.None); pane.SeekTo(1); pane.Press(Key.B, ModifierKeys.None);
                    Check(ClipNotes.Get(clip).Marks.Count == 2, "B marks a moment, kept at once");
                    pane.SeekTo(0.5); pane.Press(Key.Right, ModifierKeys.Control);
                    Check(Math.Abs(L.At - 1) < 0.001, "Ctrl+Right goes to it");
                    pane.Press(Key.OemPeriod, ModifierKeys.None);
                    Check(Math.Abs(L.At - 61 / 60.0) < 0.001, "one frame on is one frame of the clip: " + F(L.At));
                    L.Part = 1; L.InvalidateVisual();
                });
                Pump(0.6);
                Ui(() => Picture(pane, "editor.png"));

                // playing over the cut (its sound goes to your speakers: soft test tones)
                Ui(() => { pane.Mix.Volume = 0.05f; pane.SeekTo(3.4); pane.TogglePlay(); });
                var seen = new List<double>();
                sw.Restart();
                var clocks = new List<string>();
                while (sw.Elapsed.TotalSeconds < 2.6) { Ui(() => { seen.Add(pane.Line.At); if (seen.Count % 8 == 1) clocks.Add(pane.Clocks); }); Thread.Sleep(15); }
                Say("  the picture's clock: " + string.Join(" ", clocks));
                Ui(() => { if (pane.Playing) pane.TogglePlay(); });
                Check(seen.Any(t => t > 3.7 && t < 4.02) && seen.Last() > 4.6 && !seen.Any(t => t > 4.06 && t < 4.44), "playing skips the cut: it went from " + F(seen.Where(t => t < 4.2).DefaultIfEmpty(-1).Max()) + " to " + F(seen.Where(t => t > 4.2).DefaultIfEmpty(-1).Min()) + " and on to " + F(seen.Last()));

                // closed without saving: it's still there next time
                Ui(() => { string now = pane.Now.ToJson(); pane.Shut(); Check(ClipNotes.Get(clip).Draft != null && ClipNotes.Get(clip).Draft.ToJson() == now, "closing without saving keeps what you did for next time"); });
            }
            finally { Ui(() => { pane.Shut(); w.Close(); }); }

            // the player, with speed, marks and Edit
            MainWindow win = null;
            Ui(() => { win = new MainWindow(core) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, Width = 1180, Height = 760, ShowActivated = false, ShowInTaskbar = false }; win.Show(); win.OpenPlayer(Library.Item(clip)); });
            Pump(1.2);
            Ui(() => Picture((FrameworkElement)win.Content, "player.png"));
            Ui(() => win.OpenEditor(Library.Item(clip)));
            Pump(1.5);
            Ui(() => { Check(win.Editor != null && win.Editor.Loaded2 && win.Editor.Now.Parts.Count == 3, "opened again from the player, the unsaved changes are back"); Picture((FrameworkElement)win.Content, "editor-window.png"); win.CloseOverlay(); Check(win.Editor == null, "and it closes"); win.Close(); });
            Pump(0.5);
            Check(EditFolders().Except(editing).Count() == 0, "no temporary files left behind");
        }
    }
}
