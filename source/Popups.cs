using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Sovereign
{
    /// <summary>Small "clip saved" card. Never takes focus away from the game and is hidden from recordings.</summary>
    class Toast : Window
    {
        static Toast current;
        internal static Action<string, string> Instead;     // the self-test: what it would say, without showing it
        readonly Core core;
        readonly DispatcherTimer life;
        Border media;

        public static void Show(Core core, string title, string sub, string mediaPath, string filePath, bool error) { Show(core, title, sub, mediaPath, filePath, error, null); }

        public static void Show(Core core, string title, string sub, string mediaPath, string filePath, bool error, string glyph)
        {
            if (Instead != null) { Instead(title, sub); return; }
            try { if (current != null) current.Close(); } catch { }
            var t = new Toast(core, title, sub, mediaPath, filePath, error, glyph);
            current = t;
            t.Show();
        }

        public static void Preview(Core core)
        {
            Show(core, "Pop-ups show up here", "Clip saved messages appear in this corner", null, null, false, "\uE73E");
        }

        Toast(Core core, string title, string sub, string mediaPath, string filePath, bool error, string glyph)
        {
            this.core = core;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            Topmost = true; ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight; Focusable = false;
            FontFamily = UI.F("UiFont");
            var card = Build(core, title, sub, mediaPath, filePath, error, glyph, out media, Close);
            card.LayoutTransform = Zoom.By(Zoom.Small);
            Content = card;
            SourceInitialized += (s, e) => Native.MakeOverlay(new WindowInteropHelper(this).Handle, false, core.S.HideFromCapture);
            Loaded += (s, e) => Place();
            life = new DispatcherTimer { Interval = TimeSpan.FromSeconds(error ? 7 : 5) };
            life.Tick += (s, e) => { life.Stop(); FadeOut(); };
            MouseEnter += (s, e) => life.Stop();
            MouseLeave += (s, e) => life.Start();
            Closed += (s, e) => { life.Stop(); if (current == this) current = null; };
            life.Start();

            if (!string.IsNullOrEmpty(mediaPath) && File.Exists(mediaPath))
            {
                var item = new ClipItem { Path = mediaPath, IsImage = mediaPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase) };
                try { var fi = new FileInfo(mediaPath); item.Bytes = fi.Length; item.Modified = fi.LastWriteTime; } catch { }
                var disp = Dispatcher;
                core.Lib.Request(item, done => disp.BeginInvoke(new Action(() =>
                {
                    if (done.ThumbImage != null) { media.Background = new ImageBrush(done.ThumbImage) { Stretch = Stretch.UniformToFill }; media.Child = null; }
                })));
            }
        }

        public static FrameworkElement Build(Core core, string title, string sub, string mediaPath, string filePath, bool error, string glyph, out Border media, Action close)
        {
            var outer = new Border
            {
                Margin = new Thickness(20), Width = 392, Background = UI.Hex("#F2131315"), CornerRadius = new CornerRadius(14),
                BorderBrush = UI.Hex("#2E2E33"), BorderThickness = new Thickness(1), Padding = new Thickness(12),
                Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Opacity = 0.55, Color = Colors.Black }
            };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            bool hasMedia = !string.IsNullOrEmpty(mediaPath);
            media = new Border { Width = hasMedia ? 128 : 46, Height = hasMedia ? 72 : 46, CornerRadius = new CornerRadius(hasMedia ? 9 : 23), VerticalAlignment = VerticalAlignment.Center };
            var icon = UI.Glyph(error ? "\uE783" : (glyph ?? "\uE73E"), hasMedia ? 22 : 19);
            if (error) { media.Background = UI.B("DangerSoftBrush"); icon.Foreground = UI.B("DangerBrush"); }
            else if (hasMedia) { media.Background = UI.Hex("#0B0B0D"); icon.Foreground = UI.Hex("#44FFFFFF"); }
            else { media.Background = UI.Alpha(Colors.White, 0x24); icon.Foreground = UI.Hex("#F4F4F6"); }
            media.Child = icon;
            g.Children.Add(media);

            var sp = new StackPanel { Margin = new Thickness(14, 0, 22, 0), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(sp, 1);
            sp.Children.Add(new TextBlock { Text = title, FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush") });
            var st = UI.T(sub ?? "", "Dim", new Thickness(0, 3, 0, 0));
            st.FontSize = 12;
            st.TextWrapping = error ? TextWrapping.Wrap : TextWrapping.NoWrap;
            st.TextTrimming = TextTrimming.CharacterEllipsis;
            sp.Children.Add(st);
            if (!string.IsNullOrEmpty(filePath))
            {
                var open = UI.Btn(filePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "View" : "Watch", "PrimaryBtn", () => { core.OpenInPlayer(filePath); close(); }, "\uE768");
                open.Padding = new Thickness(11, 5, 11, 5); open.FontSize = 12;
                var folder = UI.Btn("Show in folder", "Btn", () => { Core.Reveal(filePath); close(); });
                folder.Padding = new Thickness(11, 5, 11, 5); folder.FontSize = 12;
                var row = UI.HStack(open, folder);
                row.HorizontalAlignment = HorizontalAlignment.Left;
                row.Margin = new Thickness(0, 10, 0, 0);
                sp.Children.Add(row);
            }
            g.Children.Add(sp);

            var x = UI.Btn(null, "GhostBtn", close, "\uE8BB");
            x.Padding = new Thickness(6, 5, 6, 5);
            x.FontSize = 9;
            ((TextBlock)x.Content).FontSize = 9;
            x.HorizontalAlignment = HorizontalAlignment.Right;
            x.VerticalAlignment = VerticalAlignment.Top;
            x.Margin = new Thickness(0, -6, -6, 0);
            Grid.SetColumn(x, 1);
            g.Children.Add(x);
            outer.Child = g;
            return outer;
        }

        void Place()
        {
            Rect wa = SystemParameters.WorkArea;
            string pos = core.S.ToastPosition ?? "BottomRight";
            double left = pos == "TopLeft" ? wa.Left : wa.Right - ActualWidth;
            double top = pos == "BottomRight" ? wa.Bottom - ActualHeight : wa.Top;
            Left = left; Top = top;
            Opacity = 0;
            var tt = new TranslateTransform(pos == "TopLeft" ? -24 : 24, 0);
            ((FrameworkElement)Content).RenderTransform = tt;
            BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
            tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        void FadeOut()
        {
            var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(220));
            a.Completed += (s, e) => Close();
            BeginAnimation(OpacityProperty, a);
        }
    }

    /// <summary>Click-through "REC 0:42" badge in the corner of the captured display.</summary>
    class RecBadge : Window
    {
        readonly Core core;
        readonly TextBlock time;
        readonly System.Windows.Shapes.Ellipse dot;

        public RecBadge(Core core)
        {
            this.core = core;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            Topmost = true; ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight; Focusable = false; IsHitTestVisible = false;
            var b = new Border
            {
                Background = UI.Hex("#E0101116"), CornerRadius = new CornerRadius(15), Padding = new Thickness(12, 6, 14, 6),
                BorderBrush = UI.Hex("#55FF4D61"), BorderThickness = new Thickness(1), Margin = new Thickness(4)
            };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            dot = UI.Dot(9);
            dot.Fill = UI.B("DangerBrush");
            dot.Margin = new Thickness(0, 0, 8, 0);
            sp.Children.Add(dot);
            sp.Children.Add(new TextBlock { Text = "REC", FontWeight = FontWeights.Bold, FontSize = 12.5, Foreground = Brushes.White, FontFamily = UI.F("UiFont") });
            time = new TextBlock { Text = "0:00", FontSize = 12.5, Foreground = UI.B("DimBrush"), Margin = new Thickness(8, 0, 0, 0), FontFamily = UI.F("UiFont") };
            sp.Children.Add(time);
            b.Child = sp;
            b.LayoutTransform = Zoom.By(Zoom.Small);
            Content = b;
            SourceInitialized += (s, e) => Native.MakeOverlay(new WindowInteropHelper(this).Handle, true, core.S.HideFromCapture);
            Loaded += (s, e) => Place();
        }

        /// <summary>Called once a second. The dot blinks with it: this badge sits over your game, so it only redraws once a second.</summary>
        public void SetTime(double sec)
        {
            time.Text = Fmt.Duration(Math.Max(1, sec));
            dot.Opacity = ((long)Math.Floor(sec)) % 2 == 0 ? 1 : 0.35;
        }

        void Place()
        {
            var d = core.Engine.Display ?? Displays.Resolve(core.S.Display);
            var src = PresentationSource.FromVisual(this);
            Matrix m = src != null && src.CompositionTarget != null ? src.CompositionTarget.TransformFromDevice : Matrix.Identity;
            Point tr = m.Transform(new Point(d.X + d.Width, d.Y));
            Left = tr.X - ActualWidth - 18;
            Top = tr.Y + 18;
        }
    }
}
