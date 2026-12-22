using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using HarmonyLib;
using HomebrewRadio.Core;
using UnityEngine;
using UnityEngine.Networking;

namespace HomebrewRadio
{
    /// Music stations on the game's radios (M1).
    ///  - Each station has a broadcast clock (Core.Broadcast) that runs whether anyone listens or not, like the game's
    ///    own stations; a radio tuned to it plays the clock's track from the clock's position.
    ///  - A radio whose dial is nearer one of our stations than any of the game's plays ours (a prefix on
    ///    radioscript.SetRadio does the game's mixing with our clip); otherwise the game's SetRadio runs unchanged. The
    ///    game's station lists are never touched (RevaMP's radio sync compares their length).
    ///  - Tracks load the game's way (UnityWebRequest + DownloadHandlerAudioClip, streamed, FMOD decodes): one load at a
    ///    time per station, never one per frame. A streamed clip plays from one AudioSource, so as with the game's custom
    ///    radio only the radio nearest the player plays a station.
    internal static class Player
    {
        internal sealed class Station
        {
            /// Our own station's settings (null for another player's station in a session).
            public Stations.Live Live;
            /// ById's key: our station's folder id, or "p<player>:<id>" for another player's.
            public string Key;
            /// Where it is on the dial (the session may move it) and its name on the knob.
            public Slot Slot;
            public string Name;
            /// Another player's station: its own name, without the player's (the knob says whose it is anyway).
            public string BaseName;
            public float Gain => Live != null ? Live.Volume.Value : 1f;
            /// Another player's music station we have no file of: static, and this on the knob.
            public string Silent;
            /// Another player's station (Session.cs): its player id, -1 for our own.
            public int Player = -1;
            public Broadcast Clock;
            public List<string> Tracks;
            public List<string> Commercials = new List<string>(), Talk = new List<string>(), Segues = new List<string>();
            public AudioClip Clip;
            public ItemKind ClipKind = ItemKind.Music;
            public int ClipTrack = -1, ClipVersion = -1;
            public string ClipFile;
            public bool Loading;
            public radioscript Owner;
            public string Failed = "";
            /// Stream stations (Clock and Tracks null): the connection while someone listens, and when nobody last did.
            public bool IsStream;
            public List<string> Urls;
            public StreamConnection Net;
            public int NetGeneration = -1;
            public double LastHeard;

            internal List<string> List(ItemKind kind)
            {
                switch (kind)
                {
                    case ItemKind.Commercial: return Commercials;
                    case ItemKind.Talk: return Talk;
                    case ItemKind.Segue: return Segues;
                    default: return Tracks;
                }
            }

            internal IEnumerable<string> AllFiles()
            {
                foreach (var x in Tracks) yield return x;
                foreach (var x in Commercials) yield return x;
                foreach (var x in Talk) yield return x;
                foreach (var x in Segues) yield return x;
            }

            internal string PathOf(ItemKind kind, int index)
            {
                var list = List(kind);
                return index >= 0 && index < list.Count ? list[index] : null;
            }

            internal string CurrentPath() => Clock == null ? null : PathOf(Clock.CurrentKind, Clock.CurrentIndex);
        }

        /// A stream nobody listens to for this long is disconnected (it reconnects, live, when tuned again).
        public const double StreamIdleSeconds = 20;

