using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Sovereign
{
    // Clipping's own pane: Capture, Library and Settings down its left, and the drive your clips are on under them.
    // The pane stays while you go from one to the other; only what's in it changes.
    partial class MainWindow
    {
        internal const string CaptureTab = "clipping", LibraryTab = "clips", ClipSetTab = "clipset";
        static readonly string[][] ClippingTabs = { new[] { CaptureTab, "Capture", "\uE714" }, new[] { LibraryTab, "Library", "\uE8F1" }, new[] { ClipSetTab, "Settings", "\uE713" } };
        internal static bool IsClipping(string key) { return ClippingTabs.Any(t => t[0] == key); }
        string lastClipping = CaptureTab;     // where the entry in the menu goes: the one you used last

        const double PanelLeft = 19, PanelRight = 14;
        /// <summary>The panel's own menu, with room for its longest word.</summary>
        static double PanelMenu { get { return 126 + Math.Max(0, ClippingTabs.Max(t => UI.TextWidth(Lang.T(t[1]), 13)) - 56); } }
        Grid clipPanel;                       // null: made again the next time it's needed (new colours)
        ContentControl clipBody;
        Dictionary<string, RadioButton> clipNavs;
        Ellipse clipDot;
        TextBlock clipState, storageText;
        ColumnDefinition storageUsed, storageFree;
        FrameworkElement storageBox;

        /// <summary>How big what's in the pane is, before it has been laid out for the first time.</summary>
        Size PanelRoom
        {
            get
            {
                if (clipBody != null && clipBody.IsLoaded && clipBody.ActualWidth > 100) return new Size(clipBody.ActualWidth, clipBody.ActualHeight);
                double k = Scale > 0 ? Scale : 1, w = host.ActualWidth > 100 ? host.ActualWidth : Width / k - SideWidth, h = host.ActualHeight > 100 ? host.ActualHeight : Height / k - BarHeight - FootHeight;
                return new Size(Math.Max(300, w - PanelLeft - PanelRight - PanelMenu - 2), Math.Max(300, h - 3));
            }
        }

        void PutInPanel(string key, FrameworkElement page)
        {
            if (clipPanel == null) BuildPanel();
            clipNavs[key].IsChecked = true;
            clipBody.Content = page;
            if (host.Content != clipPanel) host.Content = clipPanel;
            StorageTick();
            PanelTick();
        }

        void BuildPanel()
        {
            var root = new Grid { Margin = new Thickness(PanelLeft, 1, PanelRight, 0) };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(PanelMenu) });
            root.ColumnDefinitions.Add(new ColumnDefinition());
            // darker glass, lit from its bottom left corner
            var glass = new Border { CornerRadius = new CornerRadius(14), Background = UI.Hex(Themes.Light ? "#8CFFFFFF" : "#73000000") };
            var glow = new RadialGradientBrush { Center = new Point(0.02, 1), GradientOrigin = new Point(0.02, 1), RadiusX = 0.55, RadiusY = 0.8 };
            byte k = (byte)(Themes.Light ? 0xB0 : 0x1E);
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(k, 255, 255, 255), 0));
            glow.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(k * 0.4), 255, 255, 255), 0.5));
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
            glow.Freeze();
            var lit = new Border { CornerRadius = new CornerRadius(14), Background = glow, BorderBrush = UI.B("GlassLineBrush"), BorderThickness = new Thickness(1) };
            foreach (var b in new[] { glass, lit }) { Grid.SetColumnSpan(b, 2); root.Children.Add(b); }

            var side = new DockPanel { Margin = new Thickness(10, 14, 10, 14) };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 18) };
            var tile = UI.Glyph("\uE714", 14);
            tile.Foreground = Brushes.White;
            head.Children.Add(new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(8), Background = UI.B("NavTileOnBrush"), Child = tile, VerticalAlignment = VerticalAlignment.Center });
            var words = new StackPanel { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = "Sovereign", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = UI.B("TextBrush") });
            var state = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 0) };
            clipDot = UI.Dot(6);
            clipDot.Margin = new Thickness(0, 1, 5, 0);
            clipState = new TextBlock { FontSize = 11, Foreground = UI.B("DimBrush") };
            state.Children.Add(clipDot);
            state.Children.Add(clipState);
            words.Children.Add(state);
            head.Children.Add(words);
            DockPanel.SetDock(head, Dock.Top);
            side.Children.Add(head);

            storageBox = BuildStorage();
            DockPanel.SetDock(storageBox, Dock.Bottom);
            side.Children.Add(storageBox);

            clipNavs = new Dictionary<string, RadioButton>();
            var nav = new StackPanel();
            string group = Guid.NewGuid().ToString("N");
            foreach (var t in ClippingTabs)
            {
                string key = t[0];
                var rb = new RadioButton { Style = UI.S("PanelNav"), Content = t[1], Tag = t[2], GroupName = group };
                rb.Click += (s, e) => Navigate(key);      // also closes a clip that's playing over Library
                clipNavs[key] = rb;
                nav.Children.Add(rb);
            }
            side.Children.Add(nav);
            root.Children.Add(side);
            root.Children.Add(new Border { Width = 1, Background = UI.B("SoftLineBrush"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 1, 0, 1) });

            clipBody = new ContentControl { Focusable = false, Margin = new Thickness(0, 1, 1, 1) };
            Grid.SetColumn(clipBody, 1);
            root.Children.Add(clipBody);
            clipPanel = root;
        }

        void PanelTick()
        {
            if (clipPanel == null || !IsClipping(Current)) return;
            var e = core.Engine;
            string dot = e.Recording ? "DangerBrush" : e.IsRunning ? "SuccessBrush" : e.Wanted ? "WarnBrush" : "MutedBrush";
            clipDot.Fill = UI.B(dot);
            clipState.Text = e.Recording ? "Recording" : e.IsRunning ? "Engine on" : e.Wanted ? "Starting\u2026" : core.WaitingForGame ? "Waiting" : "Engine off";
            clipState.ToolTip = core.WaitingForGame && !e.IsRunning ? "Starts by itself when you open a game" : null;
        }

        // ------------------------------------------------------------ the drive your clips are on
        FrameworkElement BuildStorage()
        {
            var sp = new StackPanel { Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand };
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = UI.Glyph("\uEDA2", 13);
            icon.Foreground = UI.B("DimBrush");
            icon.Margin = new Thickness(0, 0, 7, 0);
            head.Children.Add(icon);
            head.Children.Add(new TextBlock { Text = "Storage", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush") });
            sp.Children.Add(head);
            var bar = new Grid { Height = 4, Margin = new Thickness(0, 7, 0, 6) };
            storageUsed = new ColumnDefinition();
            storageFree = new ColumnDefinition();
            bar.ColumnDefinitions.Add(storageUsed);
            bar.ColumnDefinitions.Add(storageFree);
            var track = new Border { Background = UI.B("SliderTrackBrush"), CornerRadius = new CornerRadius(2) };
            Grid.SetColumnSpan(track, 2);
            bar.Children.Add(track);
            bar.Children.Add(new Border { Background = UI.B("AccentBrush"), CornerRadius = new CornerRadius(2) });
            sp.Children.Add(bar);
            storageText = new TextBlock { FontSize = 11, Foreground = UI.B("DimBrush"), TextTrimming = TextTrimming.CharacterEllipsis };
            sp.Children.Add(storageText);
            sp.MouseLeftButtonUp += (s, e) => Core.Open(Directory.Exists(core.S.ClipsFolder) ? core.S.ClipsFolder : Paths.AppDir);
            sp.ToolTip = "";
            sp.ToolTipOpening += (s, e) => sp.ToolTip = StorageTip();
            return sp;
        }

        /// <summary>What's used of the drive, or of your storage limit when you've set one.</summary>
        void StorageTick()
        {
            long used = 0, whole = 0;
            if (core.S.MaxStorageGB > 0)
            {
                used = core.Lib.Scan().Sum(i => i.Bytes);
                whole = (long)(core.S.MaxStorageGB * 1024 * 1024 * 1024);
            }
            else
                try
                {
                    var d = new DriveInfo(System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(core.S.ClipsFolder)));
                    if (d.IsReady) { whole = d.TotalSize; used = whole - d.AvailableFreeSpace; }
                }
                catch { }
            storageBox.Visibility = whole > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (whole <= 0) return;
            double part = Math.Max(0, Math.Min(1, used / (double)whole));
            storageUsed.Width = new GridLength(Math.Max(0.02, part), GridUnitType.Star);
            storageFree.Width = new GridLength(Math.Max(0.0001, 1 - part), GridUnitType.Star);
            storageText.Text = Whole(used) + " / " + Whole(whole);
        }

        static string Whole(long bytes) { double gb = bytes / (double)(1L << 30); return gb < 10 ? Fmt.Size(bytes) : Math.Round(gb).ToString("0", CultureInfo.InvariantCulture) + " GB"; }

        /// <summary>How much of it is your clips, by kind.</summary>
        string StorageTip()
        {
            var items = core.Lib.Scan();
            var lines = new List<string> { "Your clips take " + Fmt.Size(items.Sum(i => i.Bytes)) };
            foreach (var k in new[] { new[] { "clip", "Clips" }, new[] { "recording", "Recordings" }, new[] { "screenshot", "Screenshots" } })
            {
                var of = items.Where(i => i.Kind == k[0]).ToList();
                if (of.Count > 0) lines.Add(k[1] + ": " + of.Count + ", " + Fmt.Size(of.Sum(i => i.Bytes)));
            }
            lines.Add(core.S.MaxStorageGB > 0 ? "Past your limit, the oldest clips that aren't favourites are deleted (Settings, General)."
                : "Set a limit in Settings, General, and your clips stay under it.");
            lines.Add("Click to open the folder.");
            return string.Join("\n", lines);
        }
    }
}
