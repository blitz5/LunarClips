using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Sovereign
{
    /// <summary>A place another clipping app keeps its clips.</summary>
    class ImportSource
    {
        public string Key, Name, Folder;
        public Func<string, bool> Takes;     // by file name, for folders several apps share; null: everything
        public bool GameFolders;             // a folder per game
        public List<ImportFile> Files = new List<ImportFile>();
        public long Bytes { get { return Files.Sum(f => f.Bytes); } }
    }

    class ImportFile
    {
        public string Path, Game, Title;     // Title: a name someone gave it, "" when the app made the name up
        public DateTime When;
        public long Bytes;
        public bool Recording;
        public string Id { get { return Path + "|" + Bytes; } }
    }

    /// <summary>Brings clips from other apps into the clips folder.</summary>
    static class ClipImport
    {
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        static readonly string[] Ext = { ".mp4", ".mkv", ".mov" };
        static readonly PathSet done = new PathSet("imported.txt");
        /// <summary>What was brought over before (so a second import only brings what's new).</summary>
        public static string FileName { get { return done.FilePath; } set { done.FilePath = value; } }   // the self-test points this elsewhere

        // a date and time as the apps write it in names: 2024.01.02 - 12.34.56, 2024-01-02 12-34-56, 2024.01.02-12.34.56
        static readonly Regex Stamp = new Regex(@"(?<y>20\d\d)[-._](?<m>\d\d)[-._](?<d>\d\d)[ _-]{1,3}(?<h>\d\d)[-._](?<n>\d\d)[-._](?<s>\d\d)([.-]\d{2,3})?");
        static readonly Regex UsStamp = new Regex(@"(?<m>\d\d)-(?<d>\d\d)-(?<y>20\d\d)[ _](?<h>\d\d)-(?<n>\d\d)-(?<s>\d\d)(-\d{1,3})?");      // Outplayed
        static readonly Regex Guid36 = new Regex(@"[ _][0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$", RegexOptions.IgnoreCase);
        static readonly Regex LongId = new Regex(@"[ _]\d{17,20}$");                                                                     // Discord's older names
        static readonly Regex ObsName = new Regex(@"^(Replay[ _])?20\d\d-\d\d-\d\d[ _]\d\d-\d\d-\d\d( \(\d+\))?$", RegexOptions.IgnoreCase);
        static readonly Regex GameBarName = new Regex(@"^(?!Replay[ _]).+ 20\d\d-\d\d-\d\d \d\d-\d\d-\d\d( \(\d+\))?$", RegexOptions.IgnoreCase);
        static readonly HashSet<string> NoGame = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "desktop", "entire screen", "base profile", "clips", "clip", "replay", "replays", "recordings", "recording", "videos", "video", "untitled", "edited", "captures", "screen", "unknown", "imported" };

        /// <summary>What a file's name says: the game, when it was, and a title if it isn't just a name the app made up.</summary>
        internal static void ReadName(string stem, out string game, out DateTime? when, out string title)
        {
            game = ""; when = null; title = "";
            string s = Regex.Replace(stem, @"( \(\d+\)| - Copy)+$", "");
            Match m = Stamp.Match(s); if (!m.Success) m = UsStamp.Match(s);
            string before = s, after = "";
            if (m.Success)
            {
                Func<string, int> n = k => int.Parse(m.Groups[k].Value, CI);
                try { when = new DateTime(n("y"), n("m"), n("d"), n("h"), n("n"), n("s"), DateTimeKind.Local); } catch (ArgumentException) { }
                before = s.Substring(0, m.Index); after = s.Substring(m.Index + m.Length);
            }
            else if (Guid36.IsMatch(s)) before = Guid36.Replace(s, "");
            else if (LongId.IsMatch(s)) before = LongId.Replace(s, "");
            else { title = s; return; }
            before = Regex.Replace(before.Replace('_', ' ').Trim(' ', '-', '.'), @"( replay)$", "", RegexOptions.IgnoreCase).Trim();
            after = Regex.Replace(after, @"\.(DVR|SHARE|HIGHLIGHT)$", "", RegexOptions.IgnoreCase).Trim(' ', '-', '_', '.');
            game = IsGame(before) ? before : "";
            title = after;
        }

        static bool IsGame(string name)
        {
            if (name.Length < 2 || NoGame.Contains(name.Replace('_', ' '))) return false;
            if (Regex.IsMatch(name, @"^[0-9a-f]{40}$", RegexOptions.IgnoreCase)) return false;      // NVIDIA, for an app it has no name for
            return !Regex.IsMatch(name, @"^(20\d\d|\d\d)([-._ ]\d\d){0,2}$");                        // a folder per year, month or day
        }

        static string Plain(string s) { return new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant(); }

        static string Known(Guid id, string otherwise)
        {
            IntPtr p = IntPtr.Zero;
            try { if (SHGetKnownFolderPath(ref id, 0x4000, IntPtr.Zero, out p) == 0) return Marshal.PtrToStringUni(p); }
            catch { }
            finally { if (p != IntPtr.Zero) Marshal.FreeCoTaskMem(p); }
            return otherwise;
        }
        [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

        static string Reg(string key, string value)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(key))
                {
                    object v = k == null ? null : k.GetValue(value);
                    var b = v as byte[];
                    return (b != null ? Encoding.Unicode.GetString(b) : v as string ?? "").TrimEnd('\0');
                }
            }
            catch { return ""; }
        }

        static IEnumerable<string> ObsFolders()
        {
            string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"obs-studio\basic\profiles");
            var l = new List<string>();
            try
            {
                if (Directory.Exists(p))
                    foreach (string ini in Directory.GetFiles(p, "basic.ini", SearchOption.AllDirectories))
                        foreach (Match m in Regex.Matches(File.ReadAllText(ini), @"^(?:FF|Rec)?FilePath=(.+?)\s*$", RegexOptions.Multiline)) l.Add(m.Groups[1].Value);
            }
            catch (Exception ex) { Log.Write("Import, OBS: " + ex.Message); }
            return l;
        }

        static string MedalFolder()
        {
            string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Medal\store\settings.json");
            try { if (File.Exists(f)) { var m = Regex.Match(File.ReadAllText(f), "\"clipFolder\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)+)\""); if (m.Success) return m.Groups[1].Value; } }
            catch (Exception ex) { Log.Write("Import, Medal: " + ex.Message); }
            return @"C:\Medal\Clips";
        }

        /// <summary>Everywhere the known apps keep clips on this PC. Reads their settings, changes nothing.</summary>
        public static List<ImportSource> Places()
        {
            string videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            Func<string, string> v = f => Path.Combine(videos, f);
            string nv = Reg(@"Software\NVIDIA Corporation\Global\ShadowPlay\NVSPCAPS", "DefaultPathW"), amd = Reg(@"Software\AMD\DVR", "CaptureFileOutput");
            var l = new List<ImportSource>
            {
                new ImportSource { Key = "nvidia", Name = "NVIDIA", Folder = nv != "" ? nv : v("NVIDIA"), GameFolders = true, Takes = f => Same(nv, videos) ? f.IndexOf(".DVR", StringComparison.OrdinalIgnoreCase) > 0 : true },
                new ImportSource { Key = "amd", Name = "AMD", Folder = amd != "" ? amd : v("Radeon ReLive"), GameFolders = true },
                new ImportSource { Key = "gamebar", Name = "Xbox Game Bar", Folder = Known(new Guid("EDC0FE71-98D8-4F4A-B920-C8DC133CB165"), v("Captures")), Takes = f => GameBarName.IsMatch(f) },
                new ImportSource { Key = "discord", Name = "Discord", Folder = v("Discord Clips") },
                new ImportSource { Key = "medal", Name = "Medal", Folder = MedalFolder(), GameFolders = true },
                new ImportSource { Key = "outplayed", Name = "Outplayed", Folder = v(@"Overwolf\Outplayed"), GameFolders = true },
                new ImportSource { Key = "steelseries", Name = "SteelSeries Moments", Folder = v("SteelSeries Moments"), GameFolders = true },
            };
            foreach (string f in ObsFolders()) l.Add(new ImportSource { Key = "obs", Name = "OBS", Folder = f, Takes = x => ObsName.IsMatch(x) });
            return l;
        }

        static string Norm(string p)
        {
            try { return Path.GetFullPath(Regex.Replace((p ?? "").Replace('/', '\\'), @"(?<!^)\\{2,}", @"\")).TrimEnd('\\'); } catch { return ""; }
        }
        static bool Same(string a, string b) { return a != "" && string.Equals(Norm(a), Norm(b), StringComparison.OrdinalIgnoreCase); }
        static bool Inside(string p, string folder) { return (p + "\\").StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase); }

        /// <summary>Looks in the places and gives back those with something new. A clip is only ever in one of them.</summary>
        public static List<ImportSource> Look(IEnumerable<ImportSource> places, string clipsFolder)
        {
            var found = new List<ImportSource>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string lib = Norm(clipsFolder);
            foreach (var p in places)
            {
                p.Folder = Norm(p.Folder);
                p.Files.Clear();
                if (p.Folder == "" || !Directory.Exists(p.Folder)) continue;
                var others = places.Where(o => o != p).Select(o => Norm(o.Folder)).Where(o => o != "" && o.Length > p.Folder.Length && Inside(o, p.Folder)).ToList();
                Collect(p, p.Folder, 3, lib, others, seen);
                if (p.Files.Count == 0) continue;
                var same = found.FirstOrDefault(f => f.Key == p.Key);
                if (same != null) same.Files.AddRange(p.Files); else found.Add(p);
            }
            foreach (var f in found) f.Files = f.Files.OrderBy(x => x.When).ToList();
            return found;
        }

        static void Collect(ImportSource src, string dir, int deeper, string lib, List<string> others, HashSet<string> seen)
        {
            if (Same(dir, lib) || others.Contains(dir, StringComparer.OrdinalIgnoreCase)) return;
            try
            {
                foreach (string f in Directory.GetFiles(dir))
                {
                    if (!Ext.Contains(Path.GetExtension(f).ToLowerInvariant())) continue;
                    string stem = Path.GetFileNameWithoutExtension(f);
                    if (src.Takes != null && !src.Takes(stem)) continue;
                    var fi = new FileInfo(f);
                    if (fi.Length == 0 || (fi.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 || !seen.Add(f)) continue;
                    var one = new ImportFile { Path = f, Bytes = fi.Length };
                    if (done.Has(one.Id)) continue;
                    DateTime? when; string game, title;
                    ReadName(stem, out game, out when, out title);
                    // the folder it's in names the game, nearest first
                    if (src.GameFolders)
                        for (string d = dir; d != null && d.Length > src.Folder.Length; d = Path.GetDirectoryName(d))
                            if (IsGame(Path.GetFileName(d))) { game = Path.GetFileName(d); break; }
                    // made later than it was changed: a copy
                    one.When = when ?? (fi.CreationTime < fi.LastWriteTime ? fi.CreationTime : fi.LastWriteTime);
                    one.Game = game; one.Title = title;
                    one.Recording = src.Key == "obs" && !stem.StartsWith("Replay", StringComparison.OrdinalIgnoreCase);
                    src.Files.Add(one);
                }
                if (deeper > 0)
                    foreach (string d in Directory.GetDirectories(dir))
                        if ((new DirectoryInfo(d).Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) == 0) Collect(src, d, deeper - 1, lib, others, seen);
            }
            catch (Exception ex) { Log.Write("Import, " + dir + ": " + ex.Message); }
        }

        /// <summary>Single files (dropped on the Clips page).</summary>
        public static List<ImportFile> Loose(IEnumerable<string> paths, string clipsFolder)
        {
            string lib = Norm(clipsFolder);
            var l = new List<ImportFile>();
            foreach (string p in paths)
            {
                if (Directory.Exists(p))
                {
                    var src = new ImportSource { Key = "folder", Name = "", Folder = Norm(p), GameFolders = true };
                    Collect(src, src.Folder, 3, lib, new List<string>(), new HashSet<string>());
                    l.AddRange(src.Files);
                    continue;
                }
                var fi = new FileInfo(p);
                if (!fi.Exists || !Ext.Contains(fi.Extension.ToLowerInvariant()) || Inside(Norm(p), lib)) continue;
                DateTime? when; string game, title;
                ReadName(Path.GetFileNameWithoutExtension(p), out game, out when, out title);
                l.Add(new ImportFile { Path = p, Bytes = fi.Length, Game = game, Title = title, When = when ?? (fi.CreationTime < fi.LastWriteTime ? fi.CreationTime : fi.LastWriteTime) });
            }
            return l;
        }

        /// <summary>Why it can't be done, or "".</summary>
        public static string Problem(AppSettings s, List<ImportFile> files, bool move)
        {
            long bytes = files.Sum(f => f.Bytes);
            if (s.MaxStorageGB > 0)
            {
                long now = Library.Scan(s.ClipsFolder).Sum(c => c.Bytes), limit = (long)(s.MaxStorageGB * 1024 * 1024 * 1024);
                // over the limit Sovereign deletes the oldest clips, and those would be the ones just brought over
                if (now + bytes > limit) return "That's " + Fmt.Size(bytes) + ", and your storage limit is " + Fmt.Size(limit) + " with " + Fmt.Size(now) + " in use. Raise the limit in Settings, General first, or the oldest clips would be deleted.";
            }
            try
            {
                Directory.CreateDirectory(s.ClipsFolder);
                string root = Path.GetPathRoot(Path.GetFullPath(s.ClipsFolder));
                long need = files.Where(f => !move || !string.Equals(Path.GetPathRoot(f.Path), root, StringComparison.OrdinalIgnoreCase)).Sum(f => f.Bytes);
                long free = new DriveInfo(root).AvailableFreeSpace;
                if (need + (1L << 30) > free) return "That needs " + Fmt.Size(need) + ", and drive " + root.TrimEnd('\\') + " has " + Fmt.Size(free) + " free.";
            }
            catch (ArgumentException) { }   // a network folder: no way to ask
            catch (Exception ex) { return ex.Message; }
            return "";
        }

        /// <summary>Brings one file over. "" when it worked; to gets its new place.</summary>
        public static string Bring(AppSettings s, ImportFile f, bool move, Func<bool> stop, out string to)
        {
            to = "";
            string tmp = null;
            try
            {
                string game = f.Game == "" ? s.DesktopFolderName : f.Game, dir = s.ClipsFolder;
                if (s.OrganizeByGame)
                {
                    // a folder that's there already by nearly the same name ("Among Us" and "AmongUs") is the one
                    string plain = Plain(game);
                    string have = Directory.Exists(dir) && plain != "" ? Directory.GetDirectories(dir).FirstOrDefault(d => Plain(Path.GetFileName(d)) == plain) : null;
                    dir = have ?? Path.Combine(dir, Fmt.SafeName(game));
                    if (have != null) game = Path.GetFileName(have);
                }
                Directory.CreateDirectory(dir);
                string name = f.Title != "" ? f.Title : game + " " + f.When.ToString("yyyy-MM-dd HH-mm-ss", CI), ext = Path.GetExtension(f.Path);
                name = Fmt.SafeName(name);
                string dst = Path.Combine(dir, name + ext);
                for (int i = 2; File.Exists(dst); i++) dst = Path.Combine(dir, name + " (" + i + ")" + ext);

                bool here = string.Equals(Path.GetPathRoot(f.Path), Path.GetPathRoot(Path.GetFullPath(dst)), StringComparison.OrdinalIgnoreCase);
                if (move && here) File.Move(f.Path, dst);
                else
                {
                    tmp = dst + ".part";
                    if (!Copy(f.Path, tmp, stop)) { File.Delete(tmp); return "stopped"; }
                    if (move && !Equal(f.Path, tmp)) { File.Delete(tmp); return "the copy wasn't the same as the original, which was left alone"; }
                    File.Move(tmp, dst);
                    tmp = null;
                    if (move) File.Delete(f.Path);
                }
                try { File.SetLastWriteTime(dst, f.When); } catch { }
                if (f.Recording) Recordings.Set(dst, true);
                done.Set(f.Id, true);
                to = dst;
                return "";
            }
            catch (Exception ex)
            {
                try { if (tmp != null) File.Delete(tmp); } catch { }
                return ex.Message;
            }
        }

        static bool Copy(string from, string to, Func<bool> stop)
        {
            var buf = new byte[1 << 20];
            using (var a = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read))   // not while another program is still writing it
            using (var b = new FileStream(to, FileMode.Create, FileAccess.Write))
            {
                int n;
                while ((n = a.Read(buf, 0, buf.Length)) > 0) { if (stop != null && stop()) return false; b.Write(buf, 0, n); }
            }
            return true;
        }

        static bool Equal(string x, string y)
        {
            using (var a = File.OpenRead(x)) using (var b = File.OpenRead(y))
            {
                if (a.Length != b.Length) return false;
                using (var h1 = System.Security.Cryptography.SHA1.Create()) using (var h2 = System.Security.Cryptography.SHA1.Create())
                    return h1.ComputeHash(a).SequenceEqual(h2.ComputeHash(b));
            }
        }
    }
}
