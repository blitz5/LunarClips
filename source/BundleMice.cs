using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;

namespace Sovereign
{
    /// <summary>The built-in mice (PNG pictures with their text files) live inside Sovereign.exe as a zip.
    /// On first run they're unpacked to the mice folder so they show up as presets. Files the user put
    /// there already are never overwritten.</summary>
    static class BundleMice
    {
        public static void Unpack()
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using (var s = asm.GetManifestResourceStream("mice.zip"))
                {
                    if (s == null) return;
                    string folder = MicePhotos.Folder;
                    Directory.CreateDirectory(folder);
                    using (var zip = new ZipArchive(s, ZipArchiveMode.Read))
                        foreach (var entry in zip.Entries)
                        {
                            string target = Path.Combine(folder, entry.Name);
                            if (File.Exists(target)) continue;
                            using (var src = entry.Open())
                            using (var dst = File.Create(target))
                                src.CopyTo(dst);
                        }
                }
            }
            catch (Exception ex) { Log.Write("Built-in mice: " + ex.Message); }
        }
    }
}
