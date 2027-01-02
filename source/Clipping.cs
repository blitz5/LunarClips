using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Sovereign
{
    /// <summary>Cards in one or two columns, each put under the shorter one.</summary>
    class ColumnsPanel : Panel
    {
        public double MinColumn = 326, Gap = 18;
        readonly List<Rect> places = new List<Rect>();

        public int Columns(double w) { return w >= MinColumn * 2 + Gap ? 2 : 1; }
        public double ColumnWidth(double w) { int n = Columns(w); return Math.Floor((w - Gap * (n - 1)) / n); }

        protected override Size MeasureOverride(Size avail)
        {
            double w = double.IsInfinity(avail.Width) ? MinColumn * 2 + Gap : avail.Width, one = ColumnWidth(w);
            var ends = new double[Columns(w)];
            places.Clear();
            foreach (UIElement c in InternalChildren)
            {
                c.Measure(new Size(one, double.PositiveInfinity));
                int at = Array.IndexOf(ends, ends.Min());
                places.Add(new Rect(at * (one + Gap), ends[at], one, c.DesiredSize.Height));
                ends[at] += c.DesiredSize.Height + Gap;
            }
            return new Size(w, Math.Max(0, ends.Max() - Gap));
        }

        protected override Size ArrangeOverride(Size final)
        {
            for (int i = 0; i < InternalChildren.Count && i < places.Count; i++) InternalChildren[i].Arrange(places[i]);
            return final;
        }
    }

    // ======================================================================== Clipping: Capture and Settings
    partial class MainWindow
    {
        // ------------------------------------------------------------ small parts both pages use
        /// <summary>A list to pick from, with an icon at its start.</summary>
        static FrameworkElement IconCombo(string glyph, IList<string[]> items, string selected, Action<string> set, double width)
        {
            var c = UI.Combo(items, selected, set, width);
            c.FontSize = 12;
            c.Height = 32;
            c.Padding = new Thickness(33, 0, 28, 0);
            var g = new Grid { Width = width };
            g.Children.Add(c);
            var icon = UI.Glyph(glyph, 13);
            icon.Foreground = UI.B("DimBrush");
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            icon.Margin = new Thickness(11, 0, 0, 0);
            icon.IsHitTestVisible = false;
            g.Children.Add(icon);
            return g;
        }

        static FrameworkElement SmallToggle(bool on, Action<bool> set, string tip)
        {
            var t = UI.Toggle(on, set);
            t.LayoutTransform = new ScaleTransform(0.8, 0.8);
            t.VerticalAlignment = VerticalAlignment.Center;
            t.ToolTip = tip;
            return t;
        }

        /// <summary>A card's heading: an icon and its name.</summary>
        static StackPanel CardHead(string glyph, string text)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            var g = UI.Glyph(glyph, 13.5);
            g.Foreground = UI.B("DimBrush");
            g.Margin = new Thickness(0, 1, 9, 0);
            sp.Children.Add(g);
            sp.Children.Add(new TextBlock { Text = text, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
            return sp;
        }

        // ------------------------------------------------------------ Capture
        /// <summary>Your screen as it's recorded, what goes into it beside it, and the replay under it.</summary>
        FrameworkElement CaptureTabPage()
        {
            var S = core.S;
            var fast = new List<Action>();
            var slow = new List<Action>();
            const double Side = 222, Gap = 18, Edge = 16, BarRoom = 540;

            // ---- the preview, with Save clip on it
            Action previewTick;
            var preview = PreviewFrame(0, true, out previewTick);
            var save = UI.Btn("Save clip", "PanelBtn", core.SaveReplay, "\uE896");
            save.Height = 30;
            save.Padding = new Thickness(13, 0, 14, 1);
            save.Background = UI.Hex("#B3101012");
            save.BorderBrush = UI.Hex("#59FFFFFF");
            save.Foreground = Brushes.White;
            save.HorizontalAlignment = HorizontalAlignment.Right;
            save.VerticalAlignment = VerticalAlignment.Top;
            save.Margin = new Thickness(0, 10, 10, 0);
            ToolTipService.SetShowOnDisabled(save, true);
            preview.Children.Add(save);

            // ---- what goes into it
            double inner = Side - 30;
            var panel = new StackPanel();
            panel.Children.Add(CardHead("\uE713", "Capture settings"));
            Action<string, FrameworkElement> field = (name, control) =>
            {
                panel.Children.Add(new TextBlock { Text = name, FontSize = 11.5, Foreground = UI.B("DimBrush"), Margin = new Thickness(0, 0, 0, 5) });
                control.HorizontalAlignment = HorizontalAlignment.Left;
                control.Margin = new Thickness(0, 0, 0, 11);
                panel.Children.Add(control);
            };
            var d0 = Displays.Resolve(S.Display);
            field("Display", IconCombo("\uE7F4", DisplayItems(d0).Select(x => new[] { x[0], x[1].Split('·')[0].Trim() + (x[1].Contains("Main") ? " (main)" : "") }).ToList(), d0.DeviceName, v => { S.Display = v; Changed(); }, inner));
            field("Capture source", IconCombo("\uE737", new[] { new[] { "screen", "Whole screen" }, new[] { "game", "Only the game" } }, S.CaptureArea, v => { S.CaptureArea = v; Changed(); }, inner));
            panel.Children.Add(new Border { Height = 1, Background = UI.B("SoftLineBrush"), Margin = new Thickness(0, 3, 0, 12) });
            panel.Children.Add(new TextBlock { Text = "Audio", FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush"), Margin = new Thickness(0, 0, 0, 9) });
            var mic = SoundBlock(false, fast, slow);
            mic.Margin = new Thickness(0, 0, 0, 14);
            panel.Children.Add(mic);
            panel.Children.Add(SoundBlock(true, fast, slow));
            var side = UI.Card(panel);
            side.Padding = new Thickness(14, 13, 14, 15);
            side.Margin = new Thickness(Gap, 0, 0, 0);
            side.Width = Side;
            side.VerticalAlignment = VerticalAlignment.Top;

            // ---- the replay, how much it keeps, and recording
            var bar = new Grid();
            for (int i = 0; i < 9; i++) bar.ColumnDefinitions.Add(new ColumnDefinition { Width = i % 2 == 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            Action<int, UIElement> into = (col, what) => { Grid.SetColumn(what, col); bar.Children.Add(what); };
            var one = new StackPanel { Orientation = Orientation.Horizontal };
            var ringIcon = UI.Glyph("\uE81C", 15);
            ringIcon.Foreground = UI.B("TextBrush");
            one.Children.Add(new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), BorderThickness = new Thickness(1.5), BorderBrush = UI.B("PanelOnLineBrush"), Background = UI.B("ChipBrush"), Child = ringIcon, VerticalAlignment = VerticalAlignment.Center });
            var words = new StackPanel { Margin = new Thickness(10, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Width = 146 };
            words.Children.Add(new TextBlock { Text = "Clipping", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush") });
            var state = new TextBlock { FontSize = 11, Foreground = UI.B("DimBrush"), Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            words.Children.Add(state);
            one.Children.Add(words);
            var on = (CheckBox)SmallToggle(S.ReplayEnabled, v => { if (v != S.ReplayEnabled) { core.SetReplay(v); Tick(); } }, "Turn instant replay on or off");
            one.Children.Add(on);
            into(0, one);
            Func<Border> divider = () => new Border { Width = 1, Height = 26, Background = UI.B("LineBrush"), VerticalAlignment = VerticalAlignment.Center };
            into(2, divider());
            var length = new StackPanel { Orientation = Orientation.Horizontal };
            var layers = UI.Glyph("\uE81E", 14);
            layers.Foreground = UI.B("DimBrush");
            layers.Margin = new Thickness(0, 0, 8, 0);
            length.Children.Add(layers);
            length.Children.Add(new TextBlock { Text = "Buffer length", FontSize = 12, Foreground = UI.B("TextBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 9, 0) });
            var usual = new[] { 15, 30, 45, 60, 120, 180, 300, 600, 1200, 1800, 3600 }.Concat(new[] { S.ReplaySeconds }).Distinct().OrderBy(s => s);
            var lengths = UI.Combo(usual.Select(s => new[] { s.ToString(), LengthText(s) }).ToList(), S.ReplaySeconds.ToString(), v => { S.ReplaySeconds = int.Parse(v); Changed(); Tick(); }, 92);
            lengths.FontSize = 12;
            lengths.Height = 30;
            lengths.Padding = new Thickness(11, 0, 26, 0);
            lengths.VerticalAlignment = VerticalAlignment.Center;
            length.Children.Add(lengths);
            into(4, length);
            into(6, divider());
            var rec = new Button { Style = UI.S("PanelBtn"), Height = 32, Padding = new Thickness(13, 0, 15, 1), VerticalAlignment = VerticalAlignment.Center };
            var recRow = new StackPanel { Orientation = Orientation.Horizontal };
            var recDot = new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(4.5), Background = UI.B("DangerBrush"), Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            var recText = new TextBlock { Text = "Record", VerticalAlignment = VerticalAlignment.Center };
            recRow.Children.Add(recDot);
            recRow.Children.Add(recText);
            rec.Content = recRow;
            rec.Click += (s, e) => core.ToggleRecording();
            into(8, rec);
            var barCard = UI.Card(bar);
            barCard.Padding = new Thickness(12, 9, 12, 9);
            barCard.Margin = new Thickness(0, 12, 0, 0);

            // ---- the bar goes under the preview, or under both when the preview is too narrow for it
            var main = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(Edge) };
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var left = new StackPanel();
            Border here = new Border(), below = new Border();
            left.Children.Add(preview);
            left.Children.Add(here);
            main.Children.Add(left);
            Grid.SetColumn(side, 1);
            main.Children.Add(side);
            Grid.SetRow(below, 1);
            Grid.SetColumnSpan(below, 2);
            main.Children.Add(below);
            var holder = new Grid();
            holder.Children.Add(main);
            var scroll = new ScrollViewer { Content = holder, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            Action<Size> place = room =>
            {
                holder.MinHeight = room.Height;
                double w = Math.Floor(room.Width - Edge * 2 - Gap - Side), most = room.Height - Edge * 2 - 12 - 56;
                bool under = w >= BarRoom;
                if (w * 9 / 16 > most) w = Math.Max(under ? BarRoom : 260, Math.Floor(most * 16 / 9));
                preview.Width = w;
                preview.Height = Math.Round(w * 9 / 16);
                barCard.Width = under ? w : w + Gap + Side;
                Border to = under ? here : below, from = under ? below : here;
                if (to.Child != barCard) { from.Child = null; to.Child = barCard; }
            };
            place(PanelRoom);
            scroll.SizeChanged += (s, e) => place(new Size(scroll.ActualWidth, scroll.ActualHeight));

            pageTick = () =>
            {
                var e = core.Engine;
                previewTick();
                foreach (var a in slow) a();
                if (on.IsChecked != S.ReplayEnabled) on.IsChecked = S.ReplayEnabled;
                string last = LengthText(S.ReplaySeconds), folder, name = NextClipFolder(out folder);
                double have = e.BufferedSeconds;
                state.Text = e.IsRunning ? have >= S.ReplaySeconds - 1 ? "Save the last " + last : "Filling up, " + (int)have + " of " + S.ReplaySeconds + " sec"
                    : e.Wanted ? e.LastError.Length > 0 ? e.LastError : "Getting ready"
                    : core.WaitingForGame ? "Waiting for a game"
                    : e.LastError.Length > 0 ? e.LastError : "Off";
                state.ToolTip = e.IsRunning ? "Clips go to " + name + "\n" + folder : core.WaitingForGame ? "Starts by itself when you open a game" : state.Text;
                save.IsEnabled = e.IsRunning;
                save.ToolTip = e.IsRunning ? "Save the last " + last + (S.HotkeySaveReplay.Length > 0 ? " (" + Hotkey.Pretty(S.HotkeySaveReplay) + ")" : "") : "Turn instant replay on first";
                recText.Text = e.Recording ? "Stop  " + Fmt.Duration((DateTime.UtcNow - e.RecordStartUtc).TotalSeconds) : "Record";
                recDot.CornerRadius = new CornerRadius(e.Recording ? 2 : 4.5);
                rec.ToolTip = (e.Recording ? "Stop the recording" : "Records until you stop it") + (S.HotkeyRecord.Length > 0 ? " (" + Hotkey.Pretty(S.HotkeyRecord) + ")" : "");
            };
            meterTick = () => { foreach (var a in fast) a(); };
            pageTick();
            return scroll;
        }

        /// <summary>One sound: whether it's recorded, its volume, and how loud it is now.</summary>
        FrameworkElement SoundBlock(bool desktop, List<Action> fast, List<Action> slow)
        {
            var S = core.S;
            var sp = new StackPanel();
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = UI.Glyph(desktop ? "\uE767" : "\uE720", 13.5);
            icon.Foreground = UI.B("DimBrush");
            icon.Margin = new Thickness(0, 0, 8, 0);
            head.Children.Add(icon);
            var name = new TextBlock { Text = desktop ? "System audio" : "Microphone", FontSize = 12.5, Foreground = UI.B("TextBrush"), VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
            Grid.SetColumn(name, 1);
            head.Children.Add(name);
            var low = new Grid { Margin = new Thickness(0, 5, 0, 0) };
            low.ColumnDefinitions.Add(new ColumnDefinition());
            low.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            int start = desktop ? S.DesktopVolume : S.MicVolume;
            var slider = new Slider { Style = UI.S("Slider"), Minimum = 0, Maximum = 200, Value = Math.Max(0, Math.Min(200, start)), TickFrequency = 5, IsSnapToTickEnabled = true, SmallChange = 5, LargeChange = 5, VerticalAlignment = VerticalAlignment.Center, ToolTip = "How loud it is in your clips. It doesn't change what you hear." };
            var percent = new TextBlock { Text = (int)slider.Value + "%", FontSize = 11.5, Width = 38, TextAlignment = TextAlignment.Right, Foreground = UI.B("DimBrush"), VerticalAlignment = VerticalAlignment.Center };
            slider.ValueChanged += (s, e) => { percent.Text = (int)slider.Value + "%"; if (desktop) S.DesktopVolume = (int)slider.Value; else S.MicVolume = (int)slider.Value; Changed(); };
            low.Children.Add(slider);
            Grid.SetColumn(percent, 1);
            low.Children.Add(percent);
            var meter = new LevelMeter { Height = 3, Margin = new Thickness(0, 6, 0, 0) };
            Action paint = () => { bool rec = desktop ? S.DesktopAudio : S.MicAudio; meter.Opacity = low.Opacity = rec ? 1 : 0.4; low.IsEnabled = rec; };
            var sw = SmallToggle(desktop ? S.DesktopAudio : S.MicAudio, v => { if (desktop) S.DesktopAudio = v; else S.MicAudio = v; paint(); Changed(); Tick(); }, desktop ? "Record what you hear" : "Record your voice, on its own track");
            Grid.SetColumn(sw, 2);
            head.Children.Add(sw);
            paint();
            sp.Children.Add(head);
            sp.Children.Add(low);
            sp.Children.Add(meter);
            fast.Add(() => { float p = desktop ? core.Engine.TakeDesktopPeak() : core.Engine.TakeMicPeak(); meter.Muted = desktop ? S.DesktopMuted : S.MicMuted; meter.Push((desktop ? S.DesktopAudio : S.MicAudio) ? p : -1); });
            slow.Add(() =>
            {
                string device = desktop ? core.Engine.DesktopDeviceName : core.Engine.MicDeviceName;
                bool muted = desktop ? S.DesktopMuted : S.MicMuted;
                name.Text = (desktop ? "System audio" : "Microphone") + (muted ? " (muted)" : "");
                name.ToolTip = !(desktop ? S.DesktopAudio : S.MicAudio) ? "Not recorded" : muted ? "Muted in Settings, Audio" : string.IsNullOrEmpty(device) ? "Follows Windows" : device;
            });
            return sp;
        }

        // ------------------------------------------------------------ Settings
        static string clipSetTab = "general";

        /// <summary>One line of a settings card: its name, and what sets it.</summary>
        static Border SetRow(string title, string tip, UIElement control)
        {
            var row = UI.Row(title, null, control);
            row.Style = null;
            row.Background = Brushes.Transparent;
            row.BorderThickness = new Thickness(0);
            row.MinHeight = 43;
            row.ToolTip = tip;
            var left = (StackPanel)((Grid)row.Child).Children[0];
            left.Margin = new Thickness(0, 0, 12, 0);
            var name = (TextBlock)left.Children[0];
            name.FontSize = 12.5;
            name.FontWeight = FontWeights.Normal;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.TextWrapping = TextWrapping.NoWrap;
            return row;
        }

        static void SetRows(StackPanel to, params Border[] rows)
        {
            for (int i = 0; i < rows.Length; i++)
            {
                if (i > 0) to.Children.Add(new Border { Height = 1, Background = UI.B("SoftLineBrush") });
                to.Children.Add(rows[i]);
            }
        }

        static Border SetCard(params UIElement[] kids)
        {
            var sp = new StackPanel();
            foreach (var k in kids) sp.Children.Add(k);
            return new Border { Style = UI.S("Card"), CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 14, 16, 12), Margin = new Thickness(0), Child = sp };
        }

        static ComboBox SetCombo(IList<string[]> items, string selected, Action<string> set, double width)
        {
            var c = UI.Combo(items, selected, set, width);
            c.FontSize = 12;
            c.Height = 30;
            c.Padding = new Thickness(11, 0, 27, 0);
            return c;
        }

        static Button SetBtn(string text, Action click)
        {
            var b = UI.Btn(text, "Btn", click);
            b.FontSize = 12;
            b.Height = 30;
            b.Padding = new Thickness(13, 0, 13, 1);
            return b;
        }

        /// <summary>A wide button with a round badge at its start.</summary>
        static Button BadgeBtn(string glyph, string text, Action click, out TextBlock label, out TextBlock badge)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            badge = UI.Glyph(glyph, 11.5);
            badge.Foreground = UI.B("TextBrush");
            g.Children.Add(new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = UI.B("ChipBrush"), Child = badge });
            label = new TextBlock { Text = text, Margin = new Thickness(9, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            if (Lang.Now != "en") { label.TextWrapping = TextWrapping.Wrap; label.FontSize = 11; label.LineHeight = 13; label.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; }     // two lines where one is too short
            Grid.SetColumn(label, 1);
            g.Children.Add(label);
            var b = new Button { Style = UI.S("PanelBtn"), Content = g, Padding = new Thickness(5, 0, 10, 0) };
            b.Click += (s, e) => click();
            return b;
        }

        static Button WideBtn(string text, string tip, Action click)
        {
            var b = new Button { Style = UI.S("PanelBtn"), Content = new TextBlock { Text = text, HorizontalAlignment = HorizontalAlignment.Center }, Padding = new Thickness(12, 0, 12, 1), Margin = new Thickness(0, 8, 0, 0), ToolTip = tip };
            b.Click += (s, e) => click();
            return b;
        }

        /// <summary>The clip settings used most, in two columns: the rest are on the full pages behind the gear.</summary>
        FrameworkElement ClipSettingsPage()
        {
            var S = core.S;
            var root = new Grid { Margin = new Thickness(18, 16, 6, 0) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition());
            var head = new Grid { Margin = new Thickness(0, 0, 12, 14) };
            var left = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
            var pills = new StackPanel { Orientation = Orientation.Horizontal };
            left.Children.Add(new Border { CornerRadius = new CornerRadius(17), BorderThickness = new Thickness(1), BorderBrush = UI.B("LineBrush"), Background = UI.B("InputBrush"), Padding = new Thickness(2), Child = pills });
            head.Children.Add(left);
            Button quick = null;
            quick = UI.Btn("Quick actions", "PanelBtn", () => UI.Menu(quick, false, new List<UI.MenuItem>
            {
                new UI.MenuItem("\uE896", "Save clip", core.SaveReplay),
                new UI.MenuItem("\uE7C8", core.Engine.Recording ? "Stop recording" : "Start recording", core.ToggleRecording),
                new UI.MenuItem("\uE722", "Take a screenshot", core.Screenshot),
                null,
                new UI.MenuItem("\uE838", "Open the clips folder", () => { Directory.CreateDirectory(S.ClipsFolder); Core.Open(S.ClipsFolder); }),
                new UI.MenuItem("\uE7F4", "Live preview window", () => OpenLivePreview(true))
            }), "\uE945");
            quick.Height = 32;
            quick.Padding = new Thickness(13, 0, 12, 1);
            var arrow = UI.Glyph("\uE76C", 9);
            arrow.Margin = new Thickness(9, 1, 0, 0);
            ((StackPanel)quick.Content).Children.Add(arrow);
            quick.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(quick);
            root.Children.Add(head);

            var cols = new ColumnsPanel { MinColumn = 264, Gap = 16, Margin = new Thickness(0, 0, 0, 18) };
            var scroll = new ScrollViewer { Content = cols, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Padding = new Thickness(0, 0, 12, 0) };
            Grid.SetRow(scroll, 1);
            root.Children.Add(scroll);

            double made = 0;
            Action follow = () => { };
            Action<double> fill = width =>
            {
                made = width;
                follow = () => { };
                cols.Children.Clear();
                double inside = cols.ColumnWidth(width) - 34, box = Math.Round(Math.Max(104, Math.Min(168, inside * 0.46)));
                if (clipSetTab == "sound") SoundCards(cols, inside, box);
                else if (clipSetTab == "keys") KeyCards(cols, inside);
                else follow = GeneralCards(cols, inside, box);
                follow();
            };
            string group = Guid.NewGuid().ToString("N");
            foreach (var t in new[] { new[] { "general", "General", "\uE713" }, new[] { "sound", "Sound", "\uE767" }, new[] { "keys", "Shortcuts", "\uE765" } })
            {
                string key = t[0];
                var rb = new RadioButton { Style = UI.S("PanelPill"), Content = t[1], Tag = t[2], GroupName = group, IsChecked = key == clipSetTab };
                rb.Checked += (s, e) => { clipSetTab = key; fill(made); scroll.ScrollToTop(); };
                pills.Children.Add(rb);
            }
            fill(PanelRoom.Width - 18 - 6 - 12 - 10);   // the last for its scroll bar
            // again when the window has become wider or narrower
            var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            Func<bool> off = () => cols.ActualWidth > 0 && (cols.ActualWidth < made - 1 || cols.ActualWidth > made + 14);
            wait.Tick += (s, e) => { wait.Stop(); if (root.IsLoaded && off()) fill(cols.ActualWidth); };
            cols.SizeChanged += (s, e) => { if (off()) { wait.Stop(); wait.Start(); } };
            pageTick = () => { if (Playing == null) follow(); };
            return root;
        }

        /// <summary>The first tab. What comes back keeps it up to date.</summary>
        Action GeneralCards(Panel cols, double inside, double box)
        {
            var S = core.S;
            var d0 = Displays.Resolve(S.Display);
            // ---- clips and recording
            var on = (CheckBox)SmallToggle(S.ReplayEnabled, v => { if (v != S.ReplayEnabled) { core.SetReplay(v); Tick(); } }, null);
            var lengths = UsualLengths(S);
            Border lengthRow = SetRow("Buffer length", "", SetCombo(lengths.Select(s => new[] { s.ToString(), LengthText(s) }).ToList(), S.ReplaySeconds.ToString(), v => { S.ReplaySeconds = int.Parse(v); Changed(); }, box));
            bool tight = inside < 290;     // the smallest windows: shorter words, so none are cut off
            var res = new List<string[]> { new[] { "0", tight ? "Native" : "Native (" + d0.Height + "p)" } }.Concat(ResolutionItems(d0).Skip(1)).ToList();
            if (!res.Any(r => r[0] == S.Height.ToString())) res.Add(new[] { S.Height.ToString(), S.Height + "p" });
            var fps = FpsItems(d0).Select(f => new[] { f[0], f[0] + " FPS" }).ToList();
            var encoders = EncoderItems.Select(e => new[] { e[0], e[0] == "auto" ? "Automatic" : tight ? e[1].Replace("NVIDIA ", "").Replace("Intel ", "") : e[1] }).ToList();
            var open = SetBtn("Open", () => { Directory.CreateDirectory(S.ClipsFolder); Core.Open(S.ClipsFolder); });
            Border folderRow = null;
            var change = SetBtn("Change", () =>
            {
                string f = FolderPicker.Pick(this, "Choose where to save clips", S.ClipsFolder);
                if (f != null) { S.ClipsFolder = f; Changed(); Reload(); }
            });
            folderRow = SetRow("Save folder", S.ClipsFolder, UI.HStack(change, open));
            ClipItem lastClip = null, lastRec = null;
            var showClip = SetBtn("Show", () => { if (lastClip != null) Core.Reveal(lastClip.Path); });
            var playClip = SetBtn("Play", () => { if (lastClip != null) OpenPlayer(Library.Item(lastClip.Path)); });
            var showRec = SetBtn("Show", () => { if (lastRec != null) Core.Reveal(lastRec.Path); });
            var clipRow = SetRow("Last clip", null, UI.HStack(playClip, showClip));
            var recRow = SetRow("Last recording", null, showRec);
            var rows = new StackPanel();
            SetRows(rows,
                SetRow("Clipping", "Always keeps what just happened, ready to save.", on),
                SetRow("Start clipping automatically", "Only runs while a game is open: starts and stops by itself.", SmallToggle(S.ReplayOnlyInGames, v => { S.ReplayOnlyInGames = v; Changed(); }, null)),
                lengthRow,
                SetRow("Resolution", "Lower is smaller files. Native keeps every detail.", SetCombo(res, S.Height.ToString(), v => { S.Height = int.Parse(v); Changed(); }, box)),
                SetRow("Frame rate", d0.Hz > 0 ? "Your screen shows " + d0.Hz + " a second. Above that, frames repeat." : "Higher is smoother, and makes bigger files.", SetCombo(fps, S.Fps.ToString(), v => { S.Fps = int.Parse(v); Changed(); }, box)),
                SetRow("File format", "MP4 plays everywhere.", SetCombo(new[] { new[] { "mp4", "MP4" }, new[] { "mkv", "MKV" }, new[] { "mov", "MOV" } }, S.Container, v => { S.Container = v; Changed(); }, box)),
                SetRow("Quality", "Higher is sharper in fast motion, and makes bigger files.", SetCombo(new[] { new[] { "0", "Low" }, new[] { "1", "Medium" }, new[] { "2", "High" }, new[] { "3", "Ultra" } }, S.Quality.ToString(), v => { S.Quality = int.Parse(v); Changed(); }, box)),
                SetRow("Motion blur", "Goes on after you save, while you're not in a game. Your clips keep their frame rate.", SetCombo(new[] { new[] { "0", "Off" }, new[] { "25", "Low" }, new[] { "50", "Medium" }, new[] { "100", "High" } }, S.ClipBlur <= 0 ? "0" : S.ClipBlur <= 37 ? "25" : S.ClipBlur <= 75 ? "50" : "100", v => { S.ClipBlur = int.Parse(v); Changed(); }, box)),
                SetRow("Encoder", "Automatic uses your graphics card.", SetCombo(encoders, S.Encoder, v => { S.Encoder = v; Changed(); }, box)),
                folderRow, clipRow, recRow);
            var first = CardHead("\uE714", "Clips and recording");
            first.Margin = new Thickness(0, 0, 0, 4);
            cols.Children.Add(SetCard(first, rows));

            // ---- how it's going
            var dot = UI.Dot(7);
            dot.Margin = new Thickness(0, 1, 8, 0);
            var state = new TextBlock { FontSize = 12, Foreground = UI.B("DimBrush"), TextTrimming = TextTrimming.CharacterEllipsis };
            var line = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            line.Children.Add(dot);
            line.Children.Add(state);
            var note = new TextBlock { FontSize = 11, Foreground = UI.B("MutedBrush"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 10, 4, 2) };
            cols.Children.Add(SetCard(CardHead("\uE713", "Sovereign Clipping"), line,
                WideBtn("Open all settings", "Every setting there is: capture, audio, hotkeys, games and more", () => Navigate("settings")),
                WideBtn("Open the live preview window", "Make it as big as you like, or put it on another screen", () => OpenLivePreview(true)), note));

            // ---- what comes out of it
            var outs = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(-4, -2, -4, 0) };
            TextBlock replayText, replayBadge, recText, recBadge, saveText, any, any2, gameText;
            Func<Button, Button> add = b => { b.Margin = new Thickness(4); outs.Children.Add(b); return b; };
            add(BadgeBtn("\uE81C", "Start replay", () => { core.SetReplay(!S.ReplayEnabled); Tick(); }, out replayText, out replayBadge));
            add(BadgeBtn("\uE7C8", "Start recording", core.ToggleRecording, out recText, out recBadge));
            var saveBtn = add(BadgeBtn("\uE896", "Save clip", core.SaveReplay, out saveText, out any));
            ToolTipService.SetShowOnDisabled(saveBtn, true);
            add(BadgeBtn("\uE722", "Screenshot", core.Screenshot, out any, out any2)).ToolTip = "Saves a picture of your screen";
            add(BadgeBtn("\uE737", "Whole screen", () => { S.CaptureArea = S.CaptureArea == "game" ? "screen" : "game"; Changed(); Tick(); }, out gameText, out any)).ToolTip = "Click to switch between your whole screen and only the game";
            add(BadgeBtn("\uE838", "Clips folder", () => { Directory.CreateDirectory(S.ClipsFolder); Core.Open(S.ClipsFolder); }, out any, out any2)).ToolTip = "Open the folder your clips are in";
            cols.Children.Add(SetCard(CardHead("\uE945", "Outputs"), outs));

            // ---- your overlays, as bright switches
            var shown = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(-4, -2, -4, 0) };
            var paints = new List<Action>();
            foreach (var kind in OverlayKind.All.Take(6))
            {
                var k = kind;
                var words = new TextBlock { Text = k.Name, FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(10, 0, 10, 1) };
                var light = new Ellipse { Width = 6, Height = 6, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 7, 8, 0) };
                var both = new Grid();
                both.Children.Add(words);
                both.Children.Add(light);
                var b = new Border { Height = 36, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Margin = new Thickness(4), Child = both, Cursor = System.Windows.Input.Cursors.Hand, Tag = "overlay:" + k.Id };
                Action paint = () =>
                {
                    bool lit = KindOn(k.Id);
                    b.Background = UI.B(lit ? "PanelOnBrush" : "BtnBrush");
                    b.BorderBrush = UI.B(lit ? "PanelOnLineBrush" : "LineBrush");
                    words.Foreground = UI.B(lit ? "PanelOnInkBrush" : "DimBrush");
                    light.Fill = UI.B(lit ? "SuccessBrush" : "MutedBrush");
                    b.ToolTip = lit ? "On your screen. Click to hide it" : "Click to show it on your screen";
                };
                b.MouseLeftButtonUp += (s, e) => { TurnKind(k.Id, !KindOn(k.Id)); paint(); };
                paints.Add(paint);
                shown.Children.Add(b);
            }
            cols.Children.Add(SetCard(CardHead("\uE8A9", "On your screen"), shown, WideBtn("Open Overlays", "All of them, and how they look", () => OpenKind("cards"))));

            int ticks = 0;
            return () =>
            {
                var e = core.Engine;
                if (on.IsChecked != S.ReplayEnabled) on.IsChecked = S.ReplayEnabled;
                lengthRow.ToolTip = "How much is kept, ready to save. " + ReplayCost();
                dot.Fill = UI.B(e.Recording ? "DangerBrush" : e.IsRunning ? "SuccessBrush" : e.Wanted ? "WarnBrush" : "MutedBrush");
                state.Text = e.Recording ? "Recording, " + Fmt.Duration((DateTime.UtcNow - e.RecordStartUtc).TotalSeconds)
                    : e.IsRunning ? "Running, " + EngineNumbers()
                    : e.LastError.Length > 0 ? e.LastError : core.WaitingForGame ? "Waiting for a game" : e.Wanted ? "Starting\u2026" : "Clipping is off";
                state.ToolTip = state.Text;
                UI.Say(note, e.IsRunning ? "CPU " + e.CpuPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%  ·  the replay takes " + Fmt.Size(System.Threading.Interlocked.Read(ref e.BufferBytes)) + (S.ReplayStore == "memory" ? " of memory" : " on disk") : "");
                replayText.Text = S.ReplayEnabled ? "Stop replay" : "Start replay";
                replayBadge.Text = S.ReplayEnabled ? "\uE71A" : "\uE81C";
                recText.Text = e.Recording ? tight ? "Stop" : "Stop recording" : tight ? "Record" : "Start recording";
                recBadge.Text = e.Recording ? "\uE71A" : "\uE7C8";
                recBadge.Foreground = UI.B("DangerBrush");
                saveBtn.IsEnabled = e.IsRunning;
                saveBtn.ToolTip = e.IsRunning ? "Saves the last " + LengthText(S.ReplaySeconds) : "Start the replay first";
                gameText.Text = S.CaptureArea == "game" ? tight ? "Game" : "Only the game" : tight ? "Screen" : "Whole screen";
                foreach (var p in paints) p();
                if (ticks++ % 3 != 0) return;
                var all = core.Lib.Scan().Where(i => i.Kind != "screenshot").OrderByDescending(i => i.Modified).ToList();
                lastClip = all.FirstOrDefault(i => i.Kind == "clip");
                lastRec = all.FirstOrDefault(i => i.Kind == "recording");
                int toBlur = core.Blurs != null ? core.Blurs.Left : 0;
                clipRow.ToolTip = (lastClip == null ? "None yet" : lastClip.Name + "  ·  " + Fmt.Size(lastClip.Bytes)) + (toBlur == 0 ? "" : "\n" + (toBlur == 1 ? "1 clip" : toBlur + " clips") + " to blur" + (core.Blurs.Working ? "" : ", after your game"));
                recRow.ToolTip = lastRec == null ? "None yet" : lastRec.Name + "  ·  " + Fmt.Size(lastRec.Bytes);
                playClip.IsEnabled = showClip.IsEnabled = lastClip != null;
                showRec.IsEnabled = lastRec != null;
            };
        }

        /// <summary>Frames a second. ffmpeg's counts of left-out and repeated pictures aren't shown: they only say that the
        /// screen or the game runs at another rate than the clip, and looked like a fault.</summary>
        string EngineNumbers()
        {
            var e = core.Engine;
            if ((DateTime.UtcNow - e.StartedUtc).TotalSeconds < 4 || e.Fps <= 0) return e.TargetFps + " FPS";
            return e.Fps.ToString("0", CultureInfo.InvariantCulture) + " of " + e.TargetFps + " FPS";
        }

        void SoundCards(Panel cols, double inside, double box)
        {
            var S = core.S;
            foreach (bool d in new[] { true, false })
            {
                bool desktop = d;
                var rows = new StackPanel();
                Func<double, FrameworkElement> volume = w =>
                {
                    var v = (StackPanel)UI.SliderBox(0, 200, desktop ? S.DesktopVolume : S.MicVolume, 5, x => x + "%", x => { if (desktop) S.DesktopVolume = (int)x; else S.MicVolume = (int)x; Changed(); }, w);
                    ((TextBlock)v.Children[1]).Width = 44;
                    ((TextBlock)v.Children[1]).FontSize = 12;
                    return v;
                };
                var record = SetRow("Record it", desktop ? "What you hear: the game, and everything else unless you leave it out." : "Your voice, on its own track.",
                    SmallToggle(desktop ? S.DesktopAudio : S.MicAudio, v => { if (desktop) S.DesktopAudio = v; else S.MicAudio = v; Changed(); }, null));
                var loud = SetRow("Volume in clips", "It doesn't change what you hear.", volume(box - 30));
                if (desktop)
                {
                    var what = SetRow("What to record", "Only the game leaves out music and notifications.", SetCombo(new[] { new[] { "all", "Everything" }, new[] { "game", "Only the game" } }, S.AudioCapture, v => { S.AudioCapture = v; Changed(); }, box));
                    var voice = SetRow("Voice chat", "Discord, TeamSpeak and Mumble. Its own track keeps your friends out of clips you share.", SetCombo(new[] { new[] { "mix", "In the clip" }, new[] { "track", "Own track" }, new[] { "off", "Leave out" } }, S.VoiceChat, v => { S.VoiceChat = v; Changed(); }, box));
                    what.IsEnabled = voice.IsEnabled = AudioRouting.Supported;
                    SetRows(rows, record, loud, what, voice);
                }
                else
                {
                    var hiss = (StackPanel)UI.SliderBox(0, 100, S.MicNoiseSuppression, 5, x => x <= 0 ? "Off" : x + "%", x => { S.MicNoiseSuppression = (int)x; Changed(); }, box - 30);
                    ((TextBlock)hiss.Children[1]).Width = 44;
                    ((TextBlock)hiss.Children[1]).FontSize = 12;
                    SetRows(rows, record, loud, SetRow("Less noise", "Turns down steady noise behind your voice, like a fan or hiss.", hiss));
                }
                var head = CardHead(desktop ? "\uE767" : "\uE720", desktop ? "System audio" : "Microphone");
                head.Margin = new Thickness(0, 0, 0, 4);
                cols.Children.Add(SetCard(head, rows, WideBtn("Open all sound settings", "Devices, tracks and apps on their own track", () => Navigate("audio"))));
            }
        }

        void KeyCards(Panel cols, double inside)
        {
            var S = core.S;
            Action<string, string, Action<StackPanel>> card = (glyph, title, rows) =>
            {
                var stack = new StackPanel();
                rows(stack);
                UI.Narrow(stack, inside, 0.6);
                var list = stack.Children.Cast<UIElement>().ToList();
                stack.Children.Clear();
                foreach (var r in list.OfType<Border>()) { r.Style = null; r.Background = Brushes.Transparent; r.BorderThickness = new Thickness(0); r.Padding = new Thickness(0, 8, 0, 8); }
                SetRows(stack, list.OfType<Border>().ToArray());
                var head = CardHead(glyph, title);
                head.Margin = new Thickness(0, 0, 0, 4);
                cols.Children.Add(SetCard(head, stack));
            };
            card("\uE714", "Clips", b =>
            {
                b.Children.Add(HotkeyRow("Save clip", null, S.HotkeySaveReplay, v => S.HotkeySaveReplay = v));
                b.Children.Add(HotkeyRow("Start / stop recording", null, S.HotkeyRecord, v => S.HotkeyRecord = v));
                b.Children.Add(HotkeyRow("Take screenshot", null, S.HotkeyScreenshot, v => S.HotkeyScreenshot = v));
            });
            card("\uE765", "The rest", b =>
            {
                b.Children.Add(HotkeyRow("Clipping on / off", null, S.HotkeyToggleReplay, v => S.HotkeyToggleReplay = v));
                b.Children.Add(HotkeyRow("Open Sovereign", null, S.HotkeyOpenApp, v => S.HotkeyOpenApp = v));
                b.Children.Add(HotkeyRow("Crosshair on / off", null, S.HotkeyCrosshair, v => S.HotkeyCrosshair = v));

            });
        }

        // ------------------------------------------------------------ what there is to choose from (also on the full pages)
        static readonly string[][] EncoderItems = { new[] { "auto", "Auto (recommended)" }, new[] { "nvenc", "NVIDIA NVENC" }, new[] { "amf", "AMD AMF" }, new[] { "qsv", "Intel Quick Sync" }, new[] { "x264", "CPU (x264)" } };

        static List<string[]> DisplayItems(DisplayInfo d0)
        {
            var l = Displays.List().Select(d => new[] { d.DeviceName, d.Label }).ToList();
            if (l.Count == 0) l.Add(new[] { d0.DeviceName, d0.Label });
            return l;
        }

        internal static List<string[]> ResolutionItems(DisplayInfo d0)
        {
            var res = new List<string[]> { new[] { "0", "Native  ·  " + d0.Width + "×" + d0.Height } };
            foreach (int h in new[] { 2160, 1440, 1080, 900, 720, 480 }) if (h < d0.Height) res.Add(new[] { h.ToString(), h + "p" });
            return res;
        }

        List<string[]> FpsItems(DisplayInfo d0) { return FpsItems(d0, core.S); }
        internal static List<string[]> FpsItems(DisplayInfo d0, AppSettings S)
        {
            var l = new List<string[]>();
            foreach (int f in new[] { 24, 30, 48, 50, 60, 75, 90, 100, 120, 144, 165, 200, 240, 300, 360, d0.Hz, S.Fps }.Where(f => f >= 24).Distinct().OrderBy(f => f))
                l.Add(new[] { f.ToString(), f + " FPS" + (f == 60 ? "  (recommended)" : f == 30 ? "  (smallest files)" : f == d0.Hz ? "  (your screen)" : "") });
            return l;
        }

        /// <summary>From 5 seconds to an hour, in steps that grow; your own length stays in it when it's in between.</summary>
        List<int> ReplayLengths() { return ReplayLengths(core.S); }
        static List<int> ReplayLengths(AppSettings S)
        {
            var l = new List<int>();
            for (int s = 5; s <= 3600; s += s < 60 ? 5 : s < 180 ? 15 : s < 600 ? 30 : s < 1200 ? 60 : 300) l.Add(s);
            if (!l.Contains(S.ReplaySeconds)) { l.Add(S.ReplaySeconds); l.Sort(); }
            return l;
        }
        /// <summary>The ones people use, and your own.</summary>
        internal static List<int> UsualLengths(AppSettings S)
        {
            return ReplayLengths(S).Where(s => s == S.ReplaySeconds || new[] { 5, 10, 15, 20, 30, 45, 60, 90, 120, 180, 300, 600, 900, 1200, 1800, 2700, 3600 }.Contains(s)).ToList();
        }

        /// <summary>The room a replay this long takes.</summary>
        string ReplayCost()
        {
            long need = core.Engine.EstimateBufferBytes(core.S.ReplaySeconds), most = MemoryPieces.DefaultMost();
            bool mem = core.S.ReplayStore == "memory";
            return "Uses about " + Fmt.Size(mem ? Math.Min(need, most) : need) + (mem ? " of memory" + (need > most ? " and " + Fmt.Size(need - most) + " of disk space" : "") : " of disk space") +
                (core.Engine.IsRunning && core.Engine.MeasuredBytesPerSec > 0 ? " (measured)" : " (estimate)");
        }
    }
}
