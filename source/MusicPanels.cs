using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Sovereign
{
    /// <summary>One of the three music panels: a dark box in a thin double frame. It comes in two looks: "names", with what
    /// it is written on its top edge, and "shine", with a line along the top that catches the light. Everything in it is
    /// measured in the pixels it would have at its smallest; it's enlarged as a whole.</summary>
    abstract class MusicPanel : Canvas
    {
        public const string Names = "names", Shine = "shine";
        const double Above = 4;                 // the name sticks out over the top edge
        public const double Rim = 6;            // how wide the frame is

        protected readonly bool names;
        protected readonly Color accent;
        protected readonly double top;          // where the box starts
        protected readonly Paint inside;        // what changes; the frame is only drawn once
        readonly string title;

        protected MusicPanel(string id, string title, Color accent, string look)
        {
            names = look != Shine;
            this.accent = accent;
            this.title = title;
            top = names ? Above : 0;
            var size = SizeOf(id, look);
            Width = size.Width;
            Height = size.Height;
            inside = new Paint(Draw) { Width = Width, Height = Height };
            Children.Add(inside);
        }

        /// <summary>How big a panel is before it's enlarged.</summary>
        public static Size SizeOf(string id, string look)
        {
            bool shine = look == Shine;
            if (id == Overlays.BarsId) return shine ? new Size(156, 61) : new Size(220, 69 + Above);
            if (id == Overlays.LyricsId) return shine ? new Size(200, 102) : new Size(220, 114 + Above);
            return shine ? new Size(156, 68) : new Size(220, 96 + Above);
        }

        /// <summary>Your colour for words and small pictures: a dark one gets lighter, or you couldn't read it in there.</summary>
        internal static Color Words(Color accent) { return Ink.Readable(accent, Ink.Hex("#1E1E1E")); }

        public static MusicPanel Make(string id, Color accent, string look, bool works = false)
        {
            return id == Overlays.BarsId ? new BarsVisual(accent, look) : id == Overlays.LyricsId ? (MusicPanel)new LyricsVisual(accent, look) : new SongVisual(accent, look, works);
        }

        protected abstract void Draw(DrawingContext d);

        // ---- the frame
        static readonly Brush Black = Ink.B(Ink.Hex("#0A0A0C"));
        static readonly Brush NameEdge = Ink.B(Ink.Hex("#28292E")), NameFrame = Ink.B(Ink.Hex("#1A1B1F")), NameLine = Ink.B(Ink.Hex("#27282D")), NameBody = Ink.B(Ink.Hex("#141519"));
        static readonly Brush ShineFrame = Ink.B(Ink.Hex("#1F1F1F")), ShineLine = Ink.B(Ink.Hex("#393939")), ShineBody = Ink.B(Ink.Hex("#1E1E1E"));
        protected static readonly Brush WellLine = Ink.B(Ink.Hex("#232428")), Well = Ink.B(Ink.Hex("#101115"));

        protected override void OnRender(DrawingContext d)
        {
            double w = Width, h = Height - top;
            if (names)
            {
                Box(d, Black, 0, top, w, h);
                Box(d, NameEdge, 1, top, w - 2, h - 1);
                Box(d, NameFrame, 2, top + 1, w - 4, h - 3);
                Box(d, NameLine, 4, top + 4, w - 8, h - 8);
                Box(d, Black, 5, top + 5, w - 10, h - 10);
                Box(d, NameBody, 6, top + 6, w - 12, h - 12);
                Box(d, Ink.B(Ink.Dark(accent, 0.12)), 1, top, w - 2, 1.3);
                // its name, on the line
                var t = Words(title, NameFont, 7.8, Brushes.White, FontWeights.Bold);
                double x = Math.Round((w - t.WidthIncludingTrailingWhitespace) / 2), y = top + 0.7 - (t.Baseline - 2.2);
                Box(d, NameFrame, x - 3.5, top, t.WidthIncludingTrailingWhitespace + 7, 1.6);
                var shape = t.BuildGeometry(new Point(x, y));
                d.DrawGeometry(null, new Pen(Black, 2) { LineJoin = PenLineJoin.Round }, shape);
                d.DrawGeometry(Ink.B(Ink.Hex("#D2D2D4")), null, shape);
                return;
            }
            Box(d, Black, 0, 0, w, h);
            Box(d, ShineFrame, 1, 1, w - 2, h - 2);
            Box(d, Black, 4, 4, w - 8, h - 8);
            Box(d, ShineLine, 5, 5, w - 10, h - 10);
            Box(d, ShineBody, 6, 6, w - 12, h - 12);
            // the line that catches the light, and the glow round where it does
            const double At = 0.22;
            var line = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            line.GradientStops.Add(new GradientStop(Ink.Dark(Ink.Light(accent, 0.4), 0.22), 0));
            line.GradientStops.Add(new GradientStop(Ink.Light(accent, 0.9), At));
            line.GradientStops.Add(new GradientStop(accent, At + 0.24));
            line.GradientStops.Add(new GradientStop(Ink.Dark(accent, 0.28), 0.72));
            line.GradientStops.Add(new GradientStop(Ink.Dark(accent, 0.1), 1));
            line.Freeze();
            d.PushOpacity(0.4);
            Box(d, line, 4, 1, w - 8, 3);
            d.Pop();
            Box(d, line, 4, 1.7, w - 8, 1.6);
            var glow = new RadialGradientBrush(Color.FromArgb(0x34, 255, 255, 255), Color.FromArgb(0, 255, 255, 255));
            glow.Freeze();
            d.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
            d.DrawEllipse(glow, null, new Point(w * At, 2.5), w * 0.17, 8);
            d.Pop();
        }

        // ---- things to draw with
        static readonly FontFamily NameFont = new FontFamily("Verdana, Segoe UI"), NamesText = new FontFamily("Segoe UI"), ShineText = new FontFamily("Tahoma, Segoe UI");
        protected FontFamily Font { get { return names ? NamesText : ShineText; } }

        /// <summary>A rectangle with sharp edges, whatever it's enlarged to.</summary>
        protected static void Box(DrawingContext d, Brush b, double x, double y, double w, double h)
        {
            if (w <= 0 || h <= 0) return;
            var g = new GuidelineSet(new[] { x, x + w }, new[] { y, y + h });
            g.Freeze();
            d.PushGuidelineSet(g);
            d.DrawRectangle(b, null, new Rect(x, y, w, h));
            d.Pop();
        }

        protected static FormattedText Words(string text, FontFamily font, double size, Brush colour, FontWeight weight)
        {
            return new FormattedText(text ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(font, FontStyles.Normal, weight, FontStretches.Normal), size, colour);
        }

        /// <summary>One line of words standing on a line, cut off where there's no more room.</summary>
        protected void Say(DrawingContext d, string text, double size, Brush colour, double x, double baseline, double room)
        {
            if (string.IsNullOrEmpty(text)) return;
            var t = Words(text.Length > 200 ? text.Substring(0, 200) : text, Font, size, colour, FontWeights.Normal);
            bool cut = t.WidthIncludingTrailingWhitespace > room;
            if (cut) d.PushClip(new RectangleGeometry(new Rect(x, baseline - size * 1.2, Math.Max(1, room), size * 1.7)));
            d.DrawText(t, new Point(x, baseline - t.Baseline));
            if (cut) d.Pop();
        }

        /// <summary>One line of words that slides to its end and back now and then when there's no room for all of it. Only this
        /// line is drawn again while it moves, and it stands still when it fits, isn't on screen or the song is paused.</summary>
        internal class Slider : FrameworkElement
        {
            public static readonly DependencyProperty AtProperty = DependencyProperty.Register("At", typeof(double), typeof(Slider), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
            const double Speed = 20, Wait = 2.5;     // the panel's own points a second, and seconds at both ends
            public static double Rest = 10;          // seconds until it slides again
            readonly FontFamily font;
            readonly double size, x, baseline, room;
            readonly Brush colour;
            FormattedText words;
            string text = "";
            bool go;

            public Slider(FontFamily font, double size, Brush colour, double x, double baseline, double room)
            {
                this.font = font; this.size = size; this.colour = colour; this.x = x; this.baseline = baseline; this.room = room;
                IsHitTestVisible = false;
                IsVisibleChanged += (s, e) => Move();
            }

            /// <summary>How much of it there's no room for.</summary>
            public double Over { get { return words == null ? 0 : Math.Max(0, words.WidthIncludingTrailingWhitespace - room); } }
            public bool Moving { get; private set; }
            public double At { get { return (double)GetValue(AtProperty); } }

            public void Show(string t, bool move)
            {
                t = t ?? "";
                if (t.Length > 200) t = t.Substring(0, 200);
                if (t == text && move == go) return;
                bool other = t != text;
                go = move;
                if (other) { text = t; words = t.Length == 0 ? null : Words(t, font, size, colour, FontWeights.Normal); InvalidateVisual(); }
                Move(other);
            }

            void Move(bool again = false)
            {
                bool should = go && IsVisible && Over > 0.5;
                if (should == Moving && !again) return;
                Moving = should;
                turn++;
                if (should) Slide(Wait); else BeginAnimation(AtProperty, null);
            }

            int turn;
            public int Slides { get; private set; }

            void Slide(double after)
            {
                double t = Over / Speed;
                int mine = turn;
                var a = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromSeconds(after) };     // until then nothing runs
                a.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                a.KeyFrames.Add(new LinearDoubleKeyFrame(Over, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t))));
                a.KeyFrames.Add(new LinearDoubleKeyFrame(Over, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t += Wait))));
                a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t += 0.9)), new CubicEase { EasingMode = EasingMode.EaseInOut }));
                a.Duration = TimeSpan.FromSeconds(t);
                Timeline.SetDesiredFrameRate(a, 30);
                a.Completed += (s, e) => { if (mine != turn) return; Slides++; Slide(Rest); };
                BeginAnimation(AtProperty, a);
            }

            protected override void OnRender(DrawingContext d)
            {
                if (words == null) return;
                bool cut = Over > 0;
                if (cut) d.PushClip(new RectangleGeometry(new Rect(x, baseline - size * 1.2, room, size * 1.7)));
                d.DrawText(words, new Point(x - At, baseline - words.Baseline));
                if (cut) d.Pop();
            }
        }

        /// <summary>The part of a panel that's drawn again when something changes.</summary>
        protected class Paint : FrameworkElement
        {
            readonly Action<DrawingContext> draw;
            public Paint(Action<DrawingContext> draw) { this.draw = draw; IsHitTestVisible = false; }
            protected override void OnRender(DrawingContext d) { draw(d); }
        }
    }

    /// <summary>The little pictures on the player's keys.</summary>
    class MusicIcon : FrameworkElement
    {
        // filled shapes; those that start with ~ are lines
        static readonly Dictionary<string, string[]> Shapes = new Dictionary<string, string[]>
        {
            { "names bars", new[] { "M-4,3.5 V-0.5 H-1.5 V3.5Z", "M-1.25,3.5 V-3.5 H1.25 V3.5Z", "M1.5,3.5 V-2 H4 V3.5Z" } },
            { "names shuffle", new[] { "~M-4,-2.2 H-2.8 C-0.6,-2.2 0,2.2 2.4,2.2", "~M-4,2.2 H-2.8 C-0.6,2.2 0,-2.2 2.4,-2.2", "M2,-4 L4.4,-2.2 L2,-0.4Z", "M2,0.4 L4.4,2.2 L2,4Z" } },
            { "names previous", new[] { "M-3.4,-3.5 H-1.8 V3.5 H-3.4Z", "M3.4,-3.5 V3.5 L-1.8,0Z" } },
            { "names pause", new[] { "M-3.3,-3.5 H-0.7 V3.5 H-3.3Z", "M0.7,-3.5 H3.3 V3.5 H0.7Z" } },
            { "names play", new[] { "M-2.6,-3.8 V3.8 L3.6,0Z" } },
            { "names next", new[] { "M3.4,-3.5 H1.8 V3.5 H3.4Z", "M-3.4,-3.5 V3.5 L1.8,0Z" } },
            { "names repeat", new[] { "~M-3.7,0.2 V-0.6 C-3.7,-1.9 -3,-2.4 -1.9,-2.4 H2", "~M3.7,-0.2 V0.6 C3.7,1.9 3,2.4 1.9,2.4 H-2", "M1.6,-4.2 L3.9,-2.4 L1.6,-0.6Z", "M-1.6,0.6 L-3.9,2.4 L-1.6,4.2Z" } },
            { "names lyrics", new[] { "M-2.2,-2.6 L4,-3.8 V-1.9 L-2.2,-0.7Z", "M-2.2,-2 H-1.3 V2.6 H-2.2Z", "M3.1,-3 H4 V1.6 H3.1Z", "M-4.3,2.6 A1.5,1.15 0 1 1 -1.3,2.6 A1.5,1.15 0 1 1 -4.3,2.6Z", "M1,1.6 A1.5,1.15 0 1 1 4,1.6 A1.5,1.15 0 1 1 1,1.6Z" } },
            { "shine bars", new[] { "M-3.7,2.8 V-0.2 H-1.7 V2.8Z", "M-1,2.8 V-2.8 H1 V2.8Z", "M1.7,2.8 V-0.7 H3.7 V2.8Z" } },
            { "shine previous", new[] { "M-4.5,-3 H-3.3 V3 H-4.5Z", "M0.6,-3 V3 L-3.3,0Z", "M4.5,-3 V3 L0.6,0Z" } },
            { "shine pause", new[] { "M-2.9,-3.8 H-0.9 V3.8 H-2.9Z", "M0.9,-3.8 H2.9 V3.8 H0.9Z" } },
            { "shine play", new[] { "M-2.6,-3.8 V3.8 L3.6,0Z" } },
            { "shine next", new[] { "M4.5,-3 H3.3 V3 H4.5Z", "M-0.6,-3 V3 L3.3,0Z", "M-4.5,-3 V3 L-0.6,0Z" } },
            { "shine lyrics", new[] { "M-3.5,1.9 A2,1.6 0 1 1 0.5,1.9 A2,1.6 0 1 1 -3.5,1.9Z", "M-0.4,-3.5 H0.5 V2 H-0.4Z", "M0.5,-3.5 C1.4,-2.2 3.6,-2.4 3.2,0.6 C2.7,-0.7 1.5,-1 0.5,-0.9Z" } }
        };
        static readonly Dictionary<string, Geometry> parsed = new Dictionary<string, Geometry>();

        readonly string look;
        string shown;
        Brush colour = Brushes.White;

        public MusicIcon(string look) { this.look = look == MusicPanel.Shine ? "shine " : "names "; Width = 10; Height = 9; }

        public string Shown { get { return shown; } }
        public void Show(string what, Brush c)
        {
            if (what == shown && c == colour) return;
            shown = what; colour = c;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext d)
        {
            string[] shapes;
            if (shown == null || !Shapes.TryGetValue(look + shown, out shapes)) return;
            d.PushTransform(new TranslateTransform(Width / 2, Height / 2));
            foreach (string s in shapes)
            {
                bool line = s[0] == '~';
                Geometry g;
                if (!parsed.TryGetValue(s, out g)) { g = Geometry.Parse(line ? s.Substring(1) : s); g.Freeze(); parsed[s] = g; }
                d.DrawGeometry(line ? null : colour, line ? new Pen(colour, 1.1) : null, g);
            }
            d.Pop();
        }
    }

    /// <summary>What you grab of the player's time bar: click it, or drag along it and let go where you want to be in the song.
    /// It draws nothing; the player does.</summary>
    class SeekBar : FrameworkElement
    {
        public const double Edge = 3;       // a little more to grab at both ends
        public bool Held { get; private set; }
        public double At { get; private set; }          // where you hold it, 0 to 1

        /// <summary>It needs to be drawn again.</summary>
        public event Action Changed;
        /// <summary>You let go of it here, 0 to 1.</summary>
        public event Action<double> Chosen;

        public SeekBar() { Cursor = System.Windows.Input.Cursors.Hand; Focusable = false; }

        internal void Press(double x) { Held = true; Drag(x); }
        internal void Drag(double x)
        {
            if (!Held) return;
            At = Math.Max(0, Math.Min(1, (x - Edge) / Math.Max(1, Width - 2 * Edge)));
            if (Changed != null) Changed();
        }
        internal void Drop() { if (!Held) return; Held = false; if (Chosen != null) Chosen(At); if (Changed != null) Changed(); }

        /// <summary>Let go without going anywhere: another song started, say.</summary>
        public void Cancel()
        {
            if (!Held) return;
            Held = false;
            if (IsMouseCaptured) ReleaseMouseCapture();
            if (Changed != null) Changed();
        }

        protected override void OnMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e) { if (CaptureMouse()) Press(e.GetPosition(this).X); e.Handled = true; }
        protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e) { Drag(e.GetPosition(this).X); }
        protected override void OnMouseLeftButtonUp(System.Windows.Input.MouseButtonEventArgs e) { Drag(e.GetPosition(this).X); Drop(); if (IsMouseCaptured) ReleaseMouseCapture(); e.Handled = true; }
        protected override void OnLostMouseCapture(System.Windows.Input.MouseEventArgs e) { Cancel(); }
        protected override void OnMouseEnter(System.Windows.Input.MouseEventArgs e) { if (Changed != null) Changed(); }
        protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e) { if (Changed != null) Changed(); }
        protected override void OnRender(DrawingContext d) { d.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); }
    }

    /// <summary>The player: the cover, the song, how far into it you are and its keys. On your screen the keys only show how
    /// things are; on the Music page they work. Long names slide instead of resizing it, and nothing shows while nothing
    /// plays.</summary>
    class SongVisual : MusicPanel
    {
        readonly Dictionary<string, MusicIcon> icons = new Dictionary<string, MusicIcon>();
        readonly Dictionary<string, Button> keys = new Dictionary<string, Button>();
        readonly Brush lit, dim, strong, small;
        SongInfo song;
        string drawn;
        double part;

        /// <summary>A key was clicked: "previous", "toggle", "next", "shuffle", "repeat", or "bars" and "lyrics" for those two panels.</summary>
        public event Action<string> Clicked;
        public bool BarsOn = true, LyricsOn = true;     // whether the other two are on your screen too

        public SongVisual(Color accent, string look, bool works = false) : base(Overlays.SongId, "player", accent, look)
        {
            strong = Ink.B(accent);
            small = Ink.B(Words(accent));
            lit = Ink.B(Ink.Hex(names ? "#CDCDCF" : "#9C9C9C"));
            dim = Ink.B(Ink.Hex(names ? "#33343A" : "#4A4A4A"));
            if (names) { double x = 55; foreach (string k in new[] { "bars", "shuffle", "previous", "toggle", "next", "repeat", "lyrics" }) { Key(k, x, top + 71, works); x += 18.33; } }
            else { Key("bars", 11.6, 53.2, works); Key("previous", 53.4, 53.2, works); Key("toggle", 78, 53.2, works); Key("next", 102.6, 53.2, works); Key("lyrics", 144.4, 53.2, works); }
            Title = names ? new Slider(Font, 10, TitleGrey, 55, top + 22, 153) : new Slider(Font, 8, ShineTitle, 33, 17, 115);
            Artist = names ? new Slider(Font, 10, ArtistGrey, 55, top + 33.6, 153) : new Slider(Font, 8, ShineArtist, 33, 27, 115);
            Children.Add(Title); Children.Add(Artist);
            if (works)
            {
                Seek = new SeekBar { Width = barW + 2 * SeekBar.Edge, Height = names ? 12 : 11, IsEnabled = false, Tag = "music:seek" };
                System.Windows.Automation.AutomationProperties.SetName(Seek, "Where you are in the song");
                SetLeft(Seek, barX - SeekBar.Edge);
                SetTop(Seek, names ? top + 50.5 : 31.5);
                Seek.Changed += () => inside.InvalidateVisual();
                Seek.Chosen += at => { if (song != null && Sought != null) Sought(TimeSpan.FromSeconds(song.Length.TotalSeconds * at)); };
                Children.Add(Seek);
            }
            Show(null);
        }

        double barX { get { return names ? 12 : 7; } }
        double barW { get { return names ? 196 : 142; } }

        /// <summary>The time bar's grip, where the keys work.</summary>
        public SeekBar Seek { get; private set; }
        /// <summary>The bar was let go of here in the song.</summary>
        public event Action<TimeSpan> Sought;

        /// <summary>All that can be clicked.</summary>
        public IEnumerable<FrameworkElement> Working { get { foreach (var b in keys.Values) yield return b; if (Seek != null) yield return Seek; } }

        internal readonly Slider Title, Artist;

        void Key(string what, double x, double y, bool works)
        {
            var icon = new MusicIcon(names ? Names : Shine);
            icons[what] = icon;
            FrameworkElement e = icon;
            if (works)
            {
                var b = new Button { Style = UI.S("BareBtn"), Content = icon, Width = 16, Height = 14, Tag = "music:" + what };
                b.Click += (s, a) => { if (Clicked != null) Clicked(what); };
                keys[what] = b;
                e = b;
            }
            SetLeft(e, x - e.Width / 2);
            SetTop(e, y - e.Height / 2);
            Children.Add(e);
        }

        public IEnumerable<Button> Buttons { get { return keys.Values; } }
        public Button KeyOf(string what) { Button b; return keys.TryGetValue(what, out b) ? b : null; }
        public string IconOf(string what) { return icons.ContainsKey(what) ? icons[what].Shown : null; }
        public bool IsLit(string what) { return lights.Contains(what); }
        readonly HashSet<string> lights = new HashSet<string>();

        public string TitleText { get { return song == null ? "" : song.Title; } }

        /// <summary>Shows a song. One that isn't Real is a stand-in, for the page when nothing plays: its keys don't do anything.</summary>
        public void Show(SongInfo s)
        {
            Opacity = s == null ? 0 : 1;     // nothing playing: nothing in your clips
            if (Seek != null && (s == null || song == null || s.Key != song.Key)) Seek.Cancel();     // not in another song
            if (s == null) { song = null; drawn = null; Title.Show("", false); Artist.Show("", false); return; }
            var p = s.PositionNow();
            double now = s.Length > TimeSpan.Zero ? Math.Max(0, Math.Min(1, p.TotalSeconds / s.Length.TotalSeconds)) : 0;
            string sig = s.Key + "|" + MainWindow.Clock(p) + "|" + s.Length + "|" + Math.Round(now * 400) + "|" + s.Playing + s.Shuffle + s.Repeat + BarsOn + LyricsOn + s.CanSeek + (s.Art == null ? 0 : s.Art.GetHashCode());
            if (sig == drawn) return;
            drawn = sig;
            song = s;
            part = now;
            inside.InvalidateVisual();
            Title.Show(s.Title, s.Playing); Artist.Show(s.Artist, s.Playing);
            if (Seek != null) Seek.IsEnabled = s.Real && s.CanSeek && s.Length > TimeSpan.Zero;
            Light("bars", "bars", BarsOn, true);
            Light("lyrics", "lyrics", LyricsOn, true);
            Light("previous", "previous", true, s.Real);
            Light("toggle", s.Playing ? "pause" : "play", true, s.Real);
            Light("next", "next", true, s.Real);
            Light("shuffle", "shuffle", s.Shuffle == true, s.Real && s.Shuffle != null);
            Light("repeat", "repeat", s.Repeat == "all" || s.Repeat == "one", s.Real && s.Repeat.Length > 0);
        }

        void Light(string key, string picture, bool on, bool can)
        {
            if (!icons.ContainsKey(key)) return;
            bool side = key == "bars" || key == "lyrics";
            icons[key].Show(picture, !on || !can ? dim : side && !names ? small : lit);
            if (on && can) lights.Add(key); else lights.Remove(key);
            Button b;
            if (!keys.TryGetValue(key, out b)) return;
            b.IsEnabled = can;
            b.ToolTip = key == "bars" ? on ? "Take the visualizer off your screen" : "Put the visualizer on your screen"
                : key == "lyrics" ? on ? "Take the lyrics off your screen" : "Put the lyrics on your screen"
                : key == "previous" ? "The song before" : key == "next" ? "The next song" : key == "toggle" ? picture == "pause" ? "Pause" : "Play"
                : key == "shuffle" ? on ? "Shuffle is on" : "Shuffle is off" : on ? song.Repeat == "one" ? "Repeats this song" : "Repeats them all" : "Repeat is off";
            System.Windows.Automation.AutomationProperties.SetName(b, (string)b.ToolTip);
        }

        static readonly Brush TitleGrey = Ink.B(Ink.Hex("#C4C4C6")), ArtistGrey = Ink.B(Ink.Hex("#77787D")), AppGrey = Ink.B(Ink.Hex("#515258")), TimeGrey = Ink.B(Ink.Hex("#A2A2A5"));
        static readonly Brush ShineTitle = Ink.B(Ink.Hex("#E4E4E4")), ShineArtist = Ink.B(Ink.Hex("#B4B4B4")), ShineTime = Ink.B(Ink.Hex("#6C6C6C"));
        static readonly Brush TrackEdge = Ink.B(Ink.Hex("#0C0C0F")), Track = Ink.B(Ink.Hex("#1C1D22")), ShineTrack = Ink.B(Ink.Hex("#161616"));

        protected override void Draw(DrawingContext d)
        {
            var s = song;
            if (s == null) return;
            bool held = Seek != null && Seek.Held, grip = held || Seek != null && Seek.IsEnabled && Seek.IsMouseOver;
            double part = held ? Seek.At : this.part;
            string length = s.Length > TimeSpan.Zero ? MainWindow.Clock(s.Length) : "", now = MainWindow.Clock(held ? TimeSpan.FromSeconds(s.Length.TotalSeconds * part) : s.PositionNow());
            if (names)
            {
                Cover(d, s.Art, new Rect(12, top + 12, 35, 35));

                if (s.App.Length > 0)
                {
                    var note = Words("\u266B", new FontFamily("Segoe UI Symbol"), 9, AppGrey, FontWeights.Normal);
                    d.DrawText(note, new Point(55, top + 45 - note.Baseline));
                    Say(d, s.App.ToLowerInvariant(), 9.6, AppGrey, 65.5, top + 45, 142);
                }
                Box(d, TrackEdge, 12, top + 54, 196, 5);
                Box(d, Track, 13, top + 55, 194, 3);
                Box(d, strong, 12, top + 54.6, 196 * part, 3.4);
                if (grip) Box(d, strong, 12 + 196 * part - 2, top + 52, 4, 9);
                Say(d, now, 9.6, TimeGrey, 12, top + 74.4, 34);
                Right(d, length, 9.6, TimeGrey, 208, top + 74.4);
                return;
            }
            Box(d, TrackEdge, 7, 8.6, 21, 21);
            Cover(d, s.Art, new Rect(7.5, 9.1, 20, 20));

            Box(d, TrackEdge, 6.5, 35, 143, 3.6);
            Box(d, ShineTrack, 7.5, 36, 141, 1.6);
            Box(d, strong, 7, 35.8, 142 * part, 1.9);
            if (grip) Box(d, strong, 7 + 142 * part - 1.5, 33.4, 3, 6.8);
            Say(d, now, 7.6, ShineTime, 6.8, 46.6, 40);
            Right(d, length, 7.6, ShineTime, 149, 46.6);
        }

        void Right(DrawingContext d, string text, double size, Brush colour, double x, double baseline)
        {
            if (text.Length == 0) return;
            var t = Words(text, Font, size, colour, FontWeights.Normal);
            d.DrawText(t, new Point(x - t.WidthIncludingTrailingWhitespace, baseline - t.Baseline));
        }

        void Cover(DrawingContext d, ImageSource art, Rect r)
        {
            if (art == null)
            {
                Box(d, Ink.B(Ink.Hex(names ? "#1E1F24" : "#2A2A2A")), r.X, r.Y, r.Width, r.Height);
                var note = Words("\u266B", new FontFamily("Segoe UI Symbol"), r.Width * 0.5, names ? AppGrey : ShineTime, FontWeights.Normal);
                d.DrawText(note, new Point(r.X + (r.Width - note.WidthIncludingTrailingWhitespace) / 2, r.Y + (r.Height - note.Height) / 2));
                return;
            }
            var b = new ImageBrush(art) { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.HighQuality);
            b.Freeze();
            Box(d, b, r.X, r.Y, r.Width, r.Height);
        }
    }

    /// <summary>The visualizer: a bar for each pitch, bass on the left.</summary>
    class BarsVisual : MusicPanel
    {
        public readonly int Count;
        readonly double[] now, caps, hold;
        readonly Brush bar;
        readonly GuidelineSet sides;
        static readonly Brush Cap = Ink.B(Ink.Hex("#56575C"));

        public BarsVisual(Color accent, string look) : base(Overlays.BarsId, "visualizer", accent, look)
        {
            Count = names ? 40 : 32;
            now = new double[Count]; caps = new double[Count]; hold = new double[Count];
            var b = names ? new LinearGradientBrush(Ink.Light(accent, 0.42), Ink.Dark(accent, 0.5), 90) : new LinearGradientBrush(accent, Ink.Dark(accent, 0.6), 90);
            b.Freeze();
            bar = b;
            sides = new GuidelineSet(Enumerable.Range(0, Count).SelectMany(i => names ? new[] { 15 + i * 4.8, 18.4 + i * 4.8 } : new[] { 7 + i * 4.49, 10.2 + i * 4.49 }).ToArray(), new[] { names ? top + 55 : 54.2 });
            sides.Freeze();
        }

        public double[] Now { get { return now; } }
        public bool Still { get { return now.All(x => x < 0.004) && caps.All(x => x < 0.004); } }

        /// <summary>These bars at once, for a picture.</summary>
        public void Set(double[] to)
        {
            for (int i = 0; i < Count; i++) { now[i] = to[i]; caps[i] = Math.Min(1, to[i] + 0.06); }
            inside.InvalidateVisual();
        }

        /// <summary>Moves them towards what's heard now: quickly up, falling back down by themselves. The caps stay up a moment longer.</summary>
        public void Step(double[] to, double seconds)
        {
            if (Still && to.All(x => x <= 0)) return;    // nothing to draw again
            seconds = Math.Max(0, Math.Min(0.1, seconds));
            for (int i = 0; i < Count; i++)
            {
                now[i] = to[i] > now[i] ? now[i] + (to[i] - now[i]) * Math.Min(1, seconds * 22) : Math.Max(to[i], now[i] - seconds * 2.1);
                if (now[i] >= caps[i]) { caps[i] = now[i]; hold[i] = 0.28; }
                else if ((hold[i] -= seconds) < 0) caps[i] = Math.Max(now[i], caps[i] - seconds * 0.75);
            }
            inside.InvalidateVisual();
        }

        protected override void Draw(DrawingContext d)
        {
            if (names)
            {
                Box(d, WellLine, 12, top + 12, 196, 46);
                Box(d, Well, 13, top + 13, 194, 44);
                // drawn 30 times a second, so as little as can be: sharp sides from one set of guides, the caps as one shape
                double floor = top + 55;
                d.PushGuidelineSet(sides);
                var tops = new StreamGeometry();
                using (var c = tops.Open()) for (int i = 0; i < Count; i++)
                {
                    double x = 15 + i * 4.8, high = Math.Max(1, now[i] * 36), y = floor - Math.Max(high + 1.6, 3 + caps[i] * 36);
                    d.DrawRectangle(high <= 1 ? Cap : bar, null, new Rect(x, floor - high, 3.4, high));
                    c.BeginFigure(new Point(x, y), true, true);
                    c.LineTo(new Point(x + 3.4, y), false, false); c.LineTo(new Point(x + 3.4, y - 1), false, false); c.LineTo(new Point(x, y - 1), false, false);
                }
                tops.Freeze();
                d.DrawGeometry(Cap, null, tops);
                d.Pop();
                return;
            }
            d.PushGuidelineSet(sides);
            for (int i = 0; i < Count; i++)
            {
                double high = Math.Max(1, now[i] * 44);
                d.DrawRectangle(bar, null, new Rect(7 + i * 4.49, 54.2 - high, 3.2, high));
            }
            d.Pop();
        }
    }

    /// <summary>The lyrics: the line being sung in the middle, the ones round it dimmer the further away they are. They slide
    /// up as the song goes on. Nothing shows without lyrics.</summary>
    class LyricsVisual : MusicPanel
    {
        Lyrics lyrics;
        int line = -2, peek;
        string words = "";
        DateTime peekedAt;
        readonly Brush[] shades;
        static readonly DependencyProperty SlideProperty = DependencyProperty.Register("Slide", typeof(double), typeof(LyricsVisual),
            new PropertyMetadata(0.0, (o, e) => ((LyricsVisual)o).inside.InvalidateVisual()));

        public LyricsVisual(Color accent, string look) : base(Overlays.LyricsId, "lyrics", accent, look)
        {
            shades = names ? new[] { "#DADADC", "#66676C", "#45464B", "#2E2F34" }.Select(c => Ink.B(Ink.Hex(c))).ToArray()
                : new[] { Ink.B(Words(accent)), Ink.B(Ink.Hex("#929292")), Ink.B(Ink.Hex("#929292")), Ink.B(Ink.Hex("#4C4C4C")) };
            Show(null, TimeSpan.Zero, "");
        }

        /// <summary>The line in the middle: what's being sung, or "" before the first one.</summary>
        public string Line { get { return lyrics == null || line < 0 || line >= lyrics.Lines.Count ? "" : lyrics.Lines[line].Text; } }
        public string Said { get { return words; } }
        public int Peeking { get { return peek; } }
        public bool CanPeek { get { return lyrics != null; } }

        /// <summary>The song's lyrics at this time in it. Without any, these words instead (none: nothing shows).</summary>
        public void Show(Lyrics l, TimeSpan t, string instead)
        {
            if (l != null && !l.Synced) l = null;
            string say = l == null ? instead ?? "" : "";
            int i = l == null ? -2 : l.IndexAt(t);
            Opacity = l == null && say.Length == 0 ? 0 : 1;
            if (peek != 0 && (DateTime.UtcNow - peekedAt).TotalSeconds > 4) { Slide(peek); peek = 0; }     // you looked ahead: back to the song
            if (l == lyrics && i == line && say == words) return;
            int by = l == lyrics && l != null ? i - line : 0;
            lyrics = l; line = i; words = say;
            Slide(Math.Abs(by) <= 2 && peek == 0 ? by : 0);
            inside.InvalidateVisual();
        }

        /// <summary>Scrolls through them. A few seconds later it's back at the line being sung.</summary>
        public void Peek(int by)
        {
            if (lyrics == null) return;
            int to = Math.Max(-Math.Max(0, line), Math.Min(lyrics.Lines.Count - 1 - Math.Max(0, line), peek + by));
            peekedAt = DateTime.UtcNow;
            if (to == peek) return;
            Slide(to - peek);
            peek = to;
            inside.InvalidateVisual();
        }

        void Slide(double lines)
        {
            BeginAnimation(SlideProperty, null);
            if (lines == 0 || !IsLoaded) return;
            var a = new DoubleAnimation(lines, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            Timeline.SetDesiredFrameRate(a, 40);
            BeginAnimation(SlideProperty, a);
        }

        protected override void Draw(DrawingContext d)
        {
            double pitch = names ? 14.8 : 10.85, middle = names ? top + 60 : 53.6, size = names ? 10 : 8;
            double left = names ? 16.5 : 7.4, room = names ? 187 : 185;
            Rect well = names ? new Rect(13, top + 13, 194, 88) : new Rect(6, 6, 188, 90);
            if (names)
            {
                Box(d, WellLine, 12, top + 12, 196, 90);
                Box(d, Well, well.X, well.Y, well.Width, well.Height);
            }
            if (lyrics == null)
            {
                if (words.Length == 0) return;
                var t = Words(words, Font, size, shades[1], FontWeights.Normal);
                t.MaxTextWidth = room - 8;
                t.TextAlignment = TextAlignment.Center;
                t.MaxTextHeight = well.Height - 6;
                d.DrawText(t, new Point(left + 4, well.Y + (well.Height - t.Height) / 2));
                return;
            }
            d.PushClip(new RectangleGeometry(well));
            double slide = (double)GetValue(SlideProperty);
            int around = names ? 4 : 5, centre = line + peek;
            for (int i = Math.Max(0, centre - around); i <= Math.Min(lyrics.Lines.Count - 1, centre + around); i++)
            {
                double away = i - centre + slide;
                int shade = (int)Math.Round(Math.Abs(away));
                if (shade > 3) continue;
                bool sung = i == line;
                string text = lyrics.Lines[i].Text;
                if (text.Length == 0) text = "\u266A";
                double y = middle + away * pitch, x = left + (sung && names ? 4 : 0);
                Brush colour = shades[sung ? 0 : Math.Max(1, shade)];
                if (sung) Sung(d, text, size, colour, x, y, room - (x - left)); else Say(d, text, size, colour, x, y, room);
            }
            d.Pop();
        }

        /// <summary>The line being sung is never cut off: a long one gets a little smaller, a very long one goes on two rows.</summary>
        void Sung(DrawingContext d, string text, double size, Brush colour, double x, double y, double room)
        {
            double wide = Words(text, Font, size, colour, FontWeights.Normal).WidthIncludingTrailingWhitespace;
            if (wide <= room) { Say(d, text, size, colour, x, y, room); return; }
            if (wide * 0.84 <= room) { Say(d, text, size * room / wide * 0.995, colour, x, y, room + 2); return; }
            int half = text.Length / 2, cut = -1;
            for (int i = 1; i < text.Length - 1; i++) if (text[i] == ' ' && (cut < 0 || Math.Abs(i - half) < Math.Abs(cut - half))) cut = i;
            string one = cut < 0 ? text.Substring(0, half) : text.Substring(0, cut), two = cut < 0 ? text.Substring(half) : text.Substring(cut + 1);
            double most = Math.Max(Words(one, Font, size, colour, FontWeights.Normal).WidthIncludingTrailingWhitespace, Words(two, Font, size, colour, FontWeights.Normal).WidthIncludingTrailingWhitespace);
            double small = size * Math.Max(0.5, Math.Min(0.82, room / most * 0.995));
            Say(d, one, small, colour, x, y - small * 0.56, room + 2);
            Say(d, two, small, colour, x, y + small * 0.56, room + 2);
        }
    }

    /// <summary>The panels under each other, for the Music page, the Overlays page and pictures. Alive, they follow what's
    /// playing; while nothing is, an example shows how they'll look, or on the Music page what to do.</summary>
    class MusicStack : Canvas
    {
        static int count;
        readonly string me = "stack" + ++count;
        readonly Core core;
        readonly bool live, page;
        readonly string[] ids;
        readonly DispatcherTimer timer;
        readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        double before;
        int beat;

        public readonly SongVisual Song;
        public readonly BarsVisual Bars;
        public readonly LyricsVisual Lyrics;
        public bool Example { get; private set; }

        public MusicStack(Core core, ICollection<string> show, bool live, bool page)
        {
            this.core = core;
            this.page = page;
            this.live = live;
            ids = show.ToArray();
            string look = core.S.MusicLook;
            Color accent = core.AccentColor;
            Song = new SongVisual(accent, look, page);
            Bars = new BarsVisual(accent, look);
            Lyrics = new LyricsVisual(accent, look);
            double y = 0, wide = 0;
            foreach (MusicPanel p in new MusicPanel[] { Song, Bars, Lyrics })
            {
                if (!show.Contains(p == Song ? Overlays.SongId : p == Bars ? Overlays.BarsId : Overlays.LyricsId)) continue;
                SetTop(p, y);
                Children.Add(p);
                y += p.Height + Gap(look);
                wide = Math.Max(wide, p.Width);
            }
            foreach (MusicPanel p in Children) SetLeft(p, 0);
            Width = wide;
            Height = y - Gap(look);
            Step(true);
            if (!live) return;
            timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(ids.Contains(Overlays.BarsId) ? 33 : 132) };
            timer.Tick += (s, e) =>
            {
                var w = Window.GetWindow(this);
                if (w != null && w.WindowState != WindowState.Minimized) Step(false);
            };
            // only while you can see it: not with the window in the tray
            IsVisibleChanged += (s, e) =>
            {
                if (IsVisible) { if (page && core.Music != null) core.Music.Need(me); timer.Start(); }
                else { timer.Stop(); if (page && core.Music != null) core.Music.Release(me); }
            };
        }

        public static double Gap(string look) { return look == MusicPanel.Shine ? 6 : 2; }

        internal bool Running { get { return timer != null && timer.IsEnabled; } }

        /// <summary>Shows how things are now. At once: without waiting for its turn, and the bars without moving there.</summary>
        internal void Step(bool atOnce)
        {
            var ov = core.Overlays;
            var m = core.Music;
            // away from the Music page it only looks at what's playing while it's on your screen
            var s = m == null || !page && !(live && ov != null && ids.Any(ov.IsOn)) ? null : m.Song;
            Example = s == null && !page;
            double t = clock.Elapsed.TotalSeconds, passed = t - before;
            before = t;
            bool bars = ids.Contains(Overlays.BarsId);
            if (atOnce || !bars || beat++ % 4 == 0)
            {
                var S = core.S;
                Song.BarsOn = Example || ov != null && ov.IsOn(Overlays.BarsId);
                Song.LyricsOn = Example || ov != null && ov.IsOn(Overlays.LyricsId);
                if (Example)
                {
                    Song.Show(SampleSong());
                    Lyrics.Show(SampleWords, TimeSpan.FromSeconds(42.5), "");
                }
                else
                {
                    Song.Show(s ?? new SongInfo { Title = "Nothing's playing", Artist = MediaSession.Problem.Length > 0 && MusicMonitor.TestSource == null ? "Windows didn't answer: " + MediaSession.Problem : "Play a song and it shows up here", Real = false });
                    var l = s == null ? null : m.Lyrics;
                    bool has = l != null && l.Synced;
                    Lyrics.Show(l, s == null ? TimeSpan.Zero : s.PositionNow() + TimeSpan.FromMilliseconds(S.LyricsOffsetMs),
                        has ? "" : !S.LyricsOn ? "Turn on Find lyrics to see them here" : s == null ? "The words show up here" : m.LyricsStatus.Length > 0 ? m.LyricsStatus : "No lyrics yet");
                }
            }
            if (!bars) return;
            var now = Example ? SoundBars.Made(Bars.Count, atOnce ? 1.3 : 1.3 + t) : core.Sound.Read(s, Bars.Count);
            if (atOnce) Bars.Set(now); else Bars.Step(now, passed);
        }

        /// <summary>A made-up song for examples.</summary>
        public static SongInfo SampleSong()
        {
            return new SongInfo { App = "Spotify", Title = "Name of the song", Artist = "Who it's by", Playing = true, Length = TimeSpan.FromSeconds(214), Position = TimeSpan.FromSeconds(42.5), PositionAt = DateTime.UtcNow, Shuffle = true, Repeat = "none", Art = SampleCover };
        }

        static readonly Lyrics SampleWords = new Lyrics { Lines = Sovereign.Lyrics.ParseLrc(Core.SampleLrc) };
        static ImageSource sampleCover;

        /// <summary>A made-up cover, drawn here.</summary>
        public static ImageSource SampleCover
        {
            get
            {
                if (sampleCover != null) return sampleCover;
                var cover = new RenderTargetBitmap(200, 200, 96, 96, PixelFormats.Pbgra32);
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x2B, 0x1E, 0x5C), Color.FromRgb(0xE0, 0x6C, 0x8A), 45), null, new Rect(0, 0, 200, 200));
                    dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xD6, 0x6B)), null, new Point(130, 80), 38, 38);
                }
                cover.Render(dv);
                cover.Freeze();
                return sampleCover = cover;
            }
        }
    }
}
