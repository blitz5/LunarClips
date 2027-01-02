using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using WF = System.Windows.Forms;

// The version every update is compared against. Bump it for each release.
[assembly: AssemblyVersion("1.9.3")]
[assembly: AssemblyFileVersion("1.9.3")]
[assembly: AssemblyTitle("Sovereign")]
[assembly: AssemblyProduct("Sovereign")]
[assembly: AssemblyDescription("Instant replay and screen recorder")]

namespace Sovereign
{
    /// <summary>
    /// Finds, checks and installs new versions of Sovereign by itself.
    /// An update source is one of:
    ///   a folder holding a newer Sovereign.exe (default: %LOCALAPPDATA%\Sovereign\releases)
    ///   https://.../latest.json  with  {"version":"1.2.0","url":"https://.../Sovereign.exe","sha256":"...","notes":"..."}
    ///   github:owner/repo        (the latest release's Sovereign.exe asset, or Lunar.exe, tag like v1.3.0)
    /// A found update is copied into %LOCALAPPDATA%\Sovereign\update, verified, then swapped in at a quiet moment
    /// (not recording, not saving, no game or fullscreen app in front) and Sovereign restarts on the new version.
    /// Releases also carry the same program as Lunar.exe, so copies from before the new name (which look for that
    /// file first) still update; see Rename.cs.
    /// </summary>
    public class Updater
    {
        readonly Core core;
        Timer timer;
        int running;                    // 1 while a check is in progress
        DateTime lastRemoteCheck = DateTime.MinValue;
        string readyPath, readyNotes;

        public Version Ready;           // downloaded and verified, waiting for a quiet moment
        public string State = "Up to date";
        public DateTime LastCheck = DateTime.MinValue;
        public event Action Changed;

        public Updater(Core core) { this.core = core; }

        public static Version Current { get { return Assembly.GetExecutingAssembly().GetName().Version; } }
        public static string Pretty(Version v) { return v == null ? "?" : v.ToString(3); }
        public static string ReleaseFolder { get { return Path.Combine(Paths.Local, "releases"); } }
        static string Work { get { return Path.Combine(Paths.Local, "update"); } }
        static string NotesFile(Version v) { return Path.Combine(Work, "notes-" + Pretty(v) + ".txt"); }

        /// <summary>Where every copy of Sovereign gets updates unless the Update source setting says otherwise.</summary>
        public const string DefaultRepo = "blitz5/LunarClips";

        public string Source
        {
            get { string s = (core.S.UpdateSource ?? "").Trim(); return s.Length > 0 ? s : "github:" + DefaultRepo; }
        }

        public string SourceLabel
        {
            get
            {
                string s = Source;
                string label = s.StartsWith("github:", StringComparison.OrdinalIgnoreCase) ? "GitHub  ·  " + s.Substring(7).Trim() : s;
                if (HasReleaseFolder(s)) label += "  ·  and this PC's release folder";
                return label;
            }
        }

        /// <summary>The PC Sovereign is built on keeps a release folder; it's checked every 30 s on top of the web source.</summary>
        static bool HasReleaseFolder(string src)
        {
            return !string.Equals(src, ReleaseFolder, StringComparison.OrdinalIgnoreCase) && ExeIn(ReleaseFolder) != null;
        }

        void Set(string state)
        {
            State = state;
            var h = Changed;
            if (h != null) try { h(); } catch { }
        }

        // ------------------------------------------------------------ schedule
        public void Start()
        {
            // the first look happens shortly after start-up, then every 30 s: a folder check is a single file look-up,
            // web sources (GitHub) are only asked once an hour
            timer = new Timer(_ => Tick(false), null, TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(30));
        }

        public void Stop() { if (timer != null) timer.Dispose(); }

        /// <summary>"Check now" from the About page, the tray or --check-updates: always asks, installs right away if it can.</summary>
        public void CheckNow() { ThreadPool.QueueUserWorkItem(_ => Tick(true)); }

        void Tick(bool manual)
        {
            if (Interlocked.Exchange(ref running, 1) == 1) return;
            try
            {
                if (Ready == null)
                {
                    string src = Source;
                    var sources = new List<string>();
                    bool remote = IsRemote(src);
                    if (manual || !remote || (DateTime.UtcNow - lastRemoteCheck).TotalHours >= 1)
                    {
                        if (remote) lastRemoteCheck = DateTime.UtcNow;
                        sources.Add(src);
                    }
                    if (HasReleaseFolder(src)) sources.Add(ReleaseFolder);
                    if (sources.Count > 0) Check(sources, manual);
                }
                if (Ready != null && (core.S.AutoUpdate || manual)) TryInstall(manual);
            }
            catch (Exception ex) { Log.Write("Update check failed: " + ex.Message); if (manual) Set("Couldn't check for updates: " + ex.Message); }
            finally { Interlocked.Exchange(ref running, 0); }
        }

