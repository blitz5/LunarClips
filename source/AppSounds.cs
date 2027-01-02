using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Sovereign
{
    /// <summary>An app whose sound gets a track of its own: also heard in the clip, or only on that track.</summary>
    public class AppSound
    {
        public string Exe = "", Name = "";
        public bool InMix = true;
        public const int Most = 6;
        /// <summary>The editor and players go by the name: this ending means "not in the main sound".</summary>
        public string Title { get { return InMix ? Name : Name + " (own track)"; } }

        public static List<AppSound> Parse(string s)
        {
            var list = new List<AppSound>();
            foreach (string one in (s ?? "").Split('|'))
            {
                string[] p = one.Split('*');
                string exe = p[0].Trim().ToLowerInvariant();
                if (exe.Length == 0 || list.Any(a => a.Exe == exe) || list.Count >= Most) continue;
                string name = p.Length > 1 && p[1].Trim().Length > 0 ? p[1].Trim() : char.ToUpperInvariant(exe[0]) + exe.Substring(1);
                list.Add(new AppSound { Exe = exe, Name = name, InMix = p.Length < 3 || p[2] != "own" });
            }
            return list;
        }

        public static string Join(IEnumerable<AppSound> list)
        {
            return string.Join("|", list.Select(a => a.Exe + "*" + new string(a.Name.Where(c => c != '*' && c != '|' && c != '"' && c != '=' && c != '\\' && !char.IsControl(c)).ToArray()).Trim() + "*" + (a.InMix ? "both" : "own")));
        }
    }

    /// <summary>Running programs as families: whoever started whom.</summary>
    class ProcTree
    {
        readonly Dictionary<int, Native.Proc> by = new Dictionary<int, Native.Proc>();
        readonly List<Native.Proc> all;
        public ProcTree(List<Native.Proc> procs) { all = procs; foreach (var p in procs) by[p.Pid] = p; }

        Native.Proc Parent(Native.Proc p) { Native.Proc q; return p.Parent != 0 && p.Parent != p.Pid && by.TryGetValue(p.Parent, out q) ? q : null; }

        /// <summary>The topmost process of an app: the one it was started as (browsers play sound from a helper process).</summary>
        public int Top(int pid)
        {
            Native.Proc p, q;
            if (!by.TryGetValue(pid, out p)) return 0;
            for (int i = 0; i < 32 && (q = Parent(p)) != null && q.Exe == p.Exe; i++) p = q;
            return p.Pid;
        }
        public int Find(string exe) { var p = all.FirstOrDefault(x => x.Exe == exe); return p == null ? 0 : Top(p.Pid); }
        public string Exe(int pid) { Native.Proc p; return by.TryGetValue(pid, out p) ? p.Exe : ""; }
        /// <summary>Was it started by this process, directly or further up?</summary>
        public bool Under(int pid, int ancestor)
        {
            Native.Proc p;
            if (!by.TryGetValue(pid, out p)) return false;
            for (int i = 0; i < 64 && (p = Parent(p)) != null; i++) if (p.Pid == ancestor) return true;
            return false;
        }

        static readonly object gate = new object();
        static ProcTree last;
        static DateTime at = DateTime.MinValue;
        /// <summary>The running programs, at most two seconds old.</summary>
        public static ProcTree Now { get { lock (gate) { if (last == null || (DateTime.UtcNow - at).TotalSeconds > 2) { last = new ProcTree(Native.Processes()); at = DateTime.UtcNow; } return last; } } }
    }

    /// <summary>Which programs have a sound stream open right now (what Windows' own volume mixer lists).</summary>
    static class SoundSessions
    {
        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionManager2
        {
            [PreserveSig] int GetAudioSessionControl(IntPtr a, int b, out IntPtr c);
            [PreserveSig] int GetSimpleAudioVolume(IntPtr a, int b, out IntPtr c);
            [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator e);
        }
        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionEnumerator
        {
            [PreserveSig] int GetCount(out int n);
            [PreserveSig] int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object s);
        }
        [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionControl2
        {
            [PreserveSig] int GetState(out int state);
            [PreserveSig] int GetDisplayName(out IntPtr s);
            [PreserveSig] int SetDisplayName(IntPtr s, IntPtr c);
            [PreserveSig] int GetIconPath(out IntPtr s);
            [PreserveSig] int SetIconPath(IntPtr s, IntPtr c);
            [PreserveSig] int GetGroupingParam(out Guid g);
            [PreserveSig] int SetGroupingParam(IntPtr g, IntPtr c);
            [PreserveSig] int RegisterAudioSessionNotification(IntPtr n);
            [PreserveSig] int UnregisterAudioSessionNotification(IntPtr n);
            [PreserveSig] int GetSessionIdentifier(out IntPtr s);
            [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr s);
            [PreserveSig] int GetProcessId(out uint pid);
            [PreserveSig] int IsSystemSoundsSession();
        }

        /// <summary>Process ids, on every output device that's switched on.</summary>
        public static HashSet<int> Pids()
        {
            var set = new HashSet<int>();
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                IMMDeviceCollection col; int n;
                if (en.EnumAudioEndpoints(EDataFlow.eRender, 1, out col) != 0) return set;
                col.GetCount(out n);
                for (int i = 0; i < n; i++)
                {
                    IMMDevice d; object o; IAudioSessionEnumerator se; int m;
                    if (col.Item(i, out d) != 0) continue;
                    var iid = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
                    if (d.Activate(ref iid, 23, IntPtr.Zero, out o) == 0 && ((IAudioSessionManager2)o).GetSessionEnumerator(out se) == 0)
                    {
                        se.GetCount(out m);
                        for (int k = 0; k < m; k++)
                        {
                            object so; if (se.GetSession(k, out so) != 0) continue;
                            var s = so as IAudioSessionControl2;
                            uint pid; int state;
                            if (s != null && s.GetState(out state) == 0 && state != 2 && s.GetProcessId(out pid) == 0 && pid != 0) set.Add((int)pid);
                            Marshal.ReleaseComObject(so);
                        }
                        Marshal.ReleaseComObject(se); Marshal.ReleaseComObject(o);
                    }
                    Marshal.ReleaseComObject(d);
                }
                Marshal.ReleaseComObject(col); Marshal.ReleaseComObject(en);
            }
            catch (Exception ex) { Log.Write("Sound sessions: " + ex.Message); }
            return set;
        }

        /// <summary>The programs to record one by one when more than one app has to stay out of "everything": the topmost process
        /// of each, without those left out. A program that started an app to leave out would bring it along, so its own helper
        /// processes are taken instead.</summary>
        internal static List<int> Others(ProcTree tree, IEnumerable<int> playing, ICollection<int> leaveOut)
        {
            var tops = new HashSet<int>();
            foreach (int pid in playing)
            {
                int top = tree.Top(pid);
                if (top == 0 || leaveOut.Contains(top) || leaveOut.Any(x => tree.Under(top, x))) continue;
                if (!leaveOut.Any(x => tree.Under(x, top))) { tops.Add(top); continue; }
                if (!leaveOut.Any(x => tree.Under(x, pid))) tops.Add(pid);
            }
            return tops.Where(t => !tops.Any(o => o != t && tree.Under(t, o))).ToList();
        }
    }
}
