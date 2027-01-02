using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace Sovereign
{
    // Self-test: configs (saving, the Config ID, Auto Load, and what one from somebody else can't change) and their page.
    static partial class SelfCheck
    {
        static void ConfigsTest(Core core)
        {
            var S = core.S;
            string keepFolder = Configs.Folder, d = Path.Combine(dir, "configs " + Guid.NewGuid().ToString("N").Substring(0, 8)), saveWas = AppSettings.SaveTo;
            var toClip = Configs.ToClipboard;
            var was = new AppSettings();
            foreach (var f in typeof(AppSettings).GetFields(BindingFlags.Public | BindingFlags.Instance)) if (f.FieldType != typeof(Dictionary<string, string>)) f.SetValue(was, f.GetValue(S));
            Configs.Folder = d;
            MainWindow w = null;
            bool made = false;
            try
            {
                var c = Configs.Save("Ranked: main/alt?", Configs.Capture(S));
                Check(c.Name == "Ranked mainalt" && File.Exists(c.Path), "a config is saved under a name a file can have (" + c.Name + ")");
                var listed = Configs.List();
                var changes = listed.Count == 1 ? Configs.Changes(S, listed[0]) : null;
                Check(changes != null && changes.Count == 0, "read back, it matches what you have now" + (changes != null && changes.Count > 0 ? " (differs: " + string.Join(", ", changes.Take(8)) + ")" : ""));
                Check(!listed[0].Values.Keys.Any(k => Configs.Never.Contains(k)) && new[] { "Fps", "HotkeySaveReplay", "CrosshairStyle", "ClipBlur" }.All(listed[0].Values.ContainsKey) && typeof(AppSettings).GetField("AutoConfig") != null && Configs.Never.All(k => typeof(AppSettings).GetField(k) != null),
                    "it holds capture, hotkeys and the crosshair, and none of: folders, devices, profile, language, updates, the Macros and Find lyrics switches");

                // ---- the ID
                string err;
                var full = Configs.Capture(S);
                full["Fps"] = "144"; full["HotkeySaveReplay"] = "F8"; full["Covers"] = "pic.png@0,0,0.2,1,1"; full["StatsPingHost"] = "203.0.113.9"; full["Macros"] = "a secret macro"; full["Encoder"] = "nvenc"; full["NameTemplate"] = "日本 {game} é";
                string id = Configs.ToId(new Config { Name = "Friend's setup", Values = full });
                var read = Configs.FromId(id, out err);
                var odd = read == null ? new List<string> { err } : full.Where(kv => { string v; return !Configs.NotShared.Contains(kv.Key) && (!read.Values.TryGetValue(kv.Key, out v) || v != kv.Value); }).Select(kv => kv.Key).ToList();
                Check(read != null && read.Name == "Friend's setup" && odd.Count == 0 && read.Values.Count == full.Count - Configs.NotShared.Count(full.ContainsKey), "the Config ID brings every setting over, " + (read == null ? 0 : read.Values.Count) + " of them" + string.Concat(odd.Take(6).Select(x => "; not " + x)));
                Check(read != null && !read.Values.Keys.Any(Configs.NotShared.Contains) && id.Length < 1900 && id.All(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '.'), "it leaves out your macros, pictures, encoder and ping host, and fits in one chat message (" + id.Length + " letters)");
                string cut; var a1 = Configs.FromId(id.Substring(0, id.Length - 9), out cut); string e2; var a2 = Configs.FromId(id.Substring(0, 40) + (id[40] == 'A' ? 'B' : 'A') + id.Substring(41), out e2);
                string e3, e4, e5; var a3 = Configs.FromId("hello there", out e3); var a4 = Configs.FromId("", out e4); var a5 = Configs.FromId("SOV1-" + new string('A', Configs.MaxBytes), out e5);
                Check(a1 == null && a2 == null && cut == "Part of that Config ID is missing" && e2 == cut && a3 == null && a4 == null && a5 == null && e3 == "That isn't a Config ID" && e4 == e3, "one that's cut off, changed, something else or far too long is turned down");
                Check(Configs.FromId("  `" + id.Substring(0, 30) + "\r\n " + id.Substring(30) + "`\n", out err) != null, "spaces and line breaks around it don't matter");

                // one from somebody who wants more than a config may do
                var evil = (string)typeof(Configs).GetMethod("IdOf", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { "# Sovereign config\n# Name: ../../Evil\nFps=144\nUpdateSource=github:someone/elsewhere\nMacrosOn=True\nMacros=x\nLyricsOn=True\nClipsFolder=C:\\Elsewhere\nStatsPingHost=203.0.113.9\nCovers=pic.png@0,0,0.2,1,1\nAutoConfig=x\nNotASetting=1\nQuality=lots\nClipBlur=100\n" });
                var bad = Configs.FromId(evil, out err);
                string usual; Configs.Capture(new AppSettings()).TryGetValue("Quality", out usual);
                Check(bad != null && bad.Values["Fps"] == "144" && bad.Values["ClipBlur"] == "100" && bad.Values["Quality"] == usual && !bad.Values.Keys.Any(k => Configs.Never.Contains(k) || Configs.NotShared.Contains(k) || k == "NotASetting") && bad.Name.IndexOfAny(new[] { '/', '\\' }) < 0,
                    "one that wants your updates, folders, macros or pings only gets what a config may change (" + (bad == null ? err : bad.Name) + ")");

                var i1 = Configs.Import("", id, out err); var i2 = Configs.Import("", id, out err); var i3 = Configs.Import("  Mine now ", id, out err); var i4 = Configs.Import(Configs.BackupName, id, out err);
                string longName = new string('n', 40); var i5 = Configs.Import(longName, id, out err); var i6 = Configs.Import(longName, id, out err);
                Check(i1.Name == "Friend's setup" && i2.Name == "Friend's setup 2" && i3.Name == "Mine now" && i4.Name == Configs.BackupName + " 2" && i5.Name == longName && i6.Name != longName && Configs.List().Count == 7, "importing gives it your name for it, or its own, and never replaces one you have (" + i6.Name.Length + " letters at most)");

                // using one (on a copy of your settings)
                var copy = new AppSettings();
                copy.ClipsFolder = S.ClipsFolder; copy.MacrosOn = false; copy.UpdateSource = "";
                Configs.Apply(copy, new Dictionary<string, string> { { "Fps", "144" }, { "Accent", "#FF6B9A" }, { "MacrosOn", "True" }, { "UpdateSource", "github:x/y" }, { "Language", "de" } });
                Check(copy.Fps == 144 && copy.Accent == "#FF6B9A" && copy.ProfileColor == "#FF6B9A" && !copy.MacrosOn && copy.UpdateSource == "" && copy.Language == "en", "using one changes its settings and nothing it may not hold");

                // ---- Auto Load
                copy = new AppSettings { Fps = 75, AutoConfig = "mine NOW" };
                bool first = Configs.AutoLoad(copy), second = Configs.AutoLoad(copy);
                var kept = Configs.List().FirstOrDefault(x => x.Name == Configs.BackupName);
                Check(first && !second && copy.Fps == 144 && copy.HotkeySaveReplay == "F8" && kept != null && kept.Values["Fps"] == "75", "Auto Load puts the config on as Sovereign starts, and keeps what was there");
                copy = new AppSettings { Fps = 75, AutoConfig = "gone" }; var none = new AppSettings { Fps = 75 };
                Check(!Configs.AutoLoad(copy) && copy.Fps == 75 && !Configs.AutoLoad(none) && none.Fps == 75, "with that config gone, or none set, nothing changes");
                foreach (var x in Configs.List()) Configs.Delete(x);
                Check(Configs.List().Count == 0, "and deleted");

                // ---- the page, with its buttons pressed
                var said = new List<string>(); string clip = null;
                Toast.Instead = (title, sub) => said.Add(title + ": " + sub);
                Configs.ToClipboard = x => clip = x;
                AppSettings.SaveTo = Path.Combine(d, "settings.ini"); S.AutoConfig = "";
                Ui(() =>
                {
                    if (core.Overlays == null) { made = true; core.Overlays = new Overlays(core) { Live = false }; core.Crosshair = new Crosshairs(core) { Live = false }; core.Music = new MusicMonitor(core); }
                    w = new MainWindow(core) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, ShowActivated = false, ShowInTaskbar = false };
                    w.Show();
                    w.Navigate("configs");
                    w.UpdateLayout();
                });
                Func<DependencyObject> at = () => (DependencyObject)Part<ContentControl>(w, "host").Content;
                Func<string, Button> btn = x => Under<Button>(at()).First(b => b.Content is TextBlock && ((TextBlock)b.Content).Text == x);
                Action<string> press = x => Ui(() => { Click(btn(x)); w.UpdateLayout(); });
                Func<List<TextBox>> boxes = () => Under<TextBox>(at()).ToList();
                Func<ComboBox> list = () => Under<ComboBox>(at()).First();
                Func<string> picked = () => Ui2(() => ((ComboBoxItem)list().SelectedItem).Content as string);
                Action<string> yes = x => Ui(() => { var o = Part<Grid>(w, "overlay"); w.UpdateLayout(); Click(Under<Button>(o).First(b => b.Content as string == x)); w.UpdateLayout(); });
                string words = Ui2(() => Words(at()));
                Check(words == "Save Config name Save Config Refresh Load Selected configuration Save a config to load a config Config ID Copy ID Load Config Delete Config Set as Auto Load Imports Import name Config ID Import Config", "the page is those three cards and nothing else: " + words);
                Check(Ui2(() => new[] { "Copy ID", "Load Config", "Delete Config", "Set as Auto Load" }.All(x => !btn(x).IsEnabled) && boxes().Count == 4), "with nothing saved there's nothing to load, copy or delete");

                press("Save Config"); int nothing = Configs.List().Count;
                S.Fps = 60; S.ClipBlur = 0;
                Ui(() => boxes()[0].Text = "Smooth"); press("Save Config");
                S.Fps = 240; S.ClipBlur = 100;
                Ui(() => boxes()[0].Text = "Ranked"); press("Save Config");
                Check(nothing == 0 && Configs.List().Count == 2 && picked() == "Ranked" && Ui2(() => list().Items.Count) == 2, "Save Config saves it and picks it (" + picked() + ")");
                S.Fps = 120; press("Save Config"); yes("Replace");
                Check(Configs.List().Count == 2 && Configs.List().First(x => x.Name == "Ranked").Values["Fps"] == "120", "the same name again asks first, then replaces it");

                press("Copy ID");
                string shown = Ui2(() => boxes()[1].Text);
                Check(clip != null && clip == shown && Configs.FromId(clip, out err) != null && Ui2(() => boxes()[1].IsReadOnly), "Copy ID copies what's in the box (" + shown.Length + " letters)");

                Ui(() => { list().SelectedIndex = 1; w.UpdateLayout(); });
                press("Load Config");
                Check(picked() == "Smooth" && S.Fps == 60 && S.ClipBlur == 0 && Configs.List().Any(x => x.Name == Configs.BackupName && x.Values["Fps"] == "120"), "Load Config puts it on, and keeps what you had as Before switching (" + S.Fps + " fps)");

                press("Set as Auto Load"); bool set = S.AutoConfig == "Smooth" && Ui2(() => btn("Stop Auto Load").IsEnabled);
                press("Stop Auto Load"); bool off = S.AutoConfig == ""; press("Set as Auto Load");
                press("Delete Config"); yes("Delete");
                Check(set && off && S.AutoConfig == "" && !Configs.List().Any(x => x.Name == "Smooth") && S.Fps == 60, "Auto Load turns on and off, and goes when its config is deleted");

                File.WriteAllText(Path.Combine(d, "By hand" + Configs.Ext), "# Sovereign config\n# Name: By hand\nFps=90\n");
                int before = Ui2(() => list().Items.Count); press("Refresh");
                Check(Ui2(() => list().Items.Count) == before + 1, "Refresh finds one put in the folder by hand");

                Ui(() => { boxes()[2].Text = "From a friend"; boxes()[3].Text = clip.Substring(0, clip.Length - 5); }); press("Import Config");
                bool refused = !Configs.List().Any(x => x.Name == "From a friend") && said.Last() == "Couldn't import it: Part of that Config ID is missing" && Ui2(() => boxes()[2].Text) == "From a friend";
                Ui(() => boxes()[3].Text = clip); press("Import Config");
                Check(refused && picked() == "From a friend" && Ui2(() => boxes()[2].Text + boxes()[3].Text) == "" && S.Fps == 60 && Configs.List().First(x => x.Name == "From a friend").Values["Fps"] == "120", "Import Config saves a friend's and picks it; half an ID is turned down and stays there to fix");
                press("Load Config");
                Check(S.Fps == 120 && said.Last() == "Config loaded: From a friend", "and it loads like your own (" + said.Last() + ")");
            }
            finally
            {
                Toast.Instead = null;
                Configs.ToClipboard = toClip;
                foreach (var f in typeof(AppSettings).GetFields(BindingFlags.Public | BindingFlags.Instance)) if (f.FieldType != typeof(Dictionary<string, string>)) f.SetValue(S, f.GetValue(was));
                AppSettings.SaveTo = saveWas;
                Ui(() => { if (w != null) w.Close(); if (made) { core.Overlays = null; core.Crosshair = null; core.Music = null; } core.ApplyAccent(); });
                Configs.Folder = keepFolder;
                try { Directory.Delete(d, true); } catch { }
            }
        }
    }
}