        static bool IsRemote(string src)
        {
            return src.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || src.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || src.StartsWith("github:", StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------ finding an update
        internal class Offer { public Version Version; public string From; public string Sha256 = ""; public string Notes = ""; }

        void Check(List<string> sources, bool manual)
        {
            if (manual) Set("Checking for updates…");
            LastCheck = DateTime.Now;
            Offer o = null;
            Exception failed = null;
            foreach (string src in sources)
            {
                try { Offer f = Find(src); if (f != null && (o == null || f.Version > o.Version)) o = f; }
                catch (Exception ex) { failed = ex; Log.Write("Update check failed (" + src + "): " + ex.Message); }
            }
            if (o == null || o.Version <= Current)
            {
                if (failed != null && manual) throw failed;
                if (manual || State.StartsWith("Checking") || State.StartsWith("Couldn't")) Set("Up to date");
                return;
            }
            Log.Write("Update found: " + Pretty(o.Version) + " from " + o.From);
            Set("Downloading " + Pretty(o.Version) + "…");
            string file = Fetch(o);
            Directory.CreateDirectory(Work);
            File.WriteAllText(NotesFile(o.Version), o.Notes ?? "", Encoding.UTF8);
            readyPath = file; readyNotes = o.Notes; Ready = o.Version;
            Set(core.S.AutoUpdate
                ? "Version " + Pretty(o.Version) + " is ready. It installs by itself once this window is closed and you're not playing or recording."
                : "Version " + Pretty(o.Version) + " is ready to install.");
        }

        /// <summary>Diagnostic (--check-update [report] [source]): finds the latest version at a source, downloads and
        /// verifies it next to the report file, and writes what happened. Never installs anything.</summary>
        public static int Probe(string report, string src)
        {
            var sb = new StringBuilder();
            int code = 1;
            try
            {
                src = string.IsNullOrEmpty(src) ? "github:" + DefaultRepo : src;
                sb.AppendLine("source: " + src);
                sb.AppendLine("this version: " + Pretty(Current));
                Offer o = Find(src);
                if (o == null) sb.AppendLine("no Sovereign.exe or Lunar.exe found at the source");
                else
                {
                    sb.AppendLine("latest: " + Pretty(o.Version) + "  from " + o.From);
                    sb.AppendLine("checksum from source: " + (o.Sha256.Length > 0 ? o.Sha256.ToLowerInvariant() : "(none)"));
                    sb.AppendLine("notes: " + (o.Notes ?? "").Replace("\n", " / "));
                    string dir = report != null ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report)), "probe") : Path.Combine(Path.GetTempPath(), "sovereign-probe");
                    var sw = Stopwatch.StartNew();
                    string file = Fetch(o, dir);
                    sb.AppendLine("downloaded and verified: " + file + "  (" + new FileInfo(file).Length / 1048576 + " MB in " + sw.Elapsed.TotalSeconds.ToString("0.0") + " s)");
                    code = 0;
                }
            }
            catch (Exception ex) { sb.AppendLine("failed: " + ex.Message); }
            Log.Write("Update probe: " + sb.ToString().Trim().Replace("\r\n", " | "));
            if (report != null) try { File.WriteAllText(report, sb.ToString()); } catch { }
            return code;
        }

        static Offer Find(string src)
        {
            if (src.StartsWith("github:", StringComparison.OrdinalIgnoreCase)) return FromGitHub(src.Substring(7).Trim());
            if (IsRemote(src)) return FromManifest(src);
            return FromFolder(src);
        }

        /// <summary>The program in a release folder: Sovereign.exe, or Lunar.exe from before the new name.</summary>
        internal static string ExeIn(string dir)
        {
            foreach (string n in new[] { Rename.Now + ".exe", Rename.Was + ".exe" }) { string p = Path.Combine(dir, n); if (File.Exists(p)) return p; }
            return null;
        }

