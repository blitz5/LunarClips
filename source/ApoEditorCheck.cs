using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Sovereign
{
    // Self-test and pictures: the editor on the Mic sets page, on made-up folders or copies only.
    static partial class SelfCheck
    {
        /// <summary>Two speakers and two microphones that aren't there.</summary>
        internal static List<ApoDevice> MadeUpDevices(string mic, string speaker = null)
        {
            var m = (mic ?? "Microphone|Studio Mic").Split('|');
            return new List<ApoDevice>
            {
                new ApoDevice { Guid = "{00000000-0000-0000-0000-000000000001}", Connection = "Headset Earphone", Name = speaker ?? "Wireless Headset", Has = false },
                new ApoDevice { Guid = "{00000000-0000-0000-0000-000000000002}", Connection = "Speakers", Name = "Desk Speakers", Has = false, Channels = 8, Mask = 0x63F },
                new ApoDevice { Guid = "{00000000-0000-0000-0000-000000000003}", Connection = m[0], Name = m[1], Capture = true },
                new ApoDevice { Guid = "{00000000-0000-0000-0000-000000000004}", Connection = "Headset Microphone", Name = "Wireless Headset", Capture = true, Has = false }
            };
        }

        /// <summary>--preset-sheet folder editor: config=folder plugins=folder files=a.txt;b.txt now=b.txt size=1920x1007 mic=Microphone|Name kept=... drop=device|layout|File sel=3 light</summary>
        internal static void EditorSheet(string outDir, string[] args)
        {
            Func<string, string, string> arg = (k, other) => args.Where(a => a.StartsWith(k + "=")).Select(a => a.Substring(k.Length + 1)).FirstOrDefault() ?? other;
            AppSettings.SaveTo = Path.Combine(outDir, "window-settings.ini");
            PluginHost.Live = args.Contains("live");
            ApoDevice.Made = MadeUpDevices(arg("mic", null), arg("speaker", null));
            string config = arg("config", null) ?? MicSetFolder(Path.Combine(outDir, "apo")), plugins = arg("plugins", Path.Combine(Path.GetDirectoryName(config), "VSTPlugins"));
            var files = arg("files", "config.txt").Split(';').Select(f => Path.Combine(config, f)).ToList();
            var session = new ApoSession(config, plugins, string.Join("|", files.Select(f => "open=" + f)) + "|now=" + Path.Combine(config, arg("now", Path.GetFileName(files[0]))) + "|" + arg("kept", ""));
            var size = arg("size", "1920x1008").Split('x').Select(double.Parse).ToArray();
            var ed = new ApoEditor(session, ApoDevice.Made[2].Guid) { Width = size[0], Height = size[1] };
            var host = new Grid { Background = UI.B("BgBrush") };
            host.Children.Add(ed);
            var w = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight, Left = -30000, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false, Content = host };
            w.Show();
            double to = double.Parse(arg("scroll", "0"));
            ed.scroll.ScrollToVerticalOffset(to);
            foreach (string n in arg("sel", "").Split(',')) if (n != "") ed.picked.Add(ed.Rows.ElementAt(int.Parse(n) - 1));
            ed.Mark();
            string drop = arg("drop", "");
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(int.Parse(arg("wait", "900"))) };
            t.Tick += (s, e) =>
            {
                t.Stop();
                if (drop == "device" || drop == "layout") Laid(host, drop == "device" ? ed.device : ed.layout);
                w.UpdateLayout();
                double k = double.Parse(arg("scale", "1"));
                var b = new RenderTargetBitmap((int)(host.ActualWidth * k), (int)(host.ActualHeight * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
                b.Render(host);
                var p = new PngBitmapEncoder();
                p.Frames.Add(BitmapFrame.Create(b));
                using (var f = File.Create(Path.Combine(outDir, "editor.png"))) p.Save(f);
                Environment.Exit(0);
            };
            t.Start();
        }
        /// <summary>The same for a menu of the editor's, by its name ("Sets"); or "+": what can be added.</summary>
        internal static void LaidMenu(Grid host, ApoEditor ed, string name)
        {
            MenuItem top;
            if (name == "+")
            {
                top = new MenuItem { Header = "Add" };
                top.Items.Add(new MenuItem());
                ed.menu.Items.Add(top);
                ed.menu.UpdateLayout();
                top.Items.Clear();
                var from = ed.AddMenu(ed, s => { });
                foreach (object o in from.Items.Cast<object>().ToList()) { from.Items.Remove(o); top.Items.Add(o); }
            }
            else
            {
                top = ed.menu.Items.Cast<MenuItem>().First(m => ((string)m.Header).Replace("_", "") == name);
                top.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, top));
            }
            ed.menu.UpdateLayout();
            top.ApplyTemplate();
            var pop = (Popup)top.Template.FindName("PART_Popup", top);
            var child = pop.Child;
            var at = top.TranslatePoint(new Point(pop.HorizontalOffset, top.ActualHeight + pop.VerticalOffset), host);
            pop.Child = null;
            var over = new Canvas();
            ApoLook.Wear(over);
            over.Children.Add(child);
            Grid.SetRowSpan(over, 9); Grid.SetColumnSpan(over, 9);
            Canvas.SetLeft(child, at.X); Canvas.SetTop(child, at.Y);
            host.Children.Add(over);
        }

        /// <summary>A drop-down list as part of the picture instead of a window of its own, which would show on the real screen.</summary>
        static void Laid(Grid host, ApoCombo c)
        {
            var pop = (Popup)c.Template.FindName("PART_Popup", c);
            var child = pop.Child;
            var at = c.TranslatePoint(new Point(pop.HorizontalOffset, c.ActualHeight + pop.VerticalOffset), host);
            pop.Child = null;
            var over = new Canvas();
            ApoLook.Wear(over);
            over.Children.Add(child);
            Canvas.SetLeft(child, at.X); Canvas.SetTop(child, at.Y);
            host.Children.Add(over);
        }
    }
}
