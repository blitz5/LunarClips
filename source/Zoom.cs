using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;

namespace Sovereign
{
    /// <summary>How big things are: the app's own windows (menu scale), and the small ones, which are the startup window, the
    /// menu by the clock and the pop-ups (windows scale).</summary>
    static class Zoom
    {
        static readonly int[] MenuSteps = { 75, 90, 100, 110, 125, 150, 175, 200 }, SmallSteps = { 75, 90, 100, 110, 125, 150, 175, 200 };
        public static readonly Size Least = new Size(960, 640);     // the smallest Sovereign's own window gets, at 100 %

        static double small = 1;
        /// <summary>The small windows' size: 1 is as they were drawn.</summary>
        public static double Small { get { return small; } }

        public static int Clean(int percent, bool auto) { return percent == 0 && auto ? 0 : percent < 50 || percent > 300 ? (auto ? 0 : 100) : percent; }

        public static void Apply(AppSettings S)
        {
            small = Clean(S.WindowScale, false) / 100.0;
            SharpText.Grow = small;
            var res = Application.Current.Resources;
            double menu = Menu(S.MenuScale);
            if (menu == 1) res.Remove("TipZoom"); else res["TipZoom"] = By(menu);
        }

        static Size Room { get { var a = SystemParameters.WorkArea; return new Size(a.Width, a.Height); } }
        static bool Fits(double k, Size room) { return Least.Width * k <= room.Width && Least.Height * k <= room.Height; }

        /// <summary>The app's own windows. By itself: normal size, bigger on a very big screen that Windows itself doesn't enlarge,
        /// smaller where the window wouldn't fit.</summary>
        public static double Menu(int percent, Size room)
        {
            double k = percent > 0 ? percent / 100.0 : room.Height >= 1800 && room.Width >= 2500 ? 1.5 : 1;
            while (k > 0.75 && !Fits(k, room)) k = Math.Max(0.75, k - 0.05);
            return Math.Round(k, 2);
        }
        public static double Menu(int percent) { return Menu(percent, Room); }

        /// <summary>What there is to pick, only what fits on this screen.</summary>
        public static List<string[]> MenuItems(int now) { return Items(MenuSteps.Where(s => s <= 100 || Fits(s / 100.0, Room)), now, true); }
        public static List<string[]> SmallItems(int now) { return Items(SmallSteps, now, false); }

        static List<string[]> Items(IEnumerable<int> steps, int now, bool auto)
        {
            var all = steps.Concat(now > 0 ? new[] { now } : new int[0]).Distinct().OrderBy(s => s).Select(s => new[] { s.ToString(), s + "%" }).ToList();
            if (auto) all.Insert(0, new[] { "0", "Auto" });
            return all;
        }

        public static Transform By(double k)
        {
            if (k == 1) return Transform.Identity;
            var t = new ScaleTransform(k, k);
            t.Freeze();
            return t;
        }

        /// <summary>A pop-up that belongs to something in a window is as big as that window's things.</summary>
        public static Transform Of(FrameworkElement at)
        {
            var on = at == null ? null : Window.GetWindow(at);
            var app = on as MainWindow;
            return app != null ? By(app.Scale) : on is LoaderWindow ? By(Small) : Transform.Identity;
        }
    }

    partial class MainWindow
    {
        internal double Scale { get; private set; }
        internal void ScrollDown(double to) { UpdateLayout(); var page = host.Content as ScrollViewer; if (page != null) page.ScrollToVerticalOffset(to); }

        /// <summary>Puts the menu scale on what's in the window. A window that's already open grows or shrinks along with it.</summary>
        void SetScale(bool open)
        {
            double was = Scale, k = Zoom.Menu(core.S.MenuScale);
            Scale = k;
            ((FrameworkElement)Content).LayoutTransform = Zoom.By(k);
            if (searchPopup != null) searchPopup.LayoutTransform = Zoom.By(k);
            WindowChrome.GetWindowChrome(this).CaptionHeight = BarHeight * k;
            if (k == was) return;
            var area = SystemParameters.WorkArea;
            double w = Width, h = Height;
            MinWidth = Math.Min(area.Width, Math.Round((tweaks ? 860 : Zoom.Least.Width) * k));
            MinHeight = Math.Min(area.Height, Math.Round((tweaks ? 560 : Zoom.Least.Height) * k));
            double by = was > 0 ? k / was : k;
            if (by == 1) return;
            Width = Math.Max(MinWidth, Math.Min(Math.Max(w, area.Width), Math.Round(w * by)));
            Height = Math.Max(MinHeight, Math.Min(Math.Max(h, area.Height), Math.Round(h * by)));
            if (!open || WindowState != WindowState.Normal || double.IsNaN(Left) || double.IsNaN(Top)) return;
            // around its middle, and not off the screen it's on if that's the main one
            bool here = area.Contains(new Point(Left + w / 2, Top + h / 2));
            double x = Left + (w - Width) / 2, y = Top + (h - Height) / 2;
            Left = here ? Math.Max(area.Left, Math.Min(area.Right - Width, x)) : x;
            Top = here ? Math.Max(area.Top, Math.Min(area.Bottom - Height, y)) : y;
        }
    }
}