        internal static readonly Dictionary<string, Station> ById = new Dictionary<string, Station>(StringComparer.OrdinalIgnoreCase);
        private static int _stationsVersion = -1;
        /// Track headers (title, artist, length), read on a worker thread.
        internal static readonly ConcurrentDictionary<string, AudioInfo> Info = new ConcurrentDictionary<string, AudioInfo>(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentQueue<string> InfoWanted = new ConcurrentQueue<string>();
        private static Thread _infoThread;
        /// Radios that played one of ours last frame (their knob text and sources are restored when they stop).
        private static readonly HashSet<radioscript> Ours = new HashSet<radioscript>();
        private static readonly List<radioscript> Gone = new List<radioscript>();
        internal static int Loads, LoadFailures;

        internal static double Now => Time.timeAsDouble;

        // ---------------------------------------------------------------- stations

        /// Keeps one player per enabled, placed music station; called every frame from the runner.
        internal static void Tick()
        {
            if (_stationsVersion != Stations.Version || _sessionVersion != Session.Version) Rebuild();
            foreach (var r in Ours) if (r == null || !Playing(r)) Gone.Add(r);
            foreach (var r in Gone) Release(r);
            Gone.Clear();
            foreach (var st in ById.Values)
            {
                bool listened = st.Owner != null && Ours.Contains(st.Owner);
                if (st.IsStream)
                {
                    if (listened) { st.LastHeard = Now; FeedStream(st); }
                    else if (st.Net != null && Now - st.LastHeard > StreamIdleSeconds) StopStream(st);
                    continue;
                }
                if (st.Clock == null) continue;   // another player's music we have no file of: static only
                st.Clock.Listening(listened, Now);
                if (listened) Feed(st);
            }
            SkipKey();
        }

        private static int _sessionVersion = -1;

        private static void Rebuild()
        {
            _stationsVersion = Stations.Version;
            _sessionVersion = Session.Version;
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in Stations.All)
            {
                if (!l.Placed || !l.Enabled.Value) continue;
                if (l.Def.Kind == StationKind.Stream && l.Def.Streams.Count > 0)
                {
                    keep.Add(l.Def.Id);
                    if (!ById.TryGetValue(l.Def.Id, out var ss) || !ss.IsStream) { if (ss != null) DropClip(ss); ById[l.Def.Id] = ss = new Station { IsStream = true }; }
                    // new addresses: reconnect to them
                    if (ss.Urls != null && !ss.Urls.SequenceEqual(l.Def.Streams)) StopStream(ss);
                    ss.Live = l; ss.Urls = new List<string>(l.Def.Streams);
                    ss.Key = l.Def.Id; ss.Name = l.Def.Name; ss.Slot = Session.SlotOf(l);
                    continue;
                }
                if (l.Def.Kind != StationKind.Music) continue;
                // the files the game plays, and the converter's copies of the ones it can't (when there are any)
                var music = Playable(l.Def.Tracks, l.Def.MusicConvertible);
                if (music.Count == 0) continue;
                var commercials = Playable(l.Def.Commercials, l.Def.CommercialsConvertible);
                var talk = Playable(l.Def.Talk, l.Def.TalkConvertible);
                var segues = Playable(l.Def.Segues, l.Def.SeguesConvertible);
                keep.Add(l.Def.Id);
                if (ById.TryGetValue(l.Def.Id, out var was) && was.IsStream) { StopStream(was); ById.Remove(l.Def.Id); }
                if (!ById.TryGetValue(l.Def.Id, out var st))
                {
                    st = new Station { Live = l, Tracks = music, Commercials = commercials, Talk = talk, Segues = segues };
                    // stable base per station, mixed with the launch time so a shuffle starts differently each session
                    st.Clock = new Broadcast(Setup(st, l), Broadcast.SeedOf(l.Def.Id) ^ Environment.TickCount);
                    st.Clock.Order = l.OrderEntry.Value;
                    st.Clock.Live = l.Def.Settings.Live ?? true;
                    st.Clock.Start(Now, 0);
                    st.Key = l.Def.Id; st.Name = l.Def.Name; st.Slot = Session.SlotOf(l);
                    ById[l.Def.Id] = st;
                }
                else
                {
                    // the folder changed: keep playing what plays if it is still there
                    string curPath = st.CurrentPath();
                    var curKind = st.Clock.CurrentKind;
                    st.Live = l;
                    st.Key = l.Def.Id; st.Name = l.Def.Name; st.Slot = Session.SlotOf(l);
                    st.Tracks = music; st.Commercials = commercials; st.Talk = talk; st.Segues = segues;
                    var list = st.List(curKind);
                    int newIndex = curPath != null ? list.FindIndex(t => string.Equals(t, curPath, StringComparison.OrdinalIgnoreCase)) : -1;
                    st.Clock.Retrack(Setup(st, l), curKind, newIndex, Now);
                    st.Clock.Order = l.OrderEntry.Value;
                    st.Clock.Live = l.Def.Settings.Live ?? true;
                }
                foreach (var t in st.AllFiles()) if (!Info.ContainsKey(t)) InfoWanted.Enqueue(t);
            }
            // other players' stations in a session (Session.cs)
            foreach (var o in Session.Others)
            {
                string key = "p" + o.Player + ":" + o.Station.Id;
                keep.Add(key);
                bool stream = o.Station.Kind == StationKind.Stream;
                if (ById.TryGetValue(key, out var rs) && rs.IsStream != stream) { if (rs.IsStream) StopStream(rs); else DropClip(rs); ById.Remove(key); rs = null; }
                if (rs == null && !ById.TryGetValue(key, out rs)) ById[key] = rs = new Station { IsStream = stream, Tracks = stream ? null : new List<string>() };
                if (stream && rs.Urls != null && !rs.Urls.SequenceEqual(new[] { o.Station.Url })) StopStream(rs);
                rs.Key = key; rs.Player = o.Player; rs.Slot = o.Slot;
                rs.Name = o.Station.Name + " (" + o.PlayerName + ")";
                rs.BaseName = o.Station.Name;
                if (stream) rs.Urls = new List<string> { o.Station.Url };
            }
            foreach (var id in new List<string>(ById.Keys))
                if (!keep.Contains(id)) { var st = ById[id]; if (st.Owner != null) Release(st.Owner); if (st.IsStream) StopStream(st); else DropClip(st); ById.Remove(id); }
            // in a session, our files' fingerprints (same-files sync): music and segments, queued as our stations come and change
            if (Session.InSession && Plugin.SameFiles.Value)
                foreach (var st in ById.Values) if (st.Player < 0) foreach (var t in st.AllFiles()) Session.Fingerprints.Of(t);
            if (_infoThread == null && !InfoWanted.IsEmpty)
            {
                _infoThread = new Thread(InfoWorker) { IsBackground = true, Name = "HomebrewRadio tags", Priority = System.Threading.ThreadPriority.BelowNormal };
                _infoThread.Start();
            }
        }

