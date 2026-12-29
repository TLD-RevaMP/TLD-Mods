using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using BepInEx;

namespace Biomes
{
    /// The trees' models and textures: one compressed file, Biomes.art, inside the DLL (built by Tools/packart.py; a file
    /// of that name in plugins/Biomes is used instead, for development),
    /// so the packs' stock-photo textures ship only inside the mod, never as loose images (their terms; credits in
    /// CREDITS.md). Without it (development), the loose TreePacks folder. Paths are full paths under PackTrees.Root.
    public static class Art
    {
        /// A data file of the mod: plugins/Biomes/<name> when it is there (development), else the copy inside the DLL; null: neither.
        internal static Stream Data(string name, out string from)
        {
            from = Path.Combine(Paths.PluginPath, "Biomes", name);
            if (File.Exists(from)) return File.OpenRead(from);
            from = name + " in the DLL";
            return typeof(Art).Assembly.GetManifestResourceStream(name);
        }

        static Dictionary<string, byte[]> _files;
        static bool _tried;
        static readonly object _lock = new object();
        public static string Source = "";

        /// Read once, by whichever thread asks first (PackTrees reads the models ahead on a worker); the others wait.
        static bool Packed()
        {
            if (System.Threading.Volatile.Read(ref _tried)) return _files != null;
            lock (_lock)
            {
                if (_tried) return _files != null;
                bool r = Unpack();
                System.Threading.Volatile.Write(ref _tried, true);
                return r;
            }
        }

        static bool Unpack()
        {
            try
            {
                using (var fs = Data("Biomes.art", out string from))
                {
                    if (fs == null) { Source = "folder " + PackTrees.Root; return false; }
                    var head = new byte[13];
                    if (fs.Read(head, 0, 13) != 13 || Encoding.ASCII.GetString(head, 0, 9) != "BIOMESART" || BitConverter.ToUInt32(head, 9) != 1)
                    { Source = "bad " + from; Plugin.Log.LogError("trees: " + from + " is not a Biomes art file (version 1)"); return false; }
                    using (var z = new DeflateStream(fs, CompressionMode.Decompress))
                    using (var r = new BinaryReader(z))
                    {
                        int n = r.ReadInt32();
                        var files = new Dictionary<string, byte[]>(n, StringComparer.Ordinal);
                        for (int i = 0; i < n; i++)
                        {
                            string name = Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32()));
                            files[name] = r.ReadBytes(r.ReadInt32());
                        }
                        _files = files; Source = from + " (" + files.Count + " files)";
                    }
                }
                Plugin.Log.LogInfo("trees: " + Source);
                return true;
            }
            catch (Exception e) { _files = null; Source = "failed: " + e.Message; Plugin.Once("art file", e); return false; }
        }

        /// The art file's names (null when there is no art file: development, loose folder).
        public static IEnumerable<string> Names => Packed() ? _files.Keys : null;

        /// The art file's name for a full path under PackTrees.Root: relative, '/' separated, ".." folded.
        public static string Key(string path)
        {
            string root = PackTrees.Root;
            string rel = path.StartsWith(root, StringComparison.Ordinal) ? path.Substring(root.Length) : path;
            var parts = new List<string>();
            foreach (var p in rel.Replace('\\', '/').Split('/'))
            {
                if (p.Length == 0 || p == ".") continue;
                if (p == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); continue; }
                parts.Add(p);
            }
            return string.Join("/", parts);
        }

        public static bool Exists(string path) => Packed() ? _files.ContainsKey(Key(path)) : File.Exists(path);

        public static byte[] Bytes(string path) => Packed() ? (_files.TryGetValue(Key(path), out var b) ? b : null) : File.ReadAllBytes(path);

        public static IEnumerable<string> Lines(string path)
        {
            if (!Packed()) return File.ReadLines(path);
            var b = Bytes(path);
            if (b == null) return new string[0];
            return Encoding.UTF8.GetString(b).Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
        }
    }
}
