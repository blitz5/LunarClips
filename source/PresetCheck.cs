using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Sovereign
{
    // Self-test: the ready-made keyboard and mouse overlays, and the gallery you pick them from.
    static partial class SelfCheck
    {
        /// <summary>A made-up mouse: an oval with a dent between its buttons, off to one side of a big empty picture.</summary>
        static void FakeMouse(string file, int w, int h, Rect body, Color c)
        {
            var dv = new DrawingVisual();
            using (var d = dv.RenderOpen())
            {
                Geometry g = new RectangleGeometry(body, body.Width * 0.45, body.Width * 0.45);
                g = new CombinedGeometry(GeometryCombineMode.Exclude, g, new RectangleGeometry(new Rect(body.X + body.Width * 0.44, body.Y - 1, body.Width * 0.12, body.Height * 0.1)));
                if (body.Width > 0) d.DrawGeometry(new SolidColorBrush(c), null, g);
            }
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using (var fs = File.Create(file)) enc.Save(fs);
        }

        /// <summary>Pictures of real mice: a folder of made-up ones.</summary>
        static void PhotoTest(string at)
        {
            Func<string, string> p = n => Path.Combine(at, n);
            int drawn = Presets.All.Count;
            Check(Presets.Photos.Count == 0 && !Presets.ReadPhotos(), "without a mice folder there are no pictures, and nothing goes wrong");
            Directory.CreateDirectory(at);
            Ui(() =>
            {
                FakeMouse(p("Test_mouse-one.png"), 900, 800, new Rect(500, 100, 200, 400), Colors.White);
                FakeMouse(p("noted.png"), 200, 400, new Rect(0, 0, 200, 400), Colors.Red);
                FakeMouse(p("again.png"), 120, 240, new Rect(0, 0, 120, 240), Colors.Gray);
                FakeMouse(p("\u30DE\u30A6\u30B9.png"), 120, 240, new Rect(0, 0, 120, 240), Colors.Gray);
                FakeMouse(p("empty.png"), 100, 100, new Rect(0, 0, 0, 0), Colors.Gray);
                FakeMouse(p("huge.png"), 2500, 2160, new Rect(850, 280, 800, 1600), Colors.Navy);
            });
            File.WriteAllText(p("noted.txt"), "name: Named one\r\nabout: A maker\r\norder: 1\r\nleft: 0 0, 40 0, 40 30, 0 30\r\nwheel: 45 5, 55 5, 55 20, 45 20\r\nfront: none\r\nback: 1 2 x\r\nnonsense\r\n: : :\r\n");
            File.WriteAllText(p("again.txt"), "name: Named one\n");
            File.WriteAllBytes(p("broken.png"), new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 });
            File.WriteAllText(p("other.jpg"), "not looked at");
            var sw = Stopwatch.StartNew();
            Check(Presets.ReadPhotos() && Presets.Photos.Count == 7 && Presets.All.Count == drawn + 7 && !Presets.ReadPhotos(), "seven PNGs in the folder are seven presets, in " + sw.ElapsedMilliseconds + " ms; looking again finds nothing new");
            Check(Presets.All.Take(7).All(x => x.Photo != null && x.Group == "mice") && Presets.All[0].Id == "p-noted" && Presets.All[0].Short == "Named one" && Presets.All[0].Desc == "A maker.", "they come first, in the order their notes ask for");
            Check(Presets.Photos.Any(m => m.Name == "Named one 2") && Presets.Photos.Any(m => m.Name == "Test mouse one"), "two of the same name are told apart, and one without notes is called what its file is");
            Check(Presets.Photos.All(m => m.Id.StartsWith("p-") && m.Id.All(ch => ch >= 'a' && ch <= 'z' || ch >= '0' && ch <= '9' || ch == '-')) && MicePhotos.IdOf("a b") != MicePhotos.IdOf("a-b"), "their names in the settings are safe, whatever the file is called");
            string one = Presets.Photos.First(m => m.Name == "Test mouse one").Id;
            var back = PresetUse.Parse(PresetUse.Format(new[] { new PresetUse { Id = one, Place = new OverlayPlace(0.1, 0.1, 0.1) }, new PresetUse { Id = "km-dark", Place = new OverlayPlace(0.1, 0.1, 0.2), Mouse = "p-noted" } }));
            Check(back.Count == 2 && back[0].Id == one && back[1].Mouse == "p-noted", "one on its own and one beside the keys come back from the settings");
            Ui(() =>
            {
                var s = MouseShot.Of(Presets.PhotoOf(one));
                Check(Math.Abs(s.Wide / MouseShot.High - 0.5) < 0.02 && s.Pic.PixelWidth < 210, "the empty space round a mouse is cut off (" + s.Pic.PixelWidth + " × " + s.Pic.PixelHeight + " of 900 × 800)");
                Func<Geometry, double, double, bool> has = (g, x, y) => g != null && g.FillContains(new Point(MouseShot.Pad + x / 100 * s.Wide, MouseShot.Pad + y / 100 * MouseShot.High));
                Check(has(s.Outline, 50, 50) && !has(s.Outline, 1, 1) && !has(s.Outline, 50, 4), "its outline follows the picture, corners and the dent between the buttons too");
                Check(has(s.Areas[0], 25, 30) && !has(s.Areas[0], 75, 30) && has(s.Areas[1], 75, 30) && !has(s.Areas[1], 25, 30) && !has(s.Areas[0], 25, 60) && has(s.Areas[2], 50, 20) && !has(s.Areas[0], 48, 20) && has(s.Areas[3], 2, 54) && has(s.Areas[4], 2, 39) && !has(s.Areas[0], 1, 1),
                    "without notes its buttons are where nearly every mouse has them, cut to its outline");
                var n = MouseShot.Of(Presets.PhotoOf("p-noted"));
                Check(has(n.Areas[0], 20, 20) && !has(n.Areas[0], 20, 34) && has(n.Areas[1], 80, 20) && !has(n.Areas[1], 55, 25) && n.Areas[4] == null && n.Areas[3] != null, "with notes they're where the notes say; a bad line in them is ignored");
                Check(ReferenceEquals(MouseShot.Of(Presets.PhotoOf(one)), s), "a picture that's showing isn't read twice");
                var v = Presets.Find("p-noted").Build(null, Colors.Lime, false) as IMouse;
                bool ok = v is PhotoMouse;
                for (int b = 0; b < 4; b++) { v.Button(b, true); ok &= v.ButtonLevel(b) == 1; v.Button(b, false); }
                Check(ok && v.ButtonLevel(4) == -1, "each button lights up while it's down");
                Check(Presets.Find("p-broken").Build(null, Colors.Lime, false) is MouseView && Presets.Find("p-empty").Build(null, Colors.Lime, false) is MouseView, "a broken or an empty picture shows one of Sovereign's own mice instead");
                foreach (string k in new[] { "km-dark", "km-rgb", "km-thin", "g-shooter", "bm-caps" })
                {
                    var keys = (KeysView)Presets.Find(k).Build(new PresetUse { Id = k, Mouse = "p-noted" }, Colors.Lime, false);
                    keys.Button(1, true);
                    ok &= keys.ButtonLevel(1) == 1 && Under<PhotoMouse>(keys).Any();
                }
                Check(ok, "beside keys of any look it's the picture too, and lights up");
                sw.Restart();
                MouseShot.Of(Presets.PhotoOf("p-huge"));
                double big = sw.Elapsed.TotalMilliseconds;
                Check(big < 1500 && MouseShot.Of(Presets.PhotoOf("p-huge")).Pic.PixelHeight <= 700, "a 2500 × 2160 one is ready in " + Math.Round(big) + " ms, and kept small");
            });

            // ---- changed, added and taken away while Sovereign is open
            File.WriteAllText(p("noted.txt"), "name: Renamed\norder: 2\n");
            Check(Presets.ReadPhotos() && Presets.Find("p-noted").Short == "Renamed", "changed notes show the next time it looks");
            string from = Path.Combine(dir, "from"); Directory.CreateDirectory(from);
            File.Copy(p("noted.png"), Path.Combine(from, "again.png"), true);
            File.WriteAllText(Path.Combine(from, "b.jpg"), "x"); File.WriteAllText(Path.Combine(from, "c.png"), "x");
            string why;
            long size = new FileInfo(p("again.png")).Length;
            int added = MicePhotos.Add(new[] { Path.Combine(from, "again.png"), Path.Combine(from, "b.jpg"), Path.Combine(from, "c.png") }, out why);
            Check(added == 1 && why != null && File.Exists(p("again 2.png")) && new FileInfo(p("again.png")).Length == size && !File.Exists(p("c.png")), "a picture you add is copied and replaces nothing; one that isn't a picture stays out (" + why + ")");
            File.Delete(p("broken.png")); File.Delete(p("empty.png")); File.Delete(p("huge.png"));
            Check(Presets.ReadPhotos() && Presets.Photos.Count == 5 && Presets.Find("p-huge") == null && PresetUse.Parse("p-huge@0.1,0.1,0.1,100,1;kp-light@0,0,0.2,50,1").Count == 1, "ones you delete are gone, and an overlay that used one is left out");
        }

        static void PresetTest(Core core)
        {
            string micWas = MicePhotos.Folder;
            MicePhotos.Folder = Path.Combine(dir, "mice");   // never your own
            try
            {
                Presets.ReadPhotos();
                PhotoTest(MicePhotos.Folder);
                AllPresets(core);
            }
            finally { MicePhotos.Folder = micWas == Path.Combine(Paths.Roaming, "mice") ? null : micWas; Presets.ReadPhotos(); }
        }

        static void AllPresets(Core core)
        {
            // ---- every one of them can be drawn, and lights up
            Ui(() =>
            {
                var all = Presets.All;
                Check(all.Count > 150 && all.Select(p => p.Id).Distinct().Count() == all.Count && Presets.Groups.All(g => all.Any(p => p.Group == g[0])) && all.All(p => Presets.Groups.Any(g => g[0] == p.Group)),
                    all.Count + " presets in " + Presets.Groups.Length + " groups, each with a name of its own in the settings");
                var twice = all.GroupBy(p => p.Group + "/" + p.Short).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
                Check(twice.Count == 0, "no two in a group are called the same" + (twice.Count > 0 ? ": " + string.Join(", ", twice) : ""));
                Check(all.All(p => p.Name.Length > 0 && p.Short.Length > 0 && p.Desc.EndsWith(".")), "each has a name and says what it is");
                var bad = new List<string>();
                var dark = new List<string>();
                foreach (var p in all)
                {
                    try
                    {
                        var v = p.Build(null, Colors.Cyan, false);
                        if (!(v.Width > 20 && v.Width < 2400 && v.Height > 15 && v.Height < 900)) bad.Add(p.Id + " is " + v.Width + "×" + v.Height);
                        var i = v as IInputView;
                        if (i == null) { bad.Add(p.Id + " takes no keys"); continue; }
                        var k = v as KeysView;
                        if (k != null) foreach (int vk in k.Keys.ToList()) { i.Press(vk, true); if (k.KeyLevel(vk) != 1) dark.Add(p.Id + " key " + vk.ToString("X2")); i.Press(vk, false); }
                        for (int b = 0; b < 5; b++) { i.Button(b, true); if (k != null && k.ButtonLevel(b) != 1 && k.ButtonLevel(b) != -1) dark.Add(p.Id + " button " + b); i.Button(b, false); }
                        i.Wheel(120); i.Wheel(-120); i.Move(30, -12); i.Press(0x07, true); i.Press(0x07, false); i.Button(9, true);
                    }
                    catch (Exception ex) { bad.Add(p.Id + ": " + ex.Message); }
                }
                // ---- the wheel: it lights up and rolls the way you scroll, no arrows
                int rolling = 0;
                var wrong = new List<string>();
                foreach (var one in all)
                {
                    var v = one.Build(null, Colors.Lime, false);
                    var arts = Under<WheelArt>(v).ToList();
                    if (Under<PixelWord>(v).Any(t => "\u25B2\u25BC".Contains(t.Text) && t.Text.Length > 0)) wrong.Add(one.Id + " has an arrow");
                    if (arts.Count == 0) continue;
                    ((IInputView)v).Wheel(120);
                    var rolled = arts.Where(a => a.Turned == -1).ToList();
                    ((IInputView)v).Wheel(-120); ((IInputView)v).Wheel(-120);
                    if (rolled.Count == 0) { if (!one.Old) wrong.Add(one.Id + " doesn't roll"); }
                    else if (rolled.Any(a => a.Turned != 1)) wrong.Add(one.Id + " rolls the wrong way"); else rolling++;
                }
                Check(wrong.Count == 0 && rolling > 40, rolling + " of them have a wheel, and it rolls the way you scroll" + (wrong.Count > 0 ? ": " + string.Join("; ", wrong.Take(8).ToArray()) : ""));
                Check(bad.Count == 0, "all of them draw and take keys, clicks, the wheel and movement" + (bad.Count > 0 ? ": " + string.Join("; ", bad.Take(6)) : ""));
                Check(dark.Count == 0, "every key and button on them lights up when it's pressed" + (dark.Count > 0 ? ": " + string.Join("; ", dark.Take(6)) : ""));

                // the exact ones: 50 pixel keys 6.25 apart, a 250 pixel pad beside them; two 50 pixel boxes 10 apart
                var link = (KeysView)Presets.Find("kp-light").Build(null, Colors.Red, true);
                Check(Math.Abs(link.Width - link.Edge * 2 - 581.25) < 0.01 && Math.Abs(link.Height - link.Edge * 2 - 218.75) < 0.3, "the keys and mouse pad are 581.25 × 218.75 pixels, as in the original (" + (link.Width - link.Edge * 2) + " × " + (link.Height - link.Edge * 2) + ")");
                var two = (KeysView)Presets.Find("lr-glow").Build(null, Colors.Red, true);
                Check(two.Width - two.Edge * 2 == 110 && two.Height - two.Edge * 2 == 50, "the two click boxes are 110 × 50 pixels");
                Check(Presets.Find("kp-light").Scale == 1 && Presets.Find("lr-glow").Scale == 1, "those start at exactly that size");
            });

            // ---- what's saved about them
            var use = new PresetUse { Id = "lr-glow", Place = new OverlayPlace(0.25, 0.5, 0.1), Opacity = 70, On = false, Colour = "#FF0000", Text = "L;1,2 @%|ü" };
            var back = PresetUse.Parse(PresetUse.Format(new[] { use, new PresetUse { Id = "km-dark", Place = new OverlayPlace(0.1, 0.1, 0.2), Mouse = "m-low", Base = "#102030" } }));
            Check(back.Count == 2 && back[0].Text == use.Text && back[0].Colour == "#FF0000" && back[0].Opacity == 70 && !back[0].On && back[0].Place.ToString() == use.Place.ToString() && back[1].Mouse == "m-low" && back[1].Base == "#102030" && back[1].On && back[1].Text == null, "place, colour, words, mouse and opacity come back as they were saved");
            var odd = PresetUse.Parse("nope@0,0,0.1,100,1;lr-glow;@;kp-light@x,y,z,900,1,red,#12345G,%zz,m-none;kp-light@0,0,0.2,50,1;lmr@0.1");
            Check(odd.Count == 1 && odd[0].Id == "kp-light" && odd[0].Opacity == 100 && odd[0].Colour == "" && odd[0].Base == "" && odd[0].Mouse == "", "nonsense in the settings is left out");

            var S = core.S;
            string[] keep = { S.SourceOrder, S.SourceLocks, S.Covers, S.LookSet, S.OverlayPresets, S.InputPlace, S.MousePlace, S.MousePicture };
            bool[] keepOn = { S.InputOverlay, S.HandCam, S.StatsOverlay, S.KeyboardOverlay, S.WasdOverlay, S.MouseOverlay, S.SongOverlay, S.LyricsOverlay, S.BarsOverlay };
            var ovWas = core.Overlays; var crossWas = core.Crosshair; var musicWas = core.Music;
            var scaleWas = OverlayScreen.Scale; var boundsWas = OverlayScreen.Bounds;
            MainWindow w = null; string themeWas = S.Theme;
            try
            {
                Overlays ov = null;
                Ui(() =>
                {
                    OverlayScreen.Scale = 1; OverlayScreen.Bounds = new Rect(0, 0, 1920, 1080);
                    S.InputOverlay = true; S.HandCam = S.StatsOverlay = S.KeyboardOverlay = S.WasdOverlay = S.MouseOverlay = S.SongOverlay = S.BarsOverlay = S.LyricsOverlay = false;
                    S.Covers = ""; S.LookSet = ""; S.SourceOrder = "input"; S.SourceLocks = "input"; S.OverlayPresets = "";
                    core.Overlays = ov = new Overlays(core) { Live = false };
                    if (core.Crosshair == null) core.Crosshair = new Crosshairs(core) { Live = false };
                    if (core.Music == null) core.Music = new MusicMonitor(core);
                    string place = S.InputPlace;

                    // ---- adding one leaves everything else alone
                    ov.AddPreset("kp-light");
                    ov.AddPreset("wp-light-blue");
                    ov.AddPreset("lr-glow");
                    Check(string.Join(" ", ov.Order()) == "preset:lr-glow preset:wp-light-blue preset:kp-light input" && S.InputOverlay && S.InputPlace == place && S.SourceLocks == "input", "three added, each on top of the last; what was there hasn't changed (" + string.Join(" ", ov.Order()) + ")");
                    Func<string, Rect> box = id => { var a = Overlays.PresetOf(id).Build(null, Colors.Red, true); var q = ov.PlaceOf(id); return new Rect(q.X * 1920, q.Y * 1080, q.W * 1920, q.W * 1920 * a.Height / a.Width); };
                    var r = new[] { box("preset:kp-light"), box("preset:wp-light-blue"), box("preset:lr-glow") };
                    Check(!r[0].IntersectsWith(r[1]) && !r[0].IntersectsWith(r[2]) && !r[1].IntersectsWith(r[2]) && r.All(x => x.Left >= 0 && x.Right <= 1920.5 && x.Top >= 0 && x.Bottom <= 1080.5), "none starts on top of another, and all fit on the screen");
                    Check(Math.Abs(r[0].Width - (581.25 + 92)) < 0.6, "the first is as big as the original on a 1920 pixel screen");
                    ov.AddPreset("lr-glow");
                    Check(ov.Uses.Count == 3, "adding one that's there already does nothing");

                    // ---- changing one, taking it off and putting it back
                    double wide = ov.PlaceOf("preset:lr-glow").W;
                    ov.ChangePreset("preset:lr-glow", x => { x.Text = "Left Right"; x.Colour = "#00FF00"; });
                    ov.SetUse("preset:lr-glow", x => x.Opacity = 55);
                    Check(Math.Abs(ov.PlaceOf("preset:lr-glow").W - wide) < 0.0001 && ov.UseOf("preset:wp-light-blue").Colour == "" && ov.UseOf("preset:lr-glow").Colour == "#00FF00", "new words and a colour change that one only");
                    ov.Remove("preset:lr-glow");
                    Check(!ov.HasPreset("lr-glow") && !S.SourceOrder.Contains("lr-glow") && ov.Uses.Count == 2, "taken off, it's gone from the list");
                    ov.AddPreset("lr-glow");
                    var u = ov.UseOf("preset:lr-glow");
                    Check(u.Text == "Left Right" && u.Colour == "#00FF00" && u.Opacity == 55, "put back, it's how you'd made it");
                    ov.SetOn("preset:kp-light", false);
                    Check(!ov.IsOn("preset:kp-light") && ov.Order().Contains("preset:kp-light"), "hidden, it stays on the list");
                    ov.SetOn("preset:kp-light", true);
                    ov.Remove("preset:wp-light-blue");

                    w = new MainWindow(core) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0, Width = 1180, Height = 760, ShowActivated = false, ShowInTaskbar = false };
                    w.Show();
                });

                // ---- the gallery you pick them from, on the Overlays page
                Pump(0.4);
                var sw = Stopwatch.StartNew();
                Ui(() => { w.OpenKind("path"); w.UpdateLayout(); });
                double open = sw.Elapsed.TotalMilliseconds;
                PresetPicker p = null;
                Ui(() => p = w.Picker);
                int paths = Presets.All.Count(x => x.Group == "path");
                Check(w.Current == "overlays" && p != null && p.Group == "path" && p.Shown == Math.Min(PresetPicker.Few, paths), "a kind's page opens with a few of its looks (" + p.Shown + " of " + paths + ") in " + Math.Round(open) + " ms");
                Check(open < 1500, "and opens quickly");
                Action drawn = () => { var t = Stopwatch.StartNew(); bool all = false; while (!all && t.Elapsed.TotalSeconds < 25) { Ui(() => all = p.Drawn == p.Shown); Thread.Sleep(10); } };
                drawn();
                Ui(() => Check(p.Drawn == p.Shown, "every one has its picture after " + (sw.ElapsedMilliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s"));
                Pump(0.3);
                Ui(() =>
                {
                    Picture(w, "presets-path.png");
                    var more = Under<Button>(p.Body).FirstOrDefault(b => Words(b) == "All " + paths + " looks");
                    if (more != null) Click(more);
                    Check(more != null && p.Shown == paths && !Under<Button>(p.Body).Any(b => Words(b) == "All " + paths + " looks"), "a button brings the rest of them (" + p.Shown + ")");
                });
                drawn();
                foreach (var g in Presets.Groups.Skip(1))
                {
                    string id = g[0];
                    int few = 0;
                    Ui(() => { w.OpenKind(id); few = p.Shown; p.ShowAll(); });
                    drawn();
                    Pump(0.1);
                    Ui(() => { Check(w.Picker == p && p.Group == id && p.Shown == Presets.All.Count(x => x.Group == id && (!x.Old || ov.HasPreset(x.Id))) && p.Drawn == p.Shown, g[1] + ": " + few + ", then all " + p.Shown + ", each with a picture"); w.UpdateLayout(); Picture(w, "presets-" + id + ".png"); });
                }
                Ui(() =>
                {
                    Check(ov.HasPreset("kp-light"), "opening it and looking round adds nothing and takes nothing off (" + ov.Uses.Count + " still there)");
                    w.OpenKind("mice");
                    p.Toggle("m-low");
                    Check(ov.HasPreset("m-low") && ov.Order()[0] == "preset:m-low" && w.SelectedSource == "preset:m-low" && w.OverlayView == "mice" && w.Picker == p, "a click adds one, picks it, and leaves the gallery where it was");
                    // ---- one of each kind: a new look takes the old one's place
                    Func<string, string> of = kind => string.Join(" ", ov.Order().Where(x => OverlayKind.Of(x) == kind).ToArray());
                    string clicksWas = of("clicks");
                    Check(of("mice") == "preset:m-low" && clicksWas.Length > 0, "the mouse pad you had makes way for it, your clicks stay (" + of("mice") + ", " + clicksWas + ")");
                    ov.SetUse("preset:m-low", x => { x.Place = new OverlayPlace(0.7, 0.2, x.Place.W * 1.5); x.Colour = "#FF0000"; x.Opacity = 70; });
                    double big = ov.PlaceOf("preset:m-low").W;
                    p.Toggle("m-retro");
                    var at = ov.PlaceOf("preset:m-retro");
                    Check(of("mice") == "preset:m-retro" && w.SelectedSource == "preset:m-retro" && Math.Abs(at.X + at.W - 0.7 - big) < 0.002 && Math.Abs(at.Y - 0.2) < 0.002 && at.W > 0.06, "another mouse goes where that one was, as big as you'd made it (" + at + ")");
                    p.Toggle("m-low");
                    Check(of("mice") == "preset:m-low" && ov.UseOf("preset:m-low").Colour == "#FF0000" && ov.UseOf("preset:m-low").Opacity == 70, "and the first one comes back how you'd made it");
                    foreach (string x in new[] { "m-egg", "m-flat", "m-ball", "kp-white", "m-retro" }) p.Toggle(x, true);
                    Check(w.OverlaysOf("mice").Count == 6 && w.OverlaysOf("mice").All(ov.IsOn), "with Ctrl held they go next to each other");
                    p.Toggle("m-line");
                    double alone = Presets.Find("m-line").Place(Presets.Find("m-line").Build(null, Colors.Red, true)).W;
                    Check(of("mice") == "preset:m-line" && Math.Abs(ov.PlaceOf("preset:m-line").W - alone) < 0.0002 && of("clicks") == clicksWas, "without it, all of those make way for the one you click");
                    foreach (string x in new[] { "m-egg", "m-flat" }) p.Toggle(x, true);
                    foreach (string x in w.OverlaysOf("mice")) ov.SetOn(x, false);
                    p.Toggle("m-egg");
                    Check(of("mice") == "preset:m-egg" && ov.IsOn("preset:m-egg"), "one that's hidden shows with a click, on its own");
                    ov.SetOn("preset:m-egg", false); p.Toggle("m-flat", true); p.Toggle("m-line", true);
                    foreach (string x in ov.Order()) ov.SetOn(x, false);
                    w.TurnAll();
                    Check(OverlayKind.All.Where(k => k.First != null).All(k => w.OverlaysOf(k.Id).Count(ov.IsOn) == Math.Min(1, w.OverlaysOf(k.Id).Count)), "Turn all on shows one of each kind, not everything you ever tried");
                    foreach (string x in ov.Order()) ov.SetOn(x, true);
                    p.Toggle("m-low");
                    string kept = S.OverlayPast;
                    Check(PresetUse.Parse(kept).All(u2 => u2.Colour.Length > 0 || u2.Opacity < 100 || u2.Text != null || u2.Keys != null), "only what you'd changed is kept of the ones that made way (" + kept.Length + " letters)");
                    ov.ChangePreset("preset:m-low", x => x.Colour = "#00FF00");
                    ov.Remove("preset:m-low");
                    var later = new Overlays(core) { Live = false };
                    later.AddPreset("m-low");
                    Check(later.UseOf("preset:m-low").Colour == "#00FF00" && later.UseOf("preset:m-low").Opacity == 70, "also after Sovereign was closed");
                    // ---- the first start after an update, with the pile an older version left on the screen
                    string usesWas = S.OverlayPresets, orderWas = S.SourceOrder;
                    bool onceWas = S.OneOfEach, songWas = S.SongOverlay, inputWas = S.InputOverlay;
                    var pile = new[] { "lr-glow", "w-dark", "kp-white", "kp-light-yellow", "b-dark", "bm-rgb", "m-holes-white", "m-holes", "m-wings-white", "m-low-white", "m-low-green", "m-ergo-pink", "m-low", "m-egg", "m-flat" };
                    S.OverlayPresets = PresetUse.Format(pile.Select((x, n) => new PresetUse { Id = x, On = x != "m-flat", Place = new OverlayPlace(0.012 + n * 0.06, 0.78, 0.0534) }));
                    S.SourceOrder = "song|" + string.Join("|", pile.Reverse().Select(x => "preset:" + x).ToArray());
                    S.SongOverlay = true; S.OneOfEach = S.InputOverlay = false;
                    string before = string.Join(" ", ov.Order().ToArray());
                    var egg = ov.PlaceOf("preset:m-egg").ToString();
                    bool did = ov.OneOfEach();
                    string left = string.Join(" ", ov.Order().Where(ov.IsOn).ToArray());
                    Check(did && left == "song preset:m-egg preset:bm-rgb preset:lr-glow", "the first start brings a pile of " + (pile.Length - 1) + " down to the newest of each kind (" + left + ")");
                    Check(before == string.Join(" ", ov.Order().ToArray()) && ov.PlaceOf("preset:m-egg").ToString() == egg, "the others are only hidden, and nothing moves");
                    ov.SetOn("preset:m-low", true);
                    Check(!ov.OneOfEach() && ov.IsOn("preset:m-low") && ov.IsOn("preset:m-egg"), "it does that once: two you put on yourself stay");
                    S.OverlayPresets = usesWas; S.SourceOrder = orderWas; S.OneOfEach = onceWas; S.SongOverlay = songWas; S.InputOverlay = inputWas;
                    // ---- WASD is a keyboard: one or the other
                    p.Toggle("w-dark"); p.Toggle("b-dark");
                    bool full = of("keyboard") == "preset:b-dark";
                    p.Toggle("wm-dark");
                    bool mouse = of("keyboard") == "preset:wm-dark";
                    p.Toggle("w-dark");
                    Check(full && mouse && of("keyboard") == "preset:w-dark" && OverlayKind.All.Count(k => k.Sorts.Any(s => s[0] == "wasd" || s[0] == "board")) == 1, "WASD and a whole keyboard are one kind: picking one takes the other off");
                    var twice = Presets.All.GroupBy(x => x.Group + "/" + x.Short).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
                    Check(twice.Count == 0, "no two looks next to each other have the same name" + (twice.Count > 0 ? ": " + string.Join(", ", twice.Take(6).ToArray()) : ""));
                    p.Toggle("w-dark");
                    ov.AddPreset("kp-light");
                    w.OpenKind("clicks");
                    p.Toggle("lr-glow");
                    Check(!ov.HasPreset("lr-glow") && ov.HasPreset("kp-light"), "a click on one that's there takes it off");
                    p.Toggle("lr-glow");
                    Check(ov.HasPreset("lr-glow"), "and another puts it back");
                    // ---- searching: one kind on its own page, all of them from the cards
                    p.ShowAll();
                    int clicks = p.Shown;
                    p.Find("neon");
                    Check(p.Shown > 0 && p.Shown < clicks, "searching \"neon\" on the page of Clicks finds " + p.Shown + " of its " + clicks);
                    p.Find("wasd");
                    w.UpdateLayout();
                    Check(p.Shown == 0 && Words(p.Body).Contains("All overlays"), "\"wasd\" isn't one of them, and it says where to look (" + p.Shown + ", " + Words(p.Body) + ")");
                    w.OpenKind("cards");
                    w.OverlaySearch.Text = "neon wasd";
                    w.UpdateLayout();
                    Check(w.Picker == p && p.Group == null && p.Body.IsVisible && p.Shown > 3 && p.Shown < 40, "from the cards, \"neon wasd\" finds " + p.Shown);
                    w.OverlaySearch.Text = "superlight";
                    Check(p.Shown >= 3 && p.Shown < 12, "\"superlight\" finds " + p.Shown + " mice");
                    w.OverlaySearch.Text = "red color";
                    int one = p.Shown;
                    w.OverlaySearch.Text = "qqqq";
                    Check(one >= 0 && p.Shown == 0, "a word that isn't there finds none");
                    w.OverlaySearch.Text = "";
                    w.UpdateLayout();
                    Check(!p.Body.IsVisible && w.Cards[0].Box.IsVisible, "an empty box brings the cards back");
                    w.OverlaySearch.Text = "green pad";
                });
                drawn();
                Ui(() =>
                {
                    // ---- a picture put in the folder while the window is open
                    w.UpdateLayout();
                    Picture(w, "presets-search.png");
                    w.OpenKind("mice");
                    w.UpdateLayout();
                    Check(p.Shown == PresetPicker.Few && Words(p.Body).ToLowerInvariant().Contains("your pictures"), "your own pictures are among the first " + p.Shown);
                    p.ShowAll();
                    int n = p.Shown;
                    w.UpdateLayout();
                    string words = Words(w).ToLowerInvariant();
                    Check(words.Contains("your pictures") && words.Contains("drawn by sovereign") && words.Contains("add pictures") && words.Contains("open folder"), "pictures have a part of their own above the drawn mice");
                    ov.AddPreset("p-again");
                    FakeMouse(Path.Combine(MicePhotos.Folder, "late.png"), 100, 200, new Rect(0, 0, 100, 200), Colors.Gold);
                    p.Again();
                    Check(p.Shown == n + 1 && ov.HasPreset("p-again"), "one put in the folder shows up without opening it again");
                    File.Delete(Path.Combine(MicePhotos.Folder, "again.png"));
                    p.Again();
                    Check(p.Shown == n && !ov.HasPreset("p-again") && ov.HasPreset("kp-light"), "deleting one that's on the screen takes only that one off");
                });
                drawn();
                Ui(() => { w.UpdateLayout(); Picture(w, "presets-photos.png"); w.OpenKind("clicks"); });
                drawn();

                // ---- one comes alive under the pointer, and stops again
                Ui(() =>
                {
                    var tiles = (System.Collections.IEnumerable)typeof(PresetPicker).GetField("tiles", Any).GetValue(p);
                    var tile = tiles.Cast<object>().First();
                    typeof(PresetPicker).GetMethod("Warm", Any).Invoke(p, new[] { tile });
                    var beat = typeof(PresetPicker).GetMethod("Beat", Any);
                    var live = (KeysView)((Viewbox)tile.GetType().GetField("Live", Any).GetValue(tile)).Child;
                    bool left = false, right = false;
                    for (int i = 0; i < 220; i++) { beat.Invoke(p, null); left |= live.ButtonLevel(0) == 1; right |= live.ButtonLevel(1) == 1; }
                    typeof(PresetPicker).GetMethod("Cool", Any).Invoke(p, null);
                    Check(left && right && tile.GetType().GetField("Live", Any).GetValue(tile) == null, "the one under the pointer plays by itself, and stops when the pointer leaves");
                });
                bool playing = true;
                Ui(() =>
                {
                    // ---- the tiles fill the width, however wide it is
                    foreach (double wide in new[] { 1180.0, 940, 1500 })
                    {
                        w.Width = wide;
                        w.UpdateLayout();
                        foreach (string gid in new[] { "wasd", "clicks", "board" })
                        {
                            w.OpenKind(gid);
                            w.UpdateLayout();
                            var panel = Under<FillPanel>(p.Body).First();
                            var scroller = p.Body;
                            var kids = panel.Children.Cast<FrameworkElement>().Select(k => new Rect(k.TranslatePoint(new Point(0, 0), scroller), k.RenderSize)).ToList();
                            double right = kids.Max(r => r.Right), gap = scroller.ActualWidth - right;
                            Check(gap >= 0 && gap < 24 && kids.Select(r => Math.Round(r.Width)).Distinct().Count() == 1, gid + " fills the panel at " + wide + " wide (" + Math.Round(gap) + " px left over, tiles " + Math.Round(kids[0].Width) + " wide)");
                        }
                    }
                    w.Width = 1180;
                    p.Pick("clicks");
                    w.UpdateLayout();
                });
                Pump(0.3);
                drawn();
                Ui(() =>
                {
                    // ---- the page keeps its gallery
                    w.OpenKind("clicks");
                    w.UpdateLayout();
                    p = w.Picker;
                    w.Reload();
                    w.UpdateLayout();
                    Check(w.Picker == p && p.Body.IsVisible && p.Drawn == p.Shown, "a page made again keeps its gallery, pictures and all");
                    w.Navigate("home");
                    playing = w.Picker != null || w.Stage != null;
                    w.Navigate("overlays");
                    Check(w.OverlayView == "cards", "coming back to Overlays starts at the cards");
                    w.OpenOverlay("preset:lr-glow");
                });
                Pump(0.5);
                Check(!playing && w.SelectedSource == "preset:lr-glow" && w.OverlayView == "clicks", "it stops when you leave the page, and opening one brings up its own page (" + w.OverlayView + ")");

                // ---- its settings on the page
                Ui(() =>
                {
                    w.UpdateLayout();
                    string words = Words(w);
                    var lacks = new[] { "All overlays", "On your screen", "Looks", "Words", "Colour", "Opacity", "Size", "Place" }.Where(x => !words.Contains(x)).ToList();
                    Check(lacks.Count == 0, "its words, colour and opacity can be changed there" + (lacks.Count == 0 ? "" : ", but there's no " + string.Join(", ", lacks)));
                    Picture(w, "presets-page.png");
                    var text = Under<TextBox>(w).FirstOrDefault(t => t.Text == "Left Right");
                    Check(text != null, "the words you gave it are in the box");
                    if (text != null) text.Text = "  M1   M2 ";
                });
                Pump(0.5);
                Check(ov.UseOf("preset:lr-glow").Text == "M1 M2", "typing new ones changes it a moment later (" + ov.UseOf("preset:lr-glow").Text + ")");

                // ---- your own keys
                Ui(() =>
                {
                    ov.AddPreset("g-rhythm");
                    w.OpenOverlay("preset:g-rhythm");
                    w.UpdateLayout();
                    var caps = Under<KeyCaps>(w).FirstOrDefault();
                    Check(caps != null && caps.Text == "D F J K", "a preset with keys shows them (" + (caps == null ? "none" : caps.Text) + ")");
                    if (caps == null) return;
                    caps.Take(0x51);
                    Check(ov.UseOf("preset:g-rhythm").Keys == null, "a key pressed when none is waiting changes nothing");
                    caps.Pick(0);
                    Check(caps.Text == "? F J K", "the one you click waits for a key");
                    caps.Take(0x51); caps.Take(0x57); caps.Take(0xDB); caps.Take(0xA1);
                    var u = ov.UseOf("preset:g-rhythm");
                    Check(caps.Text == "Q W [ SHIFT" && caps.Waiting == -1 && u.Keys != null && u.Keys.SequenceEqual(new[] { 0x51, 0x57, 0xDB, 0x10 }), "four presses in a row change all four (" + caps.Text + ")");
                    var made = (KeysView)Presets.Find("g-rhythm").Build(u, Colors.Red, true);
                    Check(made.Keys.OrderBy(k => k).SequenceEqual(new[] { 0x10, 0x51, 0x57, 0xDB }), "and the overlay lights up for those");
                    Check(made.Width == ((KeysView)Presets.Find("g-rhythm").Build(null, Colors.Red, true)).Width, "at the size it was");
                    Picture(w, "presets-keys.png");
                    // ---- saved and read back
                    string saved = PresetUse.Format(ov.Uses);
                    var again = PresetUse.Parse(saved);
                    Check(PresetUse.Format(again) == saved && again.First(x => x.Id == "g-rhythm").Keys.SequenceEqual(u.Keys), "they're saved with it");
                    Check(PresetUse.Parse("g-rhythm@0.1,0.1,0.2,100,1,,,-,,51.57").First().Keys == null && PresetUse.Parse("g-rhythm@0.1,0.1,0.2,100,1,,,-,,zz.57.1.2").First().Keys == null
                        && PresetUse.Parse("g-rhythm@0.1,0.1,0.2,100,1,,,-,").First().Keys == null, "ones that make no sense, or none, leave it its own");
                    // ---- through the keyboard's own events: Esc leaves it as it was, F2 and Tab are keys like any other here
                    var keysAt = caps.Children.OfType<WrapPanel>().First();
                    Action<Key> hit2 = k => keysAt.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w), 0, k) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                    caps.Pick(1);
                    hit2(Key.Escape);
                    Check(caps.Waiting == -1 && caps.Text == "Q W [ SHIFT", "Esc stops without changing one");
                    caps.Pick(1);
                    hit2(Key.F2); hit2(Key.Tab); hit2(Key.RightCtrl);
                    Check(caps.Text == "Q F2 TAB CTRL" && caps.Waiting == -1 && w.Current == "overlays", "F2, Tab and right Ctrl can be picked too (" + caps.Text + ")");
                    caps.Pick(0);
                    caps.Take(0x44); caps.Take(0x46); caps.Take(0x4A); caps.Take(0x4B);
                    Check(ov.UseOf("preset:g-rhythm").Keys == null && !PresetUse.Format(ov.Uses.Where(x => x.Id == "g-rhythm")).EndsWith(".4B"), "its own keys again is the same as never changed");
                    Func<bool> listed = () => { w.UpdateLayout(); return Under<TextBlock>(w).Any(t => t.IsVisible && t.Text == "Rhythm, 4 keys" && t.FontSize == 13); };
                    w.OpenKind("screen");
                    bool was = listed();
                    w.OpenKind("wasd");
                    w.Picker.Toggle("g-rhythm");
                    Check(was && w.SelectedSource != "preset:g-rhythm" && !ov.HasPreset("g-rhythm") && (w.SelectedSource == null) == (w.OverlaysOf("keyboard").Count == 0), "taking the picked one off picks another of its kind, if there is one");
                    w.Picker.Toggle("g-rhythm");
                    Check(w.SelectedSource == "preset:g-rhythm", "put back, it's picked again");
                    w.OpenKind("screen");
                    Check(listed(), "and in Sources");
                    typeof(MainWindow).GetMethod("AskRemoveSource", Any).Invoke(w, new object[] { "preset:g-rhythm" });
                    w.UpdateLayout();
                    var yes = Under<Button>(w).FirstOrDefault(b => b.IsVisible && Words(b).Trim() == "Remove");
                    if (yes != null) yes.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(yes != null && !listed() && w.OverlayView == "screen" && w.SelectedSource == null && !ov.HasPreset("g-rhythm"), "removing the picked one from Sources leaves none picked");
                });
                Ui(() =>
                {
                    var with = Presets.All.Where(x => x.KeyCodes.Length > 0).ToList();
                    int bad = 0;
                    foreach (var x in with)
                    {
                        var its = (KeysView)x.Build(null, Colors.Red, true);
                        var mine = (KeysView)x.Build(new PresetUse { Id = x.Id, Keys = Enumerable.Range(0, x.KeyCodes.Length).Select(i => 0x70 + i).ToArray() }, Colors.Red, true);
                        if (x.KeyCodes.Any(k => KeysView.NameOf(k).Length == 0) || !x.KeyCodes.All(its.Keys.Contains) || mine.Keys.Any(k => k < 0x70 || k >= 0x70 + x.KeyCodes.Length)) { bad++; Say(x.Id); }
                    }
                    Check(with.Count > 100 && bad == 0 && Presets.All.Where(x => x.Group == "board" || x.Group == "mice" || x.Group == "clicks").All(x => x.KeyCodes.Length == 0), with.Count + " presets take your own keys, and every key of each can be changed");
                });
                Ui(() => { ov.AddPreset("km-dark"); w.OpenOverlay("preset:km-dark"); });
                Pump(0.6);
                Ui(() =>
                {
                    w.UpdateLayout();
                    string words = Words(w);
                    Check(Under<TextBlock>(w).Any(x => x.IsVisible && x.Text == "Mouse" && x.Style == UI.S("H2")) && words.Contains("Key colour"), "keys with a mouse let you pick the mouse and the colour of the keys");
                    var hit = MainWindow.Find(w.SearchIndex(), "presets", 5).FirstOrDefault();
                    Check(hit != null && hit.Title == "Keyboard and mouse presets", "Sovereign's search finds them (" + (hit == null ? "nothing" : hit.Title) + ")");
                    if (hit != null) w.GoTo(hit);
                    Check(w.Current == "overlays" && w.OverlayView == "cards" && w.Cards.Count == OverlayKind.All.Length, "and opens them");
                    w.CloseOverlay();
                });
                Pump(0.3);
                Ui(() => { w.SetTheme("light"); w.OpenKind("wasd"); p = w.Picker; });
                drawn();
                Pump(0.3);
                Ui(() => { w.UpdateLayout(); Picture(w, "presets-light.png"); w.CloseOverlay(); w.SetTheme(themeWas); });
                Pump(0.2);

                // ---- what the busiest ones cost to keep up with a fast mouse (they're drawn at most once a frame)
                Ui(() =>
                {
                    var v = (KeysView)Presets.Find("kp-light").Build(null, Colors.Red, false);
                    var t = Stopwatch.StartNew();
                    for (int i = 0; i < 8000; i++) v.Move(3 - i % 7, i % 5 - 2);
                    for (int i = 0; i < 200; i++) { v.Press(0x57, true); v.Press(0x57, false); v.Button(0, true); v.Button(0, false); }
                    Check(t.ElapsedMilliseconds < 400, "a second of an 8000 Hz mouse and 200 presses is taken in " + t.ElapsedMilliseconds + " ms");
                });
            }
            finally
            {
                Ui(() =>
                {
                    if (Themes.Light) { Themes.Apply("dark"); core.ApplyAccent(); }
                    S.Theme = themeWas;
                    if (w != null) w.Close();
                    core.Overlays = ovWas; core.Crosshair = crossWas; core.Music = musicWas;
                    OverlayScreen.Scale = scaleWas; OverlayScreen.Bounds = boundsWas;
                });
                S.SourceOrder = keep[0]; S.SourceLocks = keep[1]; S.Covers = keep[2]; S.LookSet = keep[3]; S.OverlayPresets = keep[4]; S.InputPlace = keep[5]; S.MousePlace = keep[6]; S.MousePicture = keep[7];
                S.InputOverlay = keepOn[0]; S.HandCam = keepOn[1]; S.StatsOverlay = keepOn[2]; S.KeyboardOverlay = keepOn[3]; S.WasdOverlay = keepOn[4]; S.MouseOverlay = keepOn[5]; S.SongOverlay = keepOn[6]; S.LyricsOverlay = keepOn[7]; S.BarsOverlay = keepOn[8];
            }
        }
    }
}
