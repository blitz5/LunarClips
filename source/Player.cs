using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Ellipse = System.Windows.Shapes.Ellipse;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace Sovereign
{
    // ======================================================================== live screen preview
    // ======================================================================== built-in player
    partial class MainWindow
    {
        Action overlayClosing;
        bool Covering { get { return overlay.Visibility == Visibility.Visible || Playing != null; } }   // a dialog or a clip is over the page

        // ------------------------------------------------------------ profile (sidebar + General)
        void AskSignOut()
        {
            Confirm("Sign out?", "You'll see the sign-in screen next time you open Sovereign. Instant replay keeps running in the background.", "Sign out", false, core.SignOut);
        }

        List<UI.MenuItem> ProfileMenu()
        {
            return new List<UI.MenuItem> { new UI.MenuItem("\uE77B", "Your profile", () => Navigate("general")), new UI.MenuItem("\uE7E8", "Sign out", AskSignOut) };
        }

        Border sideAvatar;
        TextBlock sideName;

        /// <summary>Redraws the picture and name in the sidebar after the profile changes.</summary>
        internal void RefreshSideProfile()
        {
            var S = core.S;
            var face = LoaderWindow.Avatar(S.ProfileName, Themes.AccentHex, S.ProfileAvatar, 20);
            face.CornerRadius = new CornerRadius(5);
            if (sideAvatar != null) sideAvatar.Child = face;
            if (sideName != null) sideName.Text = S.ProfileName.Length > 0 ? Lang.Own(S.ProfileName) : "Guest";
        }

        /// <summary>The wide picture behind your profile, as the startup window shows it.</summary>
        FrameworkElement BannerRow(TextBlock msg)
        {
            var S = core.S;
            var g = new Grid { Height = 110, Margin = new Thickness(0, 0, 0, 16) };
            Action<string> set = p => { S.ProfileBanner = p; Changed(); Reload(); };
            g.Children.Add(LoaderWindow.BannerArt(S.ProfileBanner, 11));
            ((Grid)g.Children[0]).Height = double.NaN;
            var tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(2, 0, 0, 8) };
            Func<string, string, Action, Button> tool = (text, glyph, act) =>
            {
                var b = UI.Btn(text, "Btn", act, glyph);
                b.Background = UI.Hex("#99101012"); b.Foreground = Brushes.White; b.Padding = new Thickness(10, 5, 10, 5); b.Margin = new Thickness(6, 0, 0, 0);
                tools.Children.Add(b);
                return b;
            };
            tool("Change banner", "\uE722", () =>
            {
                string p = LoaderWindow.PickPicture(this, "banner", why => { msg.Text = why; msg.Visibility = Visibility.Visible; });
                if (p != null) set(p);
            });
            if ((S.ProfileBanner ?? "").Length > 0) tool("Remove", "\uE74D", () => { LoaderWindow.Forget(S.ProfileBanner); set(""); });
            g.Children.Add(tools);
            return g;
        }

        void ProfileSection(StackPanel body)
        {
            var S = core.S;
            body.Children.Add(UI.Section("Profile"));
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // the picture: click it, or "Add a picture", to choose one; without one it shows your initials
            var avHost = new Grid { Width = 66, Height = 66, Margin = new Thickness(0, 0, 18, 0), Cursor = Cursors.Hand, ToolTip = "Choose a profile picture", VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
            var avSlot = new Border();
            avHost.Children.Add(avSlot);
            var cam = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = UI.B("BtnBrush"), BorderBrush = UI.B("CardSolidBrush"), BorderThickness = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -3, -3) };
            var cg = UI.Glyph("\uE722", 10);
            cg.Foreground = UI.B("TextBrush");
            cam.Child = cg;
            avHost.Children.Add(cam);
            avHost.MouseEnter += (s, e) => avSlot.Opacity = 0.8;
            avHost.MouseLeave += (s, e) => avSlot.Opacity = 1;
            g.Children.Add(avHost);

            var st = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(st, 1);
            Action redraw = null;
            var name = UI.Input(S.ProfileName, v => { if (v.Trim().Length > 0) { S.ProfileName = v.Trim(); Changed(); if (redraw != null) redraw(); RefreshSideProfile(); } }, 260);
            name.HorizontalAlignment = HorizontalAlignment.Left;
            st.Children.Add(name);

            var msg = UI.T("", "Dim", new Thickness(2, 6, 0, 0));
            msg.FontSize = 11.5;
            msg.Foreground = UI.B("DangerBrush");
            msg.Visibility = Visibility.Collapsed;
            Action choose = () =>
            {
                string p = LoaderWindow.PickAvatar(this, why => { msg.Text = why; msg.Visibility = Visibility.Visible; });
                if (p == null) return;
                msg.Visibility = Visibility.Collapsed;
                S.ProfileAvatar = p;
                Changed();
                redraw();
                RefreshSideProfile();
            };
            avHost.MouseLeftButtonUp += (s, e) => choose();

            var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-8, 6, 0, 0) };
            var change = UI.Btn("Add a picture", "GhostBtn", choose, "\uE722");
            change.Padding = new Thickness(8, 4, 10, 4);
            tools.Children.Add(change);
            var remove = UI.Btn("Remove", "GhostBtn", () =>
            {
                string old = S.ProfileAvatar ?? "";
                S.ProfileAvatar = "";
                Changed();
                redraw();
                RefreshSideProfile();
                // only our own copy next to the settings, never the picture it was copied from
                try { if (old.Length > 0 && string.Equals(Path.GetDirectoryName(old), Paths.Roaming, StringComparison.OrdinalIgnoreCase)) File.Delete(old); } catch { }
            }, "\uE74D");
            remove.Padding = new Thickness(8, 4, 10, 4);
            tools.Children.Add(remove);
            st.Children.Add(tools);
            st.Children.Add(msg);

            g.Children.Add(st);

            redraw = () =>
            {
                string pic = S.ProfileAvatar ?? "";
                bool has = pic.Length > 0 && File.Exists(pic);
                avSlot.Child = LoaderWindow.Avatar(S.ProfileName, Themes.AccentHex, pic, 66, true);
                ((TextBlock)((StackPanel)change.Content).Children[1]).Text = has ? "Change picture" : "Add a picture";
                remove.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
            };
            redraw();
            var signOut = UI.Btn("Sign out", "Btn", AskSignOut, "\uE7E8");
            signOut.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(signOut, 2);
            g.Children.Add(signOut);
            var both = new StackPanel();
            both.Children.Add(BannerRow(msg));
            both.Children.Add(g);
            var card = UI.Card(both);
            card.Tag = "row";   // shares one card with "Remember me"
            body.Children.Add(card);

            // the colour of everything that goes on your screen (the window itself is black, white and grey)
            Action<string> setColour = h => { ColourAll(h); Reload(); };
            var colourTools = new StackPanel { Orientation = Orientation.Horizontal };
            if (!string.Equals(S.Accent, AppSettings.DefaultColor, StringComparison.OrdinalIgnoreCase))
            {
                var reset = UI.Btn("Default", "GhostBtn", () => setColour(AppSettings.DefaultColor), "\uE777");
                reset.Padding = new Thickness(8, 4, 10, 4);
                reset.Margin = new Thickness(0, 0, 8, 0);
                reset.VerticalAlignment = VerticalAlignment.Center;
                reset.ToolTip = "Back to blue";
                colourTools.Children.Add(reset);
            }
            var pick = ColorPick.Button(S.Accent, null, setColour);
            pick.ToolTip = "Overlay colour";
            colourTools.Children.Add(pick);
            body.Children.Add(UI.Row("Overlay colour", ColorPick.Luminance(core.AccentColor) < AppSettings.TooDark ? "This one is too dark to see well over a game." : null, colourTools));
            body.Children.Add(UI.Row("Remember me", null, UI.Toggle(S.RememberMe, v => { S.RememberMe = v; Changed(); })));
        }

        /// <summary>The live preview card on Home (width), and on Capture (bare: only the picture, as big as it's made there).</summary>
        Grid PreviewFrame(double width, bool bare, out Action tick)
        {
            double height = Math.Round(width * 9 / 16);
            var frame = new Grid();
            if (width > 0) { frame.Width = width; frame.Height = height; frame.Clip = new RectangleGeometry(new Rect(0, 0, width, height), 12, 12); }
            else frame.SizeChanged += (s, e) => frame.Clip = new RectangleGeometry(new Rect(0, 0, frame.ActualWidth, frame.ActualHeight), 10, 10);
            frame.Cursor = System.Windows.Input.Cursors.Hand;
            frame.ToolTip = "Open the live preview in its own window: make it as big as you like and move your overlays on it";
            frame.MouseLeftButtonUp += (s, e) => OpenLivePreview(true);
            frame.Children.Add(new Border { Background = UI.Hex("#060607") });
            frame.Children.Add(new LivePreview(core, false, false) { Covered = () => Covering });
            if (bare)
            {
                frame.Children.Add(new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), BorderBrush = UI.Hex("#38FFFFFF"), IsHitTestVisible = false });
                tick = () => { };
                return frame;
            }
            // soft vignette so the overlays stay readable
            frame.Children.Add(new Border
            {
                IsHitTestVisible = false,
                Background = new LinearGradientBrush(new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb(0x90, 0, 0, 0), 0), new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.32),
                    new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.7), new GradientStop(Color.FromArgb(0xA0, 0, 0, 0), 1)
                }, 90)
            });
            frame.Children.Add(new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), BorderBrush = UI.Hex("#2E2E33"), IsHitTestVisible = false });

            var pill = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 3, 10, 3), Margin = new Thickness(10), Background = UI.Hex("#B3000000"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            var pillRow = new StackPanel { Orientation = Orientation.Horizontal };
            var dot = UI.Dot(7);
            dot.Margin = new Thickness(0, 0, 6, 0);
            var pillText = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
            pillRow.Children.Add(dot);
            pillRow.Children.Add(pillText);
            pill.Child = pillRow;
            frame.Children.Add(pill);

            var info = new TextBlock { FontSize = 11, Foreground = UI.Hex("#E8E8EB"), Margin = new Thickness(12, 0, 0, 9), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
            frame.Children.Add(info);
            var label = new TextBlock { Text = "Live preview", FontSize = 11, Foreground = UI.Hex("#99E8E8EB"), Margin = new Thickness(0, 0, 12, 9), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
            frame.Children.Add(label);
            // click it for the big one, where your overlays can be picked and moved
            var expand = UI.Glyph("\uE740", 12);
            expand.Foreground = Brushes.White;
            frame.Children.Add(new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(8), Margin = new Thickness(10), Background = UI.Hex("#B3000000"),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Child = expand
            });

            tick = () =>
            {
                var e = core.Engine;
                var d = e.Display ?? Displays.Resolve(core.S.Display);
                int h = core.S.Height > 0 && core.S.Height < d.Height ? core.S.Height : d.Height;
                int w = (int)Math.Round(d.Width * h / (double)d.Height);
                info.Text = w + "×" + h + "  ·  " + (e.IsRunning ? e.TargetFps : e.WantedFps) + " FPS";
                label.Text = "Live preview";
                if (e.Recording)
                {
                    UI.Pulse(dot, true);
                    dot.Fill = UI.B("DangerBrush");
                    pillText.Text = "REC  " + Fmt.Duration((DateTime.UtcNow - e.RecordStartUtc).TotalSeconds);
                }
                else if (e.IsRunning) { UI.Pulse(dot, true); dot.Fill = UI.B("SuccessBrush"); pillText.Text = "LIVE  ·  REPLAY ON"; }
                else { UI.Pulse(dot, false); dot.Fill = UI.B("MutedBrush"); pillText.Text = "PREVIEW  ·  REPLAY OFF"; }
            };
            tick();
            return frame;
        }

        /// <summary>Opens a clip (or screenshot) in the page, with scrubbing and trimming.</summary>
        public void OpenPlayer(ClipItem c) { OpenPlayer(c, 0, true); }

        void OpenPlayer(ClipItem c, double from, bool play)
        {
            if (c == null || !File.Exists(c.Path)) return;
            bool big = playBig;     // going to the next clip keeps it filling the window
            string cameFrom = Current == LibraryTab ? playFrom : Current;
            CloseOverlay();
            if (Current != LibraryTab) Navigate(LibraryTab);      // clips play in Clipping's Library
            ClosePlayer();
            playFrom = cameFrom;
            Playing = c;
            hoverClip = null;
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition());

            // ---- its name, what it is, and what you can do with it
            var head = new Grid { Margin = new Thickness(14, 13, 14, 10) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var back = Tool("\uE72B", "Back (Esc)", LeavePlayer);
            back.Margin = new Thickness(0, 0, 11, 0);
            head.Children.Add(back);
            var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            titles.Children.Add(new TextBlock { Text = Lang.Own(c.Name), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = UI.B("TextBrush"), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = c.Name });
            const string Bar = "   |   ";
            Func<string, string> aboutIt = size => c.Folder + Bar + c.Modified.ToString("MMM d, yyyy  HH:mm") + Bar + Fmt.Size(c.Bytes) + size + Bar + c.Path;
            var meta = UI.T(aboutIt(""), "Dim", new Thickness(0, 1, 0, 0));
            meta.FontSize = 11;
            meta.TextWrapping = TextWrapping.NoWrap;
            meta.TextTrimming = TextTrimming.CharacterEllipsis;
            meta.ToolTip = c.Path;
            titles.Children.Add(meta);
            Grid.SetColumn(titles, 1);
            head.Children.Add(titles);
            var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(tools, 2);
            head.Children.Add(tools);
            root.Children.Add(head);

            // ---- media area
            // the video, and the colour sets panel beside it when it's open
            var mid = new Grid { Margin = new Thickness(14, 0, 14, 14) };
            mid.ColumnDefinitions.Add(new ColumnDefinition());
            mid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetRow(mid, 1);
            root.Children.Add(mid);
            var stageArea = new Grid { Background = Brushes.Black };
            stageArea.SizeChanged += (s, e) => stageArea.Clip = playBig ? null : new RectangleGeometry(new Rect(0, 0, stageArea.ActualWidth, stageArea.ActualHeight), 10, 10);
            mid.Children.Add(stageArea);

            MediaElement media = null;
            if (c.IsImage)
            {
                var img = new Image { Source = UI.LoadImage(c.Path, 2560), Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                stageArea.Children.Add(img);
            }
            else
            {
                media = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, ScrubbingEnabled = true, Stretch = Stretch.Uniform, Volume = playVolume / 100 };
                media.Source = new Uri(c.Path);
                stageArea.Children.Add(media);
            }
            var bigPlay = new Border { Width = 74, Height = 74, CornerRadius = new CornerRadius(37), Background = UI.Hex("#99000000"), BorderBrush = UI.Hex("#40FFFFFF"), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            var bigGlyph = UI.Glyph("\uE768", 26);
            bigGlyph.Foreground = Brushes.White;
            bigGlyph.Margin = new Thickness(4, 0, 0, 0);
            bigPlay.Child = bigGlyph;
            stageArea.Children.Add(bigPlay);
            var failBox = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            var ft = UI.T("This clip can't play inside Sovereign", "H2");
            ft.HorizontalAlignment = HorizontalAlignment.Center;
            failBox.Children.Add(ft);
            var fsub = UI.T("Windows is missing a decoder for it (HEVC and AV1 need free add-ons from the Microsoft Store).", "Dim", new Thickness(0, 6, 0, 14));
            fsub.TextAlignment = TextAlignment.Center; fsub.MaxWidth = 420;
            failBox.Children.Add(fsub);
            var fopen = UI.Btn("Open in your default player", "PrimaryBtn", () => Core.Open(c.Path), "\uE8A7");
            fopen.HorizontalAlignment = HorizontalAlignment.Center;
            failBox.Children.Add(fopen);
            stageArea.Children.Add(failBox);

            // colour sets: a look from a .cube file over the clip, previewed on the paused frame
            ColourTool colour = null;
            Button colourBtn = null;
            if (media != null)
            {
                colour = new ColourTool(core, c, media);
                stageArea.Children.Add(colour.Look);
                Grid.SetColumn(colour.Panel, 1);
                mid.Children.Add(colour.Panel);
                colourBtn = Tool("\uE790", "Colour sets and motion blur for this clip", () =>
                {
                    colour.Toggle();
                    var g = (TextBlock)colourBtn.Content;
                    if (colour.IsOpen) g.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush"); else g.ClearValue(TextBlock.ForegroundProperty);
                });
            }

            // ---- header tools
            double shareA = 0, shareB = 0;      // the part you've marked, or 0 and 0
            bool fav = c.Favorite;
            Button favBtn = null;
            Action paintFav = () =>
            {
                var g = (TextBlock)favBtn.Content;
                g.Text = fav ? "\uE735" : "\uE734";
                if (fav) g.Foreground = UI.Hex("#F2C14E"); else g.ClearValue(TextBlock.ForegroundProperty);
                favBtn.ToolTip = fav ? "Remove from favourites" : "Add to favourites (the storage limit never deletes favourites)";
            };
            favBtn = Tool("\uE734", "", () => { fav = !fav; Favorites.Set(c.Path, fav); paintFav(); });
            paintFav();
            // the player lets go of the file while you're asked something about it; say no and the clip is back where it was
            Func<bool> isPlaying = () => false;
            double askedAt = 0; bool askedPlaying = false, answered = false;
            Action<Action> asking = ask =>
            {
                answered = false;
                if (media != null) { askedAt = media.Position.TotalSeconds; askedPlaying = isPlaying(); media.Close(); }
                ask();
                overlayClosing = () => Dispatcher.BeginInvoke(new Action(() => { if (!answered && media != null && Playing == c) OpenPlayer(c, askedAt, askedPlaying); }));
            };
            playRename = () => asking(() => RenameDialog(c, p => { answered = true; Reload(); OpenPlayer(Library.Item(p), askedAt, askedPlaying); }));
            // the clips either side of it, in the order the page has them
            var before = Tool("\uE76B", "The clip before (Page Up)", () => PlayNext(-1));
            var after = Tool("\uE76C", "The next clip (Page Down)", () => PlayNext(1));
            before.IsEnabled = Beside(-1) != null;
            after.IsEnabled = Beside(1) != null;
            Action copy = () => { core.CopyToClipboard(c.Path); Toast.Show(core, "Copied", "Paste it into Discord or a folder", null, null, false, "\uE8C8"); };
            Button more = null, saveTrim = null, shareBtn = null;
            more = Tool("\uE712", "More", () => UI.Menu(more, false, new List<UI.MenuItem>
            {
                new UI.MenuItem("\uE8AC", "Rename (F2)", () => playRename()), new UI.MenuItem("\uE8C8", "Copy the original file", copy),
                new UI.MenuItem("\uE8A7", "Open in your default player", () => Core.Open(c.Path))
            }));
            if (before.IsEnabled || after.IsEnabled) { tools.Children.Add(before); tools.Children.Add(after); }
            tools.Children.Add(more);
            tools.Children.Add(favBtn);
            if (colourBtn != null) tools.Children.Add(colourBtn);
            if (media != null)
            {
                tools.Children.Add(Tool("\uE70F", "Edit: cut parts out, crop, and set how loud each sound is (E)", () => OpenEditor(c)));
                saveTrim = Tool("\uE8C6", "Save the part you've marked as a new clip (the original stays). Drag the ends of the timeline to mark one", null);
                ToolTipService.SetShowOnDisabled(saveTrim, true);
                saveTrim.IsEnabled = false;
                tools.Children.Add(saveTrim);
                shareBtn = Tool("\uE945", "", () => core.ShareClip(c.Path, shareA, shareB, false));
                tools.Children.Add(shareBtn);
            }
            tools.Children.Add(Tool("\uE838", "Show in folder", () => Core.Reveal(c.Path)));
            var bin = Tool("\uE74D", "Delete", () =>
                asking(() => Confirm("Delete this clip?", c.Name + " will be moved to the Recycle Bin.", "Delete", true, () => { answered = true; ClosePlayer(); core.Delete(c.Path); Reload(); })));
            bin.Background = UI.B("DangerBrush");
            bin.BorderBrush = Brushes.Transparent;
            bin.Foreground = Brushes.White;
            tools.Children.Add(bin);
            for (int i = 1; i < tools.Children.Count; i++) ((FrameworkElement)tools.Children[i]).Margin = new Thickness(5, 0, 0, 0);
            Button fillBtn = null;
            playFill = on =>
            {
                head.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
                root.Background = on ? Brushes.Black : null;
                mid.Margin = on ? new Thickness(0) : new Thickness(14, 0, 14, 14);
                stageArea.Clip = on ? null : new RectangleGeometry(new Rect(0, 0, stageArea.ActualWidth, stageArea.ActualHeight), 10, 10);
                if (fillBtn != null) { ((TextBlock)fillBtn.Content).Text = on ? "\uE73F" : "\uE740"; fillBtn.ToolTip = on ? "Back to its page (F or Esc)" : "Fill the window (F)"; }
            };

            // ---- controls: a bar over the bottom of the video, always dark whatever the window looks like
            if (media != null)
            {
                var bar = new Grid();
                foreach (var ink in new[] { new[] { "TextBrush", "#F4F4F6" }, new[] { "DimBrush", "#D4D4DA" }, new[] { "AccentBrush", "#FFFFFF" }, new[] { "AccentInkBrush", "#0B0B0D" }, new[] { "SliderTrackBrush", "#40FFFFFF" }, new[] { "BtnHoverBrush", "#24FFFFFF" }, new[] { "BtnPressBrush", "#14FFFFFF" } })
                    bar.Resources[ink[0]] = UI.Hex(ink[1]);
                var barBox = new Border { Child = bar, CornerRadius = new CornerRadius(10), Background = UI.Hex("#C70B0B0D"), BorderBrush = UI.Hex("#2EFFFFFF"), BorderThickness = new Thickness(1), Padding = new Thickness(12, 9, 12, 6), Margin = new Thickness(8), VerticalAlignment = VerticalAlignment.Bottom };
                stageArea.Children.Add(barBox);
                bar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                bar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                bar.ColumnDefinitions.Add(new ColumnDefinition());
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var playGlyph = UI.Glyph("\uE769", 15);
                playGlyph.Foreground = Brushes.White;
                var playBtn = new Button { Style = UI.S("GhostBtn"), Content = playGlyph, Width = 34, Height = 32, Padding = new Thickness(0), ToolTip = "Play or pause (Space)" };
                Grid.SetRow(playBtn, 1);
                bar.Children.Add(playBtn);
                var time = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI") };
                var timePill = new Border { Child = time, Background = UI.Hex("#26FFFFFF"), CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 2, 9, 3), Margin = new Thickness(6, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(timePill, 1);
                Grid.SetRow(timePill, 1);
                bar.Children.Add(timePill);

                // timeline with the trim range drawn behind the slider
                var tl = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 3) };
                Grid.SetColumnSpan(tl, 5);
                var range = new Canvas { Height = 18, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
                var sel = new Rectangle { Height = 18, RadiusX = 5, RadiusY = 5, Fill = UI.Alpha(Colors.White, 0x2E), Stroke = UI.Alpha(Colors.White, 0x99), StrokeThickness = 1 };
                range.Children.Add(sel);
                tl.Children.Add(range);
                var slider = new Slider { Style = UI.S("Slider"), Minimum = 0, Maximum = 1, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center };
                tl.Children.Add(slider);
                // moments you marked (B), and what happened in the game: click one to go there
                var marks = EditRender.MarksIn(ClipNotes.Get(c.Path));
                var flags = new Canvas { Height = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 26) };
                tl.Children.Add(flags);
                // trim handles on the timeline: drag them to mark the part to keep (I and O still work too)
                var handles = new Canvas { Height = 26, VerticalAlignment = VerticalAlignment.Center };
                Func<string, Border> makeHandle = tip =>
                {
                    var hb = new Border { Width = 8, Height = 26, CornerRadius = new CornerRadius(3), Cursor = Cursors.SizeWE, BorderBrush = UI.Hex("#B30C0C0E"), BorderThickness = new Thickness(1), ToolTip = tip, Visibility = Visibility.Collapsed };
                    hb.Background = Brushes.White;
                    hb.Child = new Border { Width = 2, Height = 10, CornerRadius = new CornerRadius(1), Background = UI.Hex("#800C0C0E") };
                    return hb;
                };
                var hA = makeHandle("Drag to choose where the clip starts (or press I)");
                var hB = makeHandle("Drag to choose where it ends (or press O)");
                handles.Children.Add(hA);
                handles.Children.Add(hB);
                tl.Children.Add(handles);
                bar.Children.Add(tl);

                var vol = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 2, 0) };
                Action showVolume = null;
                double loud = playVolume > 0 ? playVolume : 85;      // what the speaker goes back to
                var volSlider = new Slider { Style = UI.S("Slider"), Minimum = 0, Maximum = 100, Value = playVolume, TickFrequency = 5, IsSnapToTickEnabled = true, SmallChange = 5, LargeChange = 5, Width = 74, VerticalAlignment = VerticalAlignment.Center };
                var speaker = Mini("\uE767", "Sound on or off", () => { if (volSlider.Value > 0) { loud = volSlider.Value; volSlider.Value = 0; } else volSlider.Value = loud; });
                showVolume = () => { ((TextBlock)speaker.Content).Text = volSlider.Value <= 0 ? "\uE74F" : volSlider.Value < 50 ? "\uE993" : "\uE767"; volSlider.ToolTip = "How loud it plays here: " + (int)volSlider.Value + " %"; };
                volSlider.ValueChanged += (s, e) => { playVolume = volSlider.Value; media.Volume = playVolume / 100.0; showVolume(); };
                showVolume();
                vol.Children.Add(speaker);
                vol.Children.Add(volSlider);

                double dur = 0, trimA = 0, trimB = 0, fps = 0;
                string probe = c.Path;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    var info = MediaTools.Probe(probe);
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        fps = info.Fps;
                        if (info.HasVideo) meta.Text = aboutIt(Bar + info.W + "×" + info.H + (info.Fps > 0 ? Bar + Math.Round(info.Fps) + " FPS" : ""));
                    }));
                });
                Func<double> frame = () => 1.0 / (fps > 0 ? fps : Math.Max(1, core.S.Fps));
                var trimRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(trimRow, 4);
                Grid.SetRow(trimRow, 1);
                Action shareTip = () => shareBtn.ToolTip = (shareB > 0 ? "Copy the part you've marked for Discord" : "Copy for Discord") + ": a version under " + core.S.ShareLimitMB + " MB, then press Ctrl+V there";
                shareTip();
                Action drawRange = () =>
                {
                    double w = range.ActualWidth;
                    if (dur <= 0 || w <= 0) { sel.Visibility = hA.Visibility = hB.Visibility = Visibility.Collapsed; return; }
                    bool trimmed = trimA > 0.05 || trimB < dur - 0.05;
                    sel.Visibility = trimmed ? Visibility.Visible : Visibility.Collapsed;
                    Canvas.SetLeft(sel, w * trimA / dur);
                    sel.Width = Math.Max(2, w * (trimB - trimA) / dur);
                    hA.Visibility = hB.Visibility = Visibility.Visible;
                    Canvas.SetLeft(hA, w * trimA / dur - 4);
                    Canvas.SetLeft(hB, w * trimB / dur - 4);
                    saveTrim.IsEnabled = trimmed && trimB - trimA >= 0.5;
                    shareA = trimmed ? trimA : 0;
                    shareB = trimmed ? trimB : 0;
                    shareTip();
                };
                Action drawFlags = () =>
                {
                    flags.Children.Clear();
                    if (dur <= 0) return;
                    foreach (var mk in marks)
                    {
                        var mark = mk;
                        var dot = new Ellipse { Width = 9, Height = 9, Fill = EditTimeline.MarkBrush(mk), Cursor = Cursors.Hand, ToolTip = (mk.Text != "" ? mk.Text + "  \u00B7  " : "") + Clock(mk.T) };
                        dot.MouseLeftButtonDown += (s, e) => { e.Handled = true; media.Position = TimeSpan.FromSeconds(Math.Max(0, mark.T - (mark.Kind == "" ? 0 : 2))); };
                        Canvas.SetLeft(dot, flags.ActualWidth * mk.T / dur - 4.5);
                        flags.Children.Add(dot);
                    }
                };
                flags.SizeChanged += (s, e) => drawFlags();
                Action addMark = () =>
                {
                    double t = media.Position.TotalSeconds;
                    var note = ClipNotes.Get(c.Path);
                    double kept = note.Original != "" && note.Edit != null ? note.Edit.FromEdited(t) : t;
                    ClipNotes.Change(c.Path, n => { n.Marks.Add(new ClipMark { T = kept }); n.Marks = n.Marks.OrderBy(x => x.T).ToList(); });
                    marks = EditRender.MarksIn(ClipNotes.Get(c.Path));
                    drawFlags();
                };
                Action<int> toMark = way =>
                {
                    double t = media.Position.TotalSeconds;
                    var to = way > 0 ? marks.Where(x => x.T > t + 0.15) : Enumerable.Reverse(marks).Where(x => x.T < t - 0.6);
                    foreach (var x in to) { media.Position = TimeSpan.FromSeconds(x.T); return; }
                };
                range.SizeChanged += (s, e) => drawRange();
                var setA = Mini("\uE892", "Trim: start here", () => { trimA = Math.Min(media.Position.TotalSeconds, trimB - 0.5); if (trimA < 0) trimA = 0; drawRange(); });
                var setB = Mini("\uE893", "Trim: end here", () => { trimB = Math.Max(media.Position.TotalSeconds, trimA + 0.5); if (trimB > dur) trimB = dur; drawRange(); });
                saveTrim.Click += (s0, e0) =>
                {
                    double a = trimA, b = trimB;
                    saveTrim.IsEnabled = false;
                    Toast.Show(core, "Saving trimmed clip…", Fmt.Duration(b - a) + " from " + c.Name, null, null, false, "\uE8C6");
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        string err;
                        string outPath = Trim(c.Path, a, b, out err);
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (outPath != null) { Toast.Show(core, "Trimmed clip saved", Path.GetFileName(outPath), outPath, outPath, false); }
                            else Toast.Show(core, "Couldn't trim", err, null, null, true);
                            if (Current == "clips" || Current == "home") Reload();
                        }));
                    });
                };
                // how fast it plays
                Button speedBtn = null;
                double speed = 1;
                Action<double> setSpeed = v =>
                {
                    speed = v;
                    media.SpeedRatio = v;
                    ((TextBlock)speedBtn.Content).Text = v.ToString("0.##", CultureInfo.InvariantCulture) + "\u00D7";
                };
                var speeds = new[] { 0.1, 0.25, 0.5, 0.75, 1, 1.5, 2 };
                speedBtn = new Button { Style = UI.S("GhostBtn"), Content = new TextBlock { Text = "1\u00D7", FontSize = 13, FontWeight = FontWeights.SemiBold }, Padding = new Thickness(8, 6, 8, 6), MinWidth = 44, ToolTip = "How fast it plays ( [ and ] )", Focusable = false };
                speedBtn.Click += (s, e) => UI.Menu(speedBtn, false, speeds.Reverse().Select(v => new UI.MenuItem(Math.Abs(v - speed) < 0.001 ? "\uE73E" : "", v == 1 ? "Normal speed" : v.ToString("0.##", CultureInfo.InvariantCulture) + "\u00D7", () => setSpeed(v))).ToList());
                trimRow.Children.Add(speedBtn);
                trimRow.Children.Add(Mini("\uE7C1", "Mark this moment (B)", addMark));
                trimRow.Children.Add(setA);
                trimRow.Children.Add(setB);
                Button help = null;
                help = Mini("\uE897", "Shortcuts (?)", () => ShowKeys(help, PlayerKeys));
                trimRow.Children.Add(help);
                trimRow.Children.Add(vol);
                fillBtn = Mini("\uE740", "Fill the window (F)", () => FillWindow(!playBig));
                trimRow.Children.Add(fillBtn);
                bar.Children.Add(trimRow);

                bool playing = false, updating = false, dragging = false, ended = false;
                DateTime stirred = DateTime.UtcNow;      // when the mouse last moved over it
                Action setPlaying = null;
                setPlaying = () =>
                {
                    playGlyph.Text = playing ? "\uE769" : "\uE768";
                    bigPlay.Visibility = playing ? Visibility.Collapsed : Visibility.Visible;
                };
                Action toggle = () =>
                {
                    if (playing) { media.Pause(); playing = false; }
                    else { if (ended) { media.Position = TimeSpan.Zero; ended = false; } media.Play(); playing = true; }
                    setPlaying();
                };
                isPlaying = () => playing;
                playBtn.Click += (s, e) => toggle();
                media.MouseLeftButtonUp += (s, e) => toggle();
                media.MouseLeftButtonDown += (s, e) => { if (e.ClickCount == 2) FillWindow(!playBig); };
                colour.Playing = () => playing;
                colour.Pause = () => { if (playing) toggle(); };
                colour.RangeA = () => shareA;
                colour.RangeB = () => shareB;
                colour.Saved = () => { if (Current == "clips" || Current == "home") Reload(); };
                Action<Border, bool> wireHandle = (hb, isStart) =>
                {
                    bool grab = false;
                    hb.MouseLeftButtonDown += (s, e) =>
                    {
                        grab = true;
                        if (playing) toggle();   // hold still while you look for the frame
                        hb.CaptureMouse();
                        e.Handled = true;
                    };
                    hb.MouseMove += (s, e) =>
                    {
                        if (!grab || dur <= 0) return;
                        double t = Math.Max(0, Math.Min(dur, e.GetPosition(handles).X / Math.Max(1, handles.ActualWidth) * dur));
                        if (isStart) trimA = Math.Max(0, Math.Min(t, trimB - 0.5));
                        else trimB = Math.Min(dur, Math.Max(t, trimA + 0.5));
                        media.Position = TimeSpan.FromSeconds(isStart ? trimA : trimB);   // shows the frame under the handle
                        ended = false;
                        drawRange();
                    };
                    hb.MouseLeftButtonUp += (s, e) => { grab = false; hb.ReleaseMouseCapture(); e.Handled = true; };
                    hb.LostMouseCapture += (s, e) => grab = false;
                };
                wireHandle(hA, true);
                wireHandle(hB, false);
                media.Cursor = Cursors.Hand;
                media.MediaOpened += (s, e) =>
                {
                    dur = media.NaturalDuration.HasTimeSpan ? media.NaturalDuration.TimeSpan.TotalSeconds : 0;
                    slider.Maximum = Math.Max(0.1, dur);
                    trimA = 0; trimB = dur;
                    drawRange(); drawFlags();
                    if (speed != 1) media.SpeedRatio = speed;
                    if (from > 0 && from < dur) media.Position = TimeSpan.FromSeconds(from);
                    if (!play && playing) toggle();
                };
                media.MediaEnded += (s, e) => { playing = false; ended = true; setPlaying(); };
                media.MediaFailed += (s, e) =>
                {
                    Log.Write("Player: " + (e.ErrorException != null ? e.ErrorException.Message : "failed"));
                    failBox.Visibility = Visibility.Visible; bigPlay.Visibility = Visibility.Collapsed; bar.IsEnabled = false;
                };
                slider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((s, e) => dragging = true));
                slider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((s, e) => { dragging = false; media.Position = TimeSpan.FromSeconds(slider.Value); }));
                slider.ValueChanged += (s, e) =>
                {
                    if (updating) return;
                    media.Position = TimeSpan.FromSeconds(slider.Value);
                    ended = false;
                };
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
                timer.Tick += (s, e) =>
                {
                    double pos = media.Position.TotalSeconds;
                    if (!dragging) { updating = true; slider.Value = Math.Min(slider.Maximum, pos); updating = false; }
                    time.Text = Clock(dragging ? slider.Value : pos) + " / " + Clock(dur);
                    // filling the window, the bar goes away while you're only watching
                    bool away = playBig && playing && !dragging && !barBox.IsMouseOver && (DateTime.UtcNow - stirred).TotalSeconds > 2.5;
                    if (away == barBox.IsHitTestVisible)
                    {
                        barBox.IsHitTestVisible = !away;
                        barBox.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(away ? 0 : 1, TimeSpan.FromMilliseconds(away ? 260 : 90)));
                    }
                };
                Point mouseWas = new Point(-1, -1);
                stageArea.MouseMove += (s, e) => { var p = e.GetPosition(stageArea); if (p != mouseWas) { mouseWas = p; stirred = DateTime.UtcNow; } };
                timer.Start();

                KeyEventHandler keys = (s, e) =>
                {
                    if (e.OriginalSource is TextBox || overlay.Visibility == Visibility.Visible) return;
                    bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                    if (ctrl && (e.Key == Key.Left || e.Key == Key.Right)) { toMark(e.Key == Key.Right ? 1 : -1); e.Handled = true; }
                    else if (ctrl) return;
                    else if (e.Key == Key.B) { addMark(); e.Handled = true; }
                    else if (e.Key == Key.E) { e.Handled = true; OpenEditor(c); }
                    else if (e.Key == Key.F) { e.Handled = true; FillWindow(!playBig); }
                    else if (e.Key == Key.OemOpenBrackets || e.Key == Key.OemCloseBrackets)
                    {
                        int at = Array.IndexOf(speeds, speed) + (e.Key == Key.OemCloseBrackets ? 1 : -1);
                        if (at >= 0 && at < speeds.Length) setSpeed(speeds[at]);
                        e.Handled = true;
                    }
                    else if (e.Key == Key.OemQuestion) { ShowKeys(help, PlayerKeys); e.Handled = true; }
                    else if (e.Key == Key.Space || e.Key == Key.K) { toggle(); e.Handled = true; }
                    else if (e.Key == Key.Left || e.Key == Key.J) { media.Position = TimeSpan.FromSeconds(Math.Max(0, media.Position.TotalSeconds - 5)); e.Handled = true; }
                    else if (e.Key == Key.Right || e.Key == Key.L) { media.Position = TimeSpan.FromSeconds(Math.Min(dur, media.Position.TotalSeconds + 5)); e.Handled = true; }
                    else if (e.Key == Key.OemComma) { media.Position = TimeSpan.FromSeconds(Math.Max(0, media.Position.TotalSeconds - frame())); e.Handled = true; }
                    else if (e.Key == Key.OemPeriod) { media.Position = TimeSpan.FromSeconds(Math.Min(dur, media.Position.TotalSeconds + frame())); e.Handled = true; }
                    else if (e.Key == Key.I) { setA.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); e.Handled = true; }
                    else if (e.Key == Key.O) { setB.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); e.Handled = true; }
                };
                PreviewKeyDown += keys;
                var m = media;
                var tool = colour;
                playClosing = () =>
                {
                    timer.Stop();
                    tool.Close();
                    PreviewKeyDown -= keys;
                    try { m.Stop(); m.Close(); } catch { }
                };
                media.Play();
                playing = true;
                setPlaying();
            }
            else stageArea.MouseLeftButtonDown += (s, e) => { if (e.ClickCount == 2) FillWindow(!playBig); };

            playHost.Children.Add(root);
            playHost.Visibility = Visibility.Visible;
            clipBody.Visibility = Visibility.Hidden;   // it keeps its place: scrolled where you left it when you come back
            FillWindow(big);
            if (!big) UI.FadeIn(root);
        }

        // ------------------------------------------------------------ the clip in the page
        readonly Grid playHost = new Grid { Visibility = Visibility.Collapsed };
        internal ClipItem Playing;                   // or null
        internal List<ClipItem> PlayList;            // the clips the page shows, in its order
        Action playClosing, playRename;
        Action<bool> playFill;
        bool playBig;
        string playFrom;                             // the page a clip was opened from, when that wasn't the Library
        static double playVolume = 85;               // kept from one clip to the next, until Sovereign closes

        /// <summary>A small square button.</summary>
        static Button Tool(string glyph, string tip, Action a)
        {
            var b = new Button { Style = UI.S("ToolBtn"), Content = UI.Glyph(glyph, 13), ToolTip = tip, VerticalAlignment = VerticalAlignment.Center };
            if (a != null) b.Click += (s, e) => a();
            return b;
        }

        /// <summary>Back to the page the clip was opened from.</summary>
        internal void LeavePlayer()
        {
            string to = playFrom;
            ClosePlayer();
            if (to != null) Navigate(to);
        }

        internal void ClosePlayer()
        {
            if (Playing == null) return;
            var pc = playClosing;
            playFrom = null;
            Playing = null;
            FillWindow(false);
            playClosing = playRename = null; playFill = null;
            if (pc != null) try { pc(); } catch { }
            playHost.Children.Clear();
            playHost.Visibility = Visibility.Collapsed;
            if (clipBody != null) clipBody.Visibility = Visibility.Visible;
        }

        /// <summary>The clip over the whole window, menu and all, or back in Clipping's pane.</summary>
        internal void FillWindow(bool on)
        {
            playBig = on;
            playHost.Margin = on ? new Thickness(0) : new Thickness(SideWidth + PanelLeft + PanelMenu, BarHeight + 2, PanelRight + 1, FootHeight + 1);
            WindowChrome.SetIsHitTestVisibleInChrome(playHost, on);   // clicks at the top reach the clip instead of moving the window
            if (playFill != null) playFill(on);
        }

        /// <summary>The clip before (-1) or after (1) the one that's open, or null.</summary>
        internal ClipItem Beside(int way)
        {
            if (Playing == null || PlayList == null) return null;
            int at = PlayList.FindIndex(i => string.Equals(i.Path, Playing.Path, StringComparison.OrdinalIgnoreCase));
            if (at < 0) return null;
            for (at += way; at >= 0 && at < PlayList.Count; at += way) if (File.Exists(PlayList[at].Path)) return PlayList[at];
            return null;
        }

        /// <summary>The keys every open clip or screenshot has; the ones for a video are in OpenPlayer.</summary>
        bool PlayerKey(Key k)
        {
            if (k == Key.Escape) { if (playBig) FillWindow(false); else LeavePlayer(); return true; }
            if (k == Key.PageUp || k == Key.PageDown) { PlayNext(k == Key.PageUp ? -1 : 1); return true; }
            if (k == Key.F2 && playRename != null) { playRename(); return true; }
            if (k == Key.F && Playing.IsImage && Keyboard.Modifiers == ModifierKeys.None) { FillWindow(!playBig); return true; }
            return false;
        }

        internal void PlayNext(int way)
        {
            var c = Beside(way);
            if (c != null) OpenPlayer(c);
        }

        static readonly string[][] PlayerKeys =
        {
            new[] { "Space", "Play or pause" }, new[] { ",  and  .", "One frame back or on" }, new[] { "\u2190  and  \u2192", "Five seconds back or on" }, new[] { "[  and  ]", "Slower or faster" },
            new[] { "B", "Mark this moment" }, new[] { "Ctrl + \u2190  and  \u2192", "The mark before or after" }, new[] { "I  and  O", "Mark a part to save or copy" }, new[] { "E", "Edit" }, new[] { "F", "Fill the window" }, new[] { "Page Up  and  Down", "The clip before or after" }, new[] { "Esc", "Back" }
        };

        void OverlayBackdropClick(object s, MouseButtonEventArgs e)
        {
            if (e.OriginalSource == overlay) CloseOverlay();
        }

        static string Clock(double s)
        {
            if (s < 0 || double.IsNaN(s)) s = 0;
            int t = (int)Math.Floor(s);
            return (t / 60) + ":" + (t % 60).ToString("00") + "." + ((int)((s - t) * 10)).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Frame-accurate trim: re-encodes just the chosen range with the same GPU encoder the capture uses.</summary>
        string Trim(string src, double a, double b, out string error)
        {
            error = "";
            string ff = Paths.FFmpeg;
            if (ff == null) { error = "ffmpeg.exe is missing"; return null; }
            string dir = Path.GetDirectoryName(src), ext = Path.GetExtension(src);
            string name = Path.GetFileNameWithoutExtension(src) + (core.S.NoSpaces ? "_trim" : " (trim)");
            string dst = Path.Combine(dir, name + ext);
            for (int i = 2; File.Exists(dst); i++) dst = Path.Combine(dir, name + (core.S.NoSpaces ? "_" : " ") + i + ext);
            string vcodec = Engine.EditCodec(core.Engine.EditPipelineId);
            string fmt = ext.Equals(".mkv", StringComparison.OrdinalIgnoreCase) ? "matroska" : ext.Equals(".mov", StringComparison.OrdinalIgnoreCase) ? "mov" : "mp4";
            string args = string.Format(CultureInfo.InvariantCulture,
                "-hide_banner -loglevel error -y -ss {0:0.000} -i \"{1}\" -t {2:0.000} -map 0:v:0 -map 0:a? -c:v {3} -pix_fmt yuv420p -c:a aac -b:a {4}k -map_metadata 0 {5}-f {6} \"{7}\"",
                a, src, b - a, vcodec, core.S.AudioBitrate, fmt == "matroska" ? "" : "-movflags +faststart ", fmt, dst + ".part");
            string err;
            int code = Engine.Run(ff, args, 10 * 60 * 1000, out err);
            if (code != 0 || !File.Exists(dst + ".part"))
            {
                try { File.Delete(dst + ".part"); } catch { }
                Log.Write("Trim failed (" + code + "): " + err);
                error = string.IsNullOrWhiteSpace(err) ? "ffmpeg failed" : err.Trim().Split('\n')[0];
                return null;
            }
            File.Move(dst + ".part", dst);
            Log.Write("Trimmed " + src + " -> " + dst);
            return dst;
        }
    }
}
