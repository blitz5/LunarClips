using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

using Microsoft.Win32;

namespace Sovereign
{
    /// <summary>
    /// The mic engine: Equalizer APO's own, unchanged files (GPL v2 or later, a program of its own, with its license beside
    /// it), carried inside Sovereign and set up by it, so nobody has to install Equalizer APO first. It can't run inside
    /// Sovereign: to change the mic for every app it has to sit in Windows' sound, which loads it from Program Files.
    ///
    /// Putting it there takes an administrator, so the page starts Sovereign once more with "--mic-engine" and Windows
    /// asks. That copy does the one job and ends. Everything it changes is written down first, and taking it out puts it back.
    ///
    /// With an Equalizer APO installed already, its sets and plugins are copied over and Windows is pointed at our copy;
    /// the microphones stay as they are. The old one isn't touched until you remove it, so there's a way back.
    /// </summary>
    static class MicEngine
    {
        public enum Has { Nothing, EqualizerApo, Ours }

        internal const string Pre = "{EACD2258-FCAC-4FF4-B36D-419E924A6D79}", Post = "{EC1CC9CE-FAED-4822-828A-82A81A6F018F}";
        const string Apo = @"SOFTWARE\EqualizerAPO", Children = Apo + @"\Child APOs", Ours = @"SOFTWARE\Sovereign\MicEngine";
        const string Devices = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\", Audio = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Audio";
        const string Listed = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\EqualizerAPO";
        const string Unsigned = "DisableProtectedAudioDG";

        // the places on a device where an effect can sit: the two old ones (before, after), then Windows 8.1's three
        const string Fx = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},", ModesFor = "{d3993a3f-99c2-4402-b5ec-a92a0367664b},5", Everyday = "{C18E2F7E-933D-4965-B7D1-1EEF228D2AF3}";
        const string OffSwitch = "{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5", Title = "{b725f130-47ef-101a-a5f1-02608c9eebac},10";
        static readonly string[] Slots = { Fx + "1", Fx + "2", Fx + "5", Fx + "6", Fx + "7" };
        const string NoValue = "!VALUE", NoKey = "!KEY";         // how the engine itself notes "there was nothing here"

        /// <summary>What it works on. Tests have one of their own; without it they can't change anything.</summary>
        internal class World
        {
            public Func<RegistryKey> Root = () => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            public string Programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StartMenu = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
            public Func<string, bool, bool> Register = RegSvr;
            public Action RestartSound = MicEngine.RestartSound;
        }
        internal static World Test;
        static readonly World real = new World();
        static World W { get { if (Test == null && AppSettings.SaveTo != null) throw new InvalidOperationException("a test without a PC of its own"); return Test ?? real; } }

        public static string Home { get { return Path.Combine(W.Programs, "Sovereign", "Mic"); } }
        public static string Plugins { get { return Path.Combine(Home, "VSTPlugins"); } }
        public static string Editor { get { return Path.Combine(Home, "Editor.exe"); } }

        static string Read(string key, string name)
        {
            using (var root = W.Root()) using (var k = root.OpenSubKey(key)) return k == null ? null : k.GetValue(name) as string;
        }

        static bool Same(string a, string b) { return string.Equals((a ?? "").TrimEnd('\\'), (b ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }

        public static Has Now
        {
            get
            {
                try
                {
                    if (Test == null && AppSettings.SaveTo != null) return Has.Nothing;
                    string at = Read(Apo, "InstallPath");
                    if (string.IsNullOrEmpty(at) || !File.Exists(Path.Combine(at, "EqualizerAPO.dll"))) return Has.Nothing;
                    return Same(at, Home) ? Has.Ours : Has.EqualizerApo;
                }
                catch { return Has.Nothing; }
            }
        }

        /// <summary>The Equalizer APO that was here before ours, while its files are still there. Otherwise null.</summary>
        public static string Old
        {
            get
            {
                if (Now != Has.Ours) return null;
                string at = Read(Ours, "Old");
                return !string.IsNullOrEmpty(at) && File.Exists(Path.Combine(at, "EqualizerAPO.dll")) ? at : null;
            }
        }

        /// <summary>Whether this build carries the engine's files.</summary>
        public static bool Inside { get { return Assembly.GetExecutingAssembly().GetManifestResourceInfo("mic-engine.zip") != null; } }

        // ------------------------------------------------------------ from the page: asks Windows, then waits for it
        /// <summary>Does one job as administrator. Calls back with "" when it worked, null when you said no, or what went wrong.</summary>
        public static void Ask(string job, string micId, Action<string> done)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string says;
                try
                {
                    if (Test != null) says = Do(job, Guid(micId));
                    else if (AppSettings.SaveTo != null) says = "Not in a test";
                    else
                    {
                        using (var p = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--mic-engine " + job + " " + Guid(micId)) { Verb = "runas", UseShellExecute = true }))
                        {
                            p.WaitForExit();
                            says = p.ExitCode == 0 ? "" : Read(Ours, "Problem") ?? "It stopped halfway. The log has more.";
                        }
                    }
                }
                catch (System.ComponentModel.Win32Exception ex) { says = ex.NativeErrorCode == 1223 ? null : ex.Message; }      // 1223: you clicked No
                catch (Exception ex) { says = ex.Message; }
                done(says);
            });
        }

