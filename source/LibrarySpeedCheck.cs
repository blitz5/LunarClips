using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Sovereign
{
    // Self-test: opening the Library with hundreds of clips in it. Everything happens in the test's own folders.
    static partial class SelfCheck
    {
        /// <summary>The longest the window was busy in one go while something happened, in milliseconds.</summary>
        static double Busiest(Action what, int waitMs)
        {
            double worst = 0;
            var sw = Stopwatch.StartNew();
            double last = 0;
            DispatcherTimer t = null;
            Ui(() =>
            {
                t = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(5) };
                t.Tick += (s, e) => { double now = sw.Elapsed.TotalMilliseconds; worst = Math.Max(worst, now - last); last = now; };
                last = sw.Elapsed.TotalMilliseconds;
                t.Start();
                what();
            });
            Thread.Sleep(waitMs);
            Ui(() => { t.Stop(); worst = Math.Max(worst, sw.Elapsed.TotalMilliseconds - last); });
            return worst;
        }

        static void LibrarySpeedTest(Core core)
        {
            string d = Path.Combine(dir, "libspeed"), notesWas = ClipNotes.FileName, recWas = Recordings.FileName;
            var S = core.S;
            string clipsWas = S.ClipsFolder, groupWas = S.ClipsGroup; double limitWas = S.MaxStorageGB;
            if (Directory.Exists(d)) Directory.Delete(d, true);
            MainWindow w = null; bool parts = false;
            try
            {
                ClipNotes.FileName = Path.Combine(d, "clips.json"); Recordings.FileName = Path.Combine(d, "recordings.txt");
                byte[] png = null;
                Ui(() =>
                {
                    var px = new byte[32 * 18 * 4];
                    for (int i = 0; i < px.Length; i++) px[i] = (byte)(i % 4 == 3 ? 255 : 70 + i % 90);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(32, 18, 96, 96, PixelFormats.Bgra32, null, px, 32 * 4)));
                    using (var ms = new MemoryStream()) { enc.Save(ms); png = ms.ToArray(); }
                });
                const int many = 520;
                var start = DateTime.Now;
                for (int i = 0; i < many; i++)
                {
                    string folder = Path.Combine(d, "clips", i % 17 == 0 ? "Castle Quest" : "Sky Race");
                    Directory.CreateDirectory(folder);
                    var at = start.AddHours(-1.7 * i);
                    string f = Path.Combine(folder, "Replay " + at.ToString("yyyy-MM-dd HH-mm-ss") + ".png");
                    File.WriteAllBytes(f, png);
                    File.SetLastWriteTime(f, at);
                }
                S.ClipsFolder = Path.Combine(d, "clips"); S.MaxStorageGB = 0; S.ClipsGroup = "day";
                Ui(() =>
                {
                    if (core.Overlays == null) { parts = true; core.Overlays = new Overlays(core) { Live = false }; core.Crosshair = new Crosshairs(core) { Live = false }; core.Music = new MusicMonitor(core); }
                    w = new MainWindow(core) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, Width = 1194, Height = 770, ShowActivated = false, ShowInTaskbar = false };
                    w.Show(); w.Navigate("clipset"); w.UpdateLayout();
                });
                Thread.Sleep(700);
                var took = new List<double>();
                double scan = 0, build = 0;
                for (int i = 0; i < 3; i++)
                {
                    took.Add(Busiest(() =>
                    {
                        var sw = Stopwatch.StartNew();
                        Library.Scan(S.ClipsFolder); scan = sw.Elapsed.TotalMilliseconds;
                        sw.Restart();
                        w.Navigate("clips"); build = sw.Elapsed.TotalMilliseconds;
                        w.UpdateLayout();
                    }, 900));
                    Ui(() => { w.Navigate("clipset"); w.UpdateLayout(); });
                    Thread.Sleep(300);
                }
                Say("  " + many + " clips: the window was busy for " + string.Join(", ", took.Select(t => t.ToString("0") + " ms")) + " (looking through the folder " + scan.ToString("0") + " ms, making the page " + build.ToString("0") + " ms)");
                Check(took.Min() < 200, "the Library opens without a hitch with " + many + " clips in it (" + took.Min().ToString("0") + " ms)");

                // what's on screen is really there, and nothing jumps while you scroll
                Func<ScrollViewer> sv = () => Part<ScrollViewer>(w, "clipsScroll");
                Func<List<LazyTile>> tiles = () => Under<LazyTile>(sv()).ToList();
                Func<List<LazyTile>> empty = () => tiles().Where(t => { double y = t.TranslatePoint(new Point(0, 0), sv()).Y; return t.Child == null && y + t.ActualHeight > 0 && y < sv().ViewportHeight; }).ToList();
                double tall = 0;
                Ui(() =>
                {
                    w.Navigate("clips"); w.UpdateLayout();
                    tall = sv().ExtentHeight;
                    int made = tiles().Count(t => t.Child != null);
                    Check(tiles().Count == 400 && made > 0 && made < 40 && empty().Count == 0, "only the clips you can see are made at first (" + made + " of " + tiles().Count + ", " + empty().Count + " gaps)");
                });
                Thread.Sleep(600);
                Ui(() =>
                {
                    int made = tiles().Count(t => t.Child != null);
                    Check(made < 80 && !tiles().Any(t => { double y = t.TranslatePoint(new Point(0, 0), sv()).Y; return t.Child == null && y + t.ActualHeight > 0 && y < sv().ViewportHeight * 1.5; }), "and the next ones are ready before you get there (" + made + " made)");
                });
                double worst = 0;
                int gaps = 0;
                foreach (double part in new[] { 0.1, 0.35, 0.8, 1.0, 0.5, 0.0 })
                {
                    double to = part;
                    worst = Math.Max(worst, Busiest(() => { sv().ScrollToVerticalOffset(sv().ScrollableHeight * to); w.UpdateLayout(); gaps += empty().Count; }, 350));
                }
                Ui(() => Check(gaps == 0, "scrolling anywhere never shows an empty place"));
                Check(worst < 200, "and never holds the window up (" + worst.ToString("0") + " ms at most)");
                Ui(() => { double now = sv().ExtentHeight; Check(Math.Abs(now - tall) < 1.5, "the page keeps its length as clips are made (" + tall.ToString("0.#") + ", then " + now.ToString("0.#") + ")"); });
                // sorted, searched and picked, with nothing scrolling
                Ui(() =>
                {
                    int wrong = 0;
                    foreach (string sort in new[] { "Oldest", "Largest", "Newest" })
                    {
                        Under<RadioButton>(w).First(r => r.IsVisible && sort.Equals(r.Content)).IsChecked = true;
                        w.UpdateLayout();
                        wrong += empty().Count;
                    }
                    Check(wrong == 0, "sorting leaves no empty places");
                });

                // ---- the pills along the top
                Ui(() =>
                {
                    TextBlock page = Part<TextBlock>(w, "topPage"), clips = Part<TextBlock>(w, "topClips"), name = Part<TextBlock>(w, "sideName");
                    Check(page.Text == "library" && clips.IsVisible && clips.Text == many + " clips" && name.IsVisible && name.Text.Length > 0, "the top bar says where you are and how many clips you have (" + page.Text + ", " + clips.Text + ")");
                    var cut = new List<string>();
                    var count = new List<string>();     // where the clip count is
                    var find = Under<TextBox>(w).First(t => t.IsVisible && t.FontFamily.Source.StartsWith("Cascadia"));
                    var finds = new HashSet<double>();  // where search is
                    double room = 0;
                    foreach (string key in new[] { "overlays", "clipping", "clips", "clipset", "capture", "utilities", "music", "configs", "crosshair", "home", "general" })
                    {
                        w.Navigate(key); w.UpdateLayout();
                        var pill = (FrameworkElement)VisualTreeHelper.GetParent(VisualTreeHelper.GetParent(page));
                        double left = pill.ActualWidth - page.TranslatePoint(new Point(page.ActualWidth, 0), pill).X;
                        if (page.Text.Length == 0 || left < 6) cut.Add(page.Text);
                        if (clips.IsVisible) count.Add(key);
                        finds.Add(Math.Round(find.TranslatePoint(new Point(0, 0), w).X));
                        room = Math.Max(room, left);
                    }
                    Check(string.Join(" ", count) == "clipping clips clipset", "how many clips you have is only up there in Clipping (" + string.Join(", ", count) + ")");
                    Check(finds.Count == 1, "and search stays where it is from page to page");
                    Check(cut.Count == 0, "every page's name fits up there" + (cut.Count == 0 ? "" : ": not " + string.Join(", ", cut)));
                    var box = Part<TextBox>(w, "searchBox");
                    Func<bool> hint = () => Under<TextBlock>(w).Any(t => t.Text == "ctrl f" && t.IsVisible);
                    bool before = hint();
                    box.Text = "replay"; w.UpdateLayout();
                    bool typing = hint();
                    box.Text = ""; w.UpdateLayout();
                    Check(before && !typing && hint(), "search shows Ctrl F until you type");
                    w.Width = 960; w.UpdateLayout();
                    var min = Part<Button>(w, "maxBtn");
                    Check(box.TranslatePoint(new Point(box.ActualWidth, 0), w).X + 10 < min.TranslatePoint(new Point(-40, 0), w).X, "and it all fits in the smallest window");
                });
            }
            finally
            {
                Ui(() => { if (w != null) w.Close(); if (parts) { core.Overlays = null; core.Crosshair = null; core.Music = null; } });
                S.ClipsFolder = clipsWas; S.ClipsGroup = groupWas; S.MaxStorageGB = limitWas;
                ClipNotes.FileName = notesWas; Recordings.FileName = recWas;
                try { Directory.Delete(d, true); } catch { }
            }
        }
    }
}
