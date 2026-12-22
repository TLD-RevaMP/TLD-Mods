using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;

namespace Biomes
{
    /// The water's surfaces (milestone 3): rivers and lakes (Core.Water) drawn in the game's own water shader
    /// (Custom/geneszWaterShader: depth fog, distortion, normal and vertex waves; the game uses it for its liquids).
    ///
    /// Tiles of TileM metres around the player, out to DrawM: each tile's water levels are sampled on a GridM grid on
    /// a worker thread (a level is a few microseconds; most tiles are dry and cost little), then the main thread builds
    /// one mesh for the tile's wet cells. A wet cell's dry corners take the level of its wet ones, so the surface
    /// reaches a little under the bank (the bank stands above the water, Core.Water.Carve) and the shore has no gap.
    /// Tiles carry the game's floating-origin component (visszarako) as its terrain tiles do, so they stay put when the
    /// world shifts. The water has no collider: the player and cars go through the surface (swimming comes next).
    public static class WaterSurfaces
    {
        public const double TileM = 128, GridM = 8;
        public static double DrawM = 1200;
        public static bool On = true;
        public static int Tiles, WetTiles, Pending;
        public static long SampleTicks, Samples;

        static readonly Dictionary<long, GameObject> _tiles = new Dictionary<long, GameObject>();
        /// Tests: each drawn tile's sampled levels (WaterStale compares them with the levels now).
        static readonly Dictionary<long, (double x0, double z0, float[] levels)> _levels = new Dictionary<long, (double, double, float[])>();
        public static bool KeepLevels;
        static readonly HashSet<long> _asked = new HashSet<long>();
        /// Goes up whenever the set of near tiles changes (FarWater draws only outside them).
        public static int NearVersion;
        /// Whether a near water tile is (or is being) made at global x/z: FarWater leaves those places to it.
        public static bool Covers(double x, double z) => _asked.Contains(Key((long)Math.Floor(x / TileM), (long)Math.Floor(z / TileM)));
        static readonly ConcurrentQueue<Built> _done = new ConcurrentQueue<Built>();
        static Material _material;
        static float _next;
        static int _epoch;
        static Core.World _world;

        sealed class Built
        {
            public long Key; public int Epoch; public double X0, Z0; public float[] Levels;   // NaN: dry
            public bool[] Ice;
            /// Cells a creek runs through: sampled finer (Sub per side) and cut at the water's exact edge.
            public Dictionary<int, Fine> Creeks;
            /// Open water's edge cells (rivers and lakes; some corners wet, some dry): sampled finer and cut where the ground
            /// rises over the water, so the shore is a line, not 8 m stair steps (seen from above, 2026-12-15).
            public Dictionary<int, Fine> Edges;
        }

        /// A creek cell's fine samples: levels (NaN dry) and how far inside the creek's water each is (NaN: no creek).
        sealed class Fine { public float[] Levels, Inside, Channel; public bool Ice; }

        /// Creek cells are sampled every GridM / Sub metres; the water reaches InsideMargin past the creek's edge, where its
        /// bank meets the level (no gap between water and bank).
        public const int Sub = 4;
        public const float InsideMargin = 0.5f;
        /// Open water's edges sampled finer (Edges). Off: the 8 m grid.
        public static bool EdgeSub = true;

