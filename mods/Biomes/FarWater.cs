using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;

namespace Biomes
{
    /// Rivers and lakes beyond the water's draw distance (WaterSurfaces.DrawM) out to FarM: seen from a height the rivers
    /// ended at the draw edge and went on as dry beds in the game's distant terrain (playtest 2026-12-14).
    /// Coarse tiles (TileM, levels every GridM, on worker threads; no creeks, no fine shore), lifted over the distant
    /// terrain as the near water is there (WaterSurfaces.FarLift), and never where a near water tile is made
    /// (WaterSurfaces.Covers): a tile next to the near ring builds its mesh again when that ring moves.
    public static class FarWater
    {
        public const double TileM = 512, GridM = 16;
        /// How far (m) far water is drawn; 0: off.
        public static double FarM = 3000;
        public static int Tiles, WetTiles, Pending, Remade;
        public static long SampleTicks, Samples, MeshTicks;

        sealed class Tile
        {
            public long Key; public int Epoch; public double X0, Z0; public float[] Levels; public bool[] Ice;   // Levels null: dry
            public GameObject Go; public Mesh Water, IceMesh; public int Built = -1; public int Mask = -1;   // the NearVersion its mesh left out; which near tiles it covered
        }

        static readonly Dictionary<long, Tile> _tiles = new Dictionary<long, Tile>();
        static readonly HashSet<long> _asked = new HashSet<long>();
        static readonly ConcurrentQueue<Tile> _done = new ConcurrentQueue<Tile>();
        static float _next;
        static int _epoch;
        static Core.World _world;

        static long Key(long i, long j) => (i + 1000000) * 2000003L + (j + 1000000);
        static void Unkey(long k, out long i, out long j) { i = k / 2000003L - 1000000; j = k % 2000003L - 1000000; }

        public static void Tick()
        {
            var w = Landscape.World;
            if (FarM <= WaterSurfaces.DrawM || !WaterSurfaces.On || !WorldChoice.Active || w == null || mainscript.s == null || mainscript.s.player == null)
            { if (_tiles.Count > 0 || _asked.Count > 0) Clear(); return; }
            if (!ReferenceEquals(w, _world)) { Clear(); _world = w; }
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            for (int k = 0; k < 2 && _done.TryDequeue(out var t); k++)
            {
                Pending--;
                if (t.Epoch != _epoch || !_asked.Contains(t.Key)) continue;
                Tiles++;
                if (t.Levels == null) continue;
                _tiles[t.Key] = t; WetTiles++;
                Remake(t);
            }
            // tiles by the near ring: their meshes again once the near tiles changed (two a frame)
            int remade = 0;
            foreach (var t in _tiles.Values)
            {
                if (remade >= 2) break;
                if (t.Built == WaterSurfaces.NearVersion || !ByNear(t, me)) continue;
                t.Built = WaterSurfaces.NearVersion;
                if (NearMask(t) == t.Mask) continue;   // the near tiles over this one are as they were
                Remake(t); remade++;
            }
            if (Time.time < _next) return;
            _next = Time.time + 1f;
            long ci = (long)Math.Floor(me.x / TileM), cj = (long)Math.Floor(me.z / TileM);
            int r = (int)Math.Ceiling(FarM / TileM);
            var want = new List<(double d, long i, long j)>();
            for (long i = ci - r; i <= ci + r; i++)
                for (long j = cj - r; j <= cj + r; j++)
                {
                    double d = Dist(i, j, me);
                    if (d > FarM + TileM * 0.71 || Far(i, j, me) < WaterSurfaces.DrawM - 1) continue;   // (wholly inside the near ring: none)
                    long key = Key(i, j);
                    if (!_asked.Contains(key)) want.Add((d, i, j));
                }
            want.Sort((a, b) => a.d.CompareTo(b.d));
            // the pool is shared with the terrain's tiles (RevaMP's AsyncTerrain) and the trees: under Proton every busy
            // pool thread is taken from the main and render threads on a 4-thread CPU (biomes-perf, 2026-12-15). So a
            // quarter of the threads at most, and none while terrain tiles are on their way (near land first); after
            // 4 s of waiting one goes anyway (the terrain's own counters may not add up after a reset)
            if (TerrainBusy()) { if (_waitSince < 0) _waitSince = Time.time; if (Time.time - _waitSince < 4) want.Clear(); }
            else _waitSince = -1;
            foreach (var (_, i, j) in want)
            {
                if (Pending >= Workers) break;
                long key = Key(i, j);
                _asked.Add(key); Pending++;
                int epoch = _epoch; var world = w; double x0 = i * TileM, z0 = j * TileM;
                ThreadPool.QueueUserWorkItem(_ => Sample(world, key, epoch, x0, z0));
            }
            var gone = new List<long>();
            foreach (var key in _asked)
            {
                Unkey(key, out long i, out long j);
                if (Dist(i, j, me) > FarM + 2 * TileM || Far(i, j, me) < WaterSurfaces.DrawM - TileM) gone.Add(key);
            }
            foreach (var key in gone)
            {
                _asked.Remove(key);
                if (_tiles.TryGetValue(key, out var t)) { Drop(t); _tiles.Remove(key); WetTiles--; }
            }
        }

