using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;

namespace Sovereign
{
    /// <summary>
    /// One running VST 2 plugin (a 64-bit .dll someone else made). It's only ever used in Sovereign's helper processes
    /// (see PluginHost.cs): a plugin that hangs or crashes takes the helper with it, never Sovereign itself.
    /// </summary>
    sealed class Vst : IDisposable
    {
        internal delegate IntPtr HostCall(IntPtr effect, int op, int index, IntPtr value, IntPtr data, float opt);
        delegate IntPtr Entry(IntPtr host);
        internal delegate IntPtr Dispatch(IntPtr effect, int op, int index, IntPtr value, IntPtr data, float opt);
        internal delegate void Work(IntPtr effect, IntPtr ins, IntPtr outs, int frames);
        internal delegate void SetKnob(IntPtr effect, int index, float value);
        internal delegate float GetKnob(IntPtr effect, int index);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryW(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] static extern IntPtr GetProcAddress(IntPtr module, string name);

        // what it's asked to do (the numbers are fixed by the format)
        const int Open_ = 0, Close_ = 1, KnobName = 8, Rate_ = 10, Block = 11, Mains = 12, EditRect = 13, EditOpen = 14, EditClose = 15, EditIdle = 19, GetChunk = 23, SetChunk = 24, EffectName = 45, Start_ = 71, Stop_ = 72;
        const int Magic = 0x56737450;                     // 'VstP'

        public const string NoFile = "No file selected.", Missing = "File not found.", NotLoaded = "Library could not be loaded.", NoEntry = "Library does not contain needed functions.",
            Wrong64 = "Library has the wrong architecture. Only 64-bit libraries are supported.", Crashed = "Plugin crashed during initialization.";

        /// <summary>A plugin did something so wrong that this process can't be trusted any more.</summary>
        public static bool Hurt;

        static readonly Dictionary<string, Entry> files = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<IntPtr, Vst> running = new Dictionary<IntPtr, Vst>();
        static readonly HostCall host = Host;             // kept for good: plugins hold on to it
        static readonly IntPtr hostAt = Marshal.GetFunctionPointerForDelegate(host);
        static Vst starting;

        IntPtr at;
        Dispatch dispatch; Work replace, add; SetKnob set; GetKnob get;
        readonly int level;                               // 1: in a window, 2: working on sound
        float rate = 48000;
        bool on, shown;
        public int Used;                                  // how many channels there's something on
        public Action<int, int> Sized;                    // the plugin wants its window this big
        public Action Turned;                             // a knob moved

        Vst(int level) { this.level = level; }

        int Int(int offset) { return Marshal.ReadInt32(at, offset); }
        T Call<T>(int offset) where T : class { IntPtr p = Marshal.ReadIntPtr(at, offset); return p == IntPtr.Zero ? null : (T)(object)Marshal.GetDelegateForFunctionPointer(p, typeof(T)); }
        IntPtr Do(int op, int index = 0, long value = 0, IntPtr data = default(IntPtr), float opt = 0) { return dispatch(at, op, index, new IntPtr(value), data, opt); }

        public int Ins { get { return Math.Max(0, Int(48)); } }
        public int Outs { get { return Math.Max(0, Int(52)); } }
        int Knobs { get { return Math.Max(0, Int(44)); } }
        bool Replaces { get { return (Int(56) & 16) != 0 && replace != null; } }
        public bool Chunks { get { return (Int(56) & 32) != 0; } }

        /// <summary>Starts a plugin. Returns null and what's wrong when it can't.</summary>
        [HandleProcessCorruptedStateExceptions, SecurityCritical]
        public static Vst Open(string path, int level, out string wrong)
        {
            Entry entry;
            wrong = Load(path, out entry);
            if (wrong != null) return null;
            var v = new Vst(level);
            try
            {
                starting = v;
                v.at = entry(hostAt);
                if (v.at == IntPtr.Zero || v.Int(0) != Magic) { wrong = Crashed; return null; }
                lock (running) running[v.at] = v;
                v.dispatch = v.Call<Dispatch>(8); v.add = v.Call<Work>(16); v.set = v.Call<SetKnob>(24); v.get = v.Call<GetKnob>(32); v.replace = v.Call<Work>(120);
                v.Do(Open_);
                v.Used = Math.Max(v.Ins, v.Outs);
                return v;
            }
            catch (Exception ex) { Note(ex); wrong = Crashed; return null; }
            finally { starting = null; }
        }

