using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Sovereign
{
    static class Paths
    {
        public static readonly string AppDir = Path.GetDirectoryName(Application.ExecutablePath);
        // the app was called Lunar for a while: until Migrate() has moved them, the old folders are used as they are
        static string roaming = Rename.Pick(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)), local = Rename.Pick(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        public static string Roaming { get { return roaming; } }
        public static string Local { get { return local; } }

        /// <summary>The self-test's own folders, in place of yours.</summary>
        public static void Use(string folder) { tools = local; roaming = Path.Combine(folder, "roaming"); local = Path.Combine(folder, "local"); Directory.CreateDirectory(roaming); Directory.CreateDirectory(local); }
        static string tools;
        public static string Tools { get { return tools ?? local; } }

        /// <summary>Moves %APPDATA%\Lunar and %LOCALAPPDATA%\Lunar to ...\Sovereign (settings, profile, buffer, the
        /// built-in ffmpeg, the log). Called once the single-instance lock is held, before anything opens those files.</summary>
        public static void Migrate()
        {
            string a, b;
            roaming = Rename.MoveData(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), out a);
            local = Rename.MoveData(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), out b);
            try { string old = Path.Combine(local, Rename.Was + ".log"); if (File.Exists(old) && !File.Exists(LogFile)) File.Move(old, LogFile); } catch { }
            foreach (string aside in new[] { a, b }) if (aside != null) Log.Write("An older folder was in the way of the new name: it's now " + aside);
        }
        public static string SettingsFile { get { return Path.Combine(Roaming, "settings.ini"); } }
        public static string LogFile { get { return Path.Combine(Local, "Sovereign.log"); } }
        public static string DefaultBuffer { get { return Path.Combine(Local, "buffer"); } }
        public static string Thumbs { get { return Path.Combine(Local, "thumbs"); } }
        public static string DefaultClips { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Sovereign"); } }

        public static string Tool(string name)
        {
            string b = Bundle.Dir;   // the copy built into Sovereign.exe comes first
            if (b != null) { string bp = Path.Combine(b, name); if (File.Exists(bp)) return bp; }
            string p = Path.Combine(AppDir, name);
            if (File.Exists(p)) return p;
            p = Path.Combine(Path.Combine(AppDir, "bin"), name);
            if (File.Exists(p)) return p;
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in path.Split(';'))
            {
                try
                {
                    if (dir.Trim().Length == 0) continue;
                    string c = Path.Combine(dir.Trim(), name);
                    if (File.Exists(c)) return c;
                }
                catch { }
            }
            return null;
        }
        public static string FFmpeg { get { return Tool("ffmpeg.exe"); } }
        public static string FFprobe { get { return Tool("ffprobe.exe"); } }
    }

    static class Log
    {
        static readonly object gate = new object();
        public static void Write(string msg)
        {
            try
            {
                lock (gate)
                {
                    Directory.CreateDirectory(Paths.Local);
                    var fi = new FileInfo(Paths.LogFile);
                    if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                    {
                        File.Copy(Paths.LogFile, Paths.LogFile + ".old", true);
                        File.Delete(Paths.LogFile);
                    }
                    File.AppendAllText(Paths.LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ") + msg + Environment.NewLine);
                }
            }
            catch { }
        }
    }

    public class AppSettings
    {
        // ---- General
        public string ClipsFolder = Paths.DefaultClips;
        public bool OrganizeByGame = true;
        public string DesktopFolderName = "Desktop";
        public string NameTemplate = "{game} {date} {time}";
        public double MaxStorageGB = 0;
        public double PreviewSplit = DefaultPreviewSplit;   // share of the Overlays page the live preview gets (the rest is settings)
        public string Container = "mp4";
        public bool NoSpaces = false;
        public int SplitMinutes = 0;
        public bool StartWithWindows = false;
        public bool StartMinimized = true;
        public bool Toasts = true;
        public string ToastPosition = "BottomRight";
        public bool Sounds = true;
        public int SoundVolume = 60;
        public bool WelcomeVoice = true;
        public bool CopyToClipboard = false;
        public int ShareLimitMB = 10;      // Discord's upload limit: 10 MB free, 50 MB Nitro Basic, 500 MB Nitro
        public bool OpenFolderAfterSave = false;
        public bool RecordingOverlay = true;
        public bool HideFromCapture = true;
        public string Accent = "#5AB4FF";
        public string Theme = "dark";              // dark, light, or system (whatever Windows uses for apps)
        public string StyleColour = "";            // the app's own buttons and switches; empty: white on dark, black on light
        public string Language = "en";             // see Lang.cs
        public int MenuScale = 0;                  // the app's windows, in percent; 0: by itself
        public int WindowScale = 100;              // the startup window, the menu by the clock and the pop-ups
        public string OpenFirst = "ask";           // the startup window: ask, sovereign or enhancements
        public string ColorSet = "";        // the colour set last picked in the player (by name)
        public int ColorStrength = 100;     // and how strong, in percent
        public int MotionBlur = 0;          // motion blur for saves from the player, in percent (0 = off)
        public int ClipBlur = 0;            // motion blur put on every clip you save: 0, 25, 50 or 100 percent (see Blur.cs)
        // overlays: drawn on top of your screen, so they're in your clips (see Overlays.cs). Places are left,top,width as parts of the recorded screen
        public bool InputOverlay = false;
        public string InputShow = "both";          // both, keys or mouse
        public string InputPlace = "";
        public string MousePicture = "";           // Sovereign's copy of your mouse picture, or empty for Sovereign's drawing
        public bool KeyboardOverlay = false;       // the keys on their own, in a place of their own
        public bool WasdOverlay = false;           // just W, A, S, D and space
        public bool MouseOverlay = false;          // the mouse on its own
        public string KeyboardPlace = "", WasdPlace = "", MousePlace = "";
        public string Covers = "";                 // pictures and GIFs: file@left,top,width,opacity,on;...
        public string OverlayPresets = "";         // ready-made overlays: id@left,top,width,opacity,on,colour,base,text;... (see Presets.cs)
        public bool OneOfEach;                     // looks used to pile up when you clicked through them: whether what was showing has been brought down to one of each kind
        public string OverlayPast = "";            // what you'd changed about ready-made ones you took off or swapped, for when they come back
        public string SourceOrder = "";            // the overlays you've added, top first: input, cam, cover:file (| between)
        public string SourceLocks = "";            // the ones locked in place (same names)
        public string LookSet = "";                // the colour set added in Sources (its name), "" when there's none
        public bool LookOn = false;                // its eye: what you save gets the look while it's showing
        public int LookStrength = 100;             // how strong the look is, in percent
        public bool CrosshairOn = false;           // the crosshair is on your screen
        public string CrosshairStyle = "";         // its look, as a code (LX1;...); "" = Sovereign's Classic
        public string CrosshairSaved = "";         // your saved crosshairs: name=code, | between
        public bool OneColour = false;            // you picked one colour for all your overlays: ones you add start in it too
        public bool CrosshairInClips = false;      // recorded too (off: kept out of every capture, only you see it)
        public int CrosshairOffsetX = 0;           // nudged from the middle of the screen, in pixels
        public int CrosshairOffsetY = 0;
        public bool HandCam = false;
        public string CamDevice = "";
        public string CamPlace = "";
        public string CamShape = "rounded";        // rounded or circle
        public bool CamMirror = true;
        public bool StatsOverlay = false;          // the performance overlay
        public string StatsLook = "plain";       // plain: one line of white text, nothing behind it | box: as set below | "": saved before there were two
        public string StatsShow = "fps,cpu,gpu";   // which numbers: fps, cpu, gpu, vram, ram, ping, time
        public string StatsLayout = "row";         // row or list
        public bool StatsPlate = true;             // on a dark box
        public string StatsPlace = "";
        public string StatsPingHost = "";          // pinged once a second while Ping is shown ("": no pings)
        public string AutoConfig = "";             // the config loaded each time Sovereign starts (its name), "" for none
        public bool AutoUpdate = true;
        public string UpdateSource = "";   // empty = GitHub releases (Updater.DefaultRepo); or a folder, a latest.json link, or github:owner/repo

        // ---- Profile (local only, nothing leaves this PC)
        public string ProfileName = "";
        public string ProfileAvatar = "";
        public string ProfileBanner = "";      // the wide picture behind it

        public string ProfileColor = "#5AB4FF";   // kept equal to Accent (older versions read it): one colour does both now
        public bool ColorsMerged = false;
        public bool RememberMe = true;
        public bool SignedIn = false;

        // ---- Replay
        public bool ReplayEnabled = true;
        public int ReplaySeconds = 30;
        public string ReplayStore = "disk";   // where the replay waits until you save it: disk | memory
        public string ClipsGroup = "day";     // headings on the Clips page: day | game | none
        public bool GameMarks = false;        // kills and deaths from games that tell about them
        public string GameToken = "";         // what the game has to send along, so nothing else can make kills up
        public bool VoiceSave = false;        // save the replay when you say the phrase
        public string VoicePhrase = Sovereign.VoicePhrase.Usual;
        public string BufferFolder = "";
        public bool ReplayOnlyInGames = false;   // the buffer runs only while a game is open

        // ---- Hotkeys
        public string HotkeySaveReplay = "Alt+F10";
        public string HotkeyRecord = "Alt+F9";
        public string HotkeyScreenshot = "Alt+F11";
        public string HotkeyCrosshair = "";        // turns the crosshair on and off
        public bool MacrosOn = false;              // play macros with their hotkeys (off: nothing is played)
        public string Macros = "";                 // your macros (see Macro.ParseAll)
        public string HotkeyStopMacros = "";       // stops every macro and lets go of what it holds
        public string KeysOff = "";                // keys that do nothing while a game is in front (see KeyGuard)
        public string TweaksBefore = "";           // Windows' mouse and keyboard settings as they were before a change here (see InputTweaks)
        public string TweakGlow = "#FFFFFF";       // the colour of the keyboard and the mouse in Tweaks, and how bright it glows (0 to 100)
        public int TweakLight = 70;
        public bool LyricsOn = true;               // look up lyrics on lrclib.net, lrcmux.dev and lyrics.ovh while something shows them (off: nothing is sent)
        public int LyricsOffsetMs = 0;             // lyrics timing nudge: + later, - earlier
        public bool SongOverlay = false;           // what's playing, on your screen
        public bool LyricsOverlay = false;         // the line being sung, on your screen
        public bool BarsOverlay = false;           // the visualizer, moving to what's playing
        public string SongAt = "", LyricsAt = "", BarsAt = "";
        public string MusicLook = "names";         // how those three look: "names" on their top edge, or a "shine" along it
        public string HotkeyToggleReplay = "";
        public string HotkeyOpenApp = "";

        // ---- Video
        public string Display = "";
        public int Fps = 60;
        public int Height = 0;
        public string Encoder = "auto";
        public string Codec = "h264";
        public string RateControl = "quality";
        public int Quality = 2;
        public int BitrateMbps = 25;
        public int Speed = 1;
        public bool CaptureCursor = true;
        public string ScaleFilter = "bicubic";
        public string ScreenCapture = "auto";   // auto | windows (Windows' own capture) | duplication (Desktop Duplication)
        public string CaptureArea = "screen";   // screen: the whole screen | game: only the game's window while a game is open
        public string Priority = "abovenormal";
        public string PipelineCache = "";

        // ---- Audio
        public bool DesktopAudio = true;
        public string DesktopDevice = "";
        public int DesktopVolume = 100;
        public bool DesktopMuted = false;
        public bool MicAudio = true;
        public string MicDevice = "";
        public string MicEditor = "";         // the Mic sets page: which files are open and how it's laid out (see ApoSession)
        public int MicVolume = 100;
        public bool MicMuted = false;
        public int MicNoiseSuppression = 0;   // 0 off, up to 100: how hard steady noise (fans, hum, hiss) is cut from your mic
        public bool SeparateTracks = true;
        public int AudioBitrate = 192;
        public int AudioOffsetMs = 0;
        public string AudioCapture = "all";   // all: everything you hear | game: only the game (needs Windows 10 2004+)
        public string VoiceChat = "mix";      // Discord and other voice apps: mix (in the clip) | track (own track, left out of the mix) | off

        public string AppSounds = "";         // apps with a sound track of their own: exe*name*both (also in the clip) or exe*name*own, | between them

        // ---- Games (exe name -> folder name)
        public Dictionary<string, string> GameNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string NotGames = "";     // apps you marked "not a game" (exe names, | between them)
        public string AlsoGames = "";    // apps you marked as a game that Sovereign didn't recognise

        public static HashSet<string> SplitList(string list)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string x in (list ?? "").Split('|')) if (x.Trim().Length > 0) set.Add(x.Trim().ToLowerInvariant());
            return set;
        }
        public static string JoinList(IEnumerable<string> set) { return string.Join("|", set); }

        public string EffectiveBuffer { get { return string.IsNullOrEmpty(BufferFolder) ? Paths.DefaultBuffer : BufferFolder; } }

        public static AppSettings Load()
        {
            string[] lines = new string[0];
            try { if (File.Exists(Paths.SettingsFile)) lines = File.ReadAllLines(Paths.SettingsFile, Encoding.UTF8); }
            catch (Exception ex) { Log.Write("Settings load failed: " + ex.Message); }
            return Read(lines);
        }

        /// <summary>The settings in these lines; what isn't in them is as it comes.</summary>
        internal static AppSettings Read(string[] lines)
        {
            var s = new AppSettings();
            try
            {
                // saved before there were two looks: Normalize picks
                if (Array.Exists(lines, l => l.StartsWith("StatsLayout=")) && !Array.Exists(lines, l => l.StartsWith("StatsLook="))) s.StatsLook = "";
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#') continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    if (key.StartsWith("Game.", StringComparison.OrdinalIgnoreCase))
                    {
                        if (val.Length > 0) s.GameNames[key.Substring(5)] = val;
                        continue;
                    }
                    FieldInfo f = typeof(AppSettings).GetField(key, BindingFlags.Public | BindingFlags.Instance);
                    if (f == null || f.FieldType == typeof(Dictionary<string, string>)) continue;
                    try { f.SetValue(s, Convert.ChangeType(val, f.FieldType, CultureInfo.InvariantCulture)); }
                    catch { }
                }
            }
            catch (Exception ex) { Log.Write("Settings load failed: " + ex.Message); }
            s.Normalize();
            s.MergeColors();
            return s;
        }

        public const string DefaultColor = "#5AB4FF";
        /// <summary>Below this brightness (relative luminance) a colour is too dark to see on Sovereign's dark background.</summary>
        public const double TooDark = 0.1;
        public const double DefaultPreviewSplit = 0.62;

        /// <summary>Sovereign used to have a profile colour and an accent colour; now one colour does both. The first time,
        /// whichever was changed from the default blue is kept (the accent, if both were, or if the profile colour is
        /// too dark to work as the app's colour). After that the profile
        /// colour simply follows the accent.</summary>
        public void MergeColors()
        {
            System.Windows.Media.Color c;
            if (!ColorPick.TryParse(Accent, out c)) Accent = DefaultColor;
            if (!ColorsMerged)
            {
                bool profileSet = ColorPick.TryParse(ProfileColor, out c) && !string.Equals(ProfileColor.Trim(), DefaultColor, StringComparison.OrdinalIgnoreCase)
                    && ColorPick.Luminance(c) >= TooDark;   // a near-black profile colour would make every button and switch disappear
                bool accentSet = !string.Equals(Accent.Trim(), DefaultColor, StringComparison.OrdinalIgnoreCase);
                if (profileSet && !accentSet) Accent = ProfileColor.Trim().ToUpperInvariant();
                ColorsMerged = true;
            }
            ProfileColor = Accent;
        }

        public void Normalize()
        {
            if (string.IsNullOrEmpty(ClipsFolder)) ClipsFolder = Paths.DefaultClips;
            if (string.IsNullOrEmpty(NameTemplate)) NameTemplate = "{game} {date} {time}";
            if (string.IsNullOrEmpty(DesktopFolderName)) DesktopFolderName = "Desktop";
            ReplaySeconds = Math.Max(5, Math.Min(3600, ReplaySeconds));
            if (ReplayStore != "memory") ReplayStore = "disk";
            if (Sovereign.VoicePhrase.Problem(VoicePhrase) != "") VoicePhrase = Sovereign.VoicePhrase.Usual;
            if (ClipsGroup != "game" && ClipsGroup != "none") ClipsGroup = "day";
            Fps = Math.Max(10, Math.Min(600, Fps));
            ColorStrength = Math.Max(0, Math.Min(100, ColorStrength));
            MotionBlur = Math.Max(0, Math.Min(100, MotionBlur));
            ClipBlur = Math.Max(0, Math.Min(100, ClipBlur));
            LookStrength = Math.Max(0, Math.Min(100, LookStrength));
            CrosshairOffsetX = Math.Max(-100, Math.Min(100, CrosshairOffsetX));
            CrosshairOffsetY = Math.Max(-100, Math.Min(100, CrosshairOffsetY));
            LyricsOffsetMs = Math.Max(-3000, Math.Min(3000, LyricsOffsetMs));
            if (Theme != "light" && Theme != "system") Theme = "dark";
            System.Windows.Media.Color own;
            if (!ColorPick.TryParse(StyleColour, out own) || ColorPick.ToHex(own) == "#FFFFFF") StyleColour = "";
            Language = Lang.Clean(Language);
            MenuScale = Zoom.Clean(MenuScale, true);
            WindowScale = Zoom.Clean(WindowScale, false);
            if (OpenFirst != "sovereign" && OpenFirst != "enhancements") OpenFirst = "ask";
            Macros = Macro.FormatAll(Macro.ParseAll(Macros));
            HotkeyStopMacros = HotkeyStopMacros ?? "";
            SongAt = SongAt ?? ""; LyricsAt = LyricsAt ?? ""; BarsAt = BarsAt ?? "";
            if (MusicLook != MusicPanel.Shine) MusicLook = MusicPanel.Names;
            if (HotkeyCrosshair == null) HotkeyCrosshair = "";
            if (LookSet == null) LookSet = "";
            Quality = Math.Max(0, Math.Min(3, Quality));
            Speed = Math.Max(0, Math.Min(2, Speed));
            BitrateMbps = Math.Max(1, Math.Min(300, BitrateMbps));
            DesktopVolume = Math.Max(0, Math.Min(200, DesktopVolume));
            MicVolume = Math.Max(0, Math.Min(200, MicVolume));
            MicNoiseSuppression = Math.Max(0, Math.Min(100, MicNoiseSuppression));
            SoundVolume = Math.Max(0, Math.Min(100, SoundVolume));
            AudioOffsetMs = Math.Max(-1000, Math.Min(1000, AudioOffsetMs));
            if (AudioBitrate < 64 || AudioBitrate > 320) AudioBitrate = 192;
            if (MaxStorageGB < 0) MaxStorageGB = 0;
            PreviewSplit = double.IsNaN(PreviewSplit) ? DefaultPreviewSplit : Math.Max(0.25, Math.Min(0.85, PreviewSplit));
            SplitMinutes = Math.Max(0, Math.Min(600, SplitMinutes));
            if (Container != "mp4" && Container != "mkv" && Container != "mov") Container = "mp4";
            if (ScaleFilter != "bilinear" && ScaleFilter != "bicubic" && ScaleFilter != "lanczos") ScaleFilter = "bicubic";
            if (ScreenCapture != "windows" && ScreenCapture != "duplication") ScreenCapture = "auto";
            if (CaptureArea != "game") CaptureArea = "screen";
            if (Priority != "normal" && Priority != "abovenormal" && Priority != "high") Priority = "abovenormal";
            ShareLimitMB = Math.Max(5, Math.Min(4000, ShareLimitMB));
            if (AudioCapture != "all" && AudioCapture != "game") AudioCapture = "all";
            if (VoiceChat != "mix" && VoiceChat != "track" && VoiceChat != "off") VoiceChat = "mix";
            AppSounds = AppSound.Join(AppSound.Parse(AppSounds));
            NotGames = NotGames ?? ""; AlsoGames = AlsoGames ?? "";
            if (InputShow != "both" && InputShow != "keys" && InputShow != "mouse") InputShow = "both";
            if (CamShape != "rounded" && CamShape != "circle") CamShape = "rounded";
            if (StatsLayout != "row" && StatsLayout != "list") StatsLayout = "row";
            if (string.IsNullOrWhiteSpace(StatsShow)) StatsShow = StatsVisual.DefaultShow;
            if (StatsLook != "plain" && StatsLook != "box")
            {
                // the overlay as it came gets the plain look, where it was and with its text as big; one you changed stays as it is
                bool asItCame = StatsLayout == "row" && StatsPlate && StatsShow == "fps,cpu,gpu,ram";
                StatsLook = asItCame ? "plain" : "box";
                if (asItCame)
                {
                    StatsShow = StatsVisual.DefaultShow;
                    if (!string.IsNullOrEmpty(StatsPlace)) { var p = OverlayPlace.Parse(StatsPlace, new OverlayPlace(0.012, 0.02, 0.2)); p.W *= StatsVisual.PlainToBox; StatsPlace = p.Clamped().ToString(); }
                }
            }
            StatsPlace = StatsPlace ?? ""; StatsPingHost = (StatsPingHost ?? "").Trim();
            KeyboardPlace = KeyboardPlace ?? ""; WasdPlace = WasdPlace ?? ""; MousePlace = MousePlace ?? "";
            InputPlace = InputPlace ?? ""; MousePicture = MousePicture ?? ""; Covers = Covers ?? ""; CamDevice = CamDevice ?? ""; CamPlace = CamPlace ?? "";
        }

        readonly object saveGate = new object();
        /// <summary>The self-test and the page pictures set this: they may read your settings, but whatever they save goes here.</summary>
        internal static string SaveTo;

        public void Save()
        {
            string to = SaveTo ?? Paths.SettingsFile;
            lock (saveGate)
            {
                try
                {
                    var sb = new StringBuilder();
                    sb.AppendLine("# Sovereign settings (edit in the app, or here while it is closed)");
                    foreach (FieldInfo f in typeof(AppSettings).GetFields(BindingFlags.Public | BindingFlags.Instance))
                    {
                        if (f.FieldType == typeof(Dictionary<string, string>)) continue;
                        sb.AppendLine(f.Name + "=" + Convert.ToString(f.GetValue(this), CultureInfo.InvariantCulture));
                    }
                    foreach (var kv in GameNames) sb.AppendLine("Game." + kv.Key + "=" + kv.Value);
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    string tmp = to + ".tmp";
                    File.WriteAllText(tmp, sb.ToString(), Encoding.UTF8);
                    if (File.Exists(to)) File.Delete(to);
                    File.Move(tmp, to);
                }
                catch (Exception ex) { Log.Write("Settings save failed: " + ex.Message); }
            }
        }

        /// <summary>Settings that change how the capture engine runs. If this changes the engine restarts.</summary>
        public string EngineSignature()
        {
            return string.Join("|", new string[] {
                Display, Fps.ToString(), Height.ToString(), Encoder, Codec, RateControl, Quality.ToString(),
                BitrateMbps.ToString(), Speed.ToString(), CaptureCursor.ToString(), ScaleFilter, ScreenCapture, CaptureArea, Priority, DesktopAudio.ToString(), DesktopDevice,
                MicAudio.ToString(), MicDevice, (MicNoiseSuppression > 0).ToString(), SeparateTracks.ToString(), AudioBitrate.ToString(), AudioOffsetMs.ToString(), EffectiveBuffer,
                AudioCapture, VoiceChat, AppSounds, ReplayStore });
            // volume, mute and how strong the mic's noise suppression is are applied live, without restarting the capture
        }
    }

    static class Hotkey
    {
        public const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;

        public static bool TryParse(string text, out uint mods, out Keys key)
        {
            mods = 0; key = Keys.None;
            if (string.IsNullOrEmpty(text)) return false;
            string[] parts = text.Split('+');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (i < parts.Length - 1)
                {
                    string l = p.ToLowerInvariant();
                    if (l == "ctrl" || l == "control") mods |= MOD_CONTROL;
                    else if (l == "alt") mods |= MOD_ALT;
                    else if (l == "shift") mods |= MOD_SHIFT;
                    else if (l == "win") mods |= MOD_WIN;
                    else return false;
                }
                else
                {
                    Keys k;
                    if (!Enum.TryParse<Keys>(p, true, out k)) return false;
                    key = k;
                }
            }
            return key != Keys.None;
        }

        public static string Format(bool ctrl, bool alt, bool shift, bool win, Keys key)
        {
            var sb = new StringBuilder();
            if (ctrl) sb.Append("Ctrl+");
            if (alt) sb.Append("Alt+");
            if (shift) sb.Append("Shift+");
            if (win) sb.Append("Win+");
            sb.Append(key.ToString());
            return sb.ToString();
        }

        public static string Pretty(string hk)
        {
            if (string.IsNullOrEmpty(hk)) return "Not set";
            return hk.Replace("+", " + ").Replace("Oemtilde", "`").Replace("D0", "0").Replace("D1", "1").Replace("D2", "2")
                .Replace("D3", "3").Replace("D4", "4").Replace("D5", "5").Replace("D6", "6").Replace("D7", "7").Replace("D8", "8").Replace("D9", "9");
        }
    }

    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
        [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder sb, ref int size);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(uint pid);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr h, int idx);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr h, int idx, IntPtr v);
        [DllImport("user32.dll")] public static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        public const int GWL_EXSTYLE = -20;
        public const long WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_LAYERED = 0x80000;
        public const int WM_HOTKEY = 0x0312, WM_APP = 0x8000;

        public static void MakeOverlay(IntPtr hwnd, bool clickThrough, bool hideFromCapture)
        {
            long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            ex |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            if (clickThrough) ex |= WS_EX_TRANSPARENT | WS_EX_LAYERED;
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));
            // WDA_EXCLUDEFROMCAPTURE keeps our own popups out of your clips (Windows 10 2004+)
            if (hideFromCapture) SetWindowDisplayAffinity(hwnd, 0x11);
        }

        public static void DarkTitleBar(IntPtr hwnd) { TitleBar(hwnd, !Themes.Light); }

        /// <summary>The window's title bar dark or light (Windows 10 2004+), with rounded corners on Windows 11.</summary>
        public static void TitleBar(IntPtr hwnd, bool dark)
        {
            try
            {
                int on = dark ? 1 : 0;
                DwmSetWindowAttribute(hwnd, 20, ref on, 4);
                int round = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(hwnd, 33, ref round, 4);
            }
            catch { }
        }

        [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out uint code);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snap, ref PROCESSENTRY32 e);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr snap, ref PROCESSENTRY32 e);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PROCESSENTRY32
        {
            public uint dwSize, cntUsage, th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID, cntThreads, th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
        }

        public class Proc { public int Pid, Parent; public string Exe; }   // Exe: lower case, without .exe

        /// <summary>Every running process with its parent, in one cheap call.</summary>
        public static List<Proc> Processes()
        {
            var list = new List<Proc>();
            IntPtr snap = CreateToolhelp32Snapshot(2 /*TH32CS_SNAPPROCESS*/, 0);
            if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return list;
            try
            {
                var e = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32)) };
                if (!Process32FirstW(snap, ref e)) return list;
                do
                {
                    string exe = e.szExeFile ?? "";
                    if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe = exe.Substring(0, exe.Length - 4);
                    list.Add(new Proc { Pid = (int)e.th32ProcessID, Parent = (int)e.th32ParentProcessID, Exe = exe.ToLowerInvariant() });
                }
                while (Process32NextW(snap, ref e));
            }
            finally { CloseHandle(snap); }
            return list;
        }

        public static bool ProcessAlive(int pid)
        {
            if (pid <= 0) return false;
            IntPtr h = OpenProcess(0x1000 /*QUERY_LIMITED_INFORMATION*/, false, (uint)pid);
            if (h == IntPtr.Zero) return false;
            try { uint code; return GetExitCodeProcess(h, out code) && code == 259 /*STILL_ACTIVE*/; }
            finally { CloseHandle(h); }
        }

        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr h);
        /// <summary>False while Windows shows something no app can record: the lock screen, or an admin (UAC) prompt.</summary>
        public static bool DesktopVisible()
        {
            IntPtr d = OpenInputDesktop(0, false, 1);
            if (d == IntPtr.Zero) return !desktopSeen;   // never been allowed to look: then this says nothing
            CloseDesktop(d);
            desktopSeen = true;
            return true;
        }
        static volatile bool desktopSeen;

        [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize, dwTime; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO i);
        /// <summary>Seconds since the mouse or keyboard was last used.</summary>
        public static double IdleSeconds()
        {
            var i = new LASTINPUTINFO { cbSize = 8 };
            return GetLastInputInfo(ref i) ? unchecked((uint)Environment.TickCount - i.dwTime) / 1000.0 : 0;
        }

        /// <summary>The real Windows build number (the .NET Framework reports 9200 to apps without a manifest).</summary>
        public static int WindowsBuild()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    int b;
                    if (k != null && int.TryParse(Convert.ToString(k.GetValue("CurrentBuildNumber")), out b)) return b;
                }
            }
            catch { }
            return 0;
        }

        public static string ProcessPath(uint pid)
        {
            IntPtr h = OpenProcess(0x1000 /*QUERY_LIMITED_INFORMATION*/, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
            }
            finally { CloseHandle(h); }
        }
    }

    static class Fmt
    {
        public static string Size(long bytes)
        {
            if (bytes >= 1L << 30) return (bytes / (double)(1L << 30)).ToString("0.0#", CultureInfo.InvariantCulture) + " GB";
            if (bytes >= 1L << 20) return (bytes / (double)(1L << 20)).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
            return Math.Max(1, bytes / 1024) + " KB";
        }
        public static string Duration(double sec)
        {
            if (sec <= 0) return "";
            var t = TimeSpan.FromSeconds(Math.Round(sec));
            return t.TotalHours >= 1 ? string.Format("{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds) : string.Format("{0}:{1:00}", t.Minutes, t.Seconds);
        }
        public static string SafeName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "Unknown";
            var sb = new StringBuilder();
            foreach (char c in name)
            {
                if (Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 || c < 32) sb.Append(' ');
                else sb.Append(c);
            }
            string s = sb.ToString().Trim().TrimEnd('.');
            while (s.Contains("  ")) s = s.Replace("  ", " ");
            if (s.Length > 60) s = s.Substring(0, 60).Trim();
            return s.Length == 0 ? "Unknown" : s;
        }
    }
}