        static string Guid(string id) { var m = Regex.Match(id ?? "", @"\{[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}\}$"); return m.Success ? m.Value.ToLowerInvariant() : ""; }

        /// <summary>The copy Windows started as administrator.</summary>
        internal static int Elevated(string[] args)
        {
            string says = Do(args.Length > 1 ? args[1] : "", Guid(args.Length > 2 ? args[2] : ""));
            try { using (var root = W.Root()) using (var k = root.CreateSubKey(Ours)) if (says == "") k.DeleteValue("Problem", false); else k.SetValue("Problem", says); } catch { }
            if (says == "" && args[1] == "off") try { Tidy(); } catch { }
            return says == "" ? 0 : 1;
        }

        internal static string Do(string job, string mic)
        {
            var undo = new Stack<Action>();
            try
            {
                switch (job)
                {
                    case "on": On(mic, undo); break;
                    case "off": Off(undo); break;
                    case "remove-old": RemoveOld(); break;
                    default: return "Unknown job";
                }
                Log.Write("Mic engine: " + job + " " + mic + " done");
                return "";
            }
            catch (Exception ex)
            {
                Log.Write("Mic engine: " + job + " " + mic + " failed: " + ex);
                while (undo.Count > 0) try { undo.Pop()(); } catch (Exception again) { Log.Write("Mic engine: putting it back: " + again.Message); }
                return ex.Message;
            }
        }

        // ------------------------------------------------------------ on
        static void On(string mic, Stack<Action> undo)
        {
            if (mic == "") throw new Exception("No microphone to turn it on for");
            var before = Now;
            string old = Read(Apo, "InstallPath"), oldConfig = Read(Apo, "ConfigPath"), home = Home, config = Path.Combine(home, "config"), dll = Path.Combine(home, "EqualizerAPO.dll");
            Unpack(home);
            Directory.CreateDirectory(config);
            Directory.CreateDirectory(Plugins);
            if (Test == null)
            {
                // the sets are yours to change without asking Windows each time, the way Equalizer APO has it
                var acl = Directory.GetAccessControl(config);
                acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.Modify, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                Directory.SetAccessControl(config, acl);
            }

            using (var root = W.Root())
            {
                if (before == Has.EqualizerApo)
                {
                    if (string.IsNullOrEmpty(oldConfig)) oldConfig = Path.Combine(old, "config");
                    Copy(Path.Combine(old, "VSTPlugins"), Plugins);
                    Copy(oldConfig, config);
                    foreach (string f in Directory.GetFiles(config, "*.txt", SearchOption.AllDirectories)) Move(f, old, home);
                    using (var k = root.CreateSubKey(Ours)) { k.SetValue("Old", old); k.SetValue("OldConfig", oldConfig); }
                }
                if (!File.Exists(Path.Combine(config, "config.txt"))) File.WriteAllText(Path.Combine(config, "config.txt"), "");

                if (before != Has.Ours)
                {
                    undo.Push(() =>
                    {
                        using (var r = W.Root())
                        {
                            if (before == Has.EqualizerApo) { using (var k = r.CreateSubKey(Apo)) { k.SetValue("InstallPath", old); k.SetValue("ConfigPath", oldConfig); } W.Register(Path.Combine(old, "EqualizerAPO.dll"), true); }
                            else { W.Register(dll, false); Forget(r); }
                            r.DeleteSubKeyTree(Ours, false);
                        }
                    });
                    using (var k = root.CreateSubKey(Apo))
                    {
                        k.SetValue("InstallPath", home);
                        k.SetValue("ConfigPath", config);
                        if (k.GetValue("EnableTrace") == null) k.SetValue("EnableTrace", "false");
                    }
                }
                using (var k = root.CreateSubKey(Audio))
                    if (!(k.GetValue(Unsigned) is int) || (int)k.GetValue(Unsigned) != 1)
                    {
                        // Windows' sound only takes effects Microsoft signed, unless this says otherwise
                        using (var o = root.CreateSubKey(Ours)) o.SetValue("Unsigned", 1);
                        undo.Push(() => { using (var r = W.Root()) using (var a = r.CreateSubKey(Audio)) a.DeleteValue(Unsigned, false); });
                        k.SetValue(Unsigned, 1, RegistryValueKind.DWord);
                    }
                if (!W.Register(dll, true)) throw new Exception("Windows didn't accept the mic engine");
                undo.Push(() => { using (var r = W.Root()) using (var c = r.OpenSubKey(Children)) if (c != null && before == Has.Nothing) foreach (string g in c.GetSubKeyNames()) Detach(r, g); });
                Attach(root, mic);
            }
            W.RestartSound();
        }