        internal static Exception Why;                    // what went wrong last, for the tests
        static void Note(Exception ex) { Why = ex; if (ex is AccessViolationException || ex is SEHException) Hurt = true; }

        [HandleProcessCorruptedStateExceptions, SecurityCritical]
        static string Load(string path, out Entry entry)
        {
            if (files.TryGetValue(path, out entry)) return null;
            if (string.IsNullOrEmpty(path)) return NoFile;
            if (!File.Exists(path)) return Missing;
            try
            {
                int kind = Machine(path);
                if (kind != 0 && kind != 0x8664) return Wrong64;
                IntPtr m = LoadLibraryW(path);
                if (m == IntPtr.Zero) return NotLoaded;
                IntPtr p = GetProcAddress(m, "VSTPluginMain");
                if (p == IntPtr.Zero) p = GetProcAddress(m, "main");
                if (p == IntPtr.Zero) return NoEntry;
                files[path] = entry = (Entry)Marshal.GetDelegateForFunctionPointer(p, typeof(Entry));
                return null;
            }
            catch (Exception ex) { Note(ex); return NotLoaded; }
        }

        /// <summary>Which kind of processor a .dll is for; 0 when that can't be told.</summary>
        internal static int Machine(string path)
        {
            try
            {
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new BinaryReader(f))
                {
                    if (f.Length < 0x40 || r.ReadUInt16() != 0x5A4D) return 0;
                    f.Position = 0x3C;
                    int pe = r.ReadInt32();
                    if (pe < 0 || pe + 6 > f.Length) return 0;
                    f.Position = pe;
                    return r.ReadUInt32() == 0x4550 ? r.ReadUInt16() : 0;
                }
            }
            catch (IOException) { return 0; }
        }

        static string Text(IntPtr p)
        {
            int n = 0;
            while (n < 255 && Marshal.ReadByte(p, n) != 0) n++;
            var b = new byte[n];
            Marshal.Copy(p, b, 0, n);
            return Encoding.UTF8.GetString(b);
        }
        string Ask(int op, int index)
        {
            IntPtr p = Marshal.AllocHGlobal(1024);
            try
            {
                Marshal.Copy(new byte[1024], 0, p, 1024);
                Do(op, index, 0, p);
                return Text(p);
            }
            finally { Marshal.FreeHGlobal(p); }
        }
        public string Name { [HandleProcessCorruptedStateExceptions, SecurityCritical] get { try { return Ask(EffectName, 0).Trim(); } catch (Exception ex) { Note(ex); return ""; } } }

        // ------------------------------------------------------------ how it's set
        public void Set(ApoPlugin p)
        {
            if (Chunks)
            {
                if (p.Chunk == "") return;
                byte[] b;
                try { b = Convert.FromBase64String(p.Chunk); } catch (FormatException) { return; }
                IntPtr m = Marshal.AllocHGlobal(Math.Max(1, b.Length));
                try { Marshal.Copy(b, 0, m, b.Length); Do(SetChunk, 1, b.Length, m); }
                finally { Marshal.FreeHGlobal(m); }
            }
            else if (p.Knobs.Count > 0)
            {
                var want = new Dictionary<string, double>();
                foreach (var k in p.Knobs) want[k.Key] = k.Value;
                double v;
                for (int i = 0, n = Knobs; i < n; i++) if (want.TryGetValue(Ask(KnobName, i), out v)) set(at, i, (float)v);
            }
        }
        /// <summary>How it's set right now, into p.</summary>
        public void Get(ApoPlugin p)
        {
            var was = p.Knobs.Select(k => k.Key).ToList();
            p.Chunk = ""; p.Knobs.Clear();
            if (Chunks)
            {
                IntPtr box = Marshal.AllocHGlobal(IntPtr.Size);
                try
                {
                    Marshal.WriteIntPtr(box, IntPtr.Zero);
                    int n = (int)Do(GetChunk, 1, 0, box).ToInt64();
                    IntPtr m = Marshal.ReadIntPtr(box);
                    if (n <= 0 || m == IntPtr.Zero) return;
                    var b = new byte[n];
                    Marshal.Copy(m, b, 0, n);
                    p.Chunk = Convert.ToBase64String(b);
                }
                finally { Marshal.FreeHGlobal(box); }
            }
            else
            {
                var seen = new HashSet<string>();
                for (int i = 0, n = Knobs; i < n; i++) { string name = Ask(KnobName, i); if (seen.Add(name)) p.Knobs.Add(new KeyValuePair<string, double>(name, get(at, i))); }
                p.Knobs = p.Knobs.OrderBy(k => { int i = was.IndexOf(k.Key); return i < 0 ? was.Count : i; }).ToList();       // the line keeps its order
            }
        }

