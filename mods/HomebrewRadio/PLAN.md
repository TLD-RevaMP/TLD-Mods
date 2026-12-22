# Homebrew Radio (custom radio stations mod): plan, 2026-12-20

A TLD-Mods mod that lets a player make their own radio stations: their own music folders and playlists, and internet
radio streams, each on a frequency of their choice, on every radio in the game. Same idea as an existing mod, written
from scratch. At the project owner's word (2026-12-20, "it should read the code ... maybe the description doesn't include
something") its code was read too: the released DLL, decompiled in this session's scratchpad (outside every git repo),
to get its full feature list (section 1b). **Nothing of it (code, text, assets) goes into our repo**; its source has
no licence (all rights reserved), see 1c.

Status: plan agreed with the project owner's answers (section 0); M0 (offline code, no game) started. Worktree
`~/Projects/TLD-RevaMP/tld-mods-custom-radio`, local branch `custom-radio` (from TLD-Mods origin/main 068f7e9), mod in
`mods/HomebrewRadio/`, this plan committed there as `mods/HomebrewRadio/PLAN.md` (without sections 1b..1d). Nothing
pushed, no game launched.

Name: **Homebrew Radio** (the project owner, 2026-12-20).

## 0. the project owner's decisions (2026-12-20), which override anything below that disagrees

| # | topic | decision |
|---|---|---|
| 1 | name | **Homebrew Radio** |
| 2 | adding stations | **folders**: one Homebrew Radio folder, each subfolder a station; a playlist or stream-URL file in a subfolder makes it a stream station. Every station has its **own FM or AM frequency** on the dial, shown and editable in the mod's settings card. An on-radio editing screen: not now (later idea). |
| 3 | multiplayer | local music is **not** heard by others by default; **if both players have the same files, it works** (match by file hash, sync track and position). Internet stations: each machine connects itself. |
| 4 | formats | **yes**: offer the optional converter (ffmpeg, downloaded with consent, as the head unit does) |
| 5 | station browser | **yes** |
| 6 | head unit | **yes**: it shows our stations; both mods work with and without each other |
| 7 | the game's custom radio | **fix its lag**; with Homebrew Radio installed the game's custom radio is **off by default** (can be turned back on) |
| 8 | which mod | the project owner asked whether Better Radio is the one he imagined: every radio/music mod of the list was sent to the coordinator (2026-12-20); waiting for his answer |

## 1. The mod it is modelled on

**There is no Steam Workshop for The Long Drive.** `steamcommunity.com/workshop/browse/?appid=1017180` redirects to the
Workshop home page (checked 2026-12-20). "The workshop" for TLD is TLD Mod Loader's in-game list, served from
`gitlab.com/KolbenLP/WorkshopTLDMods`; it is what our workshop sweep (11-23..26, 202 mods) used.

The mod: **"Better Radio" 1.1.0 by M-**, category QOL, dated 23/09/2026.
- Source of everything below: its public entry in the Loader list,
  `https://gitlab.com/KolbenLP/WorkshopTLDMods/-/raw/WorkshopDatabase8.6/modlist_3.json` (entry "Better Radio"), and its
  picture `.../WorkshopDatabase8.6/picture/BetterRadio.png` (a title card: "Better Radio By M-" over the game's stock
  dashboard radio; it shows no UI of the mod).
- Its listed features, paraphrased:
  - Stream radio on one frequency, **FM 99.2**.
  - A configuration / station-selection screen, opened by pressing the radio's AM/FM button while on 99.2.
  - **Browse** for radio stations, or type a stream URL by hand.
  - Saves your stations.
  - Reworks the game's own custom radio to remove its **lag spikes**.
  - Only MP3/MPEG streams; AAC/AAC+ "planned".