        /// Sampling jobs at once: a quarter of the processor's threads, 1 to 3 (as TreeGen and AsyncTerrain).
        public static int Workers = Math.Max(1, Math.Min(3, Environment.ProcessorCount / 4));
        public static long TerrainWaits;
        static float _waitSince = -1;
        static System.Reflection.FieldInfo[] _terrain;
        /// Whether RevaMP's AsyncTerrain has tiles in flight (dispatched less those placed or dropped).
        static bool TerrainBusy()
        {
            if (_terrain == null)
            {
                var t = HarmonyLib.AccessTools.TypeByName("TLDRevamp.Fixes.AsyncTerrain");
                _terrain = t == null ? new System.Reflection.FieldInfo[0] : new[] { "Dispatched", "Placed", "DroppedStale", "DroppedUnneeded", "Errors" }
                    .Select(n => HarmonyLib.AccessTools.Field(t, n)).ToArray();
                if (_terrain.Any(f => f == null)) _terrain = new System.Reflection.FieldInfo[0];
            }
            if (_terrain.Length == 0) return false;
            try
            {
                long n = (long)_terrain[0].GetValue(null);
                for (int k = 1; k < _terrain.Length; k++) n -= (long)_terrain[k].GetValue(null);
                if (n > 0) { TerrainWaits++; return true; }
            }
            catch { }
            return false;
        }

        static double Dist(long i, long j, Vector3d me) { double dx = (i + 0.5) * TileM - me.x, dz = (j + 0.5) * TileM - me.z; return Math.Sqrt(dx * dx + dz * dz); }
        /// The tile's farthest corner from the player.
        static double Far(long i, long j, Vector3d me)
        {
            double dx = Math.Max(Math.Abs(i * TileM - me.x), Math.Abs((i + 1) * TileM - me.x)), dz = Math.Max(Math.Abs(j * TileM - me.z), Math.Abs((j + 1) * TileM - me.z));
            return Math.Sqrt(dx * dx + dz * dz);
        }
        /// Whether the tile can meet the near tiles (they reach out to DrawM + 3 near tiles).
        static bool ByNear(Tile t, Vector3d me)
        {
            double cx = Math.Max(t.X0, Math.Min(me.x, t.X0 + TileM)), cz = Math.Max(t.Z0, Math.Min(me.z, t.Z0 + TileM));
            double dx = cx - me.x, dz = cz - me.z;
            return dx * dx + dz * dz < Math.Pow(WaterSurfaces.DrawM + 4 * WaterSurfaces.TileM, 2);
        }

        /// Which of the near tiles over this one are made (a bit each: 4 x 4 of them).
        static int NearMask(Tile t)
        {
            int m = 0, k = 0, per = (int)(TileM / WaterSurfaces.TileM);
            for (int j = 0; j < per; j++)
                for (int i = 0; i < per; i++, k++)
                    if (WaterSurfaces.Covers(t.X0 + (i + 0.5) * WaterSurfaces.TileM, t.Z0 + (j + 0.5) * WaterSurfaces.TileM)) m |= 1 << k;
            return m;
        }

        static void Sample(Core.World w, long key, int epoch, double x0, double z0)
        {
            var t = new Tile { Key = key, Epoch = epoch, X0 = x0, Z0 = z0 };
            try
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                int n = (int)(TileM / GridM) + 1;
                var lv = new float[n * n]; var ice = new bool[n * n]; bool any = false;
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        double px = x0 + i * GridM, pz = z0 + j * GridM;
                        double l = w.WaterLevel(px, pz);
                        lv[j * n + i] = (float)l;
                        if (!double.IsNaN(l)) { any = true; ice[j * n + i] = w.Waters.Frozen(px, pz); }
                    }
                if (any) { t.Levels = lv; t.Ice = ice; }
                Interlocked.Add(ref SampleTicks, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
                Interlocked.Add(ref Samples, n * n);
            }
            catch (Exception e) { Plugin.Once("far water sample", e); }
            _done.Enqueue(t);
        }