        static string Device(RegistryKey root, string guid)
        {
            foreach (string kind in new[] { "Capture\\", "Render\\" }) using (var k = root.OpenSubKey(Devices + kind + guid)) if (k != null) return Devices + kind + guid;
            return null;
        }

        /// <summary>Puts the engine in front of a microphone, and notes what was in its places.</summary>
        static void Attach(RegistryKey root, string guid)
        {
            string at = Devices + "Capture\\" + guid;
            using (var k = root.OpenSubKey(at)) if (k == null) throw new Exception("Windows doesn't know that microphone any more");
            string fx = at + "\\FxProperties";
            bool had;
            using (var k = root.OpenSubKey(fx)) had = k != null;
            if (!had)
            {
                try { root.CreateSubKey(fx).Dispose(); }
                catch (UnauthorizedAccessException) { Own(root, at); root.CreateSubKey(fx).Dispose(); }
            }
            using (var k = root.OpenSubKey(fx, RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryRights.ReadKey | RegistryRights.SetValue))
            {
                var was = Slots.Select(s => k.GetValue(s) as string).ToArray();
                if (was.Any(v => Same(v, Pre))) return;                                       // it's there already
                bool any = k.GetValueNames().Any(n => n.StartsWith(Fx, StringComparison.OrdinalIgnoreCase) && new[] { "5", "6", "7", "13", "14", "15" }.Contains(n.Substring(Fx.Length)));
                bool oldWay = !any && (was[0] != null || was[1] != null);                     // a driver from before Windows 8.1
                // what ran in front of the mic before keeps running: the engine calls it first
                string next = (oldWay ? was[0] : was[2] ?? (was[4] == null ? was[0] : null)) ?? "";

                using (var c = root.CreateSubKey(Children + "\\" + guid))
                {
                    for (int i = 0; i < Slots.Length; i++) c.SetValue(Slots[i], !had ? NoKey : was[i] ?? NoValue);
                    c.SetValue("PreMixChild", next);
                    c.SetValue("PostMixChild", "");
                    c.SetValue("AllowSilentBufferModification", "false");
                    c.SetValue("Version", "2");
                }
                using (var o = root.CreateSubKey(Ours + "\\" + guid))
                {
                    if (!oldWay && k.GetValue(ModesFor) == null) { o.SetValue("Modes", 1); k.SetValue(ModesFor, new[] { Everyday }, RegistryValueKind.MultiString); }
                    object off = k.GetValue(OffSwitch);
                    if (off is int) { o.SetValue("Off", off); k.DeleteValue(OffSwitch, false); }        // "disable all enhancements" would skip it
                }
                if (!had) k.SetValue(Title, "Equalizer APO");
                k.SetValue(oldWay ? Slots[0] : Slots[2], Pre);
                if (!oldWay) foreach (string s in new[] { Slots[0], Slots[1] }) k.DeleteValue(s, false);
            }
        }