        /// Called every frame from the plugin's runner.
        public static void Tick()
        {
            var w = Landscape.World;
            if (!On || !WorldChoice.Active || w == null || mainscript.s == null || mainscript.s.player == null) { if (_tiles.Count > 0 || _asked.Count > 0) Clear(); return; }
            if (!ReferenceEquals(w, _world)) { Clear(); _world = w; }
            // finished tiles: a few per frame
            for (int k = 0; k < 6 && _done.TryDequeue(out var b); k++)
            {
                Pending--;
                if (b.Epoch != _epoch) continue;
                try { Make(b); } catch (Exception e) { Plugin.Once("water tile", e); }
            }
            if (Time.time < _next) return;
            _next = Time.time + 0.5f;
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            long ci = (long)Math.Floor(me.x / TileM), cj = (long)Math.Floor(me.z / TileM);
            int r = (int)Math.Ceiling(DrawM / TileM);
            // nearest first
            var want = new List<(double d, long i, long j)>();
            for (long i = ci - r; i <= ci + r; i++)
                for (long j = cj - r; j <= cj + r; j++)
                {
                    double dx = (i + 0.5) * TileM - me.x, dz = (j + 0.5) * TileM - me.z, d = Math.Sqrt(dx * dx + dz * dz);
                    if (d > DrawM + TileM) continue;
                    long key = Key(i, j);
                    if (_asked.Contains(key)) continue;
                    want.Add((d, i, j));
                }
            want.Sort((a, b2) => a.d.CompareTo(b2.d));
            foreach (var (_, i, j) in want)
            {
                if (Pending >= 24) break;
                long key = Key(i, j);
                _asked.Add(key); Pending++; NearVersion++;
                int epoch = _epoch; var world = w;
                double x0 = i * TileM, z0 = j * TileM;
                ThreadPool.QueueUserWorkItem(_ => Sample(world, key, epoch, x0, z0));
            }
            // tiles out of reach go
            var gone = new List<long>();
            foreach (var key in _asked)
            {
                Unkey(key, out long i, out long j);
                double dx = (i + 0.5) * TileM - me.x, dz = (j + 0.5) * TileM - me.z;
                if (dx * dx + dz * dz > (DrawM + 3 * TileM) * (DrawM + 3 * TileM)) gone.Add(key);
            }
            foreach (var key in gone)
            {
                _asked.Remove(key); _lift.Remove(key); NearVersion++;
                if (_tiles.TryGetValue(key, out var go)) { if (go != null) UnityEngine.Object.Destroy(go); _tiles.Remove(key); WetTiles--; }
            }
            // beyond the detailed land the game draws its distant terrain, a point every 127 m: it runs over a river's
            // channel at its banks' height and hid the water there, from a height even 0.9 km off (2026-12-15: rivers
            // that stop and go on, seen from above). The water there is lifted over it, more the farther it is; near the
            // player it is back at its level before the detailed land reaches it.
            double shift = DetailedShift();
            foreach (var kv in _tiles)
            {
                var go = kv.Value; if (go == null) continue;
                Unkey(kv.Key, out long i, out long j);
                double dx = (i + 0.5) * TileM - me.x, dz = (j + 0.5) * TileM - me.z;
                double lift = FarLift * Noise01(FarLiftFrom + shift, FarLiftTo + shift, Math.Sqrt(dx * dx + dz * dz));
                _lift.TryGetValue(kv.Key, out double had);
                if (Math.Abs(lift - had) < 0.05) continue;
                go.transform.position += Vector3.up * (float)(lift - had);
                _lift[kv.Key] = lift;
            }
        }

        /// How much further out RevaMP's detailed terrain (its setting, 500-1000 m) ends than the game's own (~300 m):
        /// the distant terrain, and so the lift, starts that much further out. Without it the water 560-760 m off stood
        /// 4-9 m over the detailed ground there (grey sheets from a height and by bridges, the 2026-12-19 river audit).
        static System.Reflection.MethodInfo _shift; static bool _shiftLooked;
        public static double DetailedShift()
        {
            if (!_shiftLooked)
            {
                _shiftLooked = true;
                var t = HarmonyLib.AccessTools.TypeByName("TLDRevamp.Fixes.DetailedTerrain");
                _shift = t != null ? HarmonyLib.AccessTools.Method(t, "Shift") : null;
            }
            try { return _shift != null ? Convert.ToDouble(_shift.Invoke(null, null)) : 0; } catch { return 0; }
        }

        /// How far (m) water beyond the detailed land is lifted (in full from FarLiftTo m off the player, from FarLiftFrom).
        public static double FarLift = 6, FarLiftFrom = 560, FarLiftTo = 760;   // (the game's distant terrain from ~610 m)
        static readonly Dictionary<long, double> _lift = new Dictionary<long, double>();
        static double Noise01(double a, double b, double x) { double t = Math.Max(0, Math.Min(1, (x - a) / (b - a))); return t * t * (3 - 2 * t); }

        static long Key(long i, long j) => (i + 1000000) * 2000003L + (j + 1000000);
        static void Unkey(long k, out long i, out long j) { i = k / 2000003L - 1000000; j = k % 2000003L - 1000000; }

