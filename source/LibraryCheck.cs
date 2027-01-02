using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Sovereign
{
    // Self-test: the Clips page and bringing in clips from other apps. Everything happens in the test's own folders.
    static partial class SelfCheck
    {
        /// <summary>The page's own scroll bar: the one with the most below it.</summary>
        static ScrollViewer Scroller(DependencyObject o)
        {
            ScrollViewer best = null;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            {
                var c = VisualTreeHelper.GetChild(o, i);
                foreach (var v in new[] { c as ScrollViewer, Scroller(c) }) if (v != null && (best == null || v.ScrollableHeight > best.ScrollableHeight)) best = v;
            }
            return best;
        }

        static void LibraryTest(Core core)
        {
            string d = Path.Combine(dir, "library"), notesWas = ClipNotes.FileName, recWas = Recordings.FileName, impWas = ClipImport.FileName;
            var S = core.S;
            string clipsWas = S.ClipsFolder, groupWas = S.ClipsGroup; double limitWas = S.MaxStorageGB; bool orgWas = S.OrganizeByGame;
            string saved = File.Exists(Paths.SettingsFile) ? File.ReadAllText(Paths.SettingsFile) : "";
            if (Directory.Exists(d)) Directory.Delete(d, true);
            string lib = Path.Combine(d, "clips"), other = Path.Combine(d, "other");
            Directory.CreateDirectory(lib); Directory.CreateDirectory(other);
            MainWindow w = null;
            try
            {
                ClipNotes.FileName = Path.Combine(d, "clips.json"); Recordings.FileName = Path.Combine(d, "recordings.txt"); ClipImport.FileName = Path.Combine(d, "imported.txt");
                S.ClipsFolder = lib; S.MaxStorageGB = 0; S.OrganizeByGame = true;

                // ---- names, as the other apps write them (made-up files)
                var names = new[]
                {
                    new[] { "Counter-strike 2 2026.03.04 - 21.05.06.07.DVR", "Counter-strike 2", "2026-03-04 21:05:06", "" },
                    new[] { "Among_Us_0e3b721c-5dd6-4af0-91b5-194932a73503", "Among Us", "", "" },
                    new[] { "Entire_Screen_23ad7e59-1bec-4558-a96d-f0b567f3865b", "", "", "" },
                    new[] { "Among_Us_1184212345678901234", "Among Us", "", "" },
                    new[] { "Replay 2026-10-25 17-33-33", "", "2026-10-25 17:33:33", "" },
                    new[] { "2026-11-29 17-22-21", "", "2026-11-29 17:22:21", "" },
                    new[] { "Hades II 2026-01-02 03-04-05 (2)", "Hades II", "2026-01-02 03:04:05", "" },
                    new[] { "Hades II_replay_2026.01.02-03.04.05", "Hades II", "2026-01-02 03:04:05", "" },
                    new[] { "Valorant 01-02-2026_03-04-05-678", "Valorant", "2026-01-02 03:04:05", "" },
                    new[] { "my best ace ever", "", "", "my best ace ever" },
                    new[] { "Clip 2026-99-99 99-99-99", "", "", "" },
                };
                var bad = new List<string>();
                foreach (var n in names)
                {
                    string g, t; DateTime? at;
                    ClipImport.ReadName(n[0], out g, out at, out t);
                    string got = g + "|" + (at == null ? "" : at.Value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)) + "|" + t;
                    if (got != n[1] + "|" + n[2] + "|" + n[3]) bad.Add(n[0] + " -> " + got);
                }
                Check(bad.Count == 0, "game, time and title are read from " + names.Length + " kinds of file names" + (bad.Count == 0 ? "" : ": " + string.Join("; ", bad)));

                // ---- finding them
                Action<string, int> put = (rel, size) => { string f = Path.Combine(other, rel); Directory.CreateDirectory(Path.GetDirectoryName(f)); var b = new byte[size]; new Random(size).NextBytes(b); File.WriteAllBytes(f, b); };
                put(@"NVIDIA\Desktop\Desktop 2026.05.05 - 10.00.00.01.DVR.mp4", 1000);
                put(@"NVIDIA\Apex Legends\Apex Legends 2026.05.06 - 10.00.00.01.DVR.mp4", 2000);
                put(@"NVIDIA\Apex Legends\what a shot.mp4", 2100);
                put(@"NVIDIA\Apex Legends\notes.txt", 10);
                put(@"NVIDIA\Apex Legends\empty.mp4", 0);
                put(@"Discord Clips\Among_Us_0e3b721c-5dd6-4af0-91b5-194932a73503.mp4", 3000);
                put(@"Discord Clips\Untitled\Among_Us_20277920-13df-4879-a7f3-8612d31d0b91.mp4", 3100);
                put(@"Captures\Replay 2026-10-25 17-33-33.mp4", 4000);
                put(@"Captures\2026-11-29 17-22-21.mkv", 4100);
                put(@"Captures\Hades II 2026-01-02 03-04-05.mp4", 4200);
                put(@"Captures\holiday.mp4", 4300);
                Func<List<ImportSource>> places = () =>
                {
                    var l = ClipImport.Places();
                    foreach (var p in l.ToList()) { if (p.Key == "nvidia") { p.Folder = Path.Combine(other, "NVIDIA"); p.Takes = null; } else if (p.Key == "discord") p.Folder = Path.Combine(other, "Discord Clips"); else if (p.Key == "gamebar") p.Folder = Path.Combine(other, "Captures"); else l.Remove(p); }
                    var obs = new ImportSource { Key = "obs", Name = "OBS", Folder = Path.Combine(other, "Captures").Replace('\\', '/'), Takes = f => f.StartsWith("Replay 20") || f.StartsWith("20") };
                    l.Add(obs);
                    return l;
                };
                var found = ClipImport.Look(places(), lib);
                Func<string, ImportSource> src = k => found.FirstOrDefault(f => f.Key == k) ?? new ImportSource();
                Check(src("nvidia").Files.Count == 3 && src("discord").Files.Count == 2 && src("gamebar").Files.Count == 1 && src("obs").Files.Count == 2, "each app's clips are found, and a shared folder is split by who made them: " + string.Join(", ", found.Select(f => f.Name + " " + f.Files.Count)));
                Check(src("obs").Files.Count(f => f.Recording) == 1 && src("nvidia").Files.Count(f => f.Game == "Apex Legends") == 2, "OBS recordings are told from replays, and games from folders");

                // ---- bringing them over
                Directory.CreateDirectory(Path.Combine(lib, "AmongUs"));
                var all = found.SelectMany(f => f.Files).ToList();
                S.MaxStorageGB = 10.0 / 1024 / 1024;   // 10 KB
                Check(ClipImport.Problem(S, all, false).Contains("storage limit"), "nothing is brought in past your storage limit, where the oldest would be deleted");
                S.MaxStorageGB = 0;
                Check(ClipImport.Problem(S, all, false) == "", "without a limit there's room");
                var hashes = all.ToDictionary(f => f.Path, f => Hash(f.Path));
                ImportJob result = null;
                ImportJob.Start(S, all.Select(f => new KeyValuePair<ImportFile, bool>(f, f.Game == "Apex Legends")).ToList(), j => result = j);
                WaitFor(() => result != null, 10000);
                Check(result != null && result.Brought == 8 && result.Failed.Count == 0, "all 8 come over" + (result == null ? "" : result.Error));
                var now = Library.Scan(lib);
                Check(now.Count == 8 && now.Select(i => Hash(i.Path)).OrderBy(h => h).SequenceEqual(hashes.Values.OrderBy(h => h)), "and every byte with them");
                Check(all.All(f => File.Exists(f.Path) == (f.Game != "Apex Legends")), "copied ones stay where they were, moved ones don't");
                var hades = now.FirstOrDefault(i => i.Folder == "Hades II");
                Check(hades != null && hades.Name == "Hades II 2026-01-02 03-04-05" && hades.Modified == new DateTime(2026, 1, 2, 3, 4, 5), "named Sovereign's way and dated when it was made");
                Check(now.Count(i => i.Folder == "AmongUs") == 2 && now.Any(i => i.Name == "what a shot") && now.Count(i => i.IsRecording) == 1, "into the game's folder that's there already, with your own names kept, recordings marked");
                Check(ClipImport.Look(places(), lib).Count == 0, "a second time there's nothing new");
                put(@"Discord Clips\Among_Us_40cff222-800e-4a26-ab00-e7836bc61cbc.mp4", 3300);
                Check(ClipImport.Look(places(), lib).Sum(f => f.Files.Count) == 1, "a clip made since is found");
                string locked = Path.Combine(other, "busy.mp4"), to; File.WriteAllBytes(locked, new byte[500]);
                using (File.Open(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    string err = ClipImport.Bring(S, new ImportFile { Path = locked, Game = "", Title = "busy", When = DateTime.Now, Bytes = 500 }, false, null, out to);
                    Check(err != "" && Library.Scan(lib).Count == 8 && Directory.GetFiles(lib, "*.part", SearchOption.AllDirectories).Length == 0, "one that's still being written is left alone, with nothing half done");
                }
                Check(ClipImport.Loose(new[] { Path.Combine(other, @"Captures\holiday.mp4"), Path.Combine(other, @"NVIDIA\Apex Legends\notes.txt"), now[0].Path }, lib).Count == 1, "dropped files: videos from elsewhere, not Sovereign's own");

                // ---- days, searching
                DateTime t0 = new DateTime(2026, 12, 29, 1, 0, 0);
                Check(MainWindow.DayText(t0, t0) == "Today" && MainWindow.DayText(t0.AddHours(-2), t0) == "Yesterday" && MainWindow.DayText(t0.AddDays(-3), t0) == "Saturday"
                    && MainWindow.DayText(t0.AddDays(-7), t0) == "December 22" && MainWindow.DayText(t0.AddYears(-1), t0) == "December 29, 2025", "days have readable names");
                ClipNotes.Put(hades.Path, "Best of", true);
                ClipNotes.Change(hades.Path, n => n.Marks.Add(new ClipMark { T = 1, Text = "headshot" }));
                Check(MainWindow.Matches(hades, "best") && MainWindow.Matches(hades, "HEADS") && MainWindow.Matches(hades, "hades") && !MainWindow.Matches(now.First(i => i.Folder == "AmongUs"), "best"), "search also finds collections and marks");

                // ---- the page
                for (int i = 0; i < 3; i++) File.SetLastWriteTime(now[i].Path, DateTime.Now.AddMinutes(-i));
                ClipNotes.Put(now[1].Path, "Best of", true); ClipNotes.Put(now[2].Path, "Funny", true);
                Ui(() =>
                {
                    S.ClipsGroup = "day";
                    w = new MainWindow(core) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, Width = 1180, Height = 760, ShowActivated = false, ShowInTaskbar = false };
                    w.Show(); w.Navigate("clips");
                });
                Thread.Sleep(900);
                Func<List<string>> texts = () => { var l = new List<string>(); Ui(() => Texts(w, l)); return l; };
                var seen = texts();
                Check(seen.Contains("Today") && seen.Contains("Best of") && seen.Contains("Funny"), "the page has days and collections");
                Ui(() => { S.ClipsGroup = "game"; w.Navigate("clips"); });
                Thread.Sleep(300);
                Check(!texts().Contains("Today"), "or games instead of days");
                Ui(() => { S.ClipsGroup = "day"; w.Navigate("clips"); });
                Thread.Sleep(900);
                Ui(() => Picture((FrameworkElement)w.Content, "library.png"));
                Ui(() => w.CollectionsDialog(new[] { now[1].Path, now[2].Path }, null));
                Thread.Sleep(500);
                Check(texts().Contains("Best of  (1 of 2)"), "a collection says how many of the picked clips it has");
                Ui(() => Picture((FrameworkElement)w.Content, "collections.png"));
                Ui(() => { w.CloseOverlay(); w.ImportDialog(places()); });
                Thread.Sleep(900);
                Check(texts().Any(t => t.StartsWith("Discord") && t.Contains("1 clip")), "the import window lists what's new");
                Ui(() => Picture((FrameworkElement)w.Content, "import.png"));
                Ui(() => w.CloseOverlay());
                Ui(() => w.Navigate("hotkeys")); Thread.Sleep(400); Ui(() => Picture((FrameworkElement)w.Content, "replay-page.png"));
                Ui(() => w.Navigate("capture")); Thread.Sleep(400); Ui(() => Picture((FrameworkElement)w.Content, "capture-page.png"));
                bool marksWas = S.GameMarks;
                S.GameMarks = true;      // only the page: no game's folder is touched
                foreach (string p in new[] { "games", "audio" })
                {
                    string page = p;
                    Ui(() => w.Navigate(page)); Thread.Sleep(400); Ui(() => Picture((FrameworkElement)w.Content, page + "-page.png"));
                    Ui(() => { var sv = Scroller((DependencyObject)w.Content); if (sv != null) sv.ScrollToBottom(); }); Thread.Sleep(300); Ui(() => Picture((FrameworkElement)w.Content, page + "-page-end.png"));
                }
                S.GameMarks = marksWas;
            }
            finally
            {
                Ui(() => { if (w != null) w.Close(); });
                ClipNotes.FileName = notesWas; Recordings.FileName = recWas; ClipImport.FileName = impWas;
                S.ClipsFolder = clipsWas; S.ClipsGroup = groupWas; S.MaxStorageGB = limitWas; S.OrganizeByGame = orgWas;
                try { Directory.Delete(d, true); } catch { }
            }
            Check((File.Exists(Paths.SettingsFile) ? File.ReadAllText(Paths.SettingsFile) : "") == saved, "your settings and clips weren't touched");
        }

        static void Texts(DependencyObject o, List<string> l)
        {
            var t = o as TextBlock;
            if (t != null && t.IsVisible && t.Text.Length > 0) l.Add(t.Text);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) Texts(VisualTreeHelper.GetChild(o, i), l);
        }
    }
}
