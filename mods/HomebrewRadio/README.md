# Homebrew Radio

Your own radio stations in The Long Drive: folders of your music and internet radio streams, each on its own FM or AM
frequency, on every radio in the game: car radios, the portable radio, and the Head Unit. Turn the dial to them like
any other station.

## Stations are folders

`Documents/TheLongDrive/HomebrewRadio/` (made on first start, with a README): every folder in it is a station, named
after the folder.

- **Music station:** music files in the folder (subfolders too). The game plays mp3, ogg, wav, aiff and flac. m4a, aac,
  wma, opus, tracker modules (mod, it, s3m, xm) and others play once the converter is on (below). A playlist (`.m3u`,
  `.pls`) of local files sets the order.
- **Stream station:** a `.pls`, `.m3u` or `.url` file in the folder that names an internet radio stream, or a
  `stream.txt` with the stream's address. MP3 streams play as they are, Ogg and AAC streams through the converter. The
  stream's "now playing" title shows on the radio.
- **One-file station:** a folder with a single long audio file plays it as one continuous programme and restarts it
  after it ends.
- **Playlist station:** a top-level `.m3u` or `.pls` listing local files plays exactly that ordered track list.
- **station.txt** (optional): `name`, `frequency` (`FM 101.3`, `AM 1110`), `order` (`shuffle`, `in order`,
  `repeat one`), `volume` (`100%`), `live` (`no`: the station waits while you are tuned away), and the segment rules
  below.

A music station plays like the game's own: it goes on while you are tuned away, so you land mid-song. Every song plays
once before any repeats (shuffle). Look at a radio's tuning knob on one of your stations and press **PageDown** to skip
to the next item (song, commercial, talk or segue). The tuning knob's text shows the station and what plays:
`fm 101.3  Road Tunes: Artist - Title`; segments are marked `[ad]`, `[talk]` or `[segue]` before the title.

## Commercials, talk and segues

Add your own commercials, little talk sections and jingles/segues:

- The top-level folders `Commercials`, `Talk` and `Segues` in the Homebrew Radio folder (case-insensitive) are shared
  libraries, **not stations**. Put audio files in them (subfolders too; a local `.m3u`/`.pls` sets the order; stream
  URLs are skipped).
- A station folder can have its own `Commercials`, `Talk` and `Segues` subfolders; they override the shared folder for
  that station (and are not counted as its music). A missing or empty station library falls back to the shared one.
- A **normal music folder** with two or more tracks uses them automatically when the library has files: a commercial
  every 3 songs, talk every 6 songs, and a segue after every music track.
- An **explicit playlist** or **one-file** station inserts segments only when `station.txt` sets a rule.
- Rules in `station.txt` (all optional; invalid or empty values fall back to the default):

      commercials = every 3 songs     (or: off, every 5 minutes; ads is an alias)
      talk = every 6 songs            (or: off, every 10 minutes)
      segues = between songs          (or: yes, off, every 2 songs)

When a commercial or talk item is due it plays before the next music track, never in the middle of a song; segues play
between songs. If more than one is due at once the fixed order is commercial, then talk, then segue. Segment libraries
shuffle without repeating until all were played (each library with its own rotation) and never play the same item twice
in a row. `every N min` uses the station's elapsed clock; after a long time away at most one of each due segment plays,
not a burst. The status line in Settings shows what was found, e.g.
`12 tracks, 4 commercials, 2 talk, 3 segues`.

## Finding internet stations

Settings, **Find stations** (or a key you choose): search the public radio-browser.info directory by name, genre or
city, and **Add** a station: its folder is made for you and it gets a free frequency. Only your search words are sent
to the directory, and only when you search.

## The converter

Off at first. Turn **Converter** on (Settings, Formats) to play the files and streams the game can't: it downloads
ffmpeg once (about 80 MB, the LGPL build from BtbN's GitHub releases, checked against its checksums; a copy the Head
Unit already downloaded is used instead). Your files are only read: converted copies go to
`BepInEx/cache/HomebrewRadio`.

## Settings

In RevaMP's mods list (Homebrew Radio, Settings), or `BepInEx/config/tldrevamp.homebrewradio.cfg`:

- One section per station: **Enabled**, **Band**, **Frequency** (0: chosen for you; one too close to another station
  moves to the nearest free frequency), **Order**, **Volume**, and its **Status** (what was found in the folder).
- General: the folder, rescan, find stations, the skip key, and the game's own **Custom Radio** station (off while
  Homebrew Radio is installed; turned on, it plays its folder again without its stutter: the game read the whole
  folder on every song change, which took 171 ms with 2000 files).
- Multiplayer and formats: below and above.

## Multiplayer

With TLD Revamp, everyone's stations are on everyone's dial (the host's first; a station on the same frequency as
another moves for the session).

- **Internet stations** play for everyone: each player's game connects to the stream itself.
- **Music stations** stay yours: another player hears static there, unless they have **the same file** in their own
  Homebrew Radio folders: then it plays for them too, at the same moment. This includes commercials, talk and segues
  while they play: the current item's fingerprint is sent and a player with the same file hears it in sync. Only a
  fingerprint of the file that plays is sent (from its audio, nothing about your files or folders); turn
  **PlayWithSameFiles** off to send nothing.
- **ShareWhatsPlaying** (off): also show the current item's title to players who don't have it.

Nothing is saved in your game's save: removing the mod leaves saves as they were.

## Notes

Homebrew Radio comes with no music and no station list: what you play and stream is your own.

Third-party: MP3 streams are decoded by [NLayer](https://github.com/naudio/NLayer) (MIT), which is inside
`HomebrewRadio.dll`; its licence is in `THIRD-PARTY-NOTICES.txt`. Homebrew Radio is GPL-3.0, as TLD-Mods and TLD Revamp's mod API.

## Files

| File | What it does |
| --- | --- |
| `Plugin.cs` | Settings and startup |
| `Stations.cs` | The folder read on a worker thread, each station's settings, frequencies on the game's dial |
| `Player.cs` | Stations on the game's radios: the SetRadio prefix, the broadcast clock, loading tracks, streams, knob text, skip key |
| `GameCustomRadio.cs` | The game's own custom radio: off by default, its folder read off the main thread when on |
| `Converter.cs` | The optional ffmpeg: its download, converted copies |
| `Browser.cs` | The station browser window |
| `Session.cs`, `Net.cs`, `Revamp.cs` | Multiplayer: everyone's stations on one dial, same-files sync, TLD Revamp's API |
| `Api.cs` | For other mods (the Head Unit lists these stations) |
| `Probe.cs`, `Cost.cs` | Test hooks for RevaMP's debug bridge; the mod's own time per frame (counted only while a test asks) |
| `Core/` | No Unity: folders and station files, segment rules and the schedule, the dial, the broadcast clock, tags and lengths, fingerprints, ICY metadata, the stream connection, ffmpeg, the directory search, session records (tests: `tests/HomebrewRadioCoreTest`, `tests/HomebrewRadioStreamTest`) |
| `package-files.txt`, `THIRD-PARTY-NOTICES.txt` | What `tools/package.py` puts in the release zip besides the DLL |
| `PLAN.md` | How it was planned and tested |
