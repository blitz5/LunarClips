using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Sovereign
{
    /// <summary>A small made-up scene (sky, sun, hills, skin tone, bright colours and a grey ramp) to show what a colour
    /// set does, and the scene with a set on it.</summary>
    static class LookPreview
    {
        public const int W = 320, H = 180;
        static int[] scene;
        static readonly Dictionary<string, Tuple<DateTime, BitmapSource>> cache = new Dictionary<string, Tuple<DateTime, BitmapSource>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The scene's pixels (BGR32), drawn once.</summary>
        public static int[] Scene()
        {
            if (scene != null) return scene;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new LinearGradientBrush(new GradientStopCollection { new GradientStop(Color.FromRgb(0x2E, 0x5C, 0xA8), 0), new GradientStop(Color.FromRgb(0x8F, 0xC1, 0xE8), 0.55), new GradientStop(Color.FromRgb(0xF6, 0xC1, 0x8A), 0.75) }, 90), null, new Rect(0, 0, W, H));
                dc.DrawEllipse(new RadialGradientBrush(Color.FromRgb(0xFF, 0xF4, 0xC8), Color.FromArgb(0, 0xFF, 0xC8, 0x60)), null, new Point(236, 70), 46, 46);
                dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xFF, 0xE7, 0x9A)), null, new Point(236, 70), 18, 18);
                var hills = new StreamGeometry();
                using (var g = hills.Open())
                {
                    g.BeginFigure(new Point(0, 118), true, true);
                    g.BezierTo(new Point(70, 92), new Point(130, 104), new Point(190, 114), true, false);
                    g.BezierTo(new Point(240, 122), new Point(290, 100), new Point(W, 108), true, false);
                    g.LineTo(new Point(W, 150), true, false);
                    g.LineTo(new Point(0, 150), true, false);
                }
                dc.DrawGeometry(new LinearGradientBrush(Color.FromRgb(0x5B, 0x9A, 0x4B), Color.FromRgb(0x24, 0x4F, 0x2A), 90), null, hills);
                dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xE0, 0xAC, 0x8C)), null, new Point(52, 74), 20, 20);   // a skin tone
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0xE2, 0x3B, 0x3B)), null, new Rect(86, 58, 30, 30), 4, 4);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x2B, 0xC4, 0xD8)), null, new Rect(124, 58, 30, 30), 4, 4);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0xF2, 0xC6, 0x1F)), null, new Rect(162, 58, 30, 30), 4, 4);
                for (int i = 0; i < 16; i++)
                {
                    byte v = (byte)(i * 17);
                    dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(v, v, v)), null, new Rect(i * W / 16.0, 150, W / 16.0 + 0.5, 30));
                }
            }
            var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var px = new int[W * H];
            rtb.CopyPixels(px, W * 4, 0);
            scene = px;
            return px;
        }

        public static BitmapSource Original()
        {
            var bmp = BitmapSource.Create(W, H, 96, 96, PixelFormats.Bgr32, null, Scene(), W * 4);
            bmp.Freeze();
            return bmp;
        }

        /// <summary>The scene with a colour set on it, if it's been made already.</summary>
        public static BitmapSource Ready(ColorSet set)
        {
            try
            {
                var t = File.GetLastWriteTimeUtc(set.Path);
                Tuple<DateTime, BitmapSource> c;
                lock (cache) return cache.TryGetValue(set.Path, out c) && c.Item1 == t ? c.Item2 : null;
            }
            catch { return null; }
        }

        /// <summary>The scene with a colour set on it (kept while the file stays the same). Null if it can't be read. Any
        /// thread, once the scene itself is drawn; one at a time, so none is made twice.</summary>
        public static BitmapSource With(ColorSet set) { lock (making) return Ready(set) ?? Make(set); }

        static readonly object making = new object();

        static BitmapSource Make(ColorSet set)
        {
            DateTime t;
            try { t = File.GetLastWriteTimeUtc(set.Path); } catch { return null; }
            string err;
            var lut = ColorSets.Load(set, out err);
            if (lut == null) return null;
            var px = (int[])Scene().Clone();
            LiveLook.Apply(px, px.Length, lut.Table(1.0));
            var bmp = BitmapSource.Create(W, H, 96, 96, PixelFormats.Bgr32, null, px, W * 4);
            bmp.Freeze();
            lock (cache) cache[set.Path] = Tuple.Create(t, bmp);
            return bmp;
        }
    }

    partial class MainWindow
    {
        public static readonly string[][] AccentPresets =
        {
            new[] { "#5AB4FF", "Sky blue" }, new[] { "#8B7CFF", "Violet" }, new[] { "#FF6B9A", "Pink" }, new[] { "#F87171", "Red" },
            new[] { "#FF8A4C", "Orange" }, new[] { "#FFD166", "Gold" }, new[] { "#4ADE80", "Green" }, new[] { "#2DD4BF", "Teal" }, new[] { "#FFFFFF", "White" }
        };

        /// <summary>Your overlays' colour, saved and shown. An overlay with a colour of its own keeps it.</summary>
        public void SetAccent(string hex)
        {
            var S = core.S;
            S.Accent = hex;
            S.ProfileColor = hex;
            core.ApplyAccent();
            Changed();
            if (core.Overlays != null) core.Overlays.Apply();
            RefreshSideProfile();
            OverlaysChanged();
        }

        /// <summary>One colour for every overlay you have, the ones that come in a colour of their own too.</summary>
        internal void ColourAll(string hex)
        {
            var ov = core.Overlays;
            core.S.OneColour = true;
            if (ov != null) foreach (string id in ov.Order())
            {
                var p = Overlays.PresetOf(id);
                if (p != null && p.HasColour) ov.SetUse(id, x => x.Colour = p.Colour == null ? "" : hex);
            }
            if (ov != null) ov.ColourPast(hex);
            SetAccent(hex);
        }

        /// <summary>The colour a kind you have none of yet starts in, if it isn't its own: the one you picked for all of them.</summary>
        string StartColour(Preset p) { return core.S.OneColour && p.HasColour && p.Colour != null ? core.S.Accent : ""; }

        /// <summary>An overlay's colour, under its name on its own page. Null: it has none to pick.</summary>
        FrameworkElement ColourOf(OverlayKind kind, string id)
        {
            var ov = core.Overlays;
            var p = Overlays.PresetOf(id);
            if (kind.Id == Overlays.LookId || kind.Id == "pictures" || kind.First != null && id == null || p != null && !p.HasColour) return null;
            var sp = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            var words = new TextBlock { Text = p == null ? "Colour, for all your overlays" : "Colour", FontSize = 12, Foreground = UI.B("DimBrush"), Margin = new Thickness(0, 0, 0, 6) };
            sp.Children.Add(words);
            var row = p == null ? Swatches(core.S.Accent, null, ColourAll, null) : PresetColour(p, id);
            row.Margin = new Thickness(-4, 0, 0, 0);   // the first dot under the words, not its ring
            sp.Children.Add(row);
            return sp;
        }

        /// <summary>One preset's colour. While you drag in the picker it changes on your screen too, a few times a second.</summary>
        WrapPanel PresetColour(Preset p, string id)
        {
            var ov = core.Overlays;
            var u = ov.UseOf(id);
            string next = null;
            var wait = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
            Action flush = () => { wait.Stop(); string h = next; next = null; if (h != null) ov.ChangePreset(id, x => x.Colour = h); };
            wait.Tick += (s, e) => flush();
            Action reset = () => { next = ""; flush(); OverlaysChanged(); };
            var row = Swatches(u.Colour.Length > 0 ? u.Colour : p.Colour ?? ColorPick.ToHex(core.AccentColor), h => { next = h; if (!wait.IsEnabled) wait.Start(); }, h => { next = h; flush(); OverlaysChanged(); }, u.Colour.Length > 0 ? reset : null);
            row.Unloaded += (s, e) => flush();
            return row;
        }

        /// <summary>Colours to click, and one at the end to pick any other. changing: while you drag in the picker.
        /// reset: back to the colour it came with; null: there's nothing to go back to.</summary>
        internal static WrapPanel Swatches(string now, Action<string> changing, Action<string> pick, Action reset)
        {
            var row = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Tag = "colour" };
            Func<Brush, bool, string, Border> dot = (fill, on, tip) =>
            {
                var ring = new Border
                {
                    Width = 24, Height = 24, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(2), Margin = new Thickness(0, 0, 1, 0), Cursor = Cursors.Hand, ToolTip = tip, Background = Brushes.Transparent,
                    Child = new Ellipse { Width = 16, Height = 16, Fill = fill, Stroke = UI.Themed("#38FFFFFF"), StrokeThickness = 1 }
                };
                ring.BorderBrush = on ? UI.B("TextBrush") : Brushes.Transparent;
                ring.MouseEnter += (s, e) => { if (!on) ring.BorderBrush = UI.B("PanelOnLineBrush"); };
                ring.MouseLeave += (s, e) => { if (!on) ring.BorderBrush = Brushes.Transparent; };
                row.Children.Add(ring);
                return ring;
            };
            bool ready = false;
            foreach (var p in AccentPresets)
            {
                string hex = p[0];
                bool on = string.Equals(now, hex, StringComparison.OrdinalIgnoreCase);
                ready |= on;
                dot(UI.Hex(hex), on, p[1]).MouseLeftButtonUp += (s, e) => { e.Handled = true; if (!on) pick(hex); };
            }
            // any other colour: the one you have, or all of them round a ring
            var any = dot(ready ? Rainbow : UI.Hex(now), !ready, "Any colour");
            Popup popup = null;
            any.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                if (popup != null && popup.IsOpen) { ColorPick.Close(popup); return; }
                popup = ColorPick.Open(any, now, h => { ((Ellipse)any.Child).Fill = UI.Hex(h); if (changing != null) changing(h); }, pick, null);
            };
            if (reset != null)
            {
                var back = UI.Glyph("\uE72C", 11);
                back.Foreground = UI.B("DimBrush");
                back.HorizontalAlignment = HorizontalAlignment.Center;
                var undo = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "Back to the colour it came with", Child = back };
                undo.MouseEnter += (s, e) => back.Foreground = UI.B("TextBrush");
                undo.MouseLeave += (s, e) => back.Foreground = UI.B("DimBrush");
                undo.MouseLeftButtonUp += (s, e) => { e.Handled = true; reset(); };
                row.Children.Add(undo);
            }
            return row;
        }

        static Brush rainbow;
        /// <summary>Every colour, corner to corner.</summary>
        static Brush Rainbow
        {
            get
            {
                if (rainbow != null) return rainbow;
                var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
                string[] c = { "#FF5C5C", "#FFC24B", "#5CE07A", "#45C8FF", "#8B7CFF", "#FF6BC1" };
                for (int i = 0; i < c.Length; i++) b.GradientStops.Add(new GradientStop(Ink.Hex(c[i]), 0.1 + 0.8 * i / (c.Length - 1)));
                b.Freeze();
                return rainbow = b;
            }
        }

        /// <summary>The sidebar and the page again, for a new colour or theme (where you were is kept).</summary>
        public void RebuildShell()
        {
            Icon = Icons.Wpf(64);
            Background = UI.B("BgBrush");   // light or dark may have changed
            Foreground = UI.B("TextBrush");
            string at = Current;
            // the page area and the dialog layer are kept: take them out of the old sidebar and frame first
            foreach (var keep in new FrameworkElement[] { host, playHost, overlay }) { var p = keep.Parent as Panel; if (p != null) p.Children.Remove(keep); }
            var was = host.Content as ScrollViewer;
            double down = was == null ? 0 : was.VerticalOffset;
            Content = BuildShell();
            ((FrameworkElement)Content).Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
            SetScale(true);
            Current = "";
            Navigate(at.Length > 0 ? at : "home");
            var page = host.Content as ScrollViewer;
            if (page != null && down > 0) page.Loaded += (s, e) => page.ScrollToVerticalOffset(down);     // still where you were
            Tick();
        }

        // ------------------------------------------------------------ colour sets, on their page in Overlays
        /// <summary>Your colour sets as small pictures, two in a row: click one to put it on what you save.</summary>
        FrameworkElement LookTiles(double wide)
        {
            var S = core.S;
            var ov = core.Overlays;
            double one = Math.Floor((wide - 10) / 2), tall = Math.Round(one * 9 / 16);
            var tiles = new WrapPanel { Margin = new Thickness(0, 0, -10, 4) };
            bool any = ov.IsOn(Overlays.LookId);
            tiles.Children.Add(LookTile("None", null, !any, one, tall, () => { if (any) { ov.SetOn(Overlays.LookId, false); OverlaysChanged(); } }, null));
            foreach (var x in ColorSets.List())
            {
                var set = x;
                tiles.Children.Add(LookTile(set.Name, set, any && S.LookSet == set.Name, one, tall, () => UseLook(set), () => AskDeleteLook(set)));
            }
            // the last one adds more
            var plus = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var icon = UI.Glyph("\uE710", 16);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            plus.Children.Add(icon);
            plus.Children.Add(new TextBlock { Text = "Add a .cube file", FontSize = 11.5, Foreground = UI.B("DimBrush"), Margin = new Thickness(0, 5, 0, 0) });
            var more = new Border { Width = one, Height = tall, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1), BorderBrush = UI.B("LineBrush"), Background = UI.B("InputBrush"), Child = plus, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 10, 10), VerticalAlignment = VerticalAlignment.Top };
            more.ToolTip = "Colour looks (3D LUTs) from DaVinci Resolve, Premiere, Photoshop and most LUT packs. Sovereign keeps its own copy.";
            more.MouseEnter += (s, e) => more.BorderBrush = UI.B("PanelOnLineBrush");
            more.MouseLeave += (s, e) => more.BorderBrush = UI.B("LineBrush");
            more.MouseLeftButtonUp += (s, e) => UploadLook(true);
            tiles.Children.Add(more);
            return tiles;
        }

        /// <summary>The made-up scene with one colour set on it (null: with none), and its name.</summary>
        FrameworkElement LookTile(string name, ColorSet set, bool on, double wide, double tall, Action use, Action delete)
        {
            var pic = new Border { Width = wide, Height = tall, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(2), Background = new ImageBrush(LookPreview.Original()) { Stretch = Stretch.UniformToFill } };
            var line = new Border { Width = wide, Height = tall, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(on ? 2 : 1), BorderBrush = UI.B(on ? "TextBrush" : "LineBrush"), Background = Brushes.Transparent };
            var words = new TextBlock { Text = name, FontSize = 12, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, Foreground = UI.B("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 5, 0, 0) };
            var top = new Grid();
            top.Children.Add(pic);
            top.Children.Add(line);
            Border bin = null;
            if (delete != null)
            {
                var icon = UI.Glyph("\uE74D", 11);
                icon.Foreground = Brushes.White;
                icon.HorizontalAlignment = HorizontalAlignment.Center;
                bin = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(7), Background = UI.Hex("#B3101012"), Child = icon, ToolTip = "Delete it", Visibility = Visibility.Hidden, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 6, 0) };
                bin.MouseLeftButtonUp += (s, e) => { e.Handled = true; delete(); };
                top.Children.Add(bin);
            }
            var sp = new StackPanel();
            sp.Children.Add(top);
            sp.Children.Add(words);
            var tile = new Border { Width = wide, Margin = new Thickness(0, 0, 10, 10), Child = sp, Cursor = Cursors.Hand, Background = Brushes.Transparent, ToolTip = set == null ? "Save with your game's own colours" : name + (on ? ": on what you save" : ": click to put it on what you save"), Tag = "look:" + (set == null ? "" : name) };
            tile.MouseEnter += (s, e) => { if (!on) line.BorderBrush = UI.B("PanelOnLineBrush"); if (bin != null) bin.Visibility = Visibility.Visible; };
            tile.MouseLeave += (s, e) => { if (!on) line.BorderBrush = UI.B("LineBrush"); if (bin != null) bin.Visibility = Visibility.Hidden; };
            tile.MouseLeftButtonUp += (s, e) => { if (!on) use(); };
            if (set == null) return tile;
            // a big .cube file takes a moment to read, so its picture comes when it's ready
            Action<BitmapSource> show = b => { if (b != null) pic.Background = new ImageBrush(b) { Stretch = Stretch.UniformToFill }; else { words.Text = name + ": can't be read"; words.Foreground = UI.B("DangerBrush"); } };
            var ready = LookPreview.Ready(set);
            if (ready != null) { show(ready); return tile; }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var b = LookPreview.With(set);
                Dispatcher.BeginInvoke(new Action(() => show(b)));
            });
            return tile;
        }

        void AskDeleteLook(ColorSet set)
        {
            var S = core.S;
            bool used = S.LookSet == set.Name;
            Confirm("Delete " + set.Name + "?", "Sovereign's copy of it goes" + (used ? ", and what you save keeps its own colours" : "") + ". The .cube file you added it from isn't touched.", "Delete", true, () =>
            {
                if (S.LookSet == set.Name) { S.LookSet = ""; S.LookOn = false; core.Overlays.Remove(Overlays.LookId); SelectedSource = null; }
                if (S.ColorSet == set.Name) S.ColorSet = "";
                ColorSets.Remove(set);
                Changed();
                core.Overlays.Apply();
                if (Current == "overlays") Reload();
            });
        }
    }
}