- In our sweep it ran without errors in the world (sweep7b: BROKEN before our Loader fixes, OK after). RevaMP's
  `LoaderRetarget` maps its `radioscript.v` (a newer game's field) to the beta's `Bvolume.tunedLerp`.

(Its code was read for the full feature list; that comparison stays in the team's notes, not in this repo.)

## 2. How the game's radio works (frozen beta 16539689, Unity 2022.3.12f1; read from our decompile)

- **Stations** are `mainscript.radioCH` entries in two lists, `mainscript.s.radioChs` (FM) and `radioChsAM` (AM),
  made in the scene (names and frequencies are scene data, not code). Each has `name`, `FR`, `custom`, its `music` and
  `talk` AudioClip lists with volumes and holiday filters, and a broadcast clock: `currentClip`, `startTime`, `cTime`,
  `cMaxTime`. The head unit's wiki list (`HeadUnit/Stations.cs`) has 12 FM stations 88.8 .. 105.0 and 4 AM 630 .. 1330.
- **The broadcast runs whether anyone listens or not.** `mainscript.RADIO(list)` (each frame, host or single player)
  advances `cTime = Time.time - startTime` and calls `AdvanceRadio()` at the end of a clip: music and talk alternate,
  random, no repeat until all were played. Sleeping advances FM stations 1..5 clips.
- **A radio** is `radioscript`, on every radio (car dashboards and the black portable FM/AM radio item). It has three
  AudioSources: `SS` static, `SC` the nearest station, `SC2` the second-nearest (bleed). Its tuning knob `Btune` and
  volume knob `Bvolume` are `usablescript`s; `BChangeAMFM` switches band. `FR` is the knob's lerp between
  `FMmin..FMmax` / `AMmin..AMmax`, rounded to `FMStep`/`AMStep`. `SetRadio()` (each frame while on and powered by
  `electronics.output`) finds the nearest and second-nearest stations, sets `SC.clip` to the station's `currentClip`,
  seeks to the station's `cTime` if it is more than 0.5 s off, and mixes static vs station by distance in frequency
  (`mainscript.s.FRTFM` / `FRTAM` = capture width).
- **What you see:** looking at a knob shows its `tuneValue` under the crosshair (`fpscontroller` `capString`):
  "FM 99.2", "Volume: 07". This is where our "now playing" text can go, with no new UI.
- **The game's own custom radio** is one station flagged `custom` (AM 1080 by the head unit's wiki list; FM 99.2 in an
  older fan guide; M0 reads it from the game). `custommusicscript` loads a random file from the folder in the game's
  settings (`SCustomRadioPath`, default `<data path>/CustomRadio`, on/off `BCustomRadio`), formats by extension:
  mp3, wav, ogg, flac, aif/aiff, mod, it, s3m, xm. It loads with `UnityWebRequest` + `DownloadHandlerAudioClip`
  (`AudioType.UNKNOWN`, `streamAudio`, `compressed`): Unity's FMOD decodes in-process, no Windows codecs.
  A streamed clip can be played by one AudioSource only, so the game lets **only the radio nearest the player** play
  the custom station (`radioCH.radio`, `NotCustomAnymore()`).
- **Why it lags (the bug Better Radio names), from the code:** while the custom station has no clip, `RADIO()` calls
  `AdvanceRadio()` **every frame**, and each call rescans the whole folder tree (`Directory.GetFiles` + recursive
  `GetDirectories`) and starts **another** load coroutine. Until the first file has loaded, that is a full folder
  scan and a new web request per frame; each song change does it again. Measure in M0 before calling it the cause.
- **Multiplayer (game + RevaMP):** the host's broadcast state (clip index + time per station) goes to the others
  (`RadioChannelMultiplayerUpd`; RevaMP's `Net/Entities.Radio.cs` sends it with session-clock anchors). Custom
  stations are skipped both ways: each machine's own custom station plays its own folder. **RevaMP drops a radio
  update whose station counts differ from the receiver's** (`fm.Length != radioChs.Count`): so our mod must never add
  stations to the game's lists, or a player with a different station list breaks every station's sync.
- **Saving:** the dial position and volume are the radio item's own saved state; the game saves nothing about the
  custom radio's song.

## 3. Our mod: features

### Stations are folders (decision 2)
- The root: `<game data folder>/HomebrewRadio/` (next to the game's own `CustomRadio` folder, `pathscript.path()`),
  made on first start with a `README.txt` that explains it; another root can be set in the settings card.
- **Each subfolder is a station**; its name is the station's name. Audio files anywhere inside it (any depth) are its
  music. Files directly in the root are ignored (the README says so).
- **A stream station** is a subfolder holding a `.pls`, `.m3u`/`.m3u8` or `.url` file (or a `stream.txt` with one URL)
  that names an internet stream. A playlist that lists local files makes a music station in that order.
- Optional per-station `station.txt` (key = value; written by us, readable by hand): `name`, `band`, `frequency`,
  `order` (shuffle / in order / repeat one), `volume`, `live` (yes/no). Never required.
- **Frequencies:** a new station gets the free frequency nearest the middle of FM, clear of the game's stations and
  ours by at least the capture width (read in M0b; until then a safe 0.6 MHz / 30 kHz). Saved in our config, so it
  stays. A clash (two stations, or a game station) is refused with the nearest free one suggested.
- **The settings card** (RevaMP's mods-list Settings, BepInEx config): one section per station found, `[Station:
  <folder>]` with **Band**, **Frequency** (editable), **Enabled**, **Order**, **Volume**, and a read-only status line
  (files found, files skipped and why). General section: root folder, rescan, skip key, the game's custom radio
  on/off (decision 7), share-with-same-files on/off (decision 3), converter on/off (decision 4).
- **Rescan:** on start, on entering a world, when the card's Rescan is pressed, and when a folder's modified time
  changes (checked every 30 s on a worker thread; `FileSystemWatcher` is unreliable under Wine).
- **Station browser** (decision 5): a "Find stations" button in our settings card opens our own small window: search
  by name, country, language or genre on the public radio-browser.info directory, a list of results (name, country,
  bitrate, codec), **Add** checks the stream (connects, decodes a second) and makes a station folder with a `.pls`
  in it. Only this window sends anything to the directory, and only when the player searches.
- An on-radio editing screen: later idea, not planned (decision 2).

### Where they play
- **Every game radio**: car dashboards and the portable radio, FM and AM, by turning the dial to the station like any
  other. Static between stations and the neighbour bleed behave as the game's.
- How, without touching the game's station lists (section 2, multiplayer): a Harmony prefix on
  `radioscript.SetRadio`. If one of our stations is nearer the dial than any game station, our code does what
  `SetRadio` does for that radio (our clip in `SC`, the game's static/volume math); otherwise the game's own `SetRadio`
  runs unchanged.
- **Head unit** (decision 6): Homebrew Radio has a small public static API (`HomebrewRadio.Api`: stations by band,
  the station a `radioscript` is on, now playing). The head unit looks it up by reflection: when present its radio tab
  lists our stations among the game's (sorted by frequency, our name) and shows now playing; its station buttons set the
  radio's dial, so our prefix plays them. Neither mod needs the other. (A HeadUnit change, done in M5.)
- One file station on two radios at once: a streamed clip plays from one AudioSource, so as the game's custom radio
  only the radio nearest the player plays it, unless M1 shows two FMOD streams of one file are cheap.

### Playing
- **Live like a real station** (default): each station has its own broadcast clock that runs when nobody listens;
  tuning in lands mid-song, as the game's stations do. `live = no`: pauses where you left it.
- **Order:** Shuffle (no repeat until all played, as the game does), In order, Repeat one. Skip: look at the tuning
  knob and press a key (default PageDown).
- **Volume:** per station gain 0..200 % on top of the radio's knob; ReplayGain tags used when present (option).
- **Now playing:** the tuning knob's text becomes `FM 101.3  Station: Artist - Title`. Titles from ID3v2 / Vorbis
  comments / FLAC tags (our own small reader), else the file name; for streams the ICY `StreamTitle`. Only for our
  stations (the game's stay as they are).
- **The game's custom radio** (decision 7): Homebrew Radio fixes its lag (folder scanned once on a worker thread and
  again only on change, one load at a time, no load started per frame, all the game's formats kept) and turns it **off
  by default** while installed, by our own switch: we do not change the game's saved setting (a mod changing
  `settings.tldc` was a sweep trap). Turned back on in our card, it plays with the fix.

## 4. File formats under Proton

What decides it: Unity 2022.3 desktop decodes runtime audio with its built-in **FMOD** (in-process, its own decoders).
It never goes through Windows Media Foundation, so Proton's missing codecs (the HeadUnit trap: Valve's Proton has no
H.264 and no **AAC**) don't apply to formats FMOD decodes itself.
- Expected to work everywhere (to confirm in M0 on both Proton flavours): **MP3, OGG Vorbis, WAV, AIFF**, tracker
  modules (MOD/IT/S3M/XM).
- Unknown, M0 tests: **FLAC** (the game lists it, Unity's `AudioType` has no FLAC; FMOD has a FLAC codec but Unity
  may not ship it), **Opus**.
- Expected **not** to work: **M4A/AAC, WMA, ALAC**. Plan: say so in the station's status ("3 files skipped: .m4a"),
  and offer (decision 4) an optional conversion with ffmpeg, downloaded only with the player's consent, the same
  checked LGPL build the head unit already offers, into `BepInEx/cache/<id>` (deleted copies, never the originals).
- **Streams:** MP3 and Ogg Vorbis. Two ways, M0 picks with numbers: (a) Unity's own `DownloadHandlerAudioClip`
  with `streamAudio` on the URL (risk: an endless stream keeps growing in memory, no clip length); (b) our own: read
  the stream with `HttpWebRequest` on a worker thread, decode with a bundled managed decoder (NLayer for MP3, NVorbis
  for Ogg, both MIT), into a ring buffer, played by an `AudioClip.Create(stream: true)` reader callback. (b) also gives
  ICY metadata and reconnect. AAC streams: not at first (as Better Radio).
- Plain `http://` streams: Unity 2022 may refuse insecure HTTP in `UnityWebRequest` (a player setting of the game);
  `HttpWebRequest` isn't affected. M0 checks.
- **No VideoPlayer anywhere** (the Proton rtworkq crash trap): audio only through AudioSource/FMOD.
- Other HeadUnit traps that apply: `JsonUtility` returned empty nested private classes in game (use public types or
  BepInEx config); the per-frame runner is our own DontDestroyOnLoad object; the camera is
  `mainscript.s.player.Cam`, not `Camera.main`.

## 5. Multiplayer (decision 3)

The problem: each player's stations are their own folders; their files exist only on their machine.
- **Published stations.** In a session each player's mod shares one record (`MpApi.Share`, a few KB, owned by that
  player): for each enabled station its name, band, frequency, kind (stream or music), and for a stream its URL. No file
  names, no paths.
- **One dial for everyone.** Every machine merges the records: the host's stations first, then the others by player
  id; a station whose frequency clashes with an earlier one moves, for this session only, to the nearest free
  frequency (the same result on every machine). The knob text names the owner of another player's station.
- **Stream stations:** heard by everyone; every machine connects to the URL itself. Live radio has no position to sync:
  players hear it a few seconds apart (buffering).
- **Music stations are not heard by others by default.** Another player tuned to them hears static and the knob says
  "<name> (<player>'s music)".
- **Same files make it work.** While a music station plays, its owner sends the current track's **fingerprint** (file
  size + SHA-256 of the first and last 64 KB of the audio data, tags excluded where we can) and its start on the
  session clock (`MpApi.SessionTime`), as the head unit sends only video ids. A machine that has a file with that
  fingerprint anywhere in its own Homebrew Radio folders plays it at the same position; otherwise static. Fingerprints of
  a player's files are computed on a worker thread and cached (`BepInEx/cache/HomebrewRadio/fingerprints`). The owner
  also sends the title text only if "share what's playing" is on (default off).
- The switch "Play in sync with players who have the same files" (default **on**, decision 3) also stops sending
  fingerprints when off. Only the fingerprint of the track playing now is sent, never a file list.
- The host streaming its music to everyone: not planned (MpApi events are 1 KB, ~20/s; it would need RevaMP's voice
  transport). Later idea.
- **Settings sync:** none (nothing gameplay). `MpApi.RegisterMod` makes the join check see the same mod version.
- **Save:** stations live in the player's folders and config, **not in the save**. Removing the mod leaves saves
  untouched. Radios keep their dial positions as the game saves them.
- The game's station lists stay untouched, so RevaMP's radio sync for the game's stations keeps working.

## 6. Performance, privacy, licence

- **Performance:** folder scans and tag reading on a worker thread, once at start and when a station changes (plus a
  "rescan" button), never per frame. File decoding is FMOD's own streaming (native thread). Stream decoding on a worker
  thread into a ring buffer (~10 s, ~3.5 MB per playing stream). At most one file clip loaded ahead per playing
  station; clips unloaded when no radio has been on the station for a minute. Nothing allocates per frame. A/B frame
  times uncapped and alone (`TLD_TEST_FPS=0`) on the bench: game radio vs our station vs the game's custom radio.
- **Privacy:** no file leaves the player's machine. Stream URLs are sent to other players only for stations marked
  "share" (a URL can contain a personal listener token: the editor warns when it has a query string). Titles only with
  "share what's playing". Network traffic only to the stream URLs the player entered (and the station directory if
  they open the browser). Logs name stations, not file paths.
- **Licence:** we ship no music and no station list. The README says the player is responsible for what they play
  and stream. Bundled decoders (if M0 picks way (b)): NLayer and NVorbis, MIT, licence texts shipped with the mod.

## 7. Milestones (each tested in game; single player on the bench once launches are allowed again)

- **M0 offline (no game): DONE 2026-12-20**, local commit on `custom-radio` (see hand-over). Core 85/85 unit checks, the mod builds without warnings.
  What it is: the mod's skeleton (BepInEx plugin, MpApi registration by reflection,
  config) and the parts that need no game, each with unit tests in `tests/`: folder scanning into stations, station
  files (`.pls`, `.m3u`, `.url`, `station.txt`), frequency assignment and clash rules, the session merge of published
  stations, the broadcast clock (live / resume, shuffle without repeats, in order, repeat one), tag reading (ID3v2,
  Vorbis comments, FLAC), track fingerprints, ICY metadata parsing. Plus the dev-bridge probe for M0b.
