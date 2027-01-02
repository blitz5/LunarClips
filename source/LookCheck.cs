using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Sovereign
{
    // Self-test: the eleven languages, menu scale and windows scale, and the colour of the app itself. Windows off the screen.
    static partial class SelfCheck
    {
        static void WordsTest(Core core)
        {
            var S = core.S;
            string themeWas = S.Theme, styleWas = S.StyleColour, languageWas = S.Language, firstWas = S.OpenFirst, accentWas = S.Accent, clipsWas = S.ClipsFolder, encoderWas = S.Encoder;
            int menuWas = S.MenuScale, smallWas = S.WindowScale;
            Action<string> speak = code => Ui(() => { S.Language = code; core.UseLook(); });
            MainWindow w = null, t = null;
            bool parts = false;
            double limitWas = S.MaxStorageGB;
            string lib = Path.Combine(dir, "words clips");
            try
            {
                for (int i = 0; i < 125; i++) { string f = Path.Combine(lib, i < 60 ? "Zebra Racing" : "Middle Quest", "clip " + i + ".mp4"); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllBytes(f, new byte[12345 * (i + 9)]); }
                S.ClipsFolder = lib; S.MaxStorageGB = 0; S.Encoder = "auto";
                Ui(() => { S.Theme = "dark"; S.StyleColour = ""; S.Language = "en"; S.MenuScale = 100; S.WindowScale = 100; core.UseLook(); });

                // ---- the list
                var lines = Lang.Lines(Lang.File()).ToList();
                Func<string, string> holes = s => string.Concat(Regex.Matches(s, @"\{\w\}").Cast<Match>().Select(m => m.Value).OrderBy(x => x));
                var bad = lines.Where(l => l.Length != Lang.All.Length || l.Any(p => p.Length == 0) || l.Any(p => holes(p) != holes(l[0]))).Select(l => l[0]).ToList();
                Check(lines.Count > 450 && bad.Count == 0, lines.Count + " texts, each in all " + Lang.All.Length + " languages with its numbers and names" + string.Concat(bad.Select(b => ", not " + b)));
                var twice = lines.GroupBy(l => l[0]).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
                Check(twice.Count == 0, "none of them twice" + string.Concat(twice.Select(b => ", but " + b)));

                // ---- how they're looked up
                string wrong = "";
                for (int i = 1; i < Lang.All.Length; i++)
                {
                    speak(Lang.All[i][0]);
                    string set = lines.First(l => l[0] == "Settings")[i], clips = lines.First(l => l[0] == "{n} clips")[i].Replace("{n}", "12"), on = lines.First(l => l[0] == "Replay on")[i], hi = lines.First(l => l[0] == "welcome back, {0}")[i].ToLowerInvariant().Replace("{0}", "Red");
                    if (Lang.T("Settings") != set || Lang.T("settings") != set.ToLowerInvariant() || Lang.T("SETTINGS") != set.ToUpperInvariant() || Lang.T("12 clips") != clips || Lang.T("Replay on  \u00B7  12 clips") != on + "  \u00B7  " + clips) wrong += " " + Lang.Now;
                    if (Lang.T("welcome back, Red").ToLowerInvariant() != hi.ToLowerInvariant() || !Lang.T("welcome back, Red").Contains("Red")) wrong += " " + Lang.Now + " (a name)";
                    if (Lang.T("Nobody wrote this down") != "Nobody wrote this down" || Lang.T("Best of clips") != "Best of clips" || Lang.T(Lang.Own("Home")).TrimEnd('\u200B') != "Home") wrong += " " + Lang.Now + " (not in the list)";
                }
                Check(wrong == "", "small, in capitals, with a number, a few in a row; a clip or a person called \"Home\" or \"Red\" keeps that name" + wrong);
                speak("en");
                Check(Lang.T("Settings") == "Settings" && Lang.Own("Home") == "Home" && Lang.Clean("xx") == "en", "in English nothing is touched");

                // ---- the windows: nothing cut off that isn't in English
                Ui(() =>
                {
                    if (core.Overlays == null) { parts = true; core.Overlays = new Overlays(core) { Live = false }; core.Crosshair = new Crosshairs(core) { Live = false }; core.Music = new MusicMonitor(core); }
                    w = new MainWindow(core) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, Width = 1000, Height = 680, ShowActivated = false, ShowInTaskbar = false };
                    w.Show();
                });
                Thread.Sleep(400);
                Func<HashSet<string>> cut = () =>
                {
                    var found = new HashSet<string>();
                    foreach (string page in new[] { "clipping", "clipset", "clips", "general", "capture", "audio", "hotkeys", "overlays", "music", "utilities", "configs" })
                    {
                        Ui(() => w.Navigate(page));
                        Thread.Sleep(60);
                        Ui(() =>
                        {
                            w.UpdateLayout();
                            foreach (var b in Under<TextBlock>(w))
                            {
                                if (!b.IsVisible || b.TextWrapping != TextWrapping.NoWrap || b.Text.Length < 2 || b.Inlines.Count > 1 || Lang.Written(b).StartsWith("Middle Quest")) continue;     // a long game name may be
                                var whole = new TextBlock { Text = Lang.Own(b.Text), FontFamily = b.FontFamily, FontSize = b.FontSize, FontWeight = b.FontWeight, FontStyle = b.FontStyle };
                                TextOptions.SetTextFormattingMode(whole, TextOptions.GetTextFormattingMode(b));
                                whole.Measure(new Size(4000, 400));
                                var clip = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(b);
                                if (whole.DesiredSize.Width > b.ActualWidth + 0.6 || clip != null && clip.Bounds.Width < b.ActualWidth - 0.6) found.Add(page + ": " + Lang.Written(b));
                            }
                        });
                    }
                    return found;
                };
                var english = cut();
                var inOthers = new List<string>();
                foreach (var one in Lang.All.Skip(1))
                {
                    speak(one[0]);
                    Ui(() => w.Restyle());
                    Thread.Sleep(150);
                    inOthers.AddRange(cut().Where(c => !english.Contains(c)).Select(c => one[0] + " " + c));
                }
                Check(inOthers.Count == 0, "nothing is cut off on eleven pages in the other languages" + (inOthers.Count > 0 ? ", except " + string.Join(" | ", inOthers.Take(25)) + " (" + inOthers.Count + ")" : ""));
                string menu = Ui2(() => string.Join(" ", Part<Dictionary<string, RadioButton>>(w, "navs").Values.SelectMany(n => Under<TextBlock>(n)).Where(b => b.Text.Length > 1 || b.Text.Length == 1 && b.Text[0] < 0xE000).Select(b => b.Text)));
                Check(menu.Contains("音乐") && !menu.Contains("Music"), "the menu in the last one: " + menu);
                var hit = Ui2(() => MainWindow.Find(w.SearchIndex(), "音乐", 8).Select(h => h.Title).FirstOrDefault()); var hitEnglish = Ui2(() => MainWindow.Find(w.SearchIndex(), "menu scale", 8).Select(h => h.Title).FirstOrDefault());
                Check(hit != null && hitEnglish == "Menu scale", "you can search in that language and in English (" + hit + ", " + hitEnglish + ")");
                speak("en");
                Ui(() => w.Restyle());

                // ---- how big
                Ui(() => { w.Navigate("general"); w.Width = 1000; w.Height = 680; w.UpdateLayout(); w.ScrollDown(700); w.UpdateLayout(); });
                Func<string> size = () => Ui2(() => { w.UpdateLayout(); var c = (FrameworkElement)w.Content; return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0}x{1:0}, inside {2:0}, at least {3:0}x{4:0}", w.Width, w.Height, c.ActualWidth, w.MinWidth, w.MinHeight); });
                Func<double> down = () => Ui2(() => ((ScrollViewer)Part<ContentControl>(w, "host").Content).VerticalOffset);
                string was = size(); double from = down();
                Ui(() => { S.MenuScale = 90; w.Restyle(); }); Thread.Sleep(200);
                string smaller = size();
                Ui(() => { S.MenuScale = 110; w.Restyle(); }); Thread.Sleep(200);
                string bigger = size(); double still = down();
                Check(was == "1000x680, inside 1000, at least 960x640" && smaller == "900x612, inside 1000, at least 864x576" && bigger == "1100x748, inside 1000, at least 1056x704", "menu scale: the window and all in it, " + smaller + " / " + was + " / " + bigger);
                Check(from > 500 && Math.Abs(still - from) < 40 && Ui2(() => w.Current) == "general", "you stay where you were on the page");
                Check(Ui2(() => ((ScaleTransform)Zoom.Of((FrameworkElement)w.Content)).ScaleX) == 1.1, "and its pop-ups are as big");
                Ui(() => { S.MenuScale = 100; w.Restyle(); });
                Check(size() == was, "back to 100% it's as it was");
                Check(Zoom.Menu(0, new Size(1920, 1040)) == 1 && Zoom.Menu(0, new Size(3840, 2120)) == 1.5 && Zoom.Menu(150, new Size(1920, 1040)) == 1.5 && Zoom.Menu(200, new Size(1920, 1040)) == 1.6 && Zoom.Menu(0, new Size(1024, 560)) < 0.9,
                    "by itself: normal here, bigger on a 4K screen without Windows' own scaling, and never bigger than the screen");
                Ui(() => { t = new MainWindow(core, true) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, ShowActivated = false, ShowInTaskbar = false }; t.Show(); });
                double w1 = Ui2(() => t.Width);
                Ui(() => { S.MenuScale = 90; t.Restyle(); });
                Check(Math.Abs(Ui2(() => t.Width) - w1 * 0.9) < 1, "Enhancements the same");
                Ui(() => { S.MenuScale = 100; t.Restyle(); t.Close(); t = null; });

                // ---- the small windows
                Func<double> tray = () => Ui2(() => { var m = new TrayMenu(core); var c = (FrameworkElement)m.Content; c.Measure(new Size(2000, 2000)); double h = c.DesiredSize.Height; m.Close(); return h; });
                double one1 = tray();
                Ui(() => { S.WindowScale = 150; core.UseLook(); });
                double one2 = tray();
                Check(one1 > 200 && Math.Abs((one2 - 36) / (one1 - 36) - 1.5) < 0.02, "windows scale: the menu by the clock, " + one1.ToString("0") + " and " + one2.ToString("0") + " high");
                Ui(() => { S.WindowScale = 100; core.UseLook(); });

                // ---- the colour
                Func<string, string, string> shown = (theme, hex) => Ui2(() => { S.Theme = theme; S.StyleColour = hex; w.Restyle(); return Themes.AccentHex; });
                string d0 = shown("dark", ""), d1 = shown("dark", "#4ADE80"), d2 = shown("dark", "#100020"), l0 = shown("light", ""), l1 = shown("light", "#FFD166");
                Check(d0 == "#F4F4F6" && d1 == "#4ADE80" && l0 == "#1C1C1F", "white on dark, black on light, or your colour");
                Check(Contrast(d2, "#0B0B0D") > 2 && Contrast(l1, "#FFFFFF") > 2, "one you couldn't see is made lighter or darker: " + d2 + ", " + l1);
                Check(S.Accent == accentWas, "your overlays keep theirs");
                var odd = new AppSettings { StyleColour = "nonsense", Language = "klingon", MenuScale = 4000, WindowScale = -3, OpenFirst = "both" };
                odd.Normalize();
                Check(odd.StyleColour == "" && odd.Language == "en" && odd.MenuScale == 0 && odd.WindowScale == 100 && odd.OpenFirst == "ask", "a settings file with nonsense in it gives the normal look");
            }
            finally
            {
                Ui(() =>
                {
                    S.Theme = themeWas; S.StyleColour = styleWas; S.Language = languageWas; S.MenuScale = menuWas; S.WindowScale = smallWas; S.OpenFirst = firstWas; S.ClipsFolder = clipsWas; S.MaxStorageGB = limitWas; S.Encoder = encoderWas;
                    core.UseLook();
                    if (w != null) w.Close();
                    if (t != null) t.Close();
                    if (parts) { core.Overlays = null; core.Crosshair = null; core.Music = null; }
                });
            }
        }
    }
}