        static List<string> Playable(List<string> tracks, List<string> convertible)
        {
            var list = new List<string>(tracks);
            foreach (var o in convertible) { var c = Converter.CopyOf(o); if (c != null) list.Add(c); }
            return list;
        }

        static BroadcastSetup Setup(Station st, Stations.Live l) => new BroadcastSetup
        {
            MusicCount = st.Tracks.Count,
            MusicLength = i => Length(st, ItemKind.Music, i),
            CommercialCount = st.Commercials.Count,
            TalkCount = st.Talk.Count,
            SegueCount = st.Segues.Count,
            SegmentLength = (kind, i) => Length(st, kind, i),
            CommercialRule = l.Def.RuleFor(ItemKind.Commercial),
            TalkRule = l.Def.RuleFor(ItemKind.Talk),
            SegueRule = l.Def.RuleFor(ItemKind.Segue),
        };

        private static void InfoWorker()
        {
            while (true)
            {
                while (InfoWanted.TryDequeue(out var p))
                    if (!Info.ContainsKey(p)) Info[p] = AudioInfo.Read(p);
                Thread.Sleep(250);
            }
        }

        /// Another player's music stations follow their owner (Session.Merge, once a second): the song playing there,
        /// from our own file with the same fingerprint, at the same place on the session clock; or static when we don't
        /// have it.
        internal static void Follow(List<Session.Remote> others)
        {
            foreach (var o in others)
            {
                if (o.Station.Kind != StationKind.Music || !ById.TryGetValue("p" + o.Player + ":" + o.Station.Id, out var st)) continue;
                var np = o.Now;
                string file = np != null && Plugin.SameFiles.Value ? Session.Fingerprints.FileFor(np.Track) : null;
                if (file == null)
                {
                    st.Silent = o.PlayerName + "'s music" + (np?.Title != null ? ": " + np.Title : "");
                    if (st.Clock != null) { if (st.Owner != null && st.Owner.SC != null && st.Owner.SC.clip == st.Clip) { st.Owner.SC.Stop(); st.Owner.SC.clip = null; } DropClip(st); st.Clock = null; st.Tracks.Clear(); }
                    continue;
                }
                st.Silent = null;
                double localStart = Now - (Revamp.SessionTime - np.StartedAt);
                if (st.Clock == null || st.Tracks.Count != 1 || !string.Equals(st.Tracks[0], file, StringComparison.OrdinalIgnoreCase))
                {
                    st.Tracks.Clear(); st.Tracks.Add(file);
                    if (!Info.ContainsKey(file)) InfoWanted.Enqueue(file);
                    st.Clock = new Broadcast(1, i => Length(st, i), 1) { Order = Order.RepeatOne };
                    st.Clock.Start(Now, Math.Max(0, Now - localStart));
                    st.ClipKind = ItemKind.Music; st.ClipTrack = -1; st.ClipFile = null;
                }
                st.Clock.Follow(0, localStart);
            }
        }

