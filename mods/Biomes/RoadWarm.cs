using System;
using System.Collections.Generic;
using System.Threading;
using HarmonyLib;
using UnityEngine;
using Biomes.Core;

namespace Biomes
{
    /// The main road's tables built ahead of the game (on; dev cfg [Roads] WarmAhead off for tests). RoadLine builds them
    /// lazily, on whichever thread asks first: the road's path per 10 km chunk (under one lock) and the distance and
    /// road-height grids around it. The game's road generation asks for points 10+ km ahead on the main thread
    /// (12-20 caller census: roadClass.Generate < terrainGenScript.Upd, 93 % of its points over 10 km away), so the
    /// main thread built them there, or waited behind the lock. With this on, a background thread builds them for the
    /// chunk the player is in, one behind and Ahead in front, each time the player enters a new chunk. The same
    /// functions fill the same caches: the tables, and every answer, are the same; only the thread that builds them
    /// changes. 2026-12-20 on the bench (seed 12345, Steam absent): first usable 8.6 -> 7.7 s, the longest start frame
    /// 6.5 -> 4.9 s, the main thread's waits behind RoadLine's lock 1.4 s -> 0; the census (every generated road, path
    /// and grid block) identical with it on and off. Bridge: Biomes.RoadWarm.On / Stats; call Biomes.RoadWarm.Census <name>.
    [HarmonyPatch]
    public static class RoadWarm
    {
        public static volatile bool On = true;
        /// Chunks warmed north of the player's (the main road runs north).
        public static int Ahead = 2;
        /// Spacing (m) of the points along the path asked for distance and road height.
        public static double Step = 20;
        public static long Runs, Chunks, Points;
        public static double LastMs, TotalMs;
        public static string LastError = "";
        public static string Stats => $"on {On} runs {Runs} chunks {Chunks} points {Points} last {LastMs:F0} ms total {TotalMs:F0} ms {LastError}";

        static long _lastChunk = long.MinValue;
        static World _lastWorld;
        static float _next;
        static volatile bool _busy;

        [HarmonyPatch(typeof(mapSettingScript), "Update")]
        [HarmonyPostfix]
        static void Tick()
        {
            if (!On || _busy || !WorldChoice.Active || Landscape.Crossroads) return;
            var w = Landscape.World;
            if (w == null || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 1f;
            try
            {
                if (mainscript.s == null || mainscript.s.player == null) return;
                var g = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
                long n = (long)Math.Floor(g.z / RoadLine.ChunkSize);
                if (n == _lastChunk && ReferenceEquals(w, _lastWorld)) return;
                Kick(w, n);
            }
            catch (Exception e) { _busy = false; LastError = e.GetType().Name + ": " + e.Message; }
        }

        /// A Biomes world has just been made (WorldChoice, inside the scene's load, main thread): start on the chunk the
        /// player stands in (a new game: the road's start), so the tables are being built while the scene loads, before
        /// the game's first map frame asks for them. Tick follows the player from there.
        public static void WorldStarted()
        {
            if (!On || Landscape.Crossroads) return;
            var w = Landscape.World;
            if (w == null) return;
            double z = 0;
            try { if (mainscript.s != null && mainscript.s.player != null) z = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position).z; }
            catch { }
            if (_busy) return;
            Kick(w, (long)Math.Floor(z / RoadLine.ChunkSize));
        }

        static void Kick(World w, long n)
        {
            _lastChunk = n; _lastWorld = w; _busy = true;
            new Thread(() => Work(w, n)) { IsBackground = true, Name = "Biomes road ahead" }.Start();
        }

