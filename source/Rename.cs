using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using WF = System.Windows.Forms;

namespace Sovereign
{
    /// <summary>
    /// The app was Sovereign, then Lunar, and is Sovereign again. Copies of Lunar out there look for "Lunar.exe" when they
    /// update, so the new version arrives under that name and moves itself:
    ///   ...\Programs\Lunar\Lunar.exe  ->  ...\Programs\Sovereign\Sovereign.exe   (the installed copy)
    ///   anywhere\Lunar.exe            ->  anywhere\Sovereign.exe                 (a copy run from Downloads etc.)
    /// then the data folders, the default clips folder and the shortcuts follow. Nothing is ever deleted except the old
    /// program file: folders are renamed as they are, and one that's in the way is set aside.
    /// </summary>
    static class Rename
    {
        public const string Now = "Sovereign", Was = "Lunar";

        /// <summary>Before the single-instance lock: if this program is still called Lunar.exe, copy it to Sovereign.exe,
        /// start that with the same arguments and return true (this process then just exits).</summary>
        public static bool HandOver(string exe, string[] args)
        {
            string target = Target(exe);
            if (target == null) return false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                if (!Newer(target, exe)) File.Copy(exe, target, true);   // an old download never goes over a newer copy
                string rest = string.Join(" ", args.Select(Quote));
                Process.Start(new ProcessStartInfo(target, "--renamed " + Quote(exe) + (rest.Length > 0 ? " " + rest : "")) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(target) });
                return true;
            }
            catch (Exception ex)
            {
                // e.g. Sovereign.exe is already running from there: carry on under the old name, nothing is lost
                Log.Write("Could not switch to " + Now + ".exe yet: " + ex.Message);
                return false;
            }
        }

        static bool Newer(string a, string b)
        {
            try { return File.Exists(a) && AssemblyName.GetAssemblyName(a).Version > AssemblyName.GetAssemblyName(b).Version; } catch { return false; }
        }

        /// <summary>Where a program with the old name goes, or null when it hasn't got the old name.</summary>
        internal static string Target(string exe)
        {
            if (!Path.GetFileName(exe).Equals(Was + ".exe", StringComparison.OrdinalIgnoreCase)) return null;
            string dir = Path.GetDirectoryName(exe), parent = Path.GetDirectoryName(dir);
            if (Path.GetFileName(dir).Equals(Was, StringComparison.OrdinalIgnoreCase) && parent != null) dir = Path.Combine(parent, Now);
            return Path.Combine(dir, Now + ".exe");
        }

        static string Quote(string a) { return a.Length > 0 && a.IndexOfAny(new[] { ' ', '"' }) < 0 ? a : "\"" + a.Replace("\"", "\\\"") + "\""; }

        /// <summary>After the hand-over: remove the old program file (and its folder if that is now empty) and point the
        /// shortcuts to it at this one.</summary>
        public static void AfterHandOver(string oldExe)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string me = WF.Application.ExecutablePath;
                for (int i = 0; i < 60; i++)
                {
                    try { if (File.Exists(oldExe)) File.Delete(oldExe); } catch { }
                    try { if (File.Exists(oldExe + ".old")) File.Delete(oldExe + ".old"); } catch { }
                    if (!File.Exists(oldExe) && !File.Exists(oldExe + ".old")) break;
                    Thread.Sleep(500);   // the old copy may still be closing
                }
                try
                {
                    string oldDir = Path.GetDirectoryName(oldExe);
                    if (!oldDir.Equals(Path.GetDirectoryName(me), StringComparison.OrdinalIgnoreCase) && Directory.Exists(oldDir) && !Directory.EnumerateFileSystemEntries(oldDir).Any())
                        Directory.Delete(oldDir);
                }
                catch { }
                Shortcuts(Environment.GetFolderPath(Environment.SpecialFolder.Programs), oldExe, me, true);
                Shortcuts(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), oldExe, me, true);
                // the ones pinned to the taskbar keep their file: Windows knows them by it
                Shortcuts(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"), oldExe, me, false);
                Log.Write("Renamed from " + oldExe + " to " + me);
            });
        }

        /// <summary>Points the shortcuts in a folder that open the old program at the new one. One that's called Lunar gets the new name too.</summary>
        internal static void Shortcuts(string folder, string oldExe, string newExe, bool rename)
        {
            string[] all;
            try { all = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.lnk") : new string[0]; } catch { return; }
            foreach (string lnk in all)
            {
                try
                {
                    Type t = Type.GetTypeFromProgID("WScript.Shell");
                    object shell = Activator.CreateInstance(t);
                    object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                    Type st = sc.GetType();
                    string at = st.InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null) as string;
                    if (!string.Equals(at, oldExe, StringComparison.OrdinalIgnoreCase)) continue;
                    st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { newExe });
                    st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(newExe) });
                    st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { newExe + ",0" });
                    st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { Now + ": instant replay and screen recording" });
                    st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                    string to = Path.Combine(folder, Now + ".lnk");
                    if (!rename || !Path.GetFileName(lnk).Equals(Was + ".lnk", StringComparison.OrdinalIgnoreCase)) continue;
                    if (File.Exists(to)) File.Delete(lnk); else File.Move(lnk, to);
                }
                catch (Exception ex) { Log.Write("Shortcut " + lnk + ": " + ex.Message); }
            }
        }

        // ------------------------------------------------------------ the data folders
        /// <summary>The folder with your things in it under root (%APPDATA% or %LOCALAPPDATA%), before anything has moved.</summary>
        internal static string Pick(string root) { return InOld(root) ? Path.Combine(root, Was) : Path.Combine(root, Now); }

        /// <summary>Are your things still under the old name? With both there, it's the one that was used last.</summary>
        static bool InOld(string root)
        {
            string now = Path.Combine(root, Now), old = Path.Combine(root, Was);
            if (!Directory.Exists(old)) return false;
            return !Directory.Exists(now) || Used(old) > Used(now);
        }

        static DateTime Used(string dir)
        {
            var last = DateTime.MinValue;
            foreach (string f in new[] { "settings.ini", Was + ".log", Now + ".log" })
                try { string p = Path.Combine(dir, f); if (File.Exists(p) && File.GetLastWriteTimeUtc(p) > last) last = File.GetLastWriteTimeUtc(p); } catch { }
            return last;
        }

        /// <summary>Gives the data folder under root its new name, and says where it is now. A folder of that name that isn't
        /// the one in use (left from before) is set aside, not deleted.</summary>
        internal static string MoveData(string root, out string aside, int tries = 20)
        {
            string now = Path.Combine(root, Now), old = Path.Combine(root, Was);
            aside = null;
            if (!InOld(root)) return now;
            for (int i = 0; i < tries; i++)
            {
                try
                {
                    if (Directory.Exists(now) && aside == null)
                    {
                        string to = Path.Combine(root, Now + " (before " + Was + ")");
                        for (int n = 2; Directory.Exists(to); n++) to = Path.Combine(root, Now + " (before " + Was + ") " + n);
                        Directory.Move(now, to);
                        aside = to;
                    }
                    Directory.Move(old, now);
                    return now;
                }
                catch { if (i + 1 < tries) Thread.Sleep(250); }   // a closing old copy or its ffmpeg may still hold a file
            }
            if (aside != null) try { Directory.Move(aside, now); aside = null; } catch { }
            return old;   // try again next start; everything keeps working from the old folder meanwhile
        }

        /// <summary>A path in the old folder, in the new one. Any other text comes back as it is.</summary>
        internal static string InNew(string text, string from, string to)
        {
            return string.IsNullOrEmpty(text) ? text : Regex.Replace(text, Regex.Escape(from) + @"(?=[\\/;|""]|\z)", m => to, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        /// <summary>Settings that name a file in a data folder (your profile picture, say) follow it. Returns true if any changed.</summary>
        internal static bool Repath(AppSettings s, string from, string to)
        {
            return !Directory.Exists(from) && Directory.Exists(to) && Point(s, from, to);   // only once it has moved
        }

        static bool Point(AppSettings s, string from, string to)
        {
            bool any = false;
            foreach (var f in typeof(AppSettings).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (f.FieldType != typeof(string)) continue;
                string was = f.GetValue(s) as string, now = InNew(was, from, to);
                if (now == was) continue;
                f.SetValue(s, now);
                any = true;
            }
            return any;
        }

        /// <summary>Everything in the settings that still has the old name in it. Returns true if the settings changed.</summary>
        public static bool Follow(AppSettings s)
        {
            bool any = false;
            foreach (var f in new[] { Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData })
            {
                string root = Environment.GetFolderPath(f);
                any |= Repath(s, Path.Combine(root, Was), Path.Combine(root, Now));
            }
            // the phrase you'd say, unless you use it: then it stays the one you're used to
            if (!s.VoiceSave && s.VoicePhrase == VoicePhrase.Before) { s.VoicePhrase = VoicePhrase.Usual; any = true; }
            return MoveClips(s, Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)) || any;
        }

        /// <summary>The default clips folder was Videos\Lunar: it becomes Videos\Sovereign, with every game folder in it, and
        /// your favourites, recordings and edits follow. A folder you picked yourself is left alone. Returns true if the setting changed.</summary>
        internal static bool MoveClips(AppSettings s, string videos)
        {
            string old = Path.Combine(videos, Was), now = Path.Combine(videos, Now);
            if (!string.Equals((s.ClipsFolder ?? "").TrimEnd('\\'), old, StringComparison.OrdinalIgnoreCase)) return false;
            if (Directory.Exists(old))
            {
                try
                {
                    if (Directory.Exists(now) && !Directory.EnumerateFileSystemEntries(now).Any()) Directory.Delete(now);
                    if (Directory.Exists(now)) return false;   // there are clips in both: leave it to you, nothing gets mixed up
                    Directory.Move(old, now);
                    Log.Write("Moved clips to " + now);
                }
                catch (Exception ex) { Log.Write("Could not move clips to " + now + " yet: " + ex.Message); return false; }
            }
            Favorites.FolderMoved(old, now);
            Recordings.FolderMoved(old, now);
            ClipNotes.FolderMoved(old, now);
            Point(s, old, now);
            s.ClipsFolder = now;
            return true;
        }
    }
}
