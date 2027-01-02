using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Sovereign
{
    /// <summary>One ready-made keyboard or mouse overlay.</summary>
    class Preset
    {
        public string Id, Name, Short, Group, Words = "", Desc = "";   // Short: its name where the group is already clear
        public double X = 0.012, Y = -0.03, Scale = 0.85;   // where it starts: 0..1 from the left and top, below 0 from the right and bottom
        public string Text;                 // what its buttons say to begin with (null: that can't be changed)
        public string Colour;               // its own colour; null: yours; "-": it can't be changed
        public string Base;                 // the colour of the keys or the mouse, where that can be changed
        public bool HasMouse;               // a mouse is drawn beside the keys, and you can pick another one
        public MousePhoto Photo;            // it's one of your pictures
        public bool Old;                    // only for those who have it on their screen already
        public int[] KeyCodes = new int[0]; // its keys, where you can put your own in their place
        public Func<ArtLook, FrameworkElement> Make;

        public bool HasColour { get { return Colour != "-"; } }

        public FrameworkElement Build(PresetUse use, Color accent, bool still)
        {
            var look = new ArtLook { Still = still };
            string c = use != null && use.Colour.Length > 0 ? use.Colour : Colour;
            look.C = c == null || c == "-" ? accent : ColorPick.Parse(c, accent);
            string b = use != null && use.Base.Length > 0 ? use.Base : Base;
            if (b != null) look.Base = Ink.Hex(b);
            look.Text = Text == null ? "" : use != null && use.Text != null ? use.Text : Text;
            look.Mouse = use != null && HasMouse ? use.Mouse : "";
            look.Keys = use != null && use.Keys != null && use.Keys.Length == KeyCodes.Length ? use.Keys : null;
            return Make(look);
        }

        /// <summary>Where it goes at first, at its natural size.</summary>
        public OverlayPlace Place(FrameworkElement art)
        {
            double w = Math.Max(0.02, Math.Min(1, art.Width * Scale / ArtLook.W)), h = w * art.Height / art.Width * OverlayScreen.Bounds.Width / OverlayScreen.Bounds.Height;
            Func<double, double, double> at = (p, size) => p < 0 ? 1 - size + p : p;
            return new OverlayPlace(at(X, w), at(Y, h), w).Clamped();
        }
    }

    /// <summary>A ready-made overlay you've added: where it is and what you changed about it.</summary>
    class PresetUse
    {
        public string Id = "", Colour = "", Base = "", Text, Mouse = "";   // Text null: what the preset says; Mouse: another mouse beside the keys
        public int[] Keys;   // the keys you use instead of the preset's, in its order; null: its own. Never changed in place.
        public OverlayPlace Place;
        public int Opacity = 100;
        public bool On = true;
        public const int MaxText = 60;

        public PresetUse Clone() { return (PresetUse)MemberwiseClone(); }

        /// <summary>The setting: id@left,top,width,opacity,on,colour,base,text,mouse;... (the text escaped, so it can hold anything).</summary>
        public static List<PresetUse> Parse(string s)
        {
            var list = new List<PresetUse>();
            foreach (string part in (s ?? "").Split(';'))
            {
                int at = part.IndexOf('@');
                if (at <= 0) continue;
                string id = part.Substring(0, at);
                if (Presets.Find(id) == null || list.Any(u => u.Id == id)) continue;
                var f = part.Substring(at + 1).Split(',');
                if (f.Length < 5) continue;
                int op;
                var u2 = new PresetUse { Id = id, Place = OverlayPlace.Parse(f[0] + "," + f[1] + "," + f[2], Overlays.DefaultCover), On = f[4] != "0" };
                u2.Opacity = int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out op) ? Math.Max(10, Math.Min(100, op)) : 100;
                if (f.Length > 5) u2.Colour = HexOf(f[5]);
                if (f.Length > 6) u2.Base = HexOf(f[6]);
                if (f.Length > 7 && f[7] != "-") { try { u2.Text = Clean(Uri.UnescapeDataString(f[7])); } catch { } }
                if (f.Length > 8 && (Presets.MouseOf(f[8]) != null || Presets.PhotoOf(f[8]) != null)) u2.Mouse = f[8];
                if (f.Length > 9) u2.Keys = KeysFrom(f[9], Presets.Find(id).KeyCodes);
                list.Add(u2);
            }
            return list;
        }

        public static string Format(IEnumerable<PresetUse> list)
        {
            return string.Join(";", list.Select(u => string.Format(CultureInfo.InvariantCulture, "{0}@{1},{2},{3},{4},{5},{6},{7}{8}", u.Id, u.Place, u.Opacity, u.On ? 1 : 0, u.Colour, u.Base, u.Text == null ? "-" : u.Text == "-" ? "%2D" : Uri.EscapeDataString(Clean(u.Text)), u.Mouse,
                u.Keys == null ? "" : "," + string.Join(".", u.Keys.Select(k => k.ToString("X2"))))));
        }

        static int[] KeysFrom(string s, int[] its)
        {
            var list = new List<int>();
            foreach (string one in s.Split('.'))
            {
                int k;
                if (!int.TryParse(one, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out k) || k < 8 || k > 254) return null;
                list.Add(k);
            }
            return list.Count == its.Length && !list.SequenceEqual(its) ? list.ToArray() : null;
        }

        static string HexOf(string s) { return s.Length == 7 && s[0] == '#' && s.Skip(1).All(Uri.IsHexDigit) ? s : ""; }

        public static string Clean(string s)
        {
            s = new string((s ?? "").Where(ch => !char.IsControl(ch)).ToArray());
            if (s.Length > MaxText) s = s.Substring(0, char.IsHighSurrogate(s[MaxText - 1]) ? MaxText - 1 : MaxText);
            return s;
        }
    }

    /// <summary>Every ready-made keyboard and mouse overlay Sovereign has. All of them are drawn by Sovereign, except the mice you've
    /// put pictures of in its mice folder.</summary>
    static class Presets
    {
        // its id, its name, its icon, and the short name on its button in the gallery
        public static readonly string[][] Groups =
        {
            new[] { "path", "Keys and mouse pad", "\uE7C2", "Mouse pad" }, new[] { "clicks", "Left and right click", "\uE8B0", "Clicks" }, new[] { "mice", "Mice", "\uE962", "Mice" },
            new[] { "wasd", "Just the keys", "\uE8D2", "Keys" }, new[] { "board", "Whole keyboard", "\uEC31", "Full keyboard" }
        };

        // both are only ever swapped for new ones, so another thread can go on reading the old ones
        static volatile List<Preset> all = new List<Preset>();
        static volatile Dictionary<string, Preset> byId = new Dictionary<string, Preset>();
        public static List<Preset> All { get { return all; } }

        /// <summary>Keys with a mouse beside them, and the keys for one kind of game: no longer among the looks to pick from. Whoever
        /// has one on their screen keeps it until they pick another.</summary>
        static Preset Old(Preset p) { p.Old = true; return p; }

        static volatile List<MousePhoto> photos = new List<MousePhoto>();
        public static List<MousePhoto> Photos { get { return photos; } }
        public static MousePhoto PhotoOf(string id) { return photos.FirstOrDefault(m => m.Id == id); }
        static readonly object reading = new object();

        /// <summary>Looks in the mice folder again. True when there's something new, changed or gone.</summary>
        public static bool ReadPhotos()
        {
            lock (reading)
            {
                var now = MicePhotos.Read();
                if (now.Select(m => m.File + m.Mark).SequenceEqual(photos.Select(m => m.File + m.Mark))) return false;
                var list = now.Select(m => new Preset
                {
                    Id = m.Id, Name = "Mouse · " + m.Name, Short = m.Name, Group = "mice", Words = m.Words + " mouse picture real photo png", Desc = (m.About.Length > 0 ? m.About.TrimEnd('.') : "Your picture") + ".",
                    X = 0.19, Scale = 0.95, Photo = m, Make = l => PhotoMouse.Make(m, l.C)
                }).ToList();
                list.AddRange(all.Where(p => p.Photo == null));
                byId = list.ToDictionary(p => p.Id);
                photos = now;
                all = list;
                return true;
            }
        }

        /// <summary>One of the mice: its shape, its shell, and what it's like.</summary>
        public class Mouse { public string Id, Name, Shape, Shell, Face = "", Words = "", Like = ""; }
        public static readonly List<Mouse> Mice = new List<Mouse>();

        /// <summary>One way keys can look, with the mouse that goes with it.</summary>
        class Look
        {
            public string Id, Name, Style, Colour, Base, Mouse, Words;
            public Look(string id, string name, string style, string colour, string keys, string mouse, string words) { Id = id; Name = name; Style = style; Colour = colour; Base = keys; Mouse = mouse; Words = words; }
        }

        static readonly Look[] Looks =
        {
            new Look("dark", "Dark", "flat", null, "#151515", "m-egg", "simple plain black normal"),
            new Look("white", "All white", "white", null, "#FFFFFF", "m-egg-white", "simple plain light normal"),
            new Look("light", "Light up", "link", "#47BD61", "#1A1A1A", "m-low", "simple green pop glow"),
            new Look("rounded", "Rounded", "dark", null, "#10141C", "m-ergo", "simple plain black soft"),
            new Look("glow", "Boxes with a glow", "boxes", "#9380B0", "#151515", "m-egg", "purple simple glow"),
            new Look("thin", "Thin lines", "thin", "-", null, "m-egg", "simple white outline clear"),
            new Look("letters", "Just letters", "letters", null, null, "m-egg", "simple no boxes text"),
            new Look("round", "Round", "round", null, "#151515", "m-small", "circle simple"),
            new Look("glass", "Glass", "glass", "-", null, "m-egg", "clear see through"),
            new Look("outline", "Outline", "outline", null, null, "m-egg", "line clear"),
            new Look("neon", "Neon blue", "neon", "#3CE0FF", null, "m-egg", "glow cyan light"),
            new Look("neon-pink", "Neon pink", "neon", "#FF4FD8", null, "m-egg", "glow magenta light"),
            new Look("neon-green", "Neon green", "neon", "#7CFF6B", null, "m-egg", "glow lime light"),
            new Look("neon-red", "Neon red", "neon", "#FF4D5E", null, "m-wings", "glow light"),
            new Look("rgb", "RGB", "rgb", "-", null, "m-wings", "rainbow gaming colours lights"),
            new Look("caps", "Keycaps, white", "caps", null, "#F4F5F8", "m-ergo-white", "mechanical real 3d"),
            new Look("caps-black", "Keycaps, black", "caps", null, "#2A2E38", "m-ergo", "mechanical real 3d"),
            new Look("caps-pink", "Keycaps, pink", "caps", "#FF5C9E", "#FBD3E4", "m-egg-pink", "mechanical real 3d cute"),
            new Look("caps-blue", "Keycaps, blue", "caps", "#2F6BFF", "#CFE3FF", "m-low-white", "mechanical real 3d pastel"),
            new Look("caps-beige", "Keycaps, beige", "caps", "#C8643C", "#E6DCC6", "m-retro", "mechanical real 3d retro old 90s"),
            new Look("pixel", "Pixel", "pixel", "#FFCB3D", "#3A3F58", "m-retro", "8 bit retro blocky"),
            new Look("candy", "Candy", "candy", "-", null, "m-egg", "cute colourful rainbow"),
            new Look("paper", "Ink", "paper", "-", null, "m-egg", "black and white manga comic"),
            new Look("arcade", "Arcade", "arcade", "-", null, "m-small", "colourful round buttons stick")
        };

        /// <summary>The colours the main looks come in, after the one they're made in. No colour: yours.</summary>
        static readonly string[][] Tints =
        {
            new[] { "blue", "Blue", "#3F83F8" }, new[] { "sky", "Light blue", "#2FB4E9" }, new[] { "purple", "Purple", "#8B5CF6" }, new[] { "pink", "Pink", "#E8559E" }, new[] { "red", "Red", "#E5484D" },
            new[] { "orange", "Orange", "#EE8434" }, new[] { "yellow", "Yellow", "#E3B52B" }, new[] { "white", "White", "#E4E8EE" }, new[] { "mine", "Your colour", null }
        };

        static Look Tinted(Look k, string[] tint) { return new Look(k.Id + "-" + tint[0], tint[1], k.Style, tint[2], k.Base, k.Mouse, k.Words.Replace("green", "").Replace("purple", "") + " " + tint[1].ToLowerInvariant()); }

        /// <summary>The look every one of the main ones is a colour of: keys that turn green, grow and glow.</summary>
        static IEnumerable<Look> LightUp(params string[] tints)
        {
            var k = LookOf("light");
            yield return new Look("light", "Green", k.Style, k.Colour, k.Base, k.Mouse, k.Words);
            foreach (var t in Tints) if (tints.Length == 0 || tints.Contains(t[0])) yield return Tinted(k, t);
        }

        public static Preset Find(string id) { Preset p; return id != null && byId.TryGetValue(id, out p) ? p : null; }
        public static Mouse MouseOf(string id) { return Mice.FirstOrDefault(m => m.Id == id); }
        static Look LookOf(string id) { return Looks.First(l => l.Id == id); }

        static Presets()
        {
            MakeMice();
            Both();
            Path();
            Clicks();
            Wasd();
            Boards();
            Games();
            ReadPhotos();
        }

        static Preset Add(string group, string id, string name, string inGroup, string words, string desc, Func<ArtLook, FrameworkElement> make)
        {
            var p = new Preset { Id = id, Name = name, Short = inGroup, Group = group, Words = words, Desc = desc, Make = make };
            byId.Add(id, p);
            all.Add(p);
            return p;
        }

        /// <summary>Keys in one of the looks, with its mouse beside them when mouse is on.</summary>
        static Preset Keys(string group, string id, string name, string inGroup, string layout, Look k, bool mouse, string words, string desc, string text = null)
        {
            var p = Add(group, id, name, inGroup, words + " " + k.Words, desc, l => new KeysView(layout, k.Style, mouse ? Beside(k, l) : null, l, text != null ? l.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries) : null));
            p.Colour = k.Colour;
            p.Base = k.Base;
            p.Text = text;
            p.HasMouse = mouse;
            var its = group == "board" ? new int[0] : KeysView.KeysOf(layout);
            if (its.Length <= 20) p.KeyCodes = its;
            if (layout[0] == '=') p.Scale = 1;   // these are made to the pixel
            return p;
        }

        /// <summary>The mouse beside the keys, drawn the way the keys are.</summary>
        static FrameworkElement Beside(Look k, ArtLook l)
        {
            var photo = PhotoOf(l.Mouse);
            if (photo != null) return PhotoMouse.Make(photo, k.Style == "rgb" ? Ink.Hex("#FF4FD8") : l.C);
            var own = MouseOf(k.Mouse);
            var picked = MouseOf(l.Mouse);
            string shape = (picked ?? own).Shape;
            Color dark = Ink.Hex("#1B2538");
            switch (k.Style)
            {
                case "thin": return new MouseView(shape, Colors.Black, Colors.White, "line");
                case "outline": case "neon": return new MouseView(shape, Colors.Black, l.C, "line");
                case "paper": return new MouseView(shape, Colors.White, Ink.Hex("#14161C"), "flat");
                case "candy": return new MouseView(shape, Ink.Hex("#8FD0FF"), Colors.White, "flat");
                case "glass": return new MouseView(shape, dark, Colors.White, "flat");
                case "arcade": return new MouseView(shape, Ink.Hex("#11141F"), Ink.Bright[4], "flat");
                case "pixel": case "link": case "boxes": case "letters": case "round": return new MouseView(shape, l.Base ?? Ink.Hex("#14161C"), l.C, "flat");
                case "rgb": return new MouseView(shape, Ink.Hex((picked ?? own).Shell ?? "#16181F"), Ink.Hex("#FF4FD8"));
            }
            // a real-looking one: in its own colour, or the keys' colour when you've changed that
            string shell = picked != null ? picked.Shell : k.Base != null && l.Base != Ink.Hex(k.Base) ? null : own.Shell;
            return new MouseView(shape, shell != null ? Ink.Hex(shell) : l.Base ?? dark, l.C, picked != null ? picked.Face : "");
        }

        // ------------------------------------------------------------ mice
        static void MakeMice()
        {
            Action<string, string, string, string, string, string> mouse = (id, name, shape, shell, words, like) => Mice.Add(new Mouse { Id = id, Name = name, Shape = shape, Shell = shell, Words = words, Like = like });
            const string egg = "Like a Superlight", low = "Like a Viper", ergo = "Like a DeathAdder", start = "Like a G203 or G305", holes = "Like a Model O", small = "Like a Model O-", frame = "Like a Finalmouse", rest = "Like a Basilisk", wings = "Like a G502";
            const string eggW = "superlight gpro g pro logitech wireless symmetrical", lowW = "viper razer v2 v3 pro ambidextrous fk zowie", ergoW = "deathadder razer v3 ec2 zowie ergonomic xm2", startW = "g203 g102 g305 g304 lightspeed logitech prodigy budget cheap",
                holesW = "model o glorious holes honeycomb", smallW = "mini fingertip orochi model o minus d", frameW = "finalmouse ultralight starlight pulsar magnesium", restW = "basilisk razer ergonomic v3", wingsW = "g502 logitech hero heavy angular x";
            mouse("m-egg", "Light, black", "egg", "#1E2127", eggW, egg);
            mouse("m-egg-white", "Light, white", "egg", "#EDEFF3", eggW, egg);
            mouse("m-egg-pink", "Light, pink", "egg", "#F08DB4", eggW + " magenta", egg);
            mouse("m-egg-red", "Light, red", "egg", "#C2303B", eggW, egg);
            mouse("m-start", "Everyday, black", "start", "#202329", startW, start);
            mouse("m-start-white", "Everyday, white", "start", "#ECEEF2", startW, start);
            mouse("m-start-blue", "Everyday, blue", "start", "#2F62C9", startW, start);
            mouse("m-start-lilac", "Everyday, lilac", "start", "#B9A3E3", startW + " purple", start);
            mouse("m-ergo", "Right-hand, black", "ergo", "#1C1E23", ergoW, ergo);
            mouse("m-ergo-white", "Right-hand, white", "ergo", "#EDEEF2", ergoW, ergo);
            mouse("m-ergo-pink", "Right-hand, pink", "ergo", "#F3A6C4", ergoW + " quartz", ergo);
            mouse("m-low", "Low, black", "low", "#1B1D22", lowW, low);
            mouse("m-low-white", "Low, white", "low", "#ECEEF2", lowW, low);
            mouse("m-low-green", "Low, green", "low", "#2E8F57", lowW, low);
            mouse("m-wings", "Sharp edges, black", "wings", "#1C1F25", wingsW, wings);
            mouse("m-wings-white", "Sharp edges, white", "wings", "#E9EBEF", wingsW, wings);
            mouse("m-holes", "Honeycomb, black", "holes", "#24272E", holesW, holes);
            mouse("m-holes-white", "Honeycomb, white", "holes", "#E9EBF0", holesW, holes);
            mouse("m-holes-pink", "Honeycomb, pink", "holes", "#F2A3C6", holesW, holes);
            mouse("m-small", "Small, black", "small", "#1E2127", smallW, small);
            mouse("m-small-white", "Small, white", "small", "#EDEFF3", smallW, small);
            mouse("m-small-red", "Small, red", "small", "#C3313C", smallW, small);
            mouse("m-frame", "Skeleton, dark", "frame", "#2B2F38", frameW, frame);
            mouse("m-frame-white", "Skeleton, white", "frame", "#E6E8ED", frameW, frame);
            mouse("m-rest", "Thumb rest, black", "rest", "#1D2026", restW, rest);
            mouse("m-rest-white", "Thumb rest, white", "rest", "#EBEDF1", restW, rest);
            mouse("m-grid", "Twelve side buttons", "grid", "#1B1D22", "naga razer mmo scimitar corsair g600 thumb", "Like a Naga");
            mouse("m-big", "Big, black", "big", "#23262D", "deathadder ec1 zowie intellimouse ergonomic large", "Like a Zowie EC1");
            mouse("m-master", "Tall, grey", "master", "#3A3E47", "mx master logitech office work 3s", "Like an MX Master");
            mouse("m-ball", "Trackball", "ball", "#2A2E37", "ergo mx logitech ball thumb", "Like an MX Ergo");
            mouse("m-slim", "Slim, white", "slim", "#EEF0F4", "magic apple pebble travel flat", "Like a Magic Mouse");
            mouse("m-office", "Office", "office", "#2C3038", "classic basic cable wired dell hp", "Plain, with a cable");
            mouse("m-retro", "Beige", "retro", "#D9CFB8", "old 90s classic vintage cable two buttons", "Like the nineties");
            Mice.Add(new Mouse { Id = "m-line", Name = "Outline", Shape = "egg", Face = "line", Words = "simple icon plain", Like = "Just lines" });
            Mice.Add(new Mouse { Id = "m-flat", Name = "Flat, dark", Shape = "egg", Shell = "#1A1D24", Face = "flat", Words = "simple icon plain", Like = "A simple drawing" });
            Mice.Add(new Mouse { Id = "m-flat-white", Name = "Flat, white", Shape = "egg", Shell = "#FFFFFF", Face = "flat", Words = "simple icon plain", Like = "A simple drawing" });
            foreach (var each in Mice)
            {
                var m = each;
                var p = Add("mice", m.Id, "Mouse · " + m.Name, m.Name, m.Words + " mouse", m.Like + ".", l => new MouseView(m.Shape, l.Base ?? Colors.Black, l.C, m.Face));
                p.Base = m.Shell;
                p.X = 0.19;
                p.Scale = 0.95;
            }
        }

        // ------------------------------------------------------------ the keys round WASD, or just WASD, with a mouse
        static void Both()
        {
            foreach (var k in Looks) Old(Keys("wasd", "wm-" + k.Id, "WASD and mouse · " + k.Name, k.Name + ", with a mouse", "wasd", k, true, "movement space keyboard", "W, A, S, D and space, and your mouse."));
            foreach (var k in Looks) Old(Keys("wasd", "km-" + k.Id, "Keys and mouse · " + k.Name, k.Name + ", more keys and a mouse", "left", k, true, "tab shift ctrl q e r f numbers keyboard", "The keys round WASD, and your mouse."));
            foreach (string id in new[] { "dark", "white", "light", "neon", "rgb", "caps", "caps-black" })
            {
                var k = LookOf(id);
                Old(Keys("wasd", "hm-" + k.Id, "More keys and mouse · " + k.Name, k.Name + ", left half and a mouse", "half", k, true, "esc tab caps shift ctrl alt keyboard left half", "The whole left side of your keyboard, and your mouse.")).Scale = 0.75;
            }
            foreach (string id in new[] { "dark", "light", "white", "neon", "caps" })
            {
                var k = LookOf(id);
                Old(Keys("wasd", "wc-" + k.Id, "WASD and clicks · " + k.Name, k.Name + ", with buttons", "wasd-lr", k, false, "movement space lmb rmb click keyboard mouse", "W, A, S, D and space, with your left and right mouse buttons under them."));
            }
            foreach (string id in new[] { "dark", "light", "rounded" })
            {
                var k = LookOf(id);
                Old(Keys("wasd", "wcps-" + k.Id, "WASD and CPS · " + k.Name, k.Name + ", with CPS", "wasd-cps", k, false, "movement lmb rmb cps clicks per second pvp keyboard mouse", "WASD, your clicks, and how many you do a second."));
            }
        }

        // ------------------------------------------------------------ with the path the mouse takes
        static void Path()
        {
            const string words = "mouse path trail aim movement keyboard distance", desc = "The keys round WASD, your clicks and wheel, and the path your mouse takes.";
            foreach (var k in LightUp()) Keys("path", "kp-" + k.Id, "Keys and mouse pad · " + k.Name, k.Name, "=link", k, false, words + " tab shift ctrl", desc);
            foreach (var k in LightUp("blue", "purple", "pink", "red", "white", "mine")) Keys("path", "hp-" + k.Id, "More keys and mouse pad · " + k.Name, k.Name + ", more keys", "=half", k, false, words + " esc caps left half", "The whole left side of your keyboard, your clicks, and the path your mouse takes.");
            foreach (var k in LightUp("blue", "purple", "pink", "red", "white", "mine")) Keys("path", "wp-" + k.Id, "WASD and mouse pad · " + k.Name, k.Name + ", WASD", "=wasd", k, false, words, "WASD, your clicks, and the path your mouse takes.");
            foreach (var k in LightUp("blue", "purple", "red", "mine")) Keys("path", "pc-" + k.Id, "Mouse pad and clicks · " + k.Name, k.Name + ", no keys", "=pad", k, false, words + " lmb rmb", "The path your mouse takes, with its buttons above.");
            // the same keys in the other looks
            foreach (string id in new[] { "dark", "white", "rounded", "glow", "glass", "thin", "outline", "neon", "neon-pink", "neon-green", "neon-red", "rgb", "caps", "caps-black", "caps-pink", "pixel", "paper" })
            {
                var k = LookOf(id);
                Keys("path", "kp-" + k.Id, "Keys and mouse pad · " + k.Name, k.Name, "=link", k, false, words + " tab shift ctrl", desc);
            }
        }

        // ------------------------------------------------------------ the mouse buttons as boxes
        static void Clicks()
        {
            const string words = "lmb rmb mouse button click";
            var glow = LookOf("glow");
            Keys("clicks", "lr-glow", "Left and right · Boxes with a glow", "Purple", "=lr", glow, false, words, "Your left and right mouse buttons.", "LMB RMB");
            foreach (var t in Tints)
            {
                if (t[0] == "purple") continue;
                var k = Tinted(glow, t);
                Keys("clicks", "lr-" + k.Id, "Left and right · " + k.Name, k.Name, "=lr", k, false, words, "Your left and right mouse buttons.", "LMB RMB");
            }
            Keys("clicks", "lmr-glow", "Left, wheel, right · Boxes with a glow", "Purple, with the wheel", "=lmr", glow, false, words + " mmb middle scroll", "With the wheel button in the middle.", "LMB MMB RMB");
            Keys("clicks", "five-glow", "All five buttons · Boxes with a glow", "Purple, all five", "=five", glow, false, words + " mmb side m4 m5", "Left, wheel, right and the two side buttons.", "LMB MMB RMB M4 M5");
            foreach (var k in LightUp()) Keys("clicks", "lr-" + k.Id, "Left and right, light up · " + k.Name, k.Name + ", light up", "=lr", k, false, words, "Your left and right mouse buttons.", "LMB RMB");
            foreach (string id in new[] { "dark", "white", "rounded", "thin", "letters", "round", "glass", "outline", "neon", "neon-pink", "rgb", "caps", "caps-black", "pixel", "candy", "paper" })
            {
                var k = LookOf(id);
                Keys("clicks", "lr-" + k.Id, "Left and right · " + k.Name, k.Name, "lr", k, false, words, "Your left and right mouse buttons.", "LMB RMB");
            }
            var dark = LookOf("dark");
            Keys("clicks", "lr-bar", "Left and right · Bar", "Low and wide", "lr-wide", dark, false, words, "Your left and right mouse buttons, low and wide.", "LMB RMB");
            Keys("clicks", "lr-l", "Left and right · L and R", "L and R", "lr", dark, false, words, "Your left and right mouse buttons.", "L R");
            Keys("clicks", "lmr", "Left, wheel, right", "With the wheel", "lmr", dark, false, words + " mmb middle scroll", "With the wheel button in the middle.", "LMB MMB RMB");
            Keys("clicks", "five", "All five mouse buttons", "All five buttons", "five", dark, false, words + " mmb side m4 m5", "Left, wheel, right and the two side buttons.", "LMB MMB RMB M4 M5");
            Keys("clicks", "lr-cps", "Left and right with CPS", "With CPS", "lr-cps", dark, false, words + " cps clicks per second", "With your clicks a second under each.", "LMB RMB");
            Keys("clicks", "lr-cps-light", "Left and right with CPS · Light up", "Light up, with CPS", "lr-cps", LookOf("light"), false, words + " cps clicks per second", "With your clicks a second under each.", "LMB RMB");
            Add("clicks", "cps", "Clicks a second", "Clicks a second", "cps counter click speed", "How many left and right clicks you did in the last second.", l => new CountView(true, l.C, l.Still));
            Add("clicks", "kpm", "Keys a minute", "Keys a minute", "apm counter speed typing", "How many keys you pressed in the last minute. Only the number, never which ones.", l => new CountView(false, l.C, l.Still));
        }

        static void Wasd()
        {
            foreach (var k in LightUp()) Keys("wasd", "k-" + k.Id, "Keys round WASD · " + k.Name, k.Name, "=keys", k, false, "tab shift ctrl q e r f numbers", "WASD and the keys round it.");
            foreach (var k in LightUp("blue", "purple", "red", "mine")) Keys("wasd", "kl-" + k.Id, "Keys round WASD and clicks · " + k.Name, k.Name + ", with buttons", "=keys-lr", k, false, "tab shift ctrl q e r f lmb rmb mouse", "WASD and the keys round it, with your mouse buttons.");
            foreach (var k in Looks) Keys("wasd", "w-" + k.Id, "WASD · " + k.Name, k.Id == "light" ? "Green, WASD" : k.Name, "wasd", k, false, "movement keys space jump", "W, A, S, D and the space bar.");
            var dark = LookOf("dark");
            Keys("wasd", "wasd-only", "WASD, no space", "No space bar", "wasd-only", dark, false, "movement keys", "Just W, A, S and D.");
            Keys("wasd", "left", "Keys round WASD", "Keys round WASD", "left", dark, false, "tab shift ctrl q e r f numbers", "WASD and the keys round it.");
            Keys("wasd", "left-lr", "Keys round WASD and clicks", "Keys round WASD, with buttons", "left-lr", dark, false, "tab shift ctrl q e r f lmb rmb mouse", "WASD and the keys round it, with your mouse buttons.");
            Keys("wasd", "space", "Space bar", "Space bar", "space", dark, false, "jump", "Just the space bar.");
            Keys("wasd", "arrows", "Arrow keys", "Arrow keys", "arrows", dark, false, "up down left right", "The four arrow keys.");
            Keys("wasd", "arrows-neon", "Arrow keys · Neon", "Arrow keys, neon", "arrows", LookOf("neon-green"), false, "up down left right", "The four arrow keys.");
        }

        // ------------------------------------------------------------ every key
        static void Boards()
        {
            const string warn = " It shows everything you type, passwords too, so hide it before you type one.";
            foreach (string id in new[] { "light", "dark", "white", "rounded", "outline", "neon", "neon-pink", "rgb", "caps", "caps-black", "caps-pink", "caps-blue", "caps-beige", "pixel", "candy", "paper" })
            {
                var k = LookOf(id);
                Keys("board", "b-" + k.Id, "Whole keyboard · " + k.Name, k.Name, "board", k, false, "60 percent full typing every key", "Every letter and number." + warn).Scale = 0.7;
            }
            foreach (string id in new[] { "dark", "white", "rgb", "caps", "caps-black", "neon" })
            {
                var k = LookOf(id);
                Keys("board", "bm-" + k.Id, "Whole keyboard and mouse · " + k.Name, k.Name + ", with a mouse", "board", k, true, "60 percent full typing every key", "Every letter and number, and your mouse." + warn).Scale = 0.65;
            }
            foreach (string id in new[] { "dark", "rgb", "caps", "caps-black" })
            {
                var k = LookOf(id);
                Keys("board", "t-" + k.Id, "Big keyboard · " + k.Name, k.Name + ", with F keys and arrows", "tkl", k, false, "tkl 80 percent full typing f1 arrows every key", "Every key but the number pad." + warn).Scale = 0.6;
            }
            Keys("board", "numpad", "Number pad", "Number pad", "pad-num", LookOf("dark"), false, "numpad numbers", "The number pad.");
        }

        // ------------------------------------------------------------ the keys a kind of game uses
        static void Games()
        {
            Action<string, string, string, string, bool, string, string, string> game = (id, name, layout, look, mouse, colour, words, desc) =>
            {
                var p = Old(Keys("wasd", id, name, name, layout, LookOf(look), mouse, words, desc));
                if (colour != null) p.Colour = colour;
            };
            game("g-shooter", "Shooter", "shooter", "rounded", true, "#FF5C5C", "fps gun reload crouch aim rivals", "WASD, 1 to 4, QERFGCV, mouse.");
            game("g-sword", "Sword fighting", "sword", "caps-black", false, "#FF5C5C", "pvp cps clicks duel blade", "WASD, 1 to 3, clicks and CPS.");
            game("g-obby", "Obby", "move", "outline", false, null, "parkour jump shift lock tower", "WASD, space and shift lock.");
            game("g-build", "Building", "build", "pixel", false, "#7CD957", "block craft hotbar bedwars place break", "WASD, 1 to 9 and clicks.");
            game("g-numbers", "Item slots", "numbers", "glass", false, null, "1 2 3 4 5 6 7 8 9 hotbar inventory", "The numbers 1 to 9.");
            game("g-race", "Racing", "race", "outline", false, "#FF7A45", "arrows drift boost kart car", "Arrow keys, shift and space.");
            game("g-drift", "Driving", "drive", "caps", false, null, "car wasd brake handbrake drift", "WASD, shift and space.");
            game("g-fight", "Fighting", "fight", "arcade", false, null, "arcade stick punch kick battlegrounds", "WASD, and UIO JKL to hit.");
            game("g-ability", "Abilities", "ability", "caps", true, null, "q w e r moba league", "QWER, DFB and mouse.");
            game("g-moves", "Move set", "moves", "rounded", true, "#FFB03D", "battlegrounds 1 2 3 4 dash block ultimate anime", "1 to 4, QWER, ASDF, G, mouse.");
            game("g-rhythm", "Rhythm, 4 keys", "rhythm", "arcade", false, null, "d f j k four lanes osu mania music funky friday", "D F J K.");
            game("g-lanes", "Rhythm, arrow keys", "lanes", "arcade", false, null, "left down up right four lanes fnf music funky friday", "Left, down, up, right.");
            game("g-rhythm5", "Rhythm, 5 keys", "rhythm5", "arcade", false, null, "five lanes osu mania music", "D F, space, J K.");
            game("g-rhythm6", "Rhythm, 6 keys", "rhythm6", "arcade", false, null, "six lanes osu mania music", "S D F J K L.");
            game("g-rhythm-caps", "Rhythm, 4 keycaps", "rhythm", "caps", false, null, "d f j k four lanes osu mania music funky friday", "D F J K.");
            game("g-rhythm7", "Rhythm, 7 keys", "rhythm7", "arcade", false, null, "seven lanes osu mania music", "S D F, space, J K L.");
            game("g-two", "osu!, two keys", "two", "candy", false, null, "z x osu rhythm", "Z X.");
            game("g-two-mouse", "osu!, keys and mouse", "two", "neon-pink", true, null, "z x osu rhythm", "Z X and your mouse.");
        }
    }
}
