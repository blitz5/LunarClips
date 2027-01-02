using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Sovereign
{
    /// <summary>ffmpeg.exe and ffprobe.exe live inside Sovereign.exe (compressed). Programs can't run from
    /// inside another file, so the first time they're needed they're unpacked to %LOCALAPPDATA%\Sovereign\bin\&lt;id&gt;,
    /// checked against their SHA-256, and reused after that. A new version of Sovereign with a newer ffmpeg
    /// unpacks into a new folder and removes the old one.</summary>
    static class Bundle
    {
        static readonly object gate = new object();
        static bool tried;
        static string dir;

        /// <summary>The folder holding the unpacked tools, or null if this build has none or unpacking failed.</summary>
        public static string Dir { get { lock (gate) { if (!tried) { tried = true; dir = Unpack(); } return dir; } } }

        static string Unpack()
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                string stamp;
                using (var s = asm.GetManifestResourceStream("bundle.stamp"))
                {
                    if (s == null) return null;   // a build without the tools inside
                    stamp = new StreamReader(s).ReadToEnd();
                }
                // one line per file: name size sha256
                var files = new System.Collections.Generic.List<string[]>();
                foreach (string l in stamp.Split('\n')) { string t = l.Trim(); if (t.Length > 0) files.Add(t.Split(' ')); }
                if (files.Count == 0) return null;

                string root = Path.Combine(Paths.Tools, "bin");
                string d = Path.Combine(root, files[0][2].Substring(0, 12).ToLowerInvariant());
                bool ok = true;
                foreach (var f in files) { var fi = new FileInfo(Path.Combine(d, f[0])); if (!fi.Exists || fi.Length != long.Parse(f[1])) ok = false; }

                if (!ok)
                {
                    Directory.CreateDirectory(d);
                    foreach (var f in files)
                    {
                        string target = Path.Combine(d, f[0]), part = target + ".part";
                        using (var res = asm.GetManifestResourceStream("bundle." + f[0] + ".gz"))
                        {
                            if (res == null) throw new Exception(f[0] + " is not inside this build");
                            using (var gz = new GZipStream(res, CompressionMode.Decompress))
                            using (var o = File.Create(part)) gz.CopyTo(o, 1 << 20);
                        }
                        string h;
                        using (var fs = File.OpenRead(part)) using (var sha = SHA256.Create()) h = Hex(sha.ComputeHash(fs));
                        if (!h.Equals(f[2], StringComparison.OrdinalIgnoreCase)) { File.Delete(part); throw new Exception(f[0] + " failed its checksum"); }
                        if (File.Exists(target)) File.Delete(target);
                        File.Move(part, target);
                    }
                    Log.Write("Unpacked the built-in ffmpeg to " + d);
                }
                foreach (string old in Directory.GetDirectories(root))
                    if (!old.Equals(d, StringComparison.OrdinalIgnoreCase)) { try { Directory.Delete(old, true); } catch { } }
                return d;
            }
            catch (Exception e)
            {
                Log.Write("Could not unpack the built-in ffmpeg: " + e.Message);
                return null;
            }
        }

        static string Hex(byte[] b)
        {
            var sb = new StringBuilder(b.Length * 2);
            foreach (byte x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }
    }
}
