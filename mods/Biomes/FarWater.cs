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
    /// Coarse tiles (TileM, levels every GridM, the shore found between them, on worker threads; no creeks), never where a
    /// near water tile is made (WaterSurfaces.Covers): a tile next to the near ring builds its mesh again when that ring moves.
    /// Laid on the distant land (Laid): that land is flat between points ~122 m apart, and ran over the channel in most
    /// places, so a river lifted by a fixed 6 m showed from the air as pieces with gaps (playtest 2026-12-23). Each point of
    /// the water now stands over that flat triangle too, worked out here from the same points.
    public static class FarWater
    {
        public const double TileM = 512, GridM = 16;
        /// How far (m) far water is drawn; 0: off.
        public static double FarM = 11500;
        /// Over the distant land's own triangles, by LaidOver m; off: FarLift alone, as before.
        public static bool Laid = true;
        public static double LaidOver = 2.5;
        /// Blocks of cells asked first whether any water can be there (Core.Water.AnyNear).
        const int Block = 8;
        public static long Blocks, DryBlocks;
        /// The distant layer's points: their spacing and where its grid starts (0: no such layer now).
        static float _s; static double _off; static float _layerAt;
        static readonly ConcurrentDictionary<(long, long), float> _land = new ConcurrentDictionary<(long, long), float>();

        static void Layer()
        {
            if (Time.time < _layerAt && _layerAt - Time.time < 6) return;
            _layerAt = Time.time + 5;
            float s = 0; double off = 0;
            foreach (var g in UnityEngine.Object.FindObjectsOfType<terrainGenScript>())
                if (g.isDistantTerrain && g.vertexDist > 10 && g.vertexDist < 500) { s = g.vertexDist; off = -g.tileSize * 0.5; }
            if (Math.Abs(s - _s) > 0.001f || Math.Abs(off - _off) > 0.001) { if (_s != 0) Clear(); _s = s; _off = off; _land.Clear(); }
        }

        /// The distant land's flat triangle over x/z (the game's: split from its south-west to its north-east corner).
        static double Land(Core.World w, float s, double off, double x, double z)
        {
            double gx = (x - off) / s, gz = (z - off) / s; long i = (long)Math.Floor(gx), j = (long)Math.Floor(gz); double fx = gx - i, fz = gz - j;
            double At(long a, long b)
            {
                if (_land.TryGetValue((a, b), out float h)) return h;
                h = (float)FarSkyline.PointHeight(w, off + a * (double)s, off + b * (double)s, s); _land[(a, b)] = h; return h;
            }
            double h00 = At(i, j), h11 = At(i + 1, j + 1);
            if (fx >= fz) { double h10 = At(i + 1, j); return h00 + (h10 - h00) * fx + (h11 - h10) * fz; }
            double h01 = At(i, j + 1); return h00 + (h01 - h00) * fz + (h11 - h01) * fx;
        }
        public static int Tiles, WetTiles, Pending, Remade;
        public static long SampleTicks, Samples, MeshTicks;

        sealed class Tile
        {
            public long Key; public int Epoch; public bool Later;   // Later: the job had no time for it, asked again
            public double X0, Z0; public float[] Levels, Land; public byte[] CutX, CutZ; public float LandS; public bool[] Ice;   // Levels null: dry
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
            if (FarM <= WaterSurfaces.NearM || !WaterSurfaces.On || !WorldChoice.Active || w == null || mainscript.s == null || mainscript.s.player == null)
            { if (_tiles.Count > 0 || _asked.Count > 0) Clear(); return; }
            if (!ReferenceEquals(w, _world)) { Clear(); _world = w; }
            Layer();
            double near = WaterSurfaces.NearM;
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            for (int wet = 0; wet < 2 && _done.TryDequeue(out var t);)
            {
                Pending--;
                if (t.Epoch != _epoch || !_asked.Contains(t.Key)) continue;
                if (t.Later) { _asked.Remove(t.Key); continue; }
                Tiles++;
                if (t.Levels == null) continue;
                wet++;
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
            _next = Time.time + 0.1f;
            long ci = (long)Math.Floor(me.x / TileM), cj = (long)Math.Floor(me.z / TileM);
            int r = (int)Math.Ceiling(FarM / TileM);
            var want = new List<(double d, long i, long j)>();
            for (long i = ci - r; i <= ci + r; i++)
                for (long j = cj - r; j <= cj + r; j++)
                {
                    double d = Dist(i, j, me);
                    if (d > FarM + TileM * 0.71 || Far(i, j, me) < near - 1) continue;   // (wholly inside the near ring: none)
                    long key = Key(i, j);
                    if (!_asked.Contains(key)) want.Add((d, i, j));
                }
            want.Sort((a, b) => a.d.CompareTo(b.d)); Wanted = want.Count; Looks++;
            // the pool is shared with the terrain's tiles (RevaMP's AsyncTerrain) and the trees: under Proton every busy
            // pool thread is taken from the main and render threads on a 4-thread CPU (biomes-perf, 2026-12-15). So a
            // quarter of the threads at most, and none while terrain tiles are on their way (near land first); after
            // 4 s of waiting one goes anyway (the terrain's own counters may not add up after a reset)
            if (TerrainBusy()) { if (_waitSince < 0) _waitSince = Time.time; if (Time.time - _waitSince < 0.4f) want.Clear(); else _waitSince = -1; }
            else _waitSince = -1;
            // a job takes the next few of them, for up to JobMs of work: most tiles are dry and cost little (one tile a job and a
            // job a second at most made the rivers grow for minutes, seen from above 2026-12-23)
            int at = 0;
            while (Jobs < Workers && at < want.Count)
            {
                var some = new List<(long key, double x0, double z0)>();
                for (; at < want.Count && some.Count < 32; at++) { var (_, i, j) = want[at]; long key = Key(i, j); _asked.Add(key); Pending++; some.Add((key, i * TileM, j * TileM)); }
                int epoch = _epoch; var world = w; float ls = Laid ? _s : 0; double off = _off; Interlocked.Increment(ref Jobs);
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); bool late = false;
                        foreach (var (key, x0, z0) in some)
                        {
                            if (!late) Sample(world, key, epoch, x0, z0, ls, off); else _done.Enqueue(new Tile { Key = key, Epoch = epoch, Later = true });
                            late |= (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency > JobMs;
                        }
                    }
                    finally { Interlocked.Decrement(ref Jobs); }
                });
            }
            var gone = new List<long>();
            foreach (var key in _asked)
            {
                Unkey(key, out long i, out long j);
                if (Dist(i, j, me) > FarM + 2 * TileM || Far(i, j, me) < near - TileM) gone.Add(key);
            }
            foreach (var key in gone)
            {
                _asked.Remove(key);
                if (_tiles.TryGetValue(key, out var t)) { Drop(t); _tiles.Remove(key); WetTiles--; }
            }
        }

        public const double JobMs = 120;
        public static int Jobs, Wanted, Looks;
        /// Sampling jobs at once: a quarter of the processor's threads, 1 to 3 (as TreeGen and AsyncTerrain).
        public static int Workers = Math.Max(1, Math.Min(3, Environment.ProcessorCount / 4));
        public static long TerrainWaits;
        static float _waitSince = -1, _terrainMoved = -9;
        static long _terrainAt;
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
                // (and moving: a tile the game threw away meanwhile stays in the count for good, and with it the far water
                // came at one job every 1.5 s, 2026-12-23)
                long at = (long)_terrain[0].GetValue(null) + (long)_terrain[1].GetValue(null);
                if (at != _terrainAt) { _terrainAt = at; _terrainMoved = Time.time; }
                if (n > 0 && Time.time - _terrainMoved < 1) { TerrainWaits++; return true; }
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
            return dx * dx + dz * dz < Math.Pow(WaterSurfaces.NearM + 4 * WaterSurfaces.TileM, 2);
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

        static void Sample(Core.World w, long key, int epoch, double x0, double z0, float ls, double off)
        {
            var t = new Tile { Key = key, Epoch = epoch, X0 = x0, Z0 = z0, LandS = ls };
            bool creeks = Core.Water.NoCreeks; Core.Water.NoCreeks = true;
            try
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                int n = (int)(TileM / GridM) + 1, asked = 0;
                float[] lv = null;
                for (int bj = 0; bj < n - 1; bj += Block)
                    for (int bi = 0; bi < n - 1; bi += Block)
                    {
                        Interlocked.Increment(ref Blocks);
                        double half = Block * GridM * 0.5;
                        if (!w.Waters.AnyNear(x0 + bi * GridM + half, z0 + bj * GridM + half, half * 1.42)) { Interlocked.Increment(ref DryBlocks); continue; }
                        if (lv == null) { lv = new float[n * n]; for (int q = 0; q < lv.Length; q++) lv[q] = float.NegativeInfinity; }
                        for (int j = bj; j <= bj + Block; j++)
                            for (int i = bi; i <= bi + Block; i++)
                                if (float.IsNegativeInfinity(lv[j * n + i]))
                                {
                                    // (most points of a block with water in it are dry land: the quick question first)
                                    if (!w.Waters.AnyNear(x0 + i * GridM, z0 + j * GridM, 0)) { lv[j * n + i] = float.NaN; continue; }
                                    lv[j * n + i] = (float)w.WaterLevel(x0 + i * GridM, z0 + j * GridM); asked++;
                                }
                    }
                bool any = false;
                if (lv != null) for (int q = 0; q < lv.Length; q++) { if (float.IsNegativeInfinity(lv[q])) lv[q] = float.NaN; any |= !float.IsNaN(lv[q]); }
                if (any)
                {
                    var ice = new bool[n * n]; var cx = new byte[n * n]; var cz = new byte[n * n]; var land = ls > 0 ? new float[n * n] : null;
                    // the shore between a wet and a dry point, to ~1 m: its share of the way from the first to the second
                    byte Cut(double ax, double az, double dx, double dz, bool wetFirst)
                    {
                        double lo = 0, hi = 1;
                        for (int k = 0; k < 4; k++) { double m = (lo + hi) / 2; asked++; if (!double.IsNaN(w.WaterLevel(ax + dx * m, az + dz * m)) == wetFirst) lo = m; else hi = m; }
                        return (byte)Math.Round((lo + hi) / 2 * 255);
                    }
                    for (int j = 0; j < n; j++)
                        for (int i = 0; i < n; i++)
                        {
                            int q = j * n + i; double px = x0 + i * GridM, pz = z0 + j * GridM; bool wet = !float.IsNaN(lv[q]);
                            if (wet) ice[q] = w.Waters.Frozen(px, pz);
                            if (i + 1 < n && wet != !float.IsNaN(lv[q + 1])) cx[q] = Cut(px, pz, GridM, 0, wet);
                            if (j + 1 < n && wet != !float.IsNaN(lv[q + n])) cz[q] = Cut(px, pz, 0, GridM, wet);
                        }
                    if (land != null)
                        for (int j = 0; j < n; j++)
                            for (int i = 0; i < n; i++)
                            {
                                bool by = false;   // (only by water: a tile's far corners need none)
                                for (int dj = -1; dj <= 1 && !by; dj++) for (int di = -1; di <= 1 && !by; di++)
                                { int a = i + di, b = j + dj; by = a >= 0 && b >= 0 && a < n && b < n && !float.IsNaN(lv[b * n + a]); }
                                land[j * n + i] = by ? (float)Land(w, ls, off, x0 + i * GridM, z0 + j * GridM) : float.NaN;
                            }
                    t.Levels = lv; t.Ice = ice; t.CutX = cx; t.CutZ = cz; t.Land = land;
                }
                Interlocked.Add(ref SampleTicks, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
                Interlocked.Add(ref Samples, asked);
            }
            catch (Exception e) { Plugin.Once("far water sample", e); }
            finally { Core.Water.NoCreeks = creeks; }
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
                t.Go.transform.position = mainscript.UnityPosFromGlobal(new Vector3d(t.X0, 0, t.Z0));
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
                mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = false; WaterSurfaces.Plain(mr);
            }
        }

        /// Each cell's wet part (of this kind: ice or open), cut at the shore; over its level by FarLift and over the
        /// distant land's triangle by LaidOver.
        static Mesh Build(Tile t, bool frozen)
        {
            int n = (int)(TileM / GridM) + 1;
            var verts = new List<Vector3>(); var tris = new List<int>(); var uvs = new List<Vector2>();
            var lv = t.Levels; float lift = (float)WaterSurfaces.FarLift, over = (float)LaidOver;
            var at = new Dictionary<int, int>();   // a point (2 q) or a cut (along x: 2 q + 1, along z: its own keys) to its vertex
            int V(int key, float x, float z, float level, float land)
            {
                if (at.TryGetValue(key, out int v)) return v;
                float y = level + lift; if (!float.IsNaN(land) && land + over > y) y = land + over;
                // where it meets a near tile, at the water's own level as that one: the distant land is still pushed down there,
                // and the step between the two showed as a line across the river
                if (ByNearTile(t.X0 + x, t.Z0 + z)) y = level;
                at[key] = v = verts.Count; verts.Add(new Vector3(x, y, z));
                uvs.Add(new Vector2((float)((t.X0 % 64 + x) / 16), (float)((t.Z0 % 64 + z) / 16)));
                return v;
            }
            var poly = new int[8]; float g = (float)GridM;
            for (int j = 0; j + 1 < n; j++)
                for (int i = 0; i + 1 < n; i++)
                {
                    int a = j * n + i; int wet = 0; bool ice = false;
                    // round the cell: south-west, north-west, north-east, south-east (seen from above clockwise)
                    for (int k = 0; k < 4; k++) { int q = Corner(a, k, n); if (!float.IsNaN(lv[q])) { wet++; ice |= t.Ice[q]; } }
                    if (wet == 0 || ice != frozen) continue;
                    if (WaterSurfaces.Covers(t.X0 + (i + 0.5) * GridM, t.Z0 + (j + 0.5) * GridM)) continue;
                    int c = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        int q = Corner(a, k, n), p = Corner(a, (k + 1) & 3, n); bool qw = !float.IsNaN(lv[q]), pw = !float.IsNaN(lv[p]);
                        float qx = q % n * g, qz = q / n * g;
                        if (qw) poly[c++] = V(q * 3, qx, qz, lv[q], t.Land == null ? float.NaN : t.Land[q]);
                        if (qw == pw) continue;
                        int lo = Math.Min(q, p); bool alongX = Math.Abs(p - q) == 1; float f = (alongX ? t.CutX[lo] : t.CutZ[lo]) / 255f;
                        float la = t.Land == null ? float.NaN : t.Land[lo], lb = t.Land == null ? float.NaN : t.Land[Math.Max(q, p)];
                        poly[c++] = V(lo * 3 + (alongX ? 1 : 2), lo % n * g + (alongX ? f * g : 0), lo / n * g + (alongX ? 0 : f * g), qw ? lv[q] : lv[p], la + (lb - la) * f);
                    }
                    for (int k = 1; k + 1 < c; k++) { tris.Add(poly[0]); tris.Add(poly[k]); tris.Add(poly[k + 1]); }
                }
            if (tris.Count == 0) return null;
            var m = new Mesh { name = frozen ? "BiomesFarIce" : "BiomesFarWater" };
            if (verts.Count > 65000) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(verts); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
            var look = new List<Vector4>(verts.Count); for (int k = 0; k < verts.Count; k++) look.Add(new Vector4(0, 0, 2.5f, 0)); m.SetUVs(1, look);   // (deep, no flow to be seen from here)
            // (flat water's normals: the slope down to the near water would be lit as a bank, a line across the river)
            var up = new List<Vector3>(verts.Count); for (int k = 0; k < verts.Count; k++) up.Add(Vector3.up);
            m.SetNormals(up); m.RecalculateBounds();
            return m;
        }
        static bool ByNearTile(double x, double z) => WaterSurfaces.Covers(x - 1, z - 1) || WaterSurfaces.Covers(x + 1, z - 1) || WaterSurfaces.Covers(x - 1, z + 1) || WaterSurfaces.Covers(x + 1, z + 1);
        static int Corner(int a, int k, int n) => k == 0 ? a : k == 1 ? a + n : k == 2 ? a + n + 1 : a + 1;

        static void Drop(Tile t)
        {
            if (t.Water != null) UnityEngine.Object.Destroy(t.Water);
            if (t.IceMesh != null) UnityEngine.Object.Destroy(t.IceMesh);
            if (t.Go != null) UnityEngine.Object.Destroy(t.Go);
            t.Water = t.IceMesh = null; t.Go = null;
        }

        /// Tests: the distant land as worked out here.
        public static double LandAt(Core.World w, double x, double z) => _s > 0 ? Land(w, _s, _off, x, z) : double.NaN;
        /// Tests: the far tiles' objects.
        public static IEnumerable<GameObject> Roots() { foreach (var t in _tiles.Values) if (t.Go != null) yield return t.Go; }

        public static void Clear()
        {
            _epoch++;
            foreach (var t in _tiles.Values) Drop(t);
            _tiles.Clear(); _asked.Clear();
            Tiles = WetTiles = 0; _land.Clear();
            _world = null;
        }

        public static string Stats =>
            $"far water: tiles {Tiles}, wet {WetTiles}, pending {Pending}, meshes made {Remade} ({MeshTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F1} ms), " +
            $"workers {Workers} ({Jobs} busy), still to do {Wanted}, looks {Looks}, asked {_asked.Count}, terrain waits {TerrainWaits}, blocks {Blocks} ({DryBlocks} dry), sampling {SampleTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F0} ms for {Samples} points, out to {FarM} m";
    }
}
