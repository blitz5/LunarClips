using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Sovereign
{
    // Audio page: apps with a sound track of their own.
    partial class MainWindow
    {
        StackPanel appSoundRows;

        FrameworkElement AppSoundsCard(List<Action> fast)
        {
            appSoundRows = new StackPanel();
            fast.Add(() =>
            {
                if (appSoundRows == null) return;
                int i = 0;
                foreach (FrameworkElement row in appSoundRows.Children) { var m = row.Tag as LevelMeter; if (m != null) m.Push(core.Engine.TakeAppPeak(i++)); }
            });
            FillAppSounds();
            var card = UI.Card(appSoundRows);
            return card;
        }

        void SetAppSounds(List<AppSound> list) { core.S.AppSounds = AppSound.Join(list); Changed(); FillAppSounds(); }

        void FillAppSounds()
        {
            var S = core.S;
            appSoundRows.Children.Clear();
            var list = AppSound.Parse(S.AppSounds);
            foreach (var one in list)
            {
                var a = one;
                var g = new Grid { Margin = new Thickness(0, 0, 0, 12) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var name = new TextBlock { Text = Lang.Own(a.Name), FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = a.Exe + ".exe" };
                g.Children.Add(name);
                var meter = new LevelMeter { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 14, 0) };
                Grid.SetColumn(meter, 1); g.Children.Add(meter); g.Tag = meter;
                var how = UI.Segmented(new[] { new[] { "both", "In the clip too" }, new[] { "own", "Own track only" } }, a.InMix ? "both" : "own", v => { a.InMix = v == "both"; core.S.AppSounds = AppSound.Join(list); Changed(); });
                Grid.SetColumn(how, 2); g.Children.Add(how);
                var x = UI.Btn(null, "GhostBtn", () => { list.Remove(a); SetAppSounds(list); }, "\uE711");
                x.ToolTip = "Remove " + a.Name; x.Margin = new Thickness(8, 0, 0, 0); x.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(x, 3); g.Children.Add(x);
                appSoundRows.Children.Add(g);
            }
            var foot = new DockPanel();
            Button add = null;
            add = UI.Btn("Add an app", "Btn", () => AddAppSound(add, list), "\uE710");
            add.ToolTip = "Music, a browser or any other app on its own track, to turn it down or off after recording";
            add.IsEnabled = AudioRouting.Supported && list.Count < AppSound.Most;
            DockPanel.SetDock(add, Dock.Right);
            foot.Children.Add(add);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            words.Children.Add(UI.T("Apps on their own track", "H2"));
            if (!AudioRouting.Supported) words.Children.Add(UI.T("Needs Windows 10 version 2004 or newer.", "Dim", new Thickness(0, 3, 0, 0)));
            foot.Children.Add(words);
            appSoundRows.Children.Add(foot);
        }

        /// <summary>The apps to choose from: those with sound open now, then the ones you used last.</summary>
        List<AppSound> AppsToAdd(List<AppSound> have)
        {
            var res = new List<AppSound>();
            var tree = ProcTree.Now;
            string own = System.Diagnostics.Process.GetCurrentProcess().ProcessName.ToLowerInvariant();
            foreach (string exe in SoundSessions.Pids().Select(p => tree.Exe(tree.Top(p))).Concat(core.Games.RecentApps()))
            {
                if (string.IsNullOrEmpty(exe) || exe == own || exe == "lunar" || exe == "sovereign" || exe == "svchost" || exe == "explorer" || exe == "audiodg" || have.Any(a => a.Exe == exe) || res.Any(a => a.Exe == exe) || res.Count >= 14) continue;
                string path = null;
                int pid = tree.Find(exe);
                try { if (pid != 0) path = Native.ProcessPath((uint)pid); } catch { }
                res.Add(new AppSound { Exe = exe, Name = core.Games.NameFor(exe, path, "") });
            }
            return res;
        }

        void AddAppSound(FrameworkElement at, List<AppSound> list)
        {
            var items = new List<UI.MenuItem>();
            foreach (var one in AppsToAdd(list)) { var a = one; items.Add(new UI.MenuItem("\uE767", Lang.Own(a.Name), () => { list.Add(a); SetAppSounds(list); })); }
            if (items.Count == 0) { Toast.Show(core, "No app is playing sound", "Start it, then add it here.", null, null, false, "\uE767"); return; }
            UI.Menu(at, false, items);
        }
    }
}
