using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace HomebrewRadio.Core
{
    /// The station browser's game-free side (decision 5): searching the public radio-browser.info directory and turning a
    /// result into a station folder. Nothing is sent to the directory unless the player searches; a search sends only
    /// the words typed (and "MP3 only").
    public static class RadioDirectory
    {
        public const string UserAgent = "HomebrewRadio (The Long Drive mod)";
        /// Used when the directory's server list can't be read.
        public static readonly string[] FallbackServers = { "de1.api.radio-browser.info", "fi1.api.radio-browser.info", "nl1.api.radio-browser.info" };

        public sealed class Result
        {
            public string Name, Url, Codec, Country, Tags, Homepage;
            public int Bitrate;
            /// Plays without the converter (MP3).
            public bool Mp3 => string.Equals(Codec, "MP3", StringComparison.OrdinalIgnoreCase);
            public string Line() => (Name ?? "?").Trim() + "  ·  " + (string.IsNullOrEmpty(Country) ? "" : Country + "  ·  ") +
                                    (string.IsNullOrEmpty(Codec) ? "?" : Codec) + (Bitrate > 0 ? " " + Bitrate + " kbit/s" : "");
        }

        /// The search address on one server: by name, the most played first, broken stations hidden.
        public static string SearchUrl(string server, string words, bool mp3Only, int limit = 40)
        {
            var q = new StringBuilder("https://").Append(server).Append("/json/stations/search?name=").Append(Uri.EscapeDataString((words ?? "").Trim()))
                .Append("&limit=").Append(Math.Max(1, Math.Min(100, limit)).ToString(CultureInfo.InvariantCulture))
                .Append("&hidebroken=true&order=clickcount&reverse=true");
            if (mp3Only) q.Append("&codec=MP3");
            return q.ToString();
        }

        /// The servers from https://all.api.radio-browser.info/json/servers (a JSON list of {"name": ...}).
        public static List<string> Servers(string json)
        {
            var list = new List<string>();
            if (Json.Parse(json) is List<object> arr)
                foreach (var o in arr)
                    if (o is Dictionary<string, object> d && d.TryGetValue("name", out var n) && n is string s && s.EndsWith(".api.radio-browser.info", StringComparison.OrdinalIgnoreCase) && !list.Contains(s))
                        list.Add(s);
            return list;
        }

        /// A search's answer (a JSON list of stations); stations without a usable address are left out.
        public static List<Result> Results(string json)
        {
            var list = new List<Result>();
            if (!(Json.Parse(json) is List<object> arr)) return list;
            foreach (var o in arr)
            {
                if (!(o is Dictionary<string, object> d)) continue;
                string Str(string k) => d.TryGetValue(k, out var v) && v is string s ? s : null;
                var url = Str("url_resolved");
                if (string.IsNullOrWhiteSpace(url)) url = Str("url");
                if (!Playlists.IsStreamUrl(url)) continue;
                int br = d.TryGetValue("bitrate", out var b) && b is double bd ? (int)bd : 0;
                list.Add(new Result { Name = (Str("name") ?? "").Trim(), Url = url.Trim(), Codec = Str("codec"), Country = Str("countrycode"), Tags = Str("tags"), Homepage = Str("homepage"), Bitrate = br });
            }
            return list;
        }

        /// A folder name for a station: its name without characters Windows refuses, short, not ".", and not taken.
        public static string FolderName(string name, Func<string, bool> taken)
        {
            var bad = new HashSet<char>("<>:\"/\\|?*".ToCharArray());
            var sb = new StringBuilder();
            foreach (var ch in (name ?? "").Trim()) sb.Append(ch < 32 || bad.Contains(ch) ? ' ' : ch);
            var s = string.Join(" ", sb.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)).Trim('.', ' ');
            if (s.Length > 48) s = s.Substring(0, 48).Trim('.', ' ');
            var reserved = new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "LPT1", "LPT2", "LPT3" };
            if (s.Length == 0 || reserved.Contains(s.ToUpperInvariant())) s = "Station";
            string pick = s;
            for (int i = 2; taken(pick); i++) pick = s + " (" + i + ")";
            return pick;
        }

        /// Makes the station folder under root: a .pls naming the stream and a station.txt with its name. Returns the
        /// folder. The station's frequency is chosen when the folder is read (a free one).
        public static string AddStation(string root, Result r)
        {
            Directory.CreateDirectory(root);
            var folder = Path.Combine(root, FolderName(r.Name, n => Directory.Exists(Path.Combine(root, n))));
            Directory.CreateDirectory(folder);
            var nl = Environment.NewLine;
            File.WriteAllText(Path.Combine(folder, "stream.pls"),
                "[playlist]" + nl + "NumberOfEntries=1" + nl + "File1=" + r.Url + nl + "Title1=" + OneLine(r.Name) + nl + "Version=2" + nl);
            File.WriteAllText(Path.Combine(folder, Formats.StationFile),
                "# Added from the station browser (radio-browser.info)" + (string.IsNullOrEmpty(r.Homepage) ? "" : ": " + OneLine(r.Homepage)) + nl +
                "name = " + OneLine(r.Name) + nl);
            return folder;
        }

        private static string OneLine(string s) => (s ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
    }

    /// A small JSON reader (objects as Dictionary<string, object>, arrays as List<object>, numbers as double, true/false,
    /// null): enough for the directory's answers, without a library. Returns null for anything malformed.
    public static class Json
    {
        public static object Parse(string s)
        {
            if (s == null) return null;
            int i = 0;
            try { var v = Value(s, ref i); Ws(s, ref i); return i == s.Length ? v : null; }
            catch (FormatException) { return null; }
            catch (IndexOutOfRangeException) { return null; }
            catch (ArgumentOutOfRangeException) { return null; }
        }

        static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static object Value(string s, ref int i)
        {
            Ws(s, ref i);
            char c = s[i];
            if (c == '{')
            {
                var d = new Dictionary<string, object>(); i++; Ws(s, ref i);
                if (s[i] == '}') { i++; return d; }
                while (true)
                {
                    Ws(s, ref i); var k = Str(s, ref i); Ws(s, ref i);
                    if (s[i++] != ':') throw new FormatException();
                    d[k] = Value(s, ref i); Ws(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    if (s[i++] == '}') return d;
                    throw new FormatException();
                }
            }
            if (c == '[')
            {
                var l = new List<object>(); i++; Ws(s, ref i);
                if (s[i] == ']') { i++; return l; }
                while (true)
                {
                    l.Add(Value(s, ref i)); Ws(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    if (s[i++] == ']') return l;
                    throw new FormatException();
                }
            }
            if (c == '"') return Str(s, ref i);
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (s.Length - i >= 5 && string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int st = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (i == st) throw new FormatException();
            return double.Parse(s.Substring(st, i - st), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        static string Str(string s, ref int i)
        {
            if (s[i++] != '"') throw new FormatException();
            var sb = new StringBuilder();
            while (true)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                char e = s[i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u': sb.Append((char)Convert.ToInt32(s.Substring(i, 4), 16)); i += 4; break;
                    default: sb.Append(e); break;
                }
            }
        }
    }
}