        static void Sample(Core.World w, long key, int epoch, double x0, double z0)
        {
            var b = new Built { Key = key, Epoch = epoch, X0 = x0, Z0 = z0 };
            try
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                int n = (int)(TileM / GridM) + 1;
                var lv = new float[n * n];
                var ice = new bool[n * n];
                bool any = false;
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        double px = x0 + i * GridM, pz = z0 + j * GridM;
                        double l = w.WaterLevel(px, pz);
                        lv[j * n + i] = (float)l;
                        if (!double.IsNaN(l)) { any = true; ice[j * n + i] = w.Waters.Frozen(px, pz); }
                    }
                // cells a creek runs through (or past, closer than a grid step): fine samples
                var inside = new float[n * n];
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                        inside[j * n + i] = (float)w.Waters.CreekInside(x0 + i * GridM, z0 + j * GridM);
                for (int j = 0; j + 1 < n; j++)
                    for (int i = 0; i + 1 < n; i++)
                    {
                        int a = j * n + i;
                        bool near = false;
                        foreach (int q in new[] { a, a + 1, a + n, a + n + 1 })
                            if (!float.IsNaN(inside[q]) && inside[q] > -(float)GridM * 1.5f) near = true;
                        if (!near) continue;
                        int m = Sub + 1;
                        var f = new Fine { Levels = new float[m * m], Inside = new float[m * m], Channel = new float[m * m] };
                        bool wetHere = false;
                        for (int fj = 0; fj < m; fj++)
                            for (int fi = 0; fi < m; fi++)
                            {
                                double px = x0 + (i + (double)fi / Sub) * GridM, pz = z0 + (j + (double)fj / Sub) * GridM;
                                double l = w.WaterLevel(px, pz);
                                f.Levels[fj * m + fi] = (float)l;
                                f.Inside[fj * m + fi] = (float)w.Waters.CreekInside(px, pz);
                                f.Channel[fj * m + fi] = (float)w.Waters.CreekChannelInside(px, pz);
                                if (!double.IsNaN(l)) wetHere = true;
                            }
                        if (!wetHere) continue;
                        f.Ice = w.Waters.Frozen(x0 + (i + 0.5) * GridM, z0 + (j + 0.5) * GridM);
                        if (b.Creeks == null) b.Creeks = new Dictionary<int, Fine>();
                        b.Creeks[a] = f;
                        any = true;
                    }
                // open water's edge cells: fine samples, how far the water stands over the ground (dry points never over 0)
                if (any && EdgeSub)
                    for (int j = 0; j + 1 < n; j++)
                        for (int i = 0; i + 1 < n; i++)
                        {
                            int a = j * n + i;
                            if (b.Creeks != null && b.Creeks.ContainsKey(a)) continue;
                            int wet = 0; float sum = 0;
                            foreach (int q in new[] { a, a + 1, a + n, a + n + 1 }) if (!float.IsNaN(lv[q])) { wet++; sum += lv[q]; }
                            if (wet == 0 || wet == 4) continue;
                            float cfill = sum / wet;
                            int m = Sub + 1;
                            var f = new Fine { Levels = new float[m * m], Inside = new float[m * m], Channel = new float[m * m] };
                            for (int fj = 0; fj < m; fj++)
                                for (int fi = 0; fi < m; fi++)
                                {
                                    double px = x0 + (i + (double)fi / Sub) * GridM, pz = z0 + (j + (double)fj / Sub) * GridM;
                                    double l = w.WaterLevel(px, pz), g = w.Height(px, pz);
                                    f.Levels[fj * m + fi] = (float)l;
                                    f.Inside[fj * m + fi] = (float)(!double.IsNaN(l) ? l - g : Math.Min(cfill - g, -0.01 - InsideMargin));   // (CreekCell adds InsideMargin: the water reaches that far up under the bank)
                                }
                            f.Ice = w.Waters.Frozen(x0 + (i + 0.5) * GridM, z0 + (j + 0.5) * GridM);
                            if (b.Edges == null) b.Edges = new Dictionary<int, Fine>();
                            b.Edges[a] = f;
                        }
                b.Levels = any ? lv : null;
                b.Ice = ice;
                Interlocked.Add(ref SampleTicks, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
                Interlocked.Add(ref Samples, n * n);
            }
            catch (Exception e) { Plugin.Once("water sample", e); }
            _done.Enqueue(b);
        }

