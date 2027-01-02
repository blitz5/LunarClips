using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Sovereign
{
    /// <summary>What's playing: from Windows' media controls (Spotify, browsers, Apple Music and most other players).</summary>
    public class SongInfo
    {
        public string App = "", Title = "", Artist = "", Album = "";
        public TimeSpan Length, Position;
        public DateTime PositionAt = DateTime.UtcNow;   // when Position was true
        public bool Playing;
        public bool? Shuffle;           // null: the player doesn't say
        public string Repeat = "";      // "none", "one" or "all"; "": the player doesn't say
        public string Exe = "";         // the player's program, when it can be told: "spotify"
        public bool CanSeek;            // the player lets you jump in the song
        public bool Real = true;        // false: only words in its place, while nothing plays
        public ImageSource Art;

        public string Key { get { return App + "|" + Title + "|" + Artist; } }

        /// <summary>Where the song is now: its last known place, plus the time since if it's playing.</summary>
        public TimeSpan PositionNow()
        {
            var p = Position;
            if (Playing) p += DateTime.UtcNow - PositionAt;
            if (Length > TimeSpan.Zero && p > Length) p = Length;
            return p < TimeSpan.Zero ? TimeSpan.Zero : p;
        }

        public SongInfo Copy() { return (SongInfo)MemberwiseClone(); }

        /// <summary>The player's name, readable: "Spotify.exe" is Spotify, a store app's long id its last part.</summary>
        public static string AppName(string id)
        {
            string s = (id ?? "").Trim();
            int bang = s.IndexOf('!');
            if (bang > 0) { s = s.Substring(0, bang); int us = s.IndexOf('_'); if (us > 0) s = s.Substring(0, us); int dot = s.LastIndexOf('.'); if (dot >= 0) s = s.Substring(dot + 1); }
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            string low = s.ToLowerInvariant();
            if (low == "msedge") return "Edge";
            if (low == "chrome") return "Chrome";
            if (low == "firefox" || low == "308046b0af4a39cb") return "Firefox";
            if (low.StartsWith("brave")) return "Brave";
            if (low == "spotifymusic") return "Spotify";
            if (low == "zunemusic") return "Media Player";
            if (low == "applemusic" || low.StartsWith("appleinc.applemusic")) return "Apple Music";
            return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s.Substring(1) : "";
        }

        /// <summary>The program that plays it, as Windows lists it ("spotify"). "": can't tell.</summary>
        public static string ExeOf(string id)
        {
            string s = (id ?? "").Trim().ToLowerInvariant();
            if (s.EndsWith(".exe")) return Path.GetFileNameWithoutExtension(s.Substring(s.LastIndexOf('\\') + 1));
            switch (AppName(id))
            {
                case "Spotify": return "spotify";
                case "Edge": return "msedge";
                case "Chrome": return "chrome";
                case "Firefox": return "firefox";
                case "Brave": return "brave";
                case "Media Player": return "microsoft.media.player";
                case "Apple Music": return "applemusic";
            }
            foreach (string b in new[] { "opera", "vivaldi", "chrome", "msedge", "tidal", "deezer" }) if (s.StartsWith(b)) return b;
            return "";
        }

        public static bool IsBrowser(string app)
        {
            string a = (app ?? "").ToLowerInvariant();
            return new[] { "chrome", "edge", "firefox", "brave", "opera", "vivaldi", "arc" }.Any(b => a.Contains(b));
        }
    }

    /// <summary>Windows' media controls (GlobalSystemMediaTransportControls). Everything that touches them is here, so a
    /// Windows without them only loses the Music features.</summary>
    static class MediaSession
    {
        static global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager manager;
        public static string Problem = "";

        static T Wait<T>(global::Windows.Foundation.IAsyncOperation<T> op, int ms)
        {
            var done = new ManualResetEventSlim();
            op.Completed = (o, s) => { try { done.Set(); } catch (ObjectDisposedException) { } };
            if (!done.Wait(ms)) { try { op.Cancel(); } catch { } throw new TimeoutException("the player didn't answer"); }
            done.Dispose();
            return op.GetResults();
        }

        static global::Windows.Media.Control.GlobalSystemMediaTransportControlsSession Current()
        {
            if (manager == null) manager = Wait(global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync(), 5000);
            return manager.GetCurrentSession();
        }

        /// <summary>What's playing now, or null if nothing is. The cover is only read when the song changed.</summary>
        public static SongInfo Read(string lastKey)
        {
            try
            {
                var s = Current();
                Problem = "";
                if (s == null) return null;
                var props = Wait(s.TryGetMediaPropertiesAsync(), 4000);
                if (props == null) return null;
                var tl = s.GetTimelineProperties();
                var info = s.GetPlaybackInfo();
                var song = new SongInfo
                {
                    App = SongInfo.AppName(s.SourceAppUserModelId), Exe = SongInfo.ExeOf(s.SourceAppUserModelId),
                    Title = props.Title ?? "", Artist = props.Artist ?? "", Album = props.AlbumTitle ?? "",
                    Length = tl.EndTime - tl.StartTime,
                    Position = tl.Position - tl.StartTime,
                    PositionAt = tl.LastUpdatedTime.UtcDateTime,
                    Playing = info != null && info.PlaybackStatus == global::Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                };
                if (info != null && info.Controls != null)
                {
                    song.CanSeek = info.Controls.IsPlaybackPositionEnabled;
                    if (info.Controls.IsShuffleEnabled) song.Shuffle = info.IsShuffleActive;
                    if (info.Controls.IsRepeatEnabled && info.AutoRepeatMode != null) song.Repeat = info.AutoRepeatMode == global::Windows.Media.MediaPlaybackAutoRepeatMode.None ? "none" : info.AutoRepeatMode == global::Windows.Media.MediaPlaybackAutoRepeatMode.Track ? "one" : "all";
                }
                if (song.PositionAt.Year < 2000 || song.PositionAt > DateTime.UtcNow.AddSeconds(5)) song.PositionAt = DateTime.UtcNow;
                if (song.Title.Length == 0 && song.Artist.Length == 0) return null;
                if (song.Key != lastKey && props.Thumbnail != null)
                {
                    try { song.Art = Picture(props.Thumbnail); } catch (Exception ex) { Log.Write("Music cover: " + ex.Message); }
                }
                return song;
            }
            catch (Exception ex)
            {
                manager = null;   // ask again next time
                Problem = ex.Message;
                return null;
            }
        }

        static ImageSource Picture(global::Windows.Storage.Streams.IRandomAccessStreamReference r)
        {
            var st = Wait(r.OpenReadAsync(), 4000);
            ulong size = Math.Min(st.Size, 8UL << 20);
            var reader = new global::Windows.Storage.Streams.DataReader(st.GetInputStreamAt(0));
            uint n = Wait(reader.LoadAsync((uint)size), 4000);
            var bytes = new byte[n];
            reader.ReadBytes(bytes);
            reader.Dispose();
            st.Dispose();
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 200;
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }

        /// <summary>Goes to a time in the song.</summary>
        public static void Seek(TimeSpan to)
        {
            try
            {
                var s = Current();
                if (s == null) return;
                var tl = s.GetTimelineProperties();
                var at = tl.StartTime + to;
                if (tl.MaxSeekTime > tl.MinSeekTime) at = at < tl.MinSeekTime ? tl.MinSeekTime : at > tl.MaxSeekTime ? tl.MaxSeekTime : at;
                if (!Wait(s.TryChangePlaybackPositionAsync(at.Ticks), 3000)) Log.Write("Music: the player didn't go to " + at);
            }
            catch (Exception ex) { manager = null; Log.Write("Music position: " + ex.Message); }
        }

        /// <summary>Play or pause, the next song or the one before ("toggle", "next", "previous"), "shuffle" on or off, and
        /// "repeat": not, all of them, or this one.</summary>
        public static void Control(string what)
        {
            try
            {
                var s = Current();
                if (s == null) return;
                if (what == "toggle") Wait(s.TryTogglePlayPauseAsync(), 3000);
                else if (what == "next") Wait(s.TrySkipNextAsync(), 3000);
                else if (what == "previous") Wait(s.TrySkipPreviousAsync(), 3000);
                else if (what == "shuffle") Wait(s.TryChangeShuffleActiveAsync(s.GetPlaybackInfo().IsShuffleActive != true), 3000);
                else if (what == "repeat")
                {
                    var now = s.GetPlaybackInfo().AutoRepeatMode;
                    Wait(s.TryChangeAutoRepeatModeAsync(now == global::Windows.Media.MediaPlaybackAutoRepeatMode.List ? global::Windows.Media.MediaPlaybackAutoRepeatMode.Track
                        : now == global::Windows.Media.MediaPlaybackAutoRepeatMode.Track ? global::Windows.Media.MediaPlaybackAutoRepeatMode.None : global::Windows.Media.MediaPlaybackAutoRepeatMode.List), 3000);
                }
            }
            catch (Exception ex) { manager = null; Log.Write("Music control: " + ex.Message); }
        }
    }

    /// <summary>One line of synced lyrics.</summary>
    public class LyricLine
    {
        public TimeSpan At;
        public string Text;
    }

    /// <summary>A song's lyrics: synced lines, or just the words, or that it has none (instrumental).</summary>
    public class Lyrics
    {
        public List<LyricLine> Lines = new List<LyricLine>();
        public string Plain = "";
        public bool Instrumental;
        public bool Guessed;     // the words came without times: Lines has them spread over the song
        public bool Synced { get { return Lines.Count > 0; } }

        /// <summary>Words without times, spread over the song: longer lines get longer, and an empty line is a short break.</summary>
        public static List<LyricLine> Spread(string plain, TimeSpan length)
        {
            var list = new List<LyricLine>();
            var at = new List<double>();
            double sum = 0;
            foreach (string raw in (plain ?? "").Replace("\r", "").Split('\n'))
            {
                string text = raw.Trim();
                if (text.Length == 0) { if (list.Count > 0) sum += 8; continue; }
                if (text[0] == '[' && text[text.Length - 1] == ']') continue;   // [Chorus]
                at.Add(sum);
                list.Add(new LyricLine { Text = text });
                sum += 12 + Math.Min(60, text.Length);
            }
            bool known = length.TotalSeconds >= 20 && length.TotalHours < 1;
            double all = known ? length.TotalSeconds : list.Count * 3.5, start = all * 0.06, room = all * 0.88;     // most songs start and end without words
            for (int i = 0; i < list.Count; i++) list[i].At = TimeSpan.FromSeconds(start + room * at[i] / Math.Max(1, sum));
            return list;
        }

        /// <summary>Lines in LRC: "[mm:ss.xx] words", a line can have more than one time.</summary>
        public static List<LyricLine> ParseLrc(string lrc)
        {
            var list = new List<LyricLine>();
            var stamp = new Regex(@"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]");
            foreach (string raw in (lrc ?? "").Replace("\r", "").Split('\n'))
            {
                var times = new List<TimeSpan>();
                int at = 0;
                Match m;
                while ((m = stamp.Match(raw, at)).Success && m.Index == at)
                {
                    int min = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), sec = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    string frac = m.Groups[3].Value;
                    int ms = frac.Length == 0 ? 0 : int.Parse(frac, CultureInfo.InvariantCulture) * (frac.Length == 1 ? 100 : frac.Length == 2 ? 10 : 1);
                    times.Add(new TimeSpan(0, 0, min, sec, ms));
                    at = m.Index + m.Length;
                }
                if (times.Count == 0) continue;   // [ar:...] and other tags, or no time at all
                string text = raw.Substring(at).Trim();
                foreach (var t in times) list.Add(new LyricLine { At = t, Text = text });
            }
            return list.OrderBy(l => l.At).ToList();
        }

        /// <summary>The line being sung at a time: the last one that started, -1 before the first.</summary>
        public int IndexAt(TimeSpan t)
        {
            int lo = 0, hi = Lines.Count - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (Lines[mid].At <= t) { found = mid; lo = mid + 1; } else hi = mid - 1;
            }
            return found;
        }
    }

    /// <summary>Looks up lyrics on the free lyrics services that are there for any app to use, one after another until one has
    /// them: lrclib.net, lrcmux.dev (which asks Deezer, KuGou and YouTube Music) and lyrics.ovh (just the words, no times).
    /// Only used while lyrics are shown and Find lyrics is on; they get the song's name, artist, album and length, and Sovereign's name and
    /// version. Nothing else is sent.</summary>
    static class LyricsSource
    {
        public static string Base = "https://lrclib.net", More = "https://api.lrcmux.dev", Words = "https://api.lyrics.ovh";   // the self-test points them at a stand-in on this PC

        public static string UserAgent
        {
            get { var v = Assembly.GetExecutingAssembly().GetName().Version; return "Sovereign/" + v.Major + "." + v.Minor + "." + v.Build; }
        }

        /// <summary>The name and artist to look up. Videos often say "Artist - Song (Official Video)" by a channel
        /// called "Artist - Topic" or "ArtistVEVO": that's tidied up.</summary>
        public static void Clean(SongInfo s, out string title, out string artist)
        {
            title = (s.Title ?? "").Trim();
            artist = (s.Artist ?? "").Trim();
            artist = Regex.Replace(artist, @"\s*-\s*Topic$", "", RegexOptions.IgnoreCase);
            artist = Regex.Replace(artist, @"(?<=\S)VEVO$", "", RegexOptions.IgnoreCase).Trim();
            var dash = Dash.Match(title);
            if (dash.Success && (s.Album ?? "").Length == 0)
            {
                string a = title.Substring(0, dash.Index).Trim(), t = title.Substring(dash.Index + dash.Length).Trim();
                bool same = artist.Length > 0 && (a.IndexOf(artist, StringComparison.OrdinalIgnoreCase) >= 0 || artist.IndexOf(a, StringComparison.OrdinalIgnoreCase) >= 0);
                if (t.Length > 0 && (artist.Length == 0 || same || SongInfo.IsBrowser(s.App))) { artist = a; title = t; }
            }
            title = Tidy(title);
        }

        // between the artist and the song: a dash with a space on at least one side ("Jay-Z" is a name)
        static readonly Regex Dash = new Regex(@"(?<=\S)(\s+[-\u2013\u2014]\s*|\s*[-\u2013\u2014]\s+)(?=\S)");

        /// <summary>The song's name without what uploaders write around it: "(Official Video)", "(Prod. Someone)", "ft. Someone".</summary>
        static string Tidy(string title)
        {
            string t = Regex.Replace(title, @"\s*[\(\[][^\)\]]*\b(official|video|audio|lyrics?|visuali[sz]er|music video|hd|4k|remaster(ed)?|explicit|clean|free (dl|download)|out now)\b[^\)\]]*[\)\]]", "", RegexOptions.IgnoreCase);
            t = Regex.Replace(t, @"\s*[\(\[]\s*((feat|ft|prod|produced)\b|w/)[^\)\]]*([\)\]]|$)", "", RegexOptions.IgnoreCase);
            t = Regex.Replace(t, @"\s+(feat|ft)\.?\s.*$", "", RegexOptions.IgnoreCase);
            t = Regex.Replace(t, @"\s+(prod\.|prod\s+by|produced\s+by|prod\s).*$", "", RegexOptions.IgnoreCase);
            t = Regex.Replace(t, @"\s*\|.*$", "").Trim();
            return t.Length > 0 ? t : title.Trim();
        }

        /// <summary>The ways to read what's playing, the likeliest first: { song, artist }. On SoundCloud and YouTube the "artist"
        /// is who uploaded it, and the name can be "Artist - Song", "Song - Artist" or "Song - something else".</summary>
        public static List<string[]> Readings(SongInfo s)
        {
            string title, artist;
            Clean(s, out title, out artist);
            var list = new List<string[]>();
            Action<string, string> add = (t, a) =>
            {
                if (Plain(t).Length > 0 && !list.Any(x => Plain(x[0]) == Plain(t) && Plain(x[1]) == Plain(a))) list.Add(new[] { t, a });
            };
            add(title, artist);
            if (title.Length > 0 && list.Count == 0) list.Add(new[] { title, artist });   // a name made of signs only
            add(title, Regex.Split(artist, @"\s*(?:,|&|\+|/|\s+x\s+|\s+w/|\s+(?:feat|ft|with)\b\.?)\s*", RegexOptions.IgnoreCase)[0]);
            string whole = (s.Title ?? "").Trim();
            var dash = Dash.Match(whole);
            if (dash.Success && (s.Album ?? "").Length == 0 && SongInfo.IsBrowser(s.App))
            {
                string first = Tidy(whole.Substring(0, dash.Index)), rest = Tidy(whole.Substring(dash.Index + dash.Length));
                string by = Regex.Replace(Regex.Replace((s.Artist ?? "").Trim(), @"\s*-\s*Topic$", "", RegexOptions.IgnoreCase), @"(?<=\S)VEVO$", "", RegexOptions.IgnoreCase).Trim();
                add(first, rest);
                if (by.Length > 0) { add(first, by); add(rest, by); }
            }
            return list;
        }

        /// <summary>Letters and numbers only, small, without accents and anything in brackets: to see if two names are the same.</summary>
        static string Plain(string name)
        {
            string s = Regex.Replace(name ?? "", @"(?<=\S)\s*[\(\[][^\)\]]*[\)\]]", "").Normalize(NormalizationForm.FormD);
            return new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        }

        /// <summary>Is this the song, by one of these readings? The song's name has to be the same, and the artist (in part: "Artist - Topic").</summary>
        static bool Same(Dictionary<string, object> r, List<string[]> readings)
        {
            string song = Plain(Str(r, "trackName")), by = Plain(Str(r, "artistName"));
            return readings.Any(x =>
            {
                string t = Plain(x[0]), a = Plain(x[1]);
                if (t.Length == 0) return string.Equals(x[0], Str(r, "trackName").Trim(), StringComparison.OrdinalIgnoreCase);
                bool artist = a.Length == 0 || by == a || (a.Length > 2 && by.Contains(a)) || (by.Length > 2 && a.Contains(by));
                return artist && (song == t || (a.Length > 0 && (song == a + t || song == t + a)));
            });
        }

        /// <summary>Finds the song's lyrics: the exact song first (name, artist, album and length), then a search.
        /// Null with a reason if there are none.</summary>
        public static Lyrics Find(SongInfo s, out string status)
        {
            string title, artist;
            Clean(s, out title, out artist);
            if (title.Length == 0) { status = "This song has no name to look up"; return null; }
            int secs = (int)Math.Round(s.Length.TotalSeconds);
            bool lengthKnown = secs > 0 && secs < 3600;
            int code;
            string problem = null;
            if (artist.Length > 0 && lengthKnown && (s.Album ?? "").Length > 0)
            {
                var one = GetJson(Base + "/api/get?track_name=" + E(title) + "&artist_name=" + E(artist) + "&album_name=" + E(s.Album) + "&duration=" + secs, out code) as Dictionary<string, object>;
                var got = one != null ? FromRecord(one) : null;
                if (got != null && (got.Synced || got.Instrumental)) { status = ""; return got; }
                if (code != 200 && code != 404) problem = Problem("lrclib.net", code);
            }
            // by its name and artist, then the other ways to read it, then all the words at once: only until one is found
            var readings = Readings(s);
            var searches = readings.Select(x => "track_name=" + E(x[0]) + (x[1].Length > 0 ? "&artist_name=" + E(x[1]) : "")).ToList();
            if (artist.Length > 0) searches.Insert(1, "q=" + E(artist + " " + title));
            Lyrics words = null;   // not in time with the song: only if nothing better turns up
            foreach (string search in searches.Take(5))
            {
                if (problem != null) break;
                var found = GetJson(Base + "/api/search?" + search, out code) as object[];
                if (found == null && code != 200) { problem = Problem("lrclib.net", code); break; }
                var records = (found ?? new object[0]).OfType<Dictionary<string, object>>().Where(r => Same(r, readings)).ToList();
                Func<Dictionary<string, object>, double> off = r => lengthKnown ? Math.Abs(Num(r, "duration") - secs) : 0;
                var best = records.Where(r => Str(r, "syncedLyrics").Length > 0).OrderBy(off).FirstOrDefault()
                    ?? records.FirstOrDefault(r => off(r) <= 3 && (Bool(r, "instrumental") || Str(r, "plainLyrics").Length > 0));
                var lyrics = best != null ? FromRecord(best) : null;
                if (lyrics != null && lyrics.Synced) { status = ""; return lyrics; }
                words = words ?? lyrics;
            }
            // then the next site, for what isn't there in time with the song
            foreach (var x in readings.Take(2))
            {
                if (x[1].Length == 0 || (words != null && words.Instrumental)) break;
                var one = GetJson(More + "/compat/lrclib/api/get?track_name=" + E(x[0]) + "&artist_name=" + E(x[1]) + (lengthKnown ? "&duration=" + secs : ""), out code) as Dictionary<string, object>;
                if (one == null && code != 200 && code != 404) { problem = problem ?? Problem("lrcmux.dev", code); break; }
                var lyrics = one != null && Same(one, readings) ? FromRecord(one) : null;
                if (lyrics != null && lyrics.Synced) { status = ""; return lyrics; }
                words = words ?? lyrics;
            }
            // and last the one that only has the words
            foreach (var x in readings.Take(2))
            {
                if (x[1].Length == 0 || words != null) break;
                var one = GetJson(Words + "/v1/" + E(x[1]) + "/" + E(x[0]), out code) as Dictionary<string, object>;
                string text = one != null ? Str(one, "lyrics").Trim() : "";
                if (text.StartsWith("Paroles de la chanson")) text = text.Substring((text + "\n").IndexOf('\n')).Trim();   // its own heading, on some
                if (text.Length > 0) words = new Lyrics { Plain = text };
            }
            if (words == null && problem != null) { status = problem; return null; }
            if (words == null) { status = NotThere + title + (artist.Length > 0 ? " by " + artist : ""); return null; }
            status = "";
            if (words.Instrumental) { status = "Instrumental: no words to show"; return words; }
            words.Lines = Lyrics.Spread(words.Plain, s.Length);
            words.Guessed = true;
            if (words.Synced) return words;
            status = NotThere + title;
            return null;
        }

        public const string NotThere = "No lyrics found for ";
        static string Problem(string site, int code) { return site + (code == 0 ? " couldn't be reached" : " answered with an error (" + code + ")"); }

        static Lyrics FromRecord(Dictionary<string, object> r)
        {
            var l = new Lyrics { Instrumental = Bool(r, "instrumental"), Plain = Str(r, "plainLyrics") };
            l.Lines = Lyrics.ParseLrc(Str(r, "syncedLyrics"));
            if (!l.Synced && !l.Instrumental && l.Plain.Length == 0) return null;
            return l;
        }

        static string Str(Dictionary<string, object> r, string k) { object v; return r.TryGetValue(k, out v) && v is string ? (string)v : ""; }
        static bool Bool(Dictionary<string, object> r, string k) { object v; return r.TryGetValue(k, out v) && v is bool && (bool)v; }
        static double Num(Dictionary<string, object> r, string k)
        {
            object v;
            if (!r.TryGetValue(k, out v) || v == null) return -1000;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return -1000; }
        }

        static string E(string s) { return Uri.EscapeDataString(s ?? ""); }

        static object GetJson(string address, out int code)
        {
            code = 0;
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
                var req = (HttpWebRequest)WebRequest.Create(address);
                req.UserAgent = UserAgent;
                req.Accept = "application/json";
                req.Timeout = 8000;
                req.ReadWriteTimeout = 8000;
                req.Proxy = WebRequest.DefaultWebProxy;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    code = (int)resp.StatusCode;
                    return new JavaScriptSerializer { MaxJsonLength = 8 << 20 }.DeserializeObject(rd.ReadToEnd());
                }
            }
            catch (WebException ex)
            {
                var r = ex.Response as HttpWebResponse;
                if (r != null) { code = (int)r.StatusCode; r.Close(); }
                return null;
            }
            catch (Exception ex) { Log.Write("Lyrics: " + ex.Message); return null; }
        }
    }

    /// <summary>Keeps up with what's playing, once a second, only while something needs it (the Music page or a music
    /// overlay). Finds each song's lyrics once, by itself, while the lyrics overlay or the Music page shows them, unless you
    /// turned Find lyrics off.</summary>
    public class MusicMonitor
    {
        readonly Core core;
        readonly object gate = new object();
        readonly HashSet<string> users = new HashSet<string>();
        readonly Dictionary<string, Lyrics> found = new Dictionary<string, Lyrics>();
        readonly Dictionary<string, string> foundStatus = new Dictionary<string, string>();
        Thread thread;
        volatile bool running;
        SongInfo song;
        Lyrics lyrics;
        string lyricsFor = "", status = "";
        int generation;
        public int Lookups;   // how many times lyrics were looked up (for the self-test)

        public static Func<SongInfo> TestSource;                      // snapshots and the self-test: a made-up player
        public static Func<SongInfo, Lyrics> TestLyrics;              // and made-up lyrics: nothing is looked up
        public static Action<string> TestControl;

        public MusicMonitor(Core core) { this.core = core; }

        public SongInfo Song { get { lock (gate) return song == null ? null : song.Copy(); } }
        public Lyrics Lyrics { get { lock (gate) return lyrics; } }
        public string LyricsStatus { get { lock (gate) return status; } }

        public bool Running { get { return running; } }

        public void Need(string who)
        {
            lock (users) users.Add(who);
            if (running) return;
            running = true;
            thread = new Thread(Loop) { IsBackground = true, Name = "Music", Priority = ThreadPriority.BelowNormal };
            thread.Start();
        }

        public void Release(string who)
        {
            lock (users) { users.Remove(who); if (users.Count > 0) return; }
            running = false;
        }

        /// <summary>Find lyrics was turned on or off: look again (or forget them).</summary>
        public void LyricsSettingChanged()
        {
            lock (gate) { lyricsFor = ""; generation++; }
            Poll();
        }

        public void Control(string what)
        {
            if (TestControl != null) { TestControl(what); return; }
            ThreadPool.QueueUserWorkItem(_ => { MediaSession.Control(what); Thread.Sleep(250); Poll(); });
        }

        /// <summary>Goes to a time in the song. It shows there at once; the player is given two seconds to say it did.</summary>
        public void Seek(TimeSpan to)
        {
            lock (gate)
            {
                if (song == null || !song.CanSeek) return;
                if (to < TimeSpan.Zero) to = TimeSpan.Zero;
                if (to > song.Length) to = song.Length;
                song = song.Copy();
                song.Position = soughtTo = to;
                song.PositionAt = soughtAt = DateTime.UtcNow;
                soughtIn = song.Key;
            }
            if (TestControl != null) { TestControl("seek " + to.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)); return; }
            ThreadPool.QueueUserWorkItem(_ => { MediaSession.Seek(to); Thread.Sleep(250); Poll(); });
        }
        string soughtIn = "";
        TimeSpan soughtTo;
        DateTime soughtAt;

        void Loop()
        {
            while (running)
            {
                Poll();
                for (int t = 0; t < 1000 && running; t += 50) Thread.Sleep(50);
            }
        }

        public void Poll()
        {
            try
            {
                string last;
                lock (gate) last = song != null ? song.Key : "";
                var s = TestSource != null ? TestSource() : MediaSession.Read(last);
                lock (gate)
                {
                    if (s != null && song != null && s.Key == song.Key && s.Art == null) s.Art = song.Art;   // the cover is read once per song
                    if (s != null && s.Key == soughtIn && s.PositionAt < soughtAt && (DateTime.UtcNow - soughtAt).TotalSeconds < 2) { s.Position = soughtTo; s.PositionAt = soughtAt; }
                    song = s;
                }
                LookUp(s);
            }
            catch (Exception ex) { Log.Write("Music: " + ex.Message); }
        }

        /// <summary>Whether something shows lyrics now. With only the player on your screen, no song's name is sent anywhere.</summary>
        bool Shown { get { lock (users) return core.S.LyricsOverlay || users.Count == 0 || users.Any(u => u != "overlays"); } }

        void LookUp(SongInfo s)
        {
            if (core.S.LyricsOn && !Shown)
            {
                lock (gate) { lyrics = null; status = ""; lyricsFor = ""; }
                return;
            }
            if (!core.S.LyricsOn)
            {
                lock (gate) { lyrics = null; status = "Lyrics are off"; lyricsFor = ""; }
                return;
            }
            if (s == null) { lock (gate) { lyrics = null; status = "Nothing's playing"; lyricsFor = ""; } return; }
            string key = s.Key + "|" + Math.Round(s.Length.TotalSeconds);
            int gen;
            lock (gate)
            {
                if (key == lyricsFor) return;
                lyricsFor = key;
                gen = ++generation;
                Lyrics had;
                if (found.TryGetValue(key, out had)) { lyrics = had; status = foundStatus[key]; return; }
                lyrics = null;
                status = "Looking for lyrics…";
            }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string why;
                Lyrics l;
                Interlocked.Increment(ref Lookups);
                if (TestLyrics != null) { l = TestLyrics(s); why = l == null ? LyricsSource.NotThere + s.Title : ""; }
                else l = LyricsSource.Find(s, out why);
                lock (gate)
                {
                    bool keep = l != null || why.StartsWith(LyricsSource.NotThere);   // don't remember a failed connection
                    if (keep) { found[key] = l; foundStatus[key] = why; }
                    if (gen != generation) return;   // the song changed while it looked
                    lyrics = l;
                    status = why;
                }
            });
        }
    }

    partial class MainWindow
    {
        public static string Clock(TimeSpan t)
        {
            int s = (int)Math.Max(0, t.TotalSeconds);
            return s >= 3600 ? (s / 3600) + ":" + (s / 60 % 60).ToString("00") + ":" + (s % 60).ToString("00") : (s / 60) + ":" + (s % 60).ToString("00");
        }

        internal MusicStack Panels;     // the three panels on the Music page

        /// <summary>The Music page: the player, the visualizer and the lyrics, alive and with keys that work. Beside them: which
        /// of them are on your screen, how they look, and the lyrics' settings.</summary>
        FrameworkElement MusicPage()
        {
            var S = core.S;
            var music = core.Music;
            var ov = core.Overlays;
            StackPanel body;
            var page = Page("Music", "What's playing on your PC, on your screen and in your clips.", out body);
            var two = new Grid();
            two.ColumnDefinitions.Add(new ColumnDefinition());
            two.ColumnDefinitions.Add(new ColumnDefinition());
            two.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            two.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.Children.Add(two);

            // ---- the panels
            var stage = new Border { Background = CloseUp.Back, BorderBrush = UI.B("LineBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(22, 20, 22, 20), VerticalAlignment = VerticalAlignment.Top };
            two.Children.Add(stage);
            var switches = new Dictionary<string, CheckBox>();
            string drawn = null;
            Action draw = () =>
            {
                string sig = S.MusicLook + core.AccentColor;
                if (sig == drawn) return;
                drawn = sig;
                var st = new MusicStack(core, Overlays.MusicIds, true, true);
                st.Song.Clicked += what =>
                {
                    CheckBox box;
                    if (switches.TryGetValue(what, out box)) box.IsChecked = box.IsChecked != true;     // that panel, on or off your screen
                    else music.Control(what);
                    st.Step(true);
                };
                st.Song.Sought += to => { music.Seek(to); st.Step(true); };
                st.Lyrics.MouseWheel += (s, e) => { if (st.Lyrics.CanPeek) { st.Lyrics.Peek(e.Delta < 0 ? 1 : -1); e.Handled = true; } };
                stage.Child = new Viewbox { Child = st, Stretch = Stretch.Uniform, MaxWidth = 380 };
                Panels = st;
            };
            draw();

            // ---- what's on your screen
            var side = new StackPanel();
            two.Children.Add(side);
            Func<string, string, Border> turn = (id, words) =>
            {
                var box = UI.Toggle(ov.IsOn(id), v => { if (ov.IsOn(id) != v) { ov.SetOn(id, v); Changed(); } });
                switches[id] = box;
                return UI.Row(Overlays.WindowName(id), words, box);
            };
            var first = UI.Section("On your screen");
            first.Margin = new Thickness(first.Margin.Left, 2, 0, first.Margin.Bottom);
            side.Children.Add(first);
            side.Children.Add(turn(Overlays.SongId, null));
            side.Children.Add(turn(Overlays.BarsId, null));
            side.Children.Add(turn(Overlays.LyricsId, null));
            side.Children.Add(UI.Row("Size and place", null, UI.Btn("Set up", "Btn", () => OpenKind(Overlays.MusicKind), "\uE7C2")));

            side.Children.Add(UI.Section("How they look"));
            side.Children.Add(UI.Row("Frame", null, MusicLooks(() => { Changed(); draw(); })));
            side.Children.Add(UI.Row("Colour", null, Swatches(S.Accent, null, c => { ColourAll(c); draw(); Reload(); }, null)));

            // ---- lyrics
            side.Children.Add(UI.Section("Lyrics"));
            side.Children.Add(UI.Row("Find lyrics", "Sends each song's name, artist, album and length to lrclib.net, lrcmux.dev and lyrics.ovh.",
                UI.Toggle(S.LyricsOn, v => { S.LyricsOn = v; Changed(); music.LyricsSettingChanged(); })));
            const string inTime = " ", aGuess = "This song's words came without times: it's a guess.";
            var timing = UI.Row("Timing", inTime, UI.SliderBox(-3, 3, S.LyricsOffsetMs / 1000.0, 0.1,
                v => Math.Abs(v) < 0.05 ? "On time" : (v > 0 ? "+" : "−") + Math.Abs(v).ToString("0.0") + " s", v => { S.LyricsOffsetMs = (int)Math.Round(v * 1000); Changed(); }, 140));
            side.Children.Add(timing);
            var timingSays = UI.RowDesc(timing);
            Action tell = () => { var l = music.Lyrics; string say = l != null && l.Guessed ? aGuess : inTime; UI.Say(timingSays, say); };
            tell();
            UI.GroupRows(side, true, null);

            // beside each other where there's room, or else under each other
            bool? beside = null;
            Action layout = () =>
            {
                bool wide = body.ActualWidth <= 0 || body.ActualWidth >= 800;
                if (beside == wide) return;
                beside = wide;
                two.ColumnDefinitions[0].Width = wide ? new GridLength(426) : new GridLength(1, GridUnitType.Star);
                two.ColumnDefinitions[1].Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
                Grid.SetColumn(side, wide ? 1 : 0);
                Grid.SetRow(side, wide ? 0 : 1);
                side.Margin = wide ? new Thickness(16, 0, 0, 0) : new Thickness(0, 14, 0, 0);
            };
            layout();
            body.SizeChanged += (s, e) => layout();
            pageTick = () => { draw(); tell(); foreach (var kv in switches) if (kv.Value.IsChecked != ov.IsOn(kv.Key)) kv.Value.IsChecked = ov.IsOn(kv.Key); };   // changed from the tray, say
            return page;
        }

        /// <summary>The two looks the music panels come in.</summary>
        FrameworkElement MusicLooks(Action changed)
        {
            return UI.Segmented(new[] { new[] { MusicPanel.Names, "Names" }, new[] { MusicPanel.Shine, "Shine" } }, core.S.MusicLook, v => { core.Overlays.SetMusicLook(v); changed(); });
        }

        /// <summary>The music overlays' properties on the Overlays page.</summary>
        void MusicProperties(StackPanel body, string id, Action apply)
        {
            if (id == Overlays.LyricsId && !core.S.LyricsOn)
            {
                var r = UI.Row("Lyrics are off", "Turned on, each song's name, artist, album and length go to free lyrics sites.", UI.Btn("Turn on", "Btn", () => { core.S.LyricsOn = true; if (core.Music != null) core.Music.LyricsSettingChanged(); apply(); OverlaysChanged(); }));
                UI.RowDesc(r).Foreground = UI.B("WarnBrush");
                body.Children.Add(r);
            }
            else body.Children.Add(UI.Row("What's playing", "?From Spotify, your browser, Apple Music and most other players. Hidden while nothing plays.", UI.Btn("Open Music", "Btn", () => Navigate("music"), "\uEC4F")));
            body.Children.Add(UI.Row("Frame, for all three", null, MusicLooks(() => { apply(); OverlaysChanged(); })));
        }
    }
}
