using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Sovereign
{
    /// <summary>One thing search can find: a setting (a row on a page), a section, or a page.</summary>
    public class SearchHit
    {
        public string Page = "", PageName = "", Title = "", Desc = "", Also = "", Kind;   // Also: words it's found by but that aren't shown; Kind: which of the Overlays pages
        public int Score;
    }

    partial class MainWindow
    {
        TextBox searchBox;
        Popup searchPopup;
        StackPanel searchList;
        List<SearchHit> searchIndex;
        DateTime searchIndexAt;
        int searchPick;
        List<SearchHit> searchShown = new List<SearchHit>();

        /// <summary>The pages search looks through, and their names. Home, Clips and Overlays aren't built to be read
        /// (they start previews), so Overlays' sources are listed by hand.</summary>
        static readonly string[][] SearchPages =
        {
            new[] { "crosshair", "Crosshair" }, new[] { "music", "Music" }, new[] { "utilities", "Utilities" },
            new[] { "configs", "Configs" }, new[] { "capture", "Settings · Capture" }, new[] { "audio", "Settings · Audio" },
            new[] { "hotkeys", "Settings · Replay & hotkeys" }, new[] { "general", "Settings · General" }, new[] { "games", "Settings · Games" }, new[] { "about", "Settings · About" }
        };

        static readonly string[][] OverlayEntries =   // which of its pages, what it's called, what it's about
        {
            new[] { "cards", "Overlays", "Put things on top of your screen so they're in your clips." },
            new[] { "cards", "Keyboard and mouse presets", "Ready-made keys, mice and mouse pads to pick from, and pictures of real mice." },
            new[] { "cards", "Overlay colour", "One colour for all your overlays." },
            new[] { "screen", "Arrange overlays", "Move them, lock them and choose which is on top." },
            new[] { "wasd", "WASD", "WASD, arrows, numbers and more, as you press them." },
            new[] { "clicks", "Clicks", "Your left and right mouse buttons, and clicks a second (CPS)." },
            new[] { "mice", "Mouse", "A mouse that shows your clicks, drawn by Sovereign or a picture of a real one." },
            new[] { "board", "Whole keyboard", "The whole keyboard, as you type on it." },

            new[] { "path", "Mouse pad", "Draws how your mouse moves." },

            new[] { "pictures", "Pictures and GIFs", "Add a picture or GIF on top of your screen." },
            new[] { "cam", "Hand cam", "Your camera, round or with rounded corners." },
            new[] { "stats", "Performance", "FPS, CPU, GPU, memory and ping on your screen." },
            new[] { "song", "Music player", "What's playing: the cover, the song and how far into it you are." },
            new[] { "bars", "Visualizer", "Bars that move to your music." },
            new[] { "lyrics", "Lyrics", "The line being sung." },
            new[] { "look", "Colour set on your saves", "A .cube colour set on everything you save." }
        };

        /// <summary>Settings that explain themselves have no line of their own, so these are the other words people look for them with.</summary>
        static readonly Dictionary<string, string> OtherWords = new Dictionary<string, string>
        {
            { "Look", "theme colours" }, { "Colour", "theme accent style" }, { "Menu scale", "zoom bigger smaller size ui" }, { "Windows scale", "zoom bigger smaller size ui loader" }, { "Language", "translate espanol portugues francais deutsch spanish french german" }, { "Open first", "start loader" }, { "Display", "screen monitor" }, { "Resolution", "size smaller files" }, { "Encoder", "graphics card gpu" }, { "Quality", "sharp file size" },
            { "Record game and desktop audio", "sound speakers headset" }, { "Record microphone", "voice mic" }, { "Output device", "speakers headset sound" },
            { "Instant replay", "background buffer" }, { "Replay length", "seconds minutes buffer" }, { "Start / stop recording", "record hotkey" }, { "Take screenshot", "png picture hotkey" },
            { "A folder for each game", "sort" }, { "Split long recordings", "several files size" }, { "Pop-up notification", "toast preview message" }, { "Sounds", "chime volume" },
            { "Start with Windows", "startup boot tray" }, { "Start minimized", "startup tray" }, { "Remember me", "sign in login" }, { "Overlay colour", "accent" },
            { "Log", "problem not working help" }, { "Reset settings", "default" }, { "Player", "song cover buttons spotify" }, { "Visualizer", "bars" }, { "Shrink for Discord", "smaller compress size" },
            { "Get the sound as MP3", "music audio" }, { "Gap", "space middle" }, { "Outline", "edge" }, { "Use a code", "friend share" }, { "Motion blur", "smooth shutter cinematic fps" }
        };

        /// <summary>The search box along the top (Ctrl+F jumps to it).</summary>
        FrameworkElement SearchBox()
        {
            var box = new TextBox { Style = UI.S("TopInput"), Height = PillHeight - 2, FontSize = 12.5, FontFamily = Mono };
            var inside = UI.WithPlaceholder(box, "search");
            var words = (TextBlock)inside.Children[2];
            words.FontFamily = Mono;
            words.FontSize = 12.5;
            ((TextBlock)inside.Children[1]).Foreground = words.Foreground = UI.B("DimBrush");
            // the keys that jump here, until you type
            var keys = MonoText("ctrl f", "MutedBrush");
            keys.FontSize = 11;
            var cap = new Border { BorderBrush = UI.B("LineBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(0, 0, 6, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Child = keys };
            inside.Children.Add(cap);
            box.TextChanged += (s, e) => cap.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var wrap = Pill(inside, null, null);
            wrap.Padding = new Thickness(0);
            wrap.Width = 230;
            box.GotKeyboardFocus += (s, e) => wrap.BorderBrush = UI.B("AccentBrush");
            box.LostKeyboardFocus += (s, e) => wrap.BorderBrush = UI.B("SoftLineBrush");
            searchBox = box;
            searchList = new StackPanel { Margin = new Thickness(5) };
            var card = new Border
            {
                Background = UI.B("PopupBrush"), BorderBrush = UI.B("PopupLineBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                Width = 380, Child = new ScrollViewer { Content = searchList, MaxHeight = 430, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
                Margin = new Thickness(0, 4, 10, 10), Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Opacity = 0.35 }
            };
            searchPopup = new Popup { PlacementTarget = wrap, Placement = PlacementMode.Bottom, AllowsTransparency = true, StaysOpen = true, Child = card, HorizontalOffset = 0 };
            box.TextChanged += (s, e) => ShowSearch();
            box.GotKeyboardFocus += (s, e) => { if (box.Text.Trim().Length > 0) ShowSearch(); };
            box.LostKeyboardFocus += (s, e) => Dispatcher.BeginInvoke(new Action(() => { if (!searchList.IsKeyboardFocusWithin && !searchPopup.IsMouseOver) searchPopup.IsOpen = false; }), DispatcherPriority.Input);
            box.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { box.Text = ""; searchPopup.IsOpen = false; Keyboard.ClearFocus(); e.Handled = true; }
                else if (e.Key == Key.Down && searchShown.Count > 0) { searchPick = Math.Min(searchShown.Count - 1, searchPick + 1); DrawSearch(); e.Handled = true; }
                else if (e.Key == Key.Up && searchShown.Count > 0) { searchPick = Math.Max(0, searchPick - 1); DrawSearch(); e.Handled = true; }
                else if (e.Key == Key.Enter && searchShown.Count > 0) { GoTo(searchShown[Math.Max(0, searchPick)]); e.Handled = true; }
            };
            return wrap;
        }

        /// <summary>Everything search can find. Built by reading the pages (made off-screen, never shown), and again
        /// when it's a couple of minutes old, so new macros and configs are in it.</summary>
        public List<SearchHit> SearchIndex()
        {
            if (searchIndex != null && (DateTime.UtcNow - searchIndexAt).TotalMinutes < 2) return searchIndex;
            var list = new List<SearchHit>();
            foreach (var e in OverlayEntries) list.Add(new SearchHit { Page = "overlays", PageName = "Overlays", Title = e[1], Desc = e[2], Kind = e[0] });
            list.Add(new SearchHit { Page = LibraryTab, PageName = "Clipping", Title = "Clips", Desc = "The library of your clips, recordings and screenshots." });
            list.Add(new SearchHit { Page = CaptureTab, PageName = "Clipping", Title = "Live preview and recording", Desc = "Your screen as Sovereign records it, instant replay, record and screenshot." });
            list.Add(new SearchHit { Page = ClipSetTab, PageName = "Clipping", Title = "Clip settings", Desc = "Replay length, picture, sound, folder and shortcuts together." });
            list.Add(new SearchHit { Page = "home", PageName = "Home", Title = "Home", Desc = "Instant replay, and your newest clips." });
            var keepTick = pageTick; var keepMeters = meterTick; var keepKeys = pageKey;
            foreach (var p in SearchPages)
            {
                try
                {
                    var page = BuildPage(p[0]);
                    var sv = page as ScrollViewer;
                    if (sv != null && sv.Content is StackPanel) UI.GroupRows((StackPanel)sv.Content, true, x => { });
                    list.Add(new SearchHit { Page = p[0], PageName = p[1], Title = p[1].Replace("Settings · ", ""), Desc = PageSubtitle(page) });
                    if (p[0] == "configs") foreach (string t in new[] { "Save Config", "Load Config", "Import Config" }) list.Add(new SearchHit { Page = p[0], PageName = p[1], Title = t, Desc = "", Also = "setup profile preset friend id code auto load start" });
                    foreach (var row in Logical(page).OfType<Border>().Where(b => "row".Equals(b.Tag)))
                    {
                        string title, desc;
                        RowText(row, out title, out desc);
                        if (title.Length > 0 && !list.Any(h => h.Page == p[0] && h.Title == title)) 
                        {
                            string also;
                            OtherWords.TryGetValue(title, out also);
                            list.Add(new SearchHit { Page = p[0], PageName = p[1], Title = title, Desc = desc, Also = also + " " + string.Join(" ", Logical(row).OfType<RadioButton>().Select(r => r.Content as string)) });
                        }
                    }
                }
                catch (Exception ex) { Log.Write("Search index " + p[0] + ": " + ex.Message); }
            }
            pageTick = keepTick; meterTick = keepMeters; pageKey = keepKeys;
            searchIndex = list;
            searchIndexAt = DateTime.UtcNow;
            return list;
        }

        static string PageSubtitle(FrameworkElement page)
        {
            var sv = page as ScrollViewer;
            var body = sv != null ? sv.Content as StackPanel : null;
            return body != null ? body.Tag as string ?? "" : "";
        }

        /// <summary>A row's title and description: the line under it, or what it says when you point at it.</summary>
        static void RowText(Border row, out string title, out string desc)
        {
            title = ""; desc = "";
            var texts = Logical(row).OfType<TextBlock>().Where(t => !string.IsNullOrWhiteSpace(t.Text) && t.FontFamily != null && !t.FontFamily.Source.Contains("Icons") && !t.FontFamily.Source.Contains("MDL2")).Take(2).ToList();
            if (texts.Count > 0) title = Lang.Written(texts[0]).Trim();
            if (texts.Count > 1 && texts[1].Style == UI.S("Dim")) desc = Lang.Written(texts[1]).Trim();
            var hint = Logical(row).OfType<StackPanel>().FirstOrDefault(p => "hint".Equals(p.Tag));
            if (hint != null) desc = hint.ToolTip as string ?? desc;
        }

        static IEnumerable<DependencyObject> Logical(DependencyObject root)
        {
            var stack = new Stack<DependencyObject>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var d = stack.Pop();
                yield return d;
                var kids = new List<DependencyObject>();
                foreach (object o in LogicalTreeHelper.GetChildren(d)) { var dd = o as DependencyObject; if (dd != null) kids.Add(dd); }
                for (int i = kids.Count - 1; i >= 0; i--) stack.Push(kids[i]);
            }
        }

        /// <summary>The best matches for what's typed: every word has to be in the title, its description or the page's
        /// name; a match in the title counts most.</summary>
        public static List<SearchHit> Find(List<SearchHit> index, string query, int most)
        {
            var words = (query ?? "").ToLowerInvariant().Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return new List<SearchHit>();
            var hits = new List<SearchHit>();
            foreach (var h in index)
            {
                string title = h.Title.ToLowerInvariant(), all = title + " " + h.Desc.ToLowerInvariant() + " " + h.Also.ToLowerInvariant() + " " + h.PageName.ToLowerInvariant();
                if (Lang.Now != "en") { title = Lang.T(h.Title).ToLowerInvariant() + " " + title; all += " " + title + " " + Lang.T(h.Desc).ToLowerInvariant() + " " + Lang.T(h.PageName).ToLowerInvariant(); }
                if (!words.All(w => all.Contains(w))) continue;
                int score = 0;
                foreach (var w in words)
                {
                    if (title.StartsWith(w)) score += 30;
                    else if (title.Contains(" " + w)) score += 20;
                    else if (title.Contains(w)) score += 12;
                    else if (h.PageName.ToLowerInvariant().Contains(w)) score += 6;
                    else score += 2;
                }
                if (h.Title == h.PageName.Replace("Settings · ", "") && words.Any(w => title.Contains(w))) score += 4;   // the page itself, when it's the page asked for
                hits.Add(new SearchHit { Page = h.Page, PageName = h.PageName, Title = h.Title, Desc = h.Desc, Kind = h.Kind, Score = score });
            }
            return hits.OrderByDescending(h => h.Score).ThenBy(h => h.Title.Length).Take(most).ToList();
        }

        void ShowSearch()
        {
            string q = searchBox.Text.Trim();
            if (q.Length == 0) { searchPopup.IsOpen = false; searchShown.Clear(); return; }
            searchShown = Find(SearchIndex(), q, 8);
            searchPick = 0;
            DrawSearch();
            searchPopup.IsOpen = true;
        }

        void DrawSearch()
        {
            searchList.Children.Clear();
            if (searchShown.Count == 0)
            {
                searchList.Children.Add(new TextBlock { Text = "Nothing found", Foreground = UI.B("DimBrush"), FontSize = 12.5, Margin = new Thickness(12, 10, 12, 10) });
                return;
            }
            for (int i = 0; i < searchShown.Count; i++)
            {
                var h = searchShown[i];
                var sp = new StackPanel();
                var top = new DockPanel();
                var where = new TextBlock { Text = h.PageName, FontSize = 11, Foreground = UI.B("MutedBrush"), Margin = new Thickness(10, 1, 0, 0) };
                DockPanel.SetDock(where, Dock.Right);
                top.Children.Add(where);
                top.Children.Add(new TextBlock { Text = h.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
                sp.Children.Add(top);
                if (h.Desc.Length > 0) sp.Children.Add(new TextBlock { Text = h.Desc, FontSize = 11.5, Foreground = UI.B("DimBrush"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });
                bool on = i == searchPick;
                var item = new Border { Child = sp, Padding = new Thickness(10, 7, 10, 8), CornerRadius = new CornerRadius(7), Cursor = Cursors.Hand, Background = on ? UI.B("AccentSoftBrush") : Brushes.Transparent };
                int index = i;
                item.MouseEnter += (s, e) => { if (index != searchPick) item.Background = UI.B("ComboItemHoverBrush"); };
                item.MouseLeave += (s, e) => { if (index != searchPick) item.Background = Brushes.Transparent; };
                item.MouseLeftButtonUp += (s, e) => GoTo(h);
                searchList.Children.Add(item);
            }
        }

        /// <summary>Opens the page, scrolls to the setting and lights it up for a moment.</summary>
        public void GoTo(SearchHit h)
        {
            searchPopup.IsOpen = false;
            searchBox.Text = "";
            Keyboard.ClearFocus();
            if (h.Page == "overlays") { OpenKind(h.Kind ?? "cards"); return; }
            Navigate(h.Page);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var page = host.Content as DependencyObject;
                if (page == null) return;
                var row = Logical(page).OfType<Border>().FirstOrDefault(b =>
                {
                    if (!"row".Equals(b.Tag)) return false;
                    string t, d; RowText(b, out t, out d);
                    return t == h.Title;
                });
                if (row == null) return;
                row.BringIntoView(new Rect(0, -60, row.ActualWidth, row.ActualHeight + 120));
                var glow = new SolidColorBrush(Color.FromArgb(0, core.AccentColor.R, core.AccentColor.G, core.AccentColor.B));
                var keep = row.Background;
                row.Background = glow;
                var a = new ColorAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(1800) };
                a.KeyFrames.Add(new LinearColorKeyFrame(Color.FromArgb(0x40, core.AccentColor.R, core.AccentColor.G, core.AccentColor.B), KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(250))));
                a.KeyFrames.Add(new LinearColorKeyFrame(Color.FromArgb(0x40, core.AccentColor.R, core.AccentColor.G, core.AccentColor.B), KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1000))));
                a.KeyFrames.Add(new LinearColorKeyFrame(Color.FromArgb(0, core.AccentColor.R, core.AccentColor.G, core.AccentColor.B), KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1800))));
                a.Completed += (s, e) => row.Background = keep;
                glow.BeginAnimation(SolidColorBrush.ColorProperty, a);
            }), DispatcherPriority.Loaded);
        }
    }
}
