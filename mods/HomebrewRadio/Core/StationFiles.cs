using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace HomebrewRadio.Core
{
    public enum Band { FM, AM }
    public enum Order { Shuffle, InOrder, RepeatOne }

    /// What a station's optional station.txt says ("key = value" lines, '#' comments). Every field may be missing.
    public sealed class StationSettings
    {
        public string Name;
        public Band? Band;
        public float? Frequency;
        public Order? Order;
        public float? Volume;   // 0..2
        public bool? Live;
        /// Segment insertion rules (null: not set/invalid, the station uses its default).
        public SegmentRule Commercials, Talk, Segues;

        public static StationSettings Parse(string text)
        {
            var s = new StationSettings();
            foreach (var raw in Lines(text))
            {
                int eq = raw.IndexOf('=');
                if (eq <= 0) continue;
                string key = raw.Substring(0, eq).Trim().ToLowerInvariant(), v = raw.Substring(eq + 1).Trim();
                if (v.Length == 0) continue;
                switch (key)
                {
                    case "name": s.Name = v; break;
                    case "band":
                        if (v.Equals("fm", StringComparison.OrdinalIgnoreCase)) s.Band = Core.Band.FM;
                        else if (v.Equals("am", StringComparison.OrdinalIgnoreCase)) s.Band = Core.Band.AM;
                        break;
                    case "frequency":
                    case "freq":
                        // "101.3", "101,3", "FM 101.3", "1080 kHz", "AM 1080"
                        var f = v.Replace(',', '.');
                        if (f.StartsWith("fm", StringComparison.OrdinalIgnoreCase)) { s.Band = s.Band ?? Core.Band.FM; f = f.Substring(2); }
                        else if (f.StartsWith("am", StringComparison.OrdinalIgnoreCase)) { s.Band = s.Band ?? Core.Band.AM; f = f.Substring(2); }
                        f = f.Replace("khz", "").Replace("kHz", "").Replace("mhz", "").Replace("MHz", "").Trim();
                        if (float.TryParse(f, NumberStyles.Float, CultureInfo.InvariantCulture, out var fr) && fr > 0f && !float.IsInfinity(fr)) s.Frequency = fr;
                        break;
                    case "order":
                        var o = v.Replace(" ", "").Replace("-", "").ToLowerInvariant();
                        if (o == "shuffle" || o == "random") s.Order = Core.Order.Shuffle;
                        else if (o == "inorder" || o == "order" || o == "sequential") s.Order = Core.Order.InOrder;
                        else if (o == "repeatone" || o == "repeat" || o == "loop") s.Order = Core.Order.RepeatOne;
                        break;
                    case "volume":
                        var vol = v.TrimEnd('%').Trim().Replace(',', '.');
                        if (float.TryParse(vol, NumberStyles.Float, CultureInfo.InvariantCulture, out var vv) && !float.IsNaN(vv))
                            s.Volume = Math.Max(0f, Math.Min(2f, v.EndsWith("%") || vv > 2f ? vv / 100f : vv));
                        break;
                    case "live":
                        var l = v.ToLowerInvariant();
                        if (l == "yes" || l == "true" || l == "on" || l == "1") s.Live = true;
                        else if (l == "no" || l == "false" || l == "off" || l == "0") s.Live = false;
                        break;
                    case "commercials":
                    case "ads":
                        var cr = SegmentRule.Parse(v);
                        if (cr != null) s.Commercials = cr;
                        break;
                    case "talk":
                        var tr = SegmentRule.Parse(v);
                        if (tr != null) s.Talk = tr;
                        break;
                    case "segues":
                    case "segue":
                        var sr = SegmentRule.Parse(v, segues: true);
                        if (sr != null) s.Segues = sr;
                        break;
                }
            }
            return s;
        }

        public string Write()
        {
            var ic = CultureInfo.InvariantCulture;
            var w = new System.Text.StringBuilder("# Homebrew Radio station settings. Every line is optional.\n");
            if (Name != null) w.Append("name = ").Append(Name).Append('\n');
            if (Band != null) w.Append("band = ").Append(Band == Core.Band.FM ? "FM" : "AM").Append('\n');
            if (Frequency != null) w.Append("frequency = ").Append(Frequency.Value.ToString(Band == Core.Band.AM ? "0" : "0.0", ic)).Append('\n');
            if (Order != null) w.Append("order = ").Append(Order == Core.Order.Shuffle ? "shuffle" : Order == Core.Order.InOrder ? "in order" : "repeat one").Append('\n');
            if (Volume != null) w.Append("volume = ").Append(Math.Round(Volume.Value * 100f).ToString(ic)).Append("%\n");
            if (Live != null) w.Append("live = ").Append(Live.Value ? "yes" : "no").Append('\n');
            if (Commercials != null) w.Append("commercials = ").Append(Commercials).Append('\n');
            if (Talk != null) w.Append("talk = ").Append(Talk).Append('\n');
            if (Segues != null) w.Append("segues = ").Append(Segues).Append('\n');
            return w.ToString();
        }

        internal static IEnumerable<string> Lines(string text)
        {
            if (string.IsNullOrEmpty(text)) yield break;
            if (text[0] == '﻿') text = text.Substring(1);
            foreach (var l in text.Split('\n'))
            {
                var t = l.Trim().TrimEnd('\r');
                if (t.Length == 0 || t[0] == '#' || t[0] == ';') continue;
                yield return t;
            }
        }
    }

    /// One entry of a playlist: a stream URL or a local file (made absolute against the playlist's folder).
    public sealed class PlaylistEntry
    {
        public string Location;
        public string Title;
        public bool IsUrl;
        public override string ToString() => Location;
    }

    /// Playlist and link files: .pls, .m3u/.m3u8, .url (a Windows internet shortcut), stream.txt (a bare URL per line).
    public static class Playlists
    {
        public static bool IsStreamUrl(string s)
        {
            if (!Uri.TryCreate(s?.Trim(), UriKind.Absolute, out var u)) return false;
            return u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps;
        }

        public static List<PlaylistEntry> Parse(string fileName, string text, string folder)
        {
            var ext = Path.GetExtension(fileName).ToLowerInvariant();
            var list = new List<PlaylistEntry>();
            if (ext == ".pls") ParsePls(text, folder, list);
            else if (ext == ".url") ParseUrl(text, list);
            else ParseM3u(text, folder, list);   // .m3u, .m3u8, stream.txt
            return list;
        }

        static void ParsePls(string text, string folder, List<PlaylistEntry> list)
        {
            var files = new SortedDictionary<int, PlaylistEntry>();
            var titles = new Dictionary<int, string>();
            foreach (var l in StationSettings.Lines(text))
            {
                int eq = l.IndexOf('=');
                if (eq <= 0) continue;
                string key = l.Substring(0, eq).Trim().ToLowerInvariant(), v = l.Substring(eq + 1).Trim();
                if (key.StartsWith("file") && int.TryParse(key.Substring(4), out int n)) { var e = Entry(v, folder); if (e != null) files[n] = e; }
                else if (key.StartsWith("title") && int.TryParse(key.Substring(5), out int t)) titles[t] = v;
            }
            foreach (var kv in files)
            {
                if (titles.TryGetValue(kv.Key, out var title)) kv.Value.Title = title;
                list.Add(kv.Value);
            }
        }

        static void ParseUrl(string text, List<PlaylistEntry> list)
        {
            foreach (var l in StationSettings.Lines(text))
                if (l.StartsWith("URL=", StringComparison.OrdinalIgnoreCase) && IsStreamUrl(l.Substring(4)))
                { list.Add(new PlaylistEntry { Location = l.Substring(4).Trim(), IsUrl = true }); return; }
        }

        static void ParseM3u(string text, string folder, List<PlaylistEntry> list)
        {
            string title = null;
            if (!string.IsNullOrEmpty(text) && text[0] == '﻿') text = text.Substring(1);
            foreach (var raw in (text ?? "").Split('\n'))
            {
                var l = raw.Trim().TrimEnd('\r');
                if (l.Length == 0) continue;
                if (l.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase)) { int c = l.IndexOf(','); title = c >= 0 ? l.Substring(c + 1).Trim() : null; continue; }
                if (l[0] == '#') continue;
                var e = Entry(l, folder);
                if (e == null) { title = null; continue; }
                e.Title = title; title = null;
                list.Add(e);
            }
        }

        static PlaylistEntry Entry(string v, string folder)
        {
            v = v.Trim().Trim('"');
            if (v.Length == 0) return null;
            if (IsStreamUrl(v)) return new PlaylistEntry { Location = v, IsUrl = true };
            if (v.IndexOf("://", StringComparison.Ordinal) > 0)
            {
                if (!v.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) return null;   // rtsp, mms, ...: not playable
                try { v = new Uri(v).LocalPath; } catch { return null; }
            }
            // Windows playlists use '\'; the game runs as a Windows program, but tests and tools run on Linux
            v = v.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
            try { return new PlaylistEntry { Location = Path.GetFullPath(Path.IsPathRooted(v) ? v : Path.Combine(folder ?? "", v)) }; }
            catch { return null; }
        }
    }
}
