using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace HomebrewRadio.Core
{
    public enum StationKind { Music, Stream, Empty }

    /// A station found in the Homebrew Radio folder: one subfolder of the root.
    public sealed class StationDef
    {
        /// The subfolder's name: stable, the key of its settings in the config.
        public string Id;
        /// station.txt's name, else the folder's.
        public string Name;
        public string Folder;
        public StationKind Kind;
        /// Music stations: playable files, in playlist order when a playlist of local files is there, else by path.
        public List<string> Tracks = new List<string>();
        /// Music files a converter could make playable (.m4a, .wma, ...), kept apart from segment libraries.
        public List<string> MusicConvertible = new List<string>();
        /// Files a converter could make playable (music and effective segment libraries).
        public List<string> Convertible = new List<string>();
        /// Stream stations: the URLs to try, in order.
        public List<string> Streams = new List<string>();
        /// Effective segment libraries: the station's own Commercials/Talk/Segues folder when it has audio, else the
        /// shared root folder's. Playable files in order; convertible ones are listed separately.
        public List<string> Commercials = new List<string>(), Talk = new List<string>(), Segues = new List<string>();
        public List<string> CommercialsConvertible = new List<string>(), TalkConvertible = new List<string>(), SeguesConvertible = new List<string>();
        /// A top-level playlist of local files sets the exact track list (automatic insertion off unless set in station.txt).
        public bool ExplicitPlaylist;
        public StationSettings Settings = new StationSettings();
        /// Skipped files by extension (".txt" excluded), for the station's status line.
        public SortedDictionary<string, int> Skipped = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        /// Playlist entries naming files that don't exist.
        public int Missing;
        /// The newest modified time in the folder tree when scanned (a rescan is needed when it changes).
        public DateTime Stamp;

        public int MusicFileCount => Tracks.Count + MusicConvertible.Count;
        public bool SingleFileStation => !ExplicitPlaylist && MusicFileCount == 1;
        /// Normal music folders get default insertion rules when a library exists; playlists and single-file stations
        /// only insert segments when station.txt says so.
        public bool AutoSegments => !ExplicitPlaylist && MusicFileCount > 1;
        /// A playlist of local files starts in its listed order; other stations shuffle by default.
        public Order DefaultOrder => ExplicitPlaylist ? Order.InOrder : Order.Shuffle;

        public int SegmentCount(ItemKind kind)
        {
            switch (kind)
            {
                case ItemKind.Commercial: return Commercials.Count + CommercialsConvertible.Count;
                case ItemKind.Talk: return Talk.Count + TalkConvertible.Count;
                case ItemKind.Segue: return Segues.Count + SeguesConvertible.Count;
                default: return MusicFileCount;
            }
        }

        /// The station's effective rule: station.txt's value when valid, else the default for its kind/libraries.
        public SegmentRule RuleFor(ItemKind kind)
        {
            var set = kind == ItemKind.Commercial ? Settings.Commercials : kind == ItemKind.Talk ? Settings.Talk : kind == ItemKind.Segue ? Settings.Segues : null;
            if (set != null) return set;
            if (!AutoSegments || SegmentCount(kind) <= 0) return SegmentRule.Off;
            switch (kind)
            {
                case ItemKind.Commercial: return SegmentRule.EverySongs(3);
                case ItemKind.Talk: return SegmentRule.EverySongs(6);
                case ItemKind.Segue: return SegmentRule.BetweenSongs();
                default: return SegmentRule.Off;
            }
        }

        /// All source audio of the station's effective libraries, for fingerprints/queueing.
        public IEnumerable<string> AllSourceAudio()
        {
            foreach (var f in Tracks) yield return f;
            foreach (var f in MusicConvertible) yield return f;
            foreach (var f in Commercials) yield return f;
            foreach (var f in CommercialsConvertible) yield return f;
            foreach (var f in Talk) yield return f;
            foreach (var f in TalkConvertible) yield return f;
            foreach (var f in Segues) yield return f;
            foreach (var f in SeguesConvertible) yield return f;
        }

        public string Status()
        {
            string s = Kind == StationKind.Stream ? "stream (" + Streams.Count + " address" + (Streams.Count == 1 ? "" : "es") + ")" :
                       Kind == StationKind.Music ? Tracks.Count + " track" + (Tracks.Count == 1 ? "" : "s") : "no music found";
            if (Convertible.Count > 0) s += ", " + Convertible.Count + " to convert";
            if (Kind != StationKind.Stream)
            {
                int c = SegmentCount(ItemKind.Commercial), t = SegmentCount(ItemKind.Talk), g = SegmentCount(ItemKind.Segue);
                if (c > 0) s += ", " + c + " commercial" + (c == 1 ? "" : "s");
                if (t > 0) s += ", " + t + " talk";
                if (g > 0) s += ", " + g + " segue" + (g == 1 ? "" : "s");
            }
            if (Skipped.Count > 0) s += ", skipped " + string.Join(" ", Skipped.Select(kv => kv.Value + " " + kv.Key));
            if (Missing > 0) s += ", " + Missing + " missing from the playlist";
            return s;
        }
    }

    /// Reads the Homebrew Radio folder: every visible subfolder is a station except the reserved shared segment
    /// folders Commercials, Talk and Segues (case-insensitive). Plain file reads: call it on a worker thread.
    public static class Library
    {
        public const string ReadmeName = "README.txt";

        internal sealed class AudioSet
        {
            public readonly List<string> Playable = new List<string>();
            public readonly List<string> Convertible = new List<string>();
            public bool Empty => Playable.Count == 0 && Convertible.Count == 0;
        }

        internal sealed class Shared
        {
            public AudioSet Commercials, Talk, Segues;
            public AudioSet For(ItemKind kind) => kind == ItemKind.Commercial ? Commercials : kind == ItemKind.Talk ? Talk : Segues;
        }

        public static List<StationDef> Scan(string root)
        {
            var list = new List<StationDef>();
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return list;
            string[] dirs;
            try { dirs = Directory.GetDirectories(root); } catch { return list; }
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
            var shared = ScanShared(root);
            foreach (var d in dirs)
            {
                var name = Path.GetFileName(d);
                if (name.StartsWith(".")) continue;   // hidden folders
                if (ReservedKind(name, out _)) continue;   // shared segment library, not a station
                try { list.Add(ScanStation(d, shared)); } catch { /* an unreadable folder is no station */ }
            }
            return list;
        }

        static Shared ScanShared(string root)
        {
            var shared = new Shared { Commercials = new AudioSet(), Talk = new AudioSet(), Segues = new AudioSet() };
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return shared;
            string[] dirs;
            try { dirs = Directory.GetDirectories(root); } catch { return shared; }
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
            foreach (var d in dirs)
            {
                if (!ReservedKind(Path.GetFileName(d), out var kind)) continue;
                if (shared.For(kind).Empty)
                {
                    var got = ScanAudioLibrary(d);
                    if (kind == ItemKind.Commercial) shared.Commercials = got;
                    else if (kind == ItemKind.Talk) shared.Talk = got;
                    else shared.Segues = got;
                }
            }
            return shared;
        }

        static bool ReservedKind(string name, out ItemKind kind)
        {
            if (string.Equals(name, "Commercials", StringComparison.OrdinalIgnoreCase)) { kind = ItemKind.Commercial; return true; }
            if (string.Equals(name, "Talk", StringComparison.OrdinalIgnoreCase)) { kind = ItemKind.Talk; return true; }
            if (string.Equals(name, "Segues", StringComparison.OrdinalIgnoreCase)) { kind = ItemKind.Segue; return true; }
            kind = ItemKind.Music; return false;
        }

        /// Audio files of one segment library folder (any depth; a top-level playlist of local files sets its order;
        /// stream URLs are skipped).
        static AudioSet ScanAudioLibrary(string folder)
        {
            var res = new AudioSet();
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return res;
            var files = Walk(folder).ToList();
            files.Sort(StringComparer.OrdinalIgnoreCase);
            var ordered = new List<string>();
            foreach (var f in files.Where(f => IsTop(folder, f) && Formats.IsPlaylist(f)))
            {
                foreach (var e in Playlists.Parse(Path.GetFileName(f), SafeRead(f), folder))
                {
                    if (e.IsUrl) continue;   // no streams in segment libraries
                    if (!File.Exists(e.Location)) continue;
                    if (!ordered.Contains(e.Location) && (Formats.IsPlayable(e.Location) || Formats.IsConvertible(e.Location))) ordered.Add(e.Location);
                }
            }
            if (ordered.Count > 0)
            {
                foreach (var f in ordered) { if (Formats.IsPlayable(f)) res.Playable.Add(f); else if (Formats.IsConvertible(f)) res.Convertible.Add(f); }
            }
            else
            {
                foreach (var f in files)
                {
                    if (Formats.IsPlayable(f)) res.Playable.Add(f);
                    else if (Formats.IsConvertible(f)) res.Convertible.Add(f);
                }
            }
            return res;
        }

        public static StationDef ScanStation(string folder)
        {
            Shared shared = null;
            try
            {
                var full = Path.GetFullPath(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                var parent = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(parent) && !ReservedKind(Path.GetFileName(full), out _)) shared = ScanShared(parent);
            }
            catch { }
            return ScanStation(folder, shared ?? new Shared { Commercials = new AudioSet(), Talk = new AudioSet(), Segues = new AudioSet() });
        }

        internal static StationDef ScanStation(string folder, Shared shared)
        {
            var st = new StationDef { Id = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), Folder = folder };
            st.Name = st.Id;
            var stamp = Directory.GetLastWriteTimeUtc(folder);
            var files = new List<string>();
            foreach (var f in Walk(folder))
            {
                files.Add(f);
                var t = File.GetLastWriteTimeUtc(f);
                if (t > stamp) stamp = t;
            }
            files.Sort(StringComparer.OrdinalIgnoreCase);
            st.Stamp = stamp;

            // a station's own Commercials/Talk/Segues subfolders override the shared libraries and are not its music
            var overrideDirs = new Dictionary<ItemKind, string>();
            try
            {
                var dirs = Directory.GetDirectories(folder);
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                foreach (var d in dirs) if (ReservedKind(Path.GetFileName(d), out var kind) && !overrideDirs.ContainsKey(kind)) overrideDirs[kind] = d;
            }
            catch { }
            var musicFiles = files.Where(f => !overrideDirs.Values.Any(d => IsUnder(f, d))).ToList();

            var settingsFile = musicFiles.FirstOrDefault(f => IsTop(folder, f) && Path.GetFileName(f).Equals(Formats.StationFile, StringComparison.OrdinalIgnoreCase));
            if (settingsFile != null) st.Settings = StationSettings.Parse(SafeRead(settingsFile));
            if (!string.IsNullOrWhiteSpace(st.Settings.Name)) st.Name = st.Settings.Name.Trim();

            // playlists and link files directly in the station's folder
            var urls = new List<string>();
            var orderedPlayable = new List<string>();
            var orderedConvertible = new List<string>();
            var orderedAny = new List<string>();
            foreach (var f in musicFiles.Where(f => IsTop(folder, f)))
            {
                var fn = Path.GetFileName(f);
                bool streamTxt = fn.Equals(Formats.StreamFile, StringComparison.OrdinalIgnoreCase);
                if (!streamTxt && !Formats.IsPlaylist(f)) continue;
                foreach (var e in Playlists.Parse(streamTxt ? ".m3u" : fn, SafeRead(f), folder))
                {
                    if (e.IsUrl) { if (!urls.Contains(e.Location)) urls.Add(e.Location); }
                    else if (File.Exists(e.Location) && Formats.IsPlayable(e.Location))
                    {
                        if (!orderedAny.Contains(e.Location)) { orderedAny.Add(e.Location); orderedPlayable.Add(e.Location); }
                    }
                    else if (File.Exists(e.Location) && Formats.IsConvertible(e.Location))
                    {
                        if (!orderedAny.Contains(e.Location)) { orderedAny.Add(e.Location); orderedConvertible.Add(e.Location); }
                    }
                    else st.Missing++;
                }
            }
            st.ExplicitPlaylist = orderedAny.Count > 0;

            foreach (var f in musicFiles)
            {
                var fn = Path.GetFileName(f);
                if (Formats.IsPlayable(f)) { if (!st.ExplicitPlaylist) st.Tracks.Add(f); }
                else if (Formats.IsConvertible(f)) { if (!st.ExplicitPlaylist) st.MusicConvertible.Add(f); }
                else if (Formats.IsPlaylist(f) || fn.Equals(Formats.StationFile, StringComparison.OrdinalIgnoreCase) ||
                         fn.Equals(Formats.StreamFile, StringComparison.OrdinalIgnoreCase)) { }
                else
                {
                    var ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext == "" || ext == ".txt" || ext == ".jpg" || ext == ".jpeg" || ext == ".png" || ext == ".ini" || ext == ".db" || ext == ".nfo" || ext == ".cue" || ext == ".log") continue;   // covers, notes
                    st.Skipped.TryGetValue(ext, out int n); st.Skipped[ext] = n + 1;
                }
            }
            if (st.ExplicitPlaylist) { st.Tracks.AddRange(orderedPlayable); st.MusicConvertible.AddRange(orderedConvertible); }

            // effective segment libraries: the station's own if it has audio, else the shared root folder's
            foreach (var kind in new[] { ItemKind.Commercial, ItemKind.Talk, ItemKind.Segue })
            {
                AudioSet set = null;
                if (overrideDirs.TryGetValue(kind, out var dir)) { var own = ScanAudioLibrary(dir); if (!own.Empty) set = own; }
                if (set == null && shared != null) set = shared.For(kind);
                if (set == null) set = new AudioSet();
                var play = kind == ItemKind.Commercial ? st.Commercials : kind == ItemKind.Talk ? st.Talk : st.Segues;
                var conv = kind == ItemKind.Commercial ? st.CommercialsConvertible : kind == ItemKind.Talk ? st.TalkConvertible : st.SeguesConvertible;
                play.AddRange(set.Playable); conv.AddRange(set.Convertible);
            }
            st.Convertible.AddRange(st.MusicConvertible);
            st.Convertible.AddRange(st.CommercialsConvertible);
            st.Convertible.AddRange(st.TalkConvertible);
            st.Convertible.AddRange(st.SeguesConvertible);
            st.Convertible = st.Convertible.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            // a stream station when a link names a stream (it wins over music files next to it: the folder says so)
            if (urls.Count > 0) { st.Kind = StationKind.Stream; st.Streams = urls; }
            else st.Kind = st.Tracks.Count > 0 || st.MusicConvertible.Count > 0 ? StationKind.Music : StationKind.Empty;
            return st;
        }

        /// The newest modified time under a station folder: cheap enough to poll every half minute on a worker thread.
        public static DateTime Stamp(string folder)
        {
            var stamp = Directory.GetLastWriteTimeUtc(folder);
            foreach (var d in Directory.GetDirectories(folder, "*", SearchOption.AllDirectories))
            {
                var t = Directory.GetLastWriteTimeUtc(d);
                if (t > stamp) stamp = t;
            }
            return stamp;
        }

        static bool IsTop(string folder, string file) =>
            string.Equals(Path.GetFullPath(Path.GetDirectoryName(file)).TrimEnd(Path.DirectorySeparatorChar),
                          Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);

        static bool IsUnder(string file, string dir)
        {
            try
            {
                var d = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                return Path.GetFullPath(file).StartsWith(d, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        /// Every file under a folder, without following links into loops and without dying on an unreadable folder.
        static IEnumerable<string> Walk(string folder)
        {
            var stack = new Stack<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            stack.Push(folder);
            while (stack.Count > 0)
            {
                var d = stack.Pop();
                string full;
                try { full = Path.GetFullPath(d); } catch { continue; }
                if (!seen.Add(full) || seen.Count > 10000) continue;
                string[] fs = null, ds = null;
                try { fs = Directory.GetFiles(d); ds = Directory.GetDirectories(d); } catch { }
                if (fs != null) foreach (var f in fs) yield return f;
                if (ds != null) foreach (var s in ds)
                    {
                        try { if ((File.GetAttributes(s) & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                        stack.Push(s);
                    }
            }
        }

        static string SafeRead(string f)
        {
            try { var fi = new FileInfo(f); return fi.Length > 1 << 20 ? "" : File.ReadAllText(f); } catch { return ""; }
        }

        /// The README made in a new Homebrew Radio folder.
        public const string Readme =
@"Homebrew Radio: your own radio stations
=======================================

Every folder in here is a station, except the shared segment
libraries: Commercials, Talk and Segues (see below). A station's
name is its folder's name.

  Music station:  put music files in the folder (subfolders too).
                  Plays: mp3, ogg, wav, aiff, flac.
                  m4a, aac, wma, opus, tracker modules (mod/it/s3m/xm)
                  and others play once converted
                  (turn the converter on in the mod's settings).
  Stream station: put a .pls, .m3u or .url file in the folder that
                  names an internet radio stream, or a stream.txt with
                  the stream's address on one line.
  One file:       a folder with one long audio file plays that file
                  as one continuous programme and starts it again
                  when it ends.
  Playlist:       a top-level .m3u or .pls listing local files plays
                  exactly those files in that order.

Commercials, talk and segues
----------------------------
Put shared commercial, talk or jingle/segue audio in the root
folders Commercials, Talk and Segues. They are libraries, not
stations. A station folder can have its own Commercials, Talk or
Segues subfolder; it overrides the shared one for that station.
Audio files can be in subfolders; a .m3u/.pls of local files sets
the order. Stream URLs in these folders are skipped.

Normal music folders (two or more tracks, no top-level local
playlist) use them automatically: a commercial every 3 songs, talk
every 6 songs, and a segue after every music track, when the
library has files. A playlist or one-file station only inserts
segments when its station.txt sets a rule.

Each station gets its own FM frequency (or AM) on every radio: see and
change it in the mods list, Homebrew Radio, Settings. You can also put a
station.txt in a folder:

  name = My Station
  frequency = FM 101.3
  order = shuffle        (or: in order, repeat one)
  volume = 100%
  live = yes             (no: the station waits for you when you tune away)
  commercials = every 3 songs   (or: off, every 5 minutes)
  talk = every 6 songs          (or: off, every 10 minutes)
  segues = between songs        (or: off, every 2 songs)

When a commercial or talk item is due, it plays before the next music
track (never in the middle of a song); segues play between songs.
If more than one is due, the order is commercial, then talk, then
segue. The knob shows [ad], [talk] or [segue] before the title.

Files directly in this folder (not in a station folder) are not played.
Homebrew Radio comes with no music: what you play is your own.
";
    }
}
