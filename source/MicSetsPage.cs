using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Sovereign
{
    // The Mic sets page in Sovereign Tweaks: the editor, a menu that switches between sets, and what turns the engine on and off.
    partial class MainWindow
    {
        internal ApoEditor Sets;                         // the editor while its page is open

        FrameworkElement MicSetsPage()
        {
            Sets = null;
            var state = MicSets.On(core.S.MicDevice);
            var has = MicEngine.Now;
            string folder = MicSets.Folder;
            if (state == MicSets.State.NotInstalled || folder == null)
            {
                StackPanel body;
                var page = Page("Microphone", null, out body);
                body.Children.Add(UI.Row("Microphone effects", "Your sound stops for a few seconds.", UI.Btn("Turn on", "PrimaryBtn", MicEngineOn)));
                return page;
            }

            var was = core.MicSession;
            if (was == null || was.Folder != folder)
            {
                string kept = was != null ? was.ToString(true) : core.S.MicEditor;
                if (kept == "")      // the first time: config.txt and the set that's on
                {
                    string on = MicSets.Current();
                    kept = "open=" + Path.Combine(folder, "config.txt") + (string.IsNullOrEmpty(on) ? "" : "|open=" + Path.Combine(folder, on) + "|now=" + Path.Combine(folder, on));
                }
                if (was == null && core.S.MicEditor == "" && AppSettings.SaveTo == null) kept += ApoSession.TheirZoom(Microsoft.Win32.Registry.CurrentUser);
                core.MicSession = new ApoSession(folder, Path.Combine(Path.GetDirectoryName(folder.TrimEnd('\\')), "VSTPlugins"), kept);
            }
            var ed = new ApoEditor(core.MicSession, ApoDevice.Made != null ? core.S.MicDevice : AudioDevices.Using(true, core.S.MicDevice));
            ed.Ask = (title, text, yes, danger, act) => Confirm(title, text, yes, danger, act);
            ed.Wrong = (title, text) => Toast.Show(core, title, text, null, null, true);
            ed.Keep = () => { string s = core.MicSession.ToString(); if (s != core.S.MicEditor) { core.S.MicEditor = s; Changed(); } };
            ed.Leave = Close;
            ed.SetsMenu = m => SetsItems(ed, m);
            ed.MoreSettings = m => EngineItems(m, has);
            if (has == MicEngine.Has.EqualizerApo && MicEngine.Inside) ed.Corner("Build it into Sovereign", "So you can remove the separate Equalizer APO", BuildItIn);
            Sets = ed;

            var all = new DockPanel();
            if (state == MicSets.State.NotOnThisMic)
            {
                // the sets can be changed, but nobody hears them yet
                string exe = MicSets.Selector;
                bool theirs = has == MicEngine.Has.EqualizerApo;
                var turn = UI.Btn("Turn it on", "PrimaryBtn", () => { if (theirs) Core.Open(exe); else MicEngineOn(); });
                turn.IsEnabled = !theirs || exe != null;
                DockPanel.SetDock(turn, Dock.Right);
                var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                words.Children.Add(new TextBlock { Text = theirs ? "Equalizer APO isn't on for this mic" : "Not on for this mic", FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = UI.B("TextBrush") });
                words.Children.Add(new TextBlock { Text = theirs ? "Tick your mic under Capture devices, then restart your PC." : "Your sound stops for a few seconds.", FontSize = 12, Foreground = UI.B("DimBrush"), Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap });
                var line = new DockPanel();
                line.Children.Add(turn);
                line.Children.Add(words);
                var strip = new Border { Style = UI.S("Card"), Padding = new Thickness(14, 10, 12, 10), Margin = new Thickness(ApoEditor.Side, 12, ApoEditor.Side, 0), Child = line };
                DockPanel.SetDock(strip, Dock.Top);
                all.Children.Add(strip);
            }
            all.Children.Add(ed);
            return all;
        }

        // ------------------------------------------------------------ the Sets menu
        /// <summary>Every set, with a tick on the one that's on. Picking one switches to it and shows it.</summary>
        void SetsItems(ApoEditor ed, ItemsControl m)
        {
            string on = MicSets.Current();
            var sets = MicSets.List();
            Action<string, string, string> add = (file, name, says) =>
            {
                var i = ApoEditor.Item(name.Replace("_", "__"), null, says, () => UseSet(ed, file));
                i.IsCheckable = true;
                i.IsChecked = on != null && string.Equals(on, file, StringComparison.OrdinalIgnoreCase);
                i.Tag = file;
                m.Items.Add(i);
            };
            add("", "Off", "Your mic as it is");
            m.Items.Add(ApoEditor.MenuLine());
            foreach (var s in sets.Where(x => x.Ours)) add(s.File, s.Name, MicSets.About(s.Name));
            m.Items.Add(ApoEditor.MenuLine());
            foreach (var s in sets.Where(x => !x.Ours))
            {
                int gone = MicSets.Missing(s.File).Count;
                add(s.File, s.Name, gone == 0 ? "" : gone == 1 ? "1 plugin missing" : gone + " plugins missing");
            }
            m.Items.Add(ApoEditor.MenuLine());
            m.Items.Add(ApoEditor.Item("Open the sets folder", "open", null, () => Core.Open(MicSets.Folder)));
            if (MicSets.OursChanged) m.Items.Add(ApoEditor.Item("Put Sovereign's own sets back to how they came", null, null, () => Confirm("Put Sovereign's own sets back?", "What you changed in Clear, Deep, Bass, Soft, Radio and Loud is lost. Your own sets stay as they are.", "Put back", true, () =>
            {
                string wrong = MicSets.PutOursBack();
                if (wrong != null) ed.Wrong("That didn't work", wrong);
                ed.LookOutside();
            })));
        }

        void UseSet(ApoEditor ed, string file)
        {
            ed.SaveNow();
            string wrong = MicSets.Use(file);
            if (wrong != null) { Toast.Show(core, "The mic set didn't change", wrong, null, null, true); return; }
            ed.LookOutside();
            ed.Open(Path.Combine(MicSets.Folder, file == "" ? "config.txt" : file));
        }

        // ------------------------------------------------------------ the engine, in the Settings menu
        void EngineItems(ItemsControl m, MicEngine.Has has)
        {
            m.Items.Add(ApoEditor.MenuLine());
            m.Items.Add(ApoEditor.Item("Open the plugins folder", "open", null, () => Core.Open(core.MicSession.Plugins), Directory.Exists(core.MicSession.Plugins)));
            if (has == MicEngine.Has.EqualizerApo)
            {
                string exe = MicSets.Selector;
                m.Items.Add(ApoEditor.Item("Pick which mics it's on for...", null, null, () => Core.Open(exe), exe != null));
                if (MicEngine.Inside)
                {
                    m.Items.Add(ApoEditor.MenuLine());
                    m.Items.Add(ApoEditor.Item("Build Equalizer APO into Sovereign...", null, null, BuildItIn));
                }
            }
            if (has != MicEngine.Has.Ours) return;
            m.Items.Add(ApoEditor.MenuLine());
            string old = MicEngine.Old;
            if (old != null)
            {
                m.Items.Add(ApoEditor.Item("Go back to the old Equalizer APO...", null, null, () => MicEngineJob("off", "Go back to the separate Equalizer APO?", "It's used again with the sets it had. Sets you changed since stay in Sovereign's folder. Your sound stops for a few seconds.", "Go back")));
                m.Items.Add(ApoEditor.Item("Remove the old Equalizer APO...", null, null, () => MicEngineJob("remove-old", "Remove the old Equalizer APO?", "Its program folder is deleted for good: " + old + "\n\nYour sets and plugins are in Sovereign's folder and stay. Try your mic first.", "Remove", true)));
            }
            else m.Items.Add(ApoEditor.Item("Take it out of Windows...", null, null, () =>
                MicEngineJob("off", "Take the mic engine out?", "Your sets stop working until you turn it on again. Your sound stops for a few seconds.", "Take it out", true)));
        }

        void BuildItIn()
        {
            MicEngineJob("on", "Build Equalizer APO into Sovereign?", "Your sets and plugins are copied into Sovereign's folder and Windows uses that copy from then on. Your mics stay set up the way they are, and your sound stops for a few seconds.\n\nThe old one isn't deleted, so you can go back.", "Build it in");
        }

        void MicEngineOn()
        {
            MicEngineJob("on", "Turn on microphone effects?", "To change your mic for every app, Sovereign adds Equalizer APO's engine to Windows' sound. Windows asks if that's OK.\n\nThis also lets Windows load sound add-ons Microsoft hasn't signed. You can take it all out again in the Settings menu on this page.", "Turn on");
        }

        bool micEngineBusy;
        void MicEngineJob(string job, string title, string text, string yes, bool danger = false)
        {
            if (micEngineBusy) return;
            if (core.Engine != null && core.Engine.Recording) { Toast.Show(core, "Stop your recording first", "Your sound stops for a moment, and it would be missing in it.", null, null, true); return; }
            Confirm(title, text, yes, danger, () =>
            {
                string mic = AudioDevices.Using(true, core.S.MicDevice);
                if (Sets != null) Sets.SaveNow();
                micEngineBusy = true;
                MicEngine.Ask(job, mic, says => Dispatcher.BeginInvoke(new Action(() =>
                {
                    micEngineBusy = false;
                    if (says == "") Toast.Show(core, job == "remove-old" ? "The old Equalizer APO is gone" : job == "off" ? "Done" : "Microphone effects are on", job == "remove-old" ? "Your sets and plugins are still here." : "If an app doesn't hear you, restart it.", null, null, false);
                    else if (says != null) Toast.Show(core, "That didn't work", says, null, null, true);
                    Reload();
                })));
            });
        }
    }
}
