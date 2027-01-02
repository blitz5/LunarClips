using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace Sovereign
{
    /// <summary>Something that shows what you press.</summary>
    interface IInputView
    {
        void Press(int vk, bool down);
        void Button(int i, bool down);
        void Wheel(int delta);
        void Move(int dx, int dy);
    }

    /// <summary>Keys, mouse buttons and a pad in one of Sovereign's styles. Like the plain ones, it shows exactly what you
    /// press, when you press it, and nothing it hears is kept or sent.</summary>
    class KeysView : Canvas, IInputView
    {
        double gap = 6, step = 50;
        public readonly double Edge;   // room round the keys for their glow

        // Rows of label:code:width:rows. A single letter or number is its own key. Codes: a key (hex), M0 to M4 a mouse
        // button (left, right, wheel, back, forward), MW the wheel, P a pad that draws the mouse's path, C0 and C1 clicks
        // a second. "@n" jumps to n keys from the left. In a layout starting with "=" a key is 50 pixels, a wide one that
        // many times 50, there are 6.25 between them, and "!x,y" goes to a place in pixels.
        static readonly Dictionary<string, string[]> Layouts = new Dictionary<string, string[]>
        {
            { "none", new string[0] },
            { "=link", new[] { "@1 1 2 3 4", "TAB:09:1.5 Q W E R", "SHIFT:10:2 A S D F", "CTRL:11:1.5 ALT:12:1.5 SPACE:20:3.25", "!331.25,37.5 PAD:P:5:3.63 !331.25,0 M1:M0:1.625:0.63 -:MW:1.5:0.63 M2:M1:1.625:0.63" } },
            { "=half", new[] { "ESC:1B 1 2 3 4 5", "TAB:09:1.5 Q W E R T", "CAPS:14:1.75 A S D F G", "SHIFT:10:2.25 Z X C V B", "CTRL:11:1.25 WIN:5B:1.25 ALT:12:1.25 SPACE:20:3.75", "!400,37.5 PAD:P:6:4.75 !400,0 M1:M0:2:0.63 -:MW:1.75:0.63 M2:M1:2:0.63" } },
            { "=wasd", new[] { "@1 W", "A S D", "SPACE:20:3.25", "!175,37.5 PAD:P:3.5:2.5 !175,0 M1:M0:1.125:0.63 -:MW:1:0.63 M2:M1:1.125:0.63" } },
            { "=pad", new[] { "!0,37.5 PAD:P:5:3.63 !0,0 M1:M0:1.625:0.63 -:MW:1.5:0.63 M2:M1:1.625:0.63" } },
            { "=keys", new[] { "@1 1 2 3 4", "TAB:09:1.5 Q W E R", "SHIFT:10:2 A S D F", "CTRL:11:1.5 ALT:12:1.5 SPACE:20:3.25" } },
            { "=keys-lr", new[] { "@1 1 2 3 4", "TAB:09:1.5 Q W E R", "SHIFT:10:2 A S D F", "CTRL:11:1.5 ALT:12:1.5 SPACE:20:3.25", "M1:M0:2.4375:0.63 -:MW:1.375:0.63 M2:M1:2.4375:0.63" } },
            { "=lr", new[] { "LMB:M0 !60,0 RMB:M1" } },
            { "=lmr", new[] { "LMB:M0 !60,0 MMB:M2 !120,0 RMB:M1" } },
            { "=five", new[] { "LMB:M0 !60,0 MMB:M2 !120,0 RMB:M1 !30,60 M4:M3 !90,60 M5:M4" } },
            { "lr", new[] { "LMB:M0:1.3:1.3 RMB:M1:1.3:1.3" } },
            { "lmr", new[] { "LMB:M0:1.3:1.3 MMB:M2:1.3:1.3 RMB:M1:1.3:1.3" } },
            { "lr-wide", new[] { "LMB:M0:2.4 RMB:M1:2.4" } },
            { "lr-cps", new[] { "LMB:M0:1.6:1.3 RMB:M1:1.6:1.3", "", "@0 0:C0:1.6:0.6 0:C1:1.6:0.6" } },
            { "five", new[] { "LMB:M0:1.5:1.5 MMB:M2:1:1.5 RMB:M1:1.5:1.5", "", "@0 M4:M3:2 M5:M4:2" } },
            { "wasd", new[] { "@1 W", "A S D", "SPACE:20:3" } },
            { "wasd-only", new[] { "@1 W", "A S D" } },
            { "wasd-lr", new[] { "@1 W", "A S D", "SPACE:20:3", "LMB:M0:1.5 RMB:M1:1.5" } },
            { "wasd-cps", new[] { "@1 W", "A S D", "LMB:M0:1.5 RMB:M1:1.5", "0:C0:1.5:0.6 0:C1:1.5:0.6", "@0 SPACE:20:3:0.6" } },
            { "left", new[] { "@1 1 2 3 4", "TAB:09:1.5 Q W E R", "SHIFT:10:1.75 A S D F", "CTRL:11:1.5 ALT:12:1.5 SPACE:20:2.75" } },
            { "left-lr", new[] { "@1 1 2 3 4", "TAB:09:1.5 Q W E R", "SHIFT:10:1.75 A S D F", "CTRL:11:1.5 ALT:12:1.5 SPACE:20:2.75", "LMB:M0:2.4 \u2195:MW:0.95 RMB:M1:2.4" } },
            { "half", new[] { "ESC:1B 1 2 3 4 5", "TAB:09:1.5 Q W E R T", "CAPS:14:1.75 A S D F G", "SHIFT:10:2.25 Z X C V B", "CTRL:11:1.25 WIN:5B:1.25 ALT:12:1.25 SPACE:20:3.5" } },
            { "pad", new[] { "PAD:P:4:3" } },
            { "move", new[] { "@1.5 W", "SHIFT:10:1.5 A S D", "CTRL:11:1.5 SPACE:20:3" } },
            { "space", new[] { "SPACE:20:5" } },
            { "arrows", new[] { "@1 \u2191:26", "\u2190:25 \u2193:28 \u2192:27" } },
            { "ability", new[] { "Q W E R", "@0.5 D F B" } },
            { "shooter", new[] { "@1.5 1 2 3 4", "TAB:09:1.5 Q W E R", "SHIFT:10:1.75 A S D F G", "CTRL:11:1.75 C V SPACE:20:2" } },
            { "sword", new[] { "@1 W @3.6 1 2 3", "A S D @3.6 LMB:M0:1.5 RMB:M1:1.5", "SHIFT:10:1.3 SPACE:20:1.7 @3.6 0:C0:1.5:0.7 0:C1:1.5:0.7" } },
            { "build", new[] { "1 2 3 4 5 6 7 8 9", "@1 W E @5 LMB:M0:2:2 RMB:M1:2:2", "A S D", "SHIFT:10:1.5 SPACE:20:2" } },
            { "drive", new[] { "@1 W @3.4 SHIFT:10:1.75", "A S D @3.4 SPACE:20:1.75" } },
            { "moves", new[] { "1 2 3 4", "Q W E R", "A S D F", "@0.5 SPACE:20:2 G" } },
            { "rhythm", new[] { "D F J K" } },
            { "rhythm5", new[] { "D F SPACE:20:1.75 J K" } },
            { "rhythm6", new[] { "S D F J K L" } },
            { "rhythm7", new[] { "S D F SPACE:20:1.75 J K L" } },
            { "lanes", new[] { "\u2190:25 \u2193:28 \u2191:26 \u2192:27" } },
            { "two", new[] { "Z X" } },
            { "fight", new[] { "@1 W @3.6 U I O", "A S D @3.6 J K L" } },
            { "numbers", new[] { "1 2 3 4 5 6 7 8 9" } },
            { "race", new[] { "@1 \u2191:26 @3.4 SHIFT:10:1.75", "\u2190:25 \u2193:28 \u2192:27 @3.4 SPACE:20:1.75" } },
            { "pad-num", new[] { "7:67 8:68 9:69", "4:64 5:65 6:66", "1:61 2:62 3:63", "0:60:2 .:6E" } },
            { "tkl", new[] { "ESC:1B @2 F1:70 F2:71 F3:72 F4:73 @6.5 F5:74 F6:75 F7:76 F8:77 @11 F9:78 F10:79 F11:7A F12:7B",
                "`:c0 1 2 3 4 5 6 7 8 9 0 -:BD =:BB BACK:08:2 @15.4 INS:2D HOME:24 PGUP:21", "TAB:09:1.5 Q W E R T Y U I O P [:DB ]:DD \\:DC:1.5 @15.4 DEL:2E END:23 PGDN:22",
                "CAPS:14:1.75 A S D F G H J K L ;:BA ':DE ENTER:0D:2.25", "SHIFT:10:2.25 Z X C V B N M ,:BC .:BE /:BF SHIFT:10:2.75 @16.4 \u2191:26",
                "CTRL:11:1.25 WIN:5B:1.25 ALT:12:1.25 SPACE:20:6.25 ALT:12:1.25 WIN:5C:1.25 MENU:5D:1.25 CTRL:11:1.25 @15.4 \u2190:25 \u2193:28 \u2192:27" } },
            { "board", new[] { "ESC:1B 1 2 3 4 5 6 7 8 9 0 -:BD =:BB BACK:08:2", "TAB:09:1.5 Q W E R T Y U I O P [:DB ]:DD \\:DC:1.5", "CAPS:14:1.75 A S D F G H J K L ;:BA ':DE ENTER:0D:2.25",
                "SHIFT:10:2.25 Z X C V B N M ,:BC .:BE /:BF SHIFT:10:2.75", "CTRL:11:1.25 WIN:5B:1.25 ALT:12:1.25 SPACE:20:6.25 ALT:12:1.25 WIN:5C:1.25 MENU:5D:1.25 CTRL:11:1.25" } }
        };

        /// <summary>A key's code in a layout; -1 for a mouse button, the wheel, a pad or a counter.</summary>
        static int CodeOf(string item)
        {
            if (item[0] == '@' || item[0] == '!') return -1;
            var f = item.Split(':');
            if (f.Length < 2) return item[0];
            char k = f[1][0];
            return k == 'M' || k == 'P' || f[1].Length == 2 && k == 'C' && (f[1] == "C0" || f[1] == "C1") ? -1 : int.Parse(f[1], NumberStyles.HexNumber);
        }

        /// <summary>The keys of the keyboard in a layout, in order.</summary>
        public static int[] KeysOf(string layout)
        {
            return Layouts[layout].SelectMany(r => r.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)).Select(CodeOf).Where(k => k >= 0).ToArray();
        }

        static readonly Dictionary<int, string> Names = MakeNames();
        static Dictionary<int, string> MakeNames()
        {
            var d = new Dictionary<int, string>
            {
                { 0x2C, "PRTSC" }, { 0x13, "PAUSE" }, { 0x90, "NUM" }, { 0x91, "SCROLL" }, { 0x6A, "*" }, { 0x6B, "+" }, { 0x6D, "-" }, { 0x6F, "/" }, { 0xE2, "<" }
            };
            foreach (var rows in Layouts.Values)
                foreach (string item in rows.SelectMany(r => r.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)))
                {
                    int k = CodeOf(item);
                    if (k >= 0 && !d.ContainsKey(k)) d[k] = item.Split(':')[0];
                }
            return d;
        }

        /// <summary>What a key says on it.</summary>
        public static string NameOf(int vk)
        {
            string s;
            if (Names.TryGetValue(vk, out s)) return s;
            if (vk >= 'A' && vk <= 'Z' || vk >= '0' && vk <= '9') return ((char)vk).ToString();
            if (vk >= 0x7C && vk <= 0x87) return "F" + (vk - 0x6F);
            s = ((System.Windows.Forms.Keys)vk).ToString().ToUpperInvariant();
            return s.Length > 6 ? s.Substring(0, 6) : s;
        }

        readonly Dictionary<int, List<InputVisual.Lamp>> keys = new Dictionary<int, List<InputVisual.Lamp>>();
        readonly List<InputVisual.Lamp>[] buttons = { new List<InputVisual.Lamp>(), new List<InputVisual.Lamp>(), new List<InputVisual.Lamp>(), new List<InputVisual.Lamp>(), new List<InputVisual.Lamp>() };
        readonly List<UIElement> rolls = new List<UIElement>();   // the lit wheels: they show while you scroll
        readonly List<WheelBox> wheels = new List<WheelBox>();
        readonly ClickCount[] clicks = { new ClickCount(), new ClickCount() };
        PadTrail pad;
        readonly string style;
        readonly Color c;
        readonly Color? own;
        readonly bool still;
        double hue;   // where the key being made is on the rainbow

        public KeysView(string layout, string style, FrameworkElement mouse, ArtLook look, string[] labels = null)
        {
            this.style = style;
            c = look.C;
            own = look.Base;
            still = look.Still;
            double edge = Edge = style == "link" ? 46 : style == "boxes" ? 30 : style == "neon" ? 18 : 8;
            bool px = layout[0] == '=';
            if (px || style == "link") { gap = 6.25; step = 56.25; }
            var rows = Layouts[layout];
            double wide = 0, high = 0;
            int n = 0, named = 0, nth = 0;
            var own2 = look.Keys;
            for (int r = 0; r < rows.Length; r++)
            {
                // a row that follows a taller one starts under it
                double x = 0, y = r >= 2 && rows[r - 1].Length == 0 || layout == "wasd-cps" && r == 4 ? high + gap : r * step;
                foreach (string item in rows[r].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (item[0] == '@') { x = double.Parse(item.Substring(1), CultureInfo.InvariantCulture) * step; continue; }
                    if (item[0] == '!') { var to = item.Substring(1).Split(','); x = double.Parse(to[0], CultureInfo.InvariantCulture); y = double.Parse(to[1], CultureInfo.InvariantCulture); continue; }
                    var f = item.Split(':');
                    string label = f[0], code = f.Length > 1 ? f[1] : ((int)label[0]).ToString("X2");
                    if (own2 != null && CodeOf(item) >= 0)
                    {
                        // the key you use there
                        int mine = nth < own2.Length ? own2[nth] : CodeOf(item);
                        if (mine != CodeOf(item)) { code = mine.ToString("x2"); label = NameOf(mine); }
                        nth++;
                    }
                    double across = f.Length > 2 ? double.Parse(f[2], CultureInfo.InvariantCulture) : 1, down = f.Length > 3 ? double.Parse(f[3], CultureInfo.InvariantCulture) : 1;
                    double w = px ? across * 50 : across * step - gap, h = px ? down * 50 : down * step - gap;
                    if (labels != null && code[0] != 'C' && code[0] != 'P' && code != "MW" && named < labels.Length) label = labels[named++];
                    hue = (x + w / 2 + y * 0.6) / 620;
                    var g = Item(label, code, w, h, n);
                    SetLeft(g, edge + x);
                    SetTop(g, edge + y);
                    Children.Add(g);
                    x += w + gap;
                    wide = Math.Max(wide, x - gap);
                    high = Math.Max(high, y + h);
                    n++;
                }
            }
            if (mouse != null)
            {
                double mh = Math.Max(high, 3.4 * step), mw = mh * mouse.Width / mouse.Height;
                // a short row of keys sits level with the middle of the mouse
                if (mh > high) foreach (UIElement e in Children) SetTop(e, GetTop(e) + (mh - high) / 2);
                double left = rows.Length > 0 ? wide + 20 : 0;
                var box = new Viewbox { Height = mh, Width = mw, Child = mouse };
                SetLeft(box, edge + left);
                SetTop(box, edge + (Math.Max(high, mh) - mh) / 2);
                Children.Add(box);
                wide = left + mw;
                high = Math.Max(high, mh);
                extra = mouse as IInputView;
            }
            Width = wide + edge * 2;
            Height = high + edge * 2;
        }

        readonly IInputView extra;   // the mouse beside the keys

        FrameworkElement Item(string label, string code, double w, double h, int n)
        {
            var g = new Grid { Width = w, Height = h };
            if (code == "MW" && label == "-") label = WheelArt.Sign;   // a wheel says more than a line
            if (code == "P")
            {
                g.Children.Add(Cap("", w, h, false, n));
                Color b = Resting;
                bool link = style == "link";
                pad = new PadTrail(w, h, link ? Bright(c) : style == "rgb" ? Ink.Hex("#FF4FD8") : style == "thin" || style == "glass" ? Ink.White : style == "paper" ? Ink.Hex("#14161C") : c, link ? Ink.On(b) : Ink.On(b), link || style == "pixel", still);
                g.Children.Add(pad.View);
                return g;
            }
            if (code[0] == 'C')
            {
                var count = clicks[code[1] - '0'];
                string was = null;
                var v = new ArtView(w, h, 5, still, (d, t) => { was = still ? "7" : count.Now.ToString(CultureInfo.InvariantCulture); Ink.Outlined(d, was + " CPS", w / 2, h / 2, 15, Ink.Ui, FontWeights.Bold, Brushes.White, Ink.A(Ink.Black, 0.55), 1.4); });
                v.Busy = () => was != count.Now.ToString(CultureInfo.InvariantCulture);
                g.Children.Add(v);
                return g;
            }
            g.Children.Add(Cap(label, w, h, false, n));
            Func<string, FrameworkElement> on = s => { var e = Cap(s, w, h, true, n); e.Opacity = 0; g.Children.Add(e); return e; };
            Func<FrameworkElement, InputVisual.Lamp> lamp = e => new InputVisual.Lamp { Lit = e };
            if (style == "link")
            {
                // the whole key grows: a wide one by as many pixels as a square one, so it stays clear of the next
                var grow = new ScaleTransform(1, 1);
                g.RenderTransformOrigin = new Point(0.5, 0.5);
                g.RenderTransform = grow;
                lamp = e => new InputVisual.Lamp { Lit = e, Grow = grow, ToX = 1 + 0.1 * 50 / Math.Max(25, w), ToY = 1.1, Ms = 50 };
            }
            else if (style == "boxes") lamp = e => new InputVisual.Lamp { Lit = e, Ms = 0 };
            if (code == "MW" && style == "link")
            {
                var box = new WheelBox { Lit = on(WheelArt.Sign), Grow = (ScaleTransform)g.RenderTransform, Still = still };
                box.Count = new PixelWord("", Ink.White, 64, 3) { Width = 60, Height = 64, HorizontalAlignment = HorizontalAlignment.Left, Opacity = 0 };
                g.Children.Add(box.Count);
                wheels.Add(box);
                buttons[2].Add(lamp(on(label)));
            }
            else if (code == "MW")
            {
                rolls.Add(on(WheelArt.Sign));
                buttons[2].Add(lamp(on(label)));
            }
            else if (code[0] == 'M') buttons[code[1] - '0'].Add(lamp(on(label)));
            else
            {
                int vk = int.Parse(code, NumberStyles.HexNumber);
                List<InputVisual.Lamp> l;
                if (!keys.TryGetValue(vk, out l)) keys[vk] = l = new List<InputVisual.Lamp>();
                l.Add(lamp(on(label)));
            }
            return g;
        }

        /// <summary>The colour the keys rest in, for the line and the words on the pad.</summary>
        Color Resting
        {
            get { return style == "caps" ? own ?? Ink.Hex("#F4F5F8") : style == "white" ? own ?? Ink.White : style == "paper" ? Ink.White : own != null && (style == "link" || style == "boxes" || style == "flat" || style == "dark" || style == "pixel" || style == "round") ? own.Value : Ink.Black; }
        }

        /// <summary>The lighter colour that goes round a lit key.</summary>
        static Color Bright(Color c) { Func<byte, byte> up = v => (byte)Math.Min(255, Math.Round(v * 1.3)); return Color.FromRgb(up(c.R), up(c.G), up(c.B)); }

        // ---- how a key looks, resting and pressed
        FrameworkElement Cap(string label, double w, double h, bool lit, int n)
        {
            bool word = label.Length > 1;
            Color ink = Ink.On(c);
            // words fit their key: SHIFT on a wide key and MMB on a small one
            double size = word ? Math.Min(h * 0.29, (w - 8) / (label.Length * 0.72)) : Math.Min(w, h) * 0.41;
            switch (style)
            {
                case "flat":
                {
                    Color b = own ?? Ink.Hex("#F0151515");
                    return lit ? Key(w, h, label, c, Ink.A(c, 0), 0, 5, ink, Ink.Ui, size) : Key(w, h, label, b, Ink.A(b, 0), 0, 5, Ink.On(b), Ink.Ui, size);
                }
                case "boxes":
                {
                    // two dark boxes with a light round them all the time; pressed, the box takes the colour and the light turns brighter
                    Color b = own ?? Ink.Hex("#151515"), round = lit ? (c == Ink.Hex("#9380B0") ? Ink.Hex("#C8B4DC") : Ink.Light(c, 0.45)) : c;
                    var g = new Grid { Width = w, Height = h };
                    g.Children.Add(Glow.Tight(w, h, Ink.A(round, (lit ? 220 : 200) / 255.0 * 240 / 255), 25));
                    g.Children.Add(Key(w, h, label, Ink.A(lit ? c : b, 240 / 255.0), Ink.A(b, 0), 0, 4, lit ? ink : Ink.On(b), "Arial", Math.Min(h / 4.5 * 96 / 72, (w - 6) / (label.Length * 0.8))));
                    return g;
                }
                case "link":
                {
                    Color b = own ?? Ink.Hex("#1A1A1A"), front = Ink.On(b);
                    if (!lit) return Key(w, h, label, Ink.A(b, 0.82), Ink.Mix(b, front, 0.2315), 2, 10, Ink.Mix(b, front, 0.4455), "pixels", 16);
                    var g = new Grid { Width = w, Height = h };
                    g.Children.Add(Glow.Soft(w, h, Bright(c), 40));
                    g.Children.Add(Key(w, h, label, c, Bright(c), 3, 10, ink, "pixels", 16));
                    return g;
                }
                case "white":
                {
                    Color b = own ?? Ink.Hex("#F2FFFFFF");
                    return lit ? Key(w, h, label, c, Ink.A(Ink.Black, 0.12), 1, 8, ink, Ink.Ui, size) : Key(w, h, label, b, Ink.A(Ink.Black, 0.18), 1, 8, Ink.On(b), Ink.Ui, size);
                }
                case "thin":
                    return lit ? Key(w, h, label, Ink.A(Ink.White, 0.92), Ink.White, 1.5, 6, Ink.Hex("#111827"), Ink.Ui, size) : Key(w, h, label, Ink.A(Ink.Black, 0.18), Ink.A(Ink.White, 0.85), 1.5, 6, Ink.White, Ink.Ui, size);
                case "round":
                {
                    Color b = own ?? Ink.Hex("#E0151515");
                    double r = Math.Min(w, h) / 2;
                    return lit ? Key(w, h, label, c, Ink.A(Ink.White, 0.7), 2, r, ink, Ink.Ui, size * 0.95) : Key(w, h, label, b, Ink.A(Ink.On(b), 0.3), 2, r, Ink.On(b), Ink.Ui, size * 0.95);
                }
                case "glass":
                    return lit ? Key(w, h, label, Ink.A(Ink.White, 0.94), Ink.White, 1.5, 10, Ink.Hex("#111827"), Ink.Ui, size)
                        : Key(w, h, label, Ink.A(Ink.Hex("#1B2538"), 0.42), Ink.A(Ink.White, 0.5), 1.5, 10, Ink.White, Ink.Ui, size);
                case "outline":
                    return lit ? Key(w, h, label, c, c, 2.5, 8, ink, Ink.Wide, size * 1.05) : Key(w, h, label, Ink.A(Ink.Black, 0.28), c, 2.5, 8, c, Ink.Wide, size * 1.05);
                case "neon":
                {
                    var g = new Grid { Width = w, Height = h };
                    for (int i = 3; i >= 1; i--) g.Children.Add(new Border { Margin = new Thickness(-i * 2.2), CornerRadius = new CornerRadius(9 + i * 2), BorderThickness = new Thickness(i * 2.2), BorderBrush = Ink.B(Ink.A(c, lit ? 0.30 : 0.13)) });
                    g.Children.Add(lit ? Key(w, h, label, c, Ink.Light(c, 0.7), 2, 9, ink, Ink.Wide, size * 1.05) : Key(w, h, label, Ink.A(Ink.Hex("#070A14"), 0.82), c, 2, 9, Ink.Light(c, 0.55), Ink.Wide, size * 1.05));
                    return g;
                }
                case "rgb":
                {
                    // dark keys with a light under each, one long rainbow from corner to corner
                    Color k = Ink.Hue(hue);
                    var g = new Grid { Width = w, Height = h };
                    g.Children.Add(new Border { Margin = new Thickness(-3), CornerRadius = new CornerRadius(9), Background = Ink.B(Ink.A(k, lit ? 0.75 : 0.38)) });
                    g.Children.Add(lit ? Key(w, h, label, k, Ink.Light(k, 0.75), 2, 7, Ink.On(k), Ink.Ui, size) : Key(w, h, label, Ink.Hex("#14161D"), Ink.Mix(Ink.Hex("#14161D"), k, 0.55), 1.5, 7, Ink.Light(k, 0.35), Ink.Ui, size));
                    return g;
                }
                case "caps":
                {
                    // a real keycap: its side, and the top it's pressed by
                    var g = new Grid { Width = w, Height = h };
                    Color rest = own ?? Ink.Hex("#F4F5F8"), top = lit ? c : rest, side = Ink.Dark(top, 0.3);
                    g.Children.Add(new Border { CornerRadius = new CornerRadius(8), Background = Ink.B(side), BorderBrush = Ink.B(Ink.A(Ink.Black, 0.35)), BorderThickness = new Thickness(1) });
                    g.Children.Add(new Border
                    {
                        CornerRadius = new CornerRadius(6), Margin = new Thickness(4, lit ? 5 : 2, 4, lit ? 4 : 8), Background = Ink.Down(Ink.Light(top, 0.25), top),
                        Child = Word(label, lit ? ink : Ink.On(rest), Ink.Ui, size * 0.88)
                    });
                    return g;
                }
                case "pixel":
                {
                    var g = new Grid { Width = w, Height = h, SnapsToDevicePixels = true };
                    Color face = lit ? c : own ?? Ink.Hex("#3A3F58");
                    g.Children.Add(new Border { Background = Ink.B(Ink.Hex("#0C0E18")) });
                    g.Children.Add(new Border { Margin = new Thickness(4), Background = Ink.B(Ink.Dark(face, 0.4)) });
                    g.Children.Add(new Border { Margin = new Thickness(4, lit ? 8 : 4, 4, lit ? 4 : 8), Background = Ink.B(face), Child = Word(label, Ink.On(face), Ink.Mono, size * 1.05) });
                    return g;
                }
                case "candy":
                {
                    Color k = Ink.Light(Ink.Bright[n % Ink.Bright.Length], 0.12);
                    return lit ? Key(w, h, label, Ink.White, k, 4, 15, Ink.Dark(k, 0.15), Ink.Ui, size) : Key(w, h, label, k, Ink.A(Ink.White, 0.75), 2.5, 15, Ink.White, Ink.Ui, size);
                }
                case "paper":
                    return lit ? Key(w, h, label, Ink.Hex("#14161C"), Ink.Hex("#14161C"), 2, 5, Ink.White, Ink.Ui, size) : Key(w, h, label, Ink.White, Ink.Hex("#14161C"), 2, 5, Ink.Hex("#14161C"), Ink.Ui, size);
                case "letters":
                    return new ArtView(w, h, 0, true, (d, t) =>
                    {
                        if (label == WheelArt.Sign) WheelArt.Draw(d, w / 2 - 9, h / 2 - 15, 18, 30, Ink.A(Ink.Black, 0.35), lit ? c : Ink.White, 2.4, lit ? c : Ink.White, 0);
                        else Ink.Outlined(d, label, w / 2, h / 2, word ? Math.Min(19, size * 1.4) : 32, Ink.Wide, FontWeights.Bold, Ink.B(lit ? c : Ink.A(Ink.White, 0.95)), Ink.A(Ink.Black, 0.7), 2.5);
                        if (lit) Ink.Box(d, w / 2 - 13, h - 4, 26, 4, 2, Ink.B(c), null);
                    });
                case "arcade":
                {
                    Color k = Ink.Bright[n % Ink.Bright.Length];
                    return new ArtView(w, h, 0, true, (d, t) =>
                    {
                        double r = Math.Min(w, h) / 2 + 1, cap = Math.Max(0, w / 2 - r), q = r - 4, off = lit ? 1.5 : -1.5;
                        Ink.Box(d, w / 2 - r - cap, h / 2 - r, (r + cap) * 2, r * 2, r, Ink.B(Ink.Hex("#11141F")), Ink.P(Ink.A(Ink.White, 0.35), 1.5));
                        Ink.Box(d, w / 2 - q - cap, h / 2 - q + off, (q + cap) * 2, q * 2, q, Ink.B(lit ? Ink.Light(k, 0.55) : k), null);
                        Color name = lit ? Ink.Dark(k, 0.5) : Ink.White;
                        if (label == WheelArt.Sign) WheelArt.Draw(d, w / 2 - size * 0.4, h / 2 + off - size * 0.65, size * 0.8, size * 1.3, Ink.A(name, 0), name, 1.6, name, 0);
                        else Ink.Put(d, label, w / 2, h / 2 + off, size * 0.92, Ink.Ui, FontWeights.Bold, name);
                    });
                }
                default:   // dark
                {
                    Color b = own ?? Ink.Hex("#D90E1219");
                    return lit ? Key(w, h, label, c, Ink.A(Ink.White, 0.75), 1, 9, ink, Ink.Ui, size) : Key(w, h, label, b, Ink.A(Ink.On(b), 0.22), 1, 9, Ink.On(b), Ink.Ui, size);
                }
            }
        }

        static FrameworkElement Key(double w, double h, string label, Color fill, Color edge, double width, double r, Color ink, string font, double size)
        {
            var box = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(r), Background = Ink.B(fill), BorderBrush = Ink.B(edge), BorderThickness = new Thickness(width) };
            if (font != "pixels") { box.Child = Word(label, ink, font, size); return box; }
            var g = new Grid { Width = w, Height = h };
            g.Children.Add(box);
            if (label == WheelArt.Sign) g.Children.Add(WheelArt.For(ink, size)); else g.Children.Add(new PixelWord(label, ink, size) { Bold = width > 2 ? 0.9 : PixelInk.Bold });   // a lit key's letters are a little heavier
            return g;
        }

        static FrameworkElement Word(string label, Color ink, string font, double size)
        {
            if (label == WheelArt.Sign) return WheelArt.For(ink, size);
            return new TextBlock { Text = label, Foreground = Ink.B(ink), FontFamily = new FontFamily(font), FontWeight = FontWeights.Bold, FontSize = Math.Max(5, size), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }

        public void Press(int vk, bool isDown)
        {
            List<InputVisual.Lamp> l;
            if (keys.TryGetValue(InputVisual.Same(vk), out l)) foreach (var x in l) InputVisual.Light(x, isDown);
        }

        public void Button(int i, bool isDown)
        {
            if (i < 0 || i >= buttons.Length) return;
            foreach (var x in buttons[i]) InputVisual.Light(x, isDown);
            if (i < 2 && isDown) clicks[i].Add();
            if (i == 0 && pad != null) pad.Held = isDown;
            if (extra != null) extra.Button(i, isDown);
        }

        public void Wheel(int delta)
        {
            Roll(rolls, delta > 0);
            foreach (var x in wheels) x.Turn(delta > 0);
            if (extra != null) extra.Wheel(delta);
        }

        internal static bool Hold;   // for pictures: a wheel stays lit

        /// <summary>Lights these wheels for a moment, and rolls them the way you scrolled.</summary>
        internal static void Roll(IEnumerable<UIElement> lit, bool up)
        {
            foreach (var e in lit)
            {
                var wheel = WheelArt.In(e);
                if (wheel != null) wheel.Turn(up);
                if (Hold) { e.Opacity = 1; continue; }
                e.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } });
            }
        }

        public void Move(int dx, int dy) { if (pad != null) pad.Add(dx, dy); }

        // ---- for the self-test
        public double KeyLevel(int vk) { List<InputVisual.Lamp> l; return keys.TryGetValue(InputVisual.Same(vk), out l) ? l[0].Level : -1; }
        public double ButtonLevel(int i) { return buttons[i].Count > 0 ? buttons[i][0].Level : extra is IMouse ? ((IMouse)extra).ButtonLevel(i) : -1; }
        public IEnumerable<int> Keys { get { return keys.Keys; } }
        public PadTrail Pad { get { return pad; } }
        public int ClicksNow(int i) { return clicks[i].Now; }
    }

    /// <summary>The box for the wheel: it lights up, the wheel on it rolls the way you turned yours, and it counts the steps in a row.</summary>
    class WheelBox
    {
        public FrameworkElement Lit;
        public PixelWord Count;
        public ScaleTransform Grow;
        public bool Still;
        public int Steps;
        const double Hold = 83, Ms = 50;
        DateTime last;
        bool wasUp;

        public void Turn(bool up)
        {
            var now = DateTime.UtcNow;
            Steps = up == wasUp && (now - last).TotalMilliseconds < Hold ? Steps + 1 : 1;
            last = now; wasUp = up;
            if (Still) { Lit.Opacity = 1; Grow.ScaleX = Grow.ScaleY = 1.1; return; }
            WheelArt.In(Lit).Turn(up);
            Lit.BeginAnimation(UIElement.OpacityProperty, Bump(1, 0));
            Grow.BeginAnimation(ScaleTransform.ScaleXProperty, Bump(1.1, 1));
            Grow.BeginAnimation(ScaleTransform.ScaleYProperty, Bump(1.1, 1));
            // "3x" jumps out at the top left on the way up, and at the bottom right on the way down
            Count.Text = Steps + "x";
            Count.VerticalAlignment = up ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            Count.HorizontalAlignment = up ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            Count.Margin = up ? new Thickness(-20, -30, -60, -60) : new Thickness(-60, -60, -20, -30);
            var show = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(130) };
            show.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            show.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120))));
            Count.BeginAnimation(UIElement.OpacityProperty, show);
        }

        static AnimationTimeline Bump(double to, double back)
        {
            var a = new DoubleAnimationUsingKeyFrames();
            a.KeyFrames.Add(new SplineDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(Ms)), InputVisual.Quick));
            a.KeyFrames.Add(new DiscreteDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(Hold))));
            a.KeyFrames.Add(new SplineDoubleKeyFrame(back, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(Hold + Ms)), InputVisual.Quick));
            return a;
        }
    }

    /// <summary>How many clicks in the last second.</summary>
    class ClickCount
    {
        readonly Queue<DateTime> times = new Queue<DateTime>();
        readonly double seconds;
        public ClickCount(double seconds = 1) { this.seconds = seconds; }
        public void Add() { times.Enqueue(DateTime.UtcNow); int n = Now; }
        public int Now { get { var now = DateTime.UtcNow; while (times.Count > 0 && (now - times.Peek()).TotalSeconds > seconds) times.Dequeue(); return times.Count; } }
    }

    /// <summary>A number that counts what you press: clicks in the last second, or keys in the last minute.</summary>
    class CountView : Grid, IInputView
    {
        readonly ClickCount left = new ClickCount(), right = new ClickCount(), all = new ClickCount(60);

        public CountView(bool showClicks, Color c, bool still)
        {
            Width = 210; Height = 96;
            string was = null;
            Func<string> text = () => showClicks ? (still ? "7|3" : left.Now + "|" + right.Now) : still ? "184" : all.Now.ToString(CultureInfo.InvariantCulture);
            var v = new ArtView(210, 96, 5, still, (d, t) =>
            {
                was = text();
                Ink.Box(d, 1, 1, 208, 94, 14, Ink.B(Ink.A(Ink.Hex("#0B0F18"), 0.82)), Ink.P(Ink.A(Ink.White, 0.18), 1.5));
                Ink.Put(d, showClicks ? "CLICKS A SECOND" : "KEYS A MINUTE", 105, 21, 13, Ink.Wide, FontWeights.SemiBold, Ink.A(Ink.White, 0.7));
                var p = was.Split('|');
                if (p.Length == 1) { Ink.Put(d, p[0], 105, 60, 42, Ink.Wide, FontWeights.Bold, c); return; }
                Ink.Put(d, p[0], 60, 60, 42, Ink.Wide, FontWeights.Bold, c);
                Ink.Line(d, Ink.P(Ink.A(Ink.White, 0.3), 2), 105, 44, 105, 76);
                Ink.Put(d, p[1], 150, 60, 42, Ink.Wide, FontWeights.Bold, Ink.White);
            });
            v.Busy = () => text() != was;
            Children.Add(v);
        }

        public void Press(int vk, bool down) { if (down) all.Add(); }
        public void Button(int i, bool down) { if (down && i == 0) left.Add(); if (down && i == 1) right.Add(); }
        public void Wheel(int delta) { }
        public void Move(int dx, int dy) { }
        public int Left { get { return left.Now; } }
        public int Pressed { get { return all.Now; } }
    }
}