        private static double? Length(Station st, int i) => Length(st, ItemKind.Music, i);

        private static double? Length(Station st, ItemKind kind, int i)
        {
            var list = st.List(kind);
            if (i < 0 || i >= list.Count) return null;
            // the file's own header first: Unity's length of a streamed MP3 can be far off (M0b: a 20 s file said 40 s)
            if (Info.TryGetValue(list[i], out var a) && a.Seconds.HasValue) return a.Seconds;
            if (st.ClipKind == kind && st.ClipTrack == i && st.Clip != null && st.Clip.length > 0f) return st.Clip.length;
            return null;
        }

        internal static string NowPlaying(Station st)
        {
            if (st.IsStream)
            {
                var n = st.Net;
                if (n == null) return "...";
                switch (n.Status)
                {
                    case StreamConnection.State.Connecting: return "connecting...";
                    case StreamConnection.State.Buffering: return "buffering...";
                    case StreamConnection.State.Waiting: return "reconnecting" + (n.Detail.Length > 0 ? " (" + n.Detail + ")" : "") + "...";
                    case StreamConnection.State.Unsupported: return n.Detail;
                    default: return string.IsNullOrEmpty(n.Title) ? "" : n.Title;
                }
            }
            if (st.Clock == null) return st.Silent ?? "";
            int i = st.Clock.CurrentIndex;
            var kind = st.Clock.CurrentKind;
            var list = st.List(kind);
            if (i < 0 || i >= list.Count) return "";
            var path = list[i];
            string title = Info.TryGetValue(path, out var a) ? a.Display(path) : System.IO.Path.GetFileNameWithoutExtension(path);
            switch (kind)
            {
                case ItemKind.Commercial: return "[ad] " + title;
                case ItemKind.Talk: return "[talk] " + title;
                case ItemKind.Segue: return "[segue] " + title;
                default: return title;
            }
        }

        // ---------------------------------------------------------------- loading

        /// Makes sure the clock's track is loaded and the owner radio plays it at the clock's position.
        private static void Feed(Station st)
        {
            int track = st.Clock.Position(Now, out double offset);
            var kind = st.Clock.CurrentKind;
            if (track < 0) return;
            var list = st.List(kind);
            if (track >= list.Count) return;
            string path = list[track];
            if (st.ClipTrack != track || st.ClipKind != kind || !string.Equals(st.ClipFile, path, StringComparison.OrdinalIgnoreCase) || st.Clip == null)
            {
                if (!st.Loading && !(FailedAt.TryGetValue(path, out var at) && Time.realtimeSinceStartup - at < FailedRetrySeconds))
                    Plugin.RunnerInstance.StartCoroutine(Load(st, kind, track));
                return;
            }
            var r = st.Owner;
            if (r == null || st.Clip == null) return;
            if (r.SC.clip != st.Clip) { r.SC.clip = st.Clip; r.SC.time = 0f; }
            if (Math.Abs(r.SC.time - offset) > 0.5)
                r.SC.time = (float)Math.Min(offset, Math.Max(0, st.Clip.length - 0.1));
            if (!r.SC.isPlaying) r.SC.Play();
        }

