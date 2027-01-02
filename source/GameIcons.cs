using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Sovereign
{
    /// <summary>The icons of your games, for the list beside your clips. An icon is read from the game's own file when
    /// the game is in front (or from the list of installed apps, for clips older than that) and kept as a small picture.
    /// Games without one get a coloured tile with their first letter.</summary>
    static class GameIcons
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "PrivateExtractIconsW")]
        static extern uint PrivateExtractIcons(string file, int index, int cx, int cy, IntPtr[] icons, uint[] ids, uint count, uint flags);

        static readonly object gate = new object();
        static readonly Dictionary<string, ImageSource> have = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // looked for since Sovereign started, not found
        static readonly HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // apps whose file has somebody else's icon: Java for Minecraft, and Windows' own frame around Store apps
        static readonly HashSet<string> NotTheirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "javaw", "java", "applicationframehost" };

        static string folder;
        public static string Folder { get { return folder ?? Path.Combine(Paths.Local, "icons"); } set { lock (gate) { folder = value; have.Clear(); missing.Clear(); seen.Clear(); } } }   // the self-test points this elsewhere

        static string FileOf(string name) { return Path.Combine(Folder, Fmt.SafeName(name) + ".png"); }

        /// <summary>A game is in front: keep its icon, unless there's one from the last month. Costs nothing after the first time.</summary>
        public static void Seen(string name, string path)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(path) || NotTheirs.Contains(Path.GetFileNameWithoutExtension(path))) return;
            lock (gate) if (!seen.Add(name)) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    string f = FileOf(name);
                    if (File.Exists(f) && DateTime.UtcNow - File.GetLastWriteTimeUtc(f) < TimeSpan.FromDays(30)) return;
                    if (Keep(name, path, 0)) lock (gate) { have.Remove(name); missing.Remove(name); }
                }
                catch (Exception ex) { Log.Write("Icon of " + name + ": " + ex.Message); }
            });
        }

        /// <summary>Hands over the game's icon: at once if it's in memory, otherwise on this thread's dispatcher when it has
        /// been read. Nothing happens if there is none.</summary>
        public static void Get(string name, Action<ImageSource> got)
        {
            ImageSource img;
            lock (gate)
            {
                if (missing.Contains(name)) return;
                have.TryGetValue(name, out img);
            }
            if (img != null) { got(img); return; }
            var disp = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    string f = FileOf(name);
                    if (!File.Exists(f)) Find(name);
                    var i = UI.LoadImage(f, 64);
                    lock (gate) { if (i == null) { missing.Add(name); return; } have[name] = i; }
                    disp.BeginInvoke(new Action(() => got(i)));
                }
                catch (Exception ex) { Log.Write("Icon of " + name + ": " + ex.Message); }
            });
        }

        /// <summary>Reads icon number index out of a program or .ico file and keeps it under the game's name.</summary>
        internal static bool Keep(string name, string file, int index)
        {
            var h = new IntPtr[1];
            uint n = PrivateExtractIcons(file, index, 64, 64, h, new uint[1], 1, 0);
            if (n == 0 || n == 0xFFFFFFFF || h[0] == IntPtr.Zero) return false;
            try
            {
                var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(h[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(src));
                Directory.CreateDirectory(Folder);
                string to = FileOf(name), tmp = to + "." + Guid.NewGuid().ToString("N") + ".new";
                using (var fs = File.Create(tmp)) enc.Save(fs);
                try { File.Delete(to); File.Move(tmp, to); } finally { if (File.Exists(tmp)) File.Delete(tmp); }
                return true;
            }
            finally { Native.DestroyIcon(h[0]); }
        }

        internal static string Plain(string s) { return new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant(); }

        /// <summary>"C:\Games\x.exe,2" (quoted or not) into a file and a number.</summary>
        internal static bool SplitIcon(string value, out string file, out int index)
        {
            index = 0;
            file = (value ?? "").Trim();
            int comma = file.LastIndexOf(',');
            if (comma > 1 && int.TryParse(file.Substring(comma + 1).Trim(), out index)) file = file.Substring(0, comma);
            else index = 0;
            file = Environment.ExpandEnvironmentVariables(file.Trim().Trim('"'));
            string ext = "";
            try { ext = Path.GetExtension(file).ToLowerInvariant(); } catch { }
            return ext == ".exe" || ext == ".ico" || ext == ".dll";
        }

        /// <summary>Looks for a game in Windows' list of installed apps and in the Start menu, by its whole name: a letter is
        /// better than the wrong game's icon.</summary>
        static bool Find(string name) { return Installed(name) || Shortcut(name, new[] { Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Environment.GetFolderPath(Environment.SpecialFolder.Programs) }); }

        /// <summary>A shortcut with the game's name: its own icon, or its program's.</summary>
        internal static bool Shortcut(string name, string[] folders)
        {
            string want = Plain(name);
            if (want.Length == 0) return false;
            object shell = null;
            foreach (string root in folders)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                string[] links;
                try { links = Directory.GetFiles(root, "*.lnk", SearchOption.AllDirectories); } catch { continue; }
                foreach (string link in links.Where(l => Plain(Path.GetFileNameWithoutExtension(l)) == want))
                {
                    try
                    {
                        if (shell == null) shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                        object s = shell.GetType().InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { link });
                        Func<string, string> read = p => s.GetType().InvokeMember(p, System.Reflection.BindingFlags.GetProperty, null, s, null) as string;
                        string file; int index;
                        if (SplitIcon(read("IconLocation"), out file, out index) && File.Exists(file) && Keep(name, file, index)) return true;
                        if (SplitIcon(read("TargetPath"), out file, out index) && File.Exists(file) && !NotTheirs.Contains(Path.GetFileNameWithoutExtension(file)) && Keep(name, file, 0)) return true;
                    }
                    catch (Exception ex) { Log.Write("Shortcut " + Path.GetFileName(link) + ": " + ex.Message); }
                }
            }
            return false;
        }

        static bool Installed(string name)
        {
            string want = Plain(name);
            if (want.Length == 0) return false;
            foreach (var root in new[] { new { Hive = RegistryHive.CurrentUser, View = RegistryView.Registry64 }, new { Hive = RegistryHive.LocalMachine, View = RegistryView.Registry64 }, new { Hive = RegistryHive.LocalMachine, View = RegistryView.Registry32 } })
            {
                using (var b = RegistryKey.OpenBaseKey(root.Hive, root.View))
                using (var all = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                {
                    if (all == null) continue;
                    foreach (string sub in all.GetSubKeyNames())
                    {
                        try
                        {
                            using (var k = all.OpenSubKey(sub))
                            {
                                if (k == null) continue;
                                string shown = Plain(k.GetValue("DisplayName") as string);
                                if (shown != want && shown != want + "player") continue;
                                string file; int index;
                                if (SplitIcon(k.GetValue("DisplayIcon") as string, out file, out index) && File.Exists(file) && Keep(name, file, index)) return true;
                            }
                        }
                        catch { }
                    }
                }
            }
            return false;
        }

        // ------------------------------------------------------------ the tile
        static readonly string[] Tints = { "#4C7DD9", "#8A63D2", "#C2558F", "#C9613F", "#B28A2E", "#4C9A57", "#2F97A0", "#6B7690" };

        /// <summary>A game's icon, or its first letter on a colour that's always the same for that name.</summary>
        public static FrameworkElement Tile(string name, double side)
        {
            int sum = 0;
            foreach (char c in name.ToLowerInvariant()) sum = (sum * 31 + c) & 0xFFFFFF;
            string letter = new string(name.Where(char.IsLetterOrDigit).Take(1).ToArray()).ToUpperInvariant();
            var tile = new Border
            {
                Width = side, Height = side, CornerRadius = new CornerRadius(side / 4), Background = UI.Hex(Tints[sum % Tints.Length]), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = letter.Length == 0 ? "?" : letter, FontSize = side * 0.55, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            Get(name, img =>
            {
                var pic = new Image { Source = img, Width = side, Height = side };
                RenderOptions.SetBitmapScalingMode(pic, BitmapScalingMode.HighQuality);
                tile.Background = Brushes.Transparent;
                tile.Child = pic;
            });
            return tile;
        }
    }
}
