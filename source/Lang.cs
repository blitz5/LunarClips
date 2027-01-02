using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace Sovereign
{
    /// <summary>
    /// The app's words in another language. languages.txt has them, one a line: English first, then the others in the order
    /// below, with {n} and {m} where a number goes and {0} where a name does. Everything in the app is written in English; in another
    /// language the words are looked up as they go on the screen, and what isn't in the list stays English. In English
    /// nothing of this runs.
    /// </summary>
    static class Lang
    {
        public static readonly string[][] All =
        {
            new[] { "en", "English" }, new[] { "es", "Español" }, new[] { "pt", "Português" }, new[] { "fr", "Français" }, new[] { "de", "Deutsch" },
            new[] { "nl", "Nederlands" }, new[] { "ru", "Русский" }, new[] { "ar", "العربية" }, new[] { "ko", "한국어" }, new[] { "ja", "日本語" }, new[] { "zh", "简体中文" }
        };
        public static string Now { get; private set; }

        static Dictionary<string, string> words, small;     // small: the startup window's, which writes everything without capitals
        static List<Tuple<string, Regex, string>> parts;
        static readonly Dictionary<string, string> seen = new Dictionary<string, string>();
        static bool hooked;
        internal static SortedSet<string> Missed;      // for the sheets: what stayed English

        static Lang() { Now = "en"; }

        public static string Clean(string code) { return All.Any(a => a[0] == code) ? code : "en"; }

        public static void Apply(string code)
        {
            code = Clean(code);
            if (code == Now) return;
            lock (seen) seen.Clear();
            words = null;
            Now = "en";
            if (code == "en") return;
            try { Read(code, File()); }
            catch (Exception ex) { Log.Write("Language: " + ex.Message); words = null; return; }
            Now = code;
            Hook();
        }

        internal static string File()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("languages.txt"))
            using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
        }

        /// <summary>The lines of the list: English first, then the others in the order above.</summary>
        internal static IEnumerable<string[]> Lines(string file)
        {
            return file.Split('\n').Select(l => l.Trim('\r', '\uFEFF')).Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split('|').Select(p => p.Trim()).ToArray());
        }

        static void Read(string code, string file)
        {
            int at = Array.FindIndex(All, a => a[0] == code);
            var w = new Dictionary<string, string>();
            var low = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var some = new List<Tuple<string, Regex, string>>();
            foreach (var l in Lines(file))
            {
                if (l.Length <= at || l[at].Length == 0) continue;
                if (l[0].Contains("{"))
                {
                    var match = new Regex("^" + Regex.Escape(l[0]).Replace(@"\{0}", "(.+?)").Replace(@"\{n}", @"(\d.*?)").Replace(@"\{m}", @"(\d.*?)") + "$", RegexOptions.CultureInvariant);
                    some.Add(Tuple.Create(l[0], match, l[at]));
                }
                else { w[l[0]] = l[at]; low[l[0]] = l[at].ToLowerInvariant(); }
            }
            small = low; words = w;
            parts = some.OrderByDescending(p => p.Item1.Length).ToList();      // the one that says the most first
        }

        /// <summary>Arabic is read from the right.</summary>
        public static bool FromRight(string s) { return Now == "ar" && s.Any(c => c >= 0x0600 && c < 0x0700); }

        /// <summary>A piece of text as it goes on the screen.</summary>
        public static string T(string s)
        {
            if (words == null || string.IsNullOrEmpty(s) || s.Length < 2) return s;
            lock (seen)
            {
                string had;
                if (seen.TryGetValue(s, out had)) return had;
                if (seen.Count > 4000) seen.Clear();     // numbers that keep changing
                string to = Find(s, 0);
                if (Missed != null && to == s && s.Any(char.IsLetter)) Missed.Add(s);
                return seen[s] = to;
            }
        }

        static string Find(string s, int deep)
        {
            string got;
            if (s.Length > 0 && s[s.Length - 1] == Mine) return s;
            if (words.TryGetValue(s, out got)) return got;
            if (s == s.ToLowerInvariant() && small.TryGetValue(s, out got)) return got;
            if (s == s.ToUpperInvariant() && small.TryGetValue(s, out got)) return got.ToUpperInvariant();     // headings
            if (deep > 3) return s;
            string low = s == s.ToLowerInvariant() ? s : null;
            foreach (var p in parts)
            {
                int open = p.Item1.IndexOf('{');
                if (open > 0 && string.Compare(s, 0, p.Item1, 0, open, low == null ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) != 0) continue;
                var m = p.Item2.Match(s);
                bool lower = !m.Success && low != null;
                if (lower) m = Regex.Match(s, p.Item2.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (!m.Success) continue;
                string to = lower ? p.Item3.ToLowerInvariant() : p.Item3;
                int at = 1;
                foreach (Match hole in Regex.Matches(p.Item1, @"\{\w\}"))
                {
                    string with = m.Groups[at++].Value;
                    to = to.Replace(hole.Value, hole.Value == "{0}" ? with : Find(with, deep + 1));     // a name stays what it is
                }
                return to;
            }
            // a few pieces in a row
            foreach (string gap in new[] { "  \u00B7  ", " \u00B7 ", ", " })
                if (s.Contains(gap))
                {
                    var bits = s.Split(new[] { gap }, StringSplitOptions.None);
                    var done = bits.Select(b => Find(b, deep + 1)).ToArray();
                    if (gap != ", " ? done.Where((b, i) => b != bits[i]).Any() : done.Where((b, i) => b != bits[i]).Count() == bits.Length) return string.Join(gap, done);
                }
            return s;
        }

        /// <summary>Every piece of text in the app's windows goes through here on its way to the screen: Windows Presentation
        /// Foundation lets a property have one say about its value, and for text that's this. Put in place the first time
        /// another language is picked.</summary>
        static void Hook()
        {
            if (hooked) return;
            try
            {
                var about = TextBlock.TextProperty.GetMetadata(typeof(TextBlock));
                var field = typeof(PropertyMetadata).GetField("_coerceValueCallback", BindingFlags.NonPublic | BindingFlags.Instance);
                var before = (CoerceValueCallback)field.GetValue(about);
                field.SetValue(about, new CoerceValueCallback((o, v) =>
                {
                    var s = v as string;
                    if (s != null && words != null)
                    {
                        string to = T(s);
                        v = to;
                        var t = (TextBlock)o;
                        bool right = FromRight(to);
                        if (right != (t.FlowDirection == FlowDirection.RightToLeft))
                        {
                            // the words turn round, where they stand doesn't
                            t.FlowDirection = right ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                            if (t.TextAlignment == TextAlignment.Left) t.TextAlignment = TextAlignment.Right;
                            else if (t.TextAlignment == TextAlignment.Right) t.TextAlignment = TextAlignment.Left;
                        }
                    }
                    return before == null ? v : before(o, v);
                }));
                hooked = true;
            }
            catch (Exception ex) { Log.Write("Language: " + ex.Message); }
        }

        /// <summary>A name somebody gave something: a clip called "Home" stays that in every language.</summary>
        public static string Own(string s) { return words == null || string.IsNullOrEmpty(s) ? s : s + Mine; }
        const char Mine = '\u200B';     // takes no room

        /// <summary>What was written, whatever it turned into on the screen.</summary>
        public static string Written(TextBlock t) { return t.ReadLocalValue(TextBlock.TextProperty) as string ?? t.Text; }
    }
}
