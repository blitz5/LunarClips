using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

using Path = System.IO.Path;

namespace Sovereign
{
    /// <summary>A drop-down list that the mouse wheel leaves alone until it's open.</summary>
    class ApoCombo : ComboBox
    {
        public ApoCombo() { SetResourceReference(StyleProperty, typeof(ComboBox)); }
        protected override void OnMouseWheel(MouseWheelEventArgs e) { if (IsDropDownOpen) base.OnMouseWheel(e); }
        public void Put(IEnumerable<string> items, int at) { Items.Clear(); foreach (string s in items) Items.Add(new ComboBoxItem { Content = s }); SelectedIndex = at; }
        public string Word { get { var i = SelectedItem as ComboBoxItem; return i == null ? "" : i.Content as string ?? ""; } }
    }

    /// <summary>One file's tab: its name and a little x.</summary>
    class ApoTabHead : Canvas
    {
        public readonly ApoFile File;
        readonly bool on;
        readonly TextBlock text;
        bool hot, closes;                                 // the mouse is on it; on its x
        readonly double boxAt;
        public Action Pick, Close;
        public ApoTabHead(ApoFile f, bool on, bool star)
        {
            File = f; this.on = on;
            string name = f.Title + (star ? "*" : "");
            text = new TextBlock { Text = Lang.Own(name), FontSize = ApoLook.Size, IsHitTestVisible = false, Foreground = ApoLook.B(on ? "ink" : "dim") };
            SetLeft(text, 12); SetTop(text, 6);
            Children.Add(text);
            boxAt = 12 + Math.Ceiling(ApoLook.Wide(name)) + 7;
            Width = boxAt + 14 + 8; Height = 28;
            Cursor = Cursors.Hand;
            ToolTip = f.At ?? "Not saved yet";
            AutomationProperties.SetName(this, f.Title);
        }
        protected override void OnRender(DrawingContext c)
        {
            c.DrawRoundedRectangle(ApoLook.B(on ? "on" : hot ? "hover" : "field"), new Pen(ApoLook.B(on ? "hotLine" : "soft"), 1), new Rect(0.5, 0.5, Width - 1, Height - 1), 7, 7);
            if (closes) c.DrawRoundedRectangle(ApoLook.B("hover"), null, new Rect(boxAt - 2, 5, 18, 18), 5, 5);
            var pen = new Pen(ApoLook.B(closes ? "ink" : on || hot ? "dim" : "faint"), 1.1);
            double x = boxAt + 7, y = Height / 2;
            c.DrawLine(pen, new Point(x - 3.5, y - 3.5), new Point(x + 3.5, y + 3.5));
            c.DrawLine(pen, new Point(x + 3.5, y - 3.5), new Point(x - 3.5, y + 3.5));
        }
        bool OnX(MouseEventArgs e) { double x = e.GetPosition(this).X; return x >= boxAt - 2 && x <= boxAt + 16; }
        protected override void OnMouseEnter(MouseEventArgs e) { hot = true; InvalidateVisual(); }
        protected override void OnMouseMove(MouseEventArgs e) { if (closes != OnX(e)) { closes = !closes; InvalidateVisual(); } }
        protected override void OnMouseLeave(MouseEventArgs e) { hot = closes = false; InvalidateVisual(); }
        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (e.ChangedButton == MouseButton.Middle) { Close(); return; }
            if (e.ChangedButton != MouseButton.Left) return;
            if (OnX(e)) Close(); else Pick();
        }
    }

    /// <summary>
    /// The Mic sets page: every set as a file, every line of it as a row with its own dials, and a graph of what comes out.
    /// It writes the files Equalizer APO reads. The code and the look are Sovereign's own.
    /// </summary>
    class ApoEditor : Grid
    {
        internal readonly ApoSession S;
        public Action<string, string, string, bool, Action> Ask = (title, text, yes, danger, act) => act();    // a yes or no over the window
        public Action<string, string> Wrong = (title, text) => { };
        public Action Keep = () => { };                   // what's open or how it's laid out changed
        public Action<ItemsControl> SetsMenu, MoreSettings;
        public Action Leave = () => { };
        public string Mic = "";                           // the microphone picked in Sovereign

        readonly StackPanel tabs = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        internal readonly StackPanel list = new StackPanel();
        internal readonly ScrollViewer scroll;
        readonly Canvas over = new Canvas { IsHitTestVisible = false };
        readonly Border dropAt = new Border { Height = 2, CornerRadius = new CornerRadius(1), Visibility = Visibility.Collapsed };
        internal readonly ApoCombo device = new ApoCombo { MinWidth = 90 }, layout = new ApoCombo(), from = new ApoCombo(), channel = new ApoCombo();
        internal readonly Menu menu = new Menu();
        readonly FrameworkElement bar;
        internal CheckBox instant;
        readonly RowDefinition panelRow = new RowDefinition();
        Grid panelHost; FrameworkElement panel; Window floating;
        readonly Border splitter;
        internal ApoPlot plot;
        internal ApoSpin frames;
        internal readonly TextBlock peak = ApoLook.T(""), late = ApoLook.T(""), start = ApoLook.T(""), cpu = ApoLook.T(""), left = new TextBlock { FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly DispatcherTimer save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) }, look = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }, draw = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        internal List<ApoDevice> devices;
        bool filling;

        public ApoEditor(ApoSession session, string mic)
        {
            S = session;
            Mic = mic ?? "";
            ApoLook.Wear(this);
            Background = Brushes.Transparent;             // the window's own glow shows through
            Focusable = true;
            FocusVisualStyle = null;
            foreach (var h in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) RowDefinitions.Add(new RowDefinition { Height = h });
            RowDefinitions[3].MinHeight = 60;
            RowDefinitions.Add(panelRow);

            Put(MenuBar(), 0);
            bar = ToolBar();
            Put(bar, 1);

            var tabScroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = tabs, Focusable = false, Margin = new Thickness(Side, 10, Side, 8) };
            tabScroll.PreviewMouseWheel += (s, e) => { tabScroll.ScrollToHorizontalOffset(tabScroll.HorizontalOffset - e.Delta); e.Handled = true; };
            Put(tabScroll, 2);

            scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Visible, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list, Focusable = false };
            scroll.PreviewMouseWheel += (s, e) =>
            {
                if (Inside<ApoGraph>(e.OriginalSource)) return;
                var c = Above<ComboBox>(e.OriginalSource);
                if (c != null && c.IsDropDownOpen) return;
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset - e.Delta / 120.0 * 60);
                e.Handled = true;
            };
            scroll.ScrollChanged += (s, e) => { if (e.HorizontalChange != 0 || e.ViewportWidthChange != 0) foreach (var r in Rows) r.Pin(); };
            dropAt.Background = ApoLook.B("accent");
            over.Children.Add(dropAt);
            var page = new Grid { ClipToBounds = true, Background = Brushes.Transparent, Margin = new Thickness(Side, 0, Side - 10, 0) };      // the scroll bar stands beside the cards
            page.Children.Add(scroll);
            page.Children.Add(over);
            page.MouseLeftButtonDown += (s, e) => { Focus(); picked.Clear(); Mark(); };
            page.MouseRightButtonUp += (s, e) => { if (!Inside<TextBox>(e.OriginalSource) && S.Now != null) { EditMenu(true); e.Handled = true; } };
            Put(page, 3);

            splitter = Splitter();
            Put(splitter, 4);
            panelHost = new Grid();
            Put(panelHost, 5);
            panel = Analysis();
            panelHost.Children.Add(panel);
            ShowPanel(S.Panel);

            SizeChanged += (s, e) => { if (panelRow.Height.Value > 0) panelRow.Height = new GridLength(High); };
            save.Tick += (s, e) => SaveNow();
            draw.Tick += (s, e) => { draw.Stop(); Draw(); };
            look.Tick += (s, e) => LookOutside();
            Loaded += (s, e) => { look.Start(); LookOutside(); Later(); };
            Unloaded += (s, e) => { if (plugin != null) plugin.Close(); SaveNow(); look.Stop(); if (floating != null) { var w = floating; floating = null; w.Close(); } };
            PreviewKeyDown += (s, e) => { if (plugin != null) { plugin.Front(); e.Handled = true; } };
            PreviewKeyDown += Keys_;
            cover.MouseDown += (s, e) => { e.Handled = true; if (plugin != null) plugin.Front(); };
            SetRowSpan(cover, 6);
            Panel.SetZIndex(cover, 9);
            Children.Add(cover);

            Devices();
            ShowTabs();
            Fill();
        }

        // ---- a plugin's own panel: as long as it's open, it comes first
        readonly Border cover = new Border { Background = Brushes.Transparent, Visibility = Visibility.Collapsed };
        PluginPanel plugin;
        internal void OpenPanel(ApoRow r, string file, string value, Action<string> changed)
        {
            if (plugin != null) { plugin.Front(); return; }
            if (PluginHost.Off) return;
            PluginHost.Forgive(file);
            try { plugin = PluginPanel.Open(Window.GetWindow(this), file, value, S.Auto); }
            catch (Exception ex) { Log.Write("Plugin panel: " + ex.Message); Wrong("The plugin's panel didn't open", ex.Message); return; }
            var me = plugin;
            me.Changed = v => { if (Rows.Contains(r)) changed(v); else me.Close(); };
            me.Auto = on => { S.Auto = on; Keep(); };
            me.Wrong = s => Wrong("The plugin's panel was closed", s);
            me.Ended = () => { plugin = null; cover.Visibility = Visibility.Collapsed; var w = Window.GetWindow(this); if (w != null && IsVisible) w.Activate(); };
            cover.Visibility = Visibility.Visible;
        }

        void Put(UIElement e, int row) { Grid.SetRow(e, row); Children.Add(e); }
        internal const double Side = 13;                           // as far from the edges as the other pages (ShellBar.PageLeft)
        internal static T Above<T>(object from) where T : DependencyObject
        {
            for (var d = from as DependencyObject; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d)) if (d is T) return (T)d;
            return null;
        }
        internal static bool Inside<T>(object from) where T : DependencyObject { return Above<T>(from) != null; }

        // ------------------------------------------------------------ menus
        internal static MenuItem Item(string text, string icon, string keys, Action act, bool can = true)
        {
            var m = new MenuItem { Header = text, InputGestureText = keys ?? "", IsEnabled = can };
            if (icon != null) m.Icon = ApoLook.Icon(icon);
            if (act != null) m.Click += (s, e) => act();
            return m;
        }
        internal static Separator MenuLine() { return new Separator { Style = ApoLook.S("MenuLine") }; }
        static MenuItem Ticked(string text, bool on, Action<bool> act)
        {
            var m = new MenuItem { Header = text, IsCheckable = true, IsChecked = on };
            m.Click += (s, e) => act(m.IsChecked);
            return m;
        }

        readonly StackPanel corner = new StackPanel { Orientation = Orientation.Horizontal };
        /// <summary>A button at the far end of the menu, for something that's waiting to be done.</summary>
        internal void Corner(string text, string tip, Action act)
        {
            var b = new Button { Content = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold }, Background = ApoLook.B("accent"), Foreground = ApoLook.B("accentInk"), Margin = new Thickness(6, 0, 0, 0), ToolTip = tip, Focusable = false };
            AutomationProperties.SetName(b, text);
            b.Click += (s, e) => act();
            corner.Children.Add(b);
        }

        FrameworkElement MenuBar()
        {
            Top("_File", m =>
            {
                m.Items.Add(Item("New", "new", "Ctrl+N", New));
                m.Items.Add(Item("Open", "open", "Ctrl+O", OpenOne));
                m.Items.Add(Item("Save", "save", "Ctrl+S", () => Save(S.Now), S.Now != null));
                m.Items.Add(Item("Save as...", null, null, () => SaveAs(S.Now), S.Now != null));
                m.Items.Add(MenuLine());
                foreach (string r in S.Recent.Where(File.Exists)) { string at = r; m.Items.Add(Item(Short(r).Replace("_", "__"), null, null, () => Open(at))); }
                if (S.Recent.Count > 0) m.Items.Add(MenuLine());
                m.Items.Add(Item("Exit", null, null, () => Leave()));
            });
            Top("_Edit", m => EditItems(m));
            Top("_View", m =>
            {
                m.Items.Add(Ticked("Toolbar", S.Bar, on => { S.Bar = on; bar.Visibility = on ? Visibility.Visible : Visibility.Collapsed; Keep(); }));
                m.Items.Add(Ticked("Analysis panel", S.Panel, ShowPanel));
            });
            Top("S_ettings", m =>
            {
                m.Items.Add(Item("Reset how this page looks", null, null, ResetAll));
                if (MoreSettings != null) MoreSettings(m);
            });
            Top("Se_ts", m => { if (SetsMenu != null) SetsMenu(m); });
            menu.Height = 28;
            menu.HorizontalAlignment = HorizontalAlignment.Left;
            var line = new DockPanel { Margin = new Thickness(Side, 8, Side, 0) };
            DockPanel.SetDock(corner, Dock.Right);
            line.Children.Add(corner);
            line.Children.Add(menu);
            return line;
        }
        void Top(string name, Action<MenuItem> fill)
        {
            var m = new MenuItem { Header = name };
            m.Items.Add(new MenuItem());                  // so that it opens; filled when it does
            m.SubmenuOpened += (s, e) => { if (e.OriginalSource != m) return; m.Items.Clear(); fill(m); };
            m.SubmenuClosed += (s, e) => { if (e.OriginalSource == m && m.Items.Count == 0) m.Items.Add(new MenuItem()); };
            menu.Items.Add(m);
        }
        void EditItems(ItemsControl m)
        {
            bool any = S.Now != null, some = picked.Count > 0;
            m.Items.Add(Item("Undo", "undo", "Ctrl+Z", () => Back(false), any && S.Now.CanUndo));
            m.Items.Add(Item("Redo", "redo", "Ctrl+Y", () => Back(true), any && S.Now.CanRedo));
            m.Items.Add(MenuLine());
            m.Items.Add(Item("Cut", "cut", "Ctrl+X", () => { Copy(); Remove(); }, some));
            m.Items.Add(Item("Copy", "copy", "Ctrl+C", Copy, some));
            m.Items.Add(Item("Paste", "paste", "Ctrl+V", Paste, any && HasText()));
            m.Items.Add(Item("Delete", "delete", "Del", Remove, some));
            m.Items.Add(MenuLine());
            m.Items.Add(Item("Select all", null, "Ctrl+A", All, any));
        }
        // ---- the clipboard; tests have one of their own
        static string board;
        static bool HasText() { if (AppSettings.SaveTo != null) return board != null; try { return Clipboard.ContainsText(); } catch { return true; } }
        static string GetText() { if (AppSettings.SaveTo != null) return board; try { return Clipboard.GetText(); } catch { return null; } }
        static void PutText(string s)
        {
            if (AppSettings.SaveTo != null) { board = s; return; }
            try { Clipboard.SetDataObject(s, true); } catch (Exception ex) { Log.Write("Lines not copied: " + ex.Message); }
        }
        internal ContextMenu PopUp(UIElement at)
        {
            var c = new ContextMenu { PlacementTarget = at, Placement = at == this ? PlacementMode.MousePoint : PlacementMode.Bottom };
            ApoLook.Wear(c);
            c.LayoutTransform = Zoom.Of(this);
            return c;
        }
        void EditMenu(bool open) { var c = PopUp(this); EditItems(c); c.IsOpen = open; }

        /// <summary>The list behind a "+": what can be added, with the line it starts as.</summary>
        internal ContextMenu AddMenu(UIElement at, Action<string> add)
        {
            var c = PopUp(at);
            ItemsControl into = c;
            foreach (string s in Adds)
            {
                string[] p = s.Split('|');
                if (p.Length == 1) { var g = new MenuItem { Header = p[0] }; c.Items.Add(g); into = g; continue; }
                string line = p[1];
                into.Items.Add(Item(p[0], null, null, () => add(line)));
            }
            return c;
        }
        internal static readonly string[] Adds =
        {
            "Comment|# ",
            "Control", "Include (Use configuration file)|Include: ", "Device (Select devices)|Device: all", "Channel (Select channels)|Channel: all", "Stage (Select processing stage)|Stage: post-mix capture",
            "Basic filters", "Preamp (Preamplification)|Preamp: 0 dB", "Delay|Delay: 0 ms", "Copy (Copy between channels)|Copy: ",
            "Parametric filters", "Peaking filter|Filter: ON PK Fc 100 Hz Gain 0 dB Q 10", "Low-pass filter|Filter: ON LP Fc 100 Hz", "High-pass filter|Filter: ON HP Fc 100 Hz", "Band-pass filter|Filter: ON BP Fc 100 Hz Q 10",
            "Low-shelf filter|Filter: ON LS Fc 100 Hz Gain 0 dB", "High-shelf filter|Filter: ON HS Fc 100 Hz Gain 0 dB", "Notch filter|Filter: ON NO Fc 100 Hz", "All-pass filter|Filter: ON AP Fc 100 Hz Q 10",
            "Graphic equalizers", "15-band graphic EQ|GraphicEQ: " + Flat(ApoLine.Bands15), "31-band graphic EQ|GraphicEQ: " + Flat(ApoLine.Bands31), "Graphic EQ with variable bands|GraphicEQ: ",
            "Advanced filters", "Convolution (Convolution with impulse response)|Convolution: ", "Loudness correction|LoudnessCorrection: State 1 ReferenceLevel 0 ReferenceOffset 0 Attenuation 1.0",
            "Plugins", "VST plugin|VSTPlugin: Library "
        };
        static string Flat(string[] bands) { return string.Join("; ", bands.Select(b => b + " 0")); }

        // ------------------------------------------------------------ toolbar
        FrameworkElement ToolBar()
        {
            var g = new Grid { Height = 28, Margin = new Thickness(Side, 10, Side, 0) };
            foreach (var w in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            var left = new StackPanel { Orientation = Orientation.Horizontal };
            left.Children.Add(Tool("new", "New (Ctrl+N)", New));
            left.Children.Add(Tool("open", "Open (Ctrl+O)", OpenOne));
            left.Children.Add(Tool("save", "Save (Ctrl+S)", () => Save(S.Now)));
            instant = new CheckBox { Content = "Instant mode", IsChecked = S.Instant, Margin = new Thickness(10, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Changes are saved and heard right away", Focusable = false };
            instant.Click += (s, e) => { S.Instant = instant.IsChecked == true; Keep(); if (S.Instant) foreach (var f in S.Files.Where(x => x.Changed && x.At != null).ToList()) Save(f); ShowTabs(); };
            left.Children.Add(instant);
            g.Children.Add(left);

            var d = new DockPanel { HorizontalAlignment = HorizontalAlignment.Right };
            fitDevice = () =>
            {
                double room = g.ColumnDefinitions[1].ActualWidth - dWide - 14;
                if (room > 40) device.MinWidth = device.MaxWidth = Math.Max(60, Math.Min(deviceWide, Math.Floor(room)));
            };
            var dl = ApoLook.T("Device", "dim"); dWide = Math.Ceiling(ApoLook.Wide("Device")) + 8; dl.Margin = new Thickness(0, 0, 8, 0);
            d.Children.Add(dl);
            device.Margin = new Thickness(0, 0, 14, 0);
            AutomationProperties.SetName(device, "Device");
            d.Children.Add(device);
            Grid.SetColumn(d, 1);
            g.Children.Add(d);
            var cl = ApoLook.T("Channels", "dim"); cl.Margin = new Thickness(0, 0, 8, 0);
            Grid.SetColumn(cl, 2);
            g.Children.Add(cl);
            AutomationProperties.SetName(layout, "Channel configuration");
            Grid.SetColumn(layout, 3);
            g.Children.Add(layout);
            g.SizeChanged += (s, e) => fitDevice();
            d.SizeChanged += (s, e) => fitDevice();
            device.SelectionChanged += (s, e) =>
            {
                if (filling || device.SelectedItem == null) return;
                S.Device = (string)((ComboBoxItem)device.SelectedItem).Tag;
                S.Layout = 0;
                Layouts(); Keep(); Fill(); Later();
            };
            layout.SelectionChanged += (s, e) => { if (filling || layout.SelectedItem == null) return; S.Layout = (uint)((ComboBoxItem)layout.SelectedItem).Tag; Channels(); Keep(); Fill(); Later(); };
            g.Visibility = S.Bar ? Visibility.Visible : Visibility.Collapsed;
            return g;
        }
        Action fitDevice = () => { };
        double deviceWide = 90, dWide;
        Button Tool(string icon, string tip, Action act)
        {
            var b = new Button { Content = ApoLook.Icon(icon), Width = 30, Padding = new Thickness(0), Margin = new Thickness(0, 0, 5, 0), ToolTip = tip, Focusable = false };
            AutomationProperties.SetName(b, tip);
            b.Click += (s, e) => act();
            return b;
        }

        // ------------------------------------------------------------ which device, which channels
        /// <summary>The device the graph and the channel names are for.</summary>
        internal ApoDevice Device
        {
            get
            {
                var d = device.SelectedItem as ComboBoxItem;
                string id = d == null ? "" : (string)d.Tag;
                return devices.FirstOrDefault(x => x.Guid == id) ?? (id == "default" ? devices.FirstOrDefault(x => Same(x.Guid, Home)) : null) ?? new ApoDevice { Connection = "Microphone", Name = "", Capture = true };
            }
        }
        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        static string Tail(string id) { int at = (id ?? "").LastIndexOf('{'); return at < 0 ? id ?? "" : id.Substring(at); }
        string Home { get { return ApoDevice.Made != null ? (ApoDevice.Made.Where(d => !d.Capture).Select(d => d.Guid).FirstOrDefault() ?? "") : Tail(AudioDevices.DefaultId(false)); } }

        void Devices()
        {
            filling = true;
            devices = ApoDevice.All();
            device.Items.Clear();
            string home = Home, want = S.Device != "" ? S.Device : Tail(Mic);
            var own = devices.FirstOrDefault(d => Same(d.Guid, home));
            if (own != null) device.Items.Add(new ComboBoxItem { Content = "Default (" + own.Title + ")", Tag = "default" });
            foreach (bool capture in new[] { false, true })
            {
                device.Items.Add(new ComboBoxItem { Content = capture ? "Capture devices:" : "Playback devices:", FontWeight = FontWeights.SemiBold, FontSize = 11.5, IsEnabled = false, Tag = "" });
                foreach (var d in devices.Where(x => x.Capture == capture && x.Has)) device.Items.Add(new ComboBoxItem { Content = d.Title, Tag = d.Guid });
            }
            var all = device.Items.Cast<ComboBoxItem>().ToList();
            deviceWide = Math.Min(347, Math.Ceiling(all.Where(i => i.IsEnabled).Select(i => ApoLook.Wide((string)i.Content)).DefaultIfEmpty(60).Max()) + 36);
            fitDevice();
            device.SelectedItem = all.FirstOrDefault(i => i.IsEnabled && Same((string)i.Tag, want)) ?? all.LastOrDefault(i => i.IsEnabled && devices.Any(d => d.Capture && d.Guid == (string)i.Tag)) ?? all.FirstOrDefault(i => i.IsEnabled);
            filling = false;
            Layouts();
        }
        void Layouts()
        {
            filling = true;
            var d = Device;
            int known = Array.IndexOf(ApoDevice.LayoutMasks, d.Mask);
            layout.Items.Clear();
            layout.Items.Add(new ComboBoxItem { Content = "From device (" + (known >= 0 ? ApoDevice.Layouts[known] : d.Channels + " channels") + ")", Tag = 0u });
            for (int i = 0; i < ApoDevice.Layouts.Length; i++) layout.Items.Add(new ComboBoxItem { Content = ApoDevice.Layouts[i], Tag = ApoDevice.LayoutMasks[i] });
            layout.SelectedIndex = 1 + Array.IndexOf(ApoDevice.LayoutMasks, S.Layout);
            layout.MinWidth = Math.Ceiling(layout.Items.Cast<ComboBoxItem>().Max(i => ApoLook.Wide((string)i.Content))) + 36;
            filling = false;
            Channels();
        }
        internal uint Mask { get { return S.Layout != 0 ? S.Layout : Device.Mask; } }
        internal List<string> ChannelNames { get { return S.Layout != 0 ? ApoDevice.Names(ApoDevice.Bits(S.Layout), S.Layout) : ApoDevice.Names(Device.Channels, Device.Mask); } }
        void Channels()
        {
            filling = true;
            var names = ChannelNames;
            channel.Put(names, Math.Max(0, names.IndexOf(S.Channel)));
            filling = false;
        }

        // ------------------------------------------------------------ files
        internal void ShowTabs()
        {
            tabs.Children.Clear();
            foreach (var one in S.Files)
            {
                var f = one;
                var t = new ApoTabHead(f, f == S.Now, f.Changed && (!S.Instant || f.At == null)) { Margin = new Thickness(0, 0, 5, 0) };
                t.Pick = () => Go(f);
                t.Close = () => Close(f);
                tabs.Children.Add(t);
            }
        }
        internal void Go(ApoFile f)
        {
            if (f == S.Now) return;
            SaveNow();
            S.Now = f;
            picked.Clear(); focus = null;
            ShowTabs(); Fill(); Keep();
            if (S.FromNow) Later();
        }
        internal void Open(string path)
        {
            SaveNow();
            try { S.Open(path); }
            catch (Exception ex) { Wrong("That file didn't open", ex.Message); return; }
            picked.Clear(); focus = null;
            ShowTabs(); Fill(); Keep();
            if (S.FromNow) Later();
        }
        void New() { SaveNow(); S.Fresh(); picked.Clear(); focus = null; ShowTabs(); Fill(); }
        void OpenOne()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Open file", Filter = "Set files (*.txt)|*.txt|All files|*.*", InitialDirectory = S.Now != null && S.Now.At != null ? Path.GetDirectoryName(S.Now.At) : S.Folder, Multiselect = true };
            if (d.ShowDialog(Window.GetWindow(this)) == true) foreach (string f in d.FileNames) Open(f);
        }
        bool Save(ApoFile f)
        {
            if (f == null) return false;
            if (f.At == null) return SaveAs(f);
            string wrong = f.Save();
            if (wrong != null) { Wrong("The set wasn't saved", wrong); return false; }
            ShowTabs();
            Later();
            return true;
        }
        bool SaveAs(ApoFile f)
        {
            if (f == null) return false;
            var d = new Microsoft.Win32.SaveFileDialog { Title = "Save file as", Filter = "Set files (*.txt)|*.txt", DefaultExt = ".txt", AddExtension = true, InitialDirectory = f.At != null ? Path.GetDirectoryName(f.At) : S.Folder, FileName = f.At != null ? f.Title : "" };
            if (d.ShowDialog(Window.GetWindow(this)) != true) return false;
            var other = S.Files.FirstOrDefault(x => x != f && Same(x.At, d.FileName));
            string wrong = f.SaveAs(d.FileName);
            if (wrong != null) { Wrong("The set wasn't saved", wrong); return false; }
            if (other != null) S.Close(other);
            S.Remember(f.At);
            ShowTabs(); Keep(); Later();
            return true;
        }
        internal void Close(ApoFile f)
        {
            SaveNow();
            Action gone = () =>
            {
                bool shown = f == S.Now;
                S.Close(f);
                if (shown) { picked.Clear(); focus = null; Fill(); }
                ShowTabs(); Keep();
                if (S.FromNow) Later();
            };
            if (f.Changed && (f.At != null || f.Lines.Any(l => l.Trim() != ""))) Ask("Close without saving?", f.Title + " has changes that aren't saved.", "Close it", true, gone);
            else gone();
        }
        string Short(string path)
        {
            string home = S.Folder.TrimEnd('\\') + "\\";
            return path.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? path.Substring(home.Length) : path;
        }

        /// <summary>A line changed: remembers the step, and saves it when changes count right away.</summary>
        internal void Touched(object same)
        {
            var f = S.Now;
            f.Step(same);
            if (S.Instant && f.At != null) { saving = f; save.Stop(); save.Start(); }
            else ShowTabs();
        }
        ApoFile saving;
        internal void SaveNow()
        {
            save.Stop();
            var f = saving;
            saving = null;
            if (f != null && f.Changed) Save(f);
        }

        /// <summary>Another program, or a set switched on in Sovereign, wrote one of the open files: show that.</summary>
        internal void LookOutside()
        {
            if (saving != null) return;
            foreach (var f in S.Files.Where(x => !x.Changed).ToList())
                if (f.ChangedOutside())
                    try { f.TakeOver(); if (f == S.Now) Sync(); Later(); }
                    catch (Exception ex) { Log.Write("Set file not read again: " + ex.Message); }
        }

        void ResetAll() { S.Reset(); instant.IsChecked = true; bar.Visibility = Visibility.Visible; frames.Show(S.Frames); from.SelectedIndex = 0; plot.ZoomTo(0, 1, -1, -1); ShowPanel(true); Devices(); ShowTabs(); Fill(); Keep(); Later(); }

        // ------------------------------------------------------------ the lines
        internal readonly HashSet<ApoRow> picked = new HashSet<ApoRow>();
        internal ApoRow focus;
        ApoRow anchor;
        Button addLast;

        internal IEnumerable<ApoRow> Rows { get { return list.Children.OfType<ApoRow>(); } }

        /// <summary>All the lines again, from the top.</summary>
        void Fill()
        {
            list.Children.Clear();
            focus = null;
            addLast = null;
            if (S.Now == null) return;
            addLast = new Button { Content = UI.HStack(ApoLook.Icon("plus", 14), new TextBlock { Text = "Add a line", Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }), Foreground = ApoLook.B("dim"), Focusable = false };
            AutomationProperties.SetName(addLast, "Add a line");
            addLast.Margin = new Thickness(0, 1, 0, 8);
            addLast.HorizontalAlignment = HorizontalAlignment.Left;
            addLast.Click += (s, e) => AddMenu(addLast, line => Insert(S.Now.Lines.Count, new[] { line })).IsOpen = true;
            list.Children.Add(addLast);
            Sync();
            if (focus == null) focus = Rows.FirstOrDefault();
            Mark();
            scroll.ScrollToTop();
        }

        /// <summary>Makes the rows match the file again. Rows that still say the same are kept as they are.</summary>
        internal void Sync()
        {
            var want = S.Now.Lines;
            var have = Rows.ToList();
            int a = 0, b = 0;
            while (a < have.Count && a < want.Count && have[a].Text == want[a]) a++;
            while (b < have.Count - a && b < want.Count - a && have[have.Count - 1 - b].Text == want[want.Count - 1 - b]) b++;
            for (int i = have.Count - b - 1; i >= a; i--) { list.Children.RemoveAt(i); picked.Remove(have[i]); if (focus == have[i]) focus = null; }
            for (int i = a; i < want.Count - b; i++) list.Children.Insert(i, new ApoRow(this, i, want[i]));
            int n = 0;
            foreach (var r in Rows) r.At = n++;
            if (focus == null && n > 0) focus = (ApoRow)list.Children[Math.Min(a, n - 1)];
            Mark();
        }
        internal void Mark() { foreach (var r in Rows) r.Look(picked.Contains(r), r == focus); }

        internal void Insert(int at, IEnumerable<string> lines)
        {
            var l = lines.ToList();
            S.Now.Lines.InsertRange(at, l);
            // the row before it may say the same: make room at the right place, so that one keeps its state
            for (int i = 0; i < l.Count; i++) list.Children.Insert(at + i, new ApoRow(this, at + i, l[i]));
            picked.Clear();
            for (int i = 0; i < l.Count; i++) picked.Add((ApoRow)list.Children[at + i]);
            focus = anchor = (ApoRow)list.Children[at];
            Sync();
            Touched(null);
            focus.BringIntoView();
        }
        internal void RemoveRow(ApoRow r) { picked.Clear(); picked.Add(r); Remove(); }
        internal void Remove()
        {
            if (picked.Count == 0) return;
            int first = picked.Min(r => r.At);
            foreach (int i in picked.Select(r => r.At).OrderByDescending(i => i).ToList()) { S.Now.Lines.RemoveAt(i); list.Children.RemoveAt(i); }
            picked.Clear(); focus = null;
            Sync();
            var rows = Rows.ToList();
            focus = anchor = rows.Count == 0 ? null : rows[Math.Min(first, rows.Count - 1)];
            Mark();
            Touched(null);
        }
        void Copy()
        {
            if (picked.Count == 0) return;
            PutText(string.Join("\r\n", picked.OrderBy(r => r.At).Select(r => r.Text)) + "\r\n");
        }
        void Paste()
        {
            string t = GetText();
            if (string.IsNullOrEmpty(t) || S.Now == null) return;
            var l = t.Replace("\r", "").Split('\n').ToList();
            if (l.Count > 1 && l[l.Count - 1] == "") l.RemoveAt(l.Count - 1);
            Insert(picked.Count > 0 ? picked.Max(r => r.At) + 1 : focus != null ? focus.At : S.Now.Lines.Count, l);
        }
        /// <summary>The channels there are at a row: the device's, and the ones "Copy" rows above it have made.</summary>
        internal List<string> ChannelsAt(ApoRow row)
        {
            var l = ChannelNames;
            foreach (string line in S.Now.Lines.Take(Math.Max(0, row.At)))
            {
                if (line.IndexOf("Copy", StringComparison.Ordinal) < 0) continue;
                var c = ApoLine.Of(line);
                if (c.On && c.Command == "Copy") foreach (var m in ApoMix.Of(c.Value)) if (ApoDevice.Find(m.To.ToUpperInvariant(), l) < 0 && !l.Contains(m.To)) l.Add(m.To);
            }
            return l;
        }
        /// <summary>Rows that show the channels draw them again.</summary>
        void FollowAll(ApoRow but) { foreach (var r in Rows) if (r != but && r.Follow != null && (r.Line.Command == "Channel" || r.Line.Command == "Copy")) r.Follow(); }
        void All() { picked.Clear(); foreach (var r in Rows) picked.Add(r); Mark(); Focus(); }
        void Back(bool again)
        {
            if (S.Now == null) return;
            SaveNow();
            if (again) S.Now.Redo(); else S.Now.Undo();
            Sync();
            if (S.Instant && S.Now.At != null) { saving = S.Now; SaveNow(); } else ShowTabs();
        }

        /// <summary>Another text for one line: the same row, or a new one when it's of another kind.</summary>
        internal void Say(ApoRow r, string text, bool rebuild, object same)
        {
            S.Now.Lines[r.At] = text;
            if (!rebuild) r.Text = text;
            else
            {
                var n = new ApoRow(this, r.At, text);
                list.Children.RemoveAt(r.At);      // putting it straight in its place isn't allowed
                list.Children.Insert(r.At, n);
                if (picked.Remove(r)) picked.Add(n);
                if (focus == r) focus = n;
                if (anchor == r) anchor = n;
                Mark();
            }
            if (text.IndexOf("Copy", StringComparison.Ordinal) >= 0) FollowAll(r);
            Touched(same);
        }

        // ---- picking and moving rows with the mouse
        internal void Press(ApoRow r)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            Focus();
            if (shift && anchor != null)
            {
                if (!ctrl) picked.Clear();
                foreach (var x in Rows.Where(x => x.At >= Math.Min(anchor.At, r.At) && x.At <= Math.Max(anchor.At, r.At))) picked.Add(x);
            }
            else if (ctrl) { if (!picked.Remove(r)) picked.Add(r); anchor = r; }
            else { if (!picked.Contains(r)) { picked.Clear(); picked.Add(r); } anchor = r; }
            focus = r;
            Mark();
        }
        int dropTo = -1;
        internal void Dragged(MouseEventArgs e)
        {
            Point p = e.GetPosition(scroll);
            if (p.Y < 20) scroll.ScrollToVerticalOffset(scroll.VerticalOffset - 14);
            else if (p.Y > scroll.ActualHeight - 20) scroll.ScrollToVerticalOffset(scroll.VerticalOffset + 14);
            double y = e.GetPosition(list).Y, at = 0;
            dropTo = 0;
            foreach (var r in Rows) { if (y < at + r.ActualHeight / 2) break; at += r.ActualHeight; dropTo++; }
            dropAt.Width = Math.Max(0, scroll.ViewportWidth);
            Canvas.SetTop(dropAt, Math.Max(0, at - scroll.VerticalOffset - ApoRow.Gap / 2 - 1));      // between two cards
            dropAt.Visibility = Visibility.Visible;
        }
        internal void Dropped(bool yes)
        {
            dropAt.Visibility = Visibility.Collapsed;
            int to = dropTo;
            dropTo = -1;
            if (!yes || to < 0 || picked.Count == 0) return;
            MoveTo(to);
        }
        internal void MoveTo(int to)
        {
            var rows = picked.OrderBy(r => r.At).ToList();
            var text = rows.Select(r => r.Text).ToList();
            if (rows[rows.Count - 1].At - rows[0].At == rows.Count - 1 && to >= rows[0].At && to <= rows[0].At + rows.Count) return;      // where they are already
            int at = to - rows.Count(r => r.At < to);
            foreach (var r in Enumerable.Reverse(rows)) { S.Now.Lines.RemoveAt(r.At); list.Children.RemoveAt(r.At); }
            S.Now.Lines.InsertRange(at, text);
            for (int i = 0; i < rows.Count; i++) list.Children.Insert(at + i, rows[i]);
            Sync();
            Touched(null);
        }

        void Keys_(object sender, KeyEventArgs e)
        {
            bool ctrl = Keyboard.Modifiers == ModifierKeys.Control, typing = Keyboard.FocusedElement is TextBox;
            var k = e.Key;
            if (ctrl && k == Key.S) { typing = false; Focus(); Save(S.Now); }
            else if (ctrl && k == Key.N) New();
            else if (ctrl && k == Key.O) OpenOne();
            else if (ctrl && k == Key.W && S.Now != null) Close(S.Now);
            else if (ctrl && k == Key.Tab && S.Files.Count > 1) Go(S.Files[(S.Files.IndexOf(S.Now) + 1) % S.Files.Count]);
            else if (typing || S.Now == null || e.OriginalSource is ApoDial || Inside<ApoGraph>(e.OriginalSource) || Inside<ComboBox>(e.OriginalSource)) return;
            else if (ctrl && k == Key.Z) Back(false);
            else if (ctrl && k == Key.Y || k == Key.Z && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) Back(true);
            else if (ctrl && k == Key.C) Copy();
            else if (ctrl && k == Key.X) { Copy(); Remove(); }
            else if (ctrl && k == Key.V) Paste();
            else if (ctrl && k == Key.A) All();
            else if (k == Key.Delete && picked.Count > 0) Remove();
            else if ((k == Key.Up || k == Key.Down || k == Key.Home || k == Key.End) && !(Keyboard.FocusedElement is MenuItem))
            {
                var rows = Rows.ToList();
                if (rows.Count == 0) return;
                int at = focus == null ? 0 : k == Key.Home ? 0 : k == Key.End ? rows.Count - 1 : Math.Max(0, Math.Min(rows.Count - 1, focus.At + (k == Key.Up ? -1 : 1)));
                focus = rows[at];
                if (Keyboard.Modifiers != ModifierKeys.Shift) { picked.Clear(); anchor = focus; }
                if (anchor != null) foreach (var x in rows.Where(x => x.At >= Math.Min(anchor.At, at) && x.At <= Math.Max(anchor.At, at))) picked.Add(x);
                Mark();
                focus.BringIntoView();
            }
            else if (k == Key.Space && focus != null && focus.Power != null) focus.Power.Press();
            else if ((k == Key.F2 || k == Key.Enter) && focus != null && !(Keyboard.FocusedElement is ButtonBase)) focus.EditText(true);
            else return;
            e.Handled = true;
        }

        // ------------------------------------------------------------ the graph's panel
        Border Splitter()
        {
            var b = new Border { Height = 11, Background = Brushes.Transparent, Cursor = Cursors.SizeNS, Child = new Border { Width = 34, Height = 3, CornerRadius = new CornerRadius(1.5), Background = ApoLook.B("track"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            b.MouseEnter += (s, e) => ((Border)b.Child).Background = ApoLook.B("dim"); b.MouseLeave += (s, e) => ((Border)b.Child).Background = ApoLook.B("track");
            double from = 0, was = 0;
            b.MouseLeftButtonDown += (s, e) => { from = e.GetPosition(this).Y; was = panelRow.ActualHeight; b.CaptureMouse(); e.Handled = true; };
            b.MouseMove += (s, e) =>
            {
                if (!b.IsMouseCaptured) return;
                S.High = Math.Max(120, Math.Min(900, was + from - e.GetPosition(this).Y));
                panelRow.Height = new GridLength(High);
            };
            b.MouseLeftButtonUp += (s, e) => { b.ReleaseMouseCapture(); Keep(); };
            return b;
        }
        /// <summary>As high as it was pulled, but the lines always keep some room.</summary>
        double High { get { return ActualHeight < 1 ? S.High : Math.Max(120, Math.Min(S.High, ActualHeight - 240)); } }
        internal void ShowPanel(bool on)
        {
            if (!on && floating != null) { var w = floating; floating = null; w.Close(); }
            bool here = on && floating == null;
            splitter.Visibility = here ? Visibility.Visible : Visibility.Collapsed;
            panelHost.Visibility = here ? Visibility.Visible : Visibility.Collapsed;
            panelRow.Height = new GridLength(here ? High : 0);
            if (S.Panel != on) { S.Panel = on; Keep(); if (on) Later(); }
        }

        static void Line(Grid g, string name, FrameworkElement what, double high)
        {
            int row = g.RowDefinitions.Count;
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(high) });
            var t = ApoLook.T(name, "dim");
            Grid.SetRow(t, row); Grid.SetRow(what, row); Grid.SetColumn(what, 1);
            g.Children.Add(t); g.Children.Add(what);
        }

        FrameworkElement Analysis()
        {
            var all = new DockPanel();
            var title = new DockPanel { Height = 22, Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(title, Dock.Top);
            var close = ApoRow.Plain("close", "Close", 24, 22);
            var fly = ApoRow.Plain("float", "Put it in a window of its own", 24, 22);
            DockPanel.SetDock(close, Dock.Right); DockPanel.SetDock(fly, Dock.Right);
            close.Click += (s, e) => ShowPanel(false);
            fly.Click += (s, e) => Float();
            title.Children.Add(close); title.Children.Add(fly);
            title.Children.Add(new TextBlock { Text = "ANALYSIS", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = ApoLook.B("faint"), VerticalAlignment = VerticalAlignment.Center });
            all.Children.Add(title);

            from.Put(new[] { "config.txt", "Current file" }, S.FromNow ? 1 : 0);
            from.SelectionChanged += (s, e) => { S.FromNow = from.SelectedIndex == 1; Keep(); Later(); };
            channel.SelectionChanged += (s, e) => { if (filling || channel.SelectedItem == null) return; S.Channel = channel.Word; Keep(); Later(); };
            frames = new ApoSpin(128, 8388608, 0, "") { Doubles = true, Width = double.NaN };
            frames.Show(S.Frames);
            frames.Turned = v => { S.Frames = (int)v; Keep(); Later(); };
            AutomationProperties.SetName(from, "Start from"); AutomationProperties.SetName(channel, "Channel");

            var side = new Grid { Width = 196, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
            side.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) }); side.ColumnDefinitions.Add(new ColumnDefinition());
            Line(side, "Start from", from, 33);
            Line(side, "Channel", channel, 33);
            Line(side, "Resolution", frames, 33);
            side.RowDefinitions.Add(new RowDefinition { Height = new GridLength(5) });
            Line(side, "Peak gain", peak, 20);
            Line(side, "Latency", late, 20);
            Line(side, "Init. time", start, 20);
            Line(side, "CPU usage", cpu, 20);
            left.Foreground = ApoLook.B("faint");
            // on a low panel the left side scrolls, with no bar in the way
            var sideScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = side, Focusable = false };
            DockPanel.SetDock(sideScroll, Dock.Left);
            all.Children.Add(sideScroll);

            plot = new ApoPlot();
            plot.ZoomTo(S.ZoomX, S.ZoomY, S.AtX, S.AtY);
            plot.Moved = () => { S.ZoomX = plot.Graph.WideZoom; S.ZoomY = plot.Graph.ZoomY; S.AtX = plot.Graph.AtX; S.AtY = plot.Graph.AtY; keepSoon.Stop(); keepSoon.Start(); };
            keepSoon.Tick += (s, e) => { keepSoon.Stop(); Keep(); };
            left.VerticalAlignment = VerticalAlignment.Top; left.HorizontalAlignment = HorizontalAlignment.Right; left.Margin = new Thickness(44, 6, 20, 0); left.IsHitTestVisible = false;
            var g = new Grid();
            g.Children.Add(new Border { Background = ApoLook.B("field"), BorderBrush = ApoLook.B("soft"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Child = plot });
            g.Children.Add(left);
            all.Children.Add(g);
            return new Border { Background = ApoLook.B("card"), BorderBrush = ApoLook.B("glass"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(15, 9, 12, 12), Margin = new Thickness(Side, 0, Side, 12), Child = all };
        }
        readonly DispatcherTimer keepSoon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };

        void Float()
        {
            if (floating != null) { floating.Close(); return; }
            panelHost.Children.Clear();
            var host = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            host.Children.Add(panel);
            var w = new Window { Title = "Analysis panel", Width = 1100, Height = 330, MinWidth = 400, MinHeight = 200, Content = host, Owner = Window.GetWindow(this), ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Icon = Icons.Wpf(32) };
            ApoLook.Wear(w);
            w.Background = ApoLook.B("win");
            w.SourceInitialized += (s, e) => { if (!Themes.Light) Native.DarkTitleBar(new System.Windows.Interop.WindowInteropHelper(w).Handle); };
            w.Closed += (s, e) =>
            {
                floating = null;
                host.Children.Clear();
                if (panel.Parent == null) panelHost.Children.Add(panel);
                ShowPanel(S.Panel);
            };
            floating = w;
            ShowPanel(true);
            w.Show();
        }

        // ------------------------------------------------------------ what comes out
        internal void Later() { if (S.Panel) { draw.Stop(); draw.Start(); } }
        int asked;
        void Draw()
        {
            if (S.Now == null && S.FromNow) return;
            string file = S.FromNow ? S.Now.At : Path.Combine(S.Folder, "config.txt");
            if (file == null) { Show(null); return; }
            int me = ++asked;
            ApoAsk q = new ApoAsk { File = file, Plugins = S.Plugins, Device = Device, Channels = ChannelNames, Channel = channel.Word, Frames = S.Frames };
            PluginHost.Curve(q, a => Dispatcher.BeginInvoke(new Action(() => { if (me == asked) Show(a); })));
        }
        internal void Show(ApoAnswer a)
        {
            bool no = a == null || a.Wrong != null;
            plot.Graph.Show(no ? null : a.Gain, no ? 48000 : a.Rate);
            peak.Text = no ? "" : double.IsInfinity(a.Peak) ? "-inf dB" : a.Peak.ToString("0.0", ApoLine.Inv) + " dB";
            peak.Foreground = ApoLook.B(!no && a.Peak > 0.05 ? "error" : "ink");
            late.Text = no ? "" : (a.Late * 1000.0 / a.Rate).ToString("0.0", ApoLine.Inv) + " ms (" + a.Late + " s.)";
            start.Text = no ? "" : a.Init.ToString("0.0", ApoLine.Inv) + " ms";
            cpu.Text = no ? "" : a.Cpu.ToString("0.0", ApoLine.Inv) + " % (one core)";
            left.Text = a == null ? "" : a.Wrong ?? (a.Left.Count == 0 ? "" : "Not in the graph: " + string.Join(", ", a.Left.Take(4)) + (a.Left.Count > 4 ? " and " + (a.Left.Count - 4) + " more" : ""));
        }
    }
}
