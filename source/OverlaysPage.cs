using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Sovereign
{
    partial class MainWindow
    {
        /// <summary>Something was added, removed or changed: the page catches up where it is, without being made again.</summary>
        internal void OverlaysChanged()
        {
            if (Current != "overlays" || overlay.Visibility == Visibility.Visible) return;
            if (overlaysRefresh != null) overlaysRefresh(); else Reload();
        }

        /// <summary>A save got its colour set: the colour set's properties say how it went.</summary>
        internal void LookDone()
        {
            if (SelectedSource == Overlays.LookId) OverlaysChanged();
        }

        double overlaysScroll;              // where the properties under the preview were scrolled to, kept when the page redraws
        Action sourceSelected;              // the Overlays page updates its list and properties when the pick changes
        Action overlaysRefresh;
        Action artChanged, placeChanged;    // the picked one may look different now; or be somewhere else

        /// <summary>The overlay picked on a preview, in Sources or on its own page: "input", "cam", "cover:file" or "preset:name".</summary>
        internal string SelectedSource;

        /// <summary>Picks an overlay (from the list or either preview) and shows its properties.</summary>
        internal void SelectSource(string id)
        {
            if (id == SelectedSource) return;
            SelectedSource = id;
            var a = sourceSelected;
            if (a != null && Current == "overlays") a();
        }

        void OverlayApplied() { if (artChanged != null) artChanged(); }

        /// <summary>The Overlays page: a card for every kind there is, one kind's own page, or all of yours on your screen.</summary>
        FrameworkElement OverlaysPage()
        {
            var ov = core.Overlays;
            ov.StateChanged -= OverlaysChanged;
            ov.StateChanged += OverlaysChanged;
            ov.Applied -= OverlayApplied;
            ov.Applied += OverlayApplied;
            if (SelectedSource != null && !ov.Order().Contains(SelectedSource)) SelectedSource = null;
            var kind = OverlayKind.Find(OverlayView);
            return kind != null ? KindPage(kind) : OverlayView == "screen" ? ArrangePage() : CardsPage();
        }

        /// <summary>
        /// Everything you have, laid out like a small studio: a big live preview that grows with the window, your overlays
        /// in a Sources list beside it (eye, lock, order), and underneath, below a bar you can drag to give the preview more
        /// or less room, the picked one's properties.
        /// </summary>
        FrameworkElement ArrangePage()
        {
            var S = core.S;
            var ov = core.Overlays;
            var order = ov.Order();

            var page = new Grid();
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var previewRow = new RowDefinition { MinHeight = 224 };
            page.RowDefinitions.Add(previewRow);
            page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(16) });
            var settingsRow = new RowDefinition { MinHeight = 150 };
            page.RowDefinitions.Add(settingsRow);
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // one line: the room is for the preview and what's under it
            var head = new DockPanel { Margin = new Thickness(PageLeft, 3, 14, 12) };
            var back = UI.Btn("All overlays", "Btn", () => OpenKind("cards"), "\uE76B");
            ((TextBlock)((StackPanel)back.Content).Children[0]).FontSize = 10;
            back.Height = 34;
            back.Padding = new Thickness(13, 0, 15, 1);
            head.Children.Add(back);
            head.Children.Add(new TextBlock { Text = "Arrange", FontSize = 18, FontWeight = FontWeights.Bold, FontFamily = UI.F("DisplayFont"), Foreground = UI.B("TextBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) });
            page.Children.Add(head);

            // ---- the stage: the live preview, with the Sources list beside it
            var stageArea = new Grid { Margin = new Thickness(PageLeft, 0, 14, 0) };
            stageArea.ColumnDefinitions.Add(new ColumnDefinition());

            var srcCol = new ColumnDefinition { Width = new GridLength(262) };
            stageArea.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            stageArea.ColumnDefinitions.Add(srcCol);
            stageArea.RowDefinitions.Add(new RowDefinition());
            stageArea.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid.SetRow(stageArea, 1);
            page.Children.Add(stageArea);

            Func<string> emptyText = () => !ov.Order().Any(x => x != Overlays.LookId) ? "Add one with + in Sources" : "Everything's hidden";
            var live = new LivePreview(core, true, true)
            {
                EmptyText = emptyText(),
                Follow = () => ov.WindowOf(SelectedSource),
                Locked = w => ov.IsLocked(w),
                HideSelf = true,
                Covered = () => Covering,
                MenuRequested = (w, anchor) => { string id = ov.IdOf(w); if (id != null) UI.Menu(anchor, true, SourceMenu(id, true)); }
            };
            live.UserSelected += w => SelectSource(w != null ? ov.IdOf(w) : null);
            live.Moved += () => { if (placeChanged != null) placeChanged(); };
            live.SizeChanged += (s, e) => live.Clip = new RectangleGeometry(new Rect(0, 0, live.ActualWidth, live.ActualHeight), 11, 11);
            stageArea.Children.Add(new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), BorderBrush = UI.Themed("#2A3A55"), Child = live });

            var bar = new Grid { Margin = new Thickness(2, 10, 0, 0) };
            bar.ColumnDefinitions.Add(new ColumnDefinition());
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetRow(bar, 1);
            var hint = UI.T("", "Dim");
            hint.FontSize = 12.5;
            hint.TextTrimming = TextTrimming.CharacterEllipsis;
            hint.TextWrapping = TextWrapping.NoWrap;
            hint.VerticalAlignment = VerticalAlignment.Center;
            hint.Margin = new Thickness(0, 0, 14, 0);
            Action showHint = () => { hint.Text = PreviewHint(live); hint.ToolTip = hint.Text; };
            live.SelectionChanged += showHint;
            live.Moved += showHint;
            showHint();
            bar.Children.Add(hint);
            var popOut = UI.Btn("Pop out", "Btn", () => OpenLivePreview(true), "\uE8A7");
            popOut.ToolTip = "The live preview in its own window: make it as big as you like, or put it on another screen";
            var moveHost = new Border { Margin = new Thickness(8, 0, 0, 0) };
            Action showMove = () =>
            {
                var move = UI.Btn(ov.Editing ? "Done" : "Move on your screen", ov.Editing ? "PrimaryBtn" : "Btn", () => { ov.SetEditing(!ov.Editing); OverlaysChanged(); }, ov.Editing ? "\uE73E" : "\uE7C2");
                move.IsEnabled = ov.Editing || ov.Count > 0;
                move.ToolTip = "Or drag the overlays around on your real screen";
                moveHost.Child = move;
            };
            showMove();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(popOut);
            buttons.Children.Add(moveHost);
            Grid.SetColumn(buttons, 1);
            bar.Children.Add(buttons);
            stageArea.Children.Add(bar);

            // the side: Sources, with the Controls under it
            Action refreshRows, controlsTick;
            var sources = new Border { Child = SourcesPanel(order, out refreshRows) };
            var controls = ControlsPanel(out controlsTick);
            var side = new Grid();
            side.RowDefinitions.Add(new RowDefinition());
            side.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            side.Children.Add(sources);
            side.Children.Add(controls);
            stageArea.Children.Add(side);
            Grid.SetColumn(side, 2);
            Grid.SetRowSpan(side, 2);
            Grid.SetRow(controls, 1);
            controls.Margin = new Thickness(0, 10, 0, 0);
            Action layout = () => srcCol.Width = new GridLength(page.ActualWidth > 0 && page.ActualWidth < 820 ? 236 : 262);
            layout();
            page.SizeChanged += (s, e) => layout();

            // ---- the bar between the stage and the properties: drag it to give the preview more or less room,
            // double-click it for the usual split
            var grip = new Border { Width = 46, Height = 4, CornerRadius = new CornerRadius(2), Background = UI.Themed("#33485F"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            Grid.SetRow(grip, 2);
            page.Children.Add(grip);
            var splitter = new GridSplitter
            {
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, ResizeDirection = GridResizeDirection.Rows,
                ResizeBehavior = GridResizeBehavior.PreviousAndNext, Background = Brushes.Transparent, Focusable = false, ShowsPreview = false,
                Cursor = Cursors.SizeNS, ToolTip = "Drag to make the preview bigger or smaller (double-click for the usual size)"
            };
            Grid.SetRow(splitter, 2);
            page.Children.Add(splitter);
            splitter.MouseEnter += (s, e) => grip.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            splitter.MouseLeave += (s, e) => { if (!splitter.IsDragging) grip.Background = UI.Themed("#33485F"); };
            Action showSplit = () =>
            {
                previewRow.Height = new GridLength(S.PreviewSplit, GridUnitType.Star);
                settingsRow.Height = new GridLength(1 - S.PreviewSplit, GridUnitType.Star);
            };
            showSplit();
            Action<double> setSplit = f =>
            {
                f = Math.Max(0.25, Math.Min(0.85, Math.Round(f, 3)));
                S.PreviewSplit = f;
                showSplit();
                Changed();
            };
            splitter.DragCompleted += (s, e) =>
            {
                if (!splitter.IsMouseOver) grip.Background = UI.Themed("#33485F");
                double a = previewRow.ActualHeight, b = settingsRow.ActualHeight;
                if (a + b > 0) setSplit(a / (a + b));
            };
            splitter.MouseDoubleClick += (s, e) => setSplit(AppSettings.DefaultPreviewSplit);

            // ---- under it: the properties of the picked one
            var under = new Grid { Margin = new Thickness(30, 0, 16, 0) };
            under.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            under.RowDefinitions.Add(new RowDefinition());
            Grid.SetRow(under, 3);
            page.Children.Add(under);
            var strip = new Grid { Margin = new Thickness(0, 0, 14, 0), Height = 36 };
            strip.Children.Add(new Border { Height = 1, Background = UI.B("SoftLineBrush"), VerticalAlignment = VerticalAlignment.Bottom });
            var picked = new TextBlock { FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush"), Margin = new Thickness(0, 5, 130, 0), VerticalAlignment = VerticalAlignment.Top, TextTrimming = TextTrimming.CharacterEllipsis };
            strip.Children.Add(picked);
            var openIt = UI.Btn("Open its page", "GhostBtn", () => OpenKind(OverlayKind.SortOf(SelectedSource) ?? "cards"), "\uE8A7");
            openIt.HorizontalAlignment = HorizontalAlignment.Right;
            openIt.VerticalAlignment = VerticalAlignment.Top;
            openIt.Padding = new Thickness(10, 4, 10, 5);
            openIt.ToolTip = "See it close up, with its settings beside it";
            strip.Children.Add(openIt);
            under.Children.Add(strip);
            var props = new StackPanel { Margin = new Thickness(0, 12, 14, 30), MaxWidth = 920 };
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = props, Focusable = false };
            Grid.SetRow(scroll, 1);
            under.Children.Add(scroll);
            double keep = overlaysScroll;
            scroll.Loaded += (s, e) => scroll.ScrollToVerticalOffset(keep);
            scroll.ScrollChanged += (s, e) => { if (scroll.IsLoaded) overlaysScroll = scroll.VerticalOffset; };
            Action showProps = () =>
            {
                props.Children.Clear();
                placeChanged = null;
                SourceProperties(props, SelectedSource);
                UI.GroupRows(props, advancedOpen, open => advancedOpen = open);
                picked.Text = SelectedSource == null ? "Settings" : SelectedSource == Overlays.LookId ? "Colour set" : ov.NameOf(SelectedSource);
                openIt.Visibility = SelectedSource != null ? Visibility.Visible : Visibility.Collapsed;
            };
            showProps();
            sourceSelected = () =>
            {
                refreshRows();
                showProps();
                scroll.ScrollToVerticalOffset(0);
                live.Refresh();
                showHint();
            };
            overlaysRefresh = () =>
            {
                order = ov.Order();
                if (SelectedSource != null && !order.Contains(SelectedSource)) SelectedSource = null;
                sources.Child = SourcesPanel(order, out refreshRows);
                showProps();
                showMove();
                live.EmptyText = emptyText();
                live.Refresh();
                showHint();
            };
            pageKey = BackToCards;

            Action statusTick;
            var status = StatusBar(out statusTick);
            Grid.SetRow(status, 4);
            page.Children.Add(status);
            pageTick = () => { controlsTick(); statusTick(); };
            pageTick();
            return page;
        }

        /// <summary>One tab of a strip, with a line under it when it's the one that's showing.</summary>
        static Border PageTab(string name, bool on, Action click)
        {
            var text = new TextBlock { Text = name, FontSize = 13.5, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, Foreground = UI.B(on ? "TextBrush" : "DimBrush"), MaxWidth = 380, TextTrimming = TextTrimming.CharacterEllipsis };
            var line = new Border { Height = 2, CornerRadius = new CornerRadius(1), Margin = new Thickness(0, 8, 0, 0), Background = Brushes.Transparent };
            if (on) line.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            var col = new StackPanel();
            col.Children.Add(text);
            col.Children.Add(line);
            var b = new Border { Background = Brushes.Transparent, Margin = new Thickness(0, 0, 24, 0), Child = col, Cursor = on ? null : Cursors.Hand };
            if (on) return b;
            b.MouseEnter += (s, e) => text.Foreground = UI.B("TextBrush");
            b.MouseLeave += (s, e) => text.Foreground = UI.B("DimBrush");
            b.MouseLeftButtonUp += (s, e) => click();
            return b;
        }

        // ------------------------------------------------------------ Controls: run Sovereign from here, like Home
        FrameworkElement ControlsPanel(out Action tick)
        {
            var S = core.S;
            var card = new Border { Background = UI.Themed("#181E29"), BorderBrush = UI.Themed("#2E374A"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 7, 10, 10) };
            var sp = new StackPanel();
            card.Child = sp;
            var replay = new Grid { Margin = new Thickness(4, 0, 0, 0) };
            replay.ColumnDefinitions.Add(new ColumnDefinition());
            replay.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            replay.Children.Add(new TextBlock { Text = "Instant replay", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
            var toggle = UI.Toggle(S.ReplayEnabled, v => { if (v != S.ReplayEnabled) core.SetReplay(v); });
            toggle.ToolTip = "Turn instant replay on or off";
            Grid.SetColumn(toggle, 1);
            replay.Children.Add(toggle);
            sp.Children.Add(replay);

            var row = new UniformGrid { Columns = 3, Margin = new Thickness(-3, 8, -3, 0) };
            TextBlock recText, recIcon, x1, x2;
            row.Children.Add(ControlBtn("\uE81C", "Save clip", S.HotkeySaveReplay, true, core.SaveReplay, out x1, out x2));
            var rec = ControlBtn("\uE7C8", "Record", S.HotkeyRecord, false, core.ToggleRecording, out recText, out recIcon);
            row.Children.Add(rec);
            row.Children.Add(ControlBtn("\uE722", "Screenshot", S.HotkeyScreenshot, false, core.Screenshot, out x1, out x2));
            sp.Children.Add(row);

            tick = () =>
            {
                var e = core.Engine;
                if (toggle.IsChecked != S.ReplayEnabled) toggle.IsChecked = S.ReplayEnabled;
                if (e.Recording)
                {
                    recText.Text = "Stop  " + Fmt.Duration((DateTime.UtcNow - e.RecordStartUtc).TotalSeconds);
                    recIcon.Text = "\uE71A";
                    rec.Background = UI.B("DangerBrush");
                }
                else
                {
                    recText.Text = "Record";
                    recIcon.Text = "\uE7C8";
                    rec.Background = UI.B("CardBrush");
                }
            };
            return card;
        }

        /// <summary>One of the Controls' buttons: an icon over a short name; the hotkey is in its tooltip.</summary>
        Button ControlBtn(string glyph, string label, string hotkey, bool primary, Action click, out TextBlock text, out TextBlock icon)
        {
            Color accent = Themes.Accent;
            var b = new Button { Style = UI.S("Btn"), Margin = new Thickness(3, 0, 3, 0), Padding = new Thickness(4, 9, 4, 8), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            if (primary) { b.Background = UI.Alpha(accent, 0x2A); b.BorderBrush = UI.Alpha(accent, 0x66); }
            else b.Background = UI.B("CardBrush");
            var sp = new StackPanel();
            icon = UI.Glyph(glyph, 16);
            if (primary) icon.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush"); else icon.Foreground = UI.B("TextBrush");
            sp.Children.Add(icon);
            text = new TextBlock { Text = label, FontSize = 11.5, Foreground = UI.B("TextBrush"), Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            sp.Children.Add(text);
            b.Content = sp;
            b.ToolTip = (label == "Record" ? "Start or stop recording" : label) + (hotkey.Length > 0 ? "  (" + Hotkey.Pretty(hotkey) + ")" : "");
            b.Click += (s, e) => click();
            return b;
        }

        // ------------------------------------------------------------ the status bar along the bottom
        FrameworkElement StatusBar(out Action tick)
        {
            var S = core.S;
            var bar = new Border { BorderBrush = UI.Themed("#242C3B"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(30, 7, 30, 8) };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.Child = g;
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var dot = UI.Dot(8);
            dot.Margin = new Thickness(0, 1, 8, 0);
            dot.VerticalAlignment = VerticalAlignment.Center;
            left.Children.Add(dot);
            var state = new TextBlock { FontSize = 12, Foreground = UI.B("TextBrush"), VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(state);
            var recText = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = UI.B("DangerBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            left.Children.Add(recText);
            g.Children.Add(left);
            var numbers = new TextBlock { FontSize = 12, Foreground = UI.B("DimBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 18, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(numbers, 1);
            g.Children.Add(numbers);
            var next = new TextBlock { FontSize = 12, Foreground = UI.B("DimBrush"), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(next, 2);
            g.Children.Add(next);

            tick = () =>
            {
                var e = core.Engine;
                if (e.IsRunning)
                {
                    UI.Pulse(dot, true);
                    dot.Fill = UI.B("SuccessBrush");
                    state.Text = "Replay on  ·  last " + LengthText(S.ReplaySeconds);
                }
                else if (e.Wanted)
                {
                    UI.Pulse(dot, false);
                    dot.Fill = UI.B("WarnBrush");
                    state.Text = "Starting replay…";
                }
                else if (core.WaitingForGame)
                {
                    UI.Pulse(dot, false);
                    dot.Fill = UI.B("AccentBrush");
                    state.Text = "Waiting for a game";
                }
                else
                {
                    UI.Pulse(dot, false);
                    dot.Fill = UI.B("MutedBrush");
                    state.Text = "Replay off";
                }
                state.ToolTip = e.LastError.Length > 0 ? e.LastError : null;
                recText.Text = e.Recording ? "REC  " + Fmt.Duration((DateTime.UtcNow - e.RecordStartUtc).TotalSeconds) : "";
                recText.Visibility = e.Recording ? Visibility.Visible : Visibility.Collapsed;
                numbers.Text = CaptureSpec() + "  ·  " + LiveNumbers();
                numbers.ToolTip = numbers.Text;
                string folder;
                next.Text = "Next clip goes to  " + NextClipFolder(out folder);
                next.ToolTip = folder;
            };
            return bar;
        }

        string PreviewHint(LivePreview live)
        {
            var ov = core.Overlays;
            var w = live.Selected;
            if (w != null)
            {
                if (ov.IsLocked(w)) return w.Label + "  ·  locked";
                return w.Label + "  ·  " + Math.Round(w.Width / OverlayScreen.Bounds.Width * 100) + " % wide";
            }
            if (SelectedSource == Overlays.LookId)
                return "Colour set  ·  " + (ov.IsOn(Overlays.LookId) ? "on" : "hidden");
            if (ov.Count == 0 && live.ItemCount == 0)
                return !ov.Order().Any(x => x != Overlays.LookId) ? "" : "Everything's hidden";
            return null;
        }

        // ------------------------------------------------------------ the Sources list
        Button SmallBtn(string glyph, string tip, Action click)
        {
            var b = UI.Btn(null, "GhostBtn", click, glyph);
            b.Padding = new Thickness(7, 5, 7, 5);
            ((TextBlock)b.Content).FontSize = 13;
            b.ToolTip = tip;
            b.VerticalAlignment = VerticalAlignment.Center;
            return b;
        }

        static string SourceGlyph(string id) { return id == Overlays.InputId ? "\uE765" : id == Overlays.CamId ? "\uE714" : id == Overlays.LookId ? "\uE790" : id == Overlays.StatsId ? "\uE9D9" : id == Overlays.KeysId ? "\uE92E" : id == Overlays.WasdId ? "\uE7FC" : id == Overlays.MouseId ? "\uE962" : id == Overlays.SongId ? "\uEC4F" : id == Overlays.BarsId ? "\uE9E9" : id == Overlays.LyricsId ? "\uE8C1" : Overlays.IsPreset(id) ? PresetGlyph(id) : "\uEB9F"; }
        static string PresetGlyph(string id) { var p = Overlays.PresetOf(id); return p == null ? "\uE765" : Presets.Groups.First(g => g[0] == p.Group)[2]; }

        /// <summary>Your overlays, top first, each with an eye and a lock; + adds one, the arrows change which is on top.</summary>
        FrameworkElement SourcesPanel(List<string> order, out Action refresh)
        {
            var ov = core.Overlays;
            var card = new Border { Background = UI.Themed("#181E29"), BorderBrush = UI.Themed("#2E374A"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12) };
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            card.Child = g;

            var head = new Grid { Margin = new Thickness(14, 8, 6, 4) };
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(new TextBlock { Text = "Sources", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush"), VerticalAlignment = VerticalAlignment.Center });
            Button add = null;
            add = SmallBtn("\uE710", "Add an overlay", () => UI.Menu(add, false, AddMenu(order)));
            Grid.SetColumn(add, 2);
            head.Children.Add(add);
            g.Children.Add(head);

            var list = new StackPanel { Margin = new Thickness(6, 0, 6, 6) };
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list, Focusable = false };
            Grid.SetRow(sv, 1);
            g.Children.Add(sv);
            if (order.Count == 0)
            {
                var none = UI.T("None yet", "Dim", new Thickness(8, 6, 8, 6));
                none.FontSize = 12;
                none.TextWrapping = TextWrapping.Wrap;
                list.Children.Add(none);
            }
            var rows = new Dictionary<string, Border>();
            foreach (string id in order)
            {
                string sid = id;
                bool on = ov.IsOn(id), locked = ov.IsLocked(id);
                var row = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 2, 2, 2), Margin = new Thickness(0, 1, 0, 1), Background = Brushes.Transparent, Cursor = Cursors.Hand };
                var rg = new Grid();
                rg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                rg.ColumnDefinitions.Add(new ColumnDefinition());
                rg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                rg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var icon = UI.Glyph(SourceGlyph(id), 14);
                icon.Foreground = UI.B("DimBrush");
                icon.Margin = new Thickness(0, 0, 10, 0);
                rg.Children.Add(icon);
                var name = new TextBlock { Text = ov.NameOf(id), FontSize = 13, Foreground = UI.B("TextBrush"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                if (!on) { name.Opacity = 0.45; icon.Opacity = 0.45; }
                Grid.SetColumn(name, 1);
                rg.Children.Add(name);
                var eye = SmallBtn(on ? "\uE7B3" : "\uED1A", on ? "Hide it" : "Show it", () => { ov.SetOn(sid, !on); OverlaysChanged(); });
                if (!on) eye.Opacity = 0.6;
                Grid.SetColumn(eye, 2);
                rg.Children.Add(eye);
                var lockBtn = SmallBtn(locked ? "\uE72E" : "\uE785", locked ? "Unlock it so it can be moved" : "Lock it in place", () => { ov.SetLocked(sid, !locked); OverlaysChanged(); });
                if (locked) lockBtn.SetResourceReference(Control.ForegroundProperty, "AccentBrush"); else lockBtn.Opacity = 0.45;
                if (id == Overlays.LookId) lockBtn.Visibility = Visibility.Hidden;   // nothing to move: it colours the whole picture
                Grid.SetColumn(lockBtn, 3);
                rg.Children.Add(lockBtn);
                row.Child = rg;
                row.ToolTip = (id == Overlays.LookId ? "Colour set: " : "") + ov.NameOf(id) + (on ? "" : "  (hidden)") + (locked ? "  (locked)" : "");
                row.MouseLeftButtonUp += (s, e) => SelectSource(sid);
                row.MouseRightButtonUp += (s, e) => { SelectSource(sid); UI.Menu(row, true, SourceMenu(sid, true)); e.Handled = true; };
                row.MouseEnter += (s, e) => { if (sid != SelectedSource) row.Background = UI.Themed("#12FFFFFF"); };
                row.MouseLeave += (s, e) => { if (sid != SelectedSource) row.Background = Brushes.Transparent; };
                rows[id] = row;
                list.Children.Add(row);
            }

            var tools = new StackPanel { Orientation = Orientation.Horizontal, Visibility = order.Count > 0 ? Visibility.Visible : Visibility.Collapsed };
            var up = SmallBtn("\uE70E", "Move it up: on top of the one above", () => { if (ov.Move(SelectedSource, 1)) OverlaysChanged(); });
            var down = SmallBtn("\uE70D", "Move it down: under the one below", () => { if (ov.Move(SelectedSource, -1)) OverlaysChanged(); });
            var del = SmallBtn("\uE74D", "Remove it", () => AskRemoveSource(SelectedSource));
            tools.Children.Add(up);
            tools.Children.Add(down);
            tools.Children.Add(del);
            Grid.SetColumn(tools, 1);
            head.Children.Add(tools);

            refresh = () =>
            {
                foreach (var kv in rows)
                {
                    if (kv.Key == SelectedSource) kv.Value.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
                    else kv.Value.Background = Brushes.Transparent;
                }
                int i = SelectedSource != null ? order.IndexOf(SelectedSource) : -1;
                bool look = SelectedSource == Overlays.LookId;   // always last: it colours everything above it
                int movable = order.Count(x => x != Overlays.LookId);
                up.IsEnabled = i > 0 && !look;
                down.IsEnabled = i >= 0 && i < movable - 1 && !look;
                del.IsEnabled = i >= 0;
            };
            refresh();
            return card;
        }

        List<UI.MenuItem> AddMenu(List<string> order)
        {
            var ov = core.Overlays;
            var items = new List<UI.MenuItem> { new UI.MenuItem("\uE8A9", "Keys, clicks and mice…", () => OpenKind("cards")), null };
            if (!order.Contains(Overlays.InputId))
                items.Add(new UI.MenuItem("\uE765", "Keys and mouse", () => { ov.Add(Overlays.InputId); SelectedSource = Overlays.InputId; Reload(); }));
            foreach (var piece in new[] { new[] { Overlays.KeysId, "\uE92E", "Keyboard on its own" }, new[] { Overlays.WasdId, "\uE7FC", "WASD on its own" }, new[] { Overlays.MouseId, "\uE962", "Mouse on its own" } })
            {
                string pid = piece[0];
                if (!order.Contains(pid)) items.Add(new UI.MenuItem(piece[1], piece[2], () => { ov.Add(pid); SelectedSource = pid; Reload(); }));
            }
            items.Add(new UI.MenuItem("\uEB9F", "Picture or GIF…", AddCover));
            if (!order.Contains(Overlays.CamId))
                items.Add(new UI.MenuItem("\uE714", "Hand cam", () => { ov.Add(Overlays.CamId); SelectedSource = Overlays.CamId; Reload(); }));
            foreach (string one in Overlays.MusicIds)
            {
                string mid = one;
                if (!order.Contains(mid)) items.Add(new UI.MenuItem(SourceGlyph(mid), mid == Overlays.SongId ? "Player (what's playing)" : Overlays.WindowName(mid), () => { ov.Add(mid); SelectedSource = mid; Reload(); }));
            }
            if (!order.Contains(Overlays.StatsId))
                items.Add(new UI.MenuItem("\uE9D9", "Performance (FPS, CPU, GPU)", () => { ov.Add(Overlays.StatsId); SelectedSource = Overlays.StatsId; Reload(); }));
            if (!order.Contains(Overlays.LookId))
                items.Add(new UI.MenuItem("\uE790", "Colour set", AddLook));
            return items;
        }

        /// <summary>What a right-click on an overlay (on a preview or in Sources) offers.</summary>
        List<UI.MenuItem> SourceMenu(string id, bool withRemove)
        {
            var ov = core.Overlays;
            bool on = ov.IsOn(id), locked = ov.IsLocked(id);
            if (id == Overlays.LookId)
            {
                var few = new List<UI.MenuItem> { new UI.MenuItem(on ? "\uED1A" : "\uE7B3", on ? "Hide" : "Show", () => { ov.SetOn(id, !on); OverlaysChanged(); }) };
                if (withRemove) { few.Add(null); few.Add(new UI.MenuItem("\uE74D", "Remove", () => AskRemoveSource(id), true)); }
                return few;
            }
            var items = new List<UI.MenuItem>
            {
                new UI.MenuItem(on ? "\uED1A" : "\uE7B3", on ? "Hide" : "Show", () => { ov.SetOn(id, !on); OverlaysChanged(); }),
                new UI.MenuItem(locked ? "\uE785" : "\uE72E", locked ? "Unlock" : "Lock in place", () => { ov.SetLocked(id, !locked); OverlaysChanged(); }),
                null,
                new UI.MenuItem("\uE70E", "Bring to front", () => { ov.ToEdge(id, true); OverlaysChanged(); }),
                new UI.MenuItem("\uE70D", "Send to back", () => { ov.ToEdge(id, false); OverlaysChanged(); }),
                null
            };
            if (!locked && ov.WindowOf(id) != null) items.Add(new UI.MenuItem("\uE7C2", "Centre it", () => ov.Centre(id)));
            if (!locked) items.Add(new UI.MenuItem("\uE72C", "Reset place and size", () => ov.ResetPlace(id)));
            if (withRemove) { items.Add(null); items.Add(new UI.MenuItem("\uE74D", "Remove", () => AskRemoveSource(id), true)); }
            while (items.Count > 0 && items[items.Count - 1] == null) items.RemoveAt(items.Count - 1);
            return items;
        }

        void AskRemoveSource(string id)
        {
            if (id == null) return;
            var ov = core.Overlays;
            Confirm("Remove " + ov.NameOf(id) + "?", Overlays.IsCover(id)
                ? "It comes off your screen and out of Sovereign. Your own file stays where it is."
                : Overlays.IsPreset(id) ? "It comes off your screen. You can pick it again any time."
                : id == Overlays.LookId ? "What you save from now on keeps its own colours. The colour set stays in Sovereign for the clip player."
                : "It comes off your screen. Sovereign keeps its settings in case you add it again.", "Remove", true, () =>
            {
                ov.Remove(id);
                if (SelectedSource == id) SelectedSource = null;
                OverlaysChanged();
            });
        }

        // ------------------------------------------------------------ properties of the picked overlay
        void SourceProperties(StackPanel body, string id)
        {
            var S = core.S;
            var ov = core.Overlays;
            Action apply = () => { Changed(); ov.Apply(); };
            if (id == null)
            {
                var t = UI.T(ov.Order().Count == 0
                    ? "" : "Pick an overlay to change it", "Dim", new Thickness(2, 2, 0, 0));
                t.TextWrapping = TextWrapping.Wrap;
                body.Children.Add(t);
                return;
            }
            bool on = ov.IsOn(id), locked = ov.IsLocked(id);

            if (id == Overlays.LookId) { LookProperties(body, apply); return; }

            // type first: what it shows
            if (id == Overlays.InputId)
            {
                if (ov.InputProblem.Length > 0)
                {
                    var r = UI.Row("Keys and clicks can't be shown", ov.InputProblem, null);
                    UI.RowDesc(r).Foreground = UI.B("DangerBrush");
                    body.Children.Add(r);
                }
                body.Children.Add(UI.Row("What to show", "?Sovereign never saves or sends what you type.",
                    UI.Segmented(new[] { new[] { "both", "Keys and mouse" }, new[] { "keys", "Keys" }, new[] { "mouse", "Mouse" } }, S.InputShow, v => { S.InputShow = v; apply(); })));
                MousePictureRow(body, apply);
            }
            else if (Overlays.IsPiece(id))
            {
                if (ov.InputProblem.Length > 0)
                {
                    var r = UI.Row("Keys and clicks can't be shown", ov.InputProblem, null);
                    UI.RowDesc(r).Foreground = UI.B("DangerBrush");
                    body.Children.Add(r);
                }
                if (id == Overlays.MouseId) MousePictureRow(body, apply);
            }
            else if (id == Overlays.CamId)
            {
                if (ov.CamProblem.Length > 0)
                {
                    var r = UI.Row("The hand cam stopped", ov.CamProblem, null);
                    UI.RowDesc(r).Foreground = UI.B("DangerBrush");
                    body.Children.Add(r);
                }
                Action camChanged = () => { ov.CamProblem = ""; Changed(); if (S.HandCam) ov.Apply(); };
                var camHost = new ContentControl { Content = UI.T(S.CamDevice.Length > 0 ? S.CamDevice : "Looking for cameras…", "Dim") };
                body.Children.Add(UI.Row("Camera", null, camHost));
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    var cams = Cameras.List();
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (PresentationSource.FromVisual(camHost) == null) return;   // the page moved on
                        if (cams.Count == 0) { camHost.Content = UI.T("None found: plug one in", "Dim"); return; }
                        if (!cams.Contains(S.CamDevice)) { S.CamDevice = cams[0]; camChanged(); }
                        camHost.Content = UI.Combo(cams.Select(n => new[] { n, n }).ToList(), S.CamDevice, v => { S.CamDevice = v; camChanged(); }, OverlayView == "screen" ? 300 : 236);
                    }));
                });
                body.Children.Add(UI.Row("Shape", null, UI.Segmented(new[] { new[] { "rounded", "Rounded" }, new[] { "circle", "Circle" } }, S.CamShape, v => { S.CamShape = v; camChanged(); })));
                var mirror = UI.Toggle(S.CamMirror, v => { S.CamMirror = v; camChanged(); });
                body.Children.Add(UI.Row("Mirror", null, mirror));
            }
            else if (Overlays.IsPreset(id)) PresetProperties(body, id);
            else if (id == Overlays.StatsId) StatsProperties(body, apply);
            else if (Overlays.IsMusic(id)) MusicProperties(body, id, apply);
            else if (Overlays.IsCover(id))
            {
                string file = Overlays.CoverFile(id), path = CoverFiles.PathOf(file);
                var c = CoverFiles.Parse(S.Covers).FirstOrDefault(x => x.File == file);
                bool exists = File.Exists(path);
                string ext = Path.GetExtension(file).ToLowerInvariant();
                bool animated = ext == ".gif" || ext == ".webp";
                if (!exists || OverlayView == "screen")   // on its own page it's big already
                {
                    var thumb = new Border { Width = 112, Height = 63, CornerRadius = new CornerRadius(8), Background = UI.Hex("#0C0C0E"), ClipToBounds = true };
                    var src = exists ? UI.LoadImage(path, 224) : null;
                    if (src != null) thumb.Child = new Image { Source = src, Stretch = Stretch.Uniform };
                    body.Children.Add(UI.Row(ov.NameOf(id), !exists ? "The file is missing: remove it and add it again."
                        : ext.TrimStart('.').ToUpperInvariant() + (animated ? "  ·  plays on a loop" : "  ·  picture"), thumb));
                }
                if (c != null)
                    body.Children.Add(UI.Row("Opacity", null,
                        UI.SliderBox(10, 100, c.Opacity, 5, v => Math.Round(v) + " %", v => { ov.SetCover(file, x => x.Opacity = (int)Math.Round(v)); ov.Apply(); }, 160)));
            }

            if (!Overlays.IsPreset(id) && !Overlays.IsCover(id) && OverlayView == "screen")
                body.Children.Add(UI.Row("Colour, for all your overlays", null, Swatches(S.Accent, null, ColourAll, null)));

            // then how big it is and where
            bool studio = OverlayView == "screen";
            double aspect = ov.AspectOf(id);
            bool can = !locked && aspect > 0, follow = false;
            double wide = ov.PlaceOf(id).W * 100;
            var size = (StackPanel)UI.SliderBox(2, Math.Max(60, Math.Ceiling(wide)), wide, 0.5, v => v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " %", v => { if (!follow) { ov.SetSize(id, v / 100); if (placeChanged != null) placeChanged(); } }, 160);
            var sizer = (Slider)size.Children[0];
            size.IsEnabled = can;
            size.Opacity = can ? 1 : 0.45;
            if (studio) body.Children.Add(UI.Row("Size", null, size));
            else body.Children.Add(UI.SliderCard("Size", null, size, "size"));
            Action moved = null;
            var pad = new PlacePad(ov, id, can);
            var reset = UI.Btn("Reset", "GhostBtn", () => { ov.ResetPlace(id); moved(); }, "\uE72C");
            reset.IsEnabled = !locked;
            reset.ToolTip = "Back where Sovereign first put it, at its first size";
            reset.VerticalAlignment = VerticalAlignment.Center;
            body.Children.Add(UI.Row("Place", !on ? "Hidden" : locked ? "Locked" : studio ? "?Click a spot, drag it on the preview, or nudge it with the arrow keys." : "?Click a spot, or drag it under On your screen.", UI.HStack(pad, reset)));
            moved = () =>
            {
                follow = true;
                sizer.Value = ov.PlaceOf(id).W * 100;
                follow = false;
                pad.Paint();
            };
            placeChanged = moved;
        }

        /// <summary>The colour set's properties: which one, how strong, and what it goes on.</summary>
        void LookProperties(StackPanel body, Action apply)
        {
            var S = core.S;
            var sets = ColorSets.List();
            bool have = sets.Any(x => x.Name == S.LookSet);
            if (!have)
            {
                var r = UI.Row("The colour set is gone", S.LookSet + " isn't in Sovereign any more, so nothing gets it. Pick another one or upload a .cube file.", null);
                UI.RowDesc(r).Foreground = UI.B("DangerBrush");
                body.Children.Add(r);
            }
            if (OverlayView == "screen")   // its own page has them as pictures
            {
                var upload = UI.Btn("Upload", "Btn", () => UploadLook(false), "\uE898");
                upload.ToolTip = "Add a .cube file: colour looks (3D LUTs) from DaVinci Resolve, Premiere, Photoshop and most LUT packs. Sovereign keeps its own copy.";
                UIElement pick = upload;
                if (sets.Count > 0)
                    pick = UI.HStack(UI.Combo(sets.Select(x => new[] { x.Name, x.Name }).ToList(), have ? S.LookSet : "", v => { S.LookSet = v; apply(); OverlaysChanged(); }, 220), upload);
                body.Children.Add(UI.Row("Colour set", null, pick));
            }
            body.Children.Add(UI.Row("Strength", "?It goes on the whole picture of clips, recordings and screenshots you save while it shows. Clips save as normal first and are coloured in the background, which takes about as long as the clip is.",
                UI.SliderBox(0, 100, S.LookStrength, 5, v => v < 1 ? "Off" : Math.Round(v) + " %", v => { S.LookStrength = (int)Math.Round(v); apply(); }, 160)));
            string last = core.Looks != null ? core.Looks.Last : "";
            if (last.Length > 0) body.Children.Add(UI.Row("Last one", last, null));
        }

        /// <summary>Adds the colour set to Sources: the one you last used in the clip player, or your first one, or with
        /// none yet, a .cube file you pick.</summary>
        void AddLook()
        {
            var sets = ColorSets.List();
            var pick = sets.FirstOrDefault(x => x.Name == core.S.ColorSet) ?? sets.FirstOrDefault();
            if (pick == null) { UploadLook(true); return; }
            UseLook(pick);
        }

        void UseLook(ColorSet set)
        {
            core.S.LookSet = set.Name;
            core.Overlays.Add(Overlays.LookId);   // on the list and showing: saves the settings and colours the previews
            SelectedSource = Overlays.LookId;
            OverlaysChanged();
        }

        void UploadLook(bool add)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Add colour sets", Filter = "Colour sets (.cube)|*.cube", Multiselect = true };
            if (dlg.ShowDialog(this) != true) return;
            var files = dlg.FileNames;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                ColorSet set = null;   // the first one that can be used is the one you see
                var errors = new List<string>();
                foreach (string file in files) { string err; var one = ColorSets.Add(file, out err); if (one == null) errors.Add(System.IO.Path.GetFileName(file) + ": " + err); set = set ?? one; }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (errors.Count > 0) Toast.Show(core, errors.Count == 1 ? "Couldn't add a colour set" : "Couldn't add " + errors.Count + " colour sets", errors[0], null, null, true);
                    if (set == null) return;
                    if (add || !core.Overlays.Order().Contains(Overlays.LookId)) { UseLook(set); return; }
                    core.S.LookSet = set.Name;
                    Changed();
                    core.Overlays.Apply();
                    OverlaysChanged();
                }));
            });
        }

        // ------------------------------------------------------------ the pop-out
        Window previewWindow;
        static Rect previewPlace = Rect.Empty;   // where you last had the pop-out, while Sovereign runs

        /// <summary>The live preview in its own window: resize it, maximise it, put it on another screen. Your overlays
        /// are on it to pick, move and resize, the same as on the Overlays page.</summary>
        internal Window OpenLivePreview(bool activate)
        {
            if (previewWindow != null)
            {
                if (previewWindow.WindowState == WindowState.Minimized) previewWindow.WindowState = WindowState.Normal;
                if (activate) previewWindow.Activate();
                return previewWindow;
            }
            var ov = core.Overlays;
            var w = new Window
            {
                Title = "Sovereign live preview", Owner = this, ShowInTaskbar = false, ShowActivated = activate, Background = UI.Hex("#0C0C0E"),
                MinWidth = 480, MinHeight = 340, Icon = Icon, ResizeMode = ResizeMode.CanResize
            };
            if (!previewPlace.IsEmpty)
            {
                w.WindowStartupLocation = WindowStartupLocation.Manual;
                w.Left = previewPlace.X; w.Top = previewPlace.Y; w.Width = previewPlace.Width; w.Height = previewPlace.Height;
            }
            else
            {
                w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                w.Width = Math.Round(Math.Min(1400, Math.Max(640, ActualWidth * 0.9)));
                w.Height = Math.Round((w.Width - 40) * 9 / 16) + 110;
            }
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var live = new LivePreview(core, true, true)
            {
                Margin = new Thickness(12, 12, 12, 0),
                EmptyText = "No overlays are showing. Add or show some in Overlays and they appear here, ready to move.",
                Follow = () => ov.WindowOf(SelectedSource),
                Locked = x => ov.IsLocked(x),
                HideSelf = true,
                MenuRequested = (x, anchor) => { string id = ov.IdOf(x); if (id != null) UI.Menu(anchor, true, SourceMenu(id, false)); }
            };
            live.UserSelected += x => SelectSource(x != null ? ov.IdOf(x) : null);
            live.Moved += () => { if (placeChanged != null) placeChanged(); };
            live.SizeChanged += (s, e) => live.Clip = new RectangleGeometry(new Rect(0, 0, live.ActualWidth, live.ActualHeight), 8, 8);
            root.Children.Add(live);
            var foot = new Grid { Margin = new Thickness(16, 10, 12, 12) };
            foot.ColumnDefinitions.Add(new ColumnDefinition());
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetRow(foot, 1);
            var info = UI.T("", "Dim");
            info.FontSize = 12.5;
            info.VerticalAlignment = VerticalAlignment.Center;
            info.TextTrimming = TextTrimming.CharacterEllipsis;
            info.TextWrapping = TextWrapping.NoWrap;
            info.Margin = new Thickness(0, 0, 14, 0);
            Action showInfo = () => { info.Text = PreviewHint(live); info.ToolTip = info.Text; };
            live.SelectionChanged += showInfo;
            live.Moved += showInfo;
            showInfo();
            foot.Children.Add(info);
            var settings = UI.Btn("Overlay settings", "Btn", () => { if (SelectedSource != null) OpenOverlay(SelectedSource); else OpenKind("screen"); Activate(); }, "\uE713");
            var done = UI.Btn("Done", "PrimaryBtn", w.Close);
            var buttons = UI.HStack(settings, done);
            Grid.SetColumn(buttons, 1);
            foot.Children.Add(buttons);
            root.Children.Add(foot);
            w.Content = root;
            w.SourceInitialized += (s, e) => Native.DarkTitleBar(new WindowInteropHelper(w).Handle);
            w.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { e.Handled = true; w.Close(); } };
            w.Closing += (s, e) => { if (w.WindowState == WindowState.Normal) previewPlace = new Rect(w.Left, w.Top, w.Width, w.Height); };
            w.Closed += (s, e) => { if (previewWindow == w) previewWindow = null; };
            live.Loaded += (s, e) => { if (activate) live.Focus(); };
            previewWindow = w;
            w.Show();
            return w;
        }

        // ------------------------------------------------------------ files
        void AddCover()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Add a picture or GIF", Filter = "Pictures and GIFs|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp" };
            if (dlg.ShowDialog(this) != true) return;
            string source = dlg.FileName;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err;
                string file = CoverFiles.Add(source, out err);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (file == null) { Toast.Show(core, "Couldn't add the picture", err, null, null, true); return; }
                    var list = CoverFiles.Parse(core.S.Covers);
                    if (!list.Any(c => c.File == file))
                    {
                        int n = list.Count % 5;
                        list.Add(new Cover { File = file, Place = new OverlayPlace(0.40 + 0.03 * n, 0.06 + 0.05 * n, 0.2), On = true });
                        core.S.Covers = CoverFiles.Format(list);
                    }
                    string id = Overlays.CoverPrefix + file;
                    core.Overlays.Add(id);   // on top of the list, and shown
                    SelectedSource = id;
                    OverlaysChanged();
                }));
            });
        }

        static string MouseFolder { get { return Path.Combine(Paths.Roaming, "overlays"); } }

        /// <summary>Sovereign's mouse, or a picture of yours (Keys and mouse and the Mouse piece share it).</summary>
        void MousePictureRow(StackPanel body, Action apply)
        {
            var S = core.S;
            bool own = S.MousePicture.Length > 0 && File.Exists(S.MousePicture);
            var pick = UI.Btn(own ? "Change picture" : "Use a picture of your mouse", "Btn", PickMousePicture, "\uEB9F");
            UIElement pickers = pick;
            if (own) pickers = UI.HStack(pick, UI.Btn("Use Sovereign's", "Btn", () => { RemoveMousePicture(); S.MousePicture = ""; apply(); Reload(); }));
            body.Children.Add(UI.Row("Mouse picture", own
                ? null : "?A PNG of it seen from above, on a see-through background", pickers));
        }

        void PickMousePicture()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Pick a picture of your mouse", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp" };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                Directory.CreateDirectory(MouseFolder);
                // a new name each time, so the overlay notices the change
                string dst = Path.Combine(MouseFolder, "mouse-" + DateTime.Now.ToString("yyyyMMddHHmmss") + Path.GetExtension(dlg.FileName).ToLowerInvariant());
                File.Copy(dlg.FileName, dst, true);
                if (Overlays.LoadPicture(dst) == null) { try { File.Delete(dst); } catch { } Toast.Show(core, "Couldn't use that picture", "Windows can't read it as a picture.", null, null, true); return; }
                RemoveMousePicture();
                core.S.MousePicture = dst;
                Log.Write("Mouse picture set: " + Path.GetFileName(dlg.FileName));
                Changed();
                core.Overlays.Apply();
                Reload();
            }
            catch (Exception ex) { Toast.Show(core, "Couldn't use that picture", ex.Message, null, null, true); }
        }

        void RemoveMousePicture()
        {
            string old = core.S.MousePicture;
            // only Sovereign's own copy is ever deleted
            if (!string.IsNullOrEmpty(old) && string.Equals(Path.GetDirectoryName(old), MouseFolder, StringComparison.OrdinalIgnoreCase))
                try { File.Delete(old); } catch { }
        }
    }
}
