using System.Collections.Generic;
using System.Globalization;
using HomebrewRadio.Core;

namespace HomebrewRadio
{
    /// For other mods (decision 6: the head unit lists our stations), read by reflection so neither mod needs the other:
    /// plain strings and the game's own radioscript only. Type "HomebrewRadio.Api, HomebrewRadio".
    public static class Api
    {
        /// Raised when a call changes or is added.
        public const int Version = 1;

        /// The stations on one band that play now (in a world), as "frequency|name" with an invariant-culture frequency
        /// (FM in MHz, AM in kHz), low to high. Empty outside a world.
        public static string[] Stations(bool am)
        {
            var rows = new List<KeyValuePair<float, string>>();
            foreach (var st in Player.ById.Values)
                if ((st.Slot.Band == Band.AM) == am)
                    rows.Add(new KeyValuePair<float, string>(st.Slot.Freq, st.Name));
            rows.Sort((a, b) => a.Key.CompareTo(b.Key));
            var outp = new string[rows.Count];
            for (int i = 0; i < rows.Count; i++) outp[i] = rows[i].Key.ToString(CultureInfo.InvariantCulture) + "|" + rows[i].Value;
            return outp;
        }

        /// When radio r plays one of our stations: what plays on it ("Artist - Title", a stream's title, or "connecting...");
        /// null when it is not on one of ours.
        public static string NowPlaying(radioscript r)
        {
            var st = Player.Tuned(r, out _);
            return st == null ? null : Player.NowPlaying(st) ?? "";
        }
    }
}
