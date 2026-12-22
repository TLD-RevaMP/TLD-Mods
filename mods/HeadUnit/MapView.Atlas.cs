using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using TLDRevamp.Multiplayer;

namespace HeadUnit
{
    /// The far zooms' roads (25, 50, 100 km): TLD Revamp's road atlas (API 9), the world's roads worked out from the
    /// seed without loading them. Only a corridor along the main road is asked for (its chunks x -3..3, ±30 km: a way
    /// back to the main road never leaves it far, and the atlas keeps at most 240 chunks: a whole 100 km view is ~730).
    /// Every second (while a far zoom shows) the chunks in reach are asked for; when the ready ones change, a worker
    /// copies their links (the 15 m courses) and marks the ways back to the main road (MapLoops), for Build.
    /// With an older TLD Revamp (no atlas) none of this runs and the zoom ends at 10 km.
    public sealed partial class MapView
    {
        /// The corridor's half width in chunks, and the longest way back marked (m).
        public static int CorridorChunks = 2;   // 3 was 210 chunks at 100 km (the atlas at 238 of its 240); the ways back stay within ~15 km
        public static double LoopMaxM = 60000.0;
        private static RoadCopy[] _atlasSnapshot = new RoadCopy[0];
        private static int _atlasVersion, _atlasBusy;
        private static float _atlasAt;
        private static long _atlasKey = long.MinValue;
        // (no field of an atlas type: a class whose fields name a type an older TLD Revamp lacks may not load at all)
        private static readonly List<object> _atlasReady = new List<object>();
        private static int _atlasAsked, _atlasHave, _atlasLinks, _atlasLoops;
        private static double _atlasBuildMs, MaxAtlasTickMs;
        private static bool? _hasAtlas;

        /// The atlas is there (TLD Revamp with API 9) and answers for this world.
        public static bool AtlasReady()
        {
            if (_hasAtlas == null)
                try { _hasAtlas = AtlasType(); }
                catch (Exception) { _hasAtlas = false; }   // an older TLD Revamp: no RoadAtlas type
            if (_hasAtlas != true) return false;
            try { return AtlasAvailable(); } catch (Exception) { _hasAtlas = false; return false; }
        }
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool AtlasType() => typeof(RoadAtlas) != null;
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool AtlasAvailable() => RoadAtlas.Available;

        /// Main thread, each far redraw: once a second, the corridor's chunks in reach of (cx, cz) asked for; the ready
        /// ones, if they changed, to a worker.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AtlasTick(double cx, double cz, double reach)
        {
            if (UnityEngine.Time.realtimeSinceStartup < _atlasAt) return;
            _atlasAt = UnityEngine.Time.realtimeSinceStartup + 1f;
            long t0 = Stopwatch.GetTimestamp();
            double size = RoadAtlas.ChunkSize;
            RoadAtlas.ChunkAt(cx - reach, cz - reach, out int i0, out int j0);
            RoadAtlas.ChunkAt(cx + reach, cz + reach, out int i1, out int j1);
            i0 = Math.Max(i0, -CorridorChunks); i1 = Math.Min(i1, CorridorChunks);
            int world = RoadAtlas.World;
            _atlasReady.Clear(); _atlasAsked = 0;
            long key = world * 1000003L;
            for (int i = i0; i <= i1; i++)
                for (int j = j0; j <= j1; j++)
                {
                    _atlasAsked++;
                    var c = RoadAtlas.Chunk(i, j);          // asks for it when not ready
                    if (c == null || c.World != world) continue;
                    _atlasReady.Add(c);
                    key = key * 31 + (i * 7919L + j);
                }
            _atlasHave = _atlasReady.Count;
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency; if (ms > MaxAtlasTickMs) MaxAtlasTickMs = ms;
            if (key == _atlasKey || Interlocked.CompareExchange(ref _atlasBusy, 1, 0) != 0) return;
            _atlasKey = key;
            var chunks = new RoadChunk[_atlasReady.Count];
            for (int k = 0; k < chunks.Length; k++) chunks[k] = (RoadChunk)_atlasReady[k];
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { AtlasBuild(chunks); }
                catch (Exception e) { _workerError = "atlas: " + e; }
                finally { Interlocked.Exchange(ref _atlasBusy, 0); }
            });
        }

        /// Worker: the chunks' links as road copies, the ways back marked.
        private static void AtlasBuild(RoadChunk[] chunks)
        {
            long t0 = Stopwatch.GetTimestamp();
            var links = new List<RoadLink>(4096);
            var seen = new HashSet<(long, long)>();
            foreach (var c in chunks)
                if (c.Links != null)
                    foreach (var l in c.Links)
                        if (l != null && seen.Add(l.From < l.To ? (l.From, l.To) : (l.To, l.From))) links.Add(l);
            var plain = new MapLoops.Link[links.Count];
            for (int i = 0; i < links.Count; i++)
                plain[i] = new MapLoops.Link { A = links[i].From, B = links[i].To, Main = links[i].Kind == RoadKind.Main, Length = links[i].Length };
            var loop = MapLoops.Mark(plain, LoopMaxM);
            // the links drawn at the far zooms (main road, ways back): where a route's number may show there
            var shown = new HashSet<(long, long)>();
            for (int i = 0; i < links.Count; i++) if (plain[i].Main || loop[i]) shown.Add((Math.Min(plain[i].A, plain[i].B), Math.Max(plain[i].A, plain[i].B)));
            var copies = new RoadCopy[links.Count];
            int loops = 0;
            for (int i = 0; i < links.Count; i++)
            {
                var l = links[i];
                var xz = l.Coarse != null && l.Coarse.Length >= 4 ? l.Coarse : l.Path;
                var c = new RoadCopy { Xz = xz, Built = true, Main = plain[i].Main, Loop = loop[i], Count = xz.Length / 2 };
                c.MinX = c.MinZ = double.MaxValue; c.MaxX = c.MaxZ = double.MinValue;
                for (int k = 0; k < xz.Length; k += 2)
                {
                    if (xz[k] < c.MinX) c.MinX = xz[k];
                    if (xz[k] > c.MaxX) c.MaxX = xz[k];
                    if (xz[k + 1] < c.MinZ) c.MinZ = xz[k + 1];
                    if (xz[k + 1] > c.MaxZ) c.MaxZ = xz[k + 1];
                }
                copies[i] = c;
                if (loop[i]) loops++;
            }
            _atlasLinks = links.Count; _atlasLoops = loops;
            _atlasBuildMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            _atlasSnapshot = copies;
            _shownFar = shown;
            Interlocked.Increment(ref _atlasVersion);
        }

        private static string AtlasDescribe()
        {
            if (!AtlasReady()) return "atlas: none";
            return $"atlas: {_atlasHave} of {_atlasAsked} chunks ready, {_atlasLinks} links, {_atlasLoops} on ways back, worker {_atlasBuildMs:0.0} ms, ask max {MaxAtlasTickMs:0.00} ms";
        }
    }
}
