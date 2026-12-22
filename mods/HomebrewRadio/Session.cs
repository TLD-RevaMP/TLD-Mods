using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using HomebrewRadio.Core;
using UnityEngine;

namespace HomebrewRadio
{
    /// Multiplayer (decision 3, PLAN.md section 5). In a session every player shares one "dial" record (Net.cs): their
    /// enabled stations (name, band, frequency, kind; a stream's address) and, for each music station, what plays as a
    /// fingerprint and when it started on the session clock (and its title only with "share what's playing"). Every
    /// machine merges all records into one dial the same way (Core.Dial.Merge: the host's first, clashes moved for the
    /// session). Another player's stream: this machine connects to it. Another player's music: played in sync from a
    /// file here with the same fingerprint, else static ("their music"). No file name or path ever leaves a machine.
    internal static class Session
    {
        internal sealed class Remote
        {
            public int Player;
            public string PlayerName;
            public Dial.Published Station;
            public Slot Slot;
            public Wire.NowPlaying Now;
        }

        /// Bumped when the session dial changes (Player rebuilds).
        internal static int Version;
        internal static readonly List<Remote> Others = new List<Remote>();
        private static readonly Dictionary<string, Slot> MySlots = new Dictionary<string, Slot>(StringComparer.OrdinalIgnoreCase);
        /// Each player's latest record (bytes), by player id: set by Net.cs on copies, and ours.
        internal static readonly Dictionary<int, byte[]> Records = new Dictionary<int, byte[]>();
        private static byte[] _mine = new byte[0];
        private static float _nextPublish;
        private static string _lastMerged = "";
        internal static bool InSession;

        /// Where our station sits: the session's place for it in a session, else its own.
        internal static Slot SlotOf(Stations.Live l) => InSession && MySlots.TryGetValue(l.Def.Id, out var s) ? s : l.Slot;

        /// Our record now: our stations, and what our music stations play (fingerprints).
        internal static byte[] MyRecord() => _mine;

        internal static void Tick()
        {
            bool now = Revamp.InSession;
            if (now != InSession)
            {
                InSession = now;
                if (!now) { Records.Clear(); Others.Clear(); MySlots.Clear(); _lastMerged = ""; }
                else Fingerprints.Start();
                Version++;   // Player rebuilds (and queues our files' fingerprints)
            }
            if (!InSession || Time.realtimeSinceStartup < _nextPublish) return;
            _nextPublish = Time.realtimeSinceStartup + 1f;
            Publish();
            try { if (Revamp.Found) Net.Collect(); } catch (Exception e) { Plugin.Fault("session dial", e); }
            Merge();
        }

        /// Our record from our stations; sent when its bytes change.
        private static void Publish()
        {
            var pubs = new List<Dial.Published>();
            var nows = new List<Wire.NowPlaying>();
            foreach (var l in Stations.All)
            {
                if (!l.Placed || !l.Enabled.Value || l.Def.Kind == StationKind.Empty) continue;
                pubs.Add(new Dial.Published { Id = l.Def.Id, Name = l.Def.Name, Slot = l.Slot, Kind = l.Def.Kind, Url = l.Def.Kind == StationKind.Stream ? l.Def.Streams[0] : null });
                if (l.Def.Kind != StationKind.Music || !Player.ById.TryGetValue(l.Def.Id, out var st) || st.Clock == null) continue;
                int track = st.Clock.Position(Player.Now, out _);
                if (track < 0) continue;
                var path = st.CurrentPath();
                if (path == null) continue;
                var fp = Plugin.SameFiles.Value ? Fingerprints.Of(path) : null;
                nows.Add(new Wire.NowPlaying
                {
                    StationId = l.Def.Id, Track = fp ?? new byte[0],
                    StartedAt = Revamp.SessionTime - (Player.Now - st.Clock.StartedAt),
                    Title = Plugin.ShareTitles.Value ? Player.NowPlaying(st) : null,
                });
            }
            var bytes = Wire.WriteDial(pubs, nows);
            bool changed = !bytes.SequenceEqual(_mine);
            if (changed) _mine = bytes;
            Net.MineChanged(changed);   // shares our dial once, sends a changed record, shares again if the first share was lost
            Records[Revamp.MyPlayerId] = _mine;
        }

