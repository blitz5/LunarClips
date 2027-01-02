using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace Sovereign
{
    /// <summary>The menu by the clock (a right-click on Sovereign's icon): what it's doing, then what you can do. A small
    /// window of its own that goes when you click anywhere else or press Esc.</summary>
    class TrayMenu : Window
    {
        const double Shade = 18;        // room for the shadow around it
        readonly Core core;
        readonly TextBlock says;
        readonly Ellipse dot;
        readonly Button record;
        readonly TextBlock recordText;
        readonly CheckBox replay;
        readonly List<Button> rows = new List<Button>();
        readonly DispatcherTimer watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        bool closing, showing;
        internal readonly Border Pane;
        internal Action<string> Instead;        // the self-test: hears what was clicked, and nothing is done

        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);

        public TrayMenu(Core core)
        {
            this.core = core;
            Title = "Sovereign menu";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
            SizeToContent = SizeToContent.WidthAndHeight; WindowStartupLocation = WindowStartupLocation.Manual;
            Left = Top = -30000;
            UseLayoutRounding = true;

            var S = core.S;
            var sp = new StackPanel { Margin = new Thickness(7) };

            var head = LoaderWindow.Columns(GridLength.Auto, LoaderWindow.Star);
            head.Margin = new Thickness(10, 7, 10, 9);
            var mark = new Image { Source = Themes.Light ? Icons.Wpf(128) : Icons.Mark(128), Width = 30, Height = 30 };
            RenderOptions.SetBitmapScalingMode(mark, BitmapScalingMode.HighQuality);
            head.Children.Add(mark);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(LoaderWindow.Text("Sovereign", 13.5, "TextBrush", true));
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 0) };
            dot = UI.Dot(7);
            dot.Margin = new Thickness(0, 1, 7, 0);
            says = LoaderWindow.Text("", 11.5, "MutedBrush");
            line.Children.Add(dot); line.Children.Add(says);
            text.Children.Add(line);
            head.Children.Add(LoaderWindow.Put(text, 1, new Thickness(12, 0, 0, 0)));
            sp.Children.Add(head);
            sp.Children.Add(LoaderWindow.Break());

            sp.Children.Add(Row("\uE74E", "Save clip", S.HotkeySaveReplay, core.SaveReplay));
            record = Row("\uE7C8", "Start recording", S.HotkeyRecord, core.ToggleRecording);
            recordText = (TextBlock)((Grid)record.Content).Children[1];
            sp.Children.Add(record);
            sp.Children.Add(Row("\uE722", "Take screenshot", S.HotkeyScreenshot, core.Screenshot));
            replay = UI.Toggle(S.ReplayEnabled, v => { if (showing) return; if (Instead != null) Instead("Instant replay " + (v ? "on" : "off")); else core.SetReplay(v, true); });
            replay.LayoutTransform = new ScaleTransform(0.84, 0.84);
            replay.Focusable = false;
            AutomationProperties.SetName(replay, "Instant replay");
            var sw = LoaderWindow.MenuRow("\uE81C", "Instant replay", replay, () => replay.IsChecked = replay.IsChecked != true);   // stays open: you see it switch
            rows.Add(sw);
            sp.Children.Add(sw);
            sp.Children.Add(LoaderWindow.Break());
            sp.Children.Add(Row("\uE8A7", "Open Sovereign", "", core.OpenApp));
            sp.Children.Add(Row("\uE962", "Open Enhancements", "", () => core.ShowWindow(MainWindow.TweaksApp)));
            sp.Children.Add(Row("\uE8B7", "Open clips folder", "", core.OpenClipsFolder));
            sp.Children.Add(LoaderWindow.Break());
            sp.Children.Add(Row("\uE7E8", "Quit Sovereign", "", core.Shutdown));

            Pane = new Border
            {
                Width = 268, Margin = new Thickness(Shade), Background = UI.B("PopupBrush"), BorderBrush = UI.B("GlassLineBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Child = sp,
                Effect = new DropShadowEffect { BlurRadius = Shade, ShadowDepth = 3, Opacity = 0.5, Color = Colors.Black }
            };
            System.Windows.Documents.TextElement.SetFontFamily(Pane, UI.F("UiFont"));
            System.Windows.Documents.TextElement.SetForeground(Pane, UI.B("TextBrush"));
            Pane.LayoutTransform = Zoom.By(Zoom.Small);
            Content = Pane;
            Refresh();

            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { e.Handled = true; Leave(); }
                else if (e.Key == Key.Down || e.Key == Key.Up) { e.Handled = true; Step(e.Key == Key.Down ? 1 : -1); }
            };
            Deactivated += (s, e) => Leave();
            // if Windows didn't bring it to the front, it never hears that you clicked somewhere else: look for that
            watch.Tick += (s, e) =>
            {
                if (IsActive || IsMouseOver) return;
                if (((GetAsyncKeyState(1) | GetAsyncKeyState(2) | GetAsyncKeyState(27)) & 0x8000) != 0) Leave();
            };
            Closed += (s, e) => { closing = true; watch.Stop(); };
        }

        Button Row(string glyph, string text, string hotkey, Action act)
        {
            FrameworkElement end = new Border();
            if (!string.IsNullOrEmpty(hotkey))
            {
                var keys = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (string k in Hotkey.Pretty(hotkey).Split('+'))
                    keys.Children.Add(new Border
                    {
                        Child = LoaderWindow.Text(k.Trim(), 10.5, "DimBrush"), Background = UI.B("InputBrush"), BorderBrush = UI.B("LineBrush"), BorderThickness = new Thickness(1, 1, 1, 2),
                        CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(4, 0, 0, 0)
                    });
                end = keys;
            }
            var b = LoaderWindow.MenuRow(glyph, text, end, () =>
            {
                if (Instead != null) { Instead(text); return; }
                Leave();
                // once it's gone from the screen: it mustn't be in the screenshot or the recording
                core.After(text == "Take screenshot" || text == "Start recording" ? 120 : 0, act);
            });
            rows.Add(b);
            return b;
        }

        void Step(int by)
        {
            int at = rows.FindIndex(r => r.IsKeyboardFocusWithin);
            at = at < 0 ? (by > 0 ? 0 : rows.Count - 1) : (at + by + rows.Count) % rows.Count;
            rows[at].Focus();
        }

        /// <summary>What it says at the top follows what Sovereign does while it's open.</summary>
        public void Refresh() { if (core.Engine != null) Show(core.StatusText(), core.Engine.IsRunning, core.Engine.Recording); }

        internal void Show(string now, bool on, bool rec)
        {
            showing = true;
            if (says.Text != now) says.Text = now;
            dot.Fill = UI.B(rec ? "DangerBrush" : on ? "TextBrush" : "MutedBrush");
            dot.Opacity = rec || on ? 1 : 0.5;
            recordText.Text = rec ? "Stop recording" : "Start recording";
            AutomationProperties.SetName(record, recordText.Text);
            if (replay.IsChecked != core.S.ReplayEnabled) replay.IsChecked = core.S.ReplayEnabled;
            showing = false;
        }

        /// <summary>Opens it at the mouse.</summary>
        public void Open()
        {
            var at = WF.Control.MousePosition;
            OpenAt(at, WF.Screen.FromPoint(at).WorkingArea, true);
        }

        internal void OpenAt(System.Drawing.Point at, System.Drawing.Rectangle work, bool front)
        {
            ShowActivated = front;
            Opacity = 0;
            Show();
            UpdateLayout();
            var src = PresentationSource.FromVisual(this);
            var m = src != null && src.CompositionTarget != null ? src.CompositionTarget.TransformFromDevice : Matrix.Identity;
            var spot = Spot(m.Transform(new Point(at.X, at.Y)), new Size(ActualWidth, ActualHeight), new Rect(m.Transform(new Point(work.Left, work.Top)), m.Transform(new Point(work.Right, work.Bottom))));
            Left = spot.X; Top = spot.Y;
            if (front) { Activate(); Focus(); }
            var a = new DoubleAnimation(1, new Duration(TimeSpan.FromMilliseconds(110)));
            BeginAnimation(OpacityProperty, a);
            watch.Start();
        }

        /// <summary>Above the mouse and to its right, like Windows' own menus: to the left where there's no room, and always
        /// inside the part of the screen the taskbar leaves free. The size includes the room for the shadow.</summary>
        internal static Point Spot(Point mouse, Size size, Rect work)
        {
            double w = size.Width - Shade * 2, h = size.Height - Shade * 2, gap = 8;
            double x = mouse.X + w > work.Right - gap ? mouse.X - w : mouse.X;
            double y = mouse.Y - h < work.Top + gap ? mouse.Y : mouse.Y - h;
            x = Math.Max(work.Left + gap, Math.Min(work.Right - gap - w, x));
            y = Math.Max(work.Top + gap, Math.Min(work.Bottom - gap - h, y));
            return new Point(x - Shade, y - Shade);
        }

        void Leave()
        {
            if (closing) return;
            closing = true;
            watch.Stop();
            Close();
        }
    }
}