        static void Work(object world, long n)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                // the player's chunk and the ones ahead first (the game's road generation asks 10+ km ahead), then the one behind
                for (long j = 0; j <= Ahead + 1; j++)
                {
                    long k = j <= Ahead ? n + j : n - 1;
                    if (!On || !ReferenceEquals(Landscape.World, world)) break;
                    var p = RoadLine.Path(k);
                    if (p == null || p.PointCount == 0) continue;
                    Interlocked.Increment(ref Chunks);
                    double lx = double.NaN, lz = double.NaN;
                    for (int i = 0; i < p.PointCount; i++)
                    {
                        double x = p.Num(i, 0), z = p.Num(i, 1);
                        if (!double.IsNaN(lx) && (x - lx) * (x - lx) + (z - lz) * (z - lz) < Step * Step && i < p.PointCount - 1) continue;
                        lx = x; lz = z;
                        RoadLine.Distance(x, z);
                        RoadLine.RoadY(x, z);
                        Interlocked.Increment(ref Points);
                    }
                }
            }
            catch (Exception e) { LastError = e.GetType().Name + ": " + e.Message; }
            finally
            {
                LastMs = sw.Elapsed.TotalMilliseconds; TotalMs += LastMs;
                Interlocked.Increment(ref Runs);
                _busy = false;
            }
        }

        /// Tests (the identical-results check): writes BepInEx/Biomes-probe/roadcensus-<name>.txt, one line per generated
        /// road of the map's road generator (its elements' biome, road id and bones, hashed bit for bit) and per RoadLine
        /// table (paths, grid blocks). Compare two runs (warm-up on and off) on the keys both have.
        public static string Census(string name)
        {
            var lines = new List<string>();
            var ms = UnityEngine.Object.FindObjectOfType<mapSettingScript>();
            var rg = ms != null && ms.roadGens != null && ms.roadGens.Count > 0 ? ms.roadGens[0] : null;
            int roads = 0;
            if (rg != null)
                foreach (var kv in rg.chunks)
                    foreach (var r in kv.Value.roads)
                    {
                        if (!r.generated) continue;
                        ulong h = 14695981039346656037UL;
                        foreach (var el in r.roadElements)
                        {
                            h = Mix(h, (ulong)el.biome); h = Mix(h, (ulong)el.roadID);
                            foreach (var b in el.bonePos) { h = Mix(h, Bits(b.x)); h = Mix(h, Bits(b.y)); h = Mix(h, Bits(b.z)); }
                        }
                        lines.Add($"road {kv.Key.x:R},{kv.Key.z:R}/{r.selfID} {r.roadElements.Count} {h:x16}");
                        roads++;
                    }
            int pois = 0;
            if (ms != null && ms.poiGens != null)
                for (int gi = 0; gi < ms.poiGens.Count; gi++)
                {
                    var pg = ms.poiGens[gi];
                    if (pg == null || pg.chunks == null) continue;
                    foreach (var ch in pg.chunks)
                        foreach (var kv in ch.Value.pois)
                        {
                            var poi = kv.Value;
                            if (poi == null) continue;
                            lines.Add($"poi {gi} {Math.Round(poi.pos.x * 100)},{Math.Round(poi.pos.z * 100)} id {poi.id} y {Math.Round(poi.pos.y * 100)} rot {Math.Round(poi.rot.y * 10)} aligned {(poi.alignedToRoad ? 1 : 0)} spawned {(poi.pobj != null ? 1 : 0)}");
                            pois++;
                        }
                }
            int tables = RoadLine.TablesCensus(lines);
            lines.Sort(StringComparer.Ordinal);
            var dir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "Biomes-probe");
            System.IO.Directory.CreateDirectory(dir);
            var file = System.IO.Path.Combine(dir, "roadcensus-" + name + ".txt");
            System.IO.File.WriteAllLines(file, lines);
            return $"{roads} roads, {pois} buildings, {tables} tables -> {file}";
        }

        internal static ulong Bits(double v) => (ulong)BitConverter.DoubleToInt64Bits(v);
        internal static ulong Mix(ulong h, ulong v)
        {
            for (int i = 0; i < 8; i++) { h ^= (v >> (8 * i)) & 0xff; h *= 1099511628211UL; }
            return h;
        }
    }
}