        /// A stream station some radio listens to: connected, its clip made when the decoder knows the format, on the radio.
        private static void FeedStream(Station st)
        {
            if (st.Net == null)
            {
                st.Net = new StreamConnection(st.Urls);
                st.Net.Start();
                st.NetGeneration = -1;
                StreamsStarted++;
            }
            var n = st.Net;
            if (n.Generation != st.NetGeneration && n.SampleRate > 0 && n.Channels > 0)
            {
                st.NetGeneration = n.Generation;
                DropClip(st);
                // a looping stream clip of 2 s: Unity asks the reader for more as it plays (on its own thread)
                st.Clip = AudioClip.Create("Homebrew Radio stream", n.SampleRate * 2, n.Channels, n.SampleRate, true, n.Read);
            }
            var r = st.Owner;
            if (r == null || st.Clip == null) return;
            if (r.SC.clip != st.Clip) { r.SC.clip = st.Clip; r.SC.loop = true; }
            if (!r.SC.isPlaying && n.Status == StreamConnection.State.Playing) r.SC.Play();
        }

        private static void StopStream(Station st)
        {
            if (st.Net != null) { st.Net.Stop(); st.Net = null; }
            DropClip(st);
            st.NetGeneration = -1;
        }

        internal static int StreamsStarted;

        private static IEnumerator Load(Station st, ItemKind kind, int track)
        {
            st.Loading = true;
            var list = st.List(kind);
            if (track < 0 || track >= list.Count) { st.Loading = false; yield break; }
            string path = list[track];
            // the track's own length before it plays (Unity's length of an MP3 can be far off): read off the main thread
            if (!Info.ContainsKey(path))
            {
                bool read = false;
                ThreadPool.QueueUserWorkItem(_ => { try { Info[path] = AudioInfo.Read(path); } finally { read = true; } });
                float waitUntil = Time.realtimeSinceStartup + 2f;
                while (!read && Time.realtimeSinceStartup < waitUntil) yield return null;
            }
            string url = "file:///" + path.Replace('\\', '/').TrimStart('/');
            var dh = Clips(url, path);
            using (var wr = new UnityWebRequest(url, "GET", dh, null))
            {
                yield return wr.SendWebRequest();
                Loads++;
                AudioClip clip = null;
                if (wr.result == UnityWebRequest.Result.Success) { try { clip = dh.audioClip; } catch (Exception e) { st.Failed = e.Message; } }
                else st.Failed = wr.error;
                st.Loading = false;
                if (!ById.ContainsKey(st.Key)) { if (clip != null) UnityEngine.Object.Destroy(clip); yield break; }
                if (clip == null)
                {
                    LoadFailures++;
                    if (Plugin.Verbose.Value) Plugin.Log.LogWarning($"'{st.Name}': can't play {System.IO.Path.GetFileName(path)}: {st.Failed}");
                    // a file that won't play counts as 1 s long, so the clock moves on instead of retrying every frame
                    Info[path] = new AudioInfo { Seconds = Broadcast.MinSeconds };
                    FailedAt[path] = Time.realtimeSinceStartup;
                    st.ClipTrack = -1; st.ClipFile = null;
                    yield break;
                }
                DropClip(st);
                st.Clip = clip; st.ClipKind = kind; st.ClipTrack = track; st.ClipFile = path; st.ClipVersion = st.Clock.Version; st.Failed = "";
                if (Plugin.Verbose.Value) Plugin.Log.LogInfo($"'{st.Name}': {NowPlaying(st)} ({clip.length:F0} s)");
            }
        }