        /// <summary>The name inside the program has been "Sovereign" all along, so every copy accepts the others.</summary>
        static bool IsOurs(string assemblyName)
        {
            return string.Equals(assemblyName, "Sovereign", StringComparison.OrdinalIgnoreCase) || string.Equals(assemblyName, Rename.Was, StringComparison.OrdinalIgnoreCase);
        }

        static Offer FromFolder(string dir)
        {
            string exe = ExeIn(dir);
            if (exe == null) return null;
            AssemblyName an;
            try { an = AssemblyName.GetAssemblyName(exe); } catch { return null; }   // half-copied or not ours
            if (!IsOurs(an.Name)) return null;
            string notes = "";
            try { string nf = Path.Combine(dir, "notes.txt"); if (File.Exists(nf)) notes = File.ReadAllText(nf).Trim(); } catch { }
            return new Offer { Version = an.Version, From = exe, Notes = notes };
        }

        static Offer FromManifest(string url)
        {
            string json = Http(url);
            string v = Field(json, "version"), file = Field(json, "url");
            if (v.Length == 0 || file.Length == 0) throw new Exception("the version file has no \"version\" or \"url\"");
            return new Offer { Version = ParseVersion(v), From = new Uri(new Uri(url), file).ToString(), Sha256 = Field(json, "sha256"), Notes = Field(json, "notes") };
        }

        static Offer FromGitHub(string repo)
        {
            return FromRelease(Http("https://api.github.com/repos/" + repo + "/releases/latest"));
        }

