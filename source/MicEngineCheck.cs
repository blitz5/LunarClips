using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;

using Microsoft.Win32;

namespace Sovereign
{
    // Self-test: the mic engine, on a made-up PC: a corner of the registry and folders of its own. Windows' sound is never touched here.
    static partial class SelfCheck
    {
        const string FxIn = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},", FxModes = "{d3993a3f-99c2-4402-b5ec-a92a0367664b},5", FxOff = "{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5";
        const string MicBare = "{00000000-0000-0000-0000-0000000000a1}", MicNew = "{00000000-0000-0000-0000-0000000000a2}", MicOldWay = "{00000000-0000-0000-0000-0000000000a3}", MicBusy = "{00000000-0000-0000-0000-0000000000a4}";
        const string Mics = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture\", AudioKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Audio";

        /// <summary>Everything under a key as text, to see that it's the same afterwards.</summary>
        static string Tree(RegistryKey k, string at = "")
        {
            var sb = new StringBuilder();
            foreach (string n in k.GetValueNames().OrderBy(x => x, StringComparer.Ordinal)) { object v = k.GetValue(n); sb.Append(at + n + " " + k.GetValueKind(n) + "=" + (v is string[] ? string.Join(",", (string[])v) : v) + "\n"); }
            foreach (string s in k.GetSubKeyNames().OrderBy(x => x, StringComparer.Ordinal)) using (var c = k.OpenSubKey(s)) sb.Append(at + s + "\\\n" + Tree(c, at + s + "\\"));
            return sb.ToString();
        }

        static void MicEngineTest(Core core)
        {
            Check(MicEngine.Now == MicEngine.Has.Nothing, "a test without a PC of its own sees no engine");
            string no = null;
            try { MicEngine.Do("on", MicNew); } catch (Exception ex) { no = ex.Message; }
            Check(no != null || MicEngine.Now == MicEngine.Has.Nothing, "and can't put one in");
            if (!MicEngine.Inside) { Say("  (this build has no mic engine in it)"); return; }

            string root = @"Software\SovereignTest\" + System.Guid.NewGuid().ToString("N"), pc = Path.Combine(dir, "micpc"), programs = Path.Combine(pc, "Program Files"), menu = Path.Combine(pc, "Start");
            var did = new List<string>();
            bool takes = true;
            Func<RegistryKey> hklm = () => Registry.CurrentUser.CreateSubKey(root);
            Action<Action<RegistryKey>> reg = a => { using (var k = hklm()) a(k); };
            Func<string, string, object> val = (key, name) => { using (var r = hklm()) using (var k = r.OpenSubKey(key)) return k == null ? null : k.GetValue(name); };
            Func<string, string, object> mic = (guid, name) => val(Mics + guid + "\\FxProperties", name);
            Func<string> all = () => { using (var k = hklm()) return Tree(k); };
            var world = new MicEngine.World
            {
                Root = hklm, Programs = programs, StartMenu = menu, RestartSound = () => did.Add("sound"),
                Register = (dll, on) =>
                {
                    did.Add((on ? "+" : "-") + Path.GetFileName(Path.GetDirectoryName(dll)));
                    if (on && !takes && dll.Contains("\\Sovereign\\Mic\\")) return false;
                    if (on && !File.Exists(dll)) return false;
                    reg(r => { if (on) using (var k = r.CreateSubKey(@"SOFTWARE\Classes\CLSID\" + MicEngine.Pre)) k.SetValue("", dll); else r.DeleteSubKeyTree(@"SOFTWARE\Classes", false); });
                    return true;
                }
            };
            try
            {
                reg(r =>
                {
                    r.CreateSubKey(Mics + MicBare).Dispose();
                    using (var k = r.CreateSubKey(Mics + MicNew + "\\FxProperties")) { k.SetValue("{b725f130-47ef-101a-a5f1-02608c9eebac},10", "Made-up effects"); k.SetValue(FxOff, 1, RegistryValueKind.DWord); }
                    using (var k = r.CreateSubKey(Mics + MicOldWay + "\\FxProperties")) { k.SetValue(FxIn + "1", "{11111111-1111-1111-1111-111111111111}"); k.SetValue(FxIn + "2", "{22222222-2222-2222-2222-222222222222}"); }
                    using (var k = r.CreateSubKey(Mics + MicBusy + "\\FxProperties")) { k.SetValue(FxIn + "5", "{55555555-5555-5555-5555-555555555555}"); k.SetValue(FxIn + "1", "{11111111-1111-1111-1111-111111111111}"); k.SetValue(FxModes, new[] { "{C18E2F7E-933D-4965-B7D1-1EEF228D2AF3}", "{AAAAAAAA-0000-0000-0000-000000000000}" }, RegistryValueKind.MultiString); }
                    r.CreateSubKey(AudioKey).Dispose();
                    r.CreateSubKey("SOFTWARE\\Sovereign").Dispose();
                });
                MicEngine.Test = world;
                string home = MicEngine.Home, config = Path.Combine(home, "config"), untouched = all();

                // ---- nothing there before
                Check(MicEngine.Do("on", "") != "" && MicEngine.Do("on", "{00000000-0000-0000-0000-0000000000ff}") != "" && all() == untouched, "a mic Windows doesn't know: nothing is left behind");
                did.Clear();
                foreach (string g in new[] { MicBare, MicNew, MicOldWay, MicBusy }) { string says = MicEngine.Do("on", g); if (says != "") Check(false, "turning it on: " + says); }
                Check(MicEngine.Now == MicEngine.Has.Ours && File.Exists(Path.Combine(home, "EqualizerAPO.dll")) && File.Exists(Path.Combine(home, "qt", "platforms", "qwindows.dll")) && File.Exists(Path.Combine(home, "License.txt")) && did.Count(d => d == "sound") == 4, "the engine, its editor and its license are unpacked, and the sound restarts once each time");
                IntPtr lib = LoadLibraryEx(Path.Combine(home, "EqualizerAPO.dll"), IntPtr.Zero, 8);      // the way Windows loads it: with what's beside it
                int code = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                Check(lib != IntPtr.Zero && GetProcAddress(lib, "DllGetClassObject") != IntPtr.Zero && GetProcAddress(lib, "DllRegisterServer") != IntPtr.Zero, "the unpacked engine loads, with everything it needs beside it" + (lib == IntPtr.Zero ? " (error " + code + ")" : ""));
                if (lib != IntPtr.Zero) FreeLibrary(lib);
                Check((string)val(@"SOFTWARE\EqualizerAPO", "ConfigPath") == config && (string)val(@"SOFTWARE\EqualizerAPO", "InstallPath") == home && File.Exists(Path.Combine(config, "config.txt")) && (int)val(AudioKey, "DisableProtectedAudioDG") == 1, "it knows where the sets and plugins are, and Windows may load it");
                Check((string)mic(MicBare, FxIn + "5") == MicEngine.Pre && ((string[])mic(MicBare, FxModes)).Length == 1 && (string)val(@"SOFTWARE\EqualizerAPO\Child APOs\" + MicBare, FxIn + "5") == "!KEY", "a mic without any effects gets it, and it's noted that there was nothing");
                Check((string)mic(MicNew, FxIn + "5") == MicEngine.Pre && mic(MicNew, FxOff) == null && (string)val(@"SOFTWARE\EqualizerAPO\Child APOs\" + MicNew, FxIn + "5") == "!VALUE" && (string)val(@"SOFTWARE\EqualizerAPO\Child APOs\" + MicNew, "Version") == "2", "one with its effects switched off in Windows has them on");
                Check((string)mic(MicOldWay, FxIn + "1") == MicEngine.Pre && (string)mic(MicOldWay, FxIn + "2") == "{22222222-2222-2222-2222-222222222222}" && mic(MicOldWay, FxIn + "5") == null && (string)val(@"SOFTWARE\EqualizerAPO\Child APOs\" + MicOldWay, "PreMixChild") == "{11111111-1111-1111-1111-111111111111}", "an older driver gets it in the old place, and its own effect keeps running");
                Check((string)mic(MicBusy, FxIn + "5") == MicEngine.Pre && mic(MicBusy, FxIn + "1") == null && ((string[])mic(MicBusy, FxModes)).Length == 2 && (string)val(@"SOFTWARE\EqualizerAPO\Child APOs\" + MicBusy, "PreMixChild") == "{55555555-5555-5555-5555-555555555555}", "one that has an effect already: that one keeps running too");
                string once = all();
                Check(MicEngine.Do("on", MicBusy) == "" && all() == once, "turning it on again changes nothing");

                File.WriteAllText(Path.Combine(config, "Mine.txt"), "Preamp: 1 dB");
                Check(MicEngine.Do("off", "") == "" && all() == untouched, "taking it out leaves every mic and setting exactly as it was" + (all() == untouched ? "" : ": " + string.Join(" | ", all().Split('\n').Except(untouched.Split('\n')).Concat(untouched.Split('\n').Except(all().Split('\n')).Select(x => "gone " + x)).Take(8))));
                Check(File.Exists(Path.Combine(config, "Mine.txt")) && !File.Exists(Path.Combine(home, "EqualizerAPO.dll")) && !File.Exists(Path.Combine(home, "Editor.exe")) && !Directory.Exists(Path.Combine(home, "qt")), "the program files are gone, your sets stay");

                // something else took its place in the meantime
                MicEngine.Do("on", MicNew);
                reg(r => { using (var k = r.OpenSubKey(Mics + MicNew + "\\FxProperties", true)) k.SetValue(FxIn + "5", "{77777777-7777-7777-7777-777777777777}"); });
                MicEngine.Do("off", "");
                Check((string)mic(MicNew, FxIn + "5") == "{77777777-7777-7777-7777-777777777777}", "another program's effect that came after it isn't taken away");
                reg(r => { using (var k = r.OpenSubKey(Mics + MicNew + "\\FxProperties", true)) k.DeleteValue(FxIn + "5"); });
                Check(all() == untouched, "and the rest is as it was");

                // Windows says no
                takes = false; did.Clear();
                string why = MicEngine.Do("on", MicNew);
                Check(why.Contains("didn't accept") && all() == untouched && !did.Contains("sound"), "if Windows doesn't take it, everything is put back and the sound keeps playing");
                takes = true;

                // ---- an Equalizer APO installed already, with sets and plugins, on one mic
                string old = Path.Combine(programs, "EqualizerAPO"), oldSets = Path.Combine(old, "config"), oldPlugins = Path.Combine(old, "VSTPlugins");
                Directory.Delete(home, true);
                Directory.CreateDirectory(oldSets); Directory.CreateDirectory(Path.Combine(oldPlugins, "Maker")); Directory.CreateDirectory(Path.Combine(old, "qt")); Directory.CreateDirectory(Path.Combine(menu, "Equalizer APO 1.4.2"));
                foreach (string f in new[] { "EqualizerAPO.dll", "Editor.exe", "DeviceSelector.exe", "Qt6Core.dll", "msvcp140_1.dll", "fftw3f.dll", "Uninstall.exe", "backup_My mic_Microphone.reg", "Configuration tutorial (online).url", "qt\\x.dll" }) File.WriteAllText(Path.Combine(old, f), "old");
                byte[] plug = Encoding.ASCII.GetBytes("plugin one");
                File.WriteAllBytes(Path.Combine(oldPlugins, "One.dll"), plug); File.WriteAllText(Path.Combine(oldPlugins, "Maker", "Two.dll"), "two");
                byte[] set = Encoding.Default.GetBytes("# caf\u00e9\r\nVSTPlugin: Library One.dll X 1\r\nVSTPlugin: Library \"" + oldPlugins.ToUpperInvariant() + "\\Maker\\Two.dll\" X 1\r\n");
                File.WriteAllBytes(Path.Combine(oldSets, "My set.txt"), set); File.WriteAllText(Path.Combine(oldSets, "config.txt"), "Include: My set.txt\r\n");
                reg(r =>
                {
                    using (var k = r.CreateSubKey(@"SOFTWARE\EqualizerAPO")) { k.SetValue("InstallPath", old); k.SetValue("ConfigPath", oldSets); k.SetValue("EnableTrace", "false"); k.SetValue("Start Menu Folder", "Equalizer APO 1.4.2"); }
                    using (var k = r.CreateSubKey(@"SOFTWARE\EqualizerAPO\Child APOs\" + MicNew)) { foreach (string s in new[] { "1", "2", "5", "6", "7" }) k.SetValue(FxIn + s, "!VALUE"); k.SetValue("PreMixChild", ""); k.SetValue("PostMixChild", ""); k.SetValue("AllowSilentBufferModification", "false"); k.SetValue("Version", "2"); }
                    using (var k = r.CreateSubKey(Mics + MicNew + "\\FxProperties")) { k.SetValue(FxIn + "5", MicEngine.Pre); k.SetValue(FxModes, new[] { "{C18E2F7E-933D-4965-B7D1-1EEF228D2AF3}" }, RegistryValueKind.MultiString); k.DeleteValue(FxOff); }
                    using (var k = r.CreateSubKey(AudioKey)) k.SetValue("DisableProtectedAudioDG", 1, RegistryValueKind.DWord);
                    r.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\EqualizerAPO").Dispose();
                });
                world.Register(Path.Combine(old, "EqualizerAPO.dll"), true);
                string withOld = all();
                Check(MicEngine.Now == MicEngine.Has.EqualizerApo, "an Equalizer APO that's installed is seen");
                takes = false;
                Check(MicEngine.Do("on", MicNew) != "" && all() == withOld, "if the change doesn't work, the old one is back as it was");
                takes = true;
                string beforeMic; using (var r = hklm()) using (var k = r.OpenSubKey(Mics)) beforeMic = Tree(k);
                Check(MicEngine.Do("on", MicNew) == "" && MicEngine.Now == MicEngine.Has.Ours && MicEngine.Old == old, "building it in: ours is used from then on");
                string afterMic; using (var r = hklm()) using (var k = r.OpenSubKey(Mics)) afterMic = Tree(k);
                Check(beforeMic == afterMic && ((string)val(@"SOFTWARE\Classes\CLSID\" + MicEngine.Pre, "")).StartsWith(home), "the mics aren't touched, only which copy Windows loads");
                Check(File.ReadAllBytes(Path.Combine(MicEngine.Plugins, "One.dll")).SequenceEqual(plug) && File.Exists(Path.Combine(MicEngine.Plugins, "Maker", "Two.dll")) && File.ReadAllText(Path.Combine(config, "config.txt")) == "Include: My set.txt\r\n", "your sets and plugins came along, and the same set is on");
                string moved = Encoding.Default.GetString(File.ReadAllBytes(Path.Combine(config, "My set.txt")));
                Check(moved == "# caf\u00e9\r\nVSTPlugin: Library One.dll X 1\r\nVSTPlugin: Library \"" + home + "\\VSTPLUGINS\\Maker\\Two.dll\" X 1\r\n" && File.ReadAllBytes(Path.Combine(oldSets, "My set.txt")).SequenceEqual(set), "a plugin named by its full path is found in the new folder, and the old file isn't changed");

                Check(MicEngine.Do("off", "") == "" && all() == withOld && MicEngine.Now == MicEngine.Has.EqualizerApo, "going back: the old one is used again, exactly as before" + (all() == withOld ? "" : ": " + string.Join(" | ", all().Split('\n').Except(withOld.Split('\n')).Take(6))));

                // for good
                MicEngine.Do("on", MicNew);
                File.WriteAllText(Path.Combine(oldSets, "Later.txt"), "Preamp: 2 dB"); File.WriteAllText(Path.Combine(old, "My notes.docx"), "mine");
                Check(MicEngine.Do("remove-old", "") == "" && !File.Exists(Path.Combine(old, "EqualizerAPO.dll")) && !Directory.Exists(oldPlugins) && !Directory.Exists(oldSets) && !Directory.Exists(Path.Combine(menu, "Equalizer APO 1.4.2")) && MicEngine.Old == null && MicEngine.Now == MicEngine.Has.Ours, "the old one can go");
                Check(File.Exists(Path.Combine(config, "Later.txt")) && string.Join(",", Directory.GetFileSystemEntries(old).Select(Path.GetFileName)) == "My notes.docx", "a set added there later is taken along first, and files that aren't its own stay");
                Check(MicEngine.Do("off", "") == "" && mic(MicNew, FxIn + "5") == null && val(AudioKey, "DisableProtectedAudioDG") == null && val(@"SOFTWARE\EqualizerAPO", "InstallPath") == null && File.Exists(Path.Combine(MicEngine.Plugins, "One.dll")), "and without it, taking ours out leaves the mic bare, with your plugins kept");
            }
            finally { MicEngine.Test = null; try { Registry.CurrentUser.DeleteSubKeyTree(root, false); } catch { } try { Directory.Delete(pc, true); } catch { } }
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryEx(string file, IntPtr none, int how);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr dll, string name);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr dll);

        /// <summary>For pictures: a PC with nothing, with Equalizer APO, or with ours ("ours, old": and the old one still there).</summary>
        internal static void MadeUpPc(string at, string with)
        {
            string key = @"Software\SovereignTest\sheet" + System.Diagnostics.Process.GetCurrentProcess().Id, programs = Path.Combine(at, "Program Files"), old = Path.Combine(programs, "EqualizerAPO");
            MicEngine.Test = new MicEngine.World { Root = () => Registry.CurrentUser.CreateSubKey(key, RegistryKeyPermissionCheck.Default, RegistryOptions.Volatile), Programs = programs, StartMenu = at, RestartSound = () => { }, Register = (d, on) => true };
            foreach (string d in new[] { MicEngine.Home, old }) { Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, "EqualizerAPO.dll"), ""); }
            using (var r = MicEngine.Test.Root())
            {
                if (with != "") using (var k = r.CreateSubKey(@"SOFTWARE\EqualizerAPO", RegistryKeyPermissionCheck.Default, RegistryOptions.Volatile)) k.SetValue("InstallPath", with == "old" ? old : MicEngine.Home);
                if (with == "ours, old") using (var k = r.CreateSubKey(@"SOFTWARE\Sovereign\MicEngine", RegistryKeyPermissionCheck.Default, RegistryOptions.Volatile)) k.SetValue("Old", old);
            }
        }

        /// <summary>The Mic sets page in each state, on a made-up PC.</summary>
        static void MicEnginePage(Core core, MainWindow w)
        {
            string root = @"Software\SovereignTest\" + System.Guid.NewGuid().ToString("N"), programs = Path.Combine(dir, "micpage");
            var state = MicSets.TestState;
            try
            {
                MicEngine.Test = new MicEngine.World { Root = () => Registry.CurrentUser.CreateSubKey(root), Programs = programs, StartMenu = programs, RestartSound = () => { }, Register = (d, on) => true };
                string home = MicEngine.Home, old = Path.Combine(programs, "Old");
                Directory.CreateDirectory(home); Directory.CreateDirectory(old);
                File.WriteAllText(Path.Combine(old, "EqualizerAPO.dll"), ""); File.WriteAllText(Path.Combine(home, "EqualizerAPO.dll"), "");
                Action<string, string> is_ = (at, was) => { using (var r = Registry.CurrentUser.CreateSubKey(root)) { using (var k = r.CreateSubKey(@"SOFTWARE\EqualizerAPO")) k.SetValue("InstallPath", at); using (var k = r.CreateSubKey(@"SOFTWARE\Sovereign\MicEngine")) k.SetValue("Old", was); } };
                // the page's big buttons, then what its Settings menu has about the engine
                Func<string> page = () => Ui2(() =>
                {
                    w.Reload(); w.UpdateLayout();
                    var b_ = Under<Button>(Part<ContentControl>(w, "host")).Where(b => b.IsVisible).Select(b => Words(b)).Where(t => t.StartsWith("Turn") || t.StartsWith("Build") || t.StartsWith("Get"));
                    return string.Join("|", b_.Concat(w.Sets == null ? new string[0] : MenuOf(w.Sets, "Settings").Select(i => (string)i.Header + (i.IsEnabled ? "" : " (grey)")).SkipWhile(t => !t.StartsWith("Open the plugins folder"))));
                });
                string into = MicEngine.Inside ? "Build it into Sovereign|" : "", menu = MicEngine.Inside ? "|Build Equalizer APO into Sovereign..." : "";
                MicSets.TestState = MicSets.State.NotInstalled;
                string p = page();
                Check(p == "Turn on", "without Equalizer APO one button turns mic sets on: " + p);
                Ui(() => { Click(Under<Button>(Part<ContentControl>(w, "host")).First(b => Words(b).EndsWith("Turn on"))); w.UpdateLayout(); });
                string asks = Ui2(() => Words(Part<Grid>(w, "overlay")));
                Check(asks.Contains("Windows asks") && asks.Contains("hasn't signed") && MicEngine.Now == MicEngine.Has.Nothing, "and it first says what it changes in Windows");
                Ui(() => Click(Under<Button>(Part<Grid>(w, "overlay")).First(b => Words(b) == "Cancel")));
                MicSets.TestState = MicSets.State.Ready;
                is_(old, "");
                p = page(); Check(p == into + "Open the plugins folder|Pick which mics it's on for... (grey)" + menu, "with Equalizer APO installed you can build it in: " + p);
                if (MicEngine.Inside)
                {
                    Ui(() => { Click(Under<Button>(Part<ContentControl>(w, "host")).First(b => Words(b) == "Build it into Sovereign")); w.UpdateLayout(); });
                    asks = Ui2(() => Words(Part<Grid>(w, "overlay")));
                    Check(asks.Contains("are copied into Sovereign's folder") && asks.Contains("you can go back") && MicEngine.Now == MicEngine.Has.EqualizerApo, "and it first says what happens to your sets and plugins");
                    Ui(() => Click(Under<Button>(Part<Grid>(w, "overlay")).First(b => Words(b) == "Cancel")));
                }
                MicSets.TestState = MicSets.State.NotOnThisMic;
                p = page(); Check(p.Contains("Turn it on") && p.Contains(into.TrimEnd('|')), "and with it off for this mic, its own window turns it on: " + p);
                MicSets.TestState = MicSets.State.Ready;
                is_(home, old);
                p = page(); Check(p == "Open the plugins folder|Go back to the old Equalizer APO...|Remove the old Equalizer APO...", "afterwards: the plugins, and the old one to go back to or remove: " + p);
                is_(home, "");
                p = page(); Check(p == "Open the plugins folder|Take it out of Windows...", "without an old one you can take it out: " + p);
            }
            finally { MicEngine.Test = null; MicSets.TestState = state; try { Registry.CurrentUser.DeleteSubKeyTree(root, false); } catch { } Ui(() => w.Reload()); }
        }
    }
}