        // ------------------------------------------------------------ sound
        public void Ready(float rate, int frames) { this.rate = rate; Do(Rate_, 0, 0, IntPtr.Zero, rate); Do(Block, 0, frames); }
        public void Start() { Do(Mains, 0, 1); Do(Start_); on = true; }
        /// <summary>Runs it over one block. Plugins that add to what's there need empty outputs.</summary>
        public void Run(IntPtr ins, IntPtr outs, int frames) { if (Replaces) replace(at, ins, outs, frames); else if (add != null) add(at, ins, outs, frames); }
        public bool Adds { get { return !Replaces; } }

        // ------------------------------------------------------------ its own window
        /// <summary>Puts its panel in a window and says how big it is.</summary>
        public void Show(IntPtr window, out int wide, out int high)
        {
            IntPtr box = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.WriteIntPtr(box, IntPtr.Zero);
                Do(EditRect, 0, 0, box);
                Do(EditOpen, 0, 0, window);
                shown = true;
                Do(EditRect, 0, 0, box);
                IntPtr r = Marshal.ReadIntPtr(box);       // top, left, bottom, right
                wide = r == IntPtr.Zero ? 0 : Marshal.ReadInt16(r, 6) - Marshal.ReadInt16(r, 2);
                high = r == IntPtr.Zero ? 0 : Marshal.ReadInt16(r, 4) - Marshal.ReadInt16(r, 0);
            }
            finally { Marshal.FreeHGlobal(box); }
        }
        public bool HasPanel { get { return (Int(56) & 1) != 0; } }
        [HandleProcessCorruptedStateExceptions, SecurityCritical]
        public void Idle() { try { if (shown) Do(EditIdle); } catch (Exception ex) { Note(ex); shown = false; } }

        [HandleProcessCorruptedStateExceptions, SecurityCritical]
        public void Dispose()
        {
            if (at == IntPtr.Zero) return;
            try
            {
                if (shown) { shown = false; Do(EditClose); }
                if (on) { on = false; Do(Stop_); Do(Mains); }
                Do(Close_);
            }
            catch (Exception ex) { Note(ex); }
            lock (running) running.Remove(at);
            at = IntPtr.Zero;
        }

        // ------------------------------------------------------------ what plugins ask for
        static IntPtr Host(IntPtr effect, int op, int index, IntPtr value, IntPtr data, float opt)
        {
            try { return new IntPtr(Answer(effect, op, index, value, data)); }
            catch { return IntPtr.Zero; }
        }
        static long Answer(IntPtr effect, int op, int index, IntPtr value, IntPtr data)
        {
            Vst v;
            lock (running) if (effect == IntPtr.Zero || !running.TryGetValue(effect, out v)) v = starting;
            switch (op)
            {
                case 0: if (v != null && v.Turned != null) v.Turned(); return 0;                                    // a knob was turned
                case 1: return 2400;                                                                                  // VST 2.4
                case 2: return 0x4541504F;                                                                            // who's asking: the same as in Equalizer APO, so licences and settings carry over
                case 4: return v != null && index >= v.Used ? 1 : 0;                                                  // is this channel connected (0 = yes)
                case 15: if (v != null && v.Sized != null) v.Sized(index, (int)value.ToInt64()); return 1;
                case 16: return v == null ? 0 : (long)v.rate;
                case 23: return v == null ? 0 : v.level;
                case 33: return Put(data, "Equalizer APO");                                                           // what the plugins' settings were made in
                case 34: return 0x01040200;
                case 37: string what = data == IntPtr.Zero ? "" : Text(data); return what == "startStopProcess" || what == "sizeWindow" ? 1 : 0;
                case 38: return 1;                                                                                    // English
                case 42: if (v != null) v.Idle(); return 1;
            }
            return 0;
        }
        static long Put(IntPtr to, string s)
        {
            if (to == IntPtr.Zero) return 0;
            var b = Encoding.ASCII.GetBytes(s + "\0");
            Marshal.Copy(b, 0, to, b.Length);
            return 1;
        }
    }
}
