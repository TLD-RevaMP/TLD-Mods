using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace Biomes
{
    /// The main road drawn far away (2026-12-14: "imagine if you could see roads far away"). The game lays its road
    /// pieces only near the player, and its distant terrain has a point every ~127 m, flat between them, so from afar the
    /// road was gone or showed in dashes where that coarse land stood over it. This draws the road from where the near
    /// tiles end (~0.4 km) to FarEnd as one flat strip along Biomes' own copy of its way (RoadLine), in the road pieces' own
    /// materials and texture mapping (the asphalt, its lines and shoulders, by stretch kind, biome and snow, as the game's
    /// pieces there), lifted a little more the farther it is, so the coarse land can't cover it. Built on a worker thread
    /// every RebuildEvery m the player moves; each player's own view, nothing shared. Main road only (not crossroads).
    public static class FarRoad
    {
        public static bool On = true;
        /// From and to how far it is drawn (m), how far apart its points are (m), how far the player moves between
        /// rebuilds (m).
        public static double NearStart = 450, FarEnd = 15000, PointStep = 10, RebuildEvery = 50;
        /// Its lift over the road (m): Lift0 plus LiftPerM for every metre away.
        public static double Lift0 = 0.3, LiftPerM = 0.0025;
        /// The road pieces' shape (read in the game, 2026-12-14): 10.93 m wide with its shoulders, its texture repeating
        /// every 20 m along, across from v 0.131 to 0.869.
        public const double Width = 10.93, TexturePerM = 1.0 / 20, V0 = 0.131, V1 = 0.869;

        static GameObject _go;
        static Mesh _mesh;
        static MeshRenderer _renderer;
        static Vector3d _origin, _builtAt = new Vector3d(double.NaN, 0, 0);
        static Task<Strip> _job;
        static float _nextCheck;
        public static int Builds, Points;
        public static string LastError = "";

        sealed class Strip
        {
            public Vector3d Origin;
            public List<Vector3> V = new List<Vector3>();
            public List<Vector2> UV = new List<Vector2>();
            /// Per piece (every ~100 m): its first vertex pair, how many pairs, its middle (x, z), its look.
            public List<(int first, int pairs, double x, double z, roadGenScript.roadTypeEmu look)> Pieces = new List<(int, int, double, double, roadGenScript.roadTypeEmu)>();
            /// Per piece: the game's biome there without and with snow (asked on the worker: each is the Biomes landscape's
            /// colour, ~300 pieces a rebuild were 69 ms per second of flight on the main thread, 2026-12-14).
            public List<(int noSnow, bool snow)> Biomes = new List<(int, bool)>();
        }

        /// Every frame, from the plugin's runner.
        public static void Tick()
        {
            bool active = On && WorldChoice.Active && !Landscape.Crossroads && Landscape.World != null && RoadLine.Ready && mainscript.s != null && mainscript.s.player != null;
            if (!active) { if (_go != null) _go.SetActive(false); return; }
            if (_go != null) _go.transform.position = mainscript.UnityPosFromGlobal(_origin);   // (the game's floating origin)
            if (_job != null && _job.IsCompleted)
            {
                var job = _job; _job = null;
                if (job.Status == TaskStatus.RanToCompletion && job.Result != null) { _last = job.Result; Apply(job.Result); }
                else LastError = job.Exception?.GetBaseException().ToString() ?? "no strip";
            }
            if (Time.time < _nextCheck || _job != null) return;
            _nextCheck = Time.time + 0.25f;
            var p = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            double dx = p.x - _builtAt.x, dz = p.z - _builtAt.z;
            if (!double.IsNaN(_builtAt.x) && dx * dx + dz * dz < RebuildEvery * RebuildEvery) return;
            _builtAt = p;
            var at = p;
            _job = Task.Run(() => Build(at));
        }

        /// The strip around the player at p (worker thread).
        static Strip Build(Vector3d p)
        {
            var st = new Strip { Origin = new Vector3d(Math.Round(p.x), 0, Math.Round(p.z)) };
            long n0 = (long)Math.Floor((p.z - FarEnd) / RoadLine.ChunkSize), n1 = (long)Math.Floor((p.z + FarEnd) / RoadLine.ChunkSize);
            for (long n = n0; n <= n1; n++)
            {
                var path = RoadLine.Path(n);
                if (path == null) continue;
                var starts = path.LineStarts;
                for (int li = 0; li < starts.Length; li++)
                {
                    int a = starts[li], b = li + 1 < starts.Length ? starts[li + 1] : path.PointCount;
                    Line(st, path, a, b, p);
                }
            }
            var terrain = RoadRoute.Terrain;
            foreach (var pc in st.Pieces)
            {
                var g = new Vector3d(pc.x, 0, pc.z);
                int noSnow = 0; bool snow = false;
                if (terrain != null) { try { var colour = terrain.Biome(g); noSnow = terrain.GetBiomeIntNoSnow(colour); snow = terrain.GetBiomeInt(colour) == 1; } catch { } }
                st.Biomes.Add((noSnow, snow));
            }
            return st;
        }

        /// One polyline of a path: resampled every PointStep, the parts between NearStart and FarEnd from p laid out as
        /// strip pieces of ~100 m.
        static void Line(Strip st, RoadLine.RoadPath path, int a, int b, Vector3d p)
        {
            if (b - a < 2) return;
            // its points every PointStep (with the northern dot of the link each is on)
            var xs = new List<double>(); var zs = new List<double>(); var dots = new List<double>();
            double carry = 0;
            xs.Add(path.Num(a, 0)); zs.Add(path.Num(a, 1)); dots.Add(path.Num(a, 4));
            for (int i = a + 1; i < b; i++)
            {
                double x0 = path.Num(i - 1, 0), z0 = path.Num(i - 1, 1), x1 = path.Num(i, 0), z1 = path.Num(i, 1);
                double l = Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0));
                double at = PointStep - carry;
                while (at <= l) { double t = at / l; xs.Add(x0 + (x1 - x0) * t); zs.Add(z0 + (z1 - z0) * t); dots.Add(path.Num(i, 4)); at += PointStep; }
                carry = l - (at - PointStep);
            }
            int n = xs.Count;
            var cum = new double[n];
            for (int i = 1; i < n; i++) cum[i] = cum[i - 1] + Math.Sqrt((xs[i] - xs[i - 1]) * (xs[i] - xs[i - 1]) + (zs[i] - zs[i - 1]) * (zs[i] - zs[i - 1]));
            int pieceFirst = -1, pairs = 0; double mx = 0, mz = 0; roadGenScript.roadTypeEmu look = roadGenScript.roadTypeEmu.mainRoad;
            for (int i = 0; i < n; i++)
            {
                double ddx = xs[i] - p.x, ddz = zs[i] - p.z, d = Math.Sqrt(ddx * ddx + ddz * ddz);
                bool inside = d >= NearStart && d <= FarEnd;
                var lk = RoadRoute.LookOf(Math.Max(dots[i], zs[i]));
                if (!inside || (pieceFirst >= 0 && (pairs >= 10 || lk != look)))
                {
                    if (pieceFirst >= 0 && pairs >= 2) st.Pieces.Add((pieceFirst, pairs, mx, mz, look));
                    pieceFirst = -1; pairs = 0;
                    if (!inside) continue;
                    // (a new piece starts at the last one's end: no gap between them)
                    if (i > 0) { double pd = Math.Sqrt((xs[i - 1] - p.x) * (xs[i - 1] - p.x) + (zs[i - 1] - p.z) * (zs[i - 1] - p.z)); if (pd >= NearStart && pd <= FarEnd) i--; }
                }
                if (pieceFirst < 0) { pieceFirst = st.V.Count / 2; look = lk; mx = xs[i]; mz = zs[i]; }
                // the way here (from the neighbours), and across it
                int i0 = Math.Max(0, i - 1), i1 = Math.Min(n - 1, i + 1);
                double tx = xs[i1] - xs[i0], tz = zs[i1] - zs[i0], tl = Math.Sqrt(tx * tx + tz * tz);
                if (tl < 1e-6) { tx = 0; tz = 1; tl = 1; }
                double nx = tz / tl, nz = -tx / tl;
                double y = RoadLine.RoadY(xs[i], zs[i]);
                if (double.IsNaN(y)) y = Landscape.Road(xs[i], zs[i]);
                y += 0.05 + Lift0 + LiftPerM * Math.Sqrt((xs[i] - p.x) * (xs[i] - p.x) + (zs[i] - p.z) * (zs[i] - p.z));
                double ox = xs[i] - st.Origin.x, oz = zs[i] - st.Origin.z;
                st.V.Add(new Vector3((float)(ox - nx * Width / 2), (float)y, (float)(oz - nz * Width / 2)));
                st.V.Add(new Vector3((float)(ox + nx * Width / 2), (float)y, (float)(oz + nz * Width / 2)));
                float u = (float)(cum[i] * TexturePerM);
                st.UV.Add(new Vector2(u, (float)V0)); st.UV.Add(new Vector2(u, (float)V1));
                pairs++;
            }
            if (pieceFirst >= 0 && pairs >= 2) st.Pieces.Add((pieceFirst, pairs, mx, mz, look));
        }

        /// The strip into the mesh (main thread): one submesh per road piece material (the game's piece for the piece's
        /// kind and the biome and snow there).
        static void Apply(Strip st)
        {
            if (_go == null)
            {
                _go = new GameObject("BiomesFarRoad");
                UnityEngine.Object.DontDestroyOnLoad(_go);
                _mesh = new Mesh { name = "BiomesFarRoad", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                _go.AddComponent<MeshFilter>().sharedMesh = _mesh;
                _renderer = _go.AddComponent<MeshRenderer>();
                _renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _renderer.receiveShadows = false;
            }
            _go.SetActive(true);
            var byMat = new Dictionary<Material, List<int>>();
            for (int pi = 0; pi < st.Pieces.Count; pi++)
            {
                var pc = st.Pieces[pi];
                var (noSnow, snow) = st.Biomes[pi];
                var mat = PieceMaterial(itemdatabase.s.RoadID(noSnow, snow, pc.look));
                if (mat == null) continue;
                if (!byMat.TryGetValue(mat, out var tris)) byMat[mat] = tris = new List<int>();
                for (int k = 0; k + 1 < pc.pairs; k++)
                {
                    int v = (pc.first + k) * 2;
                    tris.Add(v); tris.Add(v + 2); tris.Add(v + 1);
                    tris.Add(v + 1); tris.Add(v + 2); tris.Add(v + 3);
                }
            }
            _mesh.Clear();
            _mesh.SetVertices(st.V);
            _mesh.SetUVs(0, st.UV);
            var normals = new Vector3[st.V.Count];
            for (int i = 0; i < normals.Length; i++) normals[i] = Vector3.up;
            _mesh.normals = normals;
            _mesh.subMeshCount = byMat.Count;
            var mats = new Material[byMat.Count];
            int s = 0;
            foreach (var kv in byMat) { _mesh.SetTriangles(kv.Value, s, false); mats[s] = kv.Key; s++; }
            _mesh.RecalculateBounds();
            _renderer.sharedMaterials = mats;
            _origin = st.Origin;
            _go.transform.position = mainscript.UnityPosFromGlobal(_origin);
            Builds++; Points = st.V.Count / 2;
        }

        static readonly Dictionary<int, Material> _mats = new Dictionary<int, Material>();

        /// The material of the game's road piece with this id (its skinned mesh's).
        static Material PieceMaterial(int id)
        {
            if (_mats.TryGetValue(id, out var m)) return m;
            var prefab = itemdatabase.s.Road(id);
            var smr = prefab != null ? prefab.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
            m = smr != null ? smr.sharedMaterial : null;
            _mats[id] = m;
            return m;
        }

        static Strip _last;

        /// Tests: the last strip's biome numbers (worker) against the game's own two lookups per piece on the main thread.
        internal static string VerifyBiomes()
        {
            var st = _last; var terrain = RoadRoute.Terrain;
            if (st == null || terrain == null) return "no strip";
            int same = 0, differ = 0;
            for (int i = 0; i < st.Pieces.Count; i++)
            {
                var g = new Vector3d(st.Pieces[i].x, 0, st.Pieces[i].z);
                int noSnow = terrain.GetBiomeIntNoSnow(g); bool snow = terrain.GetBiomeInt(g) == 1;
                if (noSnow == st.Biomes[i].noSnow && snow == st.Biomes[i].snow) same++; else differ++;
            }
            return $"{{\"pieces\":{st.Pieces.Count},\"same\":{same},\"differ\":{differ}}}";
        }

        /// A new world: the strip goes (built again for the new one).
        public static void Clear()
        {
            _builtAt = new Vector3d(double.NaN, 0, 0);
            _job = null;
            if (_mesh != null) _mesh.Clear();
            if (_go != null) _go.SetActive(false);
        }

        public static string Stats => $"{{\"on\":{(On ? "true" : "false")},\"builds\":{Builds},\"points\":{Points},\"pieces\":{(_mesh != null ? _mesh.subMeshCount : 0)},\"error\":\"{LastError.Replace("\"", "'").Replace("\r", " ").Replace("\n", " ")}\"}}";
    }
}
