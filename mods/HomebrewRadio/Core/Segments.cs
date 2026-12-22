using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace HomebrewRadio.Core
{
    /// The kinds of item a Homebrew Radio music station can play: the music tracks, and the shared/per-station
    /// commercial, talk and segue libraries inserted between them.
    public enum ItemKind { Music = 0, Commercial = 1, Talk = 2, Segue = 3 }

    public enum RuleMode { Off, EverySongs, EveryMinutes, BetweenSongs }

    /// A station.txt rule for one segment library: off, every N songs, every N minutes, or (segues) between songs.
    public sealed class SegmentRule
    {
        public RuleMode Mode { get; private set; }
        public int N { get; private set; }
        public bool Active => Mode != RuleMode.Off && (Mode == RuleMode.BetweenSongs || N > 0);

        public static readonly SegmentRule Off = new SegmentRule(RuleMode.Off, 0);
        public static readonly SegmentRule Between = new SegmentRule(RuleMode.BetweenSongs, 1);

        SegmentRule(RuleMode mode, int n) { Mode = mode; N = n; }

        public static SegmentRule EverySongs(int n) => n > 0 ? new SegmentRule(RuleMode.EverySongs, n) : null;
        public static SegmentRule EveryMinutes(int n) => n > 0 ? new SegmentRule(RuleMode.EveryMinutes, n) : null;
        public static SegmentRule BetweenSongs() => Between;

        static readonly Regex Spaces = new Regex(@"\s+", RegexOptions.Compiled);
        static readonly Regex EveryCount = new Regex(@"^(?:every\s+)?(\d+)\s*(songs?|tracks?|mins?|minutes?)$", RegexOptions.Compiled);
        static readonly Regex EveryOne = new Regex(@"^every\s+(song|track|min|minute)$", RegexOptions.Compiled);

        /// Parses a rule value robustly. null means missing or invalid (the station falls back to its default).
        public static SegmentRule Parse(string text, bool segues = false)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string s = Spaces.Replace(text.Trim().ToLowerInvariant(), " ");
            if (s == "between-songs") s = "between songs";
            if (s == "off" || s == "no" || s == "none" || s == "never" || s == "disabled" || s == "0") return Off;
            if (segues && (s == "between songs" || s == "between" || s == "yes" || s == "on" || s == "true" || s == "always")) return Between;

            int n;
            string unit;
            var m = EveryCount.Match(s);
            if (m.Success)
            {
                if (!int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n <= 0) return null;
                unit = m.Groups[2].Value;
            }
            else
            {
                m = EveryOne.Match(s);
                if (!m.Success) return null;
                n = 1; unit = m.Groups[1].Value;
            }
            if (unit.StartsWith("song") || unit.StartsWith("track")) return EverySongs(n);
            if (unit.StartsWith("min")) return EveryMinutes(n);
            return null;
        }

        public override string ToString()
        {
            switch (Mode)
            {
                case RuleMode.Off: return "off";
                case RuleMode.BetweenSongs: return "between songs";
                case RuleMode.EveryMinutes: return "every " + N.ToString(CultureInfo.InvariantCulture) + (N == 1 ? " minute" : " minutes");
                default: return "every " + N.ToString(CultureInfo.InvariantCulture) + (N == 1 ? " song" : " songs");
            }
        }

        public override bool Equals(object obj) => obj is SegmentRule r && r.Mode == Mode && r.N == N;
        public override int GetHashCode() => ((int)Mode * 397) ^ N;
    }

    /// The full description of a station clock's items and insertion rules (for Core.Broadcast).
    public sealed class BroadcastSetup
    {
        public int MusicCount, CommercialCount, TalkCount, SegueCount;
        public Func<int, double?> MusicLength;
        public Func<ItemKind, int, double?> SegmentLength;
        public SegmentRule CommercialRule = SegmentRule.Off;
        public SegmentRule TalkRule = SegmentRule.Off;
        public SegmentRule SegueRule = SegmentRule.Off;

        public int Count(ItemKind kind)
        {
            switch (kind)
            {
                case ItemKind.Music: return MusicCount;
                case ItemKind.Commercial: return CommercialCount;
                case ItemKind.Talk: return TalkCount;
                case ItemKind.Segue: return SegueCount;
                default: return 0;
            }
        }

        public SegmentRule RuleOf(ItemKind kind)
        {
            switch (kind)
            {
                case ItemKind.Commercial: return CommercialRule ?? SegmentRule.Off;
                case ItemKind.Talk: return TalkRule ?? SegmentRule.Off;
                case ItemKind.Segue: return SegueRule ?? SegmentRule.Off;
                default: return SegmentRule.Off;
            }
        }

        public double? RawLength(ItemKind kind, int index)
        {
            if (kind == ItemKind.Music) return MusicLength != null ? MusicLength(index) : null;
            return SegmentLength != null ? SegmentLength(kind, index) : null;
        }
    }
}