        /// <summary>The program in what GitHub says about a release.</summary>
        internal static Offer FromRelease(string json)
        {
            string tag = Field(json, "tag_name");
            var m = Regex.Match(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]*/" + Rename.Now + "\\.exe)\"", RegexOptions.IgnoreCase);
            if (!m.Success) m = Regex.Match(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]*/" + Rename.Was + "\\.exe)\"", RegexOptions.IgnoreCase);
            if (tag.Length == 0 || !m.Success) return null;
            // GitHub records each uploaded file's SHA-256 ("digest"): it sits in the same asset entry, before its download link
            int prev = m.Index > 0 ? json.LastIndexOf("\"browser_download_url\"", m.Index - 1, StringComparison.Ordinal) : -1;
            if (prev < 0) prev = Math.Max(0, json.IndexOf("\"assets\"", StringComparison.Ordinal));
            var d = Regex.Match(json.Substring(prev, m.Index - prev), "\"digest\"\\s*:\\s*\"sha256:([0-9a-fA-F]{64})\"");
            return new Offer { Version = ParseVersion(tag), From = m.Groups[1].Value, Notes = Field(json, "body"), Sha256 = d.Success ? d.Groups[1].Value : "" };
        }

        static Version ParseVersion(string s)
        {
            s = s.Trim().TrimStart('v', 'V');
            Version v = new Version(s);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
        }

        static string Field(string json, string name)
        {
            var m = Regex.Match(json, "\"" + name + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (!m.Success) return "";
            return m.Groups[1].Value.Replace("\\r", "").Replace("\\n", "\n").Replace("\\\"", "\"").Replace("\\/", "/").Replace("\\\\", "\\");
        }

        static WebClient Client()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
            var wc = new WebClient();
            wc.Headers[HttpRequestHeader.UserAgent] = "Sovereign-Updater";
            return wc;
        }

        static string Http(string url) { using (var wc = Client()) return wc.DownloadString(url); }

        /// <summary>Copies or downloads the new exe next to our data and makes sure it really is a newer Sovereign.</summary>
        static string Fetch(Offer o, string dir = null)
        {
            dir = dir ?? Work;
            Directory.CreateDirectory(dir);
            foreach (string old in Directory.GetFiles(dir, "Sovereign-*.exe").Concat(Directory.GetFiles(dir, "Lunar-*.exe"))) try { File.Delete(old); } catch { }
            string dst = Path.Combine(dir, "Sovereign-" + Pretty(o.Version) + ".exe");
            string tmp = dst + ".part";
            if (IsRemote(o.From)) { using (var wc = Client()) wc.DownloadFile(o.From, tmp); }
            else File.Copy(o.From, tmp, true);

            if (o.Sha256.Length > 0)
            {
                string got;
                using (var sha = SHA256.Create()) using (var fs = File.OpenRead(tmp)) got = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
                if (!got.Equals(o.Sha256.Trim(), StringComparison.OrdinalIgnoreCase)) { TryDelete(tmp); throw new Exception("the download is damaged (checksum mismatch)"); }
            }
            AssemblyName an;
            try { an = AssemblyName.GetAssemblyName(tmp); }
            catch { TryDelete(tmp); throw new Exception("the download isn't a Sovereign program"); }
            if (!IsOurs(an.Name) || an.Version != o.Version)
            {
                TryDelete(tmp);
                throw new Exception("the download is version " + an.Version + ", expected " + Pretty(o.Version));
            }
            if (File.Exists(dst)) File.Delete(dst);
            File.Move(tmp, dst);
            return dst;
        }

        static void TryDelete(string p) { try { if (File.Exists(p)) File.Delete(p); } catch { } }

        // ------------------------------------------------------------ installing
        /// <summary>Why now would be a bad moment to restart, or null if it's fine.</summary>
        public string BusyReason()
        {
            if (core.Engine.Recording) return "recording";
            if (core.Engine.Saving) return "saving a clip";
            if (core.WindowOpen) return "using Sovereign";
            if (GameInFront()) return "playing";
            return null;
        }

        bool GameInFront()
        {
            var cur = core.Games.Current;
            if (cur != null && !cur.IsDesktop && cur.IsGame) return true;   // Discord, browsers and apps you marked "not a game" don't count
            return FullscreenAppInFront();
        }

        void TryInstall(bool manual)
        {
            string why = BusyReason();
            if (why != null && !manual) return;            // try again on the next tick
            if (why == "recording" || why == "saving a clip")
            {
                Set("Version " + Pretty(Ready) + " is ready. It installs when you stop " + why + ".");
                return;
            }
            bool reopen = why == "using Sovereign" || core.WindowOpen;
            core.RunOnUi(() => Install(reopen));
        }

        /// <summary>Swaps the exe (a running exe can be renamed on Windows), starts the new one and exits.</summary>
        void Install(bool reopen)
        {
            if (Ready == null || readyPath == null || !File.Exists(readyPath)) return;
            string exe = WF.Application.ExecutablePath, old = exe + ".old";
            Set("Installing " + Pretty(Ready) + "…");
            try
            {
                TryDelete(old);
                File.Move(exe, old);
                try { File.Copy(readyPath, exe, true); }
                catch { try { File.Move(old, exe); } catch { } throw; }
            }
            catch (Exception ex)
            {
                Log.Write("Update install failed: " + ex.Message);
                Set("Couldn't install " + Pretty(Ready) + ": " + ex.Message);
                return;
            }
            Log.Write("Installed update " + Pretty(Ready) + ", restarting");
            try { Process.Start(new ProcessStartInfo(exe, (reopen ? "--updated-open " : "--updated ") + Pretty(Current)) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) }); }
            catch (Exception ex)
            {
                Log.Write("Could not start the new version: " + ex.Message);
                try { File.Delete(exe); File.Move(old, exe); } catch { }
                Set("Couldn't start " + Pretty(Ready) + ": " + ex.Message);
                return;
            }
            core.Shutdown();
        }

        /// <summary>Runs in the new version right after an update: tidies up and says what changed.</summary>
        public static string AfterUpdate()
        {
            string old = WF.Application.ExecutablePath + ".old";
            for (int i = 0; i < 20 && File.Exists(old); i++) { TryDelete(old); if (File.Exists(old)) Thread.Sleep(250); }
            string notes = "";
            try { string nf = NotesFile(Current); if (File.Exists(nf)) notes = File.ReadAllText(nf).Trim(); } catch { }
            try { foreach (string f in Directory.GetFiles(Work, "Sovereign-*.exe").Concat(Directory.GetFiles(Work, "Lunar-*.exe"))) TryDelete(f); foreach (string f in Directory.GetFiles(Work, "notes-*.txt")) TryDelete(f); } catch { }
            return notes;
        }

        // ------------------------------------------------------------ fullscreen check
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        struct RECT { public int L, T, R, B; }

        static bool FullscreenAppInFront()
        {
            IntPtr h = GetForegroundWindow();
            if (h == IntPtr.Zero) return false;
            var cls = new StringBuilder(64);
            GetClassName(h, cls, 64);
            string c = cls.ToString();
            if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd") return false;   // the desktop itself
            RECT r;
            if (!GetWindowRect(h, out r)) return false;
            var scr = WF.Screen.FromHandle(h).Bounds;
            return r.L <= scr.Left && r.T <= scr.Top && r.R >= scr.Right && r.B >= scr.Bottom;
        }
    }
}