        /// How a file loads: streamed (FMOD reads it as it plays), except tracker modules, which Unity only plays loaded
        /// whole (streamed, every load fails: "Tracker files ... cannot be streamed in realtime").
        internal static DownloadHandlerAudioClip Clips(string url, string path)
        {
            if (!Formats.IsTracker(path)) return new DownloadHandlerAudioClip(url, AudioType.UNKNOWN) { compressed = true, streamAudio = true };
            var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            var type = ext == ".xm" ? AudioType.XM : ext == ".it" ? AudioType.IT : ext == ".s3m" ? AudioType.S3M : AudioType.MOD;
            return new DownloadHandlerAudioClip(url, type) { compressed = true, streamAudio = false };
        }

        /// Files that just failed to load, and when: not tried again for FailedRetrySeconds (a station of one broken file
        /// would otherwise load it again every second).
        private static readonly Dictionary<string, float> FailedAt = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        internal const float FailedRetrySeconds = 30f;

        private static void DropClip(Station st)
        {
            if (st.Clip == null) return;
            if (st.Owner != null && st.Owner.SC != null && st.Owner.SC.clip == st.Clip) { st.Owner.SC.Stop(); st.Owner.SC.clip = null; }
            UnityEngine.Object.Destroy(st.Clip, 1f);
            st.Clip = null; st.ClipTrack = -1; st.ClipFile = null;
        }

        // ---------------------------------------------------------------- radios

        static bool Playing(radioscript r) => r != null && r.ON && r.electronics != null && r.electronics.output > mainscript.lightTurnOffValue;

        /// The station a radio hears, or null when a game station is nearer. distance: MHz/kHz from it.
        internal static Station Tuned(radioscript r, out float distance)
        {
            distance = float.MaxValue;
            if (r == null || ById.Count == 0) return null;
            var band = r.amfm ? Band.AM : Band.FM;
            Station best = null;
            foreach (var st in ById.Values)
            {
                if (st.Slot.Band != band) continue;
                float d = Math.Abs(st.Slot.Freq - r.FR);
                if (d < distance) { distance = d; best = st; }
            }
            if (best == null) return null;
            float game = float.MaxValue;
            var list = r.amfm ? mainscript.s.radioChsAM : mainscript.s.radioChs;
            if (list != null) foreach (var c in list) if (c != null) game = Math.Min(game, Math.Abs(c.FR - r.FR));
            return distance < game ? best : null;
        }

        static float DistToPlayer(radioscript r) => mainscript.s != null && mainscript.s.player != null && mainscript.s.player.Cam != null
            ? (r.transform.position - mainscript.s.player.Cam.transform.position).sqrMagnitude : 0f;

        /// radioscript.SetRadio for a radio on one of our stations (the game's mixing, our clip); false = not ours, the
        /// game's SetRadio runs.
        internal static bool SetRadio(radioscript r)
        {
            var st = Tuned(r, out float dist);
            if (st == null) { if (Ours.Contains(r)) Release(r); return false; }
            // one radio per station: the nearest to the player
            if (st.Owner != null && st.Owner != r && Ours.Contains(st.Owner) && Playing(st.Owner) && DistToPlayer(st.Owner) <= DistToPlayer(r))
            {
                Mix(r, dist, false);
                foreach (var other in ById.Values) if (other.Owner == r) other.Owner = null;
                if (r.SC.clip != null) { r.SC.Stop(); r.SC.clip = null; }
                Ours.Add(r); Text(r, st, "(another radio plays it)");
                return true;
            }
            if (st.Clock == null && !st.IsStream)
            {
                // another player's music we don't have: static, their name on the knob
                foreach (var other in ById.Values) if (other.Owner == r) other.Owner = null;
                if (r.SC.clip != null) { r.SC.Stop(); r.SC.clip = null; }
                Ours.Add(r); Mix(r, dist, false); Text(r, st, st.Silent ?? "");
                return true;
            }
            if (st.Owner != r)
            {
                if (st.Owner != null && st.Owner.SC != null && st.Owner.SC.clip == st.Clip) { st.Owner.SC.Stop(); st.Owner.SC.clip = null; }
                // this radio was on another of our stations: that one lets go of it (else both put their clip on it)
                foreach (var other in ById.Values) if (other != st && other.Owner == r) other.Owner = null;
                st.Owner = r;
                if (r.SC.clip != st.Clip) { r.SC.Stop(); r.SC.clip = null; }   // a game station's or another station's clip: Feed puts ours in
            }
            Ours.Add(r);
            Mix(r, dist, true, st.Gain);
            Text(r, st, null);
            return true;
        }