        /// The tile's meshes from its levels, leaving out the cells a near water tile covers.
        static void Remake(Tile t)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            t.Built = WaterSurfaces.NearVersion; t.Mask = NearMask(t); Remade++;
            var water = Build(t, false); var ice = Build(t, true);
            if (t.Go == null && (water != null || ice != null))
            {
                t.Go = new GameObject("BiomesFarWater");
                t.Go.transform.position = mainscript.UnityPosFromGlobal(new Vector3d(t.X0, WaterSurfaces.FarLift, t.Z0));
                var v = t.Go.AddComponent<visszarako>(); v.moveWhenParented = true; v.dontlookUnderMap = true;
            }
            Set(t, ref t.Water, water, false);
            Set(t, ref t.IceMesh, ice, true);
            MeshTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        }

        static void Set(Tile t, ref Mesh had, Mesh now, bool frozen)
        {
            if (had != null) UnityEngine.Object.Destroy(had);
            had = now;
            if (t.Go == null) return;
            var holder = frozen ? (t.Go.transform.Find("ice")?.gameObject) : t.Go;
            if (now == null) { if (holder != null) { var mf0 = holder.GetComponent<MeshFilter>(); if (mf0 != null) mf0.sharedMesh = null; } return; }
            if (holder == null) { holder = new GameObject("ice"); holder.transform.SetParent(t.Go.transform, false); }
            var mf = holder.GetComponent<MeshFilter>() ?? holder.AddComponent<MeshFilter>();
            mf.sharedMesh = now;
            var mr = holder.GetComponent<MeshRenderer>();
            if (mr == null)
            {
                mr = holder.AddComponent<MeshRenderer>();
                mr.sharedMaterial = frozen ? WaterSurfaces.IceMaterial() : WaterSurfaces.Material();
                mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = false;
            }
        }

        /// A quad for each cell with a wet corner (of this kind: ice or open), its dry corners at the wet ones' level.
        static Mesh Build(Tile t, bool frozen)
        {
            int n = (int)(TileM / GridM) + 1;
            var verts = new List<Vector3>(); var tris = new List<int>(); var uvs = new List<Vector2>();
            var lv = t.Levels;
            for (int j = 0; j + 1 < n; j++)
                for (int i = 0; i + 1 < n; i++)
                {
                    int a = j * n + i;
                    int wet = 0; float sum = 0;
                    foreach (int q in new[] { a, a + 1, a + n, a + n + 1 })
                        if (!float.IsNaN(lv[q]) && t.Ice[q] == frozen) { wet++; sum += lv[q]; }
                    if (wet == 0) continue;
                    if (WaterSurfaces.Covers(t.X0 + (i + 0.5) * GridM, t.Z0 + (j + 0.5) * GridM)) continue;
                    float fill = sum / wet;
                    int v0 = verts.Count;
                    foreach (var (di, dj) in new[] { (0, 0), (1, 0), (0, 1), (1, 1) })
                    {
                        int q = a + di + dj * n;
                        float y = !float.IsNaN(lv[q]) && t.Ice[q] == frozen ? lv[q] : fill;
                        verts.Add(new Vector3((float)((i + di) * GridM), y, (float)((j + dj) * GridM)));
                        uvs.Add(new Vector2((float)((t.X0 + (i + di) * GridM) / 16.0 % 1024), (float)((t.Z0 + (j + dj) * GridM) / 16.0 % 1024)));
                    }
                    tris.Add(v0); tris.Add(v0 + 2); tris.Add(v0 + 1); tris.Add(v0 + 1); tris.Add(v0 + 2); tris.Add(v0 + 3);
                }
            if (tris.Count == 0) return null;
            var m = new Mesh { name = frozen ? "BiomesFarIce" : "BiomesFarWater" };
            if (verts.Count > 65000) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(verts); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        static void Drop(Tile t)
        {
            if (t.Water != null) UnityEngine.Object.Destroy(t.Water);
            if (t.IceMesh != null) UnityEngine.Object.Destroy(t.IceMesh);
            if (t.Go != null) UnityEngine.Object.Destroy(t.Go);
            t.Water = t.IceMesh = null; t.Go = null;
        }

        /// Tests: the far tiles' objects.
        public static IEnumerable<GameObject> Roots() { foreach (var t in _tiles.Values) if (t.Go != null) yield return t.Go; }

        public static void Clear()
        {
            _epoch++;
            foreach (var t in _tiles.Values) Drop(t);
            _tiles.Clear(); _asked.Clear();
            Tiles = WetTiles = 0;
            _world = null;
        }

        public static string Stats =>
            $"far water: tiles {Tiles}, wet {WetTiles}, pending {Pending}, meshes made {Remade} ({MeshTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F1} ms), " +
            $"workers {Workers}, terrain waits {TerrainWaits}, sampling {SampleTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F0} ms for {Samples} points, out to {FarM} m";
    }
}
