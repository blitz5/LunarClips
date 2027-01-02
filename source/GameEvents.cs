using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Sovereign
{
    /// <summary>Something a game said happened to you.</summary>
    class GameEvent
    {
        public DateTime Utc;
        public string Kind;       // kill | death
        public string Text = "";  // what the mark says
        public string Where = ""; // "on Mirage", "as Axe"
        public int Round;         // 0: the game has none
    }

    /// <summary>Kills and deaths from games that tell other programs about them: CS2 and Dota 2 send them to an address on this
    /// PC (Valve's Game State Integration), League of Legends answers on one (Riot's Live Client Data). Nothing reads the
    /// game's memory or screen, and nothing leaves this PC.</summary>
    static class GameEvents
    {
        static readonly object gate = new object();
        static readonly List<GameEvent> all = new List<GameEvent>();
        public static event Action<GameEvent> Happened;

        public static void Add(GameEvent e)
        {
            lock (gate)
            {
                all.Add(e);
                if (all.Count > 5000) all.RemoveRange(0, 1000);
            }
            var h = Happened; if (h != null) h(e);
        }
        public static void Clear() { lock (gate) all.Clear(); }
        public static List<GameEvent> Between(DateTime from, DateTime to) { lock (gate) return all.Where(e => e.Utc >= from && e.Utc <= to).OrderBy(e => e.Utc).ToList(); }

        static readonly string[] Many = { "", "Kill", "Double kill", "Triple kill", "Quadra kill", "Pentakill" };

        /// <summary>What to call a clip: its best run of kills without dying ("3 kills on Mirage"), or "" without any.</summary>
        public static string Title(IEnumerable<GameEvent> events)
        {
            var best = new List<GameEvent>(); var run = new List<GameEvent>();
            foreach (var e in events)
            {
                if (e.Kind == "death") { run = new List<GameEvent>(); continue; }
                if (e.Kind != "kill") continue;
                var last = run.Count > 0 ? run[run.Count - 1] : null;
                // in a game with rounds a run is a round; in others the next kill comes within 20 seconds
                if (last != null && (last.Where != e.Where || (e.Round > 0 ? e.Round != last.Round : (e.Utc - last.Utc).TotalSeconds > 20))) run = new List<GameEvent>();
                run.Add(e);
                if (run.Count >= best.Count) best = run;
            }
            if (best.Count == 0) return "";
            int n = best.Count;
            string what = best[0].Round > 0 && n == 5 ? "Ace" : n == 1 ? (best[0].Text != "" ? best[0].Text : "Kill") : best[0].Where == "" && n < Many.Length ? Many[n] : n + " kills";
            return (what + " " + best[0].Where).Trim();
        }

        /// <summary>Puts what happened during a clip on it: marks, and a title.</summary>
        public static string Mark(string path, DateTime from, double seconds)
        {
            var l = Between(from, from.AddSeconds(seconds));
            if (l.Count == 0) return "";
            string title = Title(l);
            ClipNotes.Change(path, n =>
            {
                n.Title = title;
                n.Marks.AddRange(l.Select(e => new ClipMark { T = Math.Round((e.Utc - from).TotalSeconds, 2), Text = e.Text, Kind = e.Kind }));
            });
            return title;
        }

        static object At(object o, string path)
        {
            foreach (string k in path.Split('.')) { var d = o as Dictionary<string, object>; if (d == null || !d.TryGetValue(k, out o)) return null; }
            return o;
        }
        static string Str(object o, string path) { return At(o, path) as string ?? ""; }
        static int Num(object o, string path, int none) { object v = At(o, path); return v is int ? (int)v : v is decimal ? (int)(decimal)v : v is double ? (int)(double)v : none; }
        static object Json(string s) { return new JavaScriptSerializer { MaxJsonLength = 4 << 20, RecursionLimit = 60 }.DeserializeObject(s); }

        // ------------------------------------------------------------ CS2 and Dota 2
        class Count { public string Match = ""; public int Kills = -1, Deaths = -1, Heads; }
        static readonly Count cs = new Count(), dota = new Count();

        internal static string MapName(string m)
        {
            m = Regex.Replace(m.Substring(m.LastIndexOf('/') + 1), "^(de|cs|ar|gd|dz)_", "");
            m = Regex.Replace(m.Replace('_', ' '), @"(?<=[a-z])(?=\d)", " ").Trim();
            return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(m);
        }

        /// <summary>One post from the game. False when it isn't one of ours.</summary>
        public static bool Post(string json, string token, DateTime now)
        {
            object o;
            try { o = Json(json); } catch { return false; }
            if (token == "" || Str(o, "auth.token") != token) return false;
            int app = Num(o, "provider.appid", 0);
            if (app != 730 && app != 570) return true;
            var c = app == 730 ? cs : dota;
            lock (c)
            {
                string me = Str(o, "provider.steamid"), who = Str(o, "player.steamid");
                if (app == 730 && (me == "" || who != me)) return true;       // watching someone else, or in the menu
                string pre = app == 730 ? "player.match_stats." : "player.";
                int kills = Num(o, pre + "kills", -1), deaths = Num(o, pre + "deaths", -1), heads = Num(o, "player.state.round_killhs", 0);
                if (kills < 0 || deaths < 0) return true;
                string match = app == 730 ? Str(o, "map.name") + "|" + Str(o, "map.mode") : Str(o, "map.matchid");
                bool count = c.Match == match && c.Kills >= 0 && kills >= c.Kills && deaths >= c.Deaths && Str(o, "map.phase") != "warmup";
                if (count)
                {
                    string where = app == 730 ? "on " + MapName(Str(o, "map.name")) : Str(o, "hero.name") == "" ? "" : "as " + CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Str(o, "hero.name").Replace("npc_dota_hero_", "").Replace('_', ' '));
                    int round = app == 730 ? Num(o, "map.round", 0) + 1 : 0;
                    int hs = Math.Max(0, heads - (heads < c.Heads ? 0 : c.Heads));
                    for (int i = c.Kills; i < kills; i++) Add(new GameEvent { Utc = now, Kind = "kill", Text = hs-- > 0 ? "Headshot" : "Kill", Where = where, Round = round });
                    if (deaths > c.Deaths) Add(new GameEvent { Utc = now, Kind = "death", Text = "Death", Where = where, Round = round });
                }
                c.Match = match; c.Kills = kills; c.Deaths = deaths; c.Heads = heads;
            }
            return true;
        }
        internal static void Forget() { foreach (var c in new[] { cs, dota }) lock (c) { c.Match = ""; c.Kills = c.Deaths = -1; c.Heads = 0; } }

        // ------------------------------------------------------------ League of Legends
        /// <summary>One look at a match. The game says when each thing happened, so it can be asked any time later.</summary>
        internal class League
        {
            string me = "";
            readonly HashSet<int> seen = new HashSet<int>();
            double lastTime;

            public static string Short(string name) { int i = name.LastIndexOf('#'); return (i > 0 ? name.Substring(0, i) : name).Trim(); }

            public void Look(Func<string, string> ask)
            {
                if (me == "") me = Short((Json(ask("activeplayername")) as string) ?? "");
                if (me == "") return;
                double time = Convert.ToDouble(At(Json(ask("gamestats")), "gameTime") ?? 0.0, CultureInfo.InvariantCulture);
                DateTime now = DateTime.UtcNow;
                if (time < lastTime - 5) { seen.Clear(); me = ""; lastTime = 0; return; }       // another match
                lastTime = time;
                var list = At(Json(ask("eventdata")), "Events") as IEnumerable;
                if (list == null || time <= 0) return;
                foreach (object e in list)
                {
                    if (!seen.Add(Num(e, "EventID", -1)) || Str(e, "EventName") != "ChampionKill") continue;
                    bool kill = Same(Str(e, "KillerName")), death = Same(Str(e, "VictimName"));
                    if (!kill && !death) continue;
                    double at = Convert.ToDouble(At(e, "EventTime") ?? 0.0, CultureInfo.InvariantCulture);
                    Add(new GameEvent { Utc = now.AddSeconds(at - time), Kind = kill ? "kill" : "death", Text = kill ? "Kill" : "Death" });
                }
            }
            bool Same(string n) { return n != "" && string.Equals(Short(n), me, StringComparison.OrdinalIgnoreCase); }
        }

        internal static string LeagueUrl = "https://127.0.0.1:2999/liveclientdata/";
        internal static string Ask(string what)
        {
            var r = (HttpWebRequest)WebRequest.Create(LeagueUrl + what);
            r.Proxy = null; r.Timeout = r.ReadWriteTimeout = 2000; r.KeepAlive = false; r.AllowAutoRedirect = false;
            // Riot signs this address itself; it's on this PC and nowhere else
            if (r.RequestUri.IsLoopback) r.ServerCertificateValidationCallback = (s, c, ch, e) => true;
            using (var a = r.GetResponse()) using (var sr = new StreamReader(a.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
        }

        // ------------------------------------------------------------ on and off
        public const int Port = 47651;
        static LocalServer server;
        static Thread poller;
        static volatile bool on;
        public static string Trouble = "";
        public static DateTime LastPost = DateTime.MinValue;

        public static void Apply(AppSettings s)
        {
            bool want = s.GameMarks && s.GameToken != "";
            if (want == on) return;
            on = want;
            if (!want) { if (server != null) server.Dispose(); server = null; Forget(); Trouble = ""; return; }
            Trouble = "";
            string token = s.GameToken;
            try { server = new LocalServer(Port, body => { bool ok = Post(body, token, DateTime.UtcNow); if (ok) LastPost = DateTime.UtcNow; return ok; }); }
            catch (SocketException ex) { Trouble = "Another program uses the address CS2 and Dota 2 would send to (port " + Port + ")."; Log.Write("Kill marks: " + ex.Message); }
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
            if (poller != null && poller.IsAlive) return;
            poller = new Thread(Poll) { IsBackground = true, Name = "League of Legends", Priority = ThreadPriority.BelowNormal };
            poller.Start();
        }

        static void Poll()
        {
            League game = null;
            while (on)
            {
                bool open = false;
                foreach (var p in Process.GetProcessesByName("League of Legends")) { open = true; p.Dispose(); }
                if (!open) { game = null; for (int i = 0; i < 20 && on; i++) Thread.Sleep(200); continue; }
                if (game == null) game = new League();
                try { game.Look(Ask); } catch { }      // still loading: it doesn't answer yet
                Thread.Sleep(1000);
            }
        }

        // ------------------------------------------------------------ the file that makes CS2 and Dota 2 send
        public const string CfgName = "gamestate_integration_sovereign.cfg", OldCfg = "gamestate_integration_lunar.cfg";
        /// <summary>Is our file in this folder? One from before the new name works just as well.</summary>
        internal static bool HasCfg(string folder) { return File.Exists(Path.Combine(folder, CfgName)) || File.Exists(Path.Combine(folder, OldCfg)); }

        internal static List<string> SteamLibraries()
        {
            var l = new List<string>();
            try
            {
                string steam = null;
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")) if (k != null) steam = k.GetValue("SteamPath") as string;
                if (string.IsNullOrEmpty(steam)) return l;
                l.Add(steam.Replace('/', '\\'));
                string vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
                if (File.Exists(vdf)) foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"((?:[^\"\\\\]|\\\\.)+)\"")) l.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            }
            catch (Exception ex) { Log.Write("Steam: " + ex.Message); }
            return l.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The settings folder of a game that's installed, or null. Dota's own subfolder may not exist yet.</summary>
        internal static string CfgFolder(IEnumerable<string> libraries, bool dota2)
        {
            foreach (string lib in libraries)
            {
                string cfg = Path.Combine(lib, dota2 ? @"steamapps\common\dota 2 beta\game\dota\cfg" : @"steamapps\common\Counter-Strike Global Offensive\game\csgo\cfg");
                if (Directory.Exists(cfg)) return dota2 ? Path.Combine(cfg, "gamestate_integration") : cfg;
            }
            return null;
        }

        internal static string CfgText(string token)
        {
            return "\"Sovereign\"\r\n{\r\n\t\"uri\"\t\t\"http://127.0.0.1:" + Port + "\"\r\n\t\"timeout\"\t\"2.0\"\r\n\t\"buffer\"\t\"0.1\"\r\n\t\"throttle\"\t\"0.1\"\r\n\t\"heartbeat\"\t\"30.0\"\r\n" +
                "\t\"auth\"\r\n\t{\r\n\t\t\"token\"\t\"" + token + "\"\r\n\t}\r\n\t\"data\"\r\n\t{\r\n\t\t\"provider\"\t\"1\"\r\n\t\t\"map\"\t\"1\"\r\n\t\t\"player\"\t\"1\"\r\n\t\t\"player_id\"\t\"1\"\r\n\t\t\"player_state\"\t\"1\"\r\n\t\t\"player_match_stats\"\t\"1\"\r\n\t\t\"hero\"\t\"1\"\r\n\t}\r\n}\r\n";
        }

        /// <summary>Puts the file in (or takes it out). Only ever touches Sovereign's own file. "" when it's done.</summary>
        internal static string SetUp(string folder, string token, bool install)
        {
            string f = Path.Combine(folder, CfgName);
            try
            {
                if (install) { Directory.CreateDirectory(folder); string t = CfgText(token); if (!File.Exists(f) || File.ReadAllText(f) != t) File.WriteAllText(f, t); }
                else if (File.Exists(f)) File.Delete(f);
                string was = Path.Combine(folder, OldCfg);
                if (File.Exists(was)) File.Delete(was);
                return "";
            }
            catch (Exception ex) { Log.Write("Kill marks, " + folder + ": " + ex.Message); return ex.Message; }
        }
    }

    /// <summary>Takes posts from games on this PC, and only from this PC.</summary>
    class LocalServer : IDisposable
    {
        readonly TcpListener listener;
        readonly Func<string, bool> post;
        internal Func<string, string> Get = null;        // the self-test plays a game that is asked
        internal Func<Stream, Stream> Wrap = null;
        volatile bool closed;
        int busy;

        public LocalServer(int port, Func<string, bool> post)
        {
            this.post = post;
            listener = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
            listener.Start(16);
            new Thread(Run) { IsBackground = true, Name = "Game events" }.Start();
        }
        public int Port { get { return ((IPEndPoint)listener.LocalEndpoint).Port; } }

        void Run()
        {
            while (!closed)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); } catch { if (closed) return; Thread.Sleep(200); continue; }
                if (Interlocked.Increment(ref busy) > 8) { Interlocked.Decrement(ref busy); c.Close(); continue; }
                ThreadPool.QueueUserWorkItem(_ => { try { One(c); } catch { } finally { c.Close(); Interlocked.Decrement(ref busy); } });
            }
        }

        void One(TcpClient c)
        {
            c.ReceiveTimeout = c.SendTimeout = 3000;
            Stream s = c.GetStream();
            if (Wrap != null) s = Wrap(s);
            var head = new List<byte>();
            while (true)
            {
                int b = s.ReadByte();
                if (b < 0 || head.Count > 16384) return;
                head.Add((byte)b);
                int n = head.Count;
                if (n >= 4 && head[n - 1] == 10 && head[n - 2] == 13 && head[n - 3] == 10 && head[n - 4] == 13) break;
            }
            string h = Encoding.ASCII.GetString(head.ToArray()), answer = "";
            bool ok = false;
            var len = Regex.Match(h, @"^Content-Length:\s*(\d{1,7})\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline);
            // a web page can make a browser post here too, and browsers always say where from
            if (h.StartsWith("POST ", StringComparison.Ordinal) && len.Success && !Regex.IsMatch(h, @"^Origin:", RegexOptions.IgnoreCase | RegexOptions.Multiline))
            {
                int n = int.Parse(len.Groups[1].Value, CultureInfo.InvariantCulture);
                if (n > 1 << 20) return;
                var body = new byte[n];
                for (int at = 0; at < n; ) { int k = s.Read(body, at, n - at); if (k <= 0) return; at += k; }
                ok = post != null && post(Encoding.UTF8.GetString(body));
            }
            else if (Get != null && h.StartsWith("GET ", StringComparison.Ordinal)) { answer = Get(h.Split(' ')[1]); ok = answer != null; }
            byte[] a = Encoding.UTF8.GetBytes(answer ?? "");
            byte[] r = Encoding.ASCII.GetBytes((ok ? "HTTP/1.1 200 OK" : "HTTP/1.1 403 Forbidden") + "\r\nContent-Type: application/json\r\nContent-Length: " + a.Length + "\r\nConnection: close\r\n\r\n");
            s.Write(r, 0, r.Length); s.Write(a, 0, a.Length); s.Flush();
        }

        public void Dispose() { closed = true; try { listener.Stop(); } catch { } }
    }

    partial class MainWindow
    {
        void KillSection(StackPanel body)
        {
            var S = core.S;
            body.Children.Add(UI.Row("Mark kills and deaths", "CS2, Dota 2 and League of Legends. Puts a small file in CS2's and Dota 2's settings folders.",
                UI.Toggle(S.GameMarks, v => { SetGameMarks(v); Reload(); })));
            if (!S.GameMarks) return;
            var libs = GameEvents.SteamLibraries();
            string a = GameEvents.CfgFolder(libs, false), b = GameEvents.CfgFolder(libs, true);
            Func<string, string> file = f => GameEvents.HasCfg(f) ? "Ready. If the game is open now, restart it once." : "Sovereign couldn't put its file in " + f + ".";
            Action<string, string> row = (n, t) => body.Children.Add(UI.Row(n, t, new TextBlock()));
            row("CS2", a == null ? "Not found in your Steam games." : file(a));
            row("Dota 2", b == null ? "Not found in your Steam games." : file(b) + " Also add  -gamestateintegration  to its launch options in Steam (right-click the game, Properties).");
            row("League of Legends", "Nothing to set up.");
            if (GameEvents.Trouble != "") row("It isn't working", GameEvents.Trouble);
        }

        void SetGameMarks(bool on)
        {
            var S = core.S;
            if (on && S.GameToken == "") S.GameToken = Guid.NewGuid().ToString("N");
            S.GameMarks = on;
            var libs = GameEvents.SteamLibraries();
            foreach (bool dota in new[] { false, true })
            {
                string f = GameEvents.CfgFolder(libs, dota);
                if (f != null) GameEvents.SetUp(f, S.GameToken, on);
            }
            GameEvents.Apply(S);
            Changed();
        }
    }
}
