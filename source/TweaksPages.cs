using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Sovereign
{
    // The second app, Sovereign Tweaks: the same window with four pages of its own. Mouse, keyboard, macros (Macros.cs)
    // and mic sets. It's the same program as Sovereign, so there's one tray icon, one update and one settings file.
    partial class MainWindow
    {
        public const string TweaksApp = "tweaks";      // "open the second app", wherever a page's name goes
        internal static readonly string[][] TweakPages =
        {
            new[] { "mouse", "\uE962", "Mouse" }, new[] { "keys", "\uE765", "Keyboard" }, new[] { "macros", "\uE945", "Macros" }, new[] { "micsets", "\uE720", "Microphone" }
        };
        internal static bool IsTweak(string key) { return key == TweaksApp || TweakPages.Any(p => p[0] == key); }

        readonly bool tweaks;                           // this window is the second app
        public bool Tweaks { get { return tweaks; } }

        // What this page shows can change outside the app too, in Windows' settings or in Equalizer APO. It's compared with how it was when you left, and drawn again if it's different.
        string left;
        string Outside()
        {
            if (Current == "micsets") return MicSets.On(core.S.MicDevice) + "|" + MicSets.Folder;       // the editor looks after its files by itself
            string[] what = Current == "mouse" ? InputTweaks.Mouse : Current == "keys" ? InputTweaks.Keys : null;
            return what == null ? null : string.Join("|", what.Select(InputTweaks.Read));
        }
        internal void BackHere()
        {
            string was = left;
            left = null;
            if (was != null && Outside() != was) Reload();
        }

        // ------------------------------------------------------------ mouse
        FrameworkElement MousePage()
        {
            StackPanel body;
            var page = Page("Mouse", null, out body);
            var speed = new Dial { Title = "Pointer speed", Under = "10 is Windows' normal", Glyph = "\uE962", Unit = "of 20", Min = 1, Max = 20, Step = 1, Now = () => InputTweaks.Number("speed", 10), Show = v => Math.Round(v).ToString(), Set = v => InputTweaks.Set(core.S, "speed", ((int)v).ToString()) };
            var twice = new Dial { Title = "Double-click", Under = "How quick the second click must be", Glyph = "\uE8B0", Unit = "ms", Min = 200, Max = 900, Step = 50, Now = () => InputTweaks.Number("double", 500), Show = v => Math.Round(v).ToString(), Set = v => InputTweaks.Set(core.S, "double", ((int)v).ToString()) };
            var wheel = new Dial { Title = "Scroll speed", Under = "One step of the wheel", Glyph = "\uE74B", Unit = "lines", Min = 1, Max = 20, Step = 1, Now = () => InputTweaks.Number("scroll", 3), Show = v => v < 1 ? "A page" : Math.Round(v).ToString(), Set = v => InputTweaks.Set(core.S, "scroll", ((int)v).ToString()) };
            CheckBox accel = null;
            const string AccelSays = "?Moves further when your hand is faster. Off is better for aiming: the same hand movement always goes the same way.";
            Action openSpeed = () => OpenDial("Mouse", "Many games have a sensitivity of their own and skip this one.", "Move your mouse to measure it", new[] { speed },
                PopupSwitch("Mouse acceleration", "Off is better for aiming", InputTweaks.Accel, v => accel.IsChecked = v));
            Action<string> openTwice = name => { OpenDial(name, "Lower means you have to click faster for it to count as a double-click.", "Click twice to measure yours", new[] { twice }); popupSays.Tag = "clicks"; };
            Action openWheel = () => OpenDial("Scroll wheel", "How many lines one step of the wheel goes.", "Most mice: 3 lines", new[] { wheel });
            var quick = new List<Quicker> { new Quicker { Says = "Mouse acceleration is off", Good = () => !InputTweaks.Accel, Make = () => InputTweaks.Set(core.S, "accel", InputTweaks.AccelOff) } };
            if (InputTweaks.UsbAwake != null) quick.Add(StayAwake());
            if (InputTweaks.Read("windowed") != null) quick.Add(new Quicker { Says = "Less delay in windowed games", Good = () => InputTweaks.Number("windowed", 0) == 1, Make = () => InputTweaks.Set(core.S, "windowed", "1") });
            quick.Add(new Quicker { Says = "Menus open right away", Good = () => InputTweaks.Number("menu", 0) == 0, Make = () => InputTweaks.Set(core.S, "menu", "0") });
            var says = AddBoard(body, true, "Move your mouse to measure it", InputTweaks.Mouse, quick.ToArray(), p => { if (p.Id == "wheel") openWheel(); else if (p.Id == "body") openSpeed(); else openTwice(p.Name); });
            HearMouse(Board, says);
            body.Children.Add(SideBySide(DialCard(speed, openSpeed), DialCard(twice, () => openTwice("Left click"))));
            accel = UI.Toggle(InputTweaks.Accel, v => Tweak("accel", v ? InputTweaks.AccelOn : InputTweaks.AccelOff));
            body.Children.Add(UI.Row("Mouse acceleration", AccelSays, accel));
            AwakeRow(body);
            if (InputTweaks.Read("windowed") != null)
                body.Children.Add(UI.Row("Less delay in windowed games", "?Clicks show up sooner in older games you play in a window or borderless. Restart the game after changing it.",
                    UI.Toggle(InputTweaks.Number("windowed", 0) == 1, v => Tweak("windowed", v ? "1" : "0"))));
            body.Children.Add(UI.Row("Menus open right away", "?Windows waits almost half a second before it opens a menu inside a menu. On: it doesn't wait.",
                UI.Toggle(InputTweaks.Number("menu", 400) == 0, v => Tweak("menu", v ? "0" : "400"))));
            return page;
        }

        Quicker StayAwake() { return new Quicker { Says = "USB stays awake", Good = () => InputTweaks.UsbAwake == true, Make = () => InputTweaks.Set(core.S, "usb", InputTweaks.UsbSet(true)) }; }

        /// <summary>On both pages: it's one setting for everything on USB.</summary>
        void AwakeRow(StackPanel body)
        {
            bool? awake = InputTweaks.UsbAwake;
            if (awake == null) return;
            body.Children.Add(UI.Row("Keep USB awake", "?Windows can put a mouse or keyboard to sleep when you don't touch it, and then the first move or press comes late.",
                UI.Toggle(awake.Value, v => { string to = InputTweaks.UsbSet(v); if (to != null) Tweak("usb", to); })));
        }

        // ------------------------------------------------------------ keyboard
        const int QuickWait = 200, QuickRate = 60;      // any shorter and normal typing starts to double letters
        FrameworkElement KeyboardPage()
        {
            var S = core.S;
            StackPanel body;
            var page = Page("Keyboard", null, out body);
            Func<int[]> now = () => { int w, r; InputTweaks.Repeat(out w, out r); return new[] { w, r }; };
            var wait = new Dial { Title = "Key delay", Under = "Until a held key repeats", Glyph = "\uE916", Unit = "ms", Min = InputTweaks.WaitMin, Max = InputTweaks.WaitMax, Step = 50, Now = () => now()[0], Show = v => Math.Round(v).ToString(), Set = v => InputTweaks.SetRepeat(S, (int)v, now()[1]) };
            var rate = new Dial { Title = "Repeat speed", Under = "How fast it repeats after that", Glyph = "\uE8EE", Unit = "a second", Min = InputTweaks.RateMin, Max = InputTweaks.RateMax, Step = 5, Now = () => now()[1], Show = v => Math.Round(v).ToString(), Set = v => InputTweaks.SetRepeat(S, now()[0], (int)v) };
            CheckBox sticky = null, win = null;
            Action redraw = () => { Board.Off(KeyGuard.Parse(S.KeysOff)); bool off = KeyGuard.Parse(S.KeysOff).Contains(0x5B); if (win.IsChecked != off) win.IsChecked = off; };
            Action<int, bool> turnOff = (vk, off) =>
            {
                string to = KeyGuard.With(S.KeysOff, vk, off);
                if (to == S.KeysOff) return;
                S.KeysOff = to;
                Changed(); core.KeysOffTick(); redraw();
            };
            Action<string, int> open = (name, vk) =>
            {
                var more = new List<FrameworkElement>();
                if (vk != 0) more.Add(PopupSwitch("Off in games", UsedFor(vk) ? "Sovereign uses this key, so its hotkeys with it stop in games too" : "It does nothing while a game is in front", KeyGuard.Parse(S.KeysOff).Contains(vk), v => turnOff(vk, v)));
                if (vk == 0xA0 || vk == 0xA1) more.Add(PopupSwitch("Sticky Keys pop-up", "The one that comes up when you press Shift five times", InputTweaks.Popups, v => sticky.IsChecked = v));
                OpenDial(name, "Windows has one delay and one speed for all keys, so this sets your whole keyboard.", "Hold any key to measure it", new[] { wait, rate }, more.ToArray());
            };
            var quick = new List<Quicker>
            {
                new Quicker { Says = "Held keys repeat after " + QuickWait + " ms, " + QuickRate + " times a second", Good = () => now()[0] <= QuickWait && now()[1] >= QuickRate, Make = () => InputTweaks.SetRepeat(S, QuickWait, QuickRate) },
                new Quicker { Says = "Sticky Keys pop-up stays away", Good = () => !InputTweaks.Popups, Make = () => { string to = InputTweaks.PopupsSet(false); if (to != null) InputTweaks.Set(S, "popups", to); } }
            };
            if (InputTweaks.UsbAwake != null) quick.Add(StayAwake());
            var says = AddBoard(body, false, "Hold any key to measure it", InputTweaks.Keys, quick.ToArray(), p => open(char.ToUpperInvariant(p.Name[0]) + p.Name.Substring(1) + (p.Name.EndsWith("arrow") ? "" : " key"), p.Vk));
            HearKeys(Board, says);
            body.Children.Add(SideBySide(DialCard(wait, () => open("All keys", 0)), DialCard(rate, () => open("All keys", 0))));
            sticky = UI.Toggle(InputTweaks.Popups, v => { string to = InputTweaks.PopupsSet(v); if (to != null) Tweak("popups", to); });
            win = UI.Toggle(KeyGuard.Parse(S.KeysOff).Contains(0x5B), v => turnOff(0x5B, v));
            body.Children.Add(UI.Row("Turn off the Windows key in games", "?For another key: click it on the keyboard.", win));
            body.Children.Add(UI.Row("Sticky Keys pop-up", "?The one that comes up when you press Shift five times.", sticky));
            AwakeRow(body);
            redraw();
            return page;
        }

        /// <summary>Whether one of Sovereign's own hotkeys goes with this key.</summary>
        bool UsedFor(int vk)
        {
            foreach (var f in typeof(AppSettings).GetFields().Where(f => f.Name.StartsWith("Hotkey") && f.FieldType == typeof(string)))
            {
                uint mods; System.Windows.Forms.Keys key;
                if (!Hotkey.TryParse((string)f.GetValue(core.S), out mods, out key)) continue;
                if ((int)key == vk) return true;
                if ((vk == 0xA0 || vk == 0xA1) && (mods & Hotkey.MOD_SHIFT) != 0 || (vk == 0xA2 || vk == 0xA3) && (mods & Hotkey.MOD_CONTROL) != 0 || (vk == 0xA4 || vk == 0xA5) && (mods & Hotkey.MOD_ALT) != 0) return true;
            }
            return false;
        }

        // ------------------------------------------------------------ what both use
        Action putBackShown;

        void Tweak(string what, string value)
        {
            if (!InputTweaks.Set(core.S, what, value)) Toast.Show(core, "Windows didn't change it", "Try again, or change it in Windows' own Settings.", null, null, true);
            Changed();
            if (putBackShown != null) putBackShown();
        }

    }
}
