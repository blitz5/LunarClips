using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Sovereign
{
    // ---------------------------------------------------------------- displays (DXGI, same order ffmpeg's ddagrab uses)
    [ComImport, Guid("7b7166ec-21c7-44ae-b21a-c9ae321ae369"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIFactory
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        [PreserveSig] int EnumAdapters(uint index, out IDXGIAdapter adapter);
    }

    [ComImport, Guid("2411e7e1-12ac-4ccf-bd14-9798e8534dc0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIAdapter
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        [PreserveSig] int EnumOutputs(uint index, out IDXGIOutput output);
        [PreserveSig] int GetDesc(out DXGI_ADAPTER_DESC desc);
    }

    [ComImport, Guid("ae02eedb-c735-4690-8d52-5a8dc20213aa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIOutput
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        [PreserveSig] int GetDesc(out DXGI_OUTPUT_DESC desc);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DXGI_ADAPTER_DESC
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint VendorId, DeviceId, SubSysId, Revision;
        public UIntPtr DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public uint LuidLow; public int LuidHigh;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DXGI_OUTPUT_DESC
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public Native.RECT DesktopCoordinates;
        public int AttachedToDesktop;
        public int Rotation;
        public IntPtr Monitor;
    }

    public class DisplayInfo
    {
        public int OutputIndex;
        public string DeviceName;
        public int X, Y, Width, Height;
        public IntPtr Monitor;       // Windows' handle for it
        public int Hz;               // pictures a second it shows (0: unknown)
        public string Mode = "";     // its size and rate when it was looked up, to notice a change
        public bool Primary;
        public string Gpu;
        public uint Vendor;
        public string Label
        {
            get
            {
                string n = DeviceName.Replace(@"\\.\DISPLAY", "Display ");
                return n + "  ·  " + Width + "×" + Height + (Primary ? "  ·  Main" : "");
            }
        }
        public override string ToString() { return Label; }
    }

    static class Displays
    {
        [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            public ushort SpecVersion, DriverVersion, Size, DriverExtra;
            public uint Fields;
            public int PositionX, PositionY;
            public uint Orientation, FixedOutput;
            public short Color, Duplex, YResolution, TTOption, Collate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
            public ushort LogPixels;
            public uint BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, Frequency;
            public uint IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string device, int mode, ref DEVMODE dm);

        /// <summary>A screen's size and refresh rate right now ("1920x1080@180"), or "" if Windows can't say.</summary>
        public static string Mode(string deviceName, out int hz)
        {
            hz = 0;
            var m = new DEVMODE { Size = (ushort)Marshal.SizeOf(typeof(DEVMODE)) };
            try { if (string.IsNullOrEmpty(deviceName) || !EnumDisplaySettingsW(deviceName, -1, ref m)) return ""; } catch { return ""; }
            hz = Nominal((int)m.Frequency);
            return m.PelsWidth + "x" + m.PelsHeight + "@" + hz;
        }

        /// <summary>The rate a screen is sold as: Windows rounds 59.94, 143.98 and 179.98 down to 59, 143 and 179.</summary>
        internal static int Nominal(int hz)
        {
            if (hz <= 1) return 0;   // 0 and 1 mean "whatever the card likes"
            if (hz % 5 == 0 || hz % 12 == 0) return hz;
            int up = hz + 1;
            return up % 5 == 0 || up % 12 == 0 ? up : hz;
        }

        public static List<DisplayInfo> List()
        {
            var list = new List<DisplayInfo>();
            try
            {
                Guid iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
                IntPtr p;
                if (CreateDXGIFactory1(ref iid, out p) != 0) return list;
                var factory = (IDXGIFactory)Marshal.GetObjectForIUnknown(p);
                Marshal.Release(p);
                IDXGIAdapter adapter;
                // ffmpeg's ddagrab captures outputs of the default adapter (index 0)
                if (factory.EnumAdapters(0, out adapter) == 0)
                {
                    DXGI_ADAPTER_DESC ad; adapter.GetDesc(out ad);
                    for (uint o = 0; o < 16; o++)
                    {
                        IDXGIOutput output;
                        if (adapter.EnumOutputs(o, out output) != 0) break;
                        DXGI_OUTPUT_DESC od; output.GetDesc(out od);
                        var r = od.DesktopCoordinates;
                        int hz;
                        string mode = Mode(od.DeviceName, out hz);
                        list.Add(new DisplayInfo
                        {
                            Monitor = od.Monitor, Hz = hz, Mode = mode,
                            OutputIndex = (int)o,
                            DeviceName = od.DeviceName,
                            X = r.Left, Y = r.Top, Width = r.Right - r.Left, Height = r.Bottom - r.Top,
                            Primary = r.Left == 0 && r.Top == 0,
                            Gpu = ad.Description, Vendor = ad.VendorId
                        });
                        Marshal.ReleaseComObject(output);
                    }
                    Marshal.ReleaseComObject(adapter);
                }
                Marshal.ReleaseComObject(factory);
            }
            catch (Exception ex) { Log.Write("Display list failed: " + ex.Message); }
            return list;
        }

        public static DisplayInfo Resolve(string deviceName)
        {
            var all = List();
            DisplayInfo d = all.FirstOrDefault(x => string.Equals(x.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));
            if (d == null) d = all.FirstOrDefault(x => x.Primary);
            if (d == null) d = all.FirstOrDefault();
            if (d == null) d = new DisplayInfo { OutputIndex = 0, DeviceName = @"\\.\DISPLAY1", Width = 1920, Height = 1080, Primary = true, Gpu = "GPU" };
            return d;
        }
    }

    // ---------------------------------------------------------------- game detection
    public class AppSample
    {
        public DateTime Utc;
        public string Exe;     // lower-case file name without .exe
        public string Name;    // folder name
        public bool IsDesktop;
        public bool IsGame;    // a game (not a browser, chat app or tool): see GameTracker.IsGame
        public int Pid;
    }

    public class GameTracker
    {
        static readonly Dictionary<string, string> Known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            {"robloxplayerbeta","Roblox"}, {"robloxstudiobeta","Roblox Studio"}, {"windows10universal","Roblox"},
            {"valorant-win64-shipping","Valorant"}, {"fortniteclient-win64-shipping","Fortnite"}, {"cs2","Counter-Strike 2"},
            {"csgo","CS GO"}, {"r5apex","Apex Legends"}, {"r5apex_dx12","Apex Legends"}, {"gta5","GTA V"}, {"gta5_enhanced","GTA V"},
            {"playgtav","GTA V"}, {"rocketleague","Rocket League"}, {"overwatch","Overwatch 2"}, {"league of legends","League of Legends"},
            {"minecraft.windows","Minecraft"}, {"minecraft","Minecraft"}, {"rainbowsix","Rainbow Six Siege"}, {"rainbowsix_be","Rainbow Six Siege"},
            {"rainbowsix_vulkan","Rainbow Six Siege"}, {"eldenring","Elden Ring"}, {"cod","Call of Duty"}, {"cod24-cod","Call of Duty"},
            {"modernwarfare","Call of Duty"}, {"blackops6","Call of Duty"}, {"destiny2","Destiny 2"}, {"dota2","Dota 2"}, {"tslgame","PUBG"},
            {"deadbydaylight-win64-shipping","Dead by Daylight"}, {"marvel-win64-shipping","Marvel Rivals"}, {"fallguys_client_game","Fall Guys"},
            {"among us","Among Us"}, {"rustclient","Rust"}, {"discovery","The Finals"}, {"cyberpunk2077","Cyberpunk 2077"},
            {"witcher3","The Witcher 3"}, {"helldivers2","Helldivers 2"}, {"palworld-win64-shipping","Palworld"},
            {"lethal company","Lethal Company"}, {"phasmophobia","Phasmophobia"}, {"terraria","Terraria"}, {"stardew valley","Stardew Valley"},
            {"genshinimpact","Genshin Impact"}, {"zenlesszonezero","Zenless Zone Zero"}, {"starrail","Honkai Star Rail"}, {"osu!","osu!"},
            {"bf2042","Battlefield 2042"}, {"bf6","Battlefield 6"}, {"forzahorizon5","Forza Horizon 5"}, {"eafc25","EA FC"}, {"fc25","EA FC"},
            {"hollow knight","Hollow Knight"}, {"geometrydash","Geometry Dash"}, {"repo","R.E.P.O."}, {"deltaforce-win64-shipping","Delta Force"},
            {"splitgate","Splitgate"}, {"arc raiders","ARC Raiders"}, {"pioneergame","ARC Raiders"}, {"deadlock","Deadlock"},
            {"project8","Deadlock"}, {"tarkov","Escape from Tarkov"}, {"escapefromtarkov","Escape from Tarkov"}, {"warframe.x64","Warframe"},
            {"brawlhalla","Brawlhalla"}, {"smite2-win64-shipping","Smite 2"}, {"vrchat","VRChat"}, {"rdr2","Red Dead Redemption 2"},
            {"sotgame","Sea of Thieves"}, {"ffxiv_dx11","Final Fantasy XIV"}, {"wow","World of Warcraft"}, {"diablo iv","Diablo IV"},
            {"pathofexile","Path of Exile"}, {"pathofexile2","Path of Exile 2"}, {"pathofexile_x64steam","Path of Exile"}
        };

        static readonly HashSet<string> Shell = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer", "searchhost", "searchapp", "shellexperiencehost", "startmenuexperiencehost", "lockapp", "textinputhost",
            "shellhost", "systemsettings", "taskmgr", "cliptray", "idle", "dwm", "applicationframehost", "widgets", "searchui"
        };

        // apps that are never games, whatever else says so (you can still mark one as a game on the Games page)
        static readonly HashSet<string> NeverGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "discord", "discordptb", "discordcanary", "teamspeak", "ts3client_win64", "ts3client_win32", "mumble", "guilded", "teams", "ms-teams",
            "slack", "zoom", "whatsapp", "telegram", "signal", "chrome", "msedge", "firefox", "opera", "opera_gx", "brave", "vivaldi", "arc", "iexplore",
            "spotify", "vlc", "mpc-hc64", "mpc-be64", "potplayermini64", "obs64", "obs32", "streamlabs obs", "code", "devenv", "rider64", "notepad",
            "notepad++", "winword", "excel", "powerpnt", "outlook", "olk", "onenote", "steam", "steamwebhelper", "epicgameslauncher", "battle.net",
            "riotclientservices", "riotclientux", "eadesktop", "galaxyclient", "ubisoftconnect", "upc", "robloxplayerlauncher", "photoshop",
            "afterfx", "adobe premiere pro", "resolve", "blender", "unity", "unity hub", "unrealeditor", "medal", "nvidia app", "nvidia overlay",
            "robloxstudiobeta", "sovereign", "lunar", "cmd", "powershell", "pwsh", "windowsterminal", "conhost", "mstsc", "vmware", "virtualboxvm", "editor"
        };
        static readonly string[] LauncherMarkers = { @"\steamapps\common\", @"\Epic Games\", @"\Riot Games\", @"\GOG Games\", @"\Ubisoft Game Launcher\games\", @"\EA Games\", @"\XboxGames\", @"\itch\apps\" };

        readonly object gate = new object();
        readonly List<AppSample> samples = new List<AppSample>();
        volatile int lastGamePid;        // the last game that was in front
        DateTime lastScan = DateTime.MinValue;
        volatile int scannedGamePid;     // a game found running in the background (one Sovereign started after, say)
        volatile string lastGameExe = "", scannedGameExe = "";
        readonly Dictionary<uint, Tuple<string, string>> pidCache = new Dictionary<uint, Tuple<string, string>>();
        readonly int ownPid = Process.GetCurrentProcess().Id;
        Timer timer;
        public AppSettings Settings;
        public volatile AppSample Current;

        public GameTracker(AppSettings s) { Settings = s; }

        /// <summary>Is this app a game? Your own choice on the Games page wins; then apps that are never games (Discord, browsers,
        /// Roblox Studio...), the games Sovereign knows, apps you gave a folder name, and anything installed by a game launcher.</summary>
        public bool IsGame(string exe, string path)
        {
            if (string.IsNullOrEmpty(exe)) return false;
            var s = Settings;
            if (AppSettings.SplitList(s.NotGames).Contains(exe)) return false;
            if (AppSettings.SplitList(s.AlsoGames).Contains(exe)) return true;
            if (NeverGames.Contains(exe) || Shell.Contains(exe)) return false;
            if (Known.ContainsKey(exe)) return true;
            if (s.GameNames.ContainsKey(exe)) return true;
            if (!string.IsNullOrEmpty(path)) foreach (string m in LauncherMarkers) if (path.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>The process id of a game that is open right now (in front or not), or 0.</summary>
        public int RunningGamePid
        {
            get
            {
                int p = lastGamePid;
                if (p != 0 && Native.ProcessAlive(p)) return p;
                p = scannedGamePid;
                return p != 0 && Native.ProcessAlive(p) ? p : 0;
            }
        }

        public bool GameRunning { get { return RunningGamePid != 0; } }

        /// <summary>An app was just marked as a game or not: stop counting it as the open game if it no longer is one, and look again at once.</summary>
        public void Forget(string exe, bool isGameNow)
        {
            if (!isGameNow && exe == lastGameExe) lastGamePid = 0;
            if (!isGameNow && exe == scannedGameExe) scannedGamePid = 0;
            lastScan = DateTime.MinValue;
        }

        /// <summary>Every few seconds: is a game Sovereign recognises by name running in the background?</summary>
        void ScanForGames()
        {
            if ((DateTime.UtcNow - lastScan).TotalSeconds < 5) return;
            lastScan = DateTime.UtcNow;
            if (scannedGamePid != 0 && Native.ProcessAlive(scannedGamePid)) return;
            scannedGamePid = 0;
            var not = AppSettings.SplitList(Settings.NotGames);
            var also = AppSettings.SplitList(Settings.AlsoGames);
            foreach (var p in Native.Processes())
            {
                if (not.Contains(p.Exe)) continue;
                if (also.Contains(p.Exe) || ((Known.ContainsKey(p.Exe) || Settings.GameNames.ContainsKey(p.Exe)) && !NeverGames.Contains(p.Exe) && !Shell.Contains(p.Exe)))
                {
                    scannedGamePid = p.Pid;
                    scannedGameExe = p.Exe;
                    return;
                }
            }
        }

        public void Start() { timer = new Timer(_ => Sample(), null, 0, 1000); }

        public List<string> RecentApps()
        {
            lock (gate) return samples.Where(x => !x.IsDesktop).Select(x => x.Exe).Distinct(StringComparer.OrdinalIgnoreCase).Reverse().Take(20).ToList();
        }

        public void Sample()
        {
            try
            {
                try { ScanForGames(); } catch { }
                AppSample s = Foreground();
                if (s == null) return;
                Current = s;
                if (s.IsGame) { lastGamePid = s.Pid; lastGameExe = s.Exe; }
                lock (gate)
                {
                    samples.Add(s);
                    DateTime cutoff = DateTime.UtcNow.AddHours(-3);
                    int remove = 0;
                    while (remove < samples.Count && samples[remove].Utc < cutoff) remove++;
                    if (remove > 0) samples.RemoveRange(0, remove);
                }
            }
            catch { }
        }

        AppSample Foreground()
        {
            IntPtr h = Native.GetForegroundWindow();
            if (h == IntPtr.Zero) return null;
            uint pid; Native.GetWindowThreadProcessId(h, out pid);
            if (pid == 0 || pid == ownPid) return null;
            string path = null, exe = null;
            Tuple<string, string> cached;
            lock (gate)
            {
                if (pidCache.TryGetValue(pid, out cached)) { path = cached.Item1; exe = cached.Item2; }
            }
            if (exe == null)
            {
                path = Native.ProcessPath(pid);
                if (path == null) { try { exe = Process.GetProcessById((int)pid).ProcessName; } catch { exe = "unknown"; } }
                else exe = Path.GetFileNameWithoutExtension(path);
                lock (gate) { if (pidCache.Count > 500) pidCache.Clear(); pidCache[pid] = Tuple.Create(path, exe); }
            }
            var sb = new StringBuilder(512);
            Native.GetWindowText(h, sb, sb.Capacity);
            string title = sb.ToString();
            bool desktop = Shell.Contains(exe) && !string.Equals(exe, "applicationframehost", StringComparison.OrdinalIgnoreCase);
            string name = desktop ? Settings.DesktopFolderName : NameFor(exe, path, title);
            if (string.Equals(exe, "applicationframehost", StringComparison.OrdinalIgnoreCase))
                name = title.Length > 0 ? title : Settings.DesktopFolderName;
            string low = exe.ToLowerInvariant();
            if (!desktop) GameIcons.Seen(Fmt.SafeName(name), path);
            return new AppSample { Utc = DateTime.UtcNow, Exe = low, Name = Fmt.SafeName(name), IsDesktop = desktop, IsGame = !desktop && IsGame(low, path), Pid = (int)pid };
        }

        public string NameFor(string exe, string path, string title)
        {
            string custom;
            if (Settings.GameNames.TryGetValue(exe, out custom) && custom.Length > 0) return custom;
            if (string.Equals(exe, "javaw", StringComparison.OrdinalIgnoreCase) && title.IndexOf("Minecraft", StringComparison.OrdinalIgnoreCase) >= 0) return "Minecraft";
            string known;
            if (Known.TryGetValue(exe, out known)) return known;
            if (!string.IsNullOrEmpty(path))
            {
                // Steam / Epic / other launchers: the install folder is the game's real name
                foreach (string m in LauncherMarkers)
                {
                    int i = path.IndexOf(m, StringComparison.OrdinalIgnoreCase);
                    if (i >= 0)
                    {
                        string rest = path.Substring(i + m.Length);
                        int slash = rest.IndexOf('\\');
                        if (slash > 0) return rest.Substring(0, slash);
                    }
                }
                try
                {
                    var vi = FileVersionInfo.GetVersionInfo(path);
                    string pn = (vi.ProductName ?? "").Trim();
                    string fd = (vi.FileDescription ?? "").Trim();
                    string[] generic = { "", "unrealgame", "unreal engine", "unity", "bootstrapper", "launcher", "microsoft® windows® operating system", "java(tm) platform se binary" };
                    if (!generic.Contains(fd.ToLowerInvariant()) && fd.Length <= 40) return fd;
                    if (!generic.Contains(pn.ToLowerInvariant()) && pn.Length <= 40) return pn;
                }
                catch { }
            }
            string e = exe.Replace("-Win64-Shipping", "").Replace("-win64-shipping", "").Replace("_", " ");
            return e.Length > 0 ? char.ToUpperInvariant(e[0]) + e.Substring(1) : "Unknown";
        }

        /// <summary>The app that was in front the most during [from, to], preferring real apps over the desktop.</summary>
        public string FolderFor(DateTime fromUtc, DateTime toUtc)
        {
            List<AppSample> range;
            lock (gate) range = samples.Where(x => x.Utc >= fromUtc.AddSeconds(-1) && x.Utc <= toUtc.AddSeconds(1)).ToList();
            var apps = range.Where(x => !x.IsDesktop).GroupBy(x => x.Name).OrderByDescending(g => g.Count()).FirstOrDefault();
            if (apps != null) return apps.Key;
            if (range.Count > 0) return Settings.DesktopFolderName;
            var cur = Current;
            return cur != null ? cur.Name : Settings.DesktopFolderName;
        }
    }
}
