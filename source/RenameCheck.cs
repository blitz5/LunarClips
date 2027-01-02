using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace Sovereign
{
    // Self-test: moving from Lunar to Sovereign, on made-up folders only (your real ones are never touched here).
    static partial class SelfCheck
    {
        static string LnkTarget(string lnk)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, Activator.CreateInstance(t), new object[] { lnk });
            return sc.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null) as string;
        }

        static void MakeLnk(string lnk, string target)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, Activator.CreateInstance(t), new object[] { lnk });
            sc.GetType().InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
            sc.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
        }

        static void RenameTest()
        {
            string top = Path.Combine(Path.GetTempPath(), "sovereign-rename-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string favWas = Favorites.FileName, recWas = Recordings.FileName, notesWas = ClipNotes.FileName, cfgWas = Configs.Folder;
            Func<string, string> dir = n => { string p = Path.Combine(top, n); Directory.CreateDirectory(p); return p; };
            Action<string, string, int> put = (p, text, daysAgo) => { Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, text); File.SetLastWriteTimeUtc(p, DateTime.UtcNow.AddDays(-daysAgo)); };
            try
            {
                // ---- where the program goes
                Check(Rename.Target(@"C:\P\Lunar\Lunar.exe") == @"C:\P\Sovereign\Sovereign.exe" && Rename.Target(@"C:\Downloads\lunar.EXE") == @"C:\Downloads\Sovereign.exe"
                    && Rename.Target(@"C:\P\Sovereign\Sovereign.exe") == null && Rename.Target(@"C:\P\Lunar\Other.exe") == null, "Lunar.exe becomes Sovereign.exe, in a folder of that name when it had its own; any other name stays put");

                // ---- for real: a copy called Lunar.exe starts one called Sovereign.exe, which gets what it was asked (here a test of nothing, which touches none of your folders)
                string fromLunar = Path.Combine(dir(@"Some Programs\Lunar"), "Lunar.exe"), next = Path.Combine(top, @"Some Programs\Sovereign\Sovereign.exe"), said = dir("what it said");
                File.Copy(System.Windows.Forms.Application.ExecutablePath, fromLunar);
                bool over = Rename.HandOver(fromLunar, new[] { "--self-test", said, "only:nothing at all" });
                string report = Path.Combine(said, "report.txt");
                Func<string> tell = () => { try { return File.Exists(report) ? File.ReadAllText(report) : ""; } catch { return ""; } };
                bool ran = WaitFor(() => tell().Contains("Done: 0 passed, 0 failed"), 25000);
                Check(over && ran && File.Exists(next) && new FileInfo(next).Length == new FileInfo(fromLunar).Length, "Lunar.exe really starts Sovereign.exe, with what it was asked to do" + (over ? ran ? "" : " (it said: " + tell() + ")" : " (it didn't start)"));
                Check(!Rename.HandOver(next, new string[0]), "and Sovereign.exe just runs");
                WaitFor(() => { try { File.Delete(next); return true; } catch { return false; } }, 10000);

                // ---- the data folder
                string aside, a = dir("a");
                put(Path.Combine(a, @"Lunar\settings.ini"), "mine", 0); put(Path.Combine(a, @"Lunar\mice\one.png"), "picture", 0);
                Check(Rename.Pick(a) == Path.Combine(a, "Lunar") && Rename.MoveData(a, out aside, 2) == Path.Combine(a, "Sovereign") && aside == null && !Directory.Exists(Path.Combine(a, "Lunar"))
                    && File.ReadAllText(Path.Combine(a, @"Sovereign\settings.ini")) == "mine" && File.Exists(Path.Combine(a, @"Sovereign\mice\one.png")) && Rename.Pick(a) == Path.Combine(a, "Sovereign"), "your settings and pictures move to the new name, all of them");
                Check(Rename.MoveData(a, out aside, 2) == Path.Combine(a, "Sovereign") && aside == null && Directory.GetDirectories(a).Length == 1, "the next start has nothing left to move");
                string n = dir("n");
                Check(Rename.Pick(n) == Path.Combine(n, "Sovereign") && Rename.MoveData(n, out aside, 2) == Path.Combine(n, "Sovereign") && Directory.GetDirectories(n).Length == 0, "a new PC starts with the new name");

                string b = dir("b");
                put(Path.Combine(b, @"Lunar\settings.ini"), "used today", 0); put(Path.Combine(b, @"Sovereign\settings.ini"), "from long ago", 30);
                Rename.MoveData(b, out aside, 2);
                Check(File.ReadAllText(Path.Combine(b, @"Sovereign\settings.ini")) == "used today" && aside != null && File.ReadAllText(Path.Combine(aside, "settings.ini")) == "from long ago" && !Directory.Exists(Path.Combine(b, "Lunar")),
                    "an older folder in the way is set aside, not deleted (" + (aside == null ? "nothing" : Path.GetFileName(aside)) + ")");
                string c = dir("c");
                put(Path.Combine(c, @"Lunar\settings.ini"), "from long ago", 30); put(Path.Combine(c, @"Sovereign\settings.ini"), "used today", 0);
                Check(Rename.Pick(c) == Path.Combine(c, "Sovereign") && Rename.MoveData(c, out aside, 2) == Path.Combine(c, "Sovereign") && File.ReadAllText(Path.Combine(c, @"Sovereign\settings.ini")) == "used today" && File.Exists(Path.Combine(c, @"Lunar\settings.ini")),
                    "a Lunar folder that's older than the one in use is left alone");

                string e = dir("e");
                put(Path.Combine(e, @"Lunar\settings.ini"), "mine", 0); put(Path.Combine(e, @"Sovereign\settings.ini"), "older", 30);
                string got;
                using (File.Open(Path.Combine(e, @"Lunar\settings.ini"), FileMode.Open, FileAccess.Read, FileShare.None)) got = Rename.MoveData(e, out aside, 2);
                Check(got == Path.Combine(e, "Lunar") && aside == null && File.ReadAllText(Path.Combine(e, @"Lunar\settings.ini")) == "mine" && File.ReadAllText(Path.Combine(e, @"Sovereign\settings.ini")) == "older" && Directory.GetDirectories(e).Length == 2,
                    "with a file still open nothing moves, and it goes on from where it was");
                Check(Rename.MoveData(e, out aside, 2) == Path.Combine(e, "Sovereign") && File.ReadAllText(Path.Combine(e, @"Sovereign\settings.ini")) == "mine", "and it moves at the next start");

                // ---- settings that name a file in it
                var s = new AppSettings { ProfileAvatar = Path.Combine(a, @"Lunar\avatar1.png"), ClipsFolder = Path.Combine(a, @"Lunar 2\clips"), ProfileName = "Lunar" };
                Check(Rename.Repath(s, Path.Combine(a, "Lunar"), Path.Combine(a, "Sovereign")) && s.ProfileAvatar == Path.Combine(a, @"Sovereign\avatar1.png") && s.ClipsFolder == Path.Combine(a, @"Lunar 2\clips") && s.ProfileName == "Lunar",
                    "your profile picture is still found; other folders and words with Lunar in them stay");
                var s2 = new AppSettings { ProfileAvatar = Path.Combine(c, @"Lunar\avatar1.png") };
                Check(!Rename.Repath(s2, Path.Combine(c, "Lunar"), Path.Combine(c, "Sovereign")) && s2.ProfileAvatar == Path.Combine(c, @"Lunar\avatar1.png"), "while the old folder is there, nothing points away from it");

                // ---- the clips
                string v = dir("v"), old = Path.Combine(v, "Lunar"), now = Path.Combine(v, "Sovereign"), clip = Path.Combine(old, @"Roblox\Roblox 1.mp4"), other = Path.Combine(v, @"Captures\x.mp4"), kept = Path.Combine(old, @"Roblox\.lunar\abc.mp4");
                put(clip, "clip", 0); put(other, "other", 0); put(kept, "recording", 0);
                Favorites.FileName = Path.Combine(top, "fav.txt"); Recordings.FileName = Path.Combine(top, "rec.txt"); ClipNotes.FileName = Path.Combine(top, "clips.json");
                Favorites.Set(clip, true); Favorites.Set(other, true); Recordings.Set(clip, true);
                ClipNotes.Change(clip, x => { x.Original = kept; x.Collections.Add("Best"); x.Marks.Add(new ClipMark { T = 1.5, Text = "here" }); });
                ClipNotes.AddCollection("Empty one");
                string clipNow = Path.Combine(now, @"Roblox\Roblox 1.mp4"), keptNow = Path.Combine(now, @"Roblox\.lunar\abc.mp4");
                s = new AppSettings { ClipsFolder = old };
                Directory.CreateDirectory(now);   // an empty one is no trouble
                bool changed = Rename.MoveClips(s, v);
                Check(changed && s.ClipsFolder == now && !Directory.Exists(old) && File.ReadAllText(clipNow) == "clip" && File.ReadAllText(keptNow) == "recording" && File.Exists(other), "your clips move to Videos\\Sovereign with their game folders; other videos stay where they are");
                Favorites.FileName = Favorites.FileName; Recordings.FileName = Recordings.FileName; ClipNotes.FileName = ClipNotes.FileName;   // read them again from the files
                var note = ClipNotes.Get(clipNow);
                Check(Favorites.Has(clipNow) && !Favorites.Has(clip) && Favorites.Has(other) && Recordings.Has(clipNow), "favourites and recordings are still marked");
                Check(note.Original.Equals(keptNow, StringComparison.OrdinalIgnoreCase) && note.Collections.SequenceEqual(new[] { "Best" }) && note.Marks.Count == 1 && ClipNotes.Made("Empty one") && ClipNotes.Collections().Count == 2, "marks, collections and the recording behind an edited clip come along");
                Check(!Rename.MoveClips(s, v) && s.ClipsFolder == now, "once is enough");

                string v2 = dir("v2"); put(Path.Combine(v2, @"Lunar\a.mp4"), "a", 0); put(Path.Combine(v2, @"Sovereign\b.mp4"), "b", 0);
                s = new AppSettings { ClipsFolder = Path.Combine(v2, "Lunar") };
                Check(!Rename.MoveClips(s, v2) && s.ClipsFolder == Path.Combine(v2, "Lunar") && File.Exists(Path.Combine(v2, @"Lunar\a.mp4")) && File.Exists(Path.Combine(v2, @"Sovereign\b.mp4")), "with clips in both folders nothing gets mixed up");
                s = new AppSettings { ClipsFolder = @"D:\My clips" };
                Check(!Rename.MoveClips(s, v2) && s.ClipsFolder == @"D:\My clips", "a folder you picked yourself stays yours");

                // ---- shortcuts
                string links = dir("links"), oldExe = Path.Combine(dir(@"p\Lunar"), "Lunar.exe"), newExe = Path.Combine(dir(@"p\Sovereign"), "Sovereign.exe");
                put(oldExe, "x", 0); put(newExe, "x", 0);
                MakeLnk(Path.Combine(links, "Lunar.lnk"), oldExe); MakeLnk(Path.Combine(links, "My clipper.lnk"), oldExe); MakeLnk(Path.Combine(links, "Notes.lnk"), other);
                Rename.Shortcuts(links, oldExe, newExe, true);
                string names = string.Join(", ", Directory.GetFiles(links).Select(Path.GetFileNameWithoutExtension).OrderBy(x => x));
                Check(names == "My clipper, Notes, Sovereign" && Same(LnkTarget(Path.Combine(links, "Sovereign.lnk")), newExe) && Same(LnkTarget(Path.Combine(links, "My clipper.lnk")), newExe) && Same(LnkTarget(Path.Combine(links, "Notes.lnk")), other), "shortcuts open the new program; others aren't touched (" + names + ")");
                string pins = dir("pins"); MakeLnk(Path.Combine(pins, "Lunar.lnk"), oldExe);
                Rename.Shortcuts(pins, oldExe, newExe, false);
                Check(Same(LnkTarget(Path.Combine(pins, "Lunar.lnk")), newExe) && Directory.GetFiles(pins).Length == 1, "one pinned to the taskbar keeps its place");

                // ---- updates
                Func<string, string> asset = x => "{\"name\":\"" + x + "\",\"digest\":\"sha256:" + new string(x[0] == 'S' ? 'a' : 'b', 64) + "\",\"browser_download_url\":\"https://github.com/x/y/releases/download/v2.0.0/" + x + "\"}";
                Func<string, string> rel = l => "{\"tag_name\":\"v2.0.0\",\"body\":\"hi\",\"assets\":[" + l + "]}";
                var o1 = Updater.FromRelease(rel(asset("Lunar.exe") + "," + asset("Sovereign.exe"))); var o2 = Updater.FromRelease(rel(asset("Lunar.exe")));
                Check(o1 != null && o1.From.EndsWith("/Sovereign.exe") && o1.Sha256 == new string('a', 64) && o2 != null && o2.From.EndsWith("/Lunar.exe") && o2.Sha256 == new string('b', 64), "updates: Sovereign.exe with its own checksum, or Lunar.exe when that's all there is");
                string r = dir("rel"); put(Path.Combine(r, "Lunar.exe"), "x", 0);
                bool one = Updater.ExeIn(r) == Path.Combine(r, "Lunar.exe"); put(Path.Combine(r, "Sovereign.exe"), "x", 0);
                Check(one && Updater.ExeIn(r) == Path.Combine(r, "Sovereign.exe"), "and the same from a folder");

                // ---- what you made with Lunar still opens
                Configs.Folder = dir("configs");
                put(Path.Combine(Configs.Folder, "Ranked.lunarconfig"), "# Lunar config\n# Name: Ranked\nFps=120\n", 1);
                var list = Configs.List();
                string err, friend = Path.Combine(top, "friend.lunarconfig"); put(friend, "# Lunar config\n# Name: Friend\nFps=144\n", 0);
                var imp = Configs.Parse(File.ReadAllText(friend), true, out err);
                if (imp != null) Configs.Save(imp.Name, imp.Values);
                bool read = list.Count == 1 && list[0].Name == "Ranked" && list[0].Values["Fps"] == "120" && imp != null && imp.Values["Fps"] == "144";
                Configs.Save("Ranked", new Dictionary<string, string> { { "Fps", "60" } });
                list = Configs.List();
                Check(read && list.Count == 2 && list.Single(x => x.Name == "Ranked").Values["Fps"] == "60" && !File.Exists(Path.Combine(Configs.Folder, "Ranked.lunarconfig")), "configs from Lunar still open, and saving one again doesn't leave two " + err);

                string g = dir("cfg"); put(Path.Combine(g, GameEvents.OldCfg), "old", 0); put(Path.Combine(g, "autoexec.cfg"), "mine", 0);
                bool had = GameEvents.HasCfg(g); GameEvents.SetUp(g, "token", true);
                bool swapped = !File.Exists(Path.Combine(g, GameEvents.OldCfg)) && File.Exists(Path.Combine(g, GameEvents.CfgName));
                GameEvents.SetUp(g, "token", false);
                Check(had && swapped && Directory.GetFiles(g).Length == 1, "the kill-marks file in a game's folder is swapped for the new one, and both names go when it's off");
            }
            finally
            {
                Favorites.FileName = favWas; Recordings.FileName = recWas; ClipNotes.FileName = notesWas; Configs.Folder = cfgWas;
                try { Directory.Delete(top, true); } catch { }
            }
        }

        static bool Same(string a, string b) { return string.Equals(Path.GetFullPath(a ?? "."), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
    }
}