        // ------------------------------------------------------------ off
        /// <summary>Takes the engine out. With the old Equalizer APO still there, that one is back; otherwise every device is as it was. The sets and plugins stay in their folder.</summary>
        static void Off(Stack<Action> undo)
        {
            if (Now != Has.Ours) return;
            string old = Old, oldConfig = Read(Ours, "OldConfig"), dll = Path.Combine(Home, "EqualizerAPO.dll");
            using (var root = W.Root())
            {
                if (old != null)
                {
                    using (var k = root.CreateSubKey(Apo)) { k.SetValue("InstallPath", old); k.SetValue("ConfigPath", oldConfig); }
                    undo.Push(() => { using (var r = W.Root()) using (var k = r.CreateSubKey(Apo)) { k.SetValue("InstallPath", Home); k.SetValue("ConfigPath", Path.Combine(Home, "config")); } W.Register(dll, true); });
                    if (!W.Register(Path.Combine(old, "EqualizerAPO.dll"), true)) throw new Exception("Windows didn't take the old Equalizer APO back");
                }
                else
                {
                    using (var c = root.OpenSubKey(Children)) if (c != null) foreach (string g in c.GetSubKeyNames()) Detach(root, g);
                    W.Register(dll, false);
                    // it was ours to allow, or came along with the Equalizer APO we replaced, whose own uninstaller takes it back too
                    bool ours;
                    using (var o = root.OpenSubKey(Ours)) ours = o != null && (o.GetValue("Unsigned") != null || o.GetValue("Old") != null);
                    if (ours) using (var k = root.CreateSubKey(Audio)) k.DeleteValue(Unsigned, false);
                    Forget(root);
                }
            }
            W.RestartSound();
            using (var root = W.Root()) root.DeleteSubKeyTree(Ours, false);
            Clear(Home);
        }

        static void Forget(RegistryKey root)
        {
            bool bare;
            using (var k = root.OpenSubKey(Apo, true))
            {
                if (k == null) return;
                foreach (string n in new[] { "InstallPath", "ConfigPath", "EnableTrace" }) k.DeleteValue(n, false);
                using (var c = k.OpenSubKey("Child APOs")) bare = c == null || c.SubKeyCount == 0;
            }
            if (bare) root.DeleteSubKeyTree(Apo, false);
        }

        /// <summary>A device as it was: only places that still hold the engine, or that it emptied, are written.</summary>
        static void Detach(RegistryKey root, string guid)
        {
            string at = Device(root, guid), fx = at + "\\FxProperties";
            using (var c = root.OpenSubKey(Children + "\\" + guid))
            using (var o = root.OpenSubKey(Ours + "\\" + guid))
            using (var k = at == null ? null : root.OpenSubKey(fx, RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryRights.ReadKey | RegistryRights.SetValue))
                if (c != null && k != null)
                {
                    foreach (string s in Slots)
                    {
                        string now = k.GetValue(s) as string, was = c.GetValue(s) as string;
                        if (now != null && !Same(now, Pre) && !Same(now, Post)) continue;     // something else moved in since
                        if (string.IsNullOrEmpty(was) || was == NoValue || was == NoKey) k.DeleteValue(s, false); else k.SetValue(s, was);
                    }
                    if (o != null && o.GetValue("Modes") != null) k.DeleteValue(ModesFor, false);
                    if (o != null && o.GetValue("Off") is int) k.SetValue(OffSwitch, o.GetValue("Off"), RegistryValueKind.DWord);
                    if (Same(c.GetValue(Slots[0]) as string, NoKey)) k.DeleteValue(Title, false);
                }
            using (var c = root.OpenSubKey(Children + "\\" + guid))
                if (c != null && at != null && Same(c.GetValue(Slots[0]) as string, NoKey))
                {
                    bool empty;
                    using (var k = root.OpenSubKey(fx)) empty = k != null && k.ValueCount == 0 && k.SubKeyCount == 0;
                    if (empty) try { root.DeleteSubKey(fx, false); } catch (UnauthorizedAccessException) { }          // an empty one does nothing
                }
            root.DeleteSubKeyTree(Children + "\\" + guid, false);
            root.DeleteSubKeyTree(Ours + "\\" + guid, false);
        }

