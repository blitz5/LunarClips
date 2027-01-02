using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Sovereign
{
    partial class MainWindow
    {
        const string FavKey = "\u0001fav", ColKey = "\u0002";   // the second is followed by the collection's name
        string clipsShown = "", clipsKind = "";                 // what the Clips page is narrowed to; kept when it's made again

        internal static string ShownName(string key) { return key == "" ? "All clips" : key == FavKey ? "Favourites" : key.StartsWith(ColKey, StringComparison.Ordinal) ? key.Substring(1) : key; }

        /// <summary>The list on the left of the Clips page: everything, favourites, your collections, and each game with
        /// its icon. pick runs when another one is chosen.</summary>
        FrameworkElement ClipsSide(List<ClipItem> items, Action pick)
        {
            var list = new StackPanel { Margin = new Thickness(0, 0, 8, 20) };
            string group = Guid.NewGuid().ToString("N");
            var keys = new List<string>();
            Func<string, int, FrameworkElement, RadioButton> row = (key, count, icon) =>
            {
                string label = ShownName(key);
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                icon.Margin = new Thickness(0, 0, 10, 0);
                g.Children.Add(icon);
                var name = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(name, 1);
                g.Children.Add(name);
                var n = new TextBlock { Text = count.ToString(), FontSize = 12, Foreground = UI.B("MutedBrush"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(n, 2);
                g.Children.Add(n);
                var rb = new RadioButton { Style = UI.S("Side"), Content = g, GroupName = group, IsChecked = key == clipsShown, ToolTip = label, Tag = key };
                rb.Checked += (s, e) => { clipsShown = key; pick(); };
                keys.Add(key);
                list.Children.Add(rb);
                return rb;
            };
            Func<string, string, FrameworkElement> glyph = (code, brush) =>
            {
                var t = UI.Glyph(code, 14);
                t.Width = 20;
                t.TextAlignment = TextAlignment.Center;
                if (brush.StartsWith("#")) t.Foreground = UI.Hex(brush); else t.Foreground = UI.B(brush);
                return t;
            };
            Action<string> heading = text => list.Children.Add(new TextBlock { Text = text, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = UI.B("MutedBrush"), Margin = new Thickness(10, 16, 0, 5) });

            // one that's gone (the last clip of a game deleted, say) falls back to everything
            if (clipsShown == FavKey ? !items.Any(i => i.Favorite)
                : clipsShown.StartsWith(ColKey, StringComparison.Ordinal) ? !ClipNotes.Collections().Contains(clipsShown.Substring(1), StringComparer.OrdinalIgnoreCase)
                : clipsShown != "" && !items.Any(i => i.Folder == clipsShown)) clipsShown = "";

            row("", items.Count, glyph("\uE8A9", "AccentBrush"));
            int favs = items.Count(i => i.Favorite);
            if (favs > 0) row(FavKey, favs, glyph("\uE735", "#F2C14E"));

            if (items.Count > 0)
            {
                heading("Games and apps");
                foreach (var grp in items.GroupBy(i => i.Folder).OrderByDescending(x => x.Max(i => i.Modified)))
                    row(grp.Key, grp.Count(), grp.Key == core.S.DesktopFolderName ? glyph("\uE7F4", "DimBrush") : GameIcons.Tile(grp.Key, 20));
            }

            heading("Collections");
            foreach (string name in ClipNotes.Collections())
            {
                string c = name;
                int n = items.Count(i => ClipNotes.In(i.Path, c));
                if (n == 0 && !ClipNotes.Made(c)) continue;
                var r = row(ColKey + c, n, glyph("\uE8B7", "AccentBrush"));
                r.ToolTip = "Drop clips on it to add them, right-click to rename or remove it.";
                r.MouseRightButtonUp += (s, e) => { e.Handled = true; CollectionMenu(r, c, Reload); };
                r.AllowDrop = true;
                r.DragOver += (s, e) => { e.Effects = draggingClips ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
                r.Drop += (s, e) =>
                {
                    e.Handled = true;
                    if (!draggingClips) return;
                    var got = Dropped(e);
                    foreach (string p in got) ClipNotes.Put(p, c, true);
                    Toast.Show(core, "Added to " + c, Clips(got.Count), null, null, false, "\uE8B7");
                    Dispatcher.BeginInvoke(new Action(Reload));   // not from inside the drag
                };
            }
            var add = UI.Btn("New collection", "GhostBtn", NewCollection, "\uE710");
            add.HorizontalContentAlignment = HorizontalAlignment.Left;
            add.Padding = new Thickness(13, 8, 10, 8);
            add.ToolTip = "Clips stay in their game's folder; a collection only lists them.";
            list.Children.Add(add);
            return new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        }

        void NewCollection()
        {
            Prompt("New collection", "Then drag clips onto it, or right-click a clip and pick Collections.", "", "Create", name =>
            {
                name = name.Trim();
                if (name.Length == 0) return "Type a name first";
                if (name.Length > 60) return "That name is too long";
                if (ClipNotes.Made(name) || core.Lib.Scan().Any(i => ClipNotes.In(i.Path, name))) return "You have one with that name";
                ClipNotes.AddCollection(name);
                Reload();
                return null;
            });
        }
    }
}