- **M0b on the bench (when the coordinator allows games):** read the game's station list (FR, names, which is
  `custom`), FM/AM ranges, steps and capture widths; play one test file of each format on a radio under both Proton
  flavours; which thread the stream reader callback runs on; does `UnityWebRequest` accept `http://`; measure the
  game's custom radio cost per frame while it loads (ms, uncapped, alone). Output: a format table and numbers here.
- **M1 folder stations in single player:** the `SetRadio` prefix, live clock, order, skip key, knob text with now
  playing, on the car radio and the portable radio; the game's custom radio off by default and its lag fix. Shot
  sheet: knob text on both radios, FM and AM, static between stations, the settings card. Frame-time A/B.
- **M2 streams:** MP3 + Ogg, ICY titles, buffering/reconnect text, `.pls/.m3u` links; tested against a local Icecast
  server on the bench, one manual check on a real public stream.
- **M3 station browser + converter:** the "Find stations" window (shots of every state), ffmpeg conversion of
  M4A/AAC/WMA (and FLAC/Opus if M0b shows FMOD can't) into the cache, AAC streams through ffmpeg.
- **M4 multiplayer:** published stations, merged dial, stream stations for all, owner-only music, same-files sync;
  one-machine two-player recipe once the second Steam client can run again.
- **M5 head unit:** our stations and now playing on its radio tab (HeadUnit change), both with and without each other.
- **M6 catalog:** README, `packaging/mods.json` entry (requires newest RevaMP), pictures (a radio showing a station
  name), leak/cost review, `tools/ci-local.sh` before any push (only when the project owner says to push).

## 8. Open questions for the project owner

All seven answered (section 0). New, small, with the default I use until told otherwise:
1. Station names of other players' music stations show on everyone's dial (folder names). Default: yes.
2. "Share what's playing" (title text of my music to others who don't have the file): default off.
3. The game's own `CustomRadio` folder: also show it as a Homebrew station? Default: no (the game's station stays its
   own, off by default).

## 9. Hand-over

M0 (2026-12-20): `mods/HomebrewRadio/` = Plugin.cs (settings), Stations.cs (worker-thread folder scan every 30 s or on
Rescan; one config section per station `[Station: <folder>]`: Enabled, Band, Frequency (0 = auto, written back),
Order, Volume, Status; game stations from the wiki list until a world is loaded, then from `radioChs`/`radioChsAM`,
`FRTFM`/`FRTAM` and a radio's FM/AM range), Revamp.cs (RegisterMod by reflection), Probe.cs (bridge: `Dial`,
`Load(path)`/`LoadResult(path)`, `Tags(path)`, `StreamThread`/`StreamThreadResult`, `Http(url)`/`HttpResult`,
`CustomRadioCost(reset)`), Core/*.cs (no Unity) + `tests/HomebrewRadioCoreTest`. Not yet: playing on radios (M1).
Build: the RevaMP `lib/` lacks `UnityEngine.UnityWebRequestAudioModule.dll`; I built against a scratch GameDir of
symlinks (`lib/` + that one DLL from a release test copy). A real game folder (TLD_DIR) has it.
M0b recipe (bench, when allowed): deploy the DLL, make test files of every format (ffmpeg on the bench from one
sine), put a station folder in the test prefix's Documents/TheLongDrive/HomebrewRadio, then bridge calls: `Dial`
(numbers into section 2 + Stations defaults), `Load` per format under both Proton flavours, `StreamThread`,
`Http` against a local `python3 -m http.server`, `CustomRadioCost` with the game's custom radio on and a big folder.
A `tools/homebrewradio.py` driver in RevaMP's tools is still to write.


- Decompiled game code read: `tld-revamp/decomp/Assembly-CSharp/{radioscript,custommusicscript,mainscript,usablescript,fpscontroller}.cs`
  (radioscript/custommusicscript re-decompiled from `lib/Assembly-CSharp.dll`: identical).
- RevaMP radio sync: `src/TLDRevamp/Net/Entities.Radio.cs` (origin/dev 87e5bbf). Mod settings card:
  `src/TLDRevamp/Net/ModsScreen.Settings.cs`. MpApi: `src/TLDRevamp.Multiplayer/MpApi.cs` (API 8).
- Workshop list copies: `~/workshop-mods/repo/modlist_3.json` (sweep) and the fresh one fetched 2026-12-20 (same entry).