        // ------------------------------------------------------------ the old Equalizer APO
        /// <summary>Deletes the old program, once everything of yours in it is in our folder too.</summary>
        static void RemoveOld()
        {
            string old = Old;
            if (old == null) return;
            string config = Read(Ours, "OldConfig") ?? Path.Combine(old, "config");
            if (Test == null && Process.GetProcesses().Any(p => { try { return p.MainModule.FileName.StartsWith(old + "\\", StringComparison.OrdinalIgnoreCase); } catch { return false; } }))
                throw new Exception("Close Equalizer APO's own window first");
            foreach (var pair in new[] { new[] { Path.Combine(old, "VSTPlugins"), Plugins }, new[] { config, Path.Combine(Home, "config") } })
                if (Directory.Exists(pair[0])) foreach (string f in Directory.GetFiles(pair[0], "*", SearchOption.AllDirectories))
                {
                    string mine = pair[1] + f.Substring(pair[0].Length);
                    if (File.Exists(mine)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(mine));           // added to the old folder since
                    File.Copy(f, mine);
                }
            string menu = Read(Apo, "Start Menu Folder");
            // by name, not the whole folder: it may have been installed into one with other things in it
            foreach (string d in new[] { "qt", "VSTPlugins" }.Concat(Same(config, Path.Combine(old, "config")) ? new[] { "config" } : new string[0])) if (Directory.Exists(Path.Combine(old, d))) Directory.Delete(Path.Combine(old, d), true);
            foreach (string f in Directory.GetFiles(old))
                if (Regex.IsMatch(Path.GetFileName(f), @"^(EqualizerAPO\.dll|Editor\.exe|DeviceSelector\.exe|Configurator\.exe|Benchmark\.exe|VoicemeeterClient\.exe|UpdateChecker\.exe|Uninstall\.exe|(Qt\d|lib)?\w+(-\d)?\.dll|Configuration (reference|tutorial) \(online\)\.url|backup_.*\.reg)(\.old.*)?$", RegexOptions.IgnoreCase)) File.Delete(f);
            if (!Directory.EnumerateFileSystemEntries(old).Any()) Directory.Delete(old);
            if (!Same(config, Path.Combine(old, "config")) && Directory.Exists(config)) Log.Write("Mic engine: the old sets in " + config + " stay there");
            using (var root = W.Root())
            {
                root.DeleteSubKeyTree(Listed, false);
                using (var k = root.CreateSubKey(Apo)) k.DeleteValue("Start Menu Folder", false);
            }
            if (Regex.IsMatch(menu ?? "", @"^Equalizer APO[ \w.]*$") && Directory.Exists(Path.Combine(W.StartMenu, menu))) Directory.Delete(Path.Combine(W.StartMenu, menu), true);
        }

