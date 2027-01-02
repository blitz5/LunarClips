using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Shell;

namespace Sovereign
{
    partial class MainWindow
    {
        // the window: the menu down the left, the pills along the top (TopBar.cs), the replay and light or dark along the bottom
        const double BarHeight = 58, FootHeight = 66, SideWidth = 185, PageLeft = 13;

        Grid foot;
        /// <summary>The mic set editor goes down to the bottom; light or dark is picked on the other pages.</summary>
        void RoomFor(bool editor) { Grid.SetRowSpan(host, editor ? 2 : 1); foot.Visibility = editor ? Visibility.Collapsed : Visibility.Visible; }

        FrameworkElement BuildShell()
        {
            clipPanel = null;
            var root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SideWidth) });
            root.ColumnDefinitions.Add(new ColumnDefinition());
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(BarHeight) });
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(FootHeight) });

            foreach (var g in Glows()) { Grid.SetRowSpan(g, 3); Grid.SetColumnSpan(g, 2); root.Children.Add(g); }

            // ---- the menu
            var sideBack = new Border { Background = UI.B("SidebarBrush") };
            Grid.SetRowSpan(sideBack, 3);
            root.Children.Add(sideBack);
            var side = new DockPanel();
            Grid.SetRow(side, 1);
            Grid.SetRowSpan(side, 2);
            var nav = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            if (tweaks) foreach (var p in TweakPages) AddNav(nav, p[0], p[1], p[2]);
            else
            {
                AddNav(nav, "clips", "\uE714", "Clipping");
                AddNav(nav, "overlays", "\uE765", "Overlays");
                AddNav(nav, "utilities", "\uE90F", "Utilities");
                AddNav(nav, "music", "\uEC4F", "Music");
                AddNav(nav, "configs", "\uE8B7", "Configs");
                // not in the list: reached from the top left, the gear at the bottom right, and Settings
                AddNav(nav, "home", "\uE80F", "Home");
                AddNav(nav, "settings", "\uE713", "Settings");
                AddNav(nav, "crosshair", "\uE81D", "Crosshair");
                foreach (string k in new[] { "home", "settings", "crosshair" }) navs[k].Visibility = Visibility.Collapsed;
            }
            side.Children.Add(SwitchRow());
            side.Children.Add(new ScrollViewer { Content = nav, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });   // scrolls only when the window is very low
            root.Children.Add(side);

            // ---- along the top
            var top = new Grid();
            Grid.SetColumnSpan(top, 2);
            top.Children.Add(TopBar());
            var ends = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var caption = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            caption.Children.Add(WinButton("\uE921", "WinBtn", () => WindowState = WindowState.Minimized));
            maxBtn = WinButton(WindowState == WindowState.Maximized ? "\uE923" : "\uE922", "WinBtn", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
            caption.Children.Add(maxBtn);
            caption.Children.Add(WinButton("\uE8BB", "CloseBtn", Close));
            ends.Children.Add(caption);
            top.Children.Add(ends);
            root.Children.Add(top);

            Grid.SetRow(host, 1);
            Grid.SetColumn(host, 1);
            root.Children.Add(host);

            // ---- along the bottom
            foot = new Grid();
            Grid.SetRow(foot, 2);
            Grid.SetColumn(foot, 1);
            if (!tweaks) foot.Children.Add(StatusBar());
            foot.Children.Add(LookBar());
            root.Children.Add(foot);

            Grid.SetRowSpan(playHost, 3);
            Grid.SetColumnSpan(playHost, 2);
            FillWindow(false);
            root.Children.Add(playHost);      // over Clipping's pane: a clip that's playing
            Grid.SetRowSpan(overlay, 3);
            Grid.SetColumnSpan(overlay, 2);
            root.Children.Add(overlay);
            return root;
        }

        internal RadioButton SwitchBtn { get; private set; }
        internal bool AtWork { get { return tweaks && core.MacroRecording; } }      // closing it would stop that

        /// <summary>At the bottom of the menu: over to the other app.</summary>
        FrameworkElement SwitchRow()
        {
            var b = SwitchBtn = new RadioButton { Style = UI.S("Nav"), Content = tweaks ? "Clipping" : "Enhancements", Tag = tweaks ? "\uE714" : "\uE962", GroupName = "switch" };
            b.Click += (s, e) => { b.IsChecked = false; core.SwitchApp(this); };
            var row = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            row.Children.Add(new Border { Height = 1, Background = UI.B("SoftLineBrush"), Margin = new Thickness(18, 0, 18, 8) });
            row.Children.Add(b);
            DockPanel.SetDock(row, Dock.Bottom);
            return row;
        }

        /// <summary>Opens where that window is: over its middle, on the same screen, and as big as the screen if that one was.</summary>
        internal void TakePlaceOf(MainWindow at)
        {
            var r = at.WindowState == WindowState.Normal ? new Rect(at.Left, at.Top, at.ActualWidth, at.ActualHeight) : at.RestoreBounds;
            if (r.IsEmpty) return;
            double x = r.X + (r.Width - Width) / 2, y = r.Y + (r.Height - Height) / 2;
            var source = PresentationSource.FromVisual(at);
            if (source != null)
            {
                var px = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(at).Handle).WorkingArea;
                var back = source.CompositionTarget.TransformFromDevice;
                var room = new Rect(back.Transform(new Point(px.Left, px.Top)), back.Transform(new Point(px.Right, px.Bottom)));
                if (room.IntersectsWith(r)) { x = Math.Max(room.Left, Math.Min(x, room.Right - Width)); y = Math.Max(room.Top, Math.Min(y, room.Bottom - Height)); }
            }
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = x; Top = y;
            if (at.WindowState == WindowState.Maximized) WindowState = WindowState.Maximized;
        }

        /// <summary>The light the glass panes sit in front of: still pictures, so they cost nothing while the window is open.</summary>
        internal static IEnumerable<Border> Glows()
        {
            byte k = (byte)(Themes.Light ? 0xE6 : 0x1C);
            foreach (var g in new[] { new[] { 0.16, 0.0, 0.62, 0.55, 1.0 }, new[] { 0.95, 1.0, 0.60, 0.62, 0.8 }, new[] { 0.62, 0.42, 0.42, 0.40, 0.42 } })
            {
                var b = new RadialGradientBrush { Center = new Point(g[0], g[1]), GradientOrigin = new Point(g[0], g[1]), RadiusX = g[2], RadiusY = g[3] };
                b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(k * g[4]), 255, 255, 255), 0));
                b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(k * g[4] * 0.45), 255, 255, 255), 0.45));
                b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
                b.Freeze();
                yield return new Border { Background = b, IsHitTestVisible = false };
            }
        }

        Button WinButton(string glyph, string style, Action a)
        {
            var b = new Button { Style = UI.S(style), Content = UI.Glyph(glyph, 9.5), Width = 40, Height = 32 };
            WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            b.Click += (s, e) => a();
            return b;
        }


        /// <summary>Light, dark, and the gear for Settings.</summary>
        FrameworkElement LookBar()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            Func<string, string, bool, string, FrameworkElement> look = (glyph, tip, on, mode) =>
            {
                var g = UI.Glyph(glyph, 16);
                g.Foreground = UI.B(on ? "TextBrush" : "MutedBrush");
                var b = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(8), Background = on ? UI.B("NavTileBrush") : Brushes.Transparent, Child = g, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = tip };
                b.MouseEnter += (s, e) => g.Foreground = UI.B("TextBrush");
                b.MouseLeave += (s, e) => g.Foreground = UI.B(on ? "TextBrush" : "MutedBrush");
                b.MouseLeftButtonUp += (s, e) => { if (!on) SetTheme(mode); };
                var stack = new Grid { Margin = new Thickness(0, 0, 4, 0) };
                stack.Children.Add(b);
                if (on) stack.Children.Add(new Ellipse { Width = 5, Height = 5, Fill = UI.B("NavTileOnBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, -8) });
                return stack;
            };
            row.Children.Add(look("\uE706", "Light", Themes.Light, "light"));
            row.Children.Add(look("\uE708", "Dark", !Themes.Light, "dark"));
            if (tweaks) return row;     // it has no settings besides its pages
            // Settings lives behind the gear; it turns your colour while a settings page is open
            gearBtn = WinButton("\uE713", "WinBtn", () => Navigate("settings"));
            gearBtn.Width = gearBtn.Height = 42;
            gearBtn.Margin = new Thickness(14, 0, 0, 0);
            gearBtn.ToolTip = "Settings";
            var gear = (TextBlock)gearBtn.Content;
            gear.FontSize = 16;
            var turn = new RotateTransform();
            gear.RenderTransform = turn;
            gear.RenderTransformOrigin = new Point(0.5, 0.5);
            Action<double> spin = to => turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            gearBtn.MouseEnter += (s, e) => spin(60);
            gearBtn.MouseLeave += (s, e) => spin(0);
            row.Children.Add(gearBtn);
            return row;
        }

        // what the replay is doing, its switch, and Save clip
        Ellipse barDot;
        TextBlock barStatus, barSub, barKey;
        Border barKeyCap;
        CheckBox barToggle;
        Button barSave, barStop;
        FrameworkElement barText;

        FrameworkElement StatusBar()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(PageLeft + 6, 0, 0, 0) };
            var text = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
            barText = text;
            barDot = UI.Dot(8);
            barDot.Margin = new Thickness(0, 1, 9, 0);
            barStatus = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush"), VerticalAlignment = VerticalAlignment.Center };
            barSub = new TextBlock { FontSize = 12.5, Foreground = UI.B("DimBrush"), Margin = new Thickness(8, 0, 0, 0), MaxWidth = 180, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(barDot);
            text.Children.Add(barStatus);
            text.Children.Add(barSub);
            row.Children.Add(text);

            barToggle = UI.Toggle(core.S.ReplayEnabled, v => { if (v != core.S.ReplayEnabled) { core.SetReplay(v); Tick(); } });
            barToggle.LayoutTransform = new ScaleTransform(0.82, 0.82);
            barToggle.Margin = new Thickness(14, 0, 0, 0);
            barToggle.ToolTip = "Turn instant replay on or off";
            row.Children.Add(barToggle);

            var save = new StackPanel { Orientation = Orientation.Horizontal };
            var g = UI.Glyph("\uE81C", 13.5);
            g.Margin = new Thickness(0, 0, 8, 0);
            save.Children.Add(g);
            save.Children.Add(new TextBlock { Text = "Save clip", VerticalAlignment = VerticalAlignment.Center });
            barKey = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            barKeyCap = new Border { Background = UI.B("ChipBrush"), CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(10, 0, 0, 0), Child = barKey, VerticalAlignment = VerticalAlignment.Center };
            save.Children.Add(barKeyCap);
            barSave = new Button { Style = UI.S("Btn"), Content = save, Padding = new Thickness(13, 7, 9, 7), Margin = new Thickness(16, 0, 0, 0) };
            barSave.Click += (s, e) => core.SaveReplay();
            ToolTipService.SetShowOnDisabled(barSave, true);
            row.Children.Add(barSave);

            barStop = UI.Btn("Stop", "DangerBtn", () => { if (core.Engine.Recording) core.ToggleRecording(); }, "\uE71A");
            barStop.Padding = new Thickness(12, 6, 12, 6);
            barStop.Margin = new Thickness(8, 0, 0, 0);
            barStop.Visibility = Visibility.Collapsed;
            barStop.ToolTip = "Stop the recording";
            row.Children.Add(barStop);

            return row;
        }

        /// <summary>Every second, and when the switch is used.</summary>
        void BarTick()
        {
            var e = core.Engine;
            var S = core.S;
            string hk = S.HotkeySaveReplay.Length > 0 ? Hotkey.Pretty(S.HotkeySaveReplay) : "", length = LengthText(S.ReplaySeconds), more;
            string dot; bool live = false;
            if (e.Recording)
            {
                dot = "DangerBrush"; live = true;
                barStatus.Text = "Recording " + Fmt.Duration((DateTime.UtcNow - e.RecordStartUtc).TotalSeconds);
                barSub.Text = "";
                more = S.HotkeyRecord.Length > 0 ? Hotkey.Pretty(S.HotkeyRecord) + " stops the recording" : "Recording";
            }
            else if (e.IsRunning)
            {
                dot = "SuccessBrush"; live = true;
                barStatus.Text = "Replay on";
                barSub.Text = "last " + length;
                more = "Sovereign keeps the last " + length + ", ready to save";
            }
            else if (e.Wanted)
            {
                dot = "WarnBrush";
                barStatus.Text = "Starting\u2026";
                barSub.Text = e.LastError;
                more = e.LastError.Length > 0 ? e.LastError : "Getting the capture ready";
            }
            else if (core.WaitingForGame)
            {
                dot = "AccentBrush";
                barStatus.Text = "Waiting for a game";
                barSub.Text = "";
                more = "Instant replay starts by itself when you open a game";
            }
            else
            {
                dot = "MutedBrush";
                barStatus.Text = "Replay off";
                barSub.Text = e.LastError;
                more = e.LastError.Length > 0 ? e.LastError : "Turn it on to always have the last " + length + " ready to save";
            }
            barDot.Fill = UI.B(dot);
            UI.Pulse(barDot, live);
            barSub.Visibility = barSub.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            barText.ToolTip = more;
            if (barToggle.IsChecked != S.ReplayEnabled) barToggle.IsChecked = S.ReplayEnabled;
            barSave.IsEnabled = e.IsRunning;
            barSave.ToolTip = e.IsRunning ? "Save the last " + length : more;
            barKey.Text = hk;
            barKeyCap.Visibility = hk.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            barStop.Visibility = e.Recording ? Visibility.Visible : Visibility.Collapsed;
        }

    }
}
