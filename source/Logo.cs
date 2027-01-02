using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace Sovereign
{
    /// <summary>
    /// The Sovereign logo: a silver crown with wings, built in as pictures. Each comes in two drawings, the full one and
    /// one with fewer, bigger feathers that still reads at the size of a tray icon.
    ///   logo.png / logo-small.png   the crown by itself, see-through around it (in the window, on dark)
    ///   tile.png / tile-small.png   on its black glass tile (the program's icon, the taskbar, the tray, on light)
    /// </summary>
    static class Icons
    {
        const int SmallBelow = 44;
        static readonly Dictionary<string, SD.Bitmap> sources = new Dictionary<string, SD.Bitmap>();
        static readonly Dictionary<string, ImageSource> cache = new Dictionary<string, ImageSource>();

        static SD.Bitmap Source(bool tile, int size)
        {
            string name = (tile ? "tile" : "logo") + (size < SmallBelow ? "-small" : "") + ".png";
            lock (sources)
            {
                SD.Bitmap b;
                if (sources.TryGetValue(name, out b)) return b;
                try
                {
                    using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                        if (s != null) using (var tmp = new SD.Bitmap(s)) b = new SD.Bitmap(tmp);
                }
                catch (Exception ex) { Log.Write("Logo: " + ex.Message); }
                sources[name] = b;
                return b;
            }
        }

        /// <summary>State: 0 nothing, 1 a green dot (replay on), 2 a red one (recording).</summary>
        static SD.Bitmap Draw(int size, bool tile, int state)
        {
            var bmp = new SD.Bitmap(size, size, SD.Imaging.PixelFormat.Format32bppArgb);
            using (var g = SD.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
                g.PixelOffsetMode = SD.Drawing2D.PixelOffsetMode.HighQuality;
                g.InterpolationMode = SD.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.CompositingQuality = SD.Drawing2D.CompositingQuality.HighQuality;
                var src = Source(tile, size);
                if (src != null) g.DrawImage(src, new SD.Rectangle(0, 0, size, size));
                if (state > 0)
                {
                    float d = size * 0.42f, inset = d * 0.2f;
                    var outer = new SD.RectangleF(size - d, size - d, d, d);
                    using (var bg = new SD.SolidBrush(SD.Color.FromArgb(8, 8, 10))) g.FillEllipse(bg, outer);
                    using (var dot = new SD.SolidBrush(state == 2 ? SD.Color.FromArgb(255, 77, 97) : SD.Color.FromArgb(47, 213, 128)))
                        g.FillEllipse(dot, outer.X + inset, outer.Y + inset, d - inset * 2, d - inset * 2);
                }
            }
            return bmp;
        }

        /// <summary>The logo on its tile.</summary>
        public static ImageSource Wpf(int size) { return Cached(size, true); }

        /// <summary>The crown by itself, for dark backgrounds.</summary>
        public static ImageSource Mark(int size) { return Cached(size, false); }

        static ImageSource Cached(int size, bool tile)
        {
            string key = (tile ? "tile" : "mark") + size;
            ImageSource img;
            if (cache.TryGetValue(key, out img)) return img;
            using (var bmp = Draw(size, tile, 0))
            using (var ms = new MemoryStream(Png(bmp)))
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.StreamSource = ms;
                bi.EndInit();
                bi.Freeze();
                img = bi;
            }
            cache[key] = img;
            return img;
        }

        static byte[] Png(SD.Bitmap bmp)
        {
            using (var ms = new MemoryStream()) { bmp.Save(ms, SD.Imaging.ImageFormat.Png); return ms.ToArray(); }
        }

        public static SD.Icon Tray(int state)
        {
            int size = Math.Max(16, WF.SystemInformation.SmallIconSize.Width);
            using (var bmp = Draw(size, true, state)) return SD.Icon.FromHandle(bmp.GetHicon());
        }

        /// <summary>Every size next to each other, to look at (--logo-png file).</summary>
        public static void WritePreview(string path)
        {
            int[] sizes = { 256, 128, 64, 48, 32, 24, 16 };
            using (var sheet = new SD.Bitmap(1000, 300))
            using (var g = SD.Graphics.FromImage(sheet))
            {
                g.Clear(SD.Color.FromArgb(32, 32, 32));
                int x = 10;
                foreach (int s in sizes) { using (var b = Draw(s, true, 0)) g.DrawImage(b, x, 10, s, s); x += s + 20; }
                using (var b = Draw(16, true, 2)) g.DrawImage(b, 290, 200, 16, 16);
                using (var b = Draw(32, true, 1)) g.DrawImage(b, 320, 200, 32, 32);
                using (var b = Draw(256, false, 0)) g.DrawImage(b, 730, 10, 256, 256);
                sheet.Save(path, SD.Imaging.ImageFormat.Png);
            }
        }

        /// <summary>The program's icon file (--write-icon file).</summary>
        public static void WriteIco(string path)
        {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
            var pngs = new List<byte[]>();
            foreach (int s in sizes) using (var bmp = Draw(s, true, 0)) pngs.Add(Png(bmp));
            using (var fs = File.Create(path))
            using (var w = new BinaryWriter(fs))
            {
                w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    byte s = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
                    w.Write(s); w.Write(s);
                    w.Write((byte)0); w.Write((byte)0); w.Write((ushort)1); w.Write((ushort)32);
                    w.Write((uint)pngs[i].Length); w.Write((uint)offset);
                    offset += pngs[i].Length;
                }
                foreach (var p in pngs) w.Write(p);
            }
        }
    }
}