        // ------------------------------------------------------------ files
        static void Unpack(string to)
        {
            Directory.CreateDirectory(to);
            foreach (string f in Directory.GetFiles(to, "*.old*", SearchOption.AllDirectories)) try { File.Delete(f); } catch { }
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("mic-engine.zip"))
            {
                if (s == null) throw new Exception("This build doesn't have the mic engine in it");
                using (var zip = new ZipArchive(s))
                    foreach (var e in zip.Entries.Where(x => x.Name != ""))
                    {
                        string f = Path.GetFullPath(Path.Combine(to, e.FullName));
                        if (!f.StartsWith(to + "\\", StringComparison.OrdinalIgnoreCase)) throw new Exception("Bad file in the mic engine");
                        var fi = new FileInfo(f);
                        if (fi.Exists && fi.Length == e.Length && Math.Abs((fi.LastWriteTimeUtc - e.LastWriteTime.UtcDateTime).TotalSeconds) < 3) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(f));
                        if (fi.Exists) Aside(f);
                        using (var i = e.Open()) using (var o = File.Create(f)) i.CopyTo(o);
                        File.SetLastWriteTimeUtc(f, e.LastWriteTime.UtcDateTime);
                    }
            }
        }

        // Windows' sound may be using it: a file in use can be renamed, not replaced
        static void Aside(string f) { try { File.Delete(f); } catch { File.Move(f, f + ".old" + DateTime.UtcNow.Ticks); } }

        /// <summary>The engine's own files go. The sets and plugins stay: they're yours.</summary>
        static void Clear(string home)
        {
            try
            {
                foreach (string f in Directory.GetFiles(home)) try { Aside(f); } catch { }
                if (Directory.Exists(Path.Combine(home, "qt"))) Directory.Delete(Path.Combine(home, "qt"), true);
                Tidy();
            }
            catch (Exception ex) { Log.Write("Mic engine: some of its files stay until the next time: " + ex.Message); }
        }
        static void Tidy() { foreach (string f in Directory.GetFiles(Home, "*.old*")) try { File.Delete(f); } catch { } }

        static void Copy(string from, string to)
        {
            if (!Directory.Exists(from)) return;
            long need = new DirectoryInfo(from).GetFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
            if (new DriveInfo(Path.GetPathRoot(to)).AvailableFreeSpace < need + (200L << 20)) throw new Exception("There isn't enough free space for your plugins (" + (need >> 20) + " MB)");
            foreach (string f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                string t = to + f.Substring(from.Length);
                FileInfo a = new FileInfo(f), b = new FileInfo(t);
                if (b.Exists && b.Length == a.Length && b.LastWriteTimeUtc == a.LastWriteTimeUtc) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(t));
                File.Copy(f, t, true);
            }
        }

        /// <summary>A set that names a plugin by its full path finds it in the new folder. Byte for byte, whatever its encoding.</summary>
        static void Move(string file, string from, string to)
        {
            var plain = Encoding.GetEncoding(28591);
            string text = plain.GetString(File.ReadAllBytes(file)), now = Regex.Replace(text, Regex.Escape(from.TrimEnd('\\')) + @"(?=\\)", to.Replace("$", "$$"), RegexOptions.IgnoreCase);
            if (now == text) return;
            var when = File.GetLastWriteTimeUtc(file);
            File.WriteAllBytes(file, plain.GetBytes(now));
            File.SetLastWriteTimeUtc(file, when);
        }

        // ------------------------------------------------------------ Windows
        static bool RegSvr(string dll, bool on)
        {
            using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "regsvr32.exe"), (on ? "/s \"" : "/u /s \"") + dll + "\"") { UseShellExecute = false }))
                return p.WaitForExit(30000) && p.ExitCode == 0;
        }

        /// <summary>Sound stops and starts again, so that Windows loads the engine. What depended on it comes back too.</summary>
        static void RestartSound()
        {
            using (var s = new ServiceController("Audiosrv"))
            {
                var after = s.DependentServices.Where(d => d.Status == ServiceControllerStatus.Running).ToList();
                try
                {
                    if (s.Status != ServiceControllerStatus.Stopped) { s.Stop(); s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30)); }
                }
                finally
                {
                    for (int i = 0; ; i++)
                        try { s.Refresh(); if (s.Status == ServiceControllerStatus.Stopped) s.Start(); s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(8)); break; }
                        catch (Exception) { if (i == 3) throw new Exception("Windows' sound didn't start again. Restart your PC and it's back."); Thread.Sleep(500); }
                    foreach (var d in after) try { d.Refresh(); if (d.Status == ServiceControllerStatus.Stopped) d.Start(); } catch { }
                }
            }
        }

        // A microphone that never had an effect has no place for one, and only Windows itself may add it: take the key over first
        static void Own(RegistryKey root, string key)
        {
            Privilege("SeTakeOwnershipPrivilege");
            var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            using (var k = root.OpenSubKey(key, RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryRights.TakeOwnership))
            {
                var acl = new RegistrySecurity();
                acl.SetOwner(admins);
                k.SetAccessControl(acl);
            }
            using (var k = root.OpenSubKey(key, RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryRights.ChangePermissions | RegistryRights.ReadPermissions))
            {
                var acl = k.GetAccessControl(AccessControlSections.Access);
                acl.AddAccessRule(new RegistryAccessRule(admins, RegistryRights.FullControl, InheritanceFlags.ContainerInherit, PropagationFlags.None, AccessControlType.Allow));
                k.SetAccessControl(acl);
            }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct Privileges { public int Count; public long Luid; public int Attributes; }
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool LookupPrivilegeValue(string system, string name, out long luid);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool AdjustTokenPrivileges(IntPtr token, bool none, ref Privileges to, int size, IntPtr before, IntPtr got);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        static void Privilege(string name)
        {
            IntPtr token;
            if (!OpenProcessToken(Process.GetCurrentProcess().Handle, 0x28, out token)) throw new System.ComponentModel.Win32Exception();
            try
            {
                var p = new Privileges { Count = 1, Attributes = 2 };
                if (!LookupPrivilegeValue(null, name, out p.Luid) || !AdjustTokenPrivileges(token, false, ref p, 0, IntPtr.Zero, IntPtr.Zero) || Marshal.GetLastWin32Error() != 0) throw new System.ComponentModel.Win32Exception();
            }
            finally { CloseHandle(token); }
        }
    }
}
