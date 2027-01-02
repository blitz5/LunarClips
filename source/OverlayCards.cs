using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Sovereign
{
    /// <summary>One kind of overlay: a card on the Overlays page, and a page of its own to set it up.</summary>
    class OverlayKind
    {
        public string Id, Name, Desc, Glyph;
        public string First;    // the look it starts with, where there are ready-made ones to pick from; null: there aren't
        public string Source;   // its name on your list, where there's only ever one
        public string[][] Sorts = new string[0][];   // the sorts of looks it has: their group in Presets, what that's called here, and the look it starts with

        OverlayKind With(params string[][] sorts) { Sorts = sorts; return this; }
        static OverlayKind Looks(string id, string name, string desc, string glyph, string first) { return new OverlayKind { Id = id, Name = name, Desc = desc, Glyph = glyph, First = first }; }
        static OverlayKind One(string id, string name, string desc, string glyph) { return new OverlayKind { Id = id, Name = name, Desc = desc, Glyph = glyph, Source = id }; }

        public static readonly OverlayKind[] All =
        {
            Looks("keyboard", "Keyboard", "WASD, or all of your keys", "\uEC31", "w-dark").With(new[] { "wasd", "WASD", "w-dark" }, new[] { "board", "Full", "b-dark" }),
            Looks("mice", "Mouse", "Mice and mouse pads", "\uE962", "m-low").With(new[] { "mice", "Mice", "m-low" }, new[] { "path", "Mouse pads", "kp-light" }),
            Looks("clicks", "LMB / RMB", "Click indicators", "\uE8B0", "lr-glow").With(new[] { "clicks", "Clicks", "lr-glow" }),
            One(Overlays.StatsId, "Performance", "FPS, CPU, GPU and ping", "\uE9D9"),
            new OverlayKind { Id = Overlays.MusicKind, Name = "Music", Desc = "Player, visualizer and lyrics", Glyph = "\uEC4F", Source = Overlays.SongId },

            One(Overlays.CamId, "Hand cam", "Your camera", "\uE714"),
            new OverlayKind { Id = "pictures", Name = "Pictures", Desc = "Your own pictures and GIFs", Glyph = "\uEB9F" },
            One(Overlays.LookId, "Colour set", "Colours what you save", "\uE790")
        };

        /// <summary>The ones most people use: they have the big cards, and "Turn all on" puts them on your screen when you have
        /// nothing yet. The rest are a line of small ones under them.</summary>
        public static readonly OverlayKind[] Main = All.Take(5).ToArray();

        /// <summary>A kind by its name, or by that of one of its sorts of looks.</summary>
        public static OverlayKind Find(string id) { if (Overlays.IsMusic(id)) id = Overlays.MusicKind; return All.FirstOrDefault(k => k.Id == id) ?? All.FirstOrDefault(k => k.Sorts.Any(s => s[0] == id)); }

        /// <summary>Which kind something on your list is.</summary>
        public static string Of(string source) { var k = Find(SortOf(source)); return k == null ? null : k.Id; }

        /// <summary>Which sort of its kind something on your list is. For what has no ready-made looks, that's the kind.</summary>
        public static string SortOf(string source)
        {
            if (source == null) return null;
            if (Overlays.IsPreset(source)) { var p = Overlays.PresetOf(source); return p == null ? null : p.Group; }
            if (Overlays.IsCover(source)) return "pictures";
            if (Overlays.IsMusic(source)) return Overlays.MusicKind;
            return source == Overlays.InputId || source == Overlays.KeysId || source == Overlays.WasdId ? "wasd" : source == Overlays.MouseId ? "mice" : source;
        }

        /// <summary>The look it starts with: a picture of a real mouse if you have one, or Sovereign's own.</summary>
        public Preset Start { get { return Sorts.Length == 0 ? null : StartOf(Sorts[0][0]); } }

        /// <summary>The same for one sort of looks.</summary>
        public static Preset StartOf(string sort)
        {
            var s = All.SelectMany(k => k.Sorts).FirstOrDefault(x => x[0] == sort);
            return s == null ? null : Presets.All.FirstOrDefault(p => p.Group == sort && p.Photo != null) ?? Presets.Find(s[2]) ?? Presets.All.First(p => p.Group == sort);
        }
    }

    /// <summary>One overlay, as big as fits, away from the rest of your screen. Keys and mice light up as you press yours,
    /// and it can play a few seconds of someone playing.</summary>
    class CloseUp : Grid, IInputView
    {
        readonly double most;   // the most it's enlarged
        readonly DispatcherTimer play = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(30) };
        IInputView input;
        Viewbox box;
        int beat, held;         // held: the key that's down in the picture before you press one yourself (0: none, -1: only the click)
        bool posing;

        public FrameworkElement Art { get; private set; }
        public bool Playing { get { return play.IsEnabled; } }
        public bool Lights { get { return input != null; } }

        public CloseUp(double most)
        {
            this.most = most;
            ClipToBounds = true;
            Background = Back;
            SizeChanged += (s, e) => Fit();
            play.Tick += (s, e) => { if (beat >= Demo.Round) Stop(); else Demo.Step(input, beat++); };
            Unloaded += (s, e) => { if (play.IsEnabled) Stop(); };
        }

        internal static readonly Brush Back = Frozen(new LinearGradientBrush(Color.FromRgb(0x5A, 0x5B, 0x61), Color.FromRgb(0x2B, 0x2C, 0x30), 90));
        static Brush Frozen(Brush b) { b.Freeze(); return b; }

        /// <summary>Shows another one, with a key and a click held down so you see its colours.</summary>
        public void Show(FrameworkElement art)
        {
            play.Stop();
            LetGo();
            posing = false;
            if (box != null) { box.Child = null; Children.Remove(box); }
            Art = art;
            input = art as IInputView;
            box = new Viewbox { Child = art, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
            Children.Insert(0, box);
            Fit();
            Pose(true);
        }

        void Fit()
        {
            if (box == null || ActualWidth < 20 || ActualHeight < 20) return;
            var k = Art as KeysView;
            double trim = k == null ? 0 : Math.Max(0, k.Edge - 14), w = Art.Width - trim * 2, h = Art.Height - trim * 2;   // the room for its glow may go past the edge
            double grow = Math.Min(most, Math.Min(ActualWidth * 0.86 / w, ActualHeight * 0.76 / h));
            box.Width = Art.Width * grow;
            box.Height = Art.Height * grow;
            double top = (ActualHeight - box.Height) / 2;

            box.Margin = new Thickness((ActualWidth - box.Width) / 2, top, -900, -900);
            if (Outline == null) return;
            double off = trim * grow - 16;      // a little room round what you see of it
            Outline.Margin = new Thickness(Math.Round(Math.Max(3, box.Margin.Left + off)), Math.Round(Math.Max(3, top + off)), 0, 0);
            Outline.Width = Math.Round(Math.Max(20, Math.Min(ActualWidth - Outline.Margin.Left - 3, box.Width - off * 2)));
            Outline.Height = Math.Round(Math.Max(20, Math.Min(ActualHeight - Outline.Margin.Top - 3, box.Height - off * 2)));
        }

        Rectangle Outline;      // the dashes round it

        /// <summary>Dashes round it, on its own page.</summary>
        public void Dash()
        {
            Outline = new Rectangle { Stroke = UI.Hex("#80FFFFFF"), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 5, 4 }, RadiusX = 8, RadiusY = 8, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
            Children.Add(Outline);
        }

        void Pose(bool on)
        {
            if (input == null || on == posing) return;
            if (on)
            {
                var k = Art as KeysView;
                held = k != null ? new[] { 0x57, 0x44, 0x5A, 0x26, 0x35, 0x65, 0x20 }.FirstOrDefault(k.Keys.Contains) : 0x57;
            }
            posing = on;
            if (held != 0) input.Press(held, on);
            input.Button(0, on);
        }

        public void Play()
        {
            if (input == null) return;
            if (play.IsEnabled) Stop();
            Pose(false);
            beat = 0;
            play.Start();
        }

        public void Stop()
        {
            play.Stop();
            if (input == null) return;
            Demo.LetGo(input);
            Pose(true);
        }

        /// <summary>You're pressing something yourself: whatever it was showing makes way.</summary>
        void Mine()
        {
            if (play.IsEnabled) { play.Stop(); Demo.LetGo(input); }
            if (posing) Pose(false);
        }

        readonly HashSet<int> mine = new HashSet<int>();     // what you're holding yourself: keys, and mouse buttons as 1000 and up
        public void Press(int vk, bool down) { if (input == null) return; if (down) { Mine(); mine.Add(vk); } else mine.Remove(vk); input.Press(vk, down); }
        public void Button(int i, bool down) { if (input == null) return; if (down) { Mine(); mine.Add(1000 + i); } else mine.Remove(1000 + i); input.Button(i, down); }

        /// <summary>You went to another window: nothing stays held here.</summary>
        public void LetGo() { foreach (int k in mine.ToList()) if (k >= 1000) Button(k - 1000, false); else Press(k, false); }

        public void Wheel(int delta) { if (input != null) input.Wheel(delta); }
        public void Move(int dx, int dy) { if (input != null && !play.IsEnabled) input.Move(dx, dy); }
        public bool Traces { get { var k = Art as KeysView; return k != null && k.Pad != null; } }
    }

    /// <summary>A few seconds of someone playing: when each thing goes down and comes up again, in 30 ms steps.</summary>
    static class Demo
    {
        static readonly int[][] Tune =
        {
            new[] { 0x57, 4, 58 }, new[] { 0x41, 14, 26 }, new[] { 0x44, 34, 50 }, new[] { 0x20, 40, 46 }, new[] { 0x10, 8, 30 }, new[] { 0x51, 60, 66 }, new[] { 0x31, 68, 73 }, new[] { 0x45, 74, 80 }, new[] { 0x53, 78, 92 },
            new[] { 0x52, 86, 91 }, new[] { 0x26, 6, 40 }, new[] { 0x27, 28, 60 }, new[] { 0x4B, 18, 24 }, new[] { 0x4A, 44, 50 }, new[] { 0x5A, 12, 18 }, new[] { 0x58, 30, 36 }, new[] { 0x65, 20, 28 }, new[] { 0x32, 52, 57 }, new[] { 0x46, 54, 60 }
        };
        static readonly int[][] Clicks = { new[] { 0, 10, 13 }, new[] { 0, 22, 25 }, new[] { 0, 31, 34 }, new[] { 0, 42, 56 }, new[] { 1, 26, 40 }, new[] { 1, 70, 76 }, new[] { 3, 62, 67 }, new[] { 4, 80, 85 }, new[] { 2, 88, 92 } };
        public const int Round = 100;

        public static void Step(IInputView v, int beat)
        {
            if (v == null) return;
            int at = beat % Round;
            foreach (var k in Tune) { if (k[1] == at) v.Press(k[0], true); if (k[2] == at) v.Press(k[0], false); }
            foreach (var k in Clicks) { if (k[1] == at) v.Button(k[0], true); if (k[2] == at) v.Button(k[0], false); }
            if (at == 46 || at == 48 || at == 50) v.Wheel(120);
            if (at == 64 || at == 66) v.Wheel(-120);
            double a = beat * 0.11;
            if (at < 78) v.Move((int)(26 * Math.Cos(a) + 8 * Math.Cos(a * 2.7)), (int)(20 * Math.Sin(a * 1.4)));
        }

        /// <summary>Everything it may be holding comes up.</summary>
        public static void LetGo(IInputView v)
        {
            if (v == null) return;
            foreach (var k in Tune) v.Press(k[0], false);
            foreach (var k in Clicks) v.Button(k[0], false);
        }
    }

    partial class MainWindow
    {
        internal string OverlayView = "cards";   // what the Overlays page shows: "cards", "screen" (all of them on your screen) or one kind's own page
        bool stageScreen;                        // a kind's page shows your screen rather than the close-up

        /// <summary>What you have of one kind, top first.</summary>
        internal List<string> OverlaysOf(string kind) { return core.Overlays.Order().Where(x => OverlayKind.Of(x) == kind).ToList(); }

        string looksSort;                        // which sort of looks its page shows

        /// <summary>Opens the page of one kind (or of one sort of its looks), or of everything on your screen ("screen"), or all the cards ("cards").</summary>
        internal void OpenKind(string kind)
        {
            var k = OverlayKind.Find(kind);
            if (Overlays.IsMusic(kind)) SelectedSource = kind;
            looksSort = kind;
            OverlayView = k == null ? kind : k.Id;
            Navigate("overlays");
        }

        /// <summary>Opens a kind's page with the one its card shows, among the looks that one is from.</summary>
        internal void OpenCard(OverlayKind kind)
        {
            SelectedSource = CardPick(kind);
            OpenKind(OverlayKind.SortOf(SelectedSource) ?? kind.Id);
        }

        /// <summary>Opens the page where this one is set up. While you're arranging them all, it's just picked there.</summary>
        internal void OpenOverlay(string id)
        {
            SelectedSource = id;
            if (Current == "overlays" && OverlayView == "screen") { Reload(); return; }
            OpenKind(OverlayKind.SortOf(id) ?? "cards");
        }

        readonly Dictionary<string, List<string>> hid = new Dictionary<string, List<string>>();   // what was showing of each kind before it was turned off

        /// <summary>Hides what's showing of one kind, or shows it again: the ones that were showing before, or else the one on
        /// its card. With nothing yet, it adds the one it starts with.</summary>
        internal void TurnKind(string kind, bool on)
        {
            var ov = core.Overlays;
            var k = OverlayKind.Find(kind);
            kind = k.Id;
            var has = OverlaysOf(kind);
            if (!on) KeepShown(k);
            if (has.Count > 0)
            {
                var these = !on ? has : has.Where(x => hid.ContainsKey(kind) && hid[kind].Contains(x)).ToList();
                if (these.Count == 0) { if (kind == Overlays.MusicKind) these = has; else these.Add(CardPick(k)); }
                foreach (string id in these) if (ov.IsOn(id) != on) ov.SetOn(id, on);
            }
            else if (!on) return;
            else if (k.First != null)
            {
                string id = Overlays.PresetPrefix + k.Start.Id, colour = StartColour(k.Start);
                ov.AddPreset(k.Start.Id);
                if (colour.Length > 0 && ov.UseOf(id) != null && ov.UseOf(id).Colour.Length == 0) ov.ChangePreset(id, x => x.Colour = colour);
                SelectedSource = id;
            }
            else if (kind == "pictures") { AddCover(); OverlaysChanged(); return; }
            else if (kind == Overlays.LookId) { AddLook(); OverlaysChanged(); return; }
            else
            {
                if (kind == Overlays.MusicKind) foreach (string id in Overlays.MusicIds.Reverse()) ov.Add(id);   // all three, the player on top
                else ov.Add(k.Source);
                SelectedSource = k.Source;
            }
            OverlaysChanged();
        }

        void KeepShown(OverlayKind k)
        {
            var on = OverlaysOf(k.Id).Where(core.Overlays.IsOn).ToList();
            if (on.Count > 0) hid[k.Id] = on;
        }

        // ------------------------------------------------------------ what one looks like

        /// <summary>One of a kind, as you've set it up, or how it looks to begin with. Example: it isn't showing the real thing.</summary>
        internal FrameworkElement KindArt(OverlayKind kind, string id, out bool example)
        {
            var S = core.S;
            var ov = core.Overlays;
            Color accent = core.AccentColor;
            example = false;
            if (id == Overlays.InputId) return new InputVisual(S.InputShow != "mouse", S.InputShow != "keys", accent, Overlays.LoadPicture(S.MousePicture));
            if (Overlays.IsPiece(id)) return new InputVisual(id == Overlays.KeysId ? "full" : id == Overlays.WasdId ? "wasd" : null, id == Overlays.MouseId, accent, id == Overlays.MouseId ? Overlays.LoadPicture(S.MousePicture) : null);
            if (kind.First != null) return (Overlays.PresetOf(id) ?? kind.Start).Build(id == null ? new PresetUse { Colour = StartColour(kind.Start) } : ov.UseOf(id), accent, false);
            if (kind.Id == Overlays.StatsId)
            {
                var v = StatsVisual.Of(S, accent);
                example = ov.Stats == null;
                v.Show(ov.Stats != null ? ov.Stats.Read() : new StatsReading { Fps = 144, Cpu = 23, Gpu = 61, VramGb = 5.2, RamGb = 11.4, RamTotalGb = 32, PingMs = 18 });
                return v;
            }
            if (kind.Id == Overlays.MusicKind) { var v = new MusicStack(core, new[] { id ?? kind.Source }, true, false); example = v.Example; return v; }
            if (kind.Id == Overlays.CamId) { example = ov.CamPicture == null; return new CamView(ov.CamPicture ?? SampleScene("\uE714"), S.CamShape, S.CamMirror && ov.CamPicture != null, accent); }
            if (Overlays.IsCover(id))
            {
                var src = UI.LoadImage(CoverFiles.PathOf(Overlays.CoverFile(id)), 700);
                if (src != null) return new Image { Source = src, Stretch = Stretch.Fill, Width = 400, Height = Math.Max(20, 400 * src.Height / src.Width) };
            }
            example = true;
            if (kind.Id == Overlays.LookId) return new Image { Source = SampleLook(), Width = 480, Height = 270, Clip = new RectangleGeometry(new Rect(0, 0, 480, 270), 18, 18) };
            return new Image { Source = SampleScene("\uEB9F"), Width = 480, Height = 270, Clip = new RectangleGeometry(new Rect(0, 0, 480, 270), 18, 18) };
        }


        /// <summary>A dark picture with an icon in the middle, where there's nothing real to show yet.</summary>
        static ImageSource SampleScene(string glyph)
        {
            var g = new DrawingGroup();
            using (var d = g.Open())
            {
                d.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x4A, 0x4B, 0x50), Color.FromRgb(0x1E, 0x1E, 0x22), 60), null, new Rect(0, 0, 640, 360));
                var t = new FormattedText(glyph, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(UI.F("IconFont"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 96, new SolidColorBrush(Color.FromArgb(0xA0, 0xE8, 0xE8, 0xEC)), 1);
                d.DrawText(t, new Point(320 - t.Width / 2, 180 - t.Height / 2));
            }
            g.Freeze();
            var img = new DrawingImage(g);
            img.Freeze();
            return img;
        }

        /// <summary>The same hills twice: as the game shows them, and with a colour set on.</summary>
        static ImageSource SampleLook()
        {
            var g = new DrawingGroup();
            using (var d = g.Open())
            {
                for (int side = 0; side < 2; side++)
                {
                    bool on = side == 1;
                    d.PushClip(new RectangleGeometry(new Rect(side * 320, 0, 320, 360)));
                    d.DrawRectangle(new LinearGradientBrush(Ink.Hex(on ? "#FF9A5C" : "#8FA3B5"), Ink.Hex(on ? "#FFD9A0" : "#C9D3DB"), 90), null, new Rect(0, 0, 640, 360));
                    d.DrawEllipse(Ink.B(Ink.Hex(on ? "#FFF1C9" : "#E4E9ED")), null, new Point(320, 150), 46, 46);
                    var far = Geometry.Parse("M0,230 L110,140 L210,215 L330,120 L450,220 L540,160 L640,235 L640,360 L0,360 Z");
                    d.DrawGeometry(Ink.B(Ink.Hex(on ? "#A5476B" : "#6C7D8C")), null, far);
                    var near = Geometry.Parse("M0,290 C120,240 230,300 330,270 C450,235 540,300 640,262 L640,360 L0,360 Z");
                    d.DrawGeometry(Ink.B(Ink.Hex(on ? "#3B2357" : "#46525E")), null, near);
                    d.Pop();
                }
                d.DrawRectangle(Brushes.White, null, new Rect(318.5, 0, 3, 360));
            }
            g.Freeze();
            var img = new DrawingImage(g);
            img.Freeze();
            return img;
        }

        // ------------------------------------------------------------ the cards
        /// <summary>A big one has a picture, a badge and a line of words. A small one has a switch instead.</summary>
        internal class KindCard { public OverlayKind Kind; public Border Box, Badge; public CloseUp Picture; public FrameworkElement Foot, Over; public TextBlock Line, BadgeText; public CheckBox Switch; public string Sig; public bool On; }
        internal readonly List<KindCard> Cards = new List<KindCard>();
        internal bool CardsDrawn { get { return Cards.Count > 0 && Cards.All(c => c.Picture == null || c.Sig != null); } }

        /// <summary>The main kinds of overlay as big cards: a click on the picture shows or hides it, a click on its name opens its
        /// page. The rest are a line of small ones under them. The pictures are as tall as it takes to fit them all in.</summary>
        FrameworkElement CardsPage()
        {
            var ov = core.Overlays;
            Cards.Clear();
            var page = new Grid();
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition());

            var head = new Grid { Margin = new Thickness(PageLeft, 3, 14, 13) };
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(right, 1);
            // one colour for all of them
            var dots = new StackPanel { Orientation = Orientation.Horizontal };
            var colours = new Border { Height = 34, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 0, 8, 0), Background = UI.B("InputBrush"), BorderBrush = UI.B("LineBrush"), BorderThickness = new Thickness(1), Child = dots, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "One colour for all your overlays" };
            head.Children.Add(colours);
            string colourShown = null;
            // the search opens out of its button
            var search = new TextBox { Style = UI.S("Input"), Height = 34, FontSize = 12.5 };
            var searchWrap = UI.WithPlaceholder(search, "Search looks");
            searchWrap.Width = 190;
            searchWrap.Visibility = Visibility.Collapsed;
            right.Children.Add(searchWrap);
            Button find = null;
            Action<bool> open = on =>
            {
                searchWrap.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                find.Visibility = colours.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            };
            find = Tool("\uE721", "Search through every look", () => { open(true); Dispatcher.BeginInvoke(new Action(() => search.Focus()), DispatcherPriority.Input); });
            search.LostKeyboardFocus += (s, e) => { if (search.Text.Length == 0) open(false); };
            right.Children.Add(find);
            var arrange = Tool("\uE7C2", "Arrange: all of them on a picture of your screen, to move, lock and choose which is on top", () => OpenKind("screen"));
            right.Children.Add(arrange);
            foreach (var b in new[] { find, arrange }) { b.Width = b.Height = 34; b.Margin = new Thickness(8, 0, 0, 0); }
            var all = UI.Btn("Turn all on", "Btn", TurnAll);
            all.Height = 34;
            all.Padding = new Thickness(16, 0, 16, 1);
            all.Margin = new Thickness(8, 0, 0, 0);
            right.Children.Add(all);
            head.Children.Add(right);
            page.Children.Add(head);

            const double Gap = 12, Foot = 62, Small = 54;
            var tiles = new Grid { Margin = new Thickness(-Gap / 2, 0, -Gap / 2, 0) };
            var few = new UniformGrid { Columns = 3, Margin = tiles.Margin };
            var both = new StackPanel { Margin = new Thickness(PageLeft, 0, 9, 0) };
            both.Children.Add(tiles);
            both.Children.Add(few);
            var scroll = new ScrollViewer { Content = both, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            // the first one, the keyboard, is as wide as two
            Action<int> across = columns =>
            {
                if (tiles.ColumnDefinitions.Count == columns) return;
                tiles.ColumnDefinitions.Clear();
                tiles.RowDefinitions.Clear();
                for (int i = 0; i < columns; i++) tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                int at = 0;
                foreach (UIElement box in tiles.Children)
                {
                    int span = at == 0 ? 2 : 1;
                    if (at % columns == 0) tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    Grid.SetRow(box, at / columns);
                    Grid.SetColumn(box, at % columns);
                    Grid.SetColumnSpan(box, span);
                    at += span;
                }
            };
            scroll.SizeChanged += (s, e) =>
            {
                across(scroll.ActualWidth < 660 ? 2 : 3);

                int rows = tiles.RowDefinitions.Count;
                double left = scroll.ActualHeight - few.Children.Count / few.Columns * (Small + Gap) - rows * (Foot + Gap);
                foreach (var c in Cards) if (c.Picture != null) c.Picture.Height = Math.Max(112, Math.Min(300, Math.Floor(left / rows)));
            };
            Grid.SetRow(scroll, 1);
            page.Children.Add(scroll);
            double keep = cardsScroll;
            scroll.Loaded += (s, e) => scroll.ScrollToVerticalOffset(keep);
            scroll.ScrollChanged += (s, e) => { if (scroll.IsLoaded) cardsScroll = scroll.VerticalOffset; };
            foreach (var kind in OverlayKind.All)
            {
                bool big = OverlayKind.Main.Contains(kind);
                var c = big ? MakeCard(kind) : MakeSmall(kind, Small);
                Cards.Add(c);
                c.Box.Margin = new Thickness(Gap / 2, 0, Gap / 2, Gap);
                if (big) tiles.Children.Add(c.Box); else few.Children.Add(c.Box);
            }
            across(3);

            // typing looks through every ready-made one at once
            var found = new Border { Margin = new Thickness(PageLeft, 0, 9, 0), Visibility = Visibility.Collapsed };
            Grid.SetRow(found, 1);
            page.Children.Add(found);
            search.TextChanged += (s, e) =>
            {
                bool any = search.Text.Trim().Length > 0;
                if (any)
                {
                    open(true);
                    var p = PickerHere(null, 0);
                    if (found.Child != p.Body) { PresetPicker.TakeOut(p.Body); found.Child = p.Body; }
                    p.Find(search.Text);
                }
                found.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
                scroll.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            };

            bool drawing = false;
            Action draw = null;
            draw = () =>
            {
                if (drawing) return;
                drawing = true;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    drawing = false;
                    if (overlaysRefresh == null || !Cards.Any(c => c.Box.Parent == tiles)) return;   // the page moved on
                    var c1 = Cards.FirstOrDefault(c => c.Picture != null && c.Sig != CardSig(c.Kind));
                    if (c1 == null) return;
                    c1.Sig = CardSig(c1.Kind);
                    bool example;
                    c1.Picture.Show(KindArt(c1.Kind, CardPick(c1.Kind), out example));
                    draw();
                }), DispatcherPriority.Background);
            };
            overlaysRefresh = () =>
            {
                var order = ov.Order();
                int on = order.Count(ov.IsOn);
                all.Content = on > 0 ? "Turn all off" : "Turn all on";
                all.ToolTip = on > 0 ? "Hides them. They stay set up the way they are" : order.Count > 0 ? "Shows everything you've set up" : "Puts " + string.Join(", ", OverlayKind.Main.Select(k => k.Name)) + " on your screen";
                if (colourShown != core.S.Accent)
                {
                    colourShown = core.S.Accent;
                    dots.Children.Clear();
                    dots.Children.Add(new TextBlock { Text = "Colour", FontSize = 12.5, Foreground = UI.B("TextBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 1) });
                    dots.Children.Add(Swatches(colourShown, null, ColourAll, null));
                }
                foreach (var c in Cards) RefreshCard(c);
                if (Picker != null) Picker.Sync();
                draw();
            };
            overlaysRefresh();
            OverlaySearch = search;
            return page;
        }

        /// <summary>Hides everything that's showing, or shows everything you've set up. With nothing yet, it puts the main ones on.</summary>
        internal void TurnAll()
        {
            var ov = core.Overlays;
            var order = ov.Order();
            bool any = order.Any(ov.IsOn);
            if (order.Count == 0) { foreach (var k in OverlayKind.Main) TurnKind(k.Id, true); return; }
            if (any) foreach (var k in OverlayKind.All) KeepShown(k);
            // one keyboard, one mouse…: of the looks only those that were showing before, or the one on the card
            var looks = any ? new List<OverlayKind>() : OverlayKind.All.Where(k => k.First != null && OverlaysOf(k.Id).Count > 0).ToList();
            foreach (string id in order) if (ov.IsOn(id) == any && !looks.Any(k => k.Id == OverlayKind.Of(id))) ov.SetOn(id, !any);
            foreach (var k in looks) TurnKind(k.Id, true);
            OverlaysChanged();
        }

        /// <summary>Esc goes back to the cards, unless a key of an overlay is waiting to be picked.</summary>
        bool BackToCards(Key k)
        {
            var page = host.Content as DependencyObject;
            if (k != Key.Escape || page != null && Logical(page).OfType<KeyCaps>().Any(c => c.Waiting >= 0)) return false;
            OpenKind("cards");
            return true;
        }

        internal TextBox OverlaySearch;   // the search box over the cards
        double cardsScroll;

        /// <summary>The one a card shows a picture of: one that's on your screen, or else the one a click brings back.</summary>
        internal string CardPick(OverlayKind kind)
        {
            var has = OverlaysOf(kind.Id);
            if (kind.Id == Overlays.MusicKind) has = Overlays.MusicIds.Where(has.Contains).ToList();     // the player, if you have that
            return has.FirstOrDefault(core.Overlays.IsOn) ?? has.FirstOrDefault(x => hid.ContainsKey(kind.Id) && hid[kind.Id].Contains(x)) ?? has.FirstOrDefault();
        }

        /// <summary>Changes whenever the picture on a card should.</summary>
        string CardSig(OverlayKind kind) { return ArtSig(kind, CardPick(kind)); }

        /// <summary>Changes whenever one of a kind looks different. Where it is and how see-through don't count.</summary>
        string ArtSig(OverlayKind kind, string id)
        {
            var S = core.S;
            string more = "";
            var use = core.Overlays.UseOf(id);
            if (use != null) more = use.Colour + "|" + use.Base + "|" + use.Text + "|" + use.Mouse + "|" + (use.Keys == null ? "" : string.Join(".", use.Keys));
            else if (id != null && kind.First != null) more = S.InputShow + S.MousePicture;
            else if (kind.Id == Overlays.StatsId) more = StatsVisual.SigOf(S, core.AccentColor);
            else if (kind.Id == Overlays.MusicKind) more = S.MusicLook;
            else if (kind.Id == Overlays.CamId) more = S.CamShape + S.CamMirror + (core.Overlays.CamPicture != null);
            return id + "|" + more + "|" + core.AccentColor + S.OneColour + "|" + (kind.First != null ? Presets.All.Count : 0);
        }

        KindCard MakeCard(OverlayKind kind)
        {
            var c = new KindCard { Kind = kind };
            c.Picture = new CloseUp(kind.Id == "clicks" ? 1.5 : 2) { Height = 180 };
            c.Picture.SizeChanged += (s, e) => c.Picture.Clip = new RectangleGeometry(new Rect(0, 0, c.Picture.ActualWidth, c.Picture.ActualHeight + 12), 11, 11);
            // how many are showing
            var dot = UI.Dot(6);
            dot.Fill = UI.B("SuccessBrush");
            dot.Margin = new Thickness(0, 1, 6, 0);
            c.BadgeText = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
            var badgeRow = new StackPanel { Orientation = Orientation.Horizontal };
            badgeRow.Children.Add(dot);
            badgeRow.Children.Add(c.BadgeText);
            c.Badge = new Border { Child = badgeRow, Background = UI.Hex("#B3101012"), CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 2, 10, 3), Margin = new Thickness(0, 9, 9, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            c.Picture.Children.Add(c.Badge);
            // what a click does is said beside the name, so nothing covers the picture
            c.Picture.MouseEnter += (s, e) => PointAt(c, c.Picture);
            c.Picture.MouseLeave += (s, e) => PointAt(c, null);
            c.Picture.MouseLeftButtonUp += (s, e) => { e.Handled = true; TurnKind(kind.Id, !KindOn(kind.Id)); };

            var foot = new Grid { Margin = new Thickness(10, 9, 14, 9), Background = Brushes.Transparent };
            foot.MouseEnter += (s, e) => PointAt(c, foot);
            foot.MouseLeave += (s, e) => PointAt(c, null);
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            foot.ColumnDefinitions.Add(new ColumnDefinition());
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = UI.Glyph(kind.Glyph, 16);
            icon.Foreground = UI.B("TextBrush");
            foot.Children.Add(new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(10), Background = UI.B("NavTileBrush"), BorderBrush = UI.B("SoftLineBrush"), BorderThickness = new Thickness(1), Child = icon, Margin = new Thickness(0, 0, 12, 0) });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = kind.Name, FontSize = 13.5, FontWeight = FontWeights.Bold, Foreground = UI.B("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
            c.Line = new TextBlock { FontSize = 12, Foreground = UI.B("DimBrush"), Margin = new Thickness(0, 0, 9, 1), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(text, 1);
            foot.Children.Add(text);
            var chevron = UI.Glyph("\uE76C", 11);
            chevron.Foreground = UI.B("DimBrush");
            chevron.Opacity = 0;
            var does = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            does.Children.Add(c.Line); does.Children.Add(chevron);
            Grid.SetColumn(does, 2);
            foot.Children.Add(does);
            c.Foot = foot;
            var sp = new StackPanel();
            sp.Children.Add(c.Picture);
            sp.Children.Add(foot);
            c.Box = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(2), Cursor = Cursors.Hand, Child = sp, Background = UI.B("CardBrush"), BorderBrush = UI.B("LineBrush"), UseLayoutRounding = true };
            c.Picture.UseLayoutRounding = false;   // whole pixels for the card, so the picture stays inside its outline; what's drawn in it keeps its own
            c.Box.MouseEnter += (s, e) => { c.Box.Background = UI.B("CardHoverBrush"); chevron.Opacity = 1; EdgeOf(c); if (c.Sig != null) c.Picture.Play(); };
            c.Box.MouseLeave += (s, e) => { c.Box.Background = UI.B("CardBrush"); chevron.Opacity = 0; EdgeOf(c); if (c.Picture.Playing) c.Picture.Stop(); };
            c.Box.MouseLeftButtonUp += (s, e) => OpenCard(kind);
            return c;
        }

        /// <summary>One of the rest: its name and a switch. A click anywhere else opens its page.</summary>
        KindCard MakeSmall(OverlayKind kind, double tall)
        {
            var c = new KindCard { Kind = kind };
            var line = new Grid { Margin = new Thickness(9, 0, 10, 0), Background = Brushes.Transparent };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = UI.Glyph(kind.Glyph, 14);
            icon.Foreground = UI.B("TextBrush");
            line.Children.Add(new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(9), Background = UI.B("NavTileBrush"), BorderBrush = UI.B("SoftLineBrush"), BorderThickness = new Thickness(1), Child = icon, Margin = new Thickness(0, 0, 9, 0) });
            var name = new TextBlock { Text = kind.Name, FontSize = 13, FontWeight = FontWeights.Bold, Foreground = UI.B("TextBrush"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(name, 1);
            line.Children.Add(name);
            c.Switch = new CheckBox { Style = UI.S("Toggle"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            c.Switch.Click += (s, e) => { TurnKind(kind.Id, !KindOn(kind.Id)); RefreshCard(c); };   // it may not have worked: no camera, or no picture picked
            Grid.SetColumn(c.Switch, 2);
            line.Children.Add(c.Switch);
            c.Foot = line;
            c.Box = new Border { Height = tall, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1.5), Cursor = Cursors.Hand, Child = line, Background = UI.B("CardBrush"), BorderBrush = UI.B("LineBrush"), ToolTip = "Click to set it up" };
            c.Box.MouseEnter += (s, e) => { c.Box.Background = UI.B("CardHoverBrush"); EdgeOf(c); };
            c.Box.MouseLeave += (s, e) => { c.Box.Background = UI.B("CardBrush"); EdgeOf(c); };
            c.Box.MouseLeftButtonUp += (s, e) => OpenCard(kind);
            return c;
        }

        /// <summary>The line under a card's name: what kind it is, or what a click does where the pointer is.</summary>
        internal void PointAt(KindCard c, FrameworkElement part)
        {
            c.Over = part;
            c.Line.Text = part == null ? "" : part == c.Foot ? "Set up" : c.On ? "Hide" : "Show";
            c.Line.Foreground = UI.B(part == null ? "DimBrush" : "TextBrush");
        }

        static void EdgeOf(KindCard c) { c.Box.BorderBrush = UI.B(c.On || c.Box.IsMouseOver ? "PanelOnLineBrush" : "LineBrush"); }

        internal bool KindOn(string kind) { return OverlaysOf(kind).Any(core.Overlays.IsOn); }

        void RefreshCard(KindCard c)
        {
            var has = OverlaysOf(c.Kind.Id);
            int on = has.Count(core.Overlays.IsOn);
            c.On = on > 0;
            if (c.Switch != null)
            {
                c.Switch.IsChecked = c.On;
                c.Switch.ToolTip = c.On ? "On. Click to hide it" : has.Count == 0 && c.Kind.Id == "pictures" ? "Add a picture" : has.Count == 0 && c.Kind.Id == Overlays.LookId ? "Use your colour set" : "Show it";
                EdgeOf(c);
                return;
            }
            PointAt(c, c.Over);
            c.Badge.Visibility = on > 0 ? Visibility.Visible : Visibility.Collapsed;
            c.BadgeText.Text = on > 1 ? on + " on" : "On";

            EdgeOf(c);
        }

        // ------------------------------------------------------------ one kind's own page
        internal CloseUp Stage;   // the close-up on the page that's open

        /// <summary>One kind of overlay: big on the left, and down the right how big it is, its ready-made looks and its settings.</summary>
        FrameworkElement KindPage(OverlayKind kind)
        {
            var S = core.S;
            var ov = core.Overlays;
            Action fixPick = () =>
            {
                if (SelectedSource != null && (kind.Id == Overlays.MusicKind || ov.Order().Contains(SelectedSource))) return;     // music has all three on its page, whether you have them or not
                var same = OverlaysOf(kind.Id).Where(x => OverlayKind.SortOf(x) == looksSort).ToList();   // rather one of the looks that are open
                SelectedSource = same.FirstOrDefault(ov.IsOn) ?? same.FirstOrDefault() ?? CardPick(kind) ?? (kind.Id == Overlays.MusicKind ? kind.Source : null);
            };
            if (!kind.Sorts.Any(s => s[0] == looksSort)) looksSort = kind.Sorts.Length > 0 ? kind.Sorts[0][0] : kind.Id;
            if (OverlayKind.Of(SelectedSource) != kind.Id) SelectedSource = null;
            fixPick();
            bool looks = kind.First != null, onlyScreen = kind.Id == Overlays.LookId;

            var page = new Grid { Margin = new Thickness(PageLeft, 0, 9, 0) };
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.RowDefinitions.Add(new RowDefinition());

            // ---- back, and the one before and after it
            var head = new Grid { Margin = new Thickness(0, 3, 0, 12) };
            var back = UI.Btn("All overlays", "Btn", () => OpenKind("cards"), "\uE76B");
            ((TextBlock)((StackPanel)back.Content).Children[0]).FontSize = 10;
            back.Height = 34;
            back.Padding = new Thickness(13, 0, 15, 1);
            back.HorizontalAlignment = HorizontalAlignment.Left;
            head.Children.Add(back);
            int at = Array.IndexOf(OverlayKind.All, kind), many = OverlayKind.All.Length;
            var step = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            var before = OverlayKind.All[(at + many - 1) % many];
            var after = OverlayKind.All[(at + 1) % many];
            step.Children.Add(Tool("\uE76B", before.Name, () => OpenCard(before)));
            step.Children.Add(new TextBlock { Text = (at + 1) + " / " + many, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 11, 0) });
            step.Children.Add(Tool("\uE76C", after.Name, () => OpenCard(after)));
            head.Children.Add(step);
            page.Children.Add(head);

            var main = new Grid();
            var sideCol = new ColumnDefinition { Width = new GridLength(344) };
            main.ColumnDefinitions.Add(new ColumnDefinition());
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            main.ColumnDefinitions.Add(sideCol);
            Grid.SetRow(main, 1);
            page.Children.Add(main);

            // ---- the stage: the close-up, or your screen with it on
            var stage = new Grid();
            stage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            stage.RowDefinitions.Add(new RowDefinition());
            stage.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            main.Children.Add(new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1.5), BorderBrush = UI.Hex("#66FFFFFF"), Background = CloseUp.Back, Child = stage, Margin = new Thickness(0, 0, 0, 2) });
            var picture = new Border();
            Grid.SetRow(picture, 1);
            stage.Children.Add(picture);
            var close = new CloseUp(2.4) { Background = Brushes.Transparent };
            close.Dash();
            Stage = close;
            LivePreview live = null;

            // what it is, and whether it's on
            var top = new Grid { Margin = new Thickness(18, 14, 14, 8) };
            top.ColumnDefinitions.Add(new ColumnDefinition());
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = new StackPanel();
            name.Children.Add(new TextBlock { Text = kind.Name, FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Brushes.White });
            var note = new TextBlock { Text = "", FontSize = 12, Foreground = UI.Hex("#D0FFFFFF"), Margin = new Thickness(0, 1, 10, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            name.Children.Add(note);
            top.Children.Add(name);
            var pillDot = UI.Dot(6);
            pillDot.Margin = new Thickness(0, 1, 7, 0);
            var pillText = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
            var pillRow = new StackPanel { Orientation = Orientation.Horizontal };
            pillRow.Children.Add(pillDot);
            pillRow.Children.Add(pillText);
            var pill = new Border { Child = pillRow, CornerRadius = new CornerRadius(13), Padding = new Thickness(12, 4, 13, 5), Background = UI.Hex("#66101012"), BorderBrush = UI.Hex("#40FFFFFF"), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Top };
            pill.MouseLeftButtonUp += (s, e) => TurnPicked(kind);
            Grid.SetColumn(pill, 1);
            top.Children.Add(pill);
            stage.Children.Add(top);

            // which one it is, how it's doing and how big; and what you can do with it here
            var bar = new Grid { Margin = new Thickness(18, 8, 12, 12) };
            bar.ColumnDefinitions.Add(new ColumnDefinition());
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetRow(bar, 2);
            stage.Children.Add(bar);
            var facts = new TextBlock { FontSize = 11.5, Foreground = UI.Hex("#D0FFFFFF"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 10, 0) };
            bar.Children.Add(facts);
            var tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(tools, 1);
            bar.Children.Add(tools);
            Func<string, string, string, Action, Button> pillBtn = (text, glyph, tip, act) =>
            {
                var b = UI.Btn(text, "PanelBtn", act, glyph);
                b.Height = 30;
                b.Padding = new Thickness(12, 0, 14, 1);
                b.Margin = new Thickness(7, 0, 0, 0);
                b.Background = UI.Hex("#66101012");
                b.BorderBrush = UI.Hex("#40FFFFFF");
                b.Foreground = Brushes.White;
                b.ToolTip = tip;
                tools.Children.Add(b);
                return b;
            };

            // ---- its settings, down the side
            var side = new StackPanel { Margin = new Thickness(12, 12, 0, 14), HorizontalAlignment = HorizontalAlignment.Left };
            var sideScroll = new ScrollViewer { Content = side, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            var sideBox = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), BorderBrush = UI.B("SoftLineBrush"), Background = UI.Hex(Themes.Light ? "#59FFFFFF" : "#40000000"), Child = sideScroll, Margin = new Thickness(0, 0, 0, 2) };
            Grid.SetColumn(sideBox, 2);
            main.Children.Add(sideBox);

            double sideAt = 0;
            string shown = null, sig = null;
            Action state = () =>
            {
                string id = SelectedSource;
                bool on = id != null && ov.IsOn(id);
                pillText.Text = on ? "On" : "Off";
                pillDot.Fill = on ? UI.B("SuccessBrush") : UI.Hex("#99FFFFFF");
                pill.ToolTip = on ? "Click to hide it" : id != null ? "Click to show it" : kind.Id == Overlays.LookId ? "Click to use your colour set" : kind.Id == "pictures" ? "Click to add a picture" : "Click to put it on your screen";
                double much = id == null || onlyScreen ? 0 : ov.PlaceOf(id).W;
                facts.Text = (id == null ? looks ? kind.Start.Name : kind.Name : ov.NameOf(id)) + (id != null && ov.IsLocked(id) ? "   |   Locked" : "")
                    + (much > 0 ? "   |   " + (much * 100).ToString("0.#", CultureInfo.InvariantCulture) + " % wide" : "");
                facts.ToolTip = facts.Text;
            };
            Action<bool> showArt = first =>
            {
                string id = OverlayKind.Of(SelectedSource) == kind.Id ? SelectedSource : CardPick(kind), now = ArtSig(kind, id) + "|" + (id != null && ov.IsOn(id));
                if (first || now != sig)
                {
                    bool example;
                    close.Show(KindArt(kind, id, out example));
                    UI.Say(note, close.Lights ? "Press a key or click to try it" : example ? "Example" : "");
                    if (close.Lights && (first || id != shown)) close.Play();
                }
                shown = id;
                sig = now;
                var use = ov.UseOf(id);
                var pic = Overlays.IsCover(id) ? CoverFiles.Parse(S.Covers).FirstOrDefault(x => x.File == Overlays.CoverFile(id)) : null;
                close.Art.Opacity = use != null ? use.Opacity / 100.0 : pic != null ? pic.Opacity / 100.0 : 1;
                state();
            };
            sideScroll.ScrollChanged += (s, e) => { if (e.VerticalChange != 0 && e.ExtentHeightChange == 0) sideAt = sideScroll.VerticalOffset; };
            Action listen = () => core.Overlays.CloseUp = close.IsLoaded && close.Lights && IsActive ? close : null;   // only while you're looking at it
            EventHandler inFront = (s, e) => listen();
            close.Loaded += (s, e) => { Activated += inFront; Deactivated += inFront; listen(); };
            close.Unloaded += (s, e) => { Activated -= inFront; Deactivated -= inFront; if (core.Overlays != null && core.Overlays.CloseUp == close) core.Overlays.CloseUp = null; };

            Action showStage = null;
            showStage = () =>
            {
                bool screen = stageScreen || onlyScreen;
                tools.Children.Clear();
                if (screen)
                {
                    if (live == null)
                    {
                        live = new LivePreview(core, true, true)
                        {
                            Follow = () => ov.WindowOf(SelectedSource),
                            Locked = w => ov.IsLocked(w),
                            HideSelf = true,
                            Covered = () => Covering,
                            MenuRequested = (w, anchor) => { string id = ov.IdOf(w); if (id != null) UI.Menu(anchor, true, SourceMenu(id, true)); }
                        };
                        // one of another kind: its own page opens, once you've let go of it
                        string other = null;
                        live.UserSelected += w =>
                        {
                            string id = ov.IdOf(w);
                            other = id != null && OverlayKind.Of(id) != kind.Id ? id : null;
                            if (id != null && other == null) SelectSource(id);
                        };
                        live.MouseLeftButtonUp += (s, e) =>
                        {
                            string id = other;
                            other = null;
                            if (id != null) Dispatcher.BeginInvoke(new Action(() => OpenOverlay(id)));
                        };
                        live.Moved += () => { state(); if (placeChanged != null) placeChanged(); };
                    }
                    live.EmptyText = onlyScreen ? "" : ov.Count > 0 ? "" : "Nothing's on your screen. Turn it on and it shows up here, ready to move.";
                    pillBtn("Pop out", "\uE8A7", "The live preview in its own window: make it as big as you like, or put it on another screen", () => OpenLivePreview(true));
                    if (ov.Count > 0 || ov.Editing)
                        pillBtn(ov.Editing ? "Done" : "Move for real", ov.Editing ? "\uE73E" : "\uE7C2", "Drag them around on your real screen", () => { ov.SetEditing(!ov.Editing); OverlaysChanged(); });
                }
                else if (close.Lights) pillBtn("Play it", "\uE768", "A few seconds of someone playing", close.Play);
                if (!onlyScreen)
                    pillBtn(screen ? "Close up" : "On your screen", screen ? "\uE8A3" : "\uE7F4", screen ? "Only this one, big" : "Your screen with it on: drag it where you want it", () => { stageScreen = !stageScreen; showStage(); });
                UIElement want = screen ? (UIElement)live : close;
                if (picture.Child != want) picture.Child = want;
                if (screen) live.Refresh();
            };

            Action showSide = () =>
            {
                side.Children.Clear();
                placeChanged = null;
                double wide = sideCol.Width.Value - 2 - 12 - 14;               // a card in it: the scroll bar has the room beside it
                double inner = wide - 2 - 32;                                  // and what's in the card
                side.Width = wide;
                side.Children.Add(KindTop(kind));
                string id = SelectedSource ?? kind.Source;
                var rows = new StackPanel();
                bool set = id != null && (id != Overlays.LookId || ov.Order().Contains(id));
                if (set) SourceProperties(rows, id);
                UI.PanelRows(rows);
                UI.Narrow(rows, inner);
                UI.GroupRows(rows, advancedOpen, open => advancedOpen = open);
                foreach (var b in Logical(rows).OfType<Border>().Where(x => "row".Equals(x.Tag))) b.Padding = new Thickness(16, 11, 16, 12);
                var size = rows.Children.OfType<Border>().FirstOrDefault(b => "size".Equals(b.Tag));
                if (size != null) { rows.Children.Remove(size); side.Children.Add(size); }
                if (looks)
                {
                    var p = PickerHere(looksSort, wide);
                    var line = new Grid { Margin = new Thickness(2, 10, 0, 9) };
                    line.Children.Add(new TextBlock { Text = "Looks", FontSize = 13, FontWeight = FontWeights.Bold, Foreground = UI.B("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
                    p.SearchBox.HorizontalAlignment = HorizontalAlignment.Right;
                    line.Children.Add(p.SearchBox);
                    side.Children.Add(line);
                    if (kind.Sorts.Length > 1)
                    {
                        // its sorts of looks, each as wide as the next
                        var sorts = new UniformGrid { Rows = 1 };
                        foreach (var one in kind.Sorts)
                        {
                            string sort = one[0];
                            var rb = new RadioButton { Style = UI.S("Segment"), Content = one[1], GroupName = "sorts" + sorts.GetHashCode(), IsChecked = sort == looksSort, Tag = "sort:" + sort, Padding = new Thickness(3, 6, 3, 6) };
                            rb.Checked += (s, e) => { looksSort = sort; p.Pick(sort); };
                            sorts.Children.Add(rb);
                        }
                        side.Children.Add(new Border { Background = UI.B("InputBrush"), BorderBrush = UI.B("LineBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(1), Child = sorts, Margin = new Thickness(0, 0, 0, 9) });
                    }
                    p.Body.Margin = new Thickness(0, 0, 0, 4);
                    side.Children.Add(p.Body);
                }
                if (kind.Id == Overlays.LookId)
                {
                    side.Children.Add(new TextBlock { Text = "Colour sets", FontSize = 13, FontWeight = FontWeights.Bold, Foreground = UI.B("TextBrush"), Margin = new Thickness(2, 10, 0, 9) });
                    side.Children.Add(LookTiles(wide));
                }
                if (!set && kind.Id == Overlays.LookId) rows.Children.Add(UI.T("It goes on everything you save.", "Dim", new Thickness(4, 6, 4, 0)));
                else if (set && looks) side.Children.Add(new TextBlock { Text = "Colours and keys", FontSize = 13, FontWeight = FontWeights.Bold, Foreground = UI.B("TextBrush"), Margin = new Thickness(2, 10, 0, 9) });
                side.Children.Add(rows);
                sideScroll.ScrollToVerticalOffset(sideAt);
            };

            Action layout = () =>
            {
                double w = page.ActualWidth, col = w > 0 && w < 800 ? 300 : w > 1300 ? 392 : 344;
                if (sideCol.Width.Value == col) return;
                sideCol.Width = new GridLength(col);
                showSide();
            };
            page.SizeChanged += (s, e) => layout();
            showArt(true);
            showStage();
            showSide();
            sourceSelected = () => { if (OverlayKind.Of(SelectedSource) == kind.Id) looksSort = OverlayKind.SortOf(SelectedSource); showSide(); showArt(false); showStage(); if (live != null) live.Refresh(); listen(); };
            overlaysRefresh = () =>
            {
                fixPick();
                showSide();
                showArt(false);
                showStage();
                listen();
                if (Picker != null) Picker.Sync();
            };
            artChanged = () => showArt(false);
            pageTick = () =>
            {
                // the real numbers, song or line as soon as there is one
                var stats = close.Art as StatsVisual;
                var music = close.Art as MusicStack;
                bool real;
                if (stats != null) { real = ov.Stats != null; if (real) stats.Show(ov.Stats.Read()); }
                else if (music != null) real = !music.Example;     // it keeps itself up to date
                else { if (kind.Id == Overlays.CamId) showArt(false); return; }
                UI.Say(note, real ? "" : "Example");
            };
            // Esc goes back to the cards
            pageKey = BackToCards;
            return page;
        }

        /// <summary>Shows or hides the one the page is about.</summary>
        void TurnPicked(OverlayKind kind)
        {
            var ov = core.Overlays;
            string id = SelectedSource;
            if (id == null) TurnKind(kind.Id, true);
            else { if (ov.IsOn(id)) KeepShown(kind); ov.SetOn(id, !ov.IsOn(id)); OverlaysChanged(); }
        }

        /// <summary>The top of a kind's settings: the picked one's name and its switch, and the others you have of that kind.</summary>
        FrameworkElement KindTop(OverlayKind kind)
        {
            var ov = core.Overlays;
            var has = kind.Id == Overlays.MusicKind ? Overlays.MusicIds.ToList() : OverlaysOf(kind.Id);
            string id = SelectedSource;
            bool on = id != null && ov.IsOn(id), locked = ov.IsLocked(id);
            var sp = new StackPanel();
            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition());
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = id == null ? kind.Name : ov.NameOf(id), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = id == null ? null : ov.NameOf(id) });
            var state = new TextBlock { Text = id == null && kind.Id == Overlays.LookId ? "None picked" : on && locked ? "Locked" : "", FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
            if (state.Text == "") state.Visibility = Visibility.Collapsed;
            if (on) state.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush"); else state.Foreground = UI.B("DimBrush");
            text.Children.Add(state);
            top.Children.Add(text);
            var turn = UI.Toggle(on, v =>
            {
                if (id == null) TurnKind(kind.Id, true);
                else if (ov.IsOn(id) != v) { if (!v) KeepShown(kind); ov.SetOn(id, v); OverlaysChanged(); }
            });
            turn.VerticalAlignment = VerticalAlignment.Center;
            turn.ToolTip = on ? "Hide it" : id != null ? "Show it" : kind.Id == Overlays.LookId ? "Pick one" : "Put it on your screen";
            Grid.SetColumn(turn, 1);
            top.Children.Add(turn);
            sp.Children.Add(top);

            // more than one of a kind: which one these settings are for
            if (has.Count > 1)
            {
                var chips = new WrapPanel { Margin = new Thickness(0, 11, -6, -5) };
                int sorts = has.Select(OverlayKind.SortOf).Distinct().Count();   // two sorts can have a look with the same name
                foreach (string other in has)
                {
                    string oid = other;
                    bool its = oid == id;
                    var chip = new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 4, 9, 5), Margin = new Thickness(0, 0, 6, 6), BorderThickness = new Thickness(1), Cursor = its ? null : Cursors.Hand, ToolTip = ov.NameOf(oid) };
                    var preset = Overlays.PresetOf(oid);
                    chip.Child = new TextBlock { Text = preset != null && preset.Short.Length > 0 ? preset.Short + (sorts > 1 ? ", " + kind.Sorts.First(s => s[0] == preset.Group)[1].ToLowerInvariant() : "") : ov.NameOf(oid), FontSize = 12, MaxWidth = sorts > 1 ? 190 : 130, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = UI.B("TextBrush"), Opacity = ov.IsOn(oid) ? 1 : 0.5 };
                    if (its) { chip.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush"); chip.SetResourceReference(Border.BorderBrushProperty, "AccentBrush"); }
                    else { chip.Background = UI.B("InputBrush"); chip.BorderBrush = UI.B("LineBrush"); chip.MouseLeftButtonUp += (s, e) => SelectSource(oid); }
                    chips.Children.Add(chip);
                }
                sp.Children.Add(chips);
            }
            var colour = ColourOf(kind, id);
            if (colour != null) sp.Children.Add(colour);
            var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-10, 9, 0, -5) };
            Action<Button> add = b => { b.Padding = new Thickness(10, 5, 10, 5); b.FontSize = 12; tools.Children.Add(b); };
            if (kind.Id == "pictures") add(UI.Btn("Add a picture", "GhostBtn", AddCover, "\uE710"));
            if (id != null && id != Overlays.LookId) add(UI.Btn(locked ? "Unlock" : "Lock", "GhostBtn", () => { ov.SetLocked(id, !locked); OverlaysChanged(); }, locked ? "\uE785" : "\uE72E"));
            if (id != null && ov.Order().Contains(id)) add(UI.Btn("Remove", "GhostBtn", () => AskRemoveSource(id), "\uE74D"));
            if (tools.Children.Count > 0) sp.Children.Add(tools);
            return new Border { Style = UI.S("Card"), Padding = new Thickness(16, 13, 14, 13), Child = sp };
        }
    }

    /// <summary>Where on the screen an overlay sits: nine spots to click.</summary>
    class PlacePad : UniformGrid
    {
        readonly List<Border> spots = new List<Border>();
        readonly Overlays ov;
        readonly string id;

        public PlacePad(Overlays ov, string id, bool can)
        {
            this.ov = ov; this.id = id;
            Columns = 3; Rows = 3; Width = 108; Height = 63;
            Opacity = can ? 1 : 0.4;
            IsHitTestVisible = can;
            string[] tips = { "Top left", "Top", "Top right", "Left", "Middle", "Right", "Bottom left", "Bottom", "Bottom right" };
            for (int i = 0; i < 9; i++)
            {
                int n = i;
                var b = new Border { CornerRadius = new CornerRadius(4), Margin = new Thickness(1.5), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, ToolTip = tips[i] };
                b.MouseEnter += (s, e) => b.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
                b.MouseLeave += (s, e) => Paint();
                b.MouseLeftButtonUp += (s, e) => { ov.SetSpot(id, n % 3, n / 3); Paint(); };
                spots.Add(b);
                Children.Add(b);
            }
            Paint();
        }

        public void Paint()
        {
            int now = ov.SpotOf(id);
            for (int i = 0; i < 9; i++)
            {
                if (i == now) { spots[i].SetResourceReference(Border.BackgroundProperty, "AccentBrush"); spots[i].SetResourceReference(Border.BorderBrushProperty, "AccentBrush"); }
                else { spots[i].Background = UI.B("InputBrush"); spots[i].BorderBrush = UI.B("LineBrush"); }
            }
        }
    }
}
