using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Sovereign
{
    /// <summary>An import that's running. It goes on when its window is closed.</summary>
    class ImportJob
    {
        public static volatile ImportJob Current;
        public int Total, Done, Brought;
        public long Bytes;
        public volatile bool Stop;
        public string Error = "";
        public readonly List<string> Failed = new List<string>(), Made = new List<string>();

        /// <summary>Each file with whether it's moved. finished runs on this job's own thread.</summary>
        public static ImportJob Start(AppSettings s, List<KeyValuePair<ImportFile, bool>> files, Action<ImportJob> finished)
        {
            var j = new ImportJob { Total = files.Count };
            Current = j;
            new Thread(() =>
            {
                foreach (var f in files)
                {
                    if (j.Stop) break;
                    string to, err = ClipImport.Bring(s, f.Key, f.Value, () => j.Stop, out to);
                    if (err == "") { j.Brought++; j.Bytes += f.Key.Bytes; j.Made.Add(to); }
                    else if (!j.Stop) { j.Failed.Add(Path.GetFileName(f.Key.Path)); j.Error = err; Log.Write("Import, " + f.Key.Path + ": " + err); }
                    j.Done++;
                }
                Log.Write("Import: " + j.Brought + " of " + j.Total + " brought in" + (j.Stop ? ", stopped" : ""));
                Current = null;
                finished(j);
            }) { IsBackground = true, Name = "Import", Priority = ThreadPriority.BelowNormal }.Start();
            return j;
        }
    }

    partial class MainWindow
    {
        ClipItem hoverClip;                 // the card under the mouse, for F2 and Delete
        Func<Key, bool> pageKey;            // keys the page on screen takes
        bool draggingClips;

        static string Clips(int n) { return n + (n == 1 ? " clip" : " clips"); }

        /// <summary>"Today", "Yesterday", "Monday", "December 3", "December 3, 2025".</summary>
        internal static string DayText(DateTime t, DateTime today)
        {
            t = t.Date; today = today.Date;
            if (t == today) return "Today";
            if (t == today.AddDays(-1)) return "Yesterday";
            if (t < today && t > today.AddDays(-7)) return t.ToString("dddd", CultureInfo.InvariantCulture);
            return t.ToString(t.Year == today.Year ? "MMMM d" : "MMMM d, yyyy", CultureInfo.InvariantCulture);
        }

        internal static bool Matches(ClipItem i, string q)
        {
            if (q.Length == 0) return true;
            Func<string, bool> has = s => s != null && s.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
            if (has(i.Name) || has(i.Folder)) return true;
            var n = ClipNotes.Get(i.Path);
            return n.Collections.Any(has) || n.Marks.Any(m => has(m.Text));
        }

        /// <summary>Takes clips out of Sovereign with the mouse: into Discord, a folder, an editor. They're copied, never moved.</summary>
        void DragOut(UIElement from, IEnumerable<string> paths)
        {
            var files = new StringCollection();
            foreach (string p in paths) if (File.Exists(p)) files.Add(p);
            if (files.Count == 0) return;
            var d = new DataObject();
            d.SetFileDropList(files);
            draggingClips = true;
            try { DragDrop.DoDragDrop(from, d, DragDropEffects.Copy); }
            catch (Exception ex) { Log.Write("Drag: " + ex.Message); }
            finally { draggingClips = false; }
        }

        void ArmDrag(FrameworkElement on, ClipItem c, ClipSelection sel, Action before)
        {
            Point? down = null;
            on.MouseLeftButtonDown += (s, e) => down = e.GetPosition(on);
            on.MouseLeftButtonUp += (s, e) => down = null;
            on.MouseLeave += (s, e) => { if (e.LeftButton != MouseButtonState.Pressed) down = null; };
            on.MouseMove += (s, e) =>
            {
                if (down == null || e.LeftButton != MouseButtonState.Pressed) return;
                Vector v = e.GetPosition(on) - down.Value;
                if (Math.Abs(v.X) < 7 && Math.Abs(v.Y) < 7) return;
                down = null;
                before();
                DragOut(on, sel != null && sel.Active && sel.Paths.Contains(c.Path) ? sel.Paths.ToList() : new List<string> { c.Path });
            };
        }

        static List<string> Dropped(DragEventArgs e)
        {
            var f = e.Data.GetDataPresent(DataFormats.FileDrop) ? e.Data.GetData(DataFormats.FileDrop) as string[] : null;
            return f == null ? new List<string>() : f.ToList();
        }

        /// <summary>A dialog card; what goes in it is up to the caller.</summary>
        StackPanel DialogCard(string title, string message, double width)
        {
            overlay.Children.Clear();
            overlay.Background = UI.Hex("#A6000000");
            var card = new Border
            {
                Width = width, Background = UI.Themed("#1A202C"), CornerRadius = new CornerRadius(14), Padding = new Thickness(26, 24, 26, 22),
                BorderBrush = UI.B("LineBrush"), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 8, Opacity = 0.6, Color = Colors.Black }
            };
            var sp = new StackPanel();
            var t = UI.T(title, "H2");
            t.FontSize = 18;
            sp.Children.Add(t);
            if (message != null) sp.Children.Add(UI.T(message, "Dim", new Thickness(0, 8, 0, 0)));
            card.Child = sp;
            card.MouseLeftButtonDown += (s, e) => e.Handled = true;
            overlay.MouseLeftButtonDown -= OverlayBackdropClick;
            overlay.MouseLeftButtonDown += OverlayBackdropClick;
            overlay.Children.Add(card);
            overlay.Visibility = Visibility.Visible;
            UI.FadeIn(card);
            return sp;
        }

        static FrameworkElement Right(params UIElement[] buttons)
        {
            var h = UI.HStack(buttons);
            h.Margin = new Thickness(0, 20, 0, 0);
            h.HorizontalAlignment = HorizontalAlignment.Right;
            return h;
        }

        // ------------------------------------------------------------ collections
        /// <summary>Which collections these clips are in: tick, untick, or make a new one.</summary>
        internal void CollectionsDialog(IList<string> paths, Action done)
        {
            var sp = DialogCard("Collections", paths.Count == 1 ? "The clip stays where it is; a clip can be in as many as you like." : Clips(paths.Count) + ". They stay where they are; a clip can be in as many as you like.", 460);
            var list = new StackPanel();
            sp.Children.Add(new ScrollViewer { Content = list, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 14, 0, 0), Focusable = false });
            bool changed = false;
            Action fill = null;
            fill = () =>
            {
                list.Children.Clear();
                foreach (string name in ClipNotes.Collections())
                {
                    string n = name;
                    int has = paths.Count(p => ClipNotes.In(p, n));
                    var row = new Grid { Margin = new Thickness(0, 0, 8, 8) };
                    row.ColumnDefinitions.Add(new ColumnDefinition());
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var text = new TextBlock { Text = n + (has > 0 && has < paths.Count ? "  (" + has + " of " + paths.Count + ")" : ""), FontSize = 13.5, Foreground = UI.B("TextBrush"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                    row.Children.Add(text);
                    var t = UI.Toggle(has == paths.Count, v => { foreach (string p in paths) ClipNotes.Put(p, n, v); text.Text = n; changed = true; });
                    Grid.SetColumn(t, 1);
                    row.Children.Add(t);
                    list.Children.Add(row);
                }
            };
            fill();
            var box = new TextBox { Style = UI.S("Input"), Width = 290 };
            Action add = () =>
            {
                string n = box.Text.Trim();
                if (n.Length == 0) return;
                if (n.Length > 60) n = n.Substring(0, 60).Trim();
                string have = ClipNotes.Collections().FirstOrDefault(c => c.Equals(n, StringComparison.OrdinalIgnoreCase));
                foreach (string p in paths) ClipNotes.Put(p, have ?? n, true);
                changed = true;
                box.Text = "";
                fill();
            };
            box.KeyDown += (s, e) => { if (e.Key == Key.Enter) { add(); e.Handled = true; } };
            var row2 = UI.HStack(UI.WithPlaceholder(box, "New collection", null), UI.Btn("Add", "Btn", add));
            row2.Margin = new Thickness(0, 8, 0, 0);
            row2.HorizontalAlignment = HorizontalAlignment.Left;
            sp.Children.Add(row2);
            sp.Children.Add(Right(UI.Btn("Done", "PrimaryBtn", () => { add(); CloseOverlay(); })));
            overlayClosing = () => { if (changed && done != null) done(); };
            box.Loaded += (s, e) => box.Focus();
        }

        void CollectionMenu(FrameworkElement chip, string name, Action renamed)
        {
            UI.Menu(chip, true, new List<UI.MenuItem>
            {
                new UI.MenuItem("\uE8AC", "Rename", () => Prompt("Rename collection", null, name, "Rename", to =>
                {
                    to = to.Trim();
                    if (to.Length == 0) return "Type a name first";
                    if (to.Length > 60) return "That name is too long";
                    ClipNotes.RenameCollection(name, to);
                    if (clipsShown == ColKey + name) clipsShown = ColKey + to;
                    renamed();
                    return null;
                })),
                new UI.MenuItem("\uE74D", "Remove collection", () => Confirm("Remove \"" + name + "\"?", "Only the collection goes. Its clips stay in your library.", "Remove", true, () => { ClipNotes.RenameCollection(name, null); renamed(); }), true),
            });
        }

        // ------------------------------------------------------------ importing
        void StartImport(List<KeyValuePair<ImportFile, bool>> files)
        {
            var disp = Dispatcher;
            ImportJob.Start(core.S, files, j => disp.BeginInvoke(new Action(() =>
            {
                string title = j.Brought == 0 && j.Failed.Count > 0 ? "Couldn't bring them in" : "Brought in " + Clips(j.Brought);
                string sub = j.Failed.Count > 0 ? Clips(j.Failed.Count) + " didn't work: " + j.Error : (j.Stop ? "Stopped  \u00B7  " : "") + Fmt.Size(j.Bytes);
                Toast.Show(core, title, sub, null, null, j.Failed.Count > 0, "\uE8B5");
                if (Current == "clips" && overlay.Visibility != Visibility.Visible) Reload();
            })));
        }

        /// <summary>Files dropped on the Clips page.</summary>
        internal void ImportDropped(List<string> paths)
        {
            if (ImportJob.Current != null) { Toast.Show(core, "Still bringing in clips", "Try again when that's finished", null, null, true, "\uE8B5"); return; }
            var files = ClipImport.Loose(paths, core.S.ClipsFolder);
            if (files.Count == 0) { Toast.Show(core, "Nothing to bring in", "Sovereign takes MP4, MKV and MOV videos", null, null, true, "\uE8B5"); return; }
            string no = ClipImport.Problem(core.S, files, false);
            if (no != "") { Confirm("Not enough room", no, "OK", false, () => { }); return; }
            StartImport(files.Select(f => new KeyValuePair<ImportFile, bool>(f, false)).ToList());
        }

        internal void ImportDialog() { ImportDialog(null); }
        internal void ImportDialog(List<ImportSource> places)
        {
            var sp = DialogCard("Bring in clips from other apps", "They go in your clips folder, sorted by game and dated when they were made. Nothing is brought in twice.", 560);
            var body = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
            sp.Children.Add(new ScrollViewer { Content = body, MaxHeight = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            var note = UI.T("", "Dim", new Thickness(0, 10, 0, 0));
            sp.Children.Add(note);
            var disp = Dispatcher;

            if (ImportJob.Current != null) { ImportProgress(sp, body, note); return; }

            bool move = false;
            var found = new List<ImportSource>();
            var off = new HashSet<ImportSource>();
            Button go = null;
            Action count = null, fill = null;
            var how = UI.Segmented(new[] { new[] { "copy", "Copy" }, new[] { "move", "Move" } }, "copy", v => { move = v == "move"; count(); });
            how.HorizontalAlignment = HorizontalAlignment.Left;
            count = () =>
            {
                int n = found.Where(f => !off.Contains(f)).Sum(f => f.Files.Count);
                go.Content = n == 0 ? "Import" : "Import " + Clips(n);
                go.IsEnabled = n > 0;
                note.Foreground = UI.B("DimBrush");
                note.Text = found.Count == 0 ? "" : !move ? "Copies: the other apps keep theirs." : "Moves: they leave the other app's folder." + (found.Any(Listed) ? " Medal, Outplayed and SteelSeries keep their own lists of clips, so those are copied." : "");
            };
            fill = () =>
            {
                body.Children.Clear();
                if (found.Count == 0) body.Children.Add(UI.T("No new clips from other apps found. Pick the folder they're in instead.", "Body"));
                foreach (var src in found)
                {
                    var f = src;
                    var row = new Grid { Margin = new Thickness(0, 0, 8, 12) };
                    row.ColumnDefinitions.Add(new ColumnDefinition());
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var texts = new StackPanel();
                    texts.Children.Add(new TextBlock { Text = Lang.Own(f.Name) + "  \u00B7  " + Clips(f.Files.Count) + "  \u00B7  " + Fmt.Size(f.Bytes), FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush") });
                    texts.Children.Add(new TextBlock { Text = f.Folder, FontSize = 11.5, Foreground = UI.B("MutedBrush"), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = f.Folder });
                    row.Children.Add(texts);
                    var t = UI.Toggle(!off.Contains(f), v => { if (v) off.Remove(f); else off.Add(f); count(); });
                    t.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(t, 1);
                    row.Children.Add(t);
                    body.Children.Add(row);
                }
                count();
            };
            Action<string> say = m => { note.Text = m; note.Foreground = UI.B("DangerBrush"); };
            var other = UI.Btn("Another folder", "Btn", () =>
            {
                string dir = FolderPicker.Pick(this, "Choose a folder with clips", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
                if (dir == null) return;
                note.Text = "Looking\u2026";
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    var more = ClipImport.Look(new[] { new ImportSource { Key = "folder", Name = Path.GetFileName(dir.TrimEnd('\\')) == "" ? dir : Path.GetFileName(dir.TrimEnd('\\')), Folder = dir, GameFolders = true } }, core.S.ClipsFolder);
                    disp.BeginInvoke(new Action(() =>
                    {
                        // what's in the list already isn't brought in twice
                        var have = new HashSet<string>(found.SelectMany(f => f.Files).Select(f => f.Path), StringComparer.OrdinalIgnoreCase);
                        foreach (var m in more) m.Files.RemoveAll(f => have.Contains(f.Path));
                        more.RemoveAll(m => m.Files.Count == 0);
                        found.AddRange(more);
                        fill();
                        if (more.Count == 0) say("Nothing new in that folder.");
                    }));
                });
            }, "\uE838");
            go = UI.Btn("Import", "PrimaryBtn", () =>
            {
                var files = found.Where(f => !off.Contains(f)).SelectMany(f => f.Files.Select(x => new KeyValuePair<ImportFile, bool>(x, move && !Listed(f)))).ToList();
                string no = ClipImport.Problem(core.S, files.Select(f => f.Key).ToList(), files.All(f => f.Value));
                if (no != "") { say(no); return; }
                StartImport(files);
                sp.Children.RemoveRange(4, sp.Children.Count - 4);
                ImportProgress(sp, body, note);
            });
            go.IsEnabled = false;
            var row3 = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            row3.Children.Add(how);
            other.HorizontalAlignment = HorizontalAlignment.Right;
            row3.Children.Add(other);
            sp.Children.Add(row3);
            sp.Children.Add(Right(UI.Btn("Cancel", "Btn", CloseOverlay), go));
            body.Children.Add(UI.T("Looking for clips\u2026", "Dim"));
            ThreadPool.QueueUserWorkItem(_ =>
            {
                List<ImportSource> l;
                try { l = ClipImport.Look(places ?? ClipImport.Places(), core.S.ClipsFolder); } catch (Exception ex) { Log.Write("Import: " + ex); l = new List<ImportSource>(); }
                disp.BeginInvoke(new Action(() => { found.InsertRange(0, l); fill(); }));
            });
        }

        static bool Listed(ImportSource s) { return s.Key == "medal" || s.Key == "outplayed" || s.Key == "steelseries"; }

        void ImportProgress(StackPanel sp, StackPanel body, TextBlock note)
        {
            var job = ImportJob.Current;
            body.Children.Clear();
            note.Foreground = UI.B("DimBrush");
            note.Text = "You can close this, it goes on by itself.";
            var text = UI.T("", "Body");
            var fillBar = new Border { Background = UI.B("AccentBrush"), CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            body.Children.Add(text);
            body.Children.Add(new Border { Height = 6, Width = 500, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(3), Background = UI.Themed("#1AFFFFFF"), Margin = new Thickness(0, 10, 0, 0), Child = fillBar });
            sp.Children.Add(Right(UI.Btn("Stop", "Btn", () => { if (job != null) job.Stop = true; }), UI.Btn("Close", "PrimaryBtn", CloseOverlay)));
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            Action tick = () =>
            {
                if (job != null) { text.Text = Math.Min(job.Done + 1, job.Total) + " of " + job.Total + "  \u00B7  " + Fmt.Size(job.Bytes); fillBar.Width = 500.0 * job.Done / Math.Max(1, job.Total); }
                if (ImportJob.Current != job || job == null) { t.Stop(); if (overlay.Children.Count > 0 && sp.IsVisible) { CloseOverlay(); if (Current == "clips") Reload(); } }
            };
            t.Tick += (s, e) => { if (!sp.IsVisible) t.Stop(); else tick(); };
            tick();
            t.Start();
        }
    }
}
