using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;

namespace Sovereign
{
    // Along the top, in small dark pills: the app and the page you're on, you, search, and in Clipping how many clips you have.
    partial class MainWindow
    {
        TextBlock topPage, topClips;
        Border clipsPill;   // only there in Clipping, after the rest so nothing moves when it comes and goes
        const double PillHeight = 32;
        static readonly FontFamily Mono = new FontFamily("Cascadia Mono, Consolas");   // both come with Windows

        static TextBlock MonoText(string text, string brush)
        {
            return new TextBlock { Text = text, FontFamily = Mono, FontSize = 12.5, Foreground = UI.B(brush), VerticalAlignment = VerticalAlignment.Center };
        }

        static Border Pill(UIElement inside, string tip, Action click)
        {
            Brush rest = UI.Hex(Themes.Light ? "#B3FFFFFF" : "#80000000"), over = UI.Hex(Themes.Light ? "#E6FFFFFF" : "#1AFFFFFF");
            var b = new Border
            {
                Height = PillHeight, CornerRadius = new CornerRadius(8), Background = rest, BorderBrush = UI.B("SoftLineBrush"), BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 0, 12, 0), Margin = new Thickness(0, 0, 10, 0), Child = inside, VerticalAlignment = VerticalAlignment.Center, ToolTip = tip
            };
            if (click != null)
            {
                b.Cursor = Cursors.Hand;
                b.MouseEnter += (s, e) => b.Background = over;
                b.MouseLeave += (s, e) => b.Background = rest;
                b.MouseLeftButtonUp += (s, e) => click();
            }
            WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            return b;
        }

        FrameworkElement TopBar()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(14, 0, 0, 0) };

            // sovereign ~ library
            var app = new StackPanel { Orientation = Orientation.Horizontal };
            var mark = new Image { Source = Themes.Light ? Icons.Wpf(64) : Icons.Mark(64), Width = 21, Height = 21, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(mark, BitmapScalingMode.HighQuality);
            app.Children.Add(mark);
            app.Children.Add(MonoText(tweaks ? "enhancements" : "sovereign", "TextBrush"));
            app.Children.Add(MonoText(" ~ ", "DimBrush"));
            topPage = MonoText("", "TextBrush");
            app.Children.Add(topPage);
            if (tweaks) { row.Children.Add(Pill(app, null, null)); return row; }
            var appPill = Pill(app, "Home", () => Navigate("home"));
            appPill.Width = Lang.Now == "en" ? 220 : 252;   // room for the longest page, so nothing beside it moves as you go from page to page
            row.Children.Add(appPill);

            // you
            var you = new StackPanel { Orientation = Orientation.Horizontal };
            sideAvatar = new Border { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 9, 0) };
            sideName = MonoText("", "TextBrush");
            sideName.MaxWidth = 130;
            sideName.TextTrimming = TextTrimming.CharacterEllipsis;
            you.Children.Add(sideAvatar);
            you.Children.Add(sideName);
            RefreshSideProfile();
            Border youPill = null;
            youPill = Pill(you, "Your profile (right-click to sign out)", () => Navigate("general"));
            // your picture's right-click: signing out without going through Settings
            youPill.MouseRightButtonUp += (s, e) => { e.Handled = true; UI.Menu(youPill, true, ProfileMenu()); };
            row.Children.Add(youPill);

            var search = SearchBox();
            row.Children.Add(search);

            // 522 clips
            topClips = MonoText("", "DimBrush");
            clipsPill = Pill(topClips, "All your clips, recordings and screenshots", () => Navigate(LibraryTab));
            clipsPill.Padding = new Thickness(12, 0, 12, 0);
            row.Children.Add(clipsPill);
            ShowClips(clipCount);
            CountClips();
            return row;
        }

        /// <summary>What a page is called up there.</summary>
        static string PageWord(string key)
        {
            if (IsSettings(key)) return "settings";
            if (key == LibraryTab) return "library";
            if (key == CaptureTab) return "capture";
            if (key == ClipSetTab) return "clipping";
            if (key == "keys") return "keyboard";
            if (key == "micsets") return "microphone";
            return key;
        }

        int clipCount = -1;   // kept while the window is drawn again (light, dark, your colour)
        void ShowClips(int n)
        {
            clipCount = n;
            if (topClips == null) return;
            topClips.Text = n < 0 ? "" : Clips(n);
            clipsPill.Visibility = n >= 0 && IsClipping(Current) ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>How many clips you have, counted beside the window so it never waits for the disk.</summary>
        internal void CountClips()
        {
            string folder = core.S.ClipsFolder;
            ThreadPool.QueueUserWorkItem(o =>
            {
                int n = Library.Scan(folder).Count;
                Dispatcher.BeginInvoke(new Action(() => { if (folder == core.S.ClipsFolder) ShowClips(n); }));
            });
        }
    }
}
