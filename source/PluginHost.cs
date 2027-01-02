using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Threading;

namespace Sovereign
{
    /// <summary>
    /// Plugins are other people's programs, and some of them crash or hang. So they never run inside Sovereign: a second,
    /// windowless copy of it ("--plugin-host") reads their names and works out the graph, and every open plugin panel is a
    /// copy of its own ("--plugin-panel", see PluginPanel.cs). The two talk in lines of text over stdin and stdout.
    /// </summary>
    static class PluginHost
    {
        /// <summary>Tests and pictures: no helper and no plugins, unless they ask for it.</summary>
        internal static bool Live;
        internal static bool Off { get { return AppSettings.SaveTo != null && !Live; } }
        internal const int Rest = 180000;                                // ms: the helper leaves after doing nothing this long
        internal static int Patience = 30000;                            // ms: a plugin that takes longer hangs

        class Job
        {
            public int Id, Tries;
            public string Path, Key;
            public Action<string, string> Named;
            public ApoAsk Ask;
            public Action<ApoAnswer> Drawn;
        }
        static readonly object gate = new object();
        static readonly List<Job> jobs = new List<Job>();
        static readonly Dictionary<string, string[]> names = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> bad = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static Process helper;
        static StreamWriter to;
        static System.Threading.Timer rest;
        static int last, busyId;
        static string busyPath;
        static bool bye, read;
        internal static int Started;                                     // tests: how many helpers there have been

        // ------------------------------------------------------------ Sovereign's side
        /// <summary>The name a plugin gives itself, or what's wrong with the file. Comes back on any thread.</summary>
        public static void Name(string path, Action<string, string> done)
        {
            if (Off) return;
            string key;
            try { var f = new FileInfo(path); key = path + "|" + f.LastWriteTimeUtc.Ticks + "|" + f.Length; }
            catch (Exception) { done(null, Vst.Missing); return; }
            string[] known;
            lock (gate)
            {
                Remembered();
                if (!names.TryGetValue(key, out known)) Add(new Job { Path = path, Key = key, Named = done });
            }
            if (known != null) done(known[0], known[1] == "" ? null : known[1]);
        }

        /// <summary>What a set does to the sound. Only the newest question gets its answer.</summary>
        public static void Curve(ApoAsk ask, Action<ApoAnswer> done)
        {
            if (Off) return;
            lock (gate)
            {
                jobs.RemoveAll(j => j.Ask != null);
                Add(new Job { Ask = ask, Drawn = done });
            }
        }
        /// <summary>A plugin that crashed gets another chance (its panel is being opened).</summary>
        public static void Forgive(string path)
        {
            lock (gate)
            {
                bad.Remove(path);
                foreach (string k in names.Keys.Where(k => k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase) && names[k][1] == Vst.Crashed).ToList()) names.Remove(k);
            }
        }
        /// <summary>Ends the helper (the page is closed for good).</summary>
        public static void Stop()
        {
            lock (gate)
            {
                jobs.Clear();
                var p = helper;
                helper = null; to = null;
                if (p != null) try { p.Kill(); } catch { }
            }
        }

        static void Add(Job j) { j.Id = ++last; jobs.Add(j); Send(j); }
        static void Send(Job j)
        {
            if (helper == null && !Start()) return;
            try
            {
                to.WriteLine(j.Ask == null ? Wire.Line("name", j.Id, j.Path) : Wire.Line(new object[] { "curve", j.Id }.Concat(Wire.Of(j.Ask, bad)).ToArray()));
                to.Flush();
            }
            catch (IOException) { }                                     // it's just gone: Gone() sends everything again
        }

