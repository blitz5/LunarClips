using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace Sovereign
{
    /// <summary>Light or dark. Dark is Theme.xaml as it is; light puts its own brushes over the same names (removing
    /// them brings dark back). Things drawn over video or a game (overlays, previews, the player, toasts' pictures)
    /// stay dark either way.</summary>
    static class Themes
    {
        public static bool Light { get; private set; }

        // one colour, or two for a pane that fades from the top left ("a>b")
        static readonly string[][] LightBrushes =
        {
            new[] { "BgBrush", "#E9E9EC" }, new[] { "SidebarBrush", "#00FFFFFF" }, new[] { "CardBrush", "#E6FFFFFF>#A6FFFFFF" }, new[] { "CardHoverBrush", "#FFFFFFFF>#D9FFFFFF" },
            new[] { "CardSolidBrush", "#FFFFFF" }, new[] { "GlassLineBrush", "#FFFFFFFF>#1F000000" },
            new[] { "InputBrush", "#A6FFFFFF" }, new[] { "LineBrush", "#29000000" }, new[] { "SoftLineBrush", "#17000000" },
            new[] { "TextBrush", "#141416" }, new[] { "DimBrush", "#55555C" }, new[] { "MutedBrush", "#85858D" },
            new[] { "DangerBrush", "#D92D43" }, new[] { "DangerSoftBrush", "#1FD92D43" }, new[] { "SuccessBrush", "#13945A" }, new[] { "WarnBrush", "#B9740B" },
            new[] { "ChipBrush", "#10000000" }, new[] { "BtnBrush", "#CCFFFFFF>#80FFFFFF" }, new[] { "BtnHoverBrush", "#0C000000" }, new[] { "BtnPressBrush", "#08000000" },
            new[] { "WinHoverBrush", "#14000000" }, new[] { "NavHoverBrush", "#0A000000" }, new[] { "NavOnBrush", "#D9FFFFFF>#80FFFFFF" }, new[] { "NavTileBrush", "#0F000000" }, new[] { "NavTileOnBrush", "#3A3A3F" }, new[] { "NavInkBrush", "#6C6C74" },
            new[] { "PanelOnBrush", "#3A3A3F>#232327" }, new[] { "PanelOnLineBrush", "#33000000" }, new[] { "PanelOnInkBrush", "#FFFFFF" },
            new[] { "ToggleTrackBrush", "#17000000" }, new[] { "ToggleLineBrush", "#33000000" }, new[] { "ToggleThumbBrush", "#77777F" },
            new[] { "ToggleLineHoverBrush", "#59000000" }, new[] { "ToggleThumbHoverBrush", "#55555C" }, new[] { "InputHoverLineBrush", "#52000000" },
            new[] { "ComboItemHoverBrush", "#10000000" }, new[] { "PopupBrush", "#FBFBFC" }, new[] { "PopupLineBrush", "#D0D0D5" },
            new[] { "SliderTrackBrush", "#26000000" }, new[] { "ScrollThumbBrush", "#30000000" }, new[] { "ScrollThumbHoverBrush", "#55000000" },
            new[] { "TipBrush", "#FFFFFF" }, new[] { "TipLineBrush", "#D0D0D5" }
        };

        /// <summary>The app's own fixed colours (UI.Themed) and what they are in the light look.</summary>
        static readonly Dictionary<string, string> LightHex = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "#1D2431", "#FFFFFF" }, { "#1A202C", "#FFFFFF" }, { "#181E29", "#FFFFFF" }, { "#0D1118", "#F6F6F8" },
            { "#3C3F50", "#B9B9C0" }, { "#4A4D5C", "#BDBDC4" }, { "#3A4660", "#AEAEB6" }, { "#2A3A55", "#C6C6CC" }, { "#33485F", "#B9B9C0" },
            { "#2E374A", "#D8D8DD" }, { "#242C3B", "#E5E5E9" },
            { "#0FFFFFFF", "#0B000000" }, { "#12FFFFFF", "#10000000" }, { "#14FFFFFF", "#0F000000" }, { "#1AFFFFFF", "#14000000" },
            { "#1FFFFFFF", "#14000000" }, { "#2EFFFFFF", "#26000000" }, { "#38FFFFFF", "#30000000" }, { "#E6FFFFFF", "#CC1A1A1E" }
        };

        /// <summary>The same colours in the dark look: the older blue-greys, in plain grey.</summary>
        static readonly Dictionary<string, string> DarkHex = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "#1D2431", "#161618" }, { "#1A202C", "#141416" }, { "#181E29", "#121214" }, { "#0D1118", "#0D0D0F" },
            { "#3C3F50", "#3B3B40" }, { "#4A4D5C", "#4B4B51" }, { "#3A4660", "#404045" }, { "#2A3A55", "#2E2E33" }, { "#33485F", "#404045" },
            { "#2E374A", "#303035" }, { "#242C3B", "#222225" }
        };

        /// <summary>The colour picked for the app (Settings, Colour). Empty: white on black, black on white.</summary>
        public static string Colour = "";

        /// <summary>The window's own colour. The overlays have one of their own.</summary>
        public static Color Accent
        {
            get
            {
                Color c;
                if (ColorPick.TryParse(Colour, out c)) return Light ? Shown(c) : Seen(c);
                return Light ? Color.FromRgb(0x1C, 0x1C, 0x1F) : Color.FromRgb(0xF4, 0xF4, 0xF6);
            }
        }
        public static string AccentHex { get { return ColorPick.ToHex(Accent); } }

        /// <summary>Your colour as it looks on black (the startup window is always dark), or null without one.</summary>
        public static Color? OnBlack { get { Color c; return ColorPick.TryParse(Colour, out c) ? Seen(c) : (Color?)null; } }

        /// <summary>A very dark colour made light enough to see on black.</summary>
        static Color Seen(Color c)
        {
            for (int i = 0; i < 20 && ColorPick.Luminance(c) < AppSettings.TooDark; i++) c = Ink.Mix(c, Colors.White, 0.08);
            return c;
        }

        static Brush Make(string s)
        {
            string[] p = s.Split('>');
            Color a = (Color)ColorConverter.ConvertFromString(p[0]);
            Brush b = p.Length == 1 ? (Brush)new SolidColorBrush(a) : new LinearGradientBrush(a, (Color)ColorConverter.ConvertFromString(p[1]), new Point(0, 0), new Point(0.6, 1));
            b.Freeze();
            return b;
        }

        public static string Map(string hex)
        {
            string m;
            return (Light ? LightHex : DarkHex).TryGetValue(hex, out m) ? m : hex;
        }

        /// <summary>Does Windows use light mode for apps? (Settings, Personalisation, Colours)</summary>
        public static bool WindowsIsLight()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    return v is int && (int)v == 1;
                }
            }
            catch { return false; }
        }

        public static bool WantsLight(string mode) { return mode == "light" || (mode == "system" && WindowsIsLight()); }

        /// <summary>Puts the look in place for everything built from now on ("dark", "light" or "system").</summary>
        public static void Apply(string mode)
        {
            bool light = WantsLight(mode);
            Light = light;
            var res = Application.Current.Resources;
            foreach (var kv in LightBrushes)
            {
                if (light) res[kv[0]] = Make(kv[1]);
                else res.Remove(kv[0]);
            }
            Core.SetAccentBrushes(Accent);
        }

        /// <summary>The accent as Sovereign shows it: a bright colour is deepened on the light look so it still reads on white.</summary>
        public static Color Shown(Color c)
        {
            if (!Light) return c;
            double l = ColorPick.Luminance(c);
            if (l < 0.3) return c;
            double k = Math.Max(0.62, Math.Min(1, 0.3 / l + 0.25));
            return Color.FromRgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k));
        }

        public static void TitleBar(Window w)
        {
            try { Native.TitleBar(new WindowInteropHelper(w).Handle, !Light); } catch { }
        }
    }

    partial class MainWindow
    {
        /// <summary>How the app itself looks: dark or light, its colour, how big it is, and in which language.</summary>
        void LookRows(StackPanel body)
        {
            var S = core.S;
            // once the list it was picked from has closed: the whole window is made again
            Action later = () => Dispatcher.BeginInvoke(new Action(Restyle), System.Windows.Threading.DispatcherPriority.Background);
            body.Children.Add(UI.Row("Look", null,
                UI.Segmented(new[] { new[] { "dark", "Dark" }, new[] { "light", "Light" }, new[] { "system", "Match Windows" } }, S.Theme, v => SetTheme(v))));
            var dots = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var p in StyleColours)
            {
                string hex = p[0];
                var dot = new System.Windows.Shapes.Ellipse { Width = 18, Height = 18, Fill = UI.Hex(hex.Length > 0 ? hex : Themes.Light ? "#1C1C1F" : "#F4F4F6") };
                var ring = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(2), Background = Brushes.Transparent, Child = dot, Tag = "style" + hex,
                    Margin = new Thickness(0, 0, 3, 0), Cursor = System.Windows.Input.Cursors.Hand, ToolTip = hex.Length == 0 && Themes.Light ? "Black" : p[1], BorderBrush = S.StyleColour == hex ? UI.B("TextBrush") : Brushes.Transparent };
                ring.MouseLeftButtonUp += (s, e) => { S.StyleColour = hex; later(); };
                dots.Children.Add(ring);
            }
            var any = ColorPick.Button(S.StyleColour.Length > 0 ? S.StyleColour : "#FFFFFF", null, h => { S.StyleColour = h; later(); });
            any.Margin = new Thickness(7, 0, 0, 0);
            dots.Children.Add(any);
            body.Children.Add(UI.Row("Colour", null, dots));
            body.Children.Add(UI.Row("Menu scale", "?How big this window and everything in it is.", UI.Combo(Zoom.MenuItems(S.MenuScale), S.MenuScale.ToString(), v => { S.MenuScale = int.Parse(v); later(); }, 170)));
            body.Children.Add(UI.Row("Windows scale", "?The small windows: the one at the start, the menu by the clock and the pop-ups.", UI.Combo(Zoom.SmallItems(S.WindowScale), S.WindowScale.ToString(), v => { S.WindowScale = int.Parse(v); later(); }, 170)));
            body.Children.Add(UI.Row("Language", null, UI.Combo(Lang.All, S.Language, v => { S.Language = v; later(); }, 170)));
            body.Children.Add(UI.Row("Open first", "?What the window at the start opens by itself.", UI.Segmented(OpenItems, S.OpenFirst, v => { S.OpenFirst = v; Changed(); })));
        }

        /// <summary>The app's own colours to pick from: nothing first, which is white (black on the light look).</summary>
        internal static readonly string[][] StyleColours = new[] { new[] { "", "White" } }.Concat(AccentPresets.Where(p => p[0] != "#FFFFFF")).ToArray();
        internal static readonly string[][] OpenItems = { new[] { "ask", "Ask me" }, new[] { "sovereign", "Sovereign" }, new[] { "enhancements", "Enhancements" } };

        /// <summary>Puts the look, the size and the language on this window again, and on the other one.</summary>
        internal void Restyle()
        {
            Changed();
            core.UseLook();
            Themes.TitleBar(this);
            RebuildShell();
            core.RedrawOther(this);
        }

        public void SetTheme(string mode) { core.S.Theme = mode; Restyle(); }
    }
}
