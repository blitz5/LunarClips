using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Sovereign
{
    /// <summary>The clip editor: cut parts out, crop, and set how loud each sound is. The recording itself is never changed.</summary>
    sealed class EditorPane : Grid
    {
        readonly Core core;
        readonly ClipItem clip;
        internal readonly string Src;              // the untouched recording
        internal MediaInfo Info = new MediaInfo();
        internal EditRender.Sounds Sounds = new EditRender.Sounds();
        internal ClipEdit Now;                     // the edit on screen
        string saved = "";                         // and the one the clip on disk has
        readonly List<string> undo = new List<string>(), redo = new List<string>();
        readonly EditTimeline line = new EditTimeline();
        readonly CropBox crop = new CropBox();
        internal MixPlayer Mix;
        MediaElement media;
        DispatcherTimer timer;
        readonly string temp = Path.Combine(Paths.Local, "edit", Guid.NewGuid().ToString("N").Substring(0, 12));
        bool playing, gone, pictureFails, holdResume;
        double waitFor = -1;                       // playing jumped here: the sound starts once the picture moves again
        DateTime waitSince;

        public Action Close;                       // closes the overlay it is in
        public Action Done;                        // something was saved: the list needs a refresh
        internal bool Loaded2 { get { return Now != null; } }
        internal EditTimeline Line { get { return line; } }
        internal CropBox Crop { get { return crop; } }

        TextBlock time, kept, playGlyph, status;
        Button undoBtn, redoBtn, delBtn, saveBtn, newBtn, moreBtn, shareBtn;
        StackPanel lanes;
        Border meterL, meterR;
        ContentControl shapes;
        Grid stage, bottom;

        public EditorPane(Core core, ClipItem c)
        {
            this.core = core;
            clip = c;
            Src = EditRender.SourceOf(c.Path);
            Build();
        }

        // ------------------------------------------------------------ the window
        Button Tool(string glyph, string text, string tip, Action click)
        {
            var b = UI.Btn(text, "GhostBtn", click, glyph);
            b.Padding = new Thickness(text == null ? 8 : 10, 7, text == null ? 8 : 12, 7);
            b.ToolTip = tip;
            b.Focusable = false;   // space plays, it doesn't press the last button again
            return b;
        }

        void Build()
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var headRow = new Grid { Margin = new Thickness(22, 14, 14, 12) };
            var title = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            title.Children.Add(new TextBlock { Text = "Edit", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush") });
            title.Children.Add(new TextBlock { Text = Lang.Own(clip.Name), FontSize = 13, Foreground = UI.B("DimBrush"), Margin = new Thickness(12, 2, 0, 0), MaxWidth = 420, TextTrimming = TextTrimming.CharacterEllipsis });
            headRow.Children.Add(title);
            undoBtn = Tool("\uE7A7", null, "Undo (Ctrl+Z)", Undo);
            redoBtn = Tool("\uE7A6", null, "Redo (Ctrl+Y)", Redo);
            shareBtn = UI.Btn("Copy for Discord", "Btn", () => Save(Out.Discord, 0, 0), "\uE72D");
            shareBtn.ToolTip = "Puts what you see here on the clipboard, under " + core.S.ShareLimitMB + " MB";
            newBtn = UI.Btn("Save as new clip", "Btn", NewMenu, "\uE78B");
            newBtn.ToolTip = "Makes another clip and leaves this one as it is";
            saveBtn = UI.Btn("Save", "PrimaryBtn", () => Save(Out.Replace, 0, 0), "\uE74E");
            saveBtn.ToolTip = "Saves your edit to this clip (Ctrl+S). The recording is kept, so you can change it or go back any time.";
            moreBtn = Tool("\uE712", null, "More", MoreMenu);
            var keys = Tool("\uE897", null, "Shortcuts (?)", null);
            keys.Click += (s, e) => MainWindow.ShowKeys(keys, Shortcuts);
            var x = Tool("\uE711", null, "Close (Esc). What you did here is kept for next time.", () => { if (Close != null) Close(); });
            foreach (var b in new[] { shareBtn, newBtn, saveBtn }) { b.Padding = new Thickness(12, 7, 14, 7); b.Focusable = false; }
            var right = UI.HStack(undoBtn, redoBtn, shareBtn, newBtn, saveBtn, moreBtn, keys, x);
            right.HorizontalAlignment = HorizontalAlignment.Right;
            headRow.Children.Add(right);
            Children.Add(headRow);

            stage = new Grid { Background = Brushes.Black, Margin = new Thickness(14, 0, 14, 0), MinHeight = 160 };
            stage.SizeChanged += (s, e) => { stage.Clip = new RectangleGeometry(new Rect(0, 0, stage.ActualWidth, stage.ActualHeight), 10, 10); crop.InvalidateVisual(); };
            Grid.SetRow(stage, 1);
            Children.Add(stage);
            status = UI.T("Opening\u2026", "Dim");
            status.HorizontalAlignment = HorizontalAlignment.Center; status.VerticalAlignment = VerticalAlignment.Center; status.TextAlignment = TextAlignment.Center; status.MaxWidth = 460;

            bottom = new Grid { Margin = new Thickness(18, 10, 18, 16), IsEnabled = false };
            bottom.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            bottom.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(bottom, 2);
            Children.Add(bottom);

            // ---- play, step, split, delete; the crop's shape on the right
            var bar = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            playGlyph = UI.Glyph("\uE768", 15);
            var play = new Button { Style = UI.S("PrimaryBtn"), Content = playGlyph, Width = 40, Height = 40, Padding = new Thickness(0), Focusable = false, ToolTip = "Play or pause (space)" };
            play.Click += (s, e) => TogglePlay();
            time = new TextBlock { FontSize = 12.5, Foreground = UI.B("DimBrush"), VerticalAlignment = VerticalAlignment.Center, MinWidth = 150, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI") };
            var split = Tool("\uE8C6", "Split", "Splits the clip at the line (S)", () => Split());
            delBtn = Tool("\uE74D", "Cut out", "Cuts out the part you clicked (Delete). Double-click it to bring it back.", () => DeletePicked());
            var left = UI.HStack(play, Tool("\uE892", null, "One frame back (,)", () => Step(-1)), Tool("\uE893", null, "One frame on (.)", () => Step(1)), time, split, delBtn,
                Tool(null, "Start here", "Cuts out everything before the line (I)", () => TrimTo(true)), Tool(null, "End here", "Cuts out everything after the line (O)", () => TrimTo(false)));
            left.HorizontalAlignment = HorizontalAlignment.Left;
            bar.Children.Add(left);
            shapes = new ContentControl { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Focusable = false };
            bar.Children.Add(shapes);
            bottom.Children.Add(bar);

            // ---- the timeline, with each sound's name and buttons beside it
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(168) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetRow(g, 1);
            lanes = new StackPanel();
            g.Children.Add(lanes);
            Grid.SetColumn(line, 1);
            g.Children.Add(line);
            bottom.Children.Add(g);
            line.Accent = Color.FromRgb(0xF4, 0xF4, 0xF6);
            line.Before = Remember;
            line.Changed = () => Refresh(false);
            line.Seek = t => SeekTo(t);
            line.Scrubbing = on =>
            {
                if (on) { holdResume = playing; if (playing) TogglePlay(); }
                else { if (holdResume && !playing) TogglePlay(); holdResume = false; Refresh(false); }
            };
            crop.Before = Remember;
            crop.Changed = () => Refresh(false);
        }

        internal static readonly string[][] Shortcuts =
        {
            new[] { "Space", "Play or pause" }, new[] { ",  and  .", "One frame back or on" }, new[] { "\u2190  and  \u2192", "Five seconds back or on" }, new[] { "Home  and  End", "The start or the end" },
            new[] { "S", "Split at the line" }, new[] { "Delete", "Cut out the part you clicked (or remove a volume point)" }, new[] { "Double-click a cut", "Bring it back" },
            new[] { "I  and  O", "Start or end the clip at the line" }, new[] { "B", "Mark this moment" }, new[] { "Ctrl + \u2190  and  \u2192", "The mark or cut before or after" },
            new[] { "Ctrl + Z  and  Y", "Undo and redo" }, new[] { "Ctrl + S", "Save" }, new[] { "Mouse wheel", "Zoom the timeline (Shift: move along it)" }, new[] { "Yellow line", "Drag for louder or quieter, double-click for a point" }
        };

        // ------------------------------------------------------------ opening
        public void Open()
        {
            CleanOld();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var info = MediaTools.Probe(Src);
                Dispatcher.BeginInvoke(new Action(() => { if (!gone) Start(info); }));
            });
        }

        static void CleanOld()
        {
            try
            {
                string dir = Path.Combine(Paths.Local, "edit");
                if (Directory.Exists(dir)) foreach (string d in Directory.GetDirectories(dir)) if (DateTime.Now - Directory.GetCreationTime(d) > TimeSpan.FromHours(12)) try { Directory.Delete(d, true); } catch { }
            }
            catch { }
        }

        internal void Start(MediaInfo info)
        {
            Info = info;
            if (!info.HasVideo || info.Duration <= 0) { stage.Children.Add(status); status.Text = "Sovereign couldn't read this clip."; return; }
            Sounds = EditRender.SoundsOf(info);
            var note = ClipNotes.Get(clip.Path);
            Now = Fresh();
            if (note.Edit != null && Src != clip.Path && note.Edit.Sane(info.Duration, Now.Lanes.Count)) Now = Take(note.Edit);
            saved = Now.ToJson();
            if (note.Draft != null && note.Draft.Sane(info.Duration, Now.Lanes.Count))
            {
                undo.Add(saved);
                Now = Take(note.Draft);
                Say("What you did last time is still here. Ctrl+Z goes back to the saved clip.");
            }
            line.Marks = note.Marks.ToList();
            line.Edit = crop.Edit = Now;
            crop.VideoW = info.W; crop.VideoH = info.H;

            media = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, ScrubbingEnabled = true, Stretch = Stretch.Uniform, Volume = 0.85, Source = new Uri(Src) };
            media.MouseLeftButtonUp += (s, e) => TogglePlay();
            media.MediaFailed += (s, e) =>
            {
                pictureFails = true;
                Log.Write("Editor: " + (e.ErrorException != null ? e.ErrorException.Message : "can't play this"));
                status.Text = "Windows can't show this video here (HEVC and AV1 need a free add-on from the Microsoft Store). Cuts, sound and saving still work.";
                if (!stage.Children.Contains(status)) stage.Children.Add(status);
            };
            stage.Children.Add(media);
            stage.Children.Add(crop);
            media.Play(); media.Pause();
            Mix = new MixPlayer(temp) { Edit = Now.Clone() };
            Mix.Load(Src, Sounds.Streams, info.Duration > 15 * 60, () => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (gone) return;
                line.Peaks = Mix.Peaks;
                line.InvalidateVisual();
                media.IsMuted = Mix.Ready;
                if (playing) Mix.Play(line.At);
            })));
            LoadStrip();
            bottom.IsEnabled = true;
            line.ShowAll();
            line.InvalidateMeasure();
            Refresh(true);
            SeekTo(Now.Parts[0].A);
            timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
            timer.Tick += (s, e) => Tick();
            timer.Start();
        }

        ClipEdit Fresh()
        {
            var e = ClipEdit.New(Info.Duration, Info.Fps, Sounds.Streams.Count);
            for (int i = 0; i < e.Lanes.Count; i++) e.Lanes[i].InMix = Sounds.MixDefaults[i];
            return e;
        }
        ClipEdit Take(ClipEdit e) { e = e.Clone(); e.Duration = Info.Duration; e.Fps = Info.Fps > 0 ? Info.Fps : 60; return e; }

        void LoadStrip()
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    Directory.CreateDirectory(temp);
                    string jpg = Path.Combine(temp, "strip.jpg"), err;
                    const int n = 16;
                    Engine.Run(Paths.FFmpeg, "-hide_banner -loglevel error -y -skip_frame nokey -i \"" + Src + "\" -an -vf \"fps=" + (n / Math.Max(0.5, Info.Duration)).ToString("0.######", CultureInfo.InvariantCulture) + ",scale=96:54:force_original_aspect_ratio=increase,crop=96:54,tile=" + n + "x1\" -frames:v 1 -q:v 5 \"" + jpg + "\"", 60000, out err);
                    var img = File.Exists(jpg) ? UI.LoadImage(jpg, 0) : null;
                    Dispatcher.BeginInvoke(new Action(() => { if (!gone && img != null) { line.Strip = img; line.InvalidateVisual(); } }));
                }
                catch (Exception ex) { Log.Write("Editor pictures: " + ex.Message); }
            });
        }

        public void Shut()
        {
            if (gone) return;
            gone = true;
            if (timer != null) timer.Stop();
            if (Now != null) KeepDraft();
            if (Mix != null) Mix.Dispose();
            try { if (media != null) { media.Stop(); media.Close(); media.Source = null; } } catch { }
            ThreadPool.QueueUserWorkItem(_ => { for (int i = 0; i < 10 && Directory.Exists(temp); i++) { try { Directory.Delete(temp, true); } catch { Thread.Sleep(200); } } });
        }

        void KeepDraft()
        {
            string j = Now.ToJson();
            if (j == saved) { if (ClipNotes.Get(clip.Path).Draft != null) ClipNotes.Change(clip.Path, n => n.Draft = null); }
            else ClipNotes.Change(clip.Path, n => n.Draft = Now.Clone());
        }

        // ------------------------------------------------------------ playing
        void Tick()
        {
            if (playing && media != null)
            {
                double pos = media.Position.TotalSeconds;
                if (waitFor >= 0)
                {
                    // after a jump the player takes a moment: hold the line and the sound until the picture runs again
                    if (pos > waitFor + 0.005 && pos < waitFor + 1.5) { waitFor = -1; if (Mix != null) Mix.Play(pos); }
                    else if (DateTime.UtcNow - waitSince > TimeSpan.FromSeconds(2)) { waitFor = -1; if (Mix != null) Mix.Play(pos); }
                    else pos = waitFor;
                }
                else
                {
                    double next = Now.Next(pos);
                    if (next < 0) { TogglePlay(); SeekTo(Now.Parts[Now.Parts.Count - 1].B - 0.5 / Now.Fps); return; }
                    if (next > pos + 0.5 / Now.Fps) { Jump(next); pos = next; }
                    else if (Mix != null) Mix.Follow(pos);
                }
                line.At = pos;
                ShowTime();
            }
            if (Mix != null)
            {
                float l, r;
                Mix.TakePeak(out l, out r);
                if (meterL != null) { meterL.Width = 130 * Math.Min(1, Math.Sqrt(l)); meterR.Width = 130 * Math.Min(1, Math.Sqrt(r)); }
            }
        }

        void Jump(double t)
        {
            waitFor = t; waitSince = DateTime.UtcNow;
            if (Mix != null) Mix.Pause();
            media.Position = TimeSpan.FromSeconds(t);
        }

        internal bool Playing { get { return playing; } }
        internal string Clocks { get { return media.Position.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture) + (waitFor >= 0 ? "w" : ""); } }

        public void TogglePlay()
        {
            if (Now == null || pictureFails) return;
            if (playing)
            {
                playing = false; waitFor = -1;
                media.Pause();
                if (Mix != null) Mix.Pause();
            }
            else
            {
                double t = Now.Next(line.At);
                if (t < 0 || t > Now.Parts[Now.Parts.Count - 1].B - 1.5 / Now.Fps) t = Now.Parts[0].A;   // at the end: again from the start
                playing = true;
                media.Play();   // first: a jump made while it stands still is lost when it starts
                Jump(t);
            }
            playGlyph.Text = playing ? "\uE769" : "\uE768";
        }

        internal void SeekTo(double t)
        {
            if (Now == null) return;
            t = Math.Max(0, Math.Min(Now.Duration - 0.5 / Now.Fps, t));
            // the middle of a frame, so rounding never shows the one before it
            double frame = Math.Floor(t * Now.Fps + 1e-4);
            line.At = playing ? t : Math.Min(Now.Duration, frame / Now.Fps);
            if (playing) Jump(t); else if (media != null) media.Position = TimeSpan.FromSeconds((frame + 0.5) / Now.Fps);
            ShowTime();
        }

        public void Step(int frames) { if (playing) TogglePlay(); SeekTo((Math.Round(line.At * Now.Fps) + frames) / Now.Fps); }

        void ShowTime()
        {
            double t = line.At;
            time.Text = (int)(t / 60) + ":" + ((int)(t % 60)).ToString("00") + "." + ((int)(t * 100 % 100)).ToString("00") + "   frame " + Math.Round(t * Now.Fps).ToString("0", CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------ changing things
        void Remember()
        {
            undo.Add(Now.ToJson());
            if (undo.Count > 200) undo.RemoveAt(0);
            redo.Clear();
        }

        void Use(ClipEdit e) { Now = e; line.Edit = crop.Edit = e; line.Part = line.Dot = line.DotLane = -1; line.GapT = -1; Refresh(true); }

        public void Undo() { if (undo.Count == 0) return; redo.Add(Now.ToJson()); var e = ClipEdit.FromJson(undo[undo.Count - 1]); undo.RemoveAt(undo.Count - 1); Use(e); }
        public void Redo() { if (redo.Count == 0) return; undo.Add(Now.ToJson()); var e = ClipEdit.FromJson(redo[redo.Count - 1]); redo.RemoveAt(redo.Count - 1); Use(e); }

        bool Try(Func<bool> change)
        {
            Remember();
            if (!change()) { undo.RemoveAt(undo.Count - 1); return false; }
            Refresh(false);
            return true;
        }

        public bool Split()
        {
            if (!Try(() => Now.Split(line.At))) return false;
            line.Part = Now.PartAt(Now.Snap(line.At));
            line.GapT = -1;
            Refresh(false);
            return true;
        }

        public bool DeletePicked()
        {
            if (line.Dot >= 0) return line.RemoveDot();
            int i = line.Part;
            if (i < 0 || !Try(() => Now.Remove(i))) return false;
            line.Part = -1;
            Refresh(false);
            return true;
        }

        public void TrimTo(bool start) { Try(() => Now.TrimTo(start ? line.At : line.At + 1 / Now.Fps, start)); line.Part = -1; Refresh(false); }

        public void SetShape(string s) { Try(() => { Now.SetShape(s, Info.W, Info.H); return true; }); Refresh(true); }

        public void Mark()
        {
            double t = line.At;
            line.Marks.RemoveAll(m => Math.Abs(m.T - t) < 0.02);
            line.Marks.Add(new ClipMark { T = t });
            line.Marks = line.Marks.OrderBy(m => m.T).ToList();
            ClipNotes.Change(clip.Path, n => n.Marks = line.Marks.ToList());
            line.InvalidateVisual();
        }

        public void NextStop(int way)
        {
            var stops = line.Marks.Select(m => m.T).Concat(Now.Parts.Select(p => p.A)).Concat(Now.Parts.Select(p => p.B)).OrderBy(t => t).ToList();
            double eps = 0.6 / Now.Fps;
            var hits = way > 0 ? stops.Where(t => t > line.At + eps) : Enumerable.Reverse(stops).Where(t => t < line.At - eps);
            foreach (double t in hits) { SeekTo(t); return; }
        }

        /// <summary>Shows the edit as it is now. all: the sound buttons and the crop shapes too.</summary>
        void Refresh(bool all)
        {
            if (Now == null) return;
            if (Mix != null) Mix.Edit = Now.Clone();
            line.InvalidateVisual(); crop.InvalidateVisual();
            crop.IsHitTestVisible = Now.Shape != "";
            string j = Now.ToJson();
            bool changed = j != saved, any = EditRender.Args(Src, Info, Now, "x", 1, "mp4", "x") != null;
            undoBtn.IsEnabled = undo.Count > 0; redoBtn.IsEnabled = redo.Count > 0;
            delBtn.IsEnabled = line.Dot >= 0 || (line.Part >= 0 && Now.Parts.Count > 1);
            saveBtn.IsEnabled = changed; canFull = any; newBtn.IsEnabled = any || Smaller().Count > 0;
            if (kept != null)
            {
                string t = Math.Abs(Now.Kept - Now.Duration) < 0.02 ? "All " + Len(Now.Duration) : Len(Now.Kept) + " of " + Len(Now.Duration);
                if (Now.Cropped) { int[] c = Now.CropPixels(Info.W, Info.H); t += "\n" + c[0] + " \u00D7 " + c[1]; }
                kept.Text = t;
            }
            if (all) { BuildLanes(); BuildShapes(); }
            else for (int i = 0; i < Now.Lanes.Count && i < dbTexts.Count; i++) dbTexts[i].Text = LaneText(i);
        }

        static string Len(double s) { return s < 60 ? s.ToString("0.0", CultureInfo.InvariantCulture) + " s" : Fmt.Duration(s); }

        readonly List<TextBlock> dbTexts = new List<TextBlock>();
        string LaneText(int i)
        {
            var l = Now.Lanes[i];
            return l.Muted ? "muted" : EditTimeline.VolumeText(l.Db) + (l.Dots.Count > 0 ? ", " + l.Dots.Count + (l.Dots.Count == 1 ? " point" : " points") : "");
        }

        void BuildLanes()
        {
            lanes.Children.Clear();
            dbTexts.Clear();
            var top = new StackPanel { Height = EditTimeline.RulerH + EditTimeline.VideoH };
            kept = new TextBlock { FontSize = 12, Foreground = UI.B("TextBrush"), Margin = new Thickness(0, 6, 10, 0), ToolTip = "How long the clip will be" };
            top.Children.Add(kept);
            Func<Border> meter = () => new Border { Height = 4, Width = 0, CornerRadius = new CornerRadius(2), Background = UI.B("AccentBrush"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 3, 0, 0) };
            meterL = meter(); meterR = meter();
            meterL.Margin = new Thickness(0, 9, 0, 0);
            top.Children.Add(meterL); top.Children.Add(meterR);
            lanes.Children.Add(top);
            for (int i = 0; i < Now.Lanes.Count; i++)
            {
                int k = i;
                var l = Now.Lanes[i];
                var row = new Grid { Height = EditTimeline.LaneH, Margin = new Thickness(0, EditTimeline.Gap, 8, 0) };
                var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 58, 0) };
                texts.Children.Add(new TextBlock { Text = Sounds.Names[i], FontSize = 12.5, Foreground = UI.B(l.Muted ? "MutedBrush" : "TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = Sounds.Names[i] });
                var db = new TextBlock { Text = LaneText(i), FontSize = 11, Foreground = UI.B("MutedBrush"), TextTrimming = TextTrimming.CharacterEllipsis };
                dbTexts.Add(db);
                texts.Children.Add(db);
                row.Children.Add(texts);
                var mute = Tool(l.Muted ? "\uE74F" : "\uE767", null, l.Muted ? "Muted. Click to hear it again" : "Mute this sound", () => { Try(() => { Now.Lanes[k].Muted = !Now.Lanes[k].Muted; return true; }); Refresh(true); });
                mute.Padding = new Thickness(6);
                var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                if (Now.Lanes.Count > 1)
                {
                    var mix = Tool(l.InMix ? "\uE73E" : "\uE738", null, l.InMix ? "People who watch the clip hear this. Click to leave it out (it stays on its own track)." : "Left out of what people hear. Click to put it in.", () => { Try(() => { Now.Lanes[k].InMix = !Now.Lanes[k].InMix; return true; }); Refresh(true); });
                    mix.Padding = new Thickness(6);
                    btns.Children.Add(mix);
                }
                btns.Children.Add(mute);
                row.Children.Add(btns);
                lanes.Children.Add(row);
            }
            if (Now.Lanes.Count == 0) lanes.Children.Add(UI.T("This clip has no sound.", "Dim"));
            Refresh(false);
        }

        void BuildShapes()
        {
            shapes.Content = UI.Segmented(new[] { new[] { "", "Full picture" }, new[] { "16:9", "16:9" }, new[] { "4:3", "4:3" }, new[] { "1:1", "1:1" }, new[] { "9:16", "9:16" }, new[] { "free", "Free" } }, Now.Shape, v => Dispatcher.BeginInvoke(new Action(() => SetShape(v))));
            ((FrameworkElement)shapes.Content).ToolTip = "Crop: drag the box over the video. 9:16 is for TikTok and Shorts.";
        }

        void Say(string text) { Toast.Show(core, "Editor", text, null, null, false, "\uE70F"); }

        // ------------------------------------------------------------ keys
        public bool Press(Key k, ModifierKeys mod)
        {
            if (Now == null) return false;
            bool ctrl = (mod & ModifierKeys.Control) != 0, shift = (mod & ModifierKeys.Shift) != 0;
            if (ctrl)
            {
                if (k == Key.Z && !shift) Undo();
                else if (k == Key.Y || k == Key.Z) Redo();
                else if (k == Key.S) { if (saveBtn.IsEnabled) Save(Out.Replace, 0, 0); }
                else if (k == Key.Left) NextStop(-1);
                else if (k == Key.Right) NextStop(1);
                else return false;
                return true;
            }
            switch (k)
            {
                case Key.Space: case Key.K: TogglePlay(); break;
                case Key.OemComma: Step(-1); break;
                case Key.OemPeriod: Step(1); break;
                case Key.Left: case Key.J: SeekTo(line.At - 5); break;
                case Key.Right: case Key.L: SeekTo(line.At + 5); break;
                case Key.Home: SeekTo(Now.Parts[0].A); break;
                case Key.End: SeekTo(Now.Parts[Now.Parts.Count - 1].B); break;
                case Key.S: Split(); break;
                case Key.Delete: case Key.Back: DeletePicked(); break;
                case Key.I: TrimTo(true); break;
                case Key.O: TrimTo(false); break;
                case Key.B: Mark(); break;
                case Key.OemQuestion: MainWindow.ShowKeys(moreBtn, Shortcuts); break;
                default: return false;
            }
            return true;
        }

        // ------------------------------------------------------------ saving
        internal enum Out { Replace, New, Discord }

        bool canFull;     // there's something to save: at full quality an untouched clip would only be a copy

        /// <summary>The smaller sizes this clip can be made in: height and FPS.</summary>
        internal List<int[]> Smaller()
        {
            var l = new List<int[]>();
            int[] c = Now.Cropped ? Now.CropPixels(Info.W, Info.H) : new[] { Info.W, Info.H };
            int side = Math.Min(c[0], c[1]);
            foreach (int h in new[] { 1080, 720 })
                foreach (int f in new[] { 60, 30 })
                    if (h <= side && f <= Info.Fps + 1 && (h != side || f <= Info.Fps - 1)) l.Add(new[] { h, f });
            return l;
        }

        void NewMenu()
        {
            var l = new List<UI.MenuItem>();
            if (canFull) l.Add(new UI.MenuItem("\uE78B", "Full quality", () => Save(Out.New, 0, 0)));
            foreach (var s in Smaller()) { int h = s[0], f = s[1]; l.Add(new UI.MenuItem("\uE73F", h + "p, " + f + " FPS (smaller)", () => Save(Out.New, h, f))); }
            UI.Menu(newBtn, false, l);
        }

        void MoreMenu()
        {
            var l = new List<UI.MenuItem>();
            var note = ClipNotes.Get(clip.Path);
            l.Add(new UI.MenuItem("\uE777", "Start over", () => { Try(() => { Now = Fresh(); return true; }); Use(Now); }));
            if (note.Original != "" && File.Exists(note.Original))
            {
                long size = new FileInfo(note.Original).Length;
                l.Add(null);
                l.Add(new UI.MenuItem("\uE7A7", "Put the recording back as it was", () => { Finish(); Run("Putting the recording back\u2026", () => EditRender.Revert(clip.Path), "The recording is back", clip.Path); }));
                l.Add(new UI.MenuItem("\uE74D", "Free up " + Fmt.Size(size) + " (keep only the edited clip)", () => { Finish(); Run(null, () => { EditRender.FreeUp(clip.Path); return ""; }, "The recording is in the Recycle Bin", clip.Path); }, true));
            }
            UI.Menu(moreBtn, false, l);
        }

        /// <summary>Lets go of the file and closes the editor, with nothing left as a draft.</summary>
        void Finish()
        {
            saved = Now.ToJson();
            if (Close != null) Close(); else Shut();
        }

        void Run(string startText, Func<string> work, string okTitle, string result)
        {
            if (startText != null) Toast.Show(core, startText, clip.Name, null, null, false, "\uE8C6");
            var d = Dispatcher;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err;
                try { err = work(); } catch (Exception ex) { err = ex.Message; Log.Write("Editor: " + ex); }
                d.BeginInvoke(new Action(() =>
                {
                    if (err != "") { Toast.Show(core, "That didn't work", err, null, null, true); Sovereign.Sounds.Play(core, "error"); }
                    else if (okTitle != null) Toast.Show(core, okTitle, Path.GetFileName(result), result, result, false);
                    if (Done != null) Done();
                }));
            });
        }

        internal void Save(Out how, int h, int fps)
        {
            if (Now == null) return;
            var e = Now.Clone();
            string path = clip.Path, src = Src, pipe = core.Engine.EditPipelineId;
            int kbps = core.S.AudioBitrate;
            var info = Info;
            bool noSpaces = core.S.NoSpaces;
            if (playing) TogglePlay();
            if (how == Out.Replace)
            {
                Finish();
                Run("Saving your edit\u2026", () => { string err = EditRender.Apply(path, info, e, pipe, kbps); ClipNotes.Change(path, n => n.Draft = err == "" ? null : e); return err; }, "Edit saved", path);
                return;
            }
            if (how == Out.New)
            {
                string dst = NewName(path, noSpaces);
                Run("Making a new clip\u2026", () =>
                {
                    string err = EditRender.Make(src, info, e, pipe, kbps, dst, h, fps);
                    if (err == "") EditRender.CopyNotes(path, dst, e);
                    return err;
                }, "New clip saved", dst);
                return;
            }
            // for Discord: what's on screen, made small enough. Nothing changed? Then the recording itself
            Toast.Show(core, "Getting it ready for Discord\u2026", "Fitting it under " + core.S.ShareLimitMB + " MB. This takes a few seconds.", null, null, false, "\uE72D");
            var disp = Dispatcher;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string made = src, err = "";
                if (EditRender.Args(src, info, e, "x", 1, "mp4", "x") != null)
                {
                    string dir = Path.Combine(Share.Folder, "edited");
                    try { Directory.CreateDirectory(dir); foreach (string f in Directory.GetFiles(dir)) try { File.Delete(f); } catch { } } catch { }
                    made = Path.Combine(dir, Path.GetFileNameWithoutExtension(path) + ".mp4");
                    err = EditRender.Make(src, info, e, pipe, kbps, made);
                }
                disp.BeginInvoke(new Action(() => { if (err == "") core.ShareClip(made, 0, 0, true); else Toast.Show(core, "Couldn't make a Discord copy", err, null, null, true); }));
            });
        }

        internal static string NewName(string path, bool noSpaces)
        {
            string dir = Path.GetDirectoryName(path), ext = Path.GetExtension(path), name = Path.GetFileNameWithoutExtension(path) + (noSpaces ? "_edit" : " (edit)");
            string dst = Path.Combine(dir, name + ext);
            for (int i = 2; File.Exists(dst); i++) dst = Path.Combine(dir, name + (noSpaces ? "_" : " ") + i + ext);
            return dst;
        }
    }

    partial class MainWindow
    {
        internal EditorPane Editor;   // the one that's open, or null

        internal void OpenEditor(ClipItem c)
        {
            if (c == null || c.IsImage || !File.Exists(c.Path)) return;
            CloseOverlay();
            ClosePlayer();
            overlay.Background = UI.Hex("#E0040405");
            var ed = new EditorPane(core, c);
            var card = new Border
            {
                Margin = new Thickness(26, 22, 26, 22), CornerRadius = new CornerRadius(18), Background = UI.Hex("#0C0C0E"), BorderBrush = UI.Hex("#303035"), BorderThickness = new Thickness(1),
                Child = ed, Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 10, Opacity = 0.6, Color = Colors.Black }
            };
            card.MouseLeftButtonDown += (s, e) => e.Handled = true;
            KeyEventHandler keys = (s, e) => { if (!(e.OriginalSource is TextBox) && ed.Press(e.Key, Keyboard.Modifiers)) e.Handled = true; };
            PreviewKeyDown += keys;
            overlayClosing = () => { PreviewKeyDown -= keys; Editor = null; ed.Shut(); };
            ed.Close = CloseOverlay;
            ed.Done = () => { if (Current == "clips" || Current == "home") Reload(); };
            Editor = ed;
            overlay.Children.Add(card);
            overlay.Visibility = Visibility.Visible;
            UI.FadeIn(card);
            ed.Open();
        }

        /// <summary>The shortcuts, in a small box by the "?" button.</summary>
        internal static void ShowKeys(FrameworkElement anchor, string[][] rows)
        {
            var g = new Grid { Margin = new Thickness(18, 14, 18, 14) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (int i = 0; i < rows.Length; i++)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var k = new TextBlock { Text = rows[i][0], FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush"), Margin = new Thickness(0, 4, 22, 4) };
                var t = new TextBlock { Text = rows[i][1], FontSize = 12.5, Foreground = UI.B("DimBrush"), Margin = new Thickness(0, 4, 0, 4) };
                Grid.SetRow(k, i); Grid.SetRow(t, i); Grid.SetColumn(t, 1);
                g.Children.Add(k); g.Children.Add(t);
            }
            var p = new Popup { AllowsTransparency = true, StaysOpen = false, PlacementTarget = anchor, Placement = PlacementMode.Bottom, PopupAnimation = PopupAnimation.Fade, LayoutTransform = Zoom.Of(anchor) };
            p.Child = new Border { Background = UI.Themed("#1D2431"), BorderBrush = UI.B("LineBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 4, 14, 14), Child = g, Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Opacity = 0.5, Color = Colors.Black } };
            p.IsOpen = true;
        }
    }
}