        /// Every player's stations on one dial, the same on every machine.
        private static void Merge()
        {
            var all = new List<Dial.Published>();
            var nowOf = new Dictionary<string, Wire.NowPlaying>();
            foreach (var kv in Records.OrderBy(k => k.Key))
            {
                if (!Wire.ReadDial(kv.Value, kv.Key, out var pubs, out var nows)) continue;
                all.AddRange(pubs);
                foreach (var n in nows) nowOf[kv.Key + ":" + n.StationId] = n;
            }
            var merged = Stations.Dial.Merge(all);
            var key = string.Join(";", merged.Select(m => m.Station.Player + ":" + m.Station.Id + "@" + m.Slot + "|" + m.Station.Name + "|" + m.Station.Url));
            int me = Revamp.MyPlayerId;
            var others = new List<Remote>();
            var mine = new Dictionary<string, Slot>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in merged)
            {
                if (m.Station.Player == me) { mine[m.Station.Id] = m.Slot; continue; }
                nowOf.TryGetValue(m.Station.Player + ":" + m.Station.Id, out var np);
                others.Add(new Remote { Player = m.Station.Player, PlayerName = Revamp.PlayerName(m.Station.Player), Station = m.Station, Slot = m.Slot, Now = np });
            }
            Others.Clear(); Others.AddRange(others);
            MySlots.Clear(); foreach (var kv in mine) MySlots[kv.Key] = kv.Value;
            if (key != _lastMerged) { _lastMerged = key; Version++; }
            Player.Follow(Others);
        }

        /// Our music files' fingerprints (decision 3: same files play in sync), computed on a worker thread at low
        /// priority, kept in BepInEx/cache/HomebrewRadio/fingerprints.txt by path, size and time.
        internal static class Fingerprints
        {
            private static readonly ConcurrentDictionary<string, byte[]> ByPath = new ConcurrentDictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            private static readonly ConcurrentDictionary<string, string> ByHex = new ConcurrentDictionary<string, string>();
            private static readonly ConcurrentQueue<string> Wanted = new ConcurrentQueue<string>();
            private static Thread _worker;
            internal static int Known => ByPath.Count;
            private static string CacheFile => Path.Combine(BepInEx.Paths.CachePath, "HomebrewRadio", "fingerprints.txt");
            private static readonly Dictionary<string, string> Disk = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            internal static void Start()
            {
                if (!Plugin.SameFiles.Value) return;
                foreach (var st in Player.ById.Values) if (st.Player < 0) foreach (var t in st.AllFiles()) Wanted.Enqueue(t);
                if (_worker != null) return;
                _worker = new Thread(Work) { IsBackground = true, Name = "HomebrewRadio fingerprints", Priority = System.Threading.ThreadPriority.Lowest };
                _worker.Start();
            }

            /// The fingerprint of one of our files, or null while not known yet (it is queued).
            internal static byte[] Of(string path)
            {
                if (ByPath.TryGetValue(path, out var f)) return f;
                Wanted.Enqueue(path);
                if (_worker == null) Start();
                return null;
            }

            /// Our file with this fingerprint, or null.
            internal static string FileFor(byte[] fp) => fp != null && fp.Length == Core.Fingerprint.Size && ByHex.TryGetValue(Core.Fingerprint.Hex(fp), out var p) && File.Exists(p) ? p : null;

            private static void Work()
            {
                LoadDisk();
                var dirty = false;
                var lastSave = DateTime.UtcNow;
                while (true)
                {
                    while (Wanted.TryDequeue(out var p))
                    {
                        if (ByPath.ContainsKey(p)) continue;
                        try
                        {
                            var fi = new FileInfo(p);
                            if (!fi.Exists) continue;
                            string stamp = fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
                            byte[] fp;
                            if (Disk.TryGetValue(p, out var line) && line.StartsWith(stamp + "|")) fp = FromHex(line.Substring(stamp.Length + 1));
                            else { fp = Core.Fingerprint.Of(p); Disk[p] = stamp + "|" + Core.Fingerprint.Hex(fp); dirty = true; }
                            if (fp == null) continue;
                            ByPath[p] = fp; ByHex[Core.Fingerprint.Hex(fp)] = p;
                        }
                        catch { }
                    }
                    if (dirty && (DateTime.UtcNow - lastSave).TotalSeconds > 20) { SaveDisk(); dirty = false; lastSave = DateTime.UtcNow; }
                    Thread.Sleep(500);
                }
            }

            private static void LoadDisk()
            {
                try
                {
                    if (!File.Exists(CacheFile)) return;
                    foreach (var line in File.ReadAllLines(CacheFile))
                    {
                        int t = line.IndexOf('\t');
                        if (t > 0) Disk[line.Substring(0, t)] = line.Substring(t + 1);
                    }
                }
                catch { }
            }

            private static void SaveDisk()
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(CacheFile));
                    File.WriteAllLines(CacheFile, Disk.Select(kv => kv.Key + "\t" + kv.Value));
                }
                catch { }
            }

            private static byte[] FromHex(string h)
            {
                if (h == null || h.Length != Core.Fingerprint.Size * 2) return null;
                var b = new byte[Core.Fingerprint.Size];
                for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(h.Substring(2 * i, 2), 16);
                return b;
            }
        }
    }
}
