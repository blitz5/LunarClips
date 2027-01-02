using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Sovereign
{
    /// <summary>The gallery of ready-made overlays on the Overlays page, and the settings of one you've added.</summary>
    partial class MainWindow
    {
        internal PresetPicker Picker;   // while the Overlays page shows it

        /// <summary>The gallery for the page being built: the one that's there already, so it keeps its place, or a new one.
        /// It has the looks of one group; without one, those of all of them, to search through.</summary>
        PresetPicker PickerHere(string group, double panel)
        {
            if (Picker != null && (Picker.Light != Themes.Light || Picker.Accent != core.AccentColor)) DropPicker();
            if (Picker == null) Picker = new PresetPicker(this, core, group, panel);
            else { Picker.InPanel(panel); Picker.Pick(group); }
            PresetPicker.TakeOut(Picker.Body);
            PresetPicker.TakeOut(Picker.SearchBox);
            return Picker;
        }

        void DropPicker()
        {
            if (Picker == null) return;
            Picker.Stop();
            Picker = null;
        }

        /// <summary>Copies pictures of mice you pick into Sovereign's mice folder, where each is a preset.</summary>
        internal void AddMicePhotos()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Pick pictures of mice", Filter = "PNG pictures|*.png", Multiselect = true };
            if (dlg.ShowDialog(this) != true) return;
            string problem;
            int n = MicePhotos.Add(dlg.FileNames, out problem);
            if (problem != null) Toast.Show(core, n == 0 ? "Couldn't add that picture" : "Added " + n + ", but not all of them", problem, null, null, true);
            if (Picker != null) Picker.Again();
        }

        internal void OpenMiceFolder()
        {
            try { Directory.CreateDirectory(MicePhotos.Folder); System.Diagnostics.Process.Start("explorer.exe", "\"" + MicePhotos.Folder + "\""); }
            catch (Exception ex) { Toast.Show(core, "Couldn't open the folder", ex.Message, null, null, true); }
        }

        /// <summary>What you can change about a ready-made overlay.</summary>
        void PresetProperties(StackPanel body, string id)
        {
            var ov = core.Overlays;
            var p = Overlays.PresetOf(id);
            var u = ov.UseOf(id);
            if (p == null || u == null) return;
            if (ov.InputProblem.Length > 0)
            {
                var r = UI.Row("Keys and clicks can't be shown", ov.InputProblem, null);
                UI.RowDesc(r).Foreground = UI.B("DangerBrush");
                body.Children.Add(r);
            }
            if (OverlayView == "screen")
                body.Children.Add(UI.Row("Look", "?Sovereign never saves or sends what you type.", UI.Btn("More like it", "Btn", () => OpenKind(p.Group), "\uE8A9")));

            // a change waits for you to stop for a moment, so typing and dragging a colour stay smooth
            Action<PresetUse> pending = null;
            var wait = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
            Action flush = () => { wait.Stop(); var c = pending; pending = null; if (c != null) ov.ChangePreset(id, c); };
            wait.Tick += (s, e) => flush();
            Action<Action<PresetUse>> change = c => { pending = c; if (!wait.IsEnabled) wait.Start(); };
            body.Unloaded += (s, e) => flush();

            if (p.Text != null)
            {
                int words = p.Text.Split(' ').Length;
                var box = new TextBox { Style = UI.S("Input"), Width = 200, Text = u.Text ?? p.Text, MaxLength = PresetUse.MaxText };
                box.TextChanged += (s, e) =>
                {
                    string t = string.Join(" ", box.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
                    change(x => x.Text = t.Length == 0 || t == p.Text ? null : t);
                };
                body.Children.Add(UI.Row("Words", "?Left to right, with a space between", box));
            }
            if (p.KeyCodes.Length > 0)
                body.Children.Add(UI.Row("Keys", "?Click one and press the key you use",
                    new KeyCaps(core, p.KeyCodes, u.Keys, k => ov.ChangePreset(id, x => x.Keys = k))));
            if (p.HasColour && OverlayView == "screen")   // on its own page it's at the top
                body.Children.Add(UI.Row("Colour", null, PresetColour(p, id)));
            if (p.Base != null)
            {
                bool mouse = p.Group == "mice";
                UIElement pick = ColorPick.Button(u.Base.Length > 0 ? u.Base : p.Base, h => change(x => x.Base = h), h => { change(x => x.Base = h); flush(); if (u.Base.Length == 0) OverlaysChanged(); });
                if (u.Base.Length > 0) pick = UI.HStack(pick, UI.Btn("Reset", "GhostBtn", () => { pending = null; ov.ChangePreset(id, x => x.Base = ""); OverlaysChanged(); }, "\uE72C"));
                body.Children.Add(UI.Row(mouse ? "Mouse colour" : "Key colour", null, pick));
            }
            if (p.HasMouse)
            {
                var mice = new List<string[]> { new[] { "", "The one it comes with" } };
                mice.AddRange(Presets.Photos.Select(m => new[] { m.Id, m.Name }));
                mice.AddRange(Presets.Mice.Select(m => new[] { m.Id, m.Name }));
                body.Children.Add(UI.Row("Mouse", null, UI.Combo(mice, u.Mouse, v => ov.ChangePreset(id, x => x.Mouse = v), 220)));
            }
            body.Children.Add(UI.Row("Opacity", null,
                UI.SliderBox(10, 100, u.Opacity, 5, v => Math.Round(v) + " %", v => { ov.SetUse(id, x => x.Opacity = (int)Math.Round(v)); ov.Apply(); }, 160)));
        }
    }

    /// <summary>A row of keys you can swap for your own: click one and press a key. Then it's the next one's turn.</summary>
    class KeyCaps : StackPanel
    {
        readonly Core core;
        readonly int[] its;
        readonly Action<int[]> set;
        readonly List<Border> caps = new List<Border>();
        readonly Button reset;
        int[] now;
        int at = -1;   // the one that's waiting for a key

        public KeyCaps(Core core, int[] its, int[] mine, Action<int[]> set)
        {
            this.core = core; this.its = its; this.set = set;
            now = mine ?? its;
            Orientation = Orientation.Horizontal;
            reset = UI.Btn("Reset", "GhostBtn", () => { Stop(); Use(its); }, "\uE72C");
            reset.VerticalAlignment = VerticalAlignment.Center;
            Children.Add(reset);
            var wrap = new WrapPanel { MaxWidth = 340, Focusable = true, FocusVisualStyle = null, Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < its.Length; i++)
            {
                int n = i;
                var cap = new Border { MinWidth = 34, Height = 32, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(3), CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1.5), Background = UI.B("InputBrush"), Cursor = Cursors.Hand };
                cap.Child = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                cap.MouseLeftButtonDown += (s, e) => { e.Handled = true; at = n; if (!wrap.IsKeyboardFocused) Keyboard.Focus(wrap); Paint(); };
                caps.Add(cap);
                wrap.Children.Add(cap);
            }
            Children.Add(wrap);
            bool held = false;
            wrap.GotKeyboardFocus += (s, e) => { if (!held) { held = true; core.SuspendHotkeys(true); } if (at < 0) at = 0; Paint(); };
            Action let = () => { if (held) { held = false; core.SuspendHotkeys(false); } at = -1; Paint(); };
            wrap.LostKeyboardFocus += (s, e) => let();
            Unloaded += (s, e) => let();
            wrap.PreviewKeyDown += (s, e) =>
            {
                if (at < 0) return;
                e.Handled = true;
                if (e.IsRepeat) return;
                Key k = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
                if (k == Key.Escape) { Stop(); return; }
                Take(KeyInterop.VirtualKeyFromKey(k));
            };
            Paint();
        }

        /// <summary>The key you pressed goes where it's waiting for one.</summary>
        public void Take(int vk)
        {
            if (vk == 0xA0 || vk == 0xA1) vk = 0x10; else if (vk == 0xA2 || vk == 0xA3) vk = 0x11; else if (vk == 0xA4 || vk == 0xA5) vk = 0x12;
            if (at < 0 || vk < 8 || vk > 254) return;
            var next = now.ToArray();
            next[at] = vk;
            at++;
            bool last = at >= its.Length;
            Use(next);
            if (last) Stop();
        }

        /// <summary>For a narrow column: Reset goes under the keys.</summary>
        public void Fit(double wide)
        {
            Orientation = Orientation.Vertical;
            Children.Remove(reset);
            Children.Add(reset);
            reset.HorizontalAlignment = HorizontalAlignment.Left;
            reset.Margin = new Thickness(-10, 4, 0, 0);
            var keys = (WrapPanel)Children[0];
            keys.HorizontalAlignment = HorizontalAlignment.Left;
            keys.MaxWidth = wide + 6;
            keys.Margin = new Thickness(-3, 0, 0, 0);
        }

        public void Pick(int n) { at = n; Paint(); }
        public int Waiting { get { return at; } }
        public string Text { get { return string.Join(" ", caps.Select(c => ((TextBlock)c.Child).Text)); } }

        void Use(int[] k)
        {
            now = k;
            set(k.SequenceEqual(its) ? null : k);
            Paint();
        }

        void Stop() { at = -1; Paint(); Keyboard.ClearFocus(); }

        void Paint()
        {
            for (int i = 0; i < caps.Count; i++)
            {
                var t = (TextBlock)caps[i].Child;
                t.Text = i == at ? "?" : KeysView.NameOf(now[i]);
                if (i == at) { caps[i].SetResourceReference(Border.BorderBrushProperty, "AccentBrush"); t.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush"); }
                else { caps[i].BorderBrush = UI.B("LineBrush"); t.Foreground = UI.B("TextBrush"); }
            }
            reset.Visibility = now.SequenceEqual(its) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>Tiles in even columns that fill the whole width.</summary>
    class FillPanel : Panel
    {
        public double Least = 200, Space = Gap;   // the narrowest a tile gets, and the room between them
        public const double Gap = 8;

        static int Columns(double wide, double least, double gap) { return Math.Max(1, (int)((wide + gap) / (least + gap))); }
        public static double Each(double wide, double least, double gap = Gap) { int n = Columns(wide, least, gap); return Math.Max(40, Math.Floor((wide - gap * (n - 1)) / n)); }

        protected override Size MeasureOverride(Size room)
        {
            double wide = double.IsInfinity(room.Width) ? 860 : room.Width, each = Each(wide, Least, Space);
            foreach (UIElement e in InternalChildren) e.Measure(new Size(each, double.PositiveInfinity));
            return new Size(wide, Lay(wide, false));
        }

        protected override Size ArrangeOverride(Size room) { Lay(room.Width, true); return room; }

        double Lay(double wide, bool put)
        {
            int n = Columns(wide, Least, Space);
            double each = Each(wide, Least, Space), y = 0;
            for (int i = 0; i < InternalChildren.Count; i += n)
            {
                double high = 0;
                for (int j = i; j < Math.Min(i + n, InternalChildren.Count); j++) high = Math.Max(high, InternalChildren[j].DesiredSize.Height);
                if (put) for (int j = i; j < Math.Min(i + n, InternalChildren.Count); j++) InternalChildren[j].Arrange(new Rect((j - i) * (each + Space), y, each, high));
                y += high + Space;
            }
            return y;
        }
    }

    /// <summary>The ready-made looks of one kind, or a search through all of them, on the Overlays page. Each has a picture
    /// that comes alive under the pointer. A click puts one on your screen, another click takes it off.</summary>
    class PresetPicker
    {
        public readonly Grid Body;
        public readonly FrameworkElement SearchBox;
        public readonly bool Light = Themes.Light;
        public readonly Color Accent;
        public string Last;       // the one added last
        public int Shown { get { return tiles.Count; } }
        public int Drawn { get { return tiles.Count(t => t.For == t.W); } }
        public string Group { get; private set; }   // null: it only searches, through all of them

        class Tile { public Preset P; public Border Box, Tick; public Grid Holder; public Image Pic; public double W, H, For; public FrameworkElement Live; }   // For: how wide its picture was made

        readonly MainWindow win;
        readonly Core core;
        readonly Overlays ov;
        readonly List<Tile> tiles = new List<Tile>();
        readonly Dictionary<string, BitmapSource> pictures = new Dictionary<string, BitmapSource>();

        readonly TextBox search;
        readonly StackPanel content = new StackPanel();
        readonly ScrollViewer scroll;
        readonly TextBlock problem;
        readonly DispatcherTimer resized = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(140) };
        double wide = 860;   // the room the tiles have
        readonly DispatcherTimer play = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(30) };
        Tile hot;
        int beat;
        bool stopped, drawing;

        double panelWide;                 // how wide it is among an overlay's settings; 0: it has the page to itself and scrolls
        bool every;                       // all of them there, rather than the first few
        internal static int Few = 6;      // how many it starts with there (0: all of them)

        /// <summary>Among the settings: as wide as they are, without a scroll bar of its own.</summary>
        public void InPanel(double wide)
        {
            if (wide == panelWide) return;
            bool was = panelWide > 0;
            panelWide = wide;
            if (was != wide > 0)
            {
                Body.Children.Remove(scroll);
                Body.Children.Remove(content);
                scroll.Content = null;
                if (wide > 0) { Grid.SetRow(content, 1); Body.Children.Add(content); }
                else { scroll.Content = content; Body.Children.Add(scroll); }
                SearchBox.Width = wide > 0 ? 150 : 180;
            }
            content.Margin = new Thickness(0, 0, 0, wide > 0 ? 0 : 14);
            Cool();
            Fill();
            if (wide > 0) Room(wide);
        }

        public PresetPicker(MainWindow win, Core core, string group, double panel)
        {
            this.win = win; this.core = core;
            Accent = core.AccentColor;
            ov = core.Overlays;
            Group = group;
            if (Presets.ReadPhotos()) ov.Apply();
            again = (s, e) => Again();
            win.Activated += again;   // back from the folder: whatever you put there shows up by itself

            search = new TextBox { Style = UI.S("Input"), Height = 30, FontSize = 12.5 };
            var box = UI.WithPlaceholder(search, "Search these");
            box.Width = 180;
            box.VerticalAlignment = VerticalAlignment.Center;
            SearchBox = box;

            Body = new Grid();
            Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Body.RowDefinitions.Add(new RowDefinition());

            // ---- only there when something's wrong
            problem = UI.T("", "Dim", new Thickness(2, 0, 0, 8));
            problem.FontSize = 12.5;
            problem.TextWrapping = TextWrapping.Wrap;
            problem.Foreground = UI.B("DangerBrush");
            Body.Children.Add(problem);

            // ---- what's in the one you picked
            content.HorizontalAlignment = HorizontalAlignment.Left;
            content.Margin = new Thickness(0, 0, 0, 14);
            content.Width = wide;
            scroll = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            scroll.SizeChanged += (s, e) => Room(scroll.ActualWidth - 14);   // the same room with and without a scroll bar
            Grid.SetRow(scroll, 1);
            Body.Children.Add(scroll);
            play.Tick += (s, e) => Beat();
            resized.Tick += (s, e) => { resized.Stop(); pictures.Clear(); DrawNext(); };
            search.TextChanged += (s, e) => { Fill(); scroll.ScrollToTop(); };
            if (panel > 0) InPanel(panel); else Fill();
        }

        /// <summary>Takes something out of the page it was on, so the next one can have it.</summary>
        public static void TakeOut(FrameworkElement e)
        {
            var p = e.Parent as Panel;
            if (p != null) p.Children.Remove(e);
            var d = e.Parent as Decorator;
            if (d != null) d.Child = null;
        }

        /// <summary>The tiles have this much room now: they fill it at once, and get sharp pictures once it stops changing.</summary>
        void Room(double now)
        {
            if (now < 60 || Math.Abs(now - wide) < 0.5) return;
            wide = now;
            content.Width = wide;
            Cool();
            foreach (var p in content.Children.OfType<FillPanel>()) if (panelWide > 0 && tiles.Count > 0) p.Least = Least(tiles[0].P.Group);
            bool any = false;
            foreach (var t in tiles) { SetSize(t); any |= t.Pic.Source != null; }
            resized.Stop();
            if (any) resized.Start(); else DrawNext();
        }

        public bool Finding { get { return search.Text.Trim().Length > 0; } }
        public void Find(string text) { search.Text = text; }

        public void Pick(string group)
        {
            if (group == Group && !Finding) return;   // it's showing that already
            Group = group;
            every = false;
            if (Finding) search.Text = ""; else { Fill(); scroll.ScrollToTop(); }
        }

        public void Stop() { stopped = true; win.Activated -= again; Cool(); play.Stop(); resized.Stop(); pictures.Clear(); }

        readonly EventHandler again;

        /// <summary>Shows the pictures that are in the mice folder now.</summary>
        public void Again()
        {
            if (stopped || !Presets.ReadPhotos()) return;
            pictures.Clear();
            ov.Apply();
            Fill();
            win.OverlaysChanged();
        }

        /// <summary>Every word has to be somewhere in its name, its group or what it's about.</summary>
        public static bool Matches(Preset p, string text)
        {
            string all = (p.Name + " " + p.Short + " " + p.Words + " " + p.Desc + " " + Presets.Groups.First(g => g[0] == p.Group)[1]).ToLowerInvariant().Replace("color", "colour");
            return text.ToLowerInvariant().Replace("color", "colour").Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries).All(all.Contains);
        }

        void Fill()
        {
            Cool();
            tiles.Clear();
            content.Children.Clear();
            string text = search.Text.Trim();
            int found = 0;
            foreach (var one in Presets.Groups)
            {
                if (Group == null ? text.Length == 0 : one[0] != Group) continue;
                var list = Presets.All.Where(p => p.Group == one[0] && (!p.Old || ov.HasPreset(p.Id)) && (text.Length == 0 || Matches(p, text))).ToList();
                if (list.Count == 0) continue;
                found += list.Count;
                if (Group == null) content.Children.Add(UI.Section(one[1]));
                else if (one[0] == "mice" && text.Length == 0) content.Children.Add(OwnMouse());
                // among the settings it starts with a few: the ones you have, then the first ones
                int all = list.Count;
                if (panelWide > 0 && Group != null && text.Length == 0 && !every && Few > 0 && all > Few)
                {
                    // yours, the one it starts with, your own pictures, and then some of every sort
                    var first = OverlayKind.StartOf(Group);
                    var few = list.Where(p => ov.HasPreset(p.Id)).Concat(list.Where(p => p == first)).Concat(list.Where(p => p.Photo != null))
                        .Concat(Enumerable.Range(0, Few).Select(i => list[i * list.Count / Few])).Concat(list).Distinct().Take(Few).ToList();
                    list = few;
                }
                bool two = text.Length == 0 && list.Any(p => p.Photo != null) && list.Any(p => p.Photo == null);
                foreach (bool photo in new[] { true, false })
                {
                    var part = list.Where(p => p.Photo != null == photo).ToList();
                    if (part.Count == 0) continue;
                    if (two) content.Children.Add(UI.Section(photo ? "Your pictures" : "Drawn by Sovereign"));
                    var wrap = new FillPanel { Least = Least(one[0]) };
                    foreach (var p in part) { var t = Make(p); tiles.Add(t); wrap.Children.Add(t.Box); }
                    content.Children.Add(wrap);
                }
                if (all > list.Count)
                {
                    var more = UI.Btn("All " + all + " looks", "Btn", ShowAll, "\uE70D");
                    more.HorizontalAlignment = HorizontalAlignment.Stretch;
                    more.Margin = new Thickness(0, 0, 0, 8);
                    more.FontSize = 12.5;
                    content.Children.Add(more);
                }
            }
            if (found == 0 && text.Length > 0)
            {
                var none = UI.T(Group == null ? "Nothing found" : "Not here. The search on All overlays looks through every kind.", "Dim", new Thickness(4, 10, 10, 0));
                content.Children.Add(none);
            }
            Sync();
            DrawNext();
        }

        /// <summary>The rest of them too.</summary>
        public void ShowAll() { every = true; Fill(); }

        FrameworkElement OwnMouse()
        {
            if (panelWide > 0)
            {
                var add = UI.Btn("Add pictures", "Btn", win.AddMicePhotos, "\uEB9F");
                add.ToolTip = "Add PNGs of real mice seen from above, and each becomes a look. Their buttons light up when you click.";
                var both = UI.HStack(add, UI.Btn("Open folder", "GhostBtn", win.OpenMiceFolder, "\uE8B7"));
                both.HorizontalAlignment = HorizontalAlignment.Left;
                both.Margin = new Thickness(0, 0, 0, 9);
                return both;
            }
            var row = UI.Row("Pictures of real mice", "?PNGs of mice seen from above",
                UI.HStack(UI.Btn("Add pictures", "Btn", win.AddMicePhotos, "\uEB9F"), UI.Btn("Open folder", "GhostBtn", win.OpenMiceFolder, "\uE8B7")));
            row.Margin = new Thickness(0, 0, 0, 10);
            return row;
        }

        /// <summary>The narrowest a tile gets, and how tall its picture is for each pixel it's wide.</summary>
        static double LeastOf(string group) { return group == "board" ? 290 : group == "mice" ? 112 : group == "clicks" ? 146 : group == "wasd" ? 172 : 206; }
        /// <summary>The same where it is now: two beside each other among the settings, or one whole keyboard.</summary>
        double Least(string group) { return panelWide > 0 && Group != null ? group == "board" ? wide : Math.Floor((wide - FillPanel.Gap) / 2) : LeastOf(group); }
        static double TallOf(string group) { return group == "board" ? 0.36 : group == "mice" ? 1.42 : group == "clicks" ? 0.6 : group == "wasd" ? 0.64 : 0.54; }

        const double Edge = 6, Line = 1.5;

        /// <summary>Makes a tile as big as its column is now.</summary>
        void SetSize(Tile t)
        {
            t.W = FillPanel.Each(wide, Least(t.P.Group)) - (Edge + Line) * 2;
            t.H = Math.Round(t.W * (panelWide > 0 && t.P.Group == "mice" ? 0.95 : TallOf(t.P.Group)));
            t.Holder.Width = t.W;
            t.Holder.Height = t.H;
            t.Holder.Clip = new RectangleGeometry(new Rect(0, 0, t.W, t.H), 8, 8);
        }

        Tile Make(Preset p)
        {
            var t = new Tile { P = p };
            t.Pic = new Image { Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            t.Holder = new Grid { Background = Behind };
            t.Holder.Children.Add(t.Pic);
            SetSize(t);
            t.Tick = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 7, 7, 0), IsHitTestVisible = false };
            t.Tick.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            var mark = UI.Glyph("\uE73E", 12);
            mark.SetResourceReference(TextBlock.ForegroundProperty, "AccentInkBrush");
            mark.HorizontalAlignment = HorizontalAlignment.Center;
            t.Tick.Child = mark;
            var stack = new Grid();
            stack.Children.Add(t.Holder);
            stack.Children.Add(t.Tick);
            var sp = new StackPanel();
            sp.Children.Add(stack);
            sp.Children.Add(new TextBlock { Text = p.Short.Length > 0 && Group != null ? p.Short : p.Name, FontSize = 12, Foreground = UI.B("TextBrush"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(4, 7, 4, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            // a second line where the name alone doesn't say enough: whose mouse it is, and which keys a game's one has
            if (p.Group == "mice")
                sp.Children.Add(new TextBlock { Text = p.Desc.TrimEnd('.'), FontSize = 11, Foreground = UI.B("DimBrush"), HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, Margin = new Thickness(2, 2, 2, 0), TextWrapping = p.Group == "games" ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis });
            t.Box = new Border { Padding = new Thickness(Edge, Edge, Edge, 8), CornerRadius = new CornerRadius(11), Cursor = Cursors.Hand, BorderThickness = new Thickness(Line), Child = sp, ToolTip = p.Name + "\n" + p.Desc + "\nCtrl+click: next to the one you have" };
            t.Box.MouseEnter += (s, e) => Warm(t);
            t.Box.MouseLeave += (s, e) => { if (hot == t) Cool(); Paint(t); };
            t.Box.MouseLeftButtonUp += (s, e) => Toggle(p.Id, (Keyboard.Modifiers & ModifierKeys.Control) != 0);
            Paint(t);
            return t;
        }

        static readonly Brush Behind = Frozen(new LinearGradientBrush(Color.FromRgb(0x62, 0x63, 0x69), Color.FromRgb(0x35, 0x36, 0x3A), 90));
        static Brush Frozen(Brush b) { b.Freeze(); return b; }

        void Paint(Tile t)
        {
            bool on = Showing(t.P.Id);
            t.Tick.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on) { t.Box.SetResourceReference(Border.BorderBrushProperty, "AccentBrush"); t.Box.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush"); }
            else { t.Box.BorderBrush = UI.B("LineBrush"); t.Box.Background = UI.B(hot == t ? "CardHoverBrush" : "CardBrush"); }
        }

        bool Showing(string pid) { return ov.HasPreset(pid) && ov.IsOn(Overlays.PresetPrefix + pid); }

        /// <summary>Puts one on your screen instead of what you have of its kind, ready to move on the preview, or takes it off again.
        /// too: next to what you have.</summary>
        public void Toggle(string pid, bool too = false)
        {
            string id = Overlays.PresetPrefix + pid;
            if (Showing(pid)) { ov.Remove(id); win.OverlaysChanged(); }
            else
            {
                bool had = ov.HasPreset(pid);
                if (!too) ov.PickPreset(pid); else if (had) ov.SetOn(id, true); else ov.AddPreset(pid);
                Last = pid;
                if (win.SelectedSource == id) win.OverlaysChanged(); else win.SelectSource(id);
            }
            Sync();
        }

        /// <summary>The ticks, as they are now.</summary>
        public void Sync()
        {
            foreach (var t in tiles) Paint(t);
            bool bad = ov.Uses.Count > 0 && ov.InputProblem.Length > 0;
            problem.Text = bad ? "Keys and clicks can't be shown: " + ov.InputProblem : "";
            problem.Visibility = bad ? Visibility.Visible : Visibility.Collapsed;
        }

        // ------------------------------------------------------------ the pictures
        static double Trim(FrameworkElement v) { var k = v as KeysView; return k == null ? 0 : Math.Max(0, k.Edge - 14); }

        /// <summary>It in the middle of a tile, as big as fits. The room its glow needs may go past the tile's edge.</summary>
        static Viewbox Fit(FrameworkElement v, Tile t)
        {
            double trim = Trim(v), w = v.Width - trim * 2, h = v.Height - trim * 2, k = Math.Min(Math.Min((t.W - 12) / w, (t.H - 10) / h), t.P.Group == "clicks" ? 1 : 1.2);
            return new Viewbox { Width = v.Width * k, Height = v.Height * k, Child = v, Margin = new Thickness((t.W - v.Width * k) / 2, (t.H - v.Height * k) / 2, -900, -900), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
        }

        PresetUse UseOf(Tile t) { return ov.UseOf(Overlays.PresetPrefix + t.P.Id); }

        /// <summary>One picture at a time, whenever there's nothing else to do, so the page opens at once and stays quick.</summary>
        void DrawNext()
        {
            if (drawing || stopped) return;
            drawing = true;
            Body.Dispatcher.BeginInvoke(new Action(() =>
            {
                drawing = false;
                if (stopped) return;
                var t = tiles.FirstOrDefault(x => x.For != x.W);
                if (t == null) return;
                t.Pic.Source = Picture(t);
                t.For = t.W;
                DrawNext();
            }), DispatcherPriority.Background);
        }

        BitmapSource Picture(Tile t)
        {
            BitmapSource had;
            if (pictures.TryGetValue(t.P.Id, out had)) return had;
            double scale = Math.Max(1, OverlayScreen.Scale);
            var host = new Canvas { Width = t.W, Height = t.H };
            var v = t.P.Build(null, core.AccentColor, true);
            // a key and a click held down, so you see what it does and in which colour
            var keys = v as KeysView;
            if (keys != null)
            {
                int first = new[] { 0x57, 0x44, 0x5A, 0x26, 0x35, 0x65, 0x20 }.FirstOrDefault(keys.Keys.Contains);
                if (first != 0) keys.Press(first, true);
                keys.Button(0, true);
            }
            host.Children.Add(Fit(v, t));
            host.Measure(new Size(t.W, t.H));
            host.Arrange(new Rect(0, 0, t.W, t.H));
            host.UpdateLayout();
            var rtb = new RenderTargetBitmap((int)Math.Ceiling(t.W * scale), (int)Math.Ceiling(t.H * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            rtb.Render(host);
            rtb.Freeze();
            pictures[t.P.Id] = rtb;
            return rtb;
        }

        // ------------------------------------------------------------ the one under the pointer
        void Warm(Tile t)
        {
            if (hot == t || stopped) return;
            Cool();
            hot = t;
            Paint(t);
            var v = t.P.Build(null, core.AccentColor, false);
            t.Live = Fit(v, t);
            t.Holder.Children.Add(t.Live);
            t.Pic.Visibility = Visibility.Hidden;
            beat = 0;
            play.Start();
        }

        void Cool()
        {
            play.Stop();
            var t = hot;
            hot = null;
            if (t == null) return;
            t.Holder.Children.Remove(t.Live);
            t.Live = null;
            t.Pic.Visibility = Visibility.Visible;
            Paint(t);
        }

        void Beat()
        {
            var t = hot;
            var box = t == null ? null : t.Live as Viewbox;
            var v = box == null ? null : box.Child as IInputView;
            if (v == null) { play.Stop(); return; }
            Demo.Step(v, beat++);
        }
    }
}
