using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace Sovereign
{
    /// <summary>
    /// One plugin's own panel in a window, like "Open panel" in Equalizer APO's editor. The window belongs to a helper process,
    /// so a plugin that crashes only takes its own panel with it. This is Sovereign's end of it; Serve() is the helper's.
    /// </summary>
    sealed class PluginPanel
    {
        [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr h);

        public Action<string> Changed = v => { };                        // how the plugin is set now, as the text of its line
        public Action<bool> Auto = on => { };                            // "Apply automatically" was ticked or not
        public Action<string> Wrong = s => { };
        public Action Ended = () => { };
        readonly Dispatcher home = Dispatcher.CurrentDispatcher;
        readonly Process p;
        readonly StreamWriter to;
        readonly DispatcherTimer late = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        IntPtr window;
        bool shown, ended;
        int waited;

        PluginPanel(Process p) { this.p = p; to = new StreamWriter(p.StandardInput.BaseStream, Wire.Utf); }

        /// <summary>Opens the panel over a window. Everything it reports comes back on the calling thread.</summary>
        public static PluginPanel Open(Window over, string path, string value, bool auto)
        {
            var me = new PluginPanel(Process.Start(PluginHost.Helper("--plugin-panel")));
            Native.AllowSetForegroundWindow((uint)me.p.Id);              // the click was in Sovereign, so it may hand the front on
            var r = new Native.RECT();                                    // tests leave it empty: then nobody sees the panel
            if (over != null && AppSettings.SaveTo == null) Native.GetWindowRect(new WindowInteropHelper(over).Handle, out r);
            me.Tell("open", path, value, auto ? 1 : 0, Themes.Light ? 1 : 0, r.Left, r.Top, r.Right, r.Bottom);
            new Thread(() =>
            {
                try { string line; while ((line = me.p.StandardOutput.ReadLine()) != null) { var f = Wire.Fields(line); me.home.BeginInvoke(new Action(() => me.Got(f))); } } catch (Exception) { }
                me.home.BeginInvoke(new Action(() => me.End(me.shown ? "The plugin crashed. Your set is as it was after the last Apply." : Vst.Crashed)));
            }) { IsBackground = true, Name = "Plugin panel" }.Start();
            me.late.Tick += (s, e) => me.Wait();
            me.late.Start();
            return me;
        }
        void Tell(params object[] f) { try { to.WriteLine(Wire.Line(f)); to.Flush(); } catch (IOException) { } catch (ObjectDisposedException) { } }

        void Got(string[] f)
        {
            if (ended) return;
            switch (f[0])
            {
                case "shown": shown = true; window = new IntPtr(long.Parse(f[1])); break;
                case "value": Changed(f[1]); break;
                case "auto": Auto(f[1] == "1"); break;
                case "wrong": End(f[1]); break;
                case "end": End(null); break;
            }
        }
        /// <summary>Before the panel is there: a plugin that hangs is stopped, one that asks something (a licence, say) is left alone.</summary>
        void Wait()
        {
            if (shown) { late.Stop(); return; }
            try { p.Refresh(); if (++waited * 1000 >= PluginHost.Patience && p.MainWindowHandle == IntPtr.Zero) End("The plugin didn't open its panel in time."); } catch (InvalidOperationException) { }
        }
        void End(string wrong)
        {
            if (ended) return;
            ended = true;
            late.Stop();
            Tell("close");
            ThreadPool.QueueUserWorkItem(o => { try { if (!p.WaitForExit(4000)) p.Kill(); } catch { } finally { p.Dispose(); } });
            if (wrong != null) Wrong(wrong);
            Ended();
        }

        /// <summary>A click on the page behind it: the panel comes to the front, or ends if it hangs.</summary>
        public void Front()
        {
            if (shown && IsHungAppWindow(window)) { End("The plugin had stopped answering, so its panel was closed."); return; }
            Native.AllowSetForegroundWindow((uint)p.Id);
            Tell("front");
        }
        public void Close() { End(null); }

        // ------------------------------------------------------------ the helper's side
        public static void Serve()
        {
            var input = Wire.Open();
            var f = Wire.Fields(input.ReadLine() ?? "");
            if (f.Length < 9) Wire.Die();
            var n = new int[9];
            for (int i = 3; i < 9; i++) n[i] = int.Parse(f[i]);
            PluginWindow w = null;
            new Thread(() =>                                             // from the start: a plugin may hang before its panel is there
            {
                string line;
                try { while ((line = input.ReadLine()) != null) { string word = line; var at = w; if (at != null) at.Dispatcher.BeginInvoke(new Action(() => { if (word == "front") at.Front(); else if (word == "close") at.Close(); })); if (word == "close") break; } } catch (Exception) { }
                if (w != null) Thread.Sleep(2500);                       // Sovereign closed it, or is gone: time to close properly, then that's it
                Wire.Die();
            }) { IsBackground = true }.Start();
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;   // three buttons: no reason to wake the graphics card in a game
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml"))
                app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(s));
            Themes.Apply(n[4] == 1 ? "light" : "dark");
            string wrong;
            var v = Vst.Open(f[1], 1, out wrong);
            if (v != null && !v.HasPanel) { wrong = "This plugin has no panel of its own."; v.Dispose(); }
            if (wrong != null) { Wire.Say("wrong", wrong); Wire.Die(); }
            w = new PluginWindow(v, f[1], ApoPlugin.Of(f[2]), n[3] == 1, new Int32Rect(n[5], n[6], n[7] - n[5], n[8] - n[6]));
            w.Show();
            app.Run();
        }
    }

    /// <summary>The window around a plugin's panel: OK, Cancel, Apply and "Apply automatically".</summary>
    sealed class PluginWindow : Window
    {
        /// <summary>The bare window inside ours that the plugin draws on.</summary>
        sealed class Frame : HwndHost
        {
            [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateWindowExW(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr module, IntPtr data);
            [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
            public IntPtr At;
            protected override HandleRef BuildWindowCore(HandleRef parent)
            {
                At = CreateWindowExW(0, "static", "", 0x40000000 | 0x10000000 | 0x02000000 | 0x04000000, 0, 0, 400, 300, parent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                return new HandleRef(this, At);
            }
            protected override void DestroyWindowCore(HandleRef h) { DestroyWindow(h.Handle); }
        }

        readonly Vst v;
        readonly ApoPlugin set;
        readonly Frame frame = new Frame();
        readonly CheckBox auto;
        readonly DispatcherTimer idle = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(20) };
        readonly Stopwatch sent = Stopwatch.StartNew();
        readonly Int32Rect over;
        string last;
        volatile bool turned;
        bool open;
        double scale = 1;

        public PluginWindow(Vst v, string path, ApoPlugin set, bool on, Int32Rect over)
        {
            this.v = v; this.set = set; this.over = over;
            last = set.ToString();
            string name = v.Name;
            Title = name == "" ? Path.GetFileNameWithoutExtension(path) : name;
            ApoLook.Wear(this);
            Background = ApoLook.B("win"); Foreground = ApoLook.B("ink"); Icon = Icons.Wpf(32);
            ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.WidthAndHeight; WindowStartupLocation = WindowStartupLocation.Manual; Left = Top = -30000; ShowActivated = false;

            var g = new StackPanel { Margin = new Thickness(14) };
            g.Children.Add(new Border { BorderBrush = ApoLook.B("line"), BorderThickness = new Thickness(1), Child = frame, HorizontalAlignment = HorizontalAlignment.Center });
            auto = new CheckBox { Content = "Apply automatically", IsChecked = on, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            auto.Click += (s, e) => { Wire.Say("auto", auto.IsChecked == true ? 1 : 0); if (auto.IsChecked == true) Send(true); };
            var foot = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            foot.Children.Add(auto);
            var ok = Button("OK", () => { Send(true); Close(); });
            ok.Background = ApoLook.B("accent"); ok.Foreground = ApoLook.B("accentInk"); ok.FontWeight = FontWeights.SemiBold;
            foot.Children.Add(ok);
            foot.Children.Add(Button("Cancel", Close));
            foot.Children.Add(Button("Apply", () => Send(true)));
            g.Children.Add(foot);
            Content = g;

            SourceInitialized += (s, e) => { if (!Themes.Light) Native.DarkTitleBar(new WindowInteropHelper(this).Handle); };
            v.Turned = () => turned = true;                              // from any thread the plugin likes
            v.Sized = (x, y) => Dispatcher.BeginInvoke(new Action(() => Fit(x, y)));
            idle.Tick += (s, e) => Idle();
            Loaded += (s, e) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Start));
            Closing += (s, e) => { idle.Stop(); Wire.Say("end"); v.Dispose(); };
            Closed += (s, e) => Wire.Die();
        }
        static Button Button(string text, Action act)
        {
            var b = new Button { Content = text, Width = 84, Margin = new Thickness(8, 0, 0, 0) };
            b.Click += (s, e) => act();
            return b;
        }

        [HandleProcessCorruptedStateExceptions, SecurityCritical]
        void Start()
        {
            try
            {
                var m = PresentationSource.FromVisual(this);
                if (m != null && m.CompositionTarget != null) scale = m.CompositionTarget.TransformToDevice.M11;
                int wide, high;
                v.Set(set);
                v.Show(frame.At, out wide, out high);
                open = true;
                Fit(wide, high);
                UpdateLayout();
                Place();
                idle.Start();
                Wire.Say("shown", new WindowInteropHelper(this).Handle.ToInt64());
                Front();
            }
            catch (Exception) { Wire.Say("wrong", Vst.Crashed); Wire.Die(); }
        }
        /// <summary>As big as the plugin says, in real pixels.</summary>
        void Fit(int wide, int high)
        {
            if (wide < 1 || high < 1) return;
            frame.Width = wide / scale; frame.Height = high / scale;
        }
        /// <summary>In the middle of Sovereign's window, with the title bar always within reach.</summary>
        void Place()
        {
            if (over.Width < 1) return;                                  // a test: it stays where nobody sees it
            var area = System.Windows.Forms.Screen.FromRectangle(new System.Drawing.Rectangle(over.X, over.Y, over.Width, over.Height)).WorkingArea;
            double x = over.X + (over.Width - ActualWidth * scale) / 2, y = over.Y + (over.Height - ActualHeight * scale) / 2;
            Left = Math.Max(area.Left, Math.Min(area.Right - ActualWidth * scale, x)) / scale;
            Top = Math.Max(area.Top, Math.Min(area.Bottom - ActualHeight * scale, y)) / scale;
        }
        public void Front()
        {
            if (!open || over.Width < 1) return;
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            Native.SetForegroundWindow(new WindowInteropHelper(this).Handle);
        }

        void Idle()
        {
            v.Idle();
            if (Vst.Hurt) Wire.Die();
            if (auto.IsChecked != true) return;
            if (sent.ElapsedMilliseconds < (turned ? 100 : 1000)) return;       // some plugins don't tell when a knob moves: then once a second
            turned = false;
            Send(false);
        }
        [HandleProcessCorruptedStateExceptions, SecurityCritical]
        void Send(bool always)
        {
            try
            {
                v.Get(set);
                string now = set.ToString();
                sent.Restart();
                if (now == last && !always) return;
                last = now;
                Wire.Say("value", now);
            }
            catch (Exception ex) { if (ex is AccessViolationException || ex is SEHException) Wire.Die(); throw; }
        }
    }
}
