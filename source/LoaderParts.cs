using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace Sovereign
{
    /// <summary>Pieces the menu by the clock and the profile page use too, your pictures, and the list of what's new (Settings, About).</summary>
    partial class LoaderWindow
    {
        static Color ParseColor(string hex)
        {
            try { return (Color)ColorConverter.ConvertFromString(string.IsNullOrEmpty(hex) ? "#5AB4FF" : hex); }
            catch { return Color.FromRgb(0x5A, 0xB4, 0xFF); }
        }

        internal static TextBlock Text(string text, double size, string brush, bool strong = false)
        {
            return new TextBlock { Text = text, FontSize = size, Foreground = UI.B(brush), FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        }

        internal static T Put<T>(T e, int column, Thickness margin) where T : FrameworkElement { Grid.SetColumn(e, column); e.Margin = margin; return e; }

        static Border Line() { return new Border { Height = 1, Background = UI.B("SoftLineBrush"), VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false }; }
        internal static Border Break() { return new Border { Height = 1, Background = UI.B("SoftLineBrush"), Margin = new Thickness(10, 5, 10, 5) }; }

        internal static Grid Columns(params GridLength[] widths)
        {
            var g = new Grid();
            foreach (var w in widths) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            return g;
        }
        internal static readonly GridLength Star = new GridLength(1, GridUnitType.Star);

        static Grid MenuLine(string glyph, string text, FrameworkElement end)
        {
            var g = Columns(new GridLength(30), Star, GridLength.Auto);
            var i = UI.Glyph(glyph, 14);
            i.HorizontalAlignment = HorizontalAlignment.Left; i.Foreground = UI.B("DimBrush");
            g.Children.Add(i);
            g.Children.Add(Put(Text(text, 13, "TextBrush"), 1, new Thickness(0)));
            g.Children.Add(Put(end, 2, new Thickness(0)));
            return g;
        }

        internal static Button MenuRow(string glyph, string text, FrameworkElement end, Action click)
        {
            var b = new Button { Style = UI.S("GhostBtn"), Content = MenuLine(glyph, text, end), Height = 34, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 0, 10, 0) };
            AutomationProperties.SetName(b, text);
            b.Click += (s, e) => click();
            return b;
        }

        // ------------------------------------------------------------ what's new
        static Brush TagBrush(string tag)
        {
            if (Themes.Light) return UI.Hex(tag == "Added" ? "#2F7A4F" : tag == "Fixed" ? "#3A5F99" : "#A8434B");
            return UI.Hex(tag == "Added" ? "#8DB79B" : tag == "Fixed" ? "#8FA6CC" : "#CC8A8E");
        }

        internal static StackPanel NewsList(int versions)
        {
            var list = new StackPanel();
            var last = News.All.Take(versions).ToArray();
            foreach (var v in last)
            {
                var first = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, v == last[0] ? 2 : 14, 0, 6) };
                first.Children.Add(Text(v.Number, 13, "TextBrush", true));
                var date = Text(v.Date, 11.5, "MutedBrush");
                date.Margin = new Thickness(10, 1, 0, 0);
                first.Children.Add(date);
                list.Children.Add(first);
                foreach (var l in v.Lines)
                {
                    var line = Columns(new GridLength(70), Star);
                    line.Margin = new Thickness(0, 3, 0, 3);
                    var tag = Text(l[0], 12, "DimBrush", true);
                    tag.Foreground = TagBrush(l[0]); tag.VerticalAlignment = VerticalAlignment.Top;
                    line.Children.Add(tag);
                    var what = Text(l[1], 12.5, "TextBrush");
                    what.TextWrapping = TextWrapping.Wrap; what.TextTrimming = TextTrimming.None;
                    line.Children.Add(Put(what, 1, new Thickness(0)));
                    list.Children.Add(line);
                }
                if (v != last[last.Length - 1]) { var under = Line(); under.Margin = new Thickness(0, 12, 0, 0); list.Children.Add(under); }
            }
            return list;
        }

        // ------------------------------------------------------------ pictures
        const double BannerH = 128;

        internal static Grid BannerArt(string path, double round = 0)
        {
            var g = new Grid { Height = BannerH };
            ImageSource img = UI.LoadImage(path, 1200);
            if (img != null) { g.Children.Add(new Border { CornerRadius = new CornerRadius(11, 11, round, round), Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill } }); return g; }
            // without a picture: soft light on glass, and a faint crown
            var b = new LinearGradientBrush(Ink.Hex("#3C3D43"), Ink.Hex("#141417"), new Point(0, 0), new Point(1, 1));
            b.Freeze();
            g.Children.Add(new Border { CornerRadius = new CornerRadius(11, 11, round, round), Background = b });
            foreach (var at in new[] { new[] { 0.16, 0.1, 0.42, 0.95, 0.16 }, new[] { 0.74, 0.95, 0.36, 0.9, 0.11 } })
            {
                var glow = new RadialGradientBrush { Center = new Point(at[0], at[1]), GradientOrigin = new Point(at[0], at[1]), RadiusX = at[2], RadiusY = at[3] };
                glow.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(255 * at[4]), 255, 255, 255), 0));
                glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
                glow.Freeze();
                g.Children.Add(new Border { CornerRadius = new CornerRadius(11, 11, round, round), Background = glow });
            }
            var clip = new Grid { ClipToBounds = true };
            var crown = new Image { Source = Icons.Mark(512), Width = 210, Height = 210, Opacity = 0.13, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -60, 34, -60) };
            RenderOptions.SetBitmapScalingMode(crown, BitmapScalingMode.HighQuality);
            clip.Children.Add(crown);
            g.Children.Add(clip);
            return g;
        }

        internal static Func<string> Picker;    // the self-test's, in place of Windows' file window

        static string ChoosePicture(Window owner, string title)
        {
            if (Picker != null) return Picker();
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = PictureFiles };
            return dlg.ShowDialog(owner) == true ? dlg.FileName : null;
        }

        /// <summary>A picture that's taken away: only our own copy goes, never the picture it was copied from.</summary>
        internal static void Forget(string had)
        {
            try { if (!string.IsNullOrEmpty(had) && string.Equals(Path.GetDirectoryName(had), StoreFolder ?? Paths.Roaming, StringComparison.OrdinalIgnoreCase)) File.Delete(had); } catch { }
        }
        internal static string StoreFolder;     // the self-test keeps its pictures somewhere else

        const string PictureFiles = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp", BadPicture = "Couldn't open that picture. Try a PNG or JPG.";

        /// <summary>Lets the user choose a picture and keeps a private copy of it next to the settings. Returns null if
        /// they cancel, or if the picture can't be opened (then <paramref name="failed"/> is told why, if given).</summary>
        public static string PickAvatar(Window owner, Action<string> failed) { return PickPicture(owner, "avatar", failed); }

        /// <summary>The same for either picture: "avatar" or "banner".</summary>
        public static string PickPicture(Window owner, string kind, Action<string> failed)
        {
            string chosen = ChoosePicture(owner, kind == "banner" ? "Choose a banner" : "Choose a profile picture");
            if (chosen == null) return null;
            string p = StorePicture(chosen, StoreFolder ?? Paths.Roaming, kind);
            if (p == null && failed != null) failed(BadPicture);
            return p;
        }

        public static string StoreAvatar(string source, string folder) { return StorePicture(source, folder, "avatar"); }

        /// <summary>Copies a picture into the folder as avatar&lt;ticks&gt;.ext (or banner&lt;ticks&gt;.ext), then removes the older copies there.
        /// Returns the copy, or null if the picture can't be read or copied (the old picture stays as it was).</summary>
        public static string StorePicture(string source, string folder, string kind)
        {
            try
            {
                if (UI.LoadImage(source, 64) == null) { Log.Write("Profile picture can't be opened (" + kind + "): " + Path.GetExtension(source)); return null; }
                Directory.CreateDirectory(folder);
                string dst = Path.Combine(folder, kind + DateTime.Now.Ticks + Path.GetExtension(source).ToLowerInvariant());
                File.Copy(source, dst, true);
                foreach (string old in Directory.GetFiles(folder, kind + "*"))
                    if (!string.Equals(old, dst, StringComparison.OrdinalIgnoreCase)) try { File.Delete(old); } catch { }
                return dst;
            }
            catch (Exception ex) { Log.Write("Profile picture copy failed: " + ex.Message); return null; }
        }

        // ------------------------------------------------------------ shared avatar bubble
        /// <summary>The bubble inside a thin ring in your colour, with a little gap, all within <paramref name="size"/>.</summary>
        public static FrameworkElement Avatar(string name, string color, string path, double size, bool ring)
        {
            if (!ring) return Avatar(name, color, path, size);
            double stroke = size >= 50 ? 2.5 : 2, gap = size >= 50 ? 3 : 2;
            var g = new Grid { Width = size, Height = size };
            g.Children.Add(new Ellipse { Stroke = new SolidColorBrush(ParseColor(color)), StrokeThickness = stroke });
            var inner = Avatar(name, color, path, size - 2 * (stroke + gap));
            inner.HorizontalAlignment = HorizontalAlignment.Center;
            inner.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(inner);
            return g;
        }

        public static Border Avatar(string name, string color, string path, double size)
        {
            var b = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2) };
            ImageSource img = !string.IsNullOrEmpty(path) && File.Exists(path) ? UI.LoadCover(path, (int)(size * 2)) : null;
            if (img != null) { b.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill }; return b; }
            Color c = ParseColor(color);
            b.Background = new LinearGradientBrush(Color.FromRgb((byte)Math.Min(255, c.R + 40), (byte)Math.Min(255, c.G + 40), (byte)Math.Min(255, c.B + 40)), Color.FromRgb((byte)(c.R * 0.55), (byte)(c.G * 0.55), (byte)(c.B * 0.55)), 45);
            b.Child = new TextBlock
            {
                Text = Initials(name), FontSize = size * 0.38, FontWeight = FontWeights.SemiBold, FontFamily = UI.F("DisplayFont"),
                Foreground = ColorPick.Luminance(c) > 0.6 ? (Brush)UI.Hex("#E60C0C0E") : Brushes.White,   // dark initials on a light colour,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            return b;
        }

        public static string Initials(string name)
        {
            var parts = (name ?? "").Split(new[] { ' ', '_', '-', '.' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return "?";
            if (parts.Length == 1) return parts[0].Substring(0, Math.Min(2, parts[0].Length)).ToUpperInvariant();
            return (parts[0].Substring(0, 1) + parts[1].Substring(0, 1)).ToUpperInvariant();
        }
    }
}
