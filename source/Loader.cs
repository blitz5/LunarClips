using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Sovereign
{
    /// <summary>One thing the startup window gets ready. Work runs on another thread and gives back what it found.</summary>
    class LoadStep
    {
        public readonly string Doing;
        public readonly Func<string> Work;
        public LoadStep(string doing, Func<string> work) { Doing = doing; Work = work; }
    }

    /// <summary>
    /// The startup window: a small dark box with sharp edges and Sovereign's name on its top line. It shows the real loading
    /// steps with a bar and what each one found, then the sign-in if one is needed, and waits for you to pick one of the two
    /// apps: Sovereign or Enhancements. Picked while it loads, that one opens as soon as it's ready. The gear has how the app
    /// looks, its language and how it starts; one of the two can open by itself.
    /// </summary>
    partial class LoaderWindow : Window
    {
        readonly Core core;
        public const double BoxW = 348, LoadH = 172, PickH = 211, LoginH = 270, OptionsH = 291;
        const double Pad = 21;      // from the edge of the box to what's in it
        const double BarW = BoxW - Pad * 2, Half = (BarW - 8) / 2;
        static readonly Brush Bright = Ink.B(Ink.Hex("#F2F2F4")), Plain = Ink.B(Ink.Hex("#C4C4C8")), Faint = Ink.B(Ink.Hex("#85858C")), Wrong = Ink.B(Ink.Hex("#F0686C"));

        readonly Grid box = new Grid { Width = BoxW, Height = LoadH, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        readonly TranslateTransform nudge = new TranslateTransform();
        readonly Grid loading = new Grid(), login = new Grid { Visibility = Visibility.Collapsed, Opacity = 0 }, work = new Grid(), options = new Grid { Visibility = Visibility.Collapsed };
        readonly Grid picks = new Grid { Visibility = Visibility.Collapsed };
        readonly StackPanel log = new StackPanel();
        readonly List<string> said = new List<string>();
        readonly NameWave name = new NameWave("sovereign") { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
        SharpText heading, under, status, percent, loginSays;
        PasswordBox passField;
        readonly LoaderFrame frame = new LoaderFrame();
        Border fill, topLine;
        Brush lit;
        string trouble = "", page;
        Action<string> done;            // opens what you picked: a page, MainWindow.TweaksApp, or null for Sovereign as it always starts
        bool ready, picked, byItself, signingIn, finishing, closed, loadingDone;

        public LoaderWindow(Core core)
        {
            this.core = core;
            Title = "Sovereign";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Fit();
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Icon = Icons.Wpf(64);
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;

            frame.MouseLeftButtonDown += (s, e) => { try { DragMove(); } catch { } };    // the box itself is what you drag it by
            box.Children.Add(frame);
            box.Children.Add(name);
            var wave = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(3.2)) { RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(wave, 24);
            Endless(name, NameWave.PhaseProperty, wave);
            BuildLoading();
            BuildLogin();
            box.Children.Add(loading);
            box.Children.Add(login);
            admin.Visibility = Visibility.Collapsed;
            box.Children.Add(admin);
            box.RenderTransform = nudge;
            Paint();
            bool authed = Auth.ValidateSaved().Ok;
            if (authed)
            {
                ShowPicks(core.SignedIn);
                if (core.SignedIn && !Asks) Choose();
            }
            else
            {
                loading.Visibility = Visibility.Collapsed;
                login.Visibility = Visibility.Visible;
                signingIn = true;
                Grow(LoginH);
                Loaded += (s2, e2) => Dispatcher.BeginInvoke(new Action(() => { NameField.Focus(); NameField.CaretIndex = NameField.Text.Length; }), System.Windows.Threading.DispatcherPriority.Input);
            }

            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { e.Handled = true; if (InAdmin) ShowAdmin(false); else if (InAbout) ShowAbout(false); else if (InSettings) ShowSettings(false); else Close(); }
                else if (e.Key == Key.A && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) { e.Handled = true; ShowAdmin(!InAdmin); }
                else if (e.Key == Key.Enter && Waits && !(Keyboard.FocusedElement is ButtonBase)) { e.Handled = true; Pick(null); }
            };
            Deactivated += (s, e) => Rest(true);
            Activated += (s, e) => Rest(false);
            Closed += (s, e) => { closed = true; Rest(true); endless.Clear(); };
            Content = box;
            Opacity = 0;
            Loaded += (s, e) => { To(this, OpacityProperty, 1, 130, null); };
        }

        // ------------------------------------------------------------ for the self-test
        public bool AtLogin { get { return signingIn; } }
        public bool Waits { get { return ready && !finishing && !signingIn && !InSettings; } }    // for you to pick an app
        public bool InSettings { get; private set; }
        public bool InAbout { get; private set; }
        public string Heading { get { return heading.Text; } }
        public string Under { get { return under.Text; } }
        public string Status { get { return status.Text; } }
        public string Trouble { get { return trouble; } }
        public string Says { get { return loginSays.Text; } }
        public string[] Said { get { return said.ToArray(); } }
        public TextBox NameField { get; private set; }
        public ToggleButton Remember { get; private set; }
        public Button Enter { get; private set; }
        public Button SovereignKey { get; private set; }
        public Button EnhancementsKey { get; private set; }
        public Button Gear { get; private set; }
        public Button AboutKey { get; private set; }
        public Grid Options { get { return options; } }

        // ------------------------------------------------------------ your look
        /// <summary>The box at the size you picked, round the same middle.</summary>
        void Fit()
        {
            double k = Zoom.Small, w = Math.Round((BoxW + 24) * k), h = Math.Round((OptionsH + 24) * k);
            if (IsLoaded) { Left += (Width - w) / 2; Top += (Height - h) / 2; }
            Width = w; Height = h;
            box.LayoutTransform = Zoom.By(k);
        }

        /// <summary>White and grey, or in your colour.</summary>
        void Paint()
        {
            Color? own = Themes.OnBlack;
            Color c = own ?? Colors.White;
            topLine.Background = Fade(own ?? Ink.Hex("#F4F4F6"), Ink.Hex("#3A3A40"));
            fill.Background = Fade(own == null ? Ink.Hex("#8C8C93") : Ink.Mix(c, Colors.Black, 0.45), c);
            lit = Ink.B(own ?? Ink.Hex("#C9C9CF"));
            Resources["Tint"] = Ink.B(own ?? Ink.Hex("#E8E8EC"));
            name.Make(own == null ? Ink.Hex("#A2A2A8") : Ink.Mix(c, Ink.Hex("#808086"), 0.45), own == null ? c : Ink.Mix(c, Colors.White, 0.3));
            frame.Line = Ink.B(own == null ? Ink.Hex("#8A8A90") : Ink.Mix(c, Colors.Black, 0.3));
            frame.Gap = name.Room + 12;
            frame.InvalidateVisual();
            Mark();
        }

        static Brush Fade(Color a, Color b) { var g = new LinearGradientBrush(a, b, 0); g.Freeze(); return g; }

        /// <summary>A setting here that changes how things look: on this window, and on the app's if one is open.</summary>
        void Restyle()
        {
            core.Restyle();
            Fit();
            Paint();
            Again(box);
        }

        /// <summary>Every piece of text once more: another size or another language.</summary>
        static void Again(DependencyObject at)
        {
            var t = at as SharpText;
            if (t != null) t.Again();
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) Again(VisualTreeHelper.GetChild(at, i));
        }

        // ------------------------------------------------------------ animation helpers
        static Duration Ms(double ms) { return new Duration(TimeSpan.FromMilliseconds(ms)); }
        static readonly CubicEase Soft = MakeSoft();
        static CubicEase MakeSoft() { var e = new CubicEase { EasingMode = EasingMode.EaseOut }; e.Freeze(); return e; }

        static void To(IAnimatable target, DependencyProperty dp, double to, double ms, Action then)
        {
            var a = new DoubleAnimation(to, Ms(ms)) { EasingFunction = Soft };
            if (then != null) a.Completed += (s, e) => then();
            target.BeginAnimation(dp, a);
        }

        // The endless animations rest while another window (your game) is in front, and stop for good when this one closes:
        // WPF would otherwise keep ticking them for as long as Sovereign runs.
        readonly List<Tuple<IAnimatable, DependencyProperty, AnimationTimeline>> endless = new List<Tuple<IAnimatable, DependencyProperty, AnimationTimeline>>();
        bool resting;

        void Endless(IAnimatable target, DependencyProperty dp, AnimationTimeline a)
        {
            endless.Add(Tuple.Create(target, dp, a));
            if (!resting) target.BeginAnimation(dp, a);
        }

        void Rest(bool rest)
        {
            if (Settled) rest = true;
            if (rest == resting) return;
            resting = rest;
            foreach (var t in endless) t.Item1.BeginAnimation(t.Item2, rest ? null : t.Item3);
        }

        /// <summary>It only waits for you now. The light goes on for a while, then stops at the end of a pass: left open, the window costs nothing.</summary>
        async void Settle()
        {
            await Task.Delay(AliveFor);
            for (int i = 0; i < 80 && !closed && !resting && (double)name.GetValue(NameWave.PhaseProperty) < 0.93; i++) await Task.Delay(50);
            Settled = true;
            Rest(true);
        }
        internal static int AliveFor = 12000;
        public bool Settled { get; private set; }

        // ------------------------------------------------------------ the pieces
        static T At<T>(T e, double x, double y) where T : FrameworkElement
        {
            e.HorizontalAlignment = HorizontalAlignment.Left; e.VerticalAlignment = VerticalAlignment.Top;
            e.Margin = new Thickness(x, y, 0, 0);
            return e;
        }

        static T Right<T>(T e, double x, double y) where T : FrameworkElement
        {
            e.HorizontalAlignment = HorizontalAlignment.Right; e.VerticalAlignment = VerticalAlignment.Top;
            e.Margin = new Thickness(0, y, x, 0);
            return e;
        }

        static T Middle<T>(T e, double y) where T : FrameworkElement
        {
            e.HorizontalAlignment = HorizontalAlignment.Center; e.VerticalAlignment = VerticalAlignment.Top;
            e.Margin = new Thickness(0, y, 0, 0);
            return e;
        }

        /// <summary>The crown, with a light that passes over it now and then.</summary>
        Grid Crown(double size)
        {
            var g = new Grid { Width = size, Height = size, IsHitTestVisible = false };
            var i = new Image { Source = Icons.Mark(256) };
            RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
            g.Children.Add(i);
            var by = new TranslateTransform(-1.2, 0);
            var light = new LinearGradientBrush { StartPoint = new Point(0, 0.2), EndPoint = new Point(1, 0.6), RelativeTransform = by };
            light.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.3));
            light.GradientStops.Add(new GradientStop(Color.FromArgb(0xE0, 255, 255, 255), 0.5));
            light.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.7));
            g.Children.Add(new System.Windows.Shapes.Rectangle { Fill = light, OpacityMask = new ImageBrush(i.Source) { Stretch = Stretch.Uniform } });
            var pass = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(3.2), RepeatBehavior = RepeatBehavior.Forever };
            pass.KeyFrames.Add(new LinearDoubleKeyFrame(-1.2, KeyTime.FromPercent(0)));
            pass.KeyFrames.Add(new LinearDoubleKeyFrame(-1.2, KeyTime.FromPercent(0.1)));
            pass.KeyFrames.Add(new LinearDoubleKeyFrame(1.2, KeyTime.FromPercent(0.5)));
            pass.KeyFrames.Add(new LinearDoubleKeyFrame(1.2, KeyTime.FromPercent(1)));
            Timeline.SetDesiredFrameRate(pass, 24);
            Endless(by, TranslateTransform.XProperty, pass);
            return g;
        }

        static Border Sunken(double w, double h)
        {
            return new Border { Width = w, Height = h, Background = Ink.B(Ink.Hex("#0C0C0E")), BorderBrush = Ink.B(Ink.Hex("#2C2C31")), BorderThickness = new Thickness(1) };
        }

        static Style keyStyle, tickStyle;
        static Style KeyStyle
        {
            get
            {
                return keyStyle ?? (keyStyle = Read("<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>"
                    + "<Setter Property='FocusVisualStyle' Value='{x:Null}'/><Setter Property='BorderBrush' Value='#39393F'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>"
                    + "<Border x:Name='edge' BorderThickness='1' BorderBrush='{TemplateBinding BorderBrush}' SnapsToDevicePixels='True'><Border.Background><LinearGradientBrush StartPoint='0,0' EndPoint='0,1'><GradientStop Color='#2A2A2E' Offset='0'/><GradientStop Color='#1C1C1F' Offset='1'/></LinearGradientBrush></Border.Background>"
                    + "<Grid><Border x:Name='light' Background='#FFFFFF' Opacity='0'/><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Grid></Border>"
                    + "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='edge' Property='BorderBrush' Value='#9A9AA1'/><Setter TargetName='light' Property='Opacity' Value='0.05'/></Trigger>"
                    + "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='edge' Property='BorderBrush' Value='#9A9AA1'/></Trigger>"
                    + "<Trigger Property='IsPressed' Value='True'><Setter TargetName='light' Property='Opacity' Value='0.13'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>"));
            }
        }
        static Style TickStyle
        {
            get
            {
                return tickStyle ?? (tickStyle = Read("<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ToggleButton'>"
                    + "<Setter Property='FocusVisualStyle' Value='{x:Null}'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToggleButton'>"
                    + "<StackPanel Orientation='Horizontal' Background='Transparent'><Border x:Name='edge' Width='11' Height='11' BorderThickness='1' BorderBrush='#4A4A51' Background='#0C0C0E' VerticalAlignment='Center' SnapsToDevicePixels='True'><Border x:Name='tick' Margin='2' Background='{DynamicResource Tint}' Visibility='Collapsed'/></Border>"
                    + "<ContentPresenter Margin='7,0,0,0' VerticalAlignment='Center'/></StackPanel>"
                    + "<ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='tick' Property='Visibility' Value='Visible'/></Trigger>"
                    + "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='edge' Property='BorderBrush' Value='#9A9AA1'/></Trigger>"
                    + "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='edge' Property='BorderBrush' Value='#9A9AA1'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>"));
            }
        }
        static Style Read(string xaml) { return (Style)XamlReader.Parse(xaml); }

        static Button MakeKey(string text, double w, Action click)
        {
            var b = new Button { Style = KeyStyle, Width = w, Height = 24, Cursor = Cursors.Hand, Content = new SharpText(text, 11, false, Bright) };
            AutomationProperties.SetName(b, text);
            b.Click += (s, e) => click();
            return b;
        }

        /// <summary>One of the two apps, as a key with its sign in front.</summary>
        Button AppKey(FrameworkElement sign, string text, string about, string opens)
        {
            var b = MakeKey(text, Half, () => Pick(opens));
            b.Height = 30; b.ToolTip = about;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            sign.VerticalAlignment = VerticalAlignment.Center; sign.Margin = new Thickness(0, 0, 6, 0); sign.IsHitTestVisible = false;
            row.Children.Add(sign);
            row.Children.Add(new SharpText(text, 11, true, Bright) { VerticalAlignment = VerticalAlignment.Center });
            b.Content = row;
            return b;
        }

        // ------------------------------------------------------------ starting up
        void BuildLoading()
        {
            loading.Children.Add(At(Crown(34), Pad - 1, 22));
            loading.Children.Add(At(heading = new SharpText("starting up", 11, true, Bright), Pad + 43, 25));
            loading.Children.Add(At(under = new SharpText("build " + Core.Version, 11, false, Faint), Pad + 43, 40));
            var x = new Button { Style = UI.S("BareBtn"), Width = 18, Height = 18, Content = new SharpText("x", 11, false, Faint), ToolTip = "Close (Sovereign keeps running in the tray)" };
            AutomationProperties.SetName(x, "Close");
            x.Click += (s, e) => Close();
            loading.Children.Add(Right(x, Pad - 5, 20));
            var gear = UI.Glyph("\uE713", 11);
            gear.Foreground = Plain;
            Gear = new Button { Style = UI.S("BareBtn"), Width = 18, Height = 18, Content = gear, ToolTip = "Settings", Visibility = Visibility.Collapsed };
            AutomationProperties.SetName(Gear, "Settings");
            Gear.Click += (s, e) => ShowSettings(!InSettings);
            loading.Children.Add(Right(Gear, Pad + 15, 20));
            loading.Children.Add(At(topLine = new Border { Width = BarW, Height = 1, IsHitTestVisible = false }, Pad, 62));

            work.Children.Add(At(status = new SharpText("starting", 11, false, Plain) { MaxWidth = BarW - 44 }, Pad, 69));
            work.Children.Add(Right(percent = new SharpText("0%", 11, false, Plain), Pad, 69));
            var track = Sunken(BarW, 7);
            track.Child = fill = new Border { Width = 0, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(1) };
            track.IsHitTestVisible = false;
            work.Children.Add(At(track, Pad, 87));

            // what each step found; the last one stands out
            var well = Sunken(BarW, 52);
            log.VerticalAlignment = VerticalAlignment.Bottom;
            well.Child = log;
            well.ClipToBounds = true; well.IsHitTestVisible = false;
            work.Children.Add(At(well, Pad, 101));

            var crown = new Image { Source = Icons.Mark(256), Width = 18, Height = 18 };
            RenderOptions.SetBitmapScalingMode(crown, BitmapScalingMode.HighQuality);
            var mouse = UI.Glyph("\uE962", 13);
            mouse.Foreground = Bright;
            SovereignKey = AppKey(crown, "sovereign", "Clips, overlays and music", null);
            EnhancementsKey = AppKey(mouse, "enhancements", "Mouse, keyboard, macros and microphone", MainWindow.TweaksApp);
            picks.Children.Add(At(SovereignKey, Pad, 161));
            picks.Children.Add(Right(EnhancementsKey, Pad, 161));
            var adminIcon = UI.Glyph("\uE7EF", 10); adminIcon.Foreground = Faint;
            var adminBtn = new Button { Style = UI.S("BareBtn"), Width = 18, Height = 18, Content = adminIcon, Cursor = Cursors.Hand, ToolTip = "admin", Opacity = 0.5 };
            adminBtn.MouseEnter += (s3, e3) => adminBtn.Opacity = 1;
            adminBtn.MouseLeave += (s3, e3) => adminBtn.Opacity = 0.5;
            adminBtn.Click += (s3, e3) => ShowAdmin(!InAdmin);
            adminBtn.Visibility = Visibility.Collapsed;
            picks.Children.Add(At(adminBtn, Pad, 195));
            Loaded += (s2, e2) => { if (core.S.ProfileName == "tomb") adminBtn.Visibility = Visibility.Visible; };
            work.Children.Add(picks);
            loading.Children.Add(work);
            loading.Children.Add(options);
        }

        void ShowPicks(bool on)
        {
            picks.Visibility = Gear.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            Grow(on ? PickH : LoadH);
        }

        /// <summary>The line on top says where you are.</summary>
        void TopLine()
        {
            heading.Text = InAbout ? "about" : InSettings ? "settings" : !ready ? "starting up" : trouble.Length > 0 ? "something went wrong" : "ready";
        }

        // ------------------------------------------------------------ settings
        /// <summary>The gear: your settings instead of what's loading, which goes on behind them. An app you already picked waits
        /// until you're done here.</summary>
        void ShowSettings(bool on)
        {
            if (finishing || on == InSettings) return;
            InSettings = on;
            InAbout = false;
            if (on) BuildOptions();
            work.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            options.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            TopLine();
            if (!on && ready && picked) { Finish(); return; }
            if (!signingIn) Grow(on ? OptionsH : picks.IsVisible || Gear.Visibility == Visibility.Visible ? PickH : LoadH);
        }

        void BuildOptions()
        {
            var S = core.S;
            options.Children.Clear();
            Pair(70, "language", Lang.All.Select(l => new[] { l[0], l[1].ToLowerInvariant() }).ToList(), S.Language, v => { S.Language = v; Restyle(); });
            Pair(92, "menu scale", Zoom.MenuItems(S.MenuScale).Select(i => new[] { i[0], i[1].ToLowerInvariant() }).ToList(), S.MenuScale.ToString(), v => { S.MenuScale = int.Parse(v); Restyle(); });
            Pair(114, "windows scale", Zoom.SmallItems(S.WindowScale), S.WindowScale.ToString(), v => { S.WindowScale = int.Parse(v); Restyle(); });
            Pair(136, "style", new List<string[]> { new[] { "dark", "dark" }, new[] { "light", "light" }, new[] { "system", "match windows" } }, S.Theme, v => { S.Theme = v; Restyle(); });
            Colours(158);
            Pair(180, "open first", MainWindow.OpenItems.Select(i => new[] { i[0], i[1].ToLowerInvariant() }).ToList(), S.OpenFirst, v =>
            {
                S.OpenFirst = v;
                if (picked && !byItself) return;     // you already clicked one
                if (Asks) { picked = byItself = false; Mark(); } else Choose();
            });

            double second = Pad + Half + 8;
            Switch(Pad, 207, "welcome voice", S.WelcomeVoice, v => S.WelcomeVoice = v);
            Switch(second, 207, "start with windows", S.StartWithWindows, v => S.StartWithWindows = v);
            Switch(Pad, 226, "remember me", S.RememberMe, v => S.RememberMe = v);
            Switch(second, 226, "automatic updates", S.AutoUpdate, v => S.AutoUpdate = v);

            options.Children.Add(At(MakeKey("back", Half, () => ShowSettings(false)), Pad, 249));
            options.Children.Add(Right(AboutKey = MakeKey("about", Half, () => ShowAbout(true)), Pad, 249));
        }

        /// <summary>The app's colour: a few to pick from, and the last one is any you like.</summary>
        void Colours(double y)
        {
            var S = core.S;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Height = 18 };
            var all = new List<Tuple<Button, Border, string>>();
            Border any = null;
            Action show = () =>
            {
                bool listed = all.Any(x => x.Item3 == S.StyleColour);
                foreach (var x in all) x.Item2.BorderBrush = (x.Item3 ?? (listed ? "-" : S.StyleColour)) == S.StyleColour ? Bright : Brushes.Transparent;
                ((Border)any.Child).Background = listed ? Ink.B(Ink.Hex("#1C1C1F")) : Ink.B(Ink.Hex(S.StyleColour));
            };
            Action<string> use = hex => { S.StyleColour = hex == "#FFFFFF" ? "" : hex; Restyle(); show(); };
            foreach (var p in MainWindow.StyleColours.Concat(new[] { new[] { null, "Any colour" } }))
            {
                string hex = p[0];
                var inside = new Border { Margin = new Thickness(1), BorderThickness = new Thickness(1), BorderBrush = Ink.B(Ink.Hex("#070708")), Background = Ink.B(Ink.Hex(string.IsNullOrEmpty(hex) ? "#F2F2F4" : hex)) };
                var edge = new Border { Width = 15, Height = 15, BorderThickness = new Thickness(1), Child = inside };
                if (hex == null) { any = edge; inside.Child = new SharpText("+", 9, false, Bright) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; }
                var b = new Button { Style = UI.S("BareBtn"), Width = 15, Height = 15, Content = edge, ToolTip = p[1], Cursor = Cursors.Hand, Margin = new Thickness(row.Children.Count == 0 ? 0 : 4, 0, 0, 0) };
                AutomationProperties.SetName(b, p[1]);
                if (hex != null) b.Click += (s, e) => use(hex);
                else
                {
                    Popup open = null;
                    b.Click += (s, e) =>
                    {
                        if (open != null && open.IsOpen) { ColorPick.Close(open); return; }
                        open = ColorPick.Open(b, S.StyleColour.Length > 0 ? S.StyleColour : "#FFFFFF", null, use, null);
                    };
                }
                all.Add(Tuple.Create(b, edge, hex));
                row.Children.Add(b);
            }
            show();
            options.Children.Add(At(new SharpText("colour", 11, false, Plain), Pad, y + 2));
            options.Children.Add(Right(row, Pad, y));
        }

        // ------------------------------------------------------------ about
        void ShowAbout(bool on)
        {
            InAbout = on;
            TopLine();
            if (!on) { BuildOptions(); return; }
            var S = core.S;
            var last = News.All[0];
            options.Children.Clear();
            options.Children.Add(At(new SharpText("what's new in " + last.Number, 11, false, Plain), Pad, 69));
            options.Children.Add(Right(new SharpText(last.Date.ToLowerInvariant(), 11, false, Faint), Pad, 69));
            var well = Sunken(BarW, 134);
            var list = new StackPanel { Margin = new Thickness(5, 3, 5, 3) };
            foreach (var l in last.Lines)
            {
                var line = new Grid { Margin = new Thickness(0, 1, 0, 1) };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
                line.ColumnDefinitions.Add(new ColumnDefinition());
                line.Children.Add(new SharpText(l[0].ToLowerInvariant(), 11, false, Faint) { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
                var what = new SharpText(l[1], 11, false, Bright) { Lines = 3, MaxWidth = BarW - 68, HorizontalAlignment = HorizontalAlignment.Left };
                Grid.SetColumn(what, 1);
                line.Children.Add(what);
                list.Children.Add(line);
            }
            well.Child = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            options.Children.Add(At(well, Pad, 87));
            var up = core.Updates;
            var state = new SharpText(up == null ? "up to date" : up.State.ToLowerInvariant(), 11, false, Faint) { MaxWidth = BarW };
            options.Children.Add(At(state, Pad, 227));
            options.Children.Add(At(MakeKey("back", Half, () => ShowAbout(false)), Pad, 249));
            options.Children.Add(Right(MakeKey("check for updates", Half, () =>
            {
                if (up == null) return;
                Action follow = null;
                follow = () => Dispatcher.BeginInvoke(new Action(() => { state.Text = up.State.ToLowerInvariant(); if (closed || !InAbout) up.Changed -= follow; }));
                up.Changed += follow;
                up.CheckNow();
            }), Pad, 249));
        }

        void Switch(double x, double y, string text, bool on, Action<bool> set)
        {
            var t = new ToggleButton { Style = TickStyle, IsChecked = on, Cursor = Cursors.Hand, Content = new SharpText(text, 11, false, Plain) };
            AutomationProperties.SetName(t, text);
            t.Click += (s, e) => { set(t.IsChecked == true); core.Changed(); };
            options.Children.Add(At(t, x, y));
        }

        /// <summary>A setting with a few values: one down, one up.</summary>
        void Pair(double y, string text, List<string[]> values, string now, Action<string> set)
        {
            const double room = 146;
            int at = Math.Max(0, values.FindIndex(v => v[0] == now));
            var shown = new SharpText(values[at][1], 11, false, Bright) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Button less = null, more = null;
            Action ends = () => { foreach (var b in new[] { less, more }) { b.IsEnabled = b == less ? at > 0 : at < values.Count - 1; b.Opacity = b.IsEnabled ? 1 : 0.35; } };
            Action<int> go = by =>
            {
                int to = at + by;
                if (to < 0 || to >= values.Count) return;
                at = to;
                shown.Text = values[at][1];
                set(values[at][0]);
                core.Changed();
                ends();
            };
            less = MakeKey("<", 18, () => go(-1)); more = MakeKey(">", 18, () => go(1));
            less.Height = more.Height = 18;
            AutomationProperties.SetName(less, text + ", less"); AutomationProperties.SetName(more, text + ", more");
            less.HorizontalAlignment = HorizontalAlignment.Left; more.HorizontalAlignment = HorizontalAlignment.Right;
            var pair = new Grid { Width = room, Height = 18 };
            pair.Children.Add(less); pair.Children.Add(shown); pair.Children.Add(more);
            ends();
            options.Children.Add(At(new SharpText(text, 11, false, Plain), Pad, y + 2));
            options.Children.Add(Right(pair, Pad, y));
        }

        void Grow(double h)
        {
            if (!IsLoaded) { box.BeginAnimation(HeightProperty, null); box.Height = h; return; }
            box.BeginAnimation(HeightProperty, new DoubleAnimation(box.ActualHeight, h, Ms(150)) { EasingFunction = Soft });
        }

        /// <summary>Clicked while it still loads, it opens as soon as that's done, and you can change your mind.</summary>
        void Pick(string opens)
        {
            if (signingIn || finishing) return;
            page = opens; picked = true; byItself = false;
            Mark();
            if (ready && !InSettings) Finish();
        }

        // ------------------------------------------------------------ one of the two by itself (the setting "open first")
        bool Asks { get { return core.S.OpenFirst == "ask"; } }

        void Choose()
        {
            page = core.S.OpenFirst == "enhancements" ? MainWindow.TweaksApp : null;
            picked = byItself = true;
            Mark();
        }

        /// <summary>A moment in between, so there's time to press the gear or the other one.</summary>
        async void OpenItself()
        {
            Choose();
            await Task.Delay(600);
            if (!closed && picked && byItself && !InSettings) Finish();
        }

        void Mark()
        {
            bool second = page == MainWindow.TweaksApp;
            foreach (var b in new[] { SovereignKey, EnhancementsKey })
                if (picked && (b == EnhancementsKey) == second) b.BorderBrush = lit; else b.ClearValue(BorderBrushProperty);
            under.Text = picked ? "opening " + (second ? "enhancements" : "sovereign") : "build " + Core.Version;
        }

        void Say(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            said.Add(line);
            if (trouble.Length > 0) return;     // what went wrong stays there to read
            log.Children.Clear();
            var last = said.Skip(Math.Max(0, said.Count - 3)).ToList();
            for (int i = 0; i < last.Count; i++)
            {
                bool now = i == last.Count - 1;
                var row = new Border { Height = 16, Background = now ? Ink.B(Ink.Hex("#1E1E21")) : null };
                row.Child = new SharpText("> " + last[i], 11, now, now ? Bright : Faint) { Margin = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = BarW - 14 };
                log.Children.Add(row);
            }
        }

        void Failed(string why)
        {
            if (trouble.Length > 0) return;     // the first one is what matters
            trouble = why;
            log.Children.Clear();
            log.VerticalAlignment = VerticalAlignment.Center;
            log.Children.Add(new SharpText(why, 11, false, Wrong) { Lines = 3, Margin = new Thickness(5, 0, 5, 0), HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = BarW - 14 });
        }

        // ------------------------------------------------------------ loading
        /// <summary>Shows the loading view at a fixed point (used for screenshots).</summary>
        public void ShowLoadingAt(double p, string text)
        {
            foreach (string s in new[] { "recording tools ready", "1 display", "replay is on" }) Say(s);
            SetProgress(p, 1);
            status.Text = text;
        }

        void SetProgress(double p, double ms)
        {
            const double room = BarW - 4;
            double from = double.IsNaN(fill.Width) ? 0 : fill.Width, to = room * Math.Max(0, Math.Min(1, p));
            var a = new DoubleAnimation(to, Ms(ms)) { EasingFunction = Soft };
            Timeline.SetDesiredFrameRate(a, 40);
            // the percentage follows the bar as it moves (an every-frame hook would redraw at the monitor's full rate)
            a.CurrentTimeInvalidated += (s, e) =>
            {
                var clock = s as Clock;
                double part = clock != null && clock.CurrentProgress.HasValue ? clock.CurrentProgress.Value : 1;
                percent.Text = Math.Round((from + (to - from) * Soft.Ease(part)) / room * 100) + "%";
            };
            fill.BeginAnimation(WidthProperty, a);
        }

        /// <summary>Runs the loading steps, then asks who you are if it has to, and waits for you to pick an app. It takes as long
        /// as the steps do, plus just enough to see it.</summary>
        public async void Run(IList<LoadStep> steps, Func<bool> needLogin, Action<string> finished)
        {
            done = finished;
            OnThisThread();
            await Task.Delay(120);
            for (int i = 0; i < steps.Count && !closed; i++)
            {
                status.Text = steps[i].Doing;
                var sw = Stopwatch.StartNew();
                string found = null;
                try { found = await Task.Run(steps[i].Work); }
                catch (Exception ex) { Log.Write("Loader step '" + steps[i].Doing + "': " + ex.Message); if (!closed) Failed(ex.Message); }
                if (closed) return;
                Say(found);
                SetProgress((i + 1) / (double)steps.Count, 140);
                int left = 110 - (int)sw.ElapsedMilliseconds;
                if (left > 0) await Task.Delay(left);
            }
            if (closed) return;
            await Task.Delay(needLogin() ? 120 : 220);
            if (closed) return;
            ready = true;
            loadingDone = true;
            if (needLogin()) { SignIn(); return; }
            if (trouble.Length > 0) { picked = byItself = false; Mark(); }     // so you can read it first
            if (picked && !byItself && !InSettings) { Finish(); return; }
            WaitForYou();
            if (picked && byItself) OpenItself();
        }

        void WaitForYou(bool first = false)
        {
            TopLine();
            status.Text = picked || !Asks && trouble.Length == 0 ? "opening" : "pick one";
            Say((first ? "welcome, " : "welcome back, ") + core.S.ProfileName);
            Settle();
        }

        /// <summary>What comes after an "await" has to run on the window's own thread. Windows Presentation Foundation only sees
        /// to that once the app is running, and the startup window opens a moment before. By then there can be one that sends it to
        /// any thread at all: drawing the icon by the clock leaves that behind (1.7.0 crashed on it), so it isn't enough that there is one.</summary>
        public static void OnThisThread()
        {
            if (!(System.Threading.SynchronizationContext.Current is System.Windows.Threading.DispatcherSynchronizationContext))
                System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
        }

        void Finish()
        {
            if (finishing || closed) return;
            finishing = true;
            To(this, OpacityProperty, 0, 130, () => { if (closed) return; if (done != null) done(page); Close(); });
        }

        // ------------------------------------------------------------ signing in: a name, kept on this PC
        public void ShowLogin(Action<string> finished)
        {
            done = finished;
            ready = true;
            SignIn();
        }

        void SignIn()
        {
            if (signingIn) return;
            signingIn = true;
            picked = byItself = false;
            Mark();
            ShowSettings(false);
            loading.Visibility = Visibility.Collapsed;
            login.Visibility = Visibility.Visible;
            Grow(LoginH);
            To(login, OpacityProperty, 1, 160, null);
            Settle();
            Dispatcher.BeginInvoke(new Action(() => { NameField.Focus(); NameField.CaretIndex = NameField.Text.Length; }), System.Windows.Threading.DispatcherPriority.Input);
        }

        void BuildLogin()
        {
            var S = core.S;
            login.Children.Add(Middle(Crown(48), 20));
            login.Children.Add(Middle(loginSays = new SharpText("sign in to continue", 11, false, Faint), 70));

            // username field
            var field = Sunken(BarW, 28);
            field.Background = Ink.B(Ink.Hex("#19191C"));
            var row = new Grid();
            var face = UI.Glyph("\uE77B", 12); face.Foreground = Plain;
            face.HorizontalAlignment = HorizontalAlignment.Left; face.VerticalAlignment = VerticalAlignment.Center; face.Margin = new Thickness(6, 0, 0, 0);
            row.Children.Add(face);
            NameField = new TextBox
            {
                Text = S.ProfileName, FontSize = 11, FontFamily = SharpText.Font, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Bright, CaretBrush = Bright,
                SelectionBrush = Ink.B(Ink.Hex("#8C8C93")), VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(0), Margin = new Thickness(28, 0, 6, 0), MaxLength = 32, FocusVisualStyle = null
            };
            TextOptions.SetTextFormattingMode(NameField, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(NameField, TextRenderingMode.Aliased);
            AutomationProperties.SetName(NameField, "Username");
            row.Children.Add(NameField);
            field.Child = row;
            login.Children.Add(At(field, Pad, 92));
            Brush calm = field.BorderBrush, lit = Ink.B(Ink.Hex("#9A9AA1"));
            NameField.GotKeyboardFocus += (s, e) => field.BorderBrush = lit;
            NameField.LostKeyboardFocus += (s, e) => field.BorderBrush = calm;

            // password field
            var passBox = Sunken(BarW, 28);
            passBox.Background = Ink.B(Ink.Hex("#19191C"));
            var passRow = new Grid();
            var lockIcon = UI.Glyph("\uE72E", 12); lockIcon.Foreground = Plain;
            lockIcon.HorizontalAlignment = HorizontalAlignment.Left; lockIcon.VerticalAlignment = VerticalAlignment.Center; lockIcon.Margin = new Thickness(6, 0, 0, 0);
            passRow.Children.Add(lockIcon);
            passField = new PasswordBox
            {
                FontSize = 11, FontFamily = SharpText.Font, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Bright, CaretBrush = Bright,
                VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(0), Margin = new Thickness(28, 0, 6, 0), MaxLength = 64, FocusVisualStyle = null
            };
            TextOptions.SetTextFormattingMode(passField, TextFormattingMode.Display);
            AutomationProperties.SetName(passField, "Password");
            passRow.Children.Add(passField);
            passBox.Child = passRow;
            login.Children.Add(At(passBox, Pad, 126));
            Brush passCalm = passBox.BorderBrush;
            passField.GotKeyboardFocus += (s, e) => passBox.BorderBrush = lit;
            passField.LostKeyboardFocus += (s, e) => passBox.BorderBrush = passCalm;

            Remember = new ToggleButton { Style = TickStyle, IsChecked = true, Cursor = Cursors.Hand, Content = new SharpText("remember me", 11, false, Plain), ToolTip = "Stay signed in" };
            AutomationProperties.SetName(Remember, "Remember me");
            login.Children.Add(At(Remember, Pad, 162));

            login.Children.Add(At(Enter = MakeKey("sign in", BarW, Submit), Pad, 188));
            login.Children.Add(Middle(new SharpText("build " + Core.Version, 11, false, Faint), 224));

            NameField.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; passField.Focus(); } };
            passField.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; Submit(); } };
            NameField.TextChanged += (s, e) => { loginSays.Text = "sign in to continue"; loginSays.Colour = Faint; };
            passField.PasswordChanged += (s, e) => { loginSays.Text = "sign in to continue"; loginSays.Colour = Faint; };
        }

        void Submit()
        {
            if (!signingIn) return;
            var S = core.S;
            string n = (NameField.Text ?? "").Trim();
            string pw = passField.Password ?? "";
            if (n.Length == 0)
            {
                loginSays.Text = "type a username first";
                loginSays.Colour = Wrong;
                Shake();
                NameField.Focus();
                return;
            }
            if (pw.Length == 0)
            {
                loginSays.Text = "type your password";
                loginSays.Colour = Wrong;
                Shake();
                passField.Focus();
                return;
            }
            loginSays.Text = "signing in\u2026";
            loginSays.Colour = Faint;
            Enter.IsEnabled = false;
            System.Threading.Tasks.Task.Run(() =>
            {
                var result = Auth.Login(n, pw);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    Enter.IsEnabled = true;
                    if (!result.Ok)
                    {
                        loginSays.Text = result.Error ?? "sign in failed";
                        loginSays.Colour = Wrong;
                        Shake();
                        return;
                    }
                    S.ProfileName = n; S.RememberMe = Remember.IsChecked == true; S.SignedIn = true;
                    S.Save();
                    Log.Write("Authenticated as " + Auth.Username);
                    signingIn = false;
                    login.Visibility = Visibility.Collapsed;
                    loading.Visibility = Visibility.Visible;
                    if (loadingDone)
                    {
                        ready = true;
                        fill.BeginAnimation(WidthProperty, null);
                        fill.Width = BarW - 4;
                        percent.Text = "100%";
                        ShowPicks(true);
                        WaitForYou(false);
                        if (!Asks && trouble.Length == 0) OpenItself();
                    }
                    else
                    {
                        Grow(LoadH);
                    }
                }));
            });
        }

        void Shake()
        {
            var k = new DoubleAnimationUsingKeyFrames();
            int[] xs = { 0, -6, 5, -4, 3, 0 };
            for (int i = 0; i < xs.Length; i++) k.KeyFrames.Add(new LinearDoubleKeyFrame(xs[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * 45))));
            nudge.BeginAnimation(TranslateTransform.XProperty, k);
        }
    }

    /// <summary>Small sharp letters with a dark edge round them, so they read on anything.</summary>
    class SharpText : FrameworkElement
    {
        public static readonly FontFamily Font = new FontFamily("Tahoma, Segoe UI"), Heavy = new FontFamily("Verdana, Segoe UI");
        static readonly Brush Edge = Ink.B(Ink.Hex("#070708"));
        readonly double size;
        readonly bool bold;
        string text;
        Brush colour;
        FormattedText main, dark;

        public SharpText(string text, double size, bool bold, Brush colour)
        {
            this.text = text; this.size = size; this.bold = bold; this.colour = colour;
            IsHitTestVisible = false;
            SnapsToDevicePixels = true;
            Sharpen(this);
        }

        public static void Sharpen(DependencyObject o)
        {
            TextOptions.SetTextFormattingMode(o, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(o, TextRenderingMode.Aliased);
        }

        public static FormattedText Make(string text, double size, bool bold, Brush colour)
        {
            return new FormattedText(text ?? "", CultureInfo.CurrentUICulture, Lang.FromRight(text ?? "") ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
                new Typeface(bold ? Heavy : Font, FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), size, colour, null, TextFormattingMode.Display);
        }

        /// <summary>The size of the small windows. Letters are made at their real size, not stretched: that keeps them sharp.</summary>
        public static double Grow = 1;
        double k = 1;

        public int Lines = 1;
        public bool Cut { get { return main != null && Lines == 1 && main.MaxTextWidth > 0; } }
        public void Again() { main = null; InvalidateMeasure(); InvalidateVisual(); }
        public string Text { get { return text; } set { if (text == value) return; text = value; main = null; InvalidateMeasure(); InvalidateVisual(); } }
        public Brush Colour { get { return colour; } set { if (colour == value) return; colour = value; main = null; InvalidateVisual(); } }

        void Ready(double room)
        {
            k = Grow;
            string shown = Lang.T(text);
            if (shown != null && shown.StartsWith("> ")) shown = "> " + Lang.T(shown.Substring(2));
            main = Make(shown, size * k, bold, colour);
            dark = Make(shown, size * k, bold, Edge);
            foreach (var t in new[] { main, dark })
            {
                t.MaxLineCount = Lines;
                t.Trimming = TextTrimming.CharacterEllipsis;
                if (!double.IsInfinity(room) && t.WidthIncludingTrailingWhitespace > (room - 2) * k) t.MaxTextWidth = Math.Max(1, (room - 2) * k);
            }
        }

        protected override Size MeasureOverride(Size room)
        {
            Ready(Math.Min(room.Width, MaxWidth));
            return new Size(Math.Ceiling(main.WidthIncludingTrailingWhitespace / k) + 2, Math.Ceiling(main.Height / k) + 2);
        }

        protected override void OnRender(DrawingContext d)
        {
            if (main == null) Ready(Math.Max(ActualWidth, 2));
            if (k != 1) d.PushTransform(new ScaleTransform(1 / k, 1 / k));
            double one = Math.Max(1, Math.Floor(k)), at = Math.Round(k), x = at;
            if (main.FlowDirection == FlowDirection.RightToLeft) x += Math.Ceiling(main.WidthIncludingTrailingWhitespace);     // drawn from there to the left
            foreach (var p in new[] { new Point(x - one, at), new Point(x + one, at), new Point(x, at - one), new Point(x, at + one) }) d.DrawText(dark, p);
            d.DrawText(main, new Point(x, at));
            if (k != 1) d.Pop();
        }
    }

    /// <summary>The box: a thin double edge, with a light line along the top that leaves room for the name.</summary>
    class LoaderFrame : FrameworkElement
    {
        public const double Above = 8;      // the name sticks out over the top line
        public double Gap;
        public Brush Line;
        static readonly Brush Black = Ink.B(Ink.Hex("#060607")), Outer = Ink.B(Ink.Hex("#333338")), Band = Ink.B(Ink.Hex("#19191C")), Inner = Ink.B(Ink.Hex("#2A2A2F"));
        static readonly Brush Body = MakeBody();

        static Brush MakeBody() { var b = new LinearGradientBrush(Ink.Hex("#18181B"), Ink.Hex("#101012"), 90); b.Freeze(); return b; }

        public LoaderFrame() { RenderOptions.SetEdgeMode(this, EdgeMode.Aliased); SnapsToDevicePixels = true; }

        protected override void OnRender(DrawingContext d)
        {
            double w = ActualWidth, h = Math.Round(ActualHeight) - Above;
            Action<Brush, double> fill = (b, by) => { if (w > by * 2 && h > by * 2) d.DrawRectangle(b, null, new Rect(by, Above + by, w - by * 2, h - by * 2)); };
            fill(Black, 0); fill(Outer, 1); fill(Band, 2); fill(Inner, 7); fill(Black, 8); fill(Body, 9);
            double side = Math.Round((w - Gap) / 2);
            d.DrawRectangle(Line, null, new Rect(1, Above + 1, side - 1, 2));
            d.DrawRectangle(Line, null, new Rect(w - side, Above + 1, side - 1, 2));
            d.DrawRectangle(Band, null, new Rect(side, Above + 1, w - side * 2, 2));
        }
    }

    /// <summary>Sovereign's name, each letter lifting a little as a light runs through it.</summary>
    class NameWave : FrameworkElement
    {
        public static readonly DependencyProperty PhaseProperty = DependencyProperty.Register("Phase", typeof(double), typeof(NameWave), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        const int Shades = 12;
        readonly string name;
        FormattedText[][] letters;      // every letter in a few shades, the dark edge last
        double[] at;
        double k = 1;
        public double Room { get; private set; }

        public NameWave(string name)
        {
            this.name = name;
            SharpText.Sharpen(this);
            IsHitTestVisible = false;
            Height = 20;
        }

        /// <summary>The letters, from their colour without the light to the one with it.</summary>
        public void Make(Color still, Color light)
        {
            k = SharpText.Grow;
            letters = name.Select(c => Enumerable.Range(0, Shades + 1).Select(i => SharpText.Make(c.ToString(), 12 * k, true, i == Shades ? Ink.B(Ink.Hex("#070708")) : Ink.B(Ink.Mix(still, light, i / (Shades - 1.0))))).ToArray()).ToArray();
            at = new double[letters.Length];
            double x = Math.Round(k);
            for (int i = 0; i < letters.Length; i++) { at[i] = x; x += Math.Round(letters[i][0].WidthIncludingTrailingWhitespace) + Math.Round(k); }
            Room = Math.Ceiling(x / k);
            Width = Room + 1;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext d)
        {
            if (letters == null) return;
            double phase = (double)GetValue(PhaseProperty);
            if (k != 1) d.PushTransform(new ScaleTransform(1 / k, 1 / k));
            for (int i = 0; i < letters.Length; i++)
            {
                double off = phase * 1.9 - 0.45 - i / (double)letters.Length, near = Math.Exp(-off * off * 26);     // 1 where the light is
                var p = new Point(at[i], Math.Round(k) - Math.Round(near * 2 * k));
                foreach (var by in new[] { new Vector(-1, 0), new Vector(1, 0), new Vector(0, -1), new Vector(0, 1) }) d.DrawText(letters[i][Shades], p + by * Math.Max(1, Math.Floor(k)));
                d.DrawText(letters[i][(int)Math.Round((0.35 + 0.65 * near) * (Shades - 1))], p);
            }
            if (k != 1) d.Pop();
        }
    }
}