        static void Make(Built b)
        {
            Tiles++;
            if (b.Levels == null) return;
            GameObject root = null;
            // three meshes: open water, ice, and creeks (shallow: their own clearer, lighter look)
            foreach (int kind in new[] { 0, 1, 2 })
            {
                bool frozen = kind == 1;
                var mesh = Build(b, frozen, kind == 2);
                if (mesh == null) continue;
                if (root == null)
                {
                    root = new GameObject("BiomesWater");
                    root.transform.position = mainscript.UnityPosFromGlobal(new Vector3d(b.X0, 0, b.Z0));
                    var v = root.AddComponent<visszarako>();
                    v.moveWhenParented = true;
                    v.dontlookUnderMap = true;
                }
                var go = kind == 0 ? root : new GameObject(frozen ? "BiomesIce" : "BiomesCreek");
                if (kind != 0) go.transform.SetParent(root.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = frozen ? IceMaterial() : kind == 2 ? ShallowMaterial() : Material();
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = true;
                // ice carries the player and cars (the water has no collider: swimming)
                if (frozen) go.AddComponent<MeshCollider>().sharedMesh = mesh;
                if (kind == 2) { var g = Build(b, false, true, true); if (g != null) GrassFlat(go, g); }
                // rivers and lakes too: the grass grows where the ground's colour says so, sampled coarser than the
                // waterline, and blades stood up through the water by the banks (playtest 2026-12-14)
                else if (kind == 0 && !frozen) GrassFlat(go, UnityEngine.Object.Instantiate(mesh));
                go.AddComponent<FarForest.DestroyMesh>().Mesh = mesh;
            }
            if (root != null) { _tiles[b.Key] = root; _lift.Remove(b.Key); WetTiles++; if (KeepLevels) _levels[b.Key] = (b.X0, b.Z0, b.Levels); }
        }

        /// Tests: show or hide one kind of water object (near = the near tiles' open water, ice = ice, creek = creeks,
        /// grass = the grass-flattening copies, far = FarWater's tiles), to tell what draws a picture.
        public static string Show(string what, bool on)
        {
            int n = 0;
            foreach (var go in _tiles.Values)
            {
                if (go == null) continue;
                if (what == "near") { var r = go.GetComponent<MeshRenderer>(); if (r != null) { r.enabled = on; n++; } }
                foreach (Transform c in go.transform)
                {
                    bool hit = (what == "grass" && c.name == "BiomesWaterGrass") || (what == "creek" && c.name == "BiomesCreek") || (what == "ice" && c.name == "BiomesIce");
                    if (hit) { c.gameObject.SetActive(on); n++; }
                    if (what == "grass") foreach (Transform cc in c) if (cc.name == "BiomesWaterGrass") { cc.gameObject.SetActive(on); n++; }
                }
            }
            if (what == "far") foreach (var go in FarWater.Roots()) { go.SetActive(on); n++; }
            return what + " " + (on ? "shown" : "hidden") + ": " + n;
        }

        /// Tests: water mesh vertices within r of x/z at a dry point (no water there now) standing over hover m above the
        /// ground under it, hanging in the air (near tiles, and FarWater's): how many, the worst, and a few.
        public static string Spikes(double x, double z, double r, double hover)
        {
            var w = Landscape.World; if (w == null) return "none";
            int n = 0, all = 0; double worst = 0; var ex = new List<string>();
            void Look(GameObject root, string kind)
            {
                foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
                {
                    var m = mf.sharedMesh; if (m == null) continue;
                    var tr = mf.transform; var vs = m.vertices;
                    for (int i = 0; i < vs.Length; i++)
                    {
                        var g = mainscript.GlobalFromUnityPos(tr.TransformPoint(vs[i]));
                        double dx = g.x - x, dz = g.z - z; if (dx * dx + dz * dz > r * r) continue;
                        all++;
                        double ground = w.Height(g.x, g.z), over = g.y - ground;
                        if (over <= hover) continue;
                        // (a wet point's height over its ground is the water's depth: only dry ones, filled to the level, hang)
                        if (!double.IsNaN(w.WaterLevel(g.x, g.z))) continue;
                        n++;
                        if (over > worst) worst = over;
                        if (ex.Count < 8 && (ex.Count == 0 || over > hover * 2)) ex.Add($"{kind} {mf.name} ({g.x:0.0},{g.y:0.00},{g.z:0.0}) ground {ground:0.00} level {w.WaterLevel(g.x, g.z):0.00} over {over:0.0}");
                    }
                }
            }
            foreach (var go in _tiles.Values) if (go != null) Look(go, "near");
            foreach (var go in FarWater.Roots()) if (go != null) Look(go, "far");
            return $"vertices {all}, over {hover} m: {n}, worst {worst:0.0} m; " + string.Join("; ", ex);
        }

        /// Tests: the kept tiles within r of x/z sampled again now: how many grid points differ (wet/dry or level by
        /// over 0.2 m) from when each was built, and the worst (a tile made from other inputs than its neighbours).
        public static string Stale(double x, double z, double r)
        {
            var w = Landscape.World; if (w == null) return "none";
            int tiles = 0, pts = 0, diff = 0; double worst = 0; string at = "";
            int n = (int)(TileM / GridM) + 1;
            foreach (var kv in _levels)
            {
                var (x0, z0, lv) = kv.Value; if (lv == null) continue;
                double cx = x0 + TileM / 2 - x, cz = z0 + TileM / 2 - z; if (cx * cx + cz * cz > r * r) continue;
                tiles++;
                for (int j = 0; j < n; j++) for (int i = 0; i < n; i++)
                {
                    double px = x0 + i * GridM, pz = z0 + j * GridM, now = w.WaterLevel(px, pz); float was = lv[j * n + i];
                    pts++;
                    bool d = double.IsNaN(now) != float.IsNaN(was) || (!double.IsNaN(now) && Math.Abs(now - was) > 0.2);
                    if (!d) continue;
                    diff++;
                    double m = double.IsNaN(now) || float.IsNaN(was) ? 99 : Math.Abs(now - was);
                    if (m > worst) { worst = m; at = $"{Math.Round(px)},{Math.Round(pz)}: was {was}, now {Math.Round(now, 2)}"; }
                }
            }
            return $"tiles {tiles}, points {pts}, changed {diff}, worst {at}";
        }

        /// Tests: the wet water tiles within r of x/z (count, and whether each is drawn).
        public static string Near(double x, double z, double r)
        {
            int n = 0, shown = 0;
            foreach (var kv in _tiles)
            {
                var go = kv.Value; if (go == null) continue;
                var g = mainscript.GlobalFromUnityPos(go.transform.position);
                double cx = g.x + TileM / 2 - x, cz = g.z + TileM / 2 - z;
                if (cx * cx + cz * cz > r * r) continue;
                n++; if (go.activeInHierarchy && go.GetComponent<MeshRenderer>() != null && go.GetComponent<MeshRenderer>().enabled) shown++;
            }
            return $"wet tiles {n}, shown {shown}, draw {DrawM}";
        }

        /// The tile's wet cells of one kind (open water or ice: by the most of a cell's wet corners; creeks apart) as
        /// one mesh.
        static Mesh Build(Built b, bool frozen, bool creeks, bool channel = false)
        {
            int n = (int)(TileM / GridM) + 1;
            var lv = b.Levels;
            var verts = new List<Vector3>(); var uvs = new List<Vector2>(); var tris = new List<int>();
            var index = new int[n * n];
            for (int k = 0; k < index.Length; k++) index[k] = -1;
            for (int j = 0; j + 1 < n; j++)
                for (int i = 0; i + 1 < n; i++)
                {
                    int a = j * n + i, c = a + 1, d = a + n, e = a + n + 1;
                    if (b.Creeks != null && b.Creeks.TryGetValue(a, out var fine))
                    {
                        // frozen creeks go with the ice; open ones in the creek mesh
                        if (fine.Ice == frozen && (frozen || creeks)) CreekCell(fine, i, j, b, frozen, verts, uvs, tris, channel);
                        continue;
                    }
                    if (creeks) continue;
                    if (b.Edges != null && b.Edges.TryGetValue(a, out var edge))
                    {
                        if (edge.Ice == frozen) CreekCell(edge, i, j, b, frozen, verts, uvs, tris);
                        continue;
                    }
                    float sum = 0; int wet = 0, iced = 0;
                    foreach (int q in new[] { a, c, d, e }) if (!float.IsNaN(lv[q])) { sum += lv[q]; wet++; if (b.Ice[q]) iced++; }
                    if (wet == 0 || (iced * 2 > wet) != frozen) continue;
                    float fill = sum / wet;
                    int Vtx(int q, int qi, int qj)
                    {
                        if (index[q] >= 0) return index[q];
                        float y = (float.IsNaN(lv[q]) ? fill : lv[q]) + (frozen ? 0.02f : 0f);
                        index[q] = verts.Count;
                        verts.Add(new Vector3((float)(qi * GridM), y, (float)(qj * GridM)));
                        uvs.Add(new Vector2((float)((b.X0 + qi * GridM) / 16.0 % 1024), (float)((b.Z0 + qj * GridM) / 16.0 % 1024)));
                        return index[q];
                    }
                    int va = Vtx(a, i, j), vc = Vtx(c, i + 1, j), vd = Vtx(d, i, j + 1), ve = Vtx(e, i + 1, j + 1);
                    tris.Add(va); tris.Add(vd); tris.Add(vc);
                    tris.Add(vc); tris.Add(vd); tris.Add(ve);
                }
            if (tris.Count == 0) return null;
            var mesh = new Mesh { name = frozen ? "Biomes ice" : creeks ? "Biomes creek" : "Biomes water" };
            mesh.SetVertices(verts); mesh.SetUVs(0, uvs); mesh.SetTriangles(tris, 0);
            var normals = new Vector3[verts.Count]; for (int k = 0; k < normals.Length; k++) normals[k] = Vector3.up;
            mesh.normals = normals;
            mesh.RecalculateBounds();
            return mesh;
        }

        /// One creek cell: its fine squares, each cut where the water ends (the creek's edge, InsideMargin out), so
        /// the water follows the creek's banks, also across a road, instead of filling whole grid squares.
        static void CreekCell(Fine f, int ci, int cj, Built b, bool frozen, List<Vector3> verts, List<Vector2> uvs, List<int> tris, bool channel = false)
        {
            int m = Sub + 1; float step = (float)GridM / Sub;
            float any = 0; int nAny = 0;
            foreach (var l in f.Levels) if (!float.IsNaN(l)) { any += l; nAny++; }
            if (nAny == 0) return;
            float cellFill = any / nAny;
            var px = new float[4]; var pz = new float[4]; var py = new float[4]; var pv = new float[4];
            var ox = new List<float>(8); var oz = new List<float>(8); var oy = new List<float>(8);
            for (int fj = 0; fj < Sub; fj++)
                for (int fi = 0; fi < Sub; fi++)
                {
                    int[] q = { fj * m + fi, fj * m + fi + 1, (fj + 1) * m + fi + 1, (fj + 1) * m + fi };   // round the square
                    int[] qi = { fi, fi + 1, fi + 1, fi }, qj = { fj, fj, fj + 1, fj + 1 };
                    float sum = 0; int wet = 0; bool cut = false;
                    for (int k = 0; k < 4; k++)
                    {
                        float l = f.Levels[q[k]], ins = channel ? f.Channel[q[k]] : f.Inside[q[k]];
                        if (!float.IsNaN(l)) { sum += l; wet++; }
                        // how far inside the water: the creek's own measure where there is one, else wet or dry
                        pv[k] = !float.IsNaN(ins) ? ins + InsideMargin : (float.IsNaN(l) ? -1f : 1f);
                        if (!float.IsNaN(ins)) cut = true;
                    }
                    float fill = wet > 0 ? sum / wet : cellFill;
                    if (!cut && wet == 0) continue;
                    for (int k = 0; k < 4; k++)
                    {
                        px[k] = (ci * Sub + qi[k]) * step; pz[k] = (cj * Sub + qj[k]) * step;
                        float l = f.Levels[q[k]]; py[k] = (float.IsNaN(l) ? fill : l) + (frozen ? 0.02f : 0f);
                    }
                    ox.Clear(); oz.Clear(); oy.Clear();
                    for (int k = 0; k < 4; k++)
                    {
                        int k2 = (k + 1) & 3;
                        if (pv[k] > 0) { ox.Add(px[k]); oz.Add(pz[k]); oy.Add(py[k]); }
                        if ((pv[k] > 0) != (pv[k2] > 0))
                        {
                            float t = pv[k] / (pv[k] - pv[k2]);
                            ox.Add(px[k] + (px[k2] - px[k]) * t); oz.Add(pz[k] + (pz[k2] - pz[k]) * t); oy.Add(py[k] + (py[k2] - py[k]) * t);
                        }
                    }
                    if (ox.Count < 3) continue;
                    int first = verts.Count;
                    for (int k = 0; k < ox.Count; k++)
                    {
                        verts.Add(new Vector3(ox[k], oy[k], oz[k]));
                        uvs.Add(new Vector2((float)((b.X0 + ox[k]) / 16.0 % 1024), (float)((b.Z0 + oz[k]) / 16.0 % 1024)));
                    }
                    // a fan, wound as the plain cells are (up-facing)
                    for (int k = 1; k + 1 < ox.Count; k++) { tris.Add(first); tris.Add(first + k + 1); tris.Add(first + k); }
                }
        }

        static Material _ice;

        /// Ice: pale blue-white, smooth, opaque (the snowy biomes' frozen water).
        public static Material IceMaterial()
        {
            if (_ice != null) return _ice;
            _ice = new Material(Shader.Find("Standard")) { name = "Biomes ice", color = new Color(0.80f, 0.88f, 0.93f) };
            _ice.SetFloat("_Glossiness", 0.82f);
            _ice.SetFloat("_Metallic", 0.05f);
            return _ice;
        }

        /// A copy of the game's water material, coloured for a river or lake (its pool texture off).
        public static Material Material()
        {
            if (_material != null) return _material;
            Material game = null;
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                if (m != null && m.shader != null && m.shader.name == "Custom/geneszWaterShader" && m.name.StartsWith("geneszWaterShader")) { game = m; break; }
            if (game == null)
                foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                    if (m != null && m.shader != null && m.shader.name == "Custom/geneszWaterShader") { game = m; break; }
            if (game != null)
            {
                _material = new Material(game) { name = "Biomes water" };
                Style(_material);
            }
            else _material = new Material(Shader.Find("Standard")) { name = "Biomes water (fallback)", color = new Color(0.12f, 0.3f, 0.36f, 0.8f) };
            return _material;
        }

        /// The look (tests may call it again after changing the numbers).
        /// 2026-12-09 in the game, four looks side by side at a river bank: this dark blue-green read most like a river
        /// (the lighter teal looked like a pool, the olive like a ditch).
        public static Color Tint = new Color(0.05f, 0.16f, 0.20f, 1f);
        public static float SurfaceAlpha = 0.55f, FogAlpha = 0.9f, FogDepthMin = 0.2f, FogDepthMax = 6f, Gloss = 0.92f, VertexWave = 0.04f;

        /// Waves on or off (a setting): the surface's vertex waves, on the shared material at once.
        public static void SetWaves(bool on)
        {
            _waveOn = on;
            if (_material != null) _material.SetFloat("_VertexWaveHeight", on ? VertexWave : 0f);
            if (_shallow != null) _shallow.SetFloat("_VertexWaveHeight", on ? VertexWave : 0f);
        }
        static bool _waveOn = true;

        public static void Style(Material m)
        {
            m.SetColor("_Color", Tint);
            m.SetTexture("_MainTex", Texture2D.whiteTexture);
            m.SetFloat("_SurfaceAlpha", SurfaceAlpha);
            m.SetFloat("_FogAlpha", FogAlpha);
            m.SetFloat("_FogDepthMin", FogDepthMin);
            m.SetFloat("_FogDepthMax", FogDepthMax);
            m.SetFloat("_Glossiness", Gloss);
            m.SetFloat("_VertexWaveHeight", _waveOn ? VertexWave : 0f);
            m.SetFloat("_TextureWaveStrength", 0f);
            // calm (playtest 2026-12-14: river waves bouncing too much and too fast). The material copied
            // from the game came with its normal waves at speed 7 (amplitude 2), a cobblestone normal map at 0.7 and
            // a wave direction that turns all the time.
            m.SetFloat("_NormalWaveSpeed", NormalWaveSpeed);
            m.SetFloat("_NormalWaveAmplitude", NormalWaveAmplitude);
            m.SetFloat("_NormalStrength1", NormalStrength1);
            m.SetFloat("_NormalStrength2", NormalStrength2);
            m.SetFloat("_VertexWaveSpeed", VertexWaveSpeed);
            m.SetFloat("_VertexWaveDirectionSpeed", 0f);
            m.SetFloat("_DistortionStrength", Distortion);
        }

        public static float NormalWaveSpeed = 1.6f, NormalWaveAmplitude = 0.8f, NormalStrength1 = 0.3f, NormalStrength2 = 0.18f, VertexWaveSpeed = 0.45f, Distortion = 0.05f;

        /// The game's grass (Stix Games/Grass) lies flat wherever something is drawn red into its displacement texture
        /// on the displacement layer: the roads and objects carry a GrassDisplacementRed copy for that. A creek gets one
        /// too, its channel's shape (not a ford's water spread over the road's dip), so the grass does not stand up through it (from the road, a creek running into the
        /// grass looked like a band of water painted on the road, 2026-12-13).
        static Material _grassFlat; static int _grassLayer = -1; static float _nextGrassLook;
        static void GrassFlat(GameObject go, Mesh mesh)
        {
            if (_grassFlat == null && Time.time >= _nextGrassLook)
            {
                _nextGrassLook = Time.time + 5f;
                foreach (var r in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
                {
                    var m = r != null ? r.sharedMaterial : null;
                    if (m != null && m.name.StartsWith("GrassDisplacementRed")) { _grassFlat = m; _grassLayer = r.gameObject.layer; break; }
                }
                if (_grassFlat != null) Plugin.Log.LogInfo("water flattens the grass: " + _grassFlat.name + " on layer " + _grassLayer + " (" + LayerMask.LayerToName(_grassLayer) + ")");
            }
            if (_grassFlat == null) { UnityEngine.Object.Destroy(mesh); return; }
            var flat = new GameObject("BiomesWaterGrass") { layer = _grassLayer };
            flat.AddComponent<FarForest.DestroyMesh>().Mesh = mesh;
            flat.transform.SetParent(go.transform, false);
            flat.AddComponent<MeshFilter>().sharedMesh = mesh;
            var fr = flat.AddComponent<MeshRenderer>();
            fr.sharedMaterial = _grassFlat;
            fr.shadowCastingMode = ShadowCastingMode.Off; fr.receiveShadows = false;
        }

        /// Creek water (under a metre, a ford's 15 cm over the road): the same water, clearer and lighter, so shallow
        /// water does not read as a dark band painted across the road (2026-12-13, the ford).
        public static Color ShallowTint = new Color(0.16f, 0.27f, 0.27f, 1f);
        public static float ShallowAlpha = 0.28f, ShallowFogMax = 2.5f;
        static Material _shallow;

        public static Material ShallowMaterial()
        {
            if (_shallow != null) return _shallow;
            var water = Material();
            _shallow = new Material(water) { name = "Biomes creek" };
            if (water.shader != null && water.shader.name == "Custom/geneszWaterShader")
            {
                _shallow.SetColor("_Color", ShallowTint);
                _shallow.SetFloat("_SurfaceAlpha", ShallowAlpha);
                _shallow.SetFloat("_FogDepthMax", ShallowFogMax);
            }
            else _shallow.color = new Color(0.3f, 0.45f, 0.48f, 0.45f);
            return _shallow;
        }

        public static void Clear()
        {
            _epoch++;
            foreach (var go in _tiles.Values) if (go != null) UnityEngine.Object.Destroy(go);
            _tiles.Clear(); _asked.Clear(); _levels.Clear(); _lift.Clear(); NearVersion++;
            Tiles = WetTiles = 0;
            _world = null;
        }

        public static string Stats =>
            "{\"tiles\":" + Tiles + ",\"wet\":" + WetTiles + ",\"pending\":" + Pending + ",\"usPerSample\":" +
            (Samples > 0 ? Math.Round(SampleTicks * 1e6 / System.Diagnostics.Stopwatch.Frequency / Samples, 2) : 0).ToString(System.Globalization.CultureInfo.InvariantCulture) + "}";
    }
}