        internal static ProcessStartInfo Helper(string what)
        {
            return new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, what + " " + Patience) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = Wire.Utf, WorkingDirectory = Path.GetTempPath() };
        }
        static bool Start()
        {
            try
            {
                var p = Process.Start(Helper("--plugin-host"));
                helper = p;
                to = new StreamWriter(p.StandardInput.BaseStream, Wire.Utf);
                busyId = 0; bye = false; Started++;
                var t = new Thread(() =>
                {
                    try { string line; while ((line = p.StandardOutput.ReadLine()) != null) Got(p, Wire.Fields(line)); } catch (Exception ex) { Log.Write("Plugin helper: " + ex.Message); }
                    Gone(p);
                }) { IsBackground = true, Name = "Plugin helper" };
                t.Start();
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("The plugin helper didn't start: " + ex.Message);
                var all = jobs.ToList();
                jobs.Clear();
                ThreadPool.QueueUserWorkItem(o => { foreach (var j in all) Fail(j); });
                return false;
            }
        }
        static void Fail(Job j) { if (j.Ask == null) j.Named(null, Vst.NotLoaded); else j.Drawn(new ApoAnswer { Wrong = "The graph couldn't be worked out." }); }

        static void Got(Process p, string[] f)
        {
            Job j = null;
            lock (gate)
            {
                if (p != helper || f.Length == 0) return;
                int id = 0;
                if (f.Length > 1) int.TryParse(f[1], out id);
                switch (f[0])
                {
                    case "busy": busyId = id; busyPath = f[2]; return;
                    case "free": busyId = 0; return;
                    case "bye": bye = true; return;
                    case "name": case "curve": break;
                    default: return;
                }
                busyId = 0;
                j = jobs.FirstOrDefault(x => x.Id == id);
                if (j == null) return;
                jobs.Remove(j);
                if (j.Ask == null) Known(j.Key, f[2], f[3]);
                if (jobs.Count == 0) Doze();
            }
            if (j.Ask == null) j.Named(f[2], f[3] == "" ? null : f[3]); else j.Drawn(Wire.Answer(f));
        }

        static void Doze()
        {
            if (rest == null) rest = new System.Threading.Timer(o => { lock (gate) if (jobs.Count == 0 && helper != null) { var p = helper; helper = null; to = null; try { p.Kill(); } catch { } } });
            rest.Change(Rest, Timeout.Infinite);
        }

        /// <summary>It ended by itself: whatever it was busy with is to blame, and the rest is asked again.</summary>
        static void Gone(Process p)
        {
            var failed = new List<Job>(); Job named = null;
            lock (gate)
            {
                p.Dispose();
                if (p != helper) return;
                helper = null; to = null;
                if (busyId != 0)
                {
                    Log.Write("A plugin crashed or hung in the helper: " + Path.GetFileName(busyPath));
                    bad.Add(busyPath);
                    named = jobs.FirstOrDefault(j => j.Id == busyId && j.Ask == null);
                    if (named != null) { jobs.Remove(named); names[named.Key] = new[] { "", Vst.Crashed }; }
                }
                else if (!bye) foreach (var j in jobs) j.Tries++;
                foreach (var j in jobs.Where(j => j.Tries > 2).ToList()) { jobs.Remove(j); failed.Add(j); }
                busyId = 0;
                foreach (var j in jobs.ToList()) { Send(j); if (helper == null) break; }
            }
            if (named != null) named.Named(null, Vst.Crashed);
            foreach (var j in failed) Fail(j);
        }

        // ---- names it has read before, so the page doesn't load every plugin again
        static string Book { get { return AppSettings.SaveTo != null ? null : Path.Combine(Paths.Local, "plugin-names.txt"); } }
        static void Remembered()
        {
            if (read) return;
            read = true;
            try
            {
                if (Book == null || !File.Exists(Book)) return;
                foreach (string line in File.ReadAllLines(Book)) { var f = Wire.Fields(line); if (f.Length == 3) names[f[0]] = new[] { f[1], f[2] }; }
            }
            catch (Exception) { }
        }
        static void Known(string key, string title, string wrong)
        {
            names[key] = new[] { title, wrong };
            if (Book == null || wrong == Vst.Crashed || wrong == Vst.NotLoaded) return;
            try { Directory.CreateDirectory(Path.GetDirectoryName(Book)); File.AppendAllText(Book, Wire.Line(key, title, wrong) + "\r\n"); } catch (Exception) { }
        }

        // ------------------------------------------------------------ the helper's side
        static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        static long since;                                               // when the plugin at work was called; 0: none is
        static int newest;

        /// <summary>The whole life of the helper process.</summary>
        public static void Serve()
        {
            var input = Wire.Open();
            var args = Environment.GetCommandLineArgs();
            if (args.Length > 2) int.TryParse(args[2], out Patience);
            try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
            var d = Dispatcher.CurrentDispatcher;                        // plugins expect a thread with a message loop, always the same one
            d.UnhandledException += (s, e) => { e.Handled = true; Log.Write("Plugin helper: " + e.Exception); Wire.Say("bye"); Wire.Die(); };
            new Thread(() =>
            {
                string line;
                try
                {
                    while ((line = input.ReadLine()) != null)
                    {
                        var f = Wire.Fields(line);
                        if (f[0] == "curve") { newest = int.Parse(f[1]); d.BeginInvoke(DispatcherPriority.Normal, new Action(() => Draw(f))); }
                        else if (f[0] == "name") d.BeginInvoke(DispatcherPriority.Background, new Action(() => Look(f)));
                    }
                }
                catch (Exception) { }
                Wire.Die();                                              // Sovereign is gone
            }) { IsBackground = true }.Start();
            new Thread(() =>
            {
                for (; ; )
                {
                    Thread.Sleep(500);
                    long t = Interlocked.Read(ref since);
                    if (t != 0 && clock.ElapsedMilliseconds - t > Patience) Wire.Die();
                }
            }) { IsBackground = true }.Start();
            Dispatcher.Run();
        }
        static void Busy(int id, string path, bool tell)
        {
            Interlocked.Exchange(ref since, path == null ? 0 : Math.Max(1, clock.ElapsedMilliseconds));
            if (tell) Wire.Say(path == null ? "free" : "busy", id, path ?? "");
        }
        static void Done(params object[] f)
        {
            Interlocked.Exchange(ref since, 0);
            Wire.Say(f);
            if (Vst.Hurt) { Wire.Say("bye"); Wire.Die(); }
        }
        static void Look(string[] f)
        {
            string wrong, title = "";
            Busy(int.Parse(f[1]), f[2], true);
            using (var v = Vst.Open(f[2], 1, out wrong)) if (v != null) title = v.Name;
            Done("name", f[1], title, wrong ?? "");
        }
        static void Draw(string[] f)
        {
            int id = int.Parse(f[1]);
            if (id != newest) return;
            var q = Wire.Ask(f);
            q.Busy = (path, tell) => Busy(id, path, tell);
            q.Stop = () => id != newest;
            ApoAnswer a;
            try { a = ApoCurve.Of(q); }
            catch (Exception ex) { Log.Write("Graph: " + ex); a = new ApoAnswer { Wrong = "The graph couldn't be worked out." }; }
            if (a == null) { Interlocked.Exchange(ref since, 0); if (Vst.Hurt) { Wire.Say("bye"); Wire.Die(); } return; }
            Done(new object[] { "curve", id }.Concat(Wire.Of(a)).ToArray());
        }
    }

    /// <summary>The lines the helper processes and Sovereign send each other: fields with tabs between them.</summary>
    static class Wire
    {
        [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);
        [DllImport("kernel32.dll")] static extern bool SetStdHandle(int which, IntPtr handle);

        public static readonly Encoding Utf = new UTF8Encoding(false);
        static StreamWriter to;

        /// <summary>A helper's start: no Windows crash boxes, and what a plugin prints goes nowhere instead of in between the lines.</summary>
        public static StreamReader Open()
        {
            SetErrorMode(0x8003);
            var input = new StreamReader(Console.OpenStandardInput(), Utf);
            to = new StreamWriter(Console.OpenStandardOutput(), Utf);
            foreach (int i in new[] { -10, -11, -12 }) SetStdHandle(i, IntPtr.Zero);
            return input;
        }
        public static void Say(params object[] f) { lock (Utf) try { to.WriteLine(Line(f)); to.Flush(); } catch (IOException) { Die(); } }
        public static void Die() { Process.GetCurrentProcess().Kill(); Thread.Sleep(Timeout.Infinite); }      // no goodbyes: a plugin could hang in them

        public static string Line(params object[] f) { return string.Join("\t", f.Select(o => Convert.ToString(o, CultureInfo.InvariantCulture).Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n"))); }
        public static string[] Fields(string line)
        {
            var l = new List<string>(); var b = new StringBuilder();
            for (int i = 0; i < line.Length; i++)
                if (line[i] == '\t') { l.Add(b.ToString()); b.Clear(); }
                else if (line[i] == '\\' && i + 1 < line.Length) { char c = line[++i]; b.Append(c == 't' ? '\t' : c == 'r' ? '\r' : c == 'n' ? '\n' : c); }
                else b.Append(line[i]);
            l.Add(b.ToString());
            return l.ToArray();
        }

        static string D(double v) { return v.ToString("R", CultureInfo.InvariantCulture); }
        static double D(string s) { return double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture); }

        public static IEnumerable<object> Of(ApoAsk q, IEnumerable<string> skip)
        {
            return new object[] { q.File, q.Plugins, q.Channel, q.Frames, string.Join(" ", q.Channels), q.Device.Guid, q.Device.Connection, q.Device.Name, q.Device.Capture ? 1 : 0, q.Device.Rate, q.Volume == null ? "" : D(q.Volume.Value) }.Concat(skip);
        }
        public static ApoAsk Ask(string[] f)
        {
            return new ApoAsk
            {
                File = f[2], Plugins = f[3], Channel = f[4], Frames = int.Parse(f[5]), Channels = f[6].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList(),
                Device = new ApoDevice { Guid = f[7], Connection = f[8], Name = f[9], Capture = f[10] == "1", Rate = int.Parse(f[11]) }, Volume = f[12] == "" ? (double?)null : D(f[12]), Skip = f.Skip(13).ToList()
            };
        }
        public static IEnumerable<object> Of(ApoAnswer a)
        {
            var b = new byte[a.Gain == null ? 0 : a.Gain.Length * 4];
            if (a.Gain != null) Buffer.BlockCopy(a.Gain, 0, b, 0, b.Length);
            return new object[] { a.Wrong ?? "", a.Rate, D(a.Peak), D(a.Late), D(a.Init), D(a.Cpu), Convert.ToBase64String(b) }.Concat(a.Left);
        }
        public static ApoAnswer Answer(string[] f)
        {
            var b = Convert.FromBase64String(f[8]);
            var a = new ApoAnswer { Wrong = f[2] == "" ? null : f[2], Rate = int.Parse(f[3]), Peak = D(f[4]), Late = D(f[5]), Init = D(f[6]), Cpu = D(f[7]), Gain = new float[b.Length / 4], Left = f.Skip(9).ToList() };
            Buffer.BlockCopy(b, 0, a.Gain, 0, b.Length);
            return a;
        }
    }
}
