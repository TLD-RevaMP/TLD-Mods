using System;
using System.Collections.Generic;
using System.IO;

namespace HomebrewRadio.Core
{
    /// Which files a station can play, by extension.
    ///  - Playable: what the game's own custom radio loads (Unity's FMOD decodes them in the game, without Windows codecs,
    ///    so they play under Proton too). FLAC is on the game's list; whether this Unity build decodes it is checked in game
    ///    (M0b) and it moves to Convertible if not.
    ///  - Convertible: formats Unity can't open; with the converter on (ffmpeg, downloaded only with the player's consent)
    ///    they are converted to Ogg Vorbis copies in the cache, otherwise they are skipped and counted.
    ///  - Station files: what makes a folder a stream station or orders its music.
    public static class Formats
    {
        public static readonly HashSet<string> Playable = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".mp3", ".ogg", ".oga", ".wav", ".aif", ".aiff", ".flac" };

        public static readonly HashSet<string> Convertible = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".m4a", ".aac", ".mp4", ".wma", ".opus", ".webm", ".mka", ".ape", ".wv", ".ac3", ".alac", ".caf",
          // tracker modules: Unity plays them (loaded whole) but reports them 2^32 ms long, so a station could never move
          // on; converted (ffmpeg's libopenmpt) they are an Ogg of the song's real length
          ".mod", ".it", ".s3m", ".xm" };

        public static readonly HashSet<string> Playlists = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".pls", ".m3u", ".m3u8", ".url" };

        public const string StationFile = "station.txt", StreamFile = "stream.txt";

        public static bool IsPlayable(string path) => Playable.Contains(Path.GetExtension(path));
        public static bool IsConvertible(string path) => Convertible.Contains(Path.GetExtension(path));
        public static bool IsPlaylist(string path) => Playlists.Contains(Path.GetExtension(path));

        /// Tracker modules: Unity can't stream them ("must be fully downloaded before they can play"), so where they are
        /// loaded as they are (the game's own custom radio lists them) they load whole.
        public static readonly HashSet<string> Trackers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".mod", ".it", ".s3m", ".xm" };
        public static bool IsTracker(string path) => Trackers.Contains(Path.GetExtension(path));
    }
}