        /// The game's mixing: the station fades in as the dial nears it, the static fades out; no neighbour bleed (our
        /// stations sit a capture width away from every other).
        static void Mix(radioscript r, float dist, bool playing, float gain = 1f)
        {
            float frt = r.amfm ? mainscript.s.FRTAM : mainscript.s.FRTFM;
            float ch = Mathf.InverseLerp(frt, 0f, dist) * r.electronics.output;
            float vol = r.Bvolume.tunedLerp;
            r.SS.volume = Mathf.Lerp(0f, 1f - ch, vol);
            r.SC.volume = playing ? Mathf.Lerp(0f, ch, vol) * Mathf.Clamp(gain, 0f, 2f) : 0f;
            r.SC2.volume = 0f;
            if (r.SC2.isPlaying) r.SC2.Stop();
            if (!r.SS.isPlaying) r.SS.Play();
        }

        /// The tuning knob's text: "FM 101.3  Road Tunes: Artist - Title".
        static void Text(radioscript r, Station st, string note)
        {
            long t0 = Cost.T0(), a0 = Cost.A0();
            try { TextNow(r, st, note); } finally { Cost.Add(Cost.Text, t0, a0); }
        }

        /// What the knob text was last built from, per radio: the game calls SetRadio every frame, so the text is
        /// rebuilt only when one of these changes (or the game wrote its own text over ours).
        sealed class KnobKey
        {
            public string Text, Note, Silent, Title, Detail, Path;
            public float Fr; public bool Am, Loading, Tagged; public Station St; public ItemKind Kind; public int Track, Status;
        }
        static readonly Dictionary<radioscript, KnobKey> Knobs = new Dictionary<radioscript, KnobKey>();
        /// false: build the text every call, as before (for Probe.Cost's comparison).
        internal static bool CacheText = true;

        /// For Probe.TextAlloc: the text of a radio on one of our stations, built as SetRadio does, n times (cache on or
        /// off). Returns false if the radio isn't on one of ours.
        internal static bool TextTimes(radioscript r, int n)
        {
            Station st = null;
            foreach (var s in ById.Values) if (s.Owner == r) { st = s; break; }
            if (st == null) return false;
            string note = st.Clock == null && !st.IsStream ? (st.Silent ?? "") : null;
            for (int i = 0; i < n; i++) TextNow(r, st, note);
            return true;
        }

