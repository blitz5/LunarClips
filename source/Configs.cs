using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Sovereign
{
    /// <summary>A saved setup: settings by name, as text.</summary>
    public class Config
    {
        public string Name = "", Path = "";
        public DateTime Made;
        public Dictionary<string, string> Values = new Dictionary<string, string>();
    }

    /// <summary>Configs: how Sovereign is set up, saved under a name, loaded again, and given to a friend as a Config ID.
    /// A config never holds where things are on this PC, who you are, where updates come from, or the switches that
    /// press keys (Macros) or send things out (Find lyrics); one from someone else also can't bring macros, point at
    /// files on their PC or set a host for Sovereign to ping.</summary>
    static class Configs
    {
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;
        static string folder;
        public static string Folder { get { return folder ?? System.IO.Path.Combine(Paths.Roaming, "configs"); } set { folder = value; } }
        public const string Ext = ".sovereignconfig", OldExt = ".lunarconfig", BackupName = "Before switching";
        public const int MaxBytes = 256 * 1024;

        public static readonly HashSet<string> Never = new HashSet<string>(StringComparer.Ordinal)
        {
            "ClipsFolder", "BufferFolder", "DesktopFolderName", "MaxStorageGB", "PreviewSplit", "StartWithWindows", "StartMinimized",
            "AutoUpdate", "UpdateSource", "ProfileName", "ProfileAvatar", "ProfileBanner", "ProfileColor", "ColorsMerged", "RememberMe", "SignedIn",
            "Display", "CamDevice", "DesktopDevice", "MicDevice", "MicEditor", "PipelineCache", "NotGames", "AlsoGames", "ReplayEnabled",
            "MacrosOn", "KeysOff", "TweaksBefore", "OneOfEach", "LyricsOn", "ClipsGroup", "GameMarks", "GameToken", "VoiceSave",
            "AutoConfig", "Language", "MenuScale", "WindowScale", "OpenFirst"
        };

        /// <summary>Left out of a Config ID, both ways: they name files on one PC, what's in it, or a host to ping, and macros press keys and can hold words you type.</summary>
        public static readonly HashSet<string> NotShared = new HashSet<string>(StringComparer.Ordinal) { "Covers", "MousePicture", "LookSet", "LookOn", "StatsPingHost", "Macros", "Encoder" };

        static IEnumerable<FieldInfo> Fields()
        {
            return typeof(AppSettings).GetFields(BindingFlags.Public | BindingFlags.Instance)
                .Where(f => f.FieldType != typeof(Dictionary<string, string>) && !Never.Contains(f.Name));
        }

        /// <summary>The settings a config holds, from these settings.</summary>
        public static Dictionary<string, string> Capture(AppSettings s)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var f in Fields()) d[f.Name] = Convert.ToString(f.GetValue(s), CI) ?? "";
            return d;
        }

        public static string Format(string name, Dictionary<string, string> values)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Sovereign config");
            sb.AppendLine("# Name: " + CleanName(name));
            sb.AppendLine("# Made: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CI));
            foreach (var kv in values.OrderBy(k => k.Key, StringComparer.Ordinal)) sb.AppendLine(kv.Key + "=" + (kv.Value ?? "").Replace("\r", "").Replace("\n", ""));
            return sb.ToString();
        }

        /// <summary>A config from text: only settings Sovereign knows, that a config may hold, with values of the right kind.</summary>
        public static Config Parse(string text, bool shared, out string error)
        {
            error = null;
            if (text == null || text.Length > MaxBytes) { error = "That file is too big to be a Sovereign config"; return null; }
            var c = new Config();
            var probe = new AppSettings();
            var byName = Fields().ToDictionary(f => f.Name, StringComparer.Ordinal);
            bool header = false;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (line[0] == '#')
                {
                    if (line.StartsWith("# Sovereign config") || line.StartsWith("# Lunar config")) header = true;
                    else if (line.StartsWith("# Name:")) c.Name = CleanName(line.Substring(7));
                    else if (line.StartsWith("# Made:")) DateTime.TryParseExact(line.Substring(7).Trim(), "yyyy-MM-dd HH:mm", CI, DateTimeStyles.None, out c.Made);
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim(), val = line.Substring(eq + 1).Trim();
                FieldInfo f;
                if (!byName.TryGetValue(key, out f) || (shared && NotShared.Contains(key))) continue;
                try { f.SetValue(probe, Convert.ChangeType(val, f.FieldType, CI)); c.Values[key] = val; }
                catch { }
            }
            if (!header && c.Values.Count == 0) { error = "That isn't a Sovereign config"; return null; }
            if (c.Values.Count == 0) { error = "There are no settings in it"; return null; }
            return c;
        }

        public static string CleanName(string name)
        {
            var s = new string((name ?? "").Where(ch => !char.IsControl(ch) && System.IO.Path.GetInvalidFileNameChars().All(x => x != ch)).ToArray()).Trim().TrimEnd('.');
            return s.Length == 0 ? "Config" : s.Length > 40 ? s.Substring(0, 40).Trim() : s;
        }

        public static List<Config> List()
        {
            var list = new List<Config>();
            try
            {
                if (!Directory.Exists(Folder)) return list;
                foreach (string f in Directory.GetFiles(Folder, "*" + Ext).Concat(Directory.GetFiles(Folder, "*" + OldExt)))
                {
                    try
                    {
                        string err;
                        var c = Parse(File.ReadAllText(f, Encoding.UTF8), false, out err);
                        if (c == null) continue;
                        c.Path = f;
                        if (c.Name.Length == 0 || c.Name == "Config") c.Name = System.IO.Path.GetFileNameWithoutExtension(f);
                        if (c.Made == DateTime.MinValue) c.Made = File.GetLastWriteTime(f);
                        list.Add(c);
                    }
                    catch { }
                }
            }
            catch (Exception ex) { Log.Write("Configs: " + ex.Message); }
            return list.OrderBy(c => c.Name == BackupName ? 1 : 0).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>Saves a config under its name (a config of that name is replaced).</summary>
        public static Config Save(string name, Dictionary<string, string> values)
        {
            name = CleanName(name);
            Directory.CreateDirectory(Folder);
            string path = System.IO.Path.Combine(Folder, name + Ext);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, Format(name, values), new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
            string old = System.IO.Path.Combine(Folder, name + OldExt);   // the same one, from before the new name
            if (File.Exists(old)) File.Delete(old);
            return new Config { Name = name, Path = path, Made = DateTime.Now, Values = new Dictionary<string, string>(values) };
        }

        public static void Delete(Config c) { try { File.Delete(c.Path); } catch (Exception ex) { Log.Write("Config delete: " + ex.Message); } }

        // ------------------------------------------------------------ the Config ID
        const string IdStart = "SOV1-";
        /// <summary>What Copy ID does with it. (The self-test looks here instead of in your clipboard.)</summary>
        internal static Action<string> ToClipboard = id => System.Windows.Forms.Clipboard.SetDataObject(id, true, 5, 60);

        /// <summary>A config as a line of text to send to a friend. It isn't kept on a server: the settings are in the ID itself, only
        /// the ones that differ from how Sovereign comes, squeezed together, with a checksum in front so a cut-off one is noticed.</summary>
        public static string ToId(Config c)
        {
            var usual = Capture(new AppSettings());
            var sb = new StringBuilder("# Sovereign config\n# Name: " + CleanName(c.Name) + "\n");
            var without = usual.Keys.Where(k => !c.Values.ContainsKey(k) && !NotShared.Contains(k)).ToList();   // saved before Sovereign had them: nothing is said about them
            if (without.Count > 0) sb.Append("# Without: " + string.Join(",", without) + "\n");
            foreach (var kv in c.Values.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                string u;
                if (!NotShared.Contains(kv.Key) && usual.TryGetValue(kv.Key, out u) && u != kv.Value) sb.Append(kv.Key + "=" + kv.Value + "\n");
            }
            return IdOf(sb.ToString());
        }

        static string IdOf(string text)
        {
            byte[] raw = Encoding.UTF8.GetBytes(text);
            using (var ms = new MemoryStream())
            {
                ms.Write(Sum(raw), 0, 4);
                using (var d = new DeflateStream(ms, CompressionLevel.Optimal, true)) d.Write(raw, 0, raw.Length);
                return IdStart + Convert.ToBase64String(ms.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '.');   // no _ or *: chats turn those into slanted words
            }
        }

        static byte[] Sum(byte[] raw) { using (var h = SHA256.Create()) return h.ComputeHash(raw).Take(4).ToArray(); }

        /// <summary>The config in an ID: only settings Sovereign knows, that one from somebody else may hold, with values of the right kind.</summary>
        public static Config FromId(string id, out string error)
        {
            error = "That isn't a Config ID";
            id = new string((id ?? "").Where(ch => !char.IsWhiteSpace(ch) && ch != '`' && ch != '"').ToArray());
            if (!id.StartsWith(IdStart, StringComparison.OrdinalIgnoreCase) || id.Length > MaxBytes) return null;
            error = "Part of that Config ID is missing";
            string text;
            try
            {
                string b = id.Substring(IdStart.Length).Replace('-', '+').Replace('.', '/');
                byte[] all = Convert.FromBase64String(b.PadRight((b.Length + 3) / 4 * 4, '='));
                if (all.Length < 5) return null;
                using (var d = new DeflateStream(new MemoryStream(all, 4, all.Length - 4), CompressionMode.Decompress))
                using (var ms = new MemoryStream())
                {
                    var buf = new byte[4096];
                    for (int n; (n = d.Read(buf, 0, buf.Length)) > 0; )
                    {
                        ms.Write(buf, 0, n);
                        if (ms.Length > MaxBytes) return null;
                    }
                    byte[] raw = ms.ToArray();
                    if (!Sum(raw).SequenceEqual(all.Take(4))) return null;
                    text = Encoding.UTF8.GetString(raw);
                }
            }
            catch { return null; }
            // what it doesn't name is as Sovereign comes
            const string w = "# Without: ";
            string line = text.Split('\n').FirstOrDefault(l => l.StartsWith(w));
            var without = new HashSet<string>(line == null ? new string[0] : line.Substring(w.Length).Trim().Split(','));
            var rest = Capture(new AppSettings()).Where(kv => !without.Contains(kv.Key)).Select(kv => kv.Key + "=" + kv.Value);
            return Parse(string.Join("\n", rest) + "\n" + text, true, out error);
        }

        /// <summary>A friend's Config ID, kept as one of your configs (nothing changes until you load it). Without a name it gets its own.</summary>
        public static Config Import(string name, string id, out string error)
        {
            var c = FromId(id, out error);
            if (c == null) return null;
            try
            {
                name = CleanName(string.IsNullOrWhiteSpace(name) ? c.Name : name);
                var mine = List().Select(x => x.Name).ToList();
                string free = name, start = name.Length > 36 ? name.Substring(0, 36).Trim() : name;
                for (int i = 2; mine.Contains(free, StringComparer.OrdinalIgnoreCase) || Same(free, BackupName); i++) free = start + " " + i;
                return Save(free, c.Values);
            }
            catch (Exception ex) { error = ex.Message; return null; }
        }

        public static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        /// <summary>Loads the config set as Auto Load, as Sovereign starts. True when that changed something.</summary>
        public static bool AutoLoad(AppSettings s)
        {
            if (string.IsNullOrEmpty(s.AutoConfig) || Same(s.AutoConfig, BackupName)) return false;
            try
            {
                var c = List().FirstOrDefault(x => Same(x.Name, s.AutoConfig));
                if (c == null) { Log.Write("Auto Load: there's no config called that any more"); return false; }
                int n = Changes(s, c).Count;
                if (n == 0) return false;
                Save(BackupName, Capture(s));
                Apply(s, c.Values);
                Log.Write("Auto Load: " + n + " settings changed");
                return true;
            }
            catch (Exception ex) { Log.Write("Auto Load: " + ex.Message); return false; }
        }

        /// <summary>The settings a config would change (by name), compared with these.</summary>
        public static List<string> Changes(AppSettings s, Config c)
        {
            var now = Capture(s);
            var after = new AppSettings();
            Copy(s, after);
            Apply(after, c.Values);
            var then = Capture(after);
            return then.Where(kv => { string v; return !now.TryGetValue(kv.Key, out v) || v != kv.Value; }).Select(kv => kv.Key).ToList();
        }

        static void Copy(AppSettings from, AppSettings to)
        {
            foreach (var f in typeof(AppSettings).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (f.FieldType == typeof(Dictionary<string, string>)) continue;
                f.SetValue(to, f.GetValue(from));
            }
        }

        /// <summary>Puts a config's settings into these (only the ones a config may hold), then tidies them.</summary>
        public static void Apply(AppSettings s, Dictionary<string, string> values)
        {
            var byName = Fields().ToDictionary(f => f.Name, StringComparer.Ordinal);
            if (values.ContainsKey("StatsLayout") && !values.ContainsKey("StatsLook")) s.StatsLook = "";     // from before there were two looks: Normalize picks
            foreach (var kv in values)
            {
                FieldInfo f;
                if (!byName.TryGetValue(kv.Key, out f)) continue;
                try { f.SetValue(s, Convert.ChangeType(kv.Value, f.FieldType, CI)); } catch { }
            }
            s.Normalize();
            s.ProfileColor = s.Accent;
        }
    }

    partial class MainWindow
    {
        static string configPicked;     // the one shown under Load

        static StackPanel Field(string label, FrameworkElement box)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            var words = UI.T(label, "Dim", new Thickness(1, 0, 0, 6));
            words.FontSize = 12;
            sp.Children.Add(words);
            sp.Children.Add(box);
            return sp;
        }

        /// <summary>Configs, in three cards: save how Sovereign is set up, load it again, and bring in a friend's.</summary>
        FrameworkElement ConfigsPage()
        {
            var S = core.S;
            StackPanel body;
            var page = Page("Configs", "Save how Sovereign is set up, load it again, or bring in a friend's.", out body);
            var cols = new ColumnsPanel { MinColumn = 264, Gap = 16 };
            body.Children.Add(cols);
            Action fill = null, show = null;

            // ---- Save
            var name = UI.Input("", v => { }, double.NaN);
            Action save = () =>
            {
                if (name.Text.Trim().Length == 0) { name.Focus(); return; }
                string n = Configs.CleanName(name.Text);
                Action go = () =>
                {
                    try { Configs.Save(n, Configs.Capture(S)); configPicked = n; Toast.Show(core, "Config saved", Lang.Own(n), null, null, false, "\uE74E"); }
                    catch (Exception ex) { Toast.Show(core, "Couldn't save it", ex.Message, null, null, true); }
                    fill();
                };
                if (Configs.List().Any(c => Configs.Same(c.Name, n))) Confirm("Replace this config?", Lang.Own(n), "Replace", false, go);
                else go();
            };
            name.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) save(); };
            Button again = null;
            var back = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
            back.Tick += (s, e) => { back.Stop(); ((TextBlock)again.Content).Text = "Refresh"; };
            again = WideBtn("Refresh", null, () => { fill(); ((TextBlock)again.Content).Text = "Refreshed"; back.Stop(); back.Start(); });
            cols.Children.Add(SetCard(CardHead("\uE74E", "Save"), Field("Config name", name), WideBtn("Save Config", null, save), again));

            // ---- Load
            var pick = new ComboBox { Style = UI.S("Combo"), Width = double.NaN, HorizontalAlignment = HorizontalAlignment.Stretch };
            var id = UI.Input("", v => { }, double.NaN);
            id.IsReadOnly = true;
            id.GotKeyboardFocus += (s, e) => id.SelectAll();
            Func<Config> chosen = () => { var it = pick.SelectedItem as ComboBoxItem; return it == null ? null : it.Tag as Config; };
            var copy = WideBtn("Copy ID", "A friend pastes it under Imports. Your macros, your own pictures and your encoder stay out of it", () =>
            {
                try { Configs.ToClipboard(id.Text); Toast.Show(core, "Copied", Lang.Own(chosen().Name), null, null, false, "\uE8C8"); }
                catch (Exception ex) { Log.Write("Copy ID: " + ex.Message); Toast.Show(core, "Couldn't copy it", "Another app is using the clipboard. Try again", null, null, true); }
            });
            var load = WideBtn("Load Config", null, () => LoadConfig(chosen()));
            var delete = WideBtn("Delete Config", null, () =>
            {
                var c = chosen();
                Confirm("Delete this config?", Lang.Own(c.Name), "Delete", true, () =>
                {
                    Configs.Delete(c);
                    if (Configs.Same(S.AutoConfig, c.Name)) { S.AutoConfig = ""; Changed(); }
                    configPicked = null;
                    fill();
                });
            });
            var auto = WideBtn("Set as Auto Load", "It's loaded every time Sovereign starts", () =>
            {
                string n = chosen().Name;
                S.AutoConfig = Configs.Same(S.AutoConfig, n) ? "" : n;
                Changed();
                show();
            });
            show = () =>
            {
                var c = chosen();
                id.Text = c == null ? "" : Configs.ToId(c);
                copy.IsEnabled = load.IsEnabled = delete.IsEnabled = c != null;
                auto.IsEnabled = c != null && !Configs.Same(c.Name, Configs.BackupName);
                ((TextBlock)auto.Content).Text = c != null && Configs.Same(c.Name, S.AutoConfig) ? "Stop Auto Load" : "Set as Auto Load";
            };
            bool filling = false;
            fill = () =>
            {
                filling = true;
                pick.Items.Clear();
                var list = Configs.List();
                foreach (var c in list) pick.Items.Add(new ComboBoxItem { Content = c.Name == Configs.BackupName ? c.Name : Lang.Own(c.Name), Tag = c });
                if (list.Count == 0) pick.Items.Add(new ComboBoxItem { Content = "Save a config to load a config" });
                int at = list.FindIndex(c => Configs.Same(c.Name, configPicked));
                if (at < 0) at = list.FindIndex(c => Configs.Same(c.Name, S.AutoConfig));
                pick.SelectedIndex = Math.Max(0, at);
                filling = false;
                show();
            };
            pick.SelectionChanged += (s, e) => { if (filling || chosen() == null) return; configPicked = chosen().Name; show(); };
            cols.Children.Add(SetCard(CardHead("\uE8E5", "Load"), Field("Selected configuration", pick), Field("Config ID", id), copy, load, delete, auto));

            // ---- Imports
            var newName = UI.Input("", v => { }, double.NaN);
            var newId = UI.Input("", v => { }, double.NaN);
            Action import = () =>
            {
                if (newId.Text.Trim().Length == 0) { newId.Focus(); return; }
                string err;
                var c = Configs.Import(newName.Text, newId.Text, out err);
                if (c == null) { Toast.Show(core, "Couldn't import it", err ?? "", null, null, true); return; }
                configPicked = c.Name;
                newName.Text = newId.Text = "";
                Toast.Show(core, "Config imported", Lang.Own(c.Name), null, null, false, "\uE8B5");
                fill();
            };
            newId.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) import(); };
            cols.Children.Add(SetCard(CardHead("\uE8B5", "Imports"), Field("Import name", newName), Field("Config ID", newId), WideBtn("Import Config", null, import)));
            fill();
            return page;
        }

        /// <summary>Loads a config. What you had is kept as "Before switching".</summary>
        void LoadConfig(Config c)
        {
            var S = core.S;
            if (Configs.Changes(S, c).Count > 0)
            {
                try { if (c.Name != Configs.BackupName) Configs.Save(Configs.BackupName, Configs.Capture(S)); }
                catch (Exception ex) { Toast.Show(core, "Couldn't keep what you had", ex.Message, null, null, true); return; }
                Configs.Apply(S, c.Values);
                configPicked = c.Name;
                core.ApplyAccent();
                Changed();
                core.ApplyHotkeysNow();
                core.Overlays.Apply();
                if (core.Crosshair != null) core.Crosshair.Apply();
                RebuildShell();
                core.RedrawOther(this);
            }
            Toast.Show(core, "Config loaded", Lang.Own(c.Name), null, null, false, "\uE73E");
        }
    }
}
