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
    /// world shifts. The water has no collider: the player and cars go through the surface (Swimming, Buoyancy).
    /// The look: Biomes' own shader (Shaders/BiomesRiver.shader); without it the game's.
    public static class WaterSurfaces
    {
        public const double TileM = 128, GridM = 8;
        public static double DrawM = 1200;
        /// How far these fine tiles are made: with FarWater on, only as far as the game's distant land is still pushed well down
        /// (DistantFrom to DistantTo). Beyond, that land stands over the river's channel, and only FarWater's water is laid on it.
        /// Until 2026-12-23 they went ~300 m past it (RevaMP's longer detailed land counted twice): the water there lay under
        /// the distant land, a gap in every river seen from the air.
        public static double NearM => FarWater.Laid && FarWater.FarM > DrawM ? Math.Min(DrawM, DistantFrom + (DistantTo - DistantFrom) * 0.6 - TileM * 0.5) : DrawM;
        /// Where the game's distant land begins to rise from under the detailed land, and where it is all the way up (m from the
        /// player): its material's own numbers, RevaMP's longer detailed land and the draw distance setting included.
        public static double DistantFrom = 610, DistantTo = 770;
        static float _distantAt;
        static void Distant()
        {
            if (Time.time < _distantAt && _distantAt - Time.time < 6) return;
            _distantAt = Time.time + 5;
            foreach (var g in UnityEngine.Object.FindObjectsOfType<terrainGenScript>())
                if (g.isDistantTerrain && g.vertexDist > 10 && g.vertexDist < 500 && g.material != null)
                {
                    float a = g.material.GetFloat("_NearDist"), b = g.material.GetFloat("_FarDist");
                    if (b > a && a > 0) { DistantFrom = a; DistantTo = b; }
                }
        }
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
            /// Per grid point: the flow (m/s), the water's depth and how steep its surface is (the shader's uv2).
            public Vector4[] Look;
            /// Cells at an edge of the water, or with a creek in them: sampled every GridM / Sub m and cut under the bank.
            public Dictionary<int, Fine> Fines;
        }

        /// A fine cell's points: the surface's level (going on under the banks, Core.Water.Sheet), how far inside the water
        /// each is (over 0: drawn; for the grass Channel, a creek's own channel only) and its depth.
        sealed class Fine { public float[] Levels, Inside, Channel, Depth; public bool Ice, Creek; }

        /// How the surface is made (2026-12-24; before, 8 m squares met 2 m ones without sharing their edges' points: hair
        /// cracks all along a river and wedges of daylight at its banks). Every cell has the same points on its edges, Sub to
        /// a side: between two wet grid points they lie on the straight line between them, for both cells, so nothing opens.
        /// The water goes on under its bank until the ground stands Under m over it: the ground draws the shoreline.
        public const int Sub = 4;
        public const float InsideMargin = 0.5f, Under = 0.3f;
        /// Ice this thick (m); under it is water.
        public const float IceThick = 0.25f;

        /// Tests: the near tiles' objects.
        public static IEnumerable<GameObject> Roots() => _tiles.Values;

        /// Called every frame from the plugin's runner.
        public static void Tick()
        {
            var w = Landscape.World;
            if (!On || !WorldChoice.Active || w == null || mainscript.s == null || mainscript.s.player == null) { if (_tiles.Count > 0 || _asked.Count > 0) Clear(); return; }
            if (!ReferenceEquals(w, _world)) { Clear(); _world = w; }
            Distant();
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
            double near = NearM, keep = near + (near < DrawM ? 1 : 3) * TileM;
            int r = (int)Math.Ceiling(near / TileM);
            // nearest first
            var want = new List<(double d, long i, long j)>();
            for (long i = ci - r; i <= ci + r; i++)
                for (long j = cj - r; j <= cj + r; j++)
                {
                    double dx = (i + 0.5) * TileM - me.x, dz = (j + 0.5) * TileM - me.z, d = Math.Sqrt(dx * dx + dz * dz);
                    if (d > near + (near < DrawM ? 0 : TileM)) continue;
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
                if (dx * dx + dz * dz > keep * keep) gone.Add(key);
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
            foreach (var kv in _tiles)
            {
                var go = kv.Value; if (go == null) continue;
                Unkey(kv.Key, out long i, out long j);
                double dx = (i + 0.5) * TileM - me.x, dz = (j + 0.5) * TileM - me.z;
                double lift = near < DrawM ? 0 : FarLift * Noise01(DistantFrom - 50, DistantTo - 10, Math.Sqrt(dx * dx + dz * dz));
                _lift.TryGetValue(kv.Key, out double had);
                if (Math.Abs(lift - had) < 0.05) continue;
                go.transform.position += Vector3.up * (float)(lift - had);
                _lift[kv.Key] = lift;
            }
        }

        /// How far (m) water is lifted where the distant land has come up (DistantFrom to DistantTo).
        public static double FarLift = 6;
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
                int n = (int)(TileM / GridM) + 1, m = Sub + 1, fn = (n - 1) * Sub + 1;
                var lv = new float[n * n]; var sheet = new float[n * n]; var inside = new float[n * n];
                var ice = new bool[n * n]; var look = new Vector4[n * n];
                bool any = false; long asked = n * n;
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        int q = j * n + i; double px = x0 + i * GridM, pz = z0 + j * GridM, l = w.WaterLevel(px, pz);
                        lv[q] = (float)l; sheet[q] = double.IsNaN(l) ? (float)w.Waters.SheetDry(px, pz) : (float)l;
                        inside[q] = (float)w.Waters.CreekInside(px, pz);
                        if (float.IsNaN(sheet[q])) continue;
                        any = true; ice[q] = w.Waters.Frozen(px, pz);
                        look[q] = Look(w, px, pz, l);
                    }
                if (any)
                {
                    // the fine points, each worked out once (neighbouring cells share their edges')
                    var fs = new float[fn * fn]; var fi = new float[fn * fn]; var fc = new float[fn * fn]; var fd = new float[fn * fn]; var have = new bool[fn * fn];
                    for (int j = 0; j + 1 < n; j++)
                        for (int i = 0; i + 1 < n; i++)
                        {
                            int a = j * n + i; int wet = 0, near = 0; bool creek = false;
                            foreach (int q in new[] { a, a + 1, a + n, a + n + 1 })
                            {
                                if (!float.IsNaN(lv[q])) wet++;
                                if (!float.IsNaN(sheet[q])) near++;
                                if (!float.IsNaN(inside[q]) && inside[q] > -(float)GridM * 1.5f) creek = true;
                            }
                            if (near == 0 || (wet == 4 && !creek)) continue;
                            var f = new Fine { Levels = new float[m * m], Inside = new float[m * m], Channel = new float[m * m], Depth = new float[m * m], Creek = creek };
                            bool here = false;
                            for (int sj = 0; sj < m; sj++)
                                for (int si = 0; si < m; si++)
                                {
                                    int gi = i * Sub + si, gj = j * Sub + sj, g = gj * fn + gi, k = sj * m + si;
                                    if (!have[g]) { have[g] = true; asked++; Point(w, x0 + gi * (GridM / Sub), z0 + gj * (GridM / Sub), out fs[g], out fi[g], out fc[g], out fd[g]); }
                                    f.Levels[k] = fs[g]; f.Inside[k] = fi[g]; f.Channel[k] = fc[g]; f.Depth[k] = fd[g];
                                    // on an edge between two wet grid points: on the line between them, as the cell beyond has it
                                    void Line(int p, int q, int s)
                                    {
                                        if (float.IsNaN(lv[p]) || float.IsNaN(lv[q])) return;
                                        float t = s / (float)Sub;
                                        f.Levels[k] = lv[p] + (lv[q] - lv[p]) * t; f.Depth[k] = look[p].z + (look[q].z - look[p].z) * t; f.Inside[k] = Math.Max(f.Inside[k], 0.05f);
                                    }
                                    if (sj == 0) Line(a, a + 1, si); else if (sj == Sub) Line(a + n, a + n + 1, si);
                                    if (si == 0) Line(a, a + n, sj); else if (si == Sub) Line(a + 1, a + n + 1, sj);
                                    if (f.Inside[k] > 0) here = true;
                                }
                            if (!here) continue;
                            f.Ice = w.Waters.Frozen(x0 + (i + 0.5) * GridM, z0 + (j + 0.5) * GridM);
                            (b.Fines ??= new Dictionary<int, Fine>())[a] = f;
                        }
                    b.Levels = lv; b.Ice = ice; b.Look = look;
                }
                Interlocked.Add(ref SampleTicks, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
                Interlocked.Add(ref Samples, asked);
            }
            catch (Exception e) { Plugin.Once("water sample", e); }
            _done.Enqueue(b);
        }

        /// The shader's numbers at a grid point: the flow, the depth, how steep the surface is along the flow.
        static Vector4 Look(Core.World w, double x, double z, double level)
        {
            if (double.IsNaN(level)) return new Vector4(0, 0, 0, 0);
            w.Waters.Flow(x, z, out double fx, out double fz);
            double v = Math.Sqrt(fx * fx + fz * fz), steep = 0;
            if (v > 0.02)
            {
                double ux = fx / v * 6, uz = fz / v * 6, a = w.Waters.Sheet(x + ux, z + uz), c = w.Waters.Sheet(x - ux, z - uz);
                if (!double.IsNaN(a) && !double.IsNaN(c)) steep = Core.Noise.SmoothStep(0.035, 0.13, Math.Abs(a - c) / 12);
            }
            return new Vector4((float)fx, (float)fz, (float)Math.Max(0, level - w.Height(x, z)), (float)steep);
        }

        /// A fine point: the surface's level, how far inside the water it is (over 0: drawn), the same for a creek's channel only,
        /// the depth.
        static void Point(Core.World w, double x, double z, out float level, out float inside, out float channel, out float depth)
        {
            double l = w.WaterLevel(x, z), s = double.IsNaN(l) ? w.Waters.SheetDry(x, z) : l, ck = double.IsNaN(s) ? double.NaN : w.Waters.CreekInside(x, z), ch = double.IsNaN(ck) ? double.NaN : w.Waters.CreekChannelInside(x, z);
            level = (float)s; channel = double.IsNaN(ch) ? -1 : (float)ch + InsideMargin; depth = 0; inside = -1;
            if (double.IsNaN(s)) return;
            double over = w.Height(x, z) - s;   // the ground over the water
            depth = (float)Math.Max(0, -over);
            if (!double.IsNaN(l)) inside = (float)Math.Max(0.05, Under - over);
            else if (!double.IsNaN(ck) && ck > -4) inside = (float)ck + InsideMargin;   // (a creek's own edge: over a ford's road it is exact)
            // (dry with the ground well under the level: a fading end, where water would hang in the air. A few cm under it is only
            // the water's thin rim, which Level leaves out)
            else inside = over >= -0.12 ? (float)(Under - Math.Max(0, over)) : -1;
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
                r.receiveShadows = true; Plain(r);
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

        /// Tests: gaps in the near water and ice within r of x/z: edges that only one triangle has (nothing joins on there) and
        /// that the ground does not cover, so one could look through. Edges all, open, open in sight; the longest and a few.
        public static string Gaps(double x, double z, double r)
        {
            var w = Landscape.World; if (w == null) return "none";
            var edges = new Dictionary<(long, long, long, long), (int n, Vector3d a, Vector3d b)>();
            foreach (var go in _tiles.Values)
            {
                if (go == null) continue;
                foreach (var mf in go.GetComponentsInChildren<MeshFilter>())
                {
                    var m = mf.sharedMesh; if (m == null || mf.name == "BiomesWaterGrass") continue;
                    var vs = m.vertices; var ns = m.normals; var ts = m.triangles; var g0 = mainscript.GlobalFromUnityPos(mf.transform.position);
                    for (int t = 0; t < ts.Length; t += 3)
                    {
                        if (ns[ts[t]].y < 0) continue;   // (the ice's underside)
                        for (int k = 0; k < 3; k++)
                        {
                            Vector3 p = vs[ts[t + k]], q = vs[ts[t + (k + 1) % 3]];
                            var a = new Vector3d(g0.x + p.x, g0.y + p.y, g0.z + p.z); var b = new Vector3d(g0.x + q.x, g0.y + q.y, g0.z + q.z);
                            if ((a.x - x) * (a.x - x) + (a.z - z) * (a.z - z) > r * r) continue;
                            long K(double v) => (long)Math.Round(v * 50);
                            long ax = K(a.x), az = K(a.z), bx = K(b.x), bz = K(b.z); if (ax == bx && az == bz) continue;
                            var key = ax < bx || (ax == bx && az < bz) ? (ax, az, bx, bz) : (bx, bz, ax, az);
                            edges.TryGetValue(key, out var had); edges[key] = (had.n + 1, a, b);
                        }
                    }
                }
            }
            int open = 0, seen = 0; double longest = 0; var ex = new List<string>();
            foreach (var e in edges.Values)
            {
                if (e.n > 1) continue;
                open++;
                double mx = (e.a.x + e.b.x) / 2, my = (e.a.y + e.b.y) / 2, mz = (e.a.z + e.b.z) / 2, ground = w.Height(mx, mz);
                if (ground > my - 0.02) continue;
                double dx = mx - x, dz = mz - z, l = Math.Sqrt((e.a.x - e.b.x) * (e.a.x - e.b.x) + (e.a.z - e.b.z) * (e.a.z - e.b.z));
                if (dx * dx + dz * dz > (r - 8) * (r - 8)) continue;   // (the circle's own rim)
                seen++; longest = Math.Max(longest, l);
                if (ex.Count < 5) ex.Add($"({mx:0.0},{my:0.00},{mz:0.0}) ground {ground:0.00} length {l:0.0}");
            }
            return $"edges {edges.Count}, open {open}, in sight {seen}, longest {longest:0.0}; " + string.Join("; ", ex);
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

        /// The tile's cells of one kind (open water, ice, or creeks) as one mesh. channel: a creek's own channel only.
        static Mesh Build(Built b, bool frozen, bool creeks, bool channel = false)
        {
            int n = (int)(TileM / GridM) + 1; var lv = b.Levels;
            var o = new Out { X0 = b.X0, Z0 = b.Z0, Up = frozen ? 0.02f : 0f };
            for (int j = 0; j + 1 < n; j++)
                for (int i = 0; i + 1 < n; i++)
                {
                    int a = j * n + i, c = a + 1, d = a + n, e = a + n + 1;
                    if (b.Fines != null && b.Fines.TryGetValue(a, out var fine))
                    {
                        // (frozen creeks go with the ice)
                        if (fine.Ice == frozen && (frozen || fine.Creek == creeks)) Cell(fine, i, j, b, o, channel);
                        continue;
                    }
                    if (creeks || float.IsNaN(lv[a]) || float.IsNaN(lv[c]) || float.IsNaN(lv[d]) || float.IsNaN(lv[e])) continue;
                    int iced = (b.Ice[a] ? 1 : 0) + (b.Ice[c] ? 1 : 0) + (b.Ice[d] ? 1 : 0) + (b.Ice[e] ? 1 : 0);
                    if ((iced > 2) != frozen) continue;
                    // a fan round the middle, with the same points on its edges as a fine cell
                    float x = (float)(i * GridM), z = (float)(j * GridM), g = (float)GridM;
                    int mid = o.Add(x + g / 2, (lv[a] + lv[c] + lv[d] + lv[e]) / 4, z + g / 2, (b.Look[a] + b.Look[c] + b.Look[d] + b.Look[e]) / 4), first = mid + 1;
                    void Side(int p, int q, float px, float pz, float dx, float dz)
                    {
                        for (int k = 0; k < Sub; k++) { float t = k / (float)Sub; o.Add(px + dx * t, lv[p] + (lv[q] - lv[p]) * t, pz + dz * t, Vector4.Lerp(b.Look[p], b.Look[q], t)); }
                    }
                    Side(a, d, x, z, 0, g); Side(d, e, x, z + g, g, 0); Side(e, c, x + g, z + g, 0, -g); Side(c, a, x + g, z, -g, 0);
                    for (int k = 0; k < 4 * Sub; k++) { o.Tris.Add(mid); o.Tris.Add(first + k); o.Tris.Add(first + (k + 1) % (4 * Sub)); }
                }
            if (o.Tris.Count == 0) return null;
            var normals = new List<Vector3>(o.Verts.Count * 2); for (int k = 0; k < o.Verts.Count; k++) normals.Add(Vector3.up);
            if (frozen)
            {
                // the ice's underside, seen and met from the water below
                int top = o.Verts.Count, tris = o.Tris.Count;
                for (int k = 0; k < top; k++) { var v = o.Verts[k]; o.Verts.Add(new Vector3(v.x, v.y - IceThick, v.z)); o.Uvs.Add(o.Uvs[k]); o.Looks.Add(o.Looks[k]); normals.Add(Vector3.down); }
                for (int k = 0; k < tris; k += 3) { o.Tris.Add(o.Tris[k] + top); o.Tris.Add(o.Tris[k + 2] + top); o.Tris.Add(o.Tris[k + 1] + top); }
            }
            var mesh = new Mesh { name = frozen ? "Biomes ice" : creeks ? "Biomes creek" : "Biomes water" };
            if (o.Verts.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(o.Verts); mesh.SetUVs(0, o.Uvs); mesh.SetUVs(1, o.Looks); mesh.SetTriangles(o.Tris, 0);
            mesh.SetNormals(normals); mesh.RecalculateBounds();
            return mesh;
        }

        sealed class Out
        {
            public double X0, Z0; public float Up;
            public readonly List<Vector3> Verts = new List<Vector3>(); public readonly List<Vector2> Uvs = new List<Vector2>();
            public readonly List<Vector4> Looks = new List<Vector4>(); public readonly List<int> Tris = new List<int>();
            public int Add(float x, float y, float z, Vector4 look)
            {
                Verts.Add(new Vector3(x, y + Up, z)); Looks.Add(look);
                Uvs.Add(new Vector2((float)((X0 % 64 + x) / 16), (float)((Z0 % 64 + z) / 16)));
                return Verts.Count - 1;
            }
        }

        /// One fine cell: its squares, each cut where the water ends (Inside 0: under the bank).
        static void Cell(Fine f, int ci, int cj, Built b, Out o, bool channel)
        {
            int m = Sub + 1, n = (int)(TileM / GridM) + 1, a = cj * n + ci; float step = (float)GridM / Sub;
            float sum = 0; int some = 0;
            foreach (var l in f.Levels) if (!float.IsNaN(l)) { sum += l; some++; }
            if (some == 0) return;
            float fill = sum / some; var ins = channel ? f.Channel : f.Inside;
            Vector4 A = b.Look[a], C = b.Look[a + 1], D = b.Look[a + n], E = b.Look[a + n + 1];
            var P = new Vector3[4]; var L = new Vector4[4]; var V = new float[4];
            for (int fj = 0; fj < Sub; fj++)
                for (int fi = 0; fi < Sub; fi++)
                {
                    bool here = false;
                    for (int k = 0; k < 4; k++)
                    {
                        int qi = fi + (k == 1 || k == 2 ? 1 : 0), qj = fj + (k >= 2 ? 1 : 0), q = qj * m + qi;   // round the square
                        float l = f.Levels[q], s = qi / (float)Sub, t = qj / (float)Sub;
                        V[k] = float.IsNaN(l) ? -1 : ins[q]; here |= V[k] > 0;
                        P[k] = new Vector3((ci * Sub + qi) * step, float.IsNaN(l) ? fill : l, (cj * Sub + qj) * step);
                        L[k] = Vector4.Lerp(Vector4.Lerp(A, C, s), Vector4.Lerp(D, E, s), t); L[k].z = f.Depth[q];
                    }
                    if (!here) continue;
                    int first = o.Verts.Count;
                    for (int k = 0; k < 4; k++)
                    {
                        int k2 = (k + 1) & 3;
                        if (V[k] > 0) o.Add(P[k].x, P[k].y, P[k].z, L[k]);
                        if ((V[k] > 0) == (V[k2] > 0)) continue;
                        float t = V[k] / (V[k] - V[k2]); var p = Vector3.Lerp(P[k], P[k2], t);
                        o.Add(p.x, p.y, p.z, Vector4.Lerp(L[k], L[k2], t));
                    }
                    int count = o.Verts.Count - first;
                    for (int k = 1; k + 1 < count; k++) { o.Tris.Add(first); o.Tris.Add(first + k + 1); o.Tris.Add(first + k); }   // up-facing
                }
        }

        static Material _ice;

        /// Lit the same everywhere: no reflection picture of its own. The game hangs live ones on cars, and Unity gives such a
        /// picture to the whole tile beside it: that tile turned sky-blue and its neighbours didn't (playtest 2026-12-24).
        public static void Plain(MeshRenderer r) { if (!OwnPictures) { r.reflectionProbeUsage = ReflectionProbeUsage.Off; r.lightProbeUsage = LightProbeUsage.Off; } }
        public static bool OwnPictures;   // (tests: as it was)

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
            if (Shaders.River != null)
            {
                _material = new Material(Shaders.River) { name = "Biomes water" };
                _material.SetTexture("_Ripples", Ripples()); _material.SetFloat("_Waves", _waveOn ? 1 : 0);
                return _material;
            }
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

        /// The ripples' picture, made here (it repeats without a seam): waves in many directions, whole numbers of them across.
        /// The slope in red and green, the height in alpha.
        static Texture2D Ripples()
        {
            const int N = 256; var h = new float[N * N]; var hx = new float[N * N]; var hz = new float[N * N];
            var rnd = new System.Random(7);
            for (int k = 0; k < 26; k++)
            {
                double dir = rnd.NextDouble() * Math.PI * 2, f = 2 + 15 * Math.Pow(rnd.NextDouble(), 1.4), ph = rnd.NextDouble() * Math.PI * 2;
                int a = (int)Math.Round(Math.Cos(dir) * f), c = (int)Math.Round(Math.Sin(dir) * f); if (a == 0 && c == 0) a = 2;
                double len = Math.Sqrt(a * a + c * c), amp = 1 / Math.Pow(len, 1.05);
                // (cos(ax + cz + ph), taken apart so that each wave needs two rows of numbers, not one a pixel)
                var cx = new double[N]; var sx = new double[N]; var cz = new double[N]; var sz = new double[N];
                for (int i = 0; i < N; i++) { double u = 2 * Math.PI * i / N; cx[i] = Math.Cos(a * u + ph); sx[i] = Math.Sin(a * u + ph); cz[i] = Math.Cos(c * u); sz[i] = Math.Sin(c * u); }
                for (int j = 0; j < N; j++)
                    for (int i = 0; i < N; i++)
                    {
                        double co = cx[i] * cz[j] - sx[i] * sz[j], si = sx[i] * cz[j] + cx[i] * sz[j];
                        h[j * N + i] += (float)(amp * co); hx[j * N + i] += (float)(amp * a * si); hz[j * N + i] += (float)(amp * c * si);
                    }
            }
            float top = 0, steep = 0; for (int q = 0; q < h.Length; q++) { top = Math.Max(top, Math.Abs(h[q])); steep = Math.Max(steep, Math.Max(Math.Abs(hx[q]), Math.Abs(hz[q]))); }
            var px = new Color32[N * N]; byte B(float v) => (byte)Mathf.Clamp(Mathf.RoundToInt((v * 0.5f + 0.5f) * 255), 0, 255);
            for (int q = 0; q < px.Length; q++) px[q] = new Color32(B(hx[q] / steep), B(hz[q] / steep), 128, B(h[q] / top));
            var t = new Texture2D(N, N, TextureFormat.RGBA32, true, true) { name = "Biomes ripples", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            t.SetPixels32(px); t.Apply(true, true);
            return t;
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
            if (_material != null && _material.HasProperty("_Waves")) { _material.SetFloat("_Waves", on ? 1 : 0); return; }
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
            if (Shaders.River != null) return _shallow = water;   // (its look goes by the depth)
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