        static void TextNow(radioscript r, Station st, string note)
        {
            if (r.Btune == null) return;
            if (CacheText)
            {
                if (!Knobs.TryGetValue(r, out var k)) Knobs[r] = k = new KnobKey();
                var n = st.IsStream ? st.Net : null;
                int track = st.Clock != null ? st.Clock.CurrentIndex : -1;
                var kind = st.Clock != null ? st.Clock.CurrentKind : ItemKind.Music;
                bool loading = st.Loading && st.Clip == null;
                var lk = st.Clock != null ? st.List(kind) : null;
                string path = lk != null && track >= 0 && track < lk.Count ? lk[track] : null;
                bool tagged = path != null && Info.ContainsKey(path);
                int status = n != null ? (int)n.Status : -1;
                string title = n?.Title, detail = n?.Detail;
                if (k.Text != null && ReferenceEquals(r.Btune.tuneValue, k.Text) && k.Fr == r.FR && k.Am == r.amfm && k.St == st && k.Kind == kind
                    && ReferenceEquals(k.Note, note) && ReferenceEquals(k.Silent, st.Silent) && k.Track == track && k.Loading == loading
                    && k.Tagged == tagged && k.Status == status && ReferenceEquals(k.Title, title) && ReferenceEquals(k.Detail, detail)
                    && string.Equals(k.Path, path, StringComparison.OrdinalIgnoreCase)) return;
                k.Fr = r.FR; k.Am = r.amfm; k.St = st; k.Kind = kind; k.Note = note; k.Silent = st.Silent; k.Track = track; k.Loading = loading;
                k.Tagged = tagged; k.Status = status; k.Title = title; k.Detail = detail; k.Path = path;
                BuildText(r, st, note);
                k.Text = r.Btune.tuneValue;
                return;
            }
            BuildText(r, st, note);
        }

        static void BuildText(radioscript r, Station st, string note)
        {
            string what = note ?? (st.Loading && st.Clip == null ? "..." : NowPlaying(st));
            // the game's own words and format for the frequency (radioscript.UpdValues), then ours
            string fr = r.amfm ? $"{ls.l.g(ls.w.am)} {r.FR:000}" : $"{ls.l.g(ls.w.fm)} {r.FR:00.0}";
            // another player's music we don't have: "fm 101.3  Road Tunes: X's music" (their name once, not twice)
            string name = st.Silent != null && st.Clock == null && st.BaseName != null ? st.BaseName : st.Name;
            r.Btune.tuneValue = fr + "  " + name + (what.Length > 0 ? ": " + what : "");
        }

        /// A radio stops playing ours: its sources and knob text go back to the game's.
        static void Release(radioscript r)
        {
            Ours.Remove(r);
            if ((object)r != null) Knobs.Remove(r);   // a destroyed radio too (Unity's == null), never C# null
            if (r == null) return;
            foreach (var st in ById.Values)
                if (st.Owner == r)
                {
                    if (r.SC != null && r.SC.clip == st.Clip) { r.SC.Stop(); r.SC.clip = null; }
                    st.Owner = null;
                }
            try { r.UpdValues(); } catch { }
        }

        /// Look at a radio's knob on one of our stations and press the skip key: the next song.
        static void SkipKey()
        {
            if (!Input.GetKeyDown(Plugin.SkipKey.Value) || mainscript.s == null || mainscript.s.player == null) return;
            var u = mainscript.s.player.lookedUsable;
            if (u == null) return;
            foreach (var r in Ours)
                if (r != null && (r.Btune == u || r.Bvolume == u || r.BChangeAMFM == u))
                {
                    var st = Tuned(r, out _);
                    if (st == null || st.IsStream || st.Clock == null || st.Player >= 0) return;   // another player's station: theirs to skip
                    st.Clock.Skip(Now);
                    return;
                }
        }

        [HarmonyPatch(typeof(radioscript), nameof(radioscript.SetRadio))]
        static class SetRadioPatch
        {
            [HarmonyPrefix]
            static bool Prefix(radioscript __instance)
            {
                long t0 = Cost.T0(), a0 = Cost.A0();
                try { return !SetRadio(__instance); }
                catch (Exception e) { Plugin.Fault("radio", e); return true; }
                finally { Cost.Add(Cost.SetRadio, t0, a0); }
            }
        }

        /// The game turns a radio off (or it loses power) by stopping its sources in Update: forget it as ours then.
        [HarmonyPatch(typeof(radioscript), nameof(radioscript.TurnRadio))]
        static class TurnRadioPatch
        {
            [HarmonyPostfix]
            static void Postfix(radioscript __instance, bool a) { if (!a && Ours.Contains(__instance)) Release(__instance); }
        }
    }
}
