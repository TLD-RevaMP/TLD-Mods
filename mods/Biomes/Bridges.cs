using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Biomes
{
    /// Bridges where the main road crosses a side canyon. The road keeps its own line over the canyon (its height
    /// ignores side canyons) and the ground isn't pulled up to it there (RoadBlend 0), so the road's pieces span the
    /// gap; this adds what a bridge needs under and beside them.
    ///
    /// A plain beam bridge (2026-12-08: "basic pillar bridges ... the best for our purposes"): a concrete deck
    /// slab under the road with low concrete parapets, and every PierSpacing metres a pier: a cap beam across the deck
    /// on two columns, standing on a footing in the canyon floor. It fits any span and depth. Simple shapes wearing
    /// the game's own worn concrete (its house wall material), the texture repeating at its real size like on the
    /// game's buildings; one mesh (and collider) per road piece.
    ///
    /// Built as children of the road piece they carry, so they move with the world and go when the piece goes.
    public static class Bridges
    {
        /// DeckWidth: wider than the game's road piece (10.93 m with its shoulders, which slope down to meet the land),
        /// so the parapets stand outside it and the shoulders end inside the deck: at 9.6 m they stuck out under the
        /// parapets as flaps (playtest 2026-12-14, screenshot 2).
        public const float DeckWidth = 11.8f, DeckThickness = 1.1f, ParapetHeight = 0.85f, ParapetThickness = 0.35f,
            PierSpacing = 30f, CapHeight = 1.3f, CapDepth = 1.8f, ColumnRadius = 0.75f, ColumnOffset = 3.4f,
            FootingSize = 3.2f, MinPierHeight = 3f, TextureMetres = 3f;
        static readonly Dictionary<int, GameObject> _seen = new Dictionary<int, GameObject>();
        static Material _concrete;
        static float _next, _gensAt;
        static roadGenScript[] _gens;
        public static int Built, Pieces, Piers;
        /// Tests: true looks the road generators up by scanning the scene every 5 s, as before 2026-12-15.
        public static bool SceneScan;
        /// The road generators a map has started, in the order they started (destroyed ones go at the next scan).
        static readonly List<roadGenScript> _started = new List<roadGenScript>();
        static bool _startedChanged;

        [HarmonyLib.HarmonyPatch(typeof(roadGenScript), nameof(roadGenScript.FStart))]
        static class Started
        {
            static void Postfix(roadGenScript __instance)
            {
                if (__instance != null && !_started.Contains(__instance)) { _started.Add(__instance); _startedChanged = true; }
            }
        }

        /// Tests: the started road generators against a scan of the scene, each with its name and chunk count.
        public static string GensCheck()
        {
            var scene = UnityEngine.Object.FindObjectsOfType<roadGenScript>();
            var map = menuhandler.s != null ? menuhandler.s.currentMainMap : null;
            var sb = new System.Text.StringBuilder("started " + _started.FindAll(g => g != null).Count + ", scene " + scene.Length + ":");
            foreach (var g in scene)
                sb.Append(' ').Append(g.name).Append(" chunks ").Append(g.chunks != null ? g.chunks.Count : -1)
                  .Append(_started.Contains(g) ? " started" : " NOT started").Append(map != null && map.roadGens != null && map.roadGens.Contains(g) ? " main-map" : "").Append(';');
            return sb.ToString();
        }
        public static bool Plain;   // tests: the milestone 1 look (untextured slabs, a thin pier under every other bone)

        /// Called about twice a second from the plugin's runner.
        public static void Tick()
        {
            if (!WorldChoice.Active || Landscape.World == null) { if (_seen.Count > 0) _seen.Clear(); _waiting.Clear(); _gens = null; return; }
            // pieces whose bones have been checked on a worker: their bridges built here (main thread: meshes, objects)
            for (int i = _waiting.Count - 1; i >= 0; i--)
            {
                var (wel, wbones, wjob) = _waiting[i];
                if (!wjob.IsCompleted) continue;
                _waiting.RemoveAt(i);
                if (wjob.Status != System.Threading.Tasks.TaskStatus.RanToCompletion) { Plugin.Once("bridge", wjob.Exception?.GetBaseException() ?? new Exception("bridge check failed")); continue; }
                if (wel.obj == null) continue;   // the piece went meanwhile
                long tb = Perf.Start();
                try { Build(wel, wbones, wjob.Result); }
                catch (Exception e) { Plugin.Once("bridge", e); }
                Perf.Add(Perf.Part.BridgeBuild, tb);
            }
            if (Time.time < _next) return;
            _next = Time.time + 0.5f;
            if (_seen.Count > 4000)
            {
                var dead = new List<int>();
                foreach (var kv in _seen) if (kv.Value == null) dead.Add(kv.Key);
                foreach (var k in dead) _seen.Remove(k);
            }
            // the road generators: looked up every 5 s, not at every scan (FindObjectsOfType walks every script in the
            // scene, and each tree has one: ~20 ms twice a second in a forest, 2026-12-14)
            // (2026-12-15: even every 5 s that scan was 14-19 ms in one frame on the test bench, 48 times in an
            // 8 km drive. A road generator makes roads only once its map has started it (roadGenScript.FStart), so
            // the started ones are remembered (Started below) and the scene is scanned only while none is known.
            // Not the main map's own list: a scene can hold a generator that list lacks.)
            if (!SceneScan && _started.Count > 0)
            {
                if (_startedChanged || Array.Exists(_gens ?? Array.Empty<roadGenScript>(), g => g == null))
                {
                    _started.RemoveAll(g => g == null);
                    _gens = _started.ToArray(); _startedChanged = false;
                }
            }
            else if (_gens == null || Time.time >= _gensAt || Array.Exists(_gens, g => g == null))
            {
                _gens = UnityEngine.Object.FindObjectsOfType<roadGenScript>();
                _gensAt = Time.time + 5f;
            }
            foreach (var rg in _gens)
            {
                if (rg == null || rg.chunks == null) continue;
                foreach (var ch in rg.chunks.Values)
                {
                    if (ch.roads == null) continue;
                    foreach (var road in ch.roads)
                    {
                        if (road?.roadElements == null) continue;
                        foreach (var el in road.roadElements)
                        {
                            if (el?.obj == null || el.bonePos == null || el.bonePos.Count < 2) continue;
                            int id = el.obj.GetInstanceID();
                            if (_seen.ContainsKey(id)) continue;
                            _seen[id] = el.obj;
                            // whether each bone is over a gap: the landscape asked on a worker (it was 61 ms per second of
                            // flight on the main thread, in bursts twice a second, 2026-12-14)
                            var bones = new List<Vector3d>(el.bonePos);
                            var w = Landscape.World;
                            _waiting.Add((el, bones, System.Threading.Tasks.Task.Run(() => Checked(w, bones))));
                        }
                    }
                }
            }
        }

        /// Every bridge again (tests: after Plain changed).
        public static void Rebuild()
        {
            foreach (var t in UnityEngine.Object.FindObjectsOfType<Transform>())
                if (t != null && t.name == "BiomesBridge") UnityEngine.Object.Destroy(t.gameObject);
            _seen.Clear(); _next = 0;
        }

        static readonly List<(roadGenScript.roadElementClass el, List<Vector3d> bones, System.Threading.Tasks.Task<Check> job)> _waiting =
            new List<(roadGenScript.roadElementClass, List<Vector3d>, System.Threading.Tasks.Task<Check>)>();

        /// Which bones stand over a gap (worker thread).
        internal static bool[] Over(Core.World w, List<Vector3d> bones)
        {
            var over = new bool[bones.Count];
            for (int i = 0; i < bones.Count; i++) over[i] = w.Bridge(bones[i].x, bones[i].z, 4);
            return over;
        }

        /// What a piece's bridge is built from (worked out on a worker): its bones over a gap; in crossroads worlds also the
        /// parapets' lengths another road runs through, left open (walls stood across the other roads of an intersection
        /// beside a bridge), and the intersection itself where it stands over a gap (a round slab closes the wedges
        /// between the roads' square ends, a parapet along its rim where no road leaves).
        sealed class Check { public bool[] Over; public List<(int seg, float side, float t0, float t1)> Walls; public List<(Vector3d at, bool[] rim)> Slabs; }

        const double Opening = 5.35, WallStep = 1.5;   // a road's half width and a little: a wall nearer than this to another road's middle is in its way
        const int Rim = 32;

        static Check Checked(Core.World w, List<Vector3d> bones)
        {
            var c = new Check { Over = Over(w, bones) };
            if (!RoadLine.Cross || !Array.Exists(c.Over, o => o)) return c;
            var own = RoadLine.RoadOf(bones); if (own.path == null) return c;
            c.Walls = new List<(int, float, float, float)>(); c.Slabs = new List<(Vector3d, bool[])>();
            double off = DeckWidth * 0.5 - ParapetThickness * 0.5;
            for (int i = 0; i + 1 < bones.Count; i++)
            {
                if (!c.Over[i] && !c.Over[i + 1]) continue;
                double dx = bones[i + 1].x - bones[i].x, dz = bones[i + 1].z - bones[i].z, len = Math.Sqrt(dx * dx + dz * dz); if (len < 0.01) continue;
                int n = Math.Max(1, (int)Math.Ceiling(len / WallStep));
                foreach (float side in new[] { -1f, 1f })
                {
                    int from = -1;
                    for (int k = 0; k <= n; k++)
                    {
                        double t = (k + 0.5) / n, x = bones[i].x + dx * t + side * off * dz / len, z = bones[i].z + dz * t - side * off * dx / len;
                        bool wall = k < n && RoadLine.OtherRoad(x, z, own, 12) >= Opening;
                        if (wall && from < 0) from = k;
                        if (!wall && from >= 0) { c.Walls.Add((i, side, (float)from / n, (float)k / n)); from = -1; }
                    }
                }
            }
            for (int e = 0; e < bones.Count; e += Math.Max(1, bones.Count - 1))
            {
                // (each dot's slab by the lowest road there, so it is made once)
                if (!c.Over[e] || !RoadLine.EndsAt(bones[e].x, bones[e].z, own, out bool first, out int roads) || !first || roads < 3) continue;
                var rim = new bool[Rim]; double rr = off;
                for (int k = 0; k < Rim; k++) { double a = 2 * Math.PI * (k + 0.5) / Rim; rim[k] = RoadLine.OtherRoad(bones[e].x + rr * Math.Sin(a), bones[e].z + rr * Math.Cos(a), (null, -1), 12) >= Opening; }
                c.Slabs.Add((bones[e], rim));
            }
            return c;
        }

        static void Build(roadGenScript.roadElementClass el, List<Vector3d> bones, Check check)
        {
            var w = Landscape.World; var over = check.Over;
            bool any = false;
            for (int i = 0; i < over.Length; i++) any |= over[i];
            if (!any) return;
            if (_concrete == null) _concrete = GameMaterial("HouseWall") ?? new Material(Shader.Find("Standard")) { color = new Color(0.74f, 0.72f, 0.68f) };

            // the bridge's own frame: at the road piece's first bone, unrotated and unscaled in the world, so the mesh
            // is built in world directions; parented to the road piece, it moves and goes with it
            var root = new GameObject("BiomesBridge") { layer = el.obj.layer };
            var origin = mainscript.UnityPosFromGlobal(bones[0]);
            root.transform.position = origin;
            root.transform.SetParent(el.obj.transform, true);
            var mb = new MeshBuilder(origin, Plain ? 1000f : TextureMetres);

            // the deck and its parapets, segment by segment along the road
            for (int i = 0; i + 1 < bones.Count; i++)
            {
                if (!over[i] && !over[i + 1]) continue;
                Vector3 a = mainscript.UnityPosFromGlobal(bones[i]), b = mainscript.UnityPosFromGlobal(bones[i + 1]);
                Vector3 d = b - a;
                float len = d.magnitude;
                if (len < 0.01f) continue;
                var rot = Quaternion.LookRotation(d / len, Vector3.up);
                Vector3 mid = (a + b) * 0.5f, right = rot * Vector3.right, up = rot * Vector3.up;
                mb.Box(mid - up * (DeckThickness * 0.5f + 0.05f), rot, new Vector3(DeckWidth, DeckThickness, len + 0.3f));
                if (Plain || check.Walls != null) continue;
                foreach (float side in new[] { -1f, 1f })
                    mb.Box(mid + right * side * (DeckWidth * 0.5f - ParapetThickness * 0.5f) + up * (ParapetHeight * 0.5f - 0.05f), rot,
                           new Vector3(ParapetThickness, ParapetHeight, len + 0.3f));
            }

            if (check.Walls != null && !Plain)
                foreach (var (i, side, t0, t1) in check.Walls)
                {
                    Vector3 a = mainscript.UnityPosFromGlobal(bones[i]), b = mainscript.UnityPosFromGlobal(bones[i + 1]), d = b - a; float len = d.magnitude; if (len < 0.01f) continue;
                    var rot = Quaternion.LookRotation(d / len, Vector3.up); float grow = (t0 <= 0 ? 0.15f : 0) + (t1 >= 1 ? 0.15f : 0);
                    mb.Box(Vector3.Lerp(a, b, (t0 + t1) * 0.5f) + rot * Vector3.right * side * (DeckWidth * 0.5f - ParapetThickness * 0.5f) + rot * Vector3.up * (ParapetHeight * 0.5f - 0.05f), rot, new Vector3(ParapetThickness, ParapetHeight, len * (t1 - t0) + grow));
                }
            if (check.Slabs != null)
                foreach (var (at, rim) in check.Slabs)
                {
                    var c = mainscript.UnityPosFromGlobal(at) - Vector3.up * 0.06f;   // (a hair under the decks' tops: no flicker)
                    mb.Prism(c - Vector3.up * DeckThickness, c, DeckWidth * 0.5f, Rim); mb.Disc(c, DeckWidth * 0.5f, Rim, true); mb.Disc(c - Vector3.up * DeckThickness, DeckWidth * 0.5f, Rim, false);
                    float rad = DeckWidth * 0.5f - ParapetThickness * 0.5f, l = 2 * Mathf.PI * rad / Rim + 0.05f;
                    for (int k = 0; k < Rim && !Plain; k++)
                        if (rim[k]) { var rot = Quaternion.Euler(0, 360f * (k + 0.5f) / Rim, 0); mb.Box(c + rot * Vector3.forward * rad + Vector3.up * (ParapetHeight * 0.5f), rot, new Vector3(l, ParapetHeight, ParapetThickness)); }
                }

            // piers: one every PierSpacing metres along the bridge, where the deck stands high enough
            double run = PierSpacing * 0.5;   // the first one half a spacing in
            for (int i = 0; i < bones.Count; i++)
            {
                if (i > 0) run += (bones[i] - bones[i - 1]).magnitude;
                if (!over[i]) continue;
                if (Plain) { if (i % 2 == 0) PlainPier(mb, w, bones[i]); continue; }
                if (run < PierSpacing) continue;
                if (Pier(mb, w, bones, i)) run = 0;
            }

            var mesh = mb.Mesh("Biomes bridge");
            if (mesh == null) { UnityEngine.Object.Destroy(root); return; }
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = root.AddComponent<MeshRenderer>();
            r.sharedMaterial = _concrete;
            root.AddComponent<MeshCollider>().sharedMesh = mesh;
            root.AddComponent<FreeMesh>().Mesh = mesh;
            Built++;
        }

        /// A pier under bone i: a cap beam across the deck, two columns, a footing; false when the deck is too low.
        static bool Pier(MeshBuilder mb, Core.World w, List<Vector3d> bones, int i)
        {
            var p = bones[i];
            var q = bones[Math.Min(i + 1, bones.Count - 1)] - bones[Math.Max(i - 1, 0)];
            var along = new Vector3((float)q.x, 0, (float)q.z);
            if (along.sqrMagnitude < 1e-4f) return false;
            var rot = Quaternion.LookRotation(along.normalized, Vector3.up);
            Vector3 right = rot * Vector3.right;
            double capTop = p.y - DeckThickness - 0.05;
            // the ground under each column (a canyon floor slopes): the lower one sets the footing depth
            double gl = w.Height(p.x - right.x * ColumnOffset, p.z - right.z * ColumnOffset), gr = w.Height(p.x + right.x * ColumnOffset, p.z + right.z * ColumnOffset);
            double colTop = capTop - CapHeight;
            if (colTop - Math.Max(gl, gr) < MinPierHeight) return false;
            var top = mainscript.UnityPosFromGlobal(new Vector3d(p.x, capTop, p.z));
            mb.Box(top - Vector3.up * (CapHeight * 0.5f), rot, new Vector3(DeckWidth - 0.4f, CapHeight, CapDepth));
            foreach (var (side, g) in new[] { (-1f, gl), (1f, gr) })
            {
                var c = top + right * side * ColumnOffset;
                float bottom = (float)(g - 1.2 - colTop);   // into the ground a little
                var colTopPos = c - Vector3.up * CapHeight;
                mb.Prism(colTopPos + Vector3.up * bottom, colTopPos, ColumnRadius, 10);
                var foot = new Vector3(c.x, mainscript.UnityPosFromGlobal(new Vector3d(0, g - 0.6, 0)).y, c.z);
                mb.Box(foot, rot, new Vector3(FootingSize, 1.4f, FootingSize));
            }
            Piers++;
            return true;
        }

        static void PlainPier(MeshBuilder mb, Core.World w, Vector3d p)
        {
            double ground = w.Height(p.x, p.z), top = p.y - DeckThickness - 0.05, h = top - (ground - 2);
            if (h < MinPierHeight) return;
            mb.Box(mainscript.UnityPosFromGlobal(new Vector3d(p.x, top - h * 0.5, p.z)), Quaternion.identity, new Vector3(2.2f, (float)h, 2.2f));
        }

        static Material GameMaterial(string name)
        {
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                if (m != null && m.name == name && m.shader != null && m.shader.name == "Standard") return m;
            return null;
        }

        class FreeMesh : MonoBehaviour
        {
            public Mesh Mesh;
            void OnDestroy() { if (Mesh != null) Destroy(Mesh); }
        }

        /// Boxes and prisms into one mesh, with the texture repeating every `tile` metres on every face.
        class MeshBuilder
        {
            readonly List<Vector3> _v = new List<Vector3>(); readonly List<Vector3> _n = new List<Vector3>();
            readonly List<Vector2> _uv = new List<Vector2>(); readonly List<int> _t = new List<int>();
            readonly Vector3 _origin; readonly float _tile;

            public MeshBuilder(Vector3 origin, float tile) { _origin = origin; _tile = tile; }

            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, float w, float h)
            {
                int s = _v.Count;
                _v.Add(a - _origin); _v.Add(b - _origin); _v.Add(c - _origin); _v.Add(d - _origin);
                for (int k = 0; k < 4; k++) _n.Add(n);
                _uv.Add(new Vector2(0, 0)); _uv.Add(new Vector2(w / _tile, 0)); _uv.Add(new Vector2(w / _tile, h / _tile)); _uv.Add(new Vector2(0, h / _tile));
                _t.Add(s); _t.Add(s + 2); _t.Add(s + 1); _t.Add(s); _t.Add(s + 3); _t.Add(s + 2);
                Pieces++;
            }

            public void Box(Vector3 c, Quaternion rot, Vector3 size)
            {
                Vector3 x = rot * Vector3.right * (size.x * 0.5f), y = rot * Vector3.up * (size.y * 0.5f), z = rot * Vector3.forward * (size.z * 0.5f);
                // each face: its corners counter-clockwise seen from outside, and its width and height for the texture
                Quad(c - x - y - z, c + x - y - z, c + x + y - z, c - x + y - z, -z.normalized, size.x, size.y);   // back
                Quad(c + x - y + z, c - x - y + z, c - x + y + z, c + x + y + z, z.normalized, size.x, size.y);    // front
                Quad(c - x - y + z, c - x - y - z, c - x + y - z, c - x + y + z, -x.normalized, size.z, size.y);   // left
                Quad(c + x - y - z, c + x - y + z, c + x + y + z, c + x + y - z, x.normalized, size.z, size.y);    // right
                Quad(c - x + y - z, c + x + y - z, c + x + y + z, c - x + y + z, y.normalized, size.x, size.z);    // top
                Quad(c - x - y + z, c + x - y + z, c + x - y - z, c - x - y - z, -y.normalized, size.x, size.z);   // bottom
            }

            /// An upright prism (a round column) from `bottom` to `top`.
            public void Prism(Vector3 bottom, Vector3 top, float r, int sides)
            {
                float h = (top - bottom).magnitude, edge = 2 * Mathf.PI * r / sides;
                for (int k = 0; k < sides; k++)
                {
                    float a0 = 2 * Mathf.PI * k / sides, a1 = 2 * Mathf.PI * (k + 1) / sides;
                    Vector3 o0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)) * r, o1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1)) * r;
                    var n = ((o0 + o1) * 0.5f).normalized;
                    Quad(bottom + o0, bottom + o1, top + o1, top + o0, n, edge, h);
                }
            }

            /// A flat round plate, facing up or down.
            public void Disc(Vector3 c, float r, int sides, bool up)
            {
                int s = _v.Count; var n = up ? Vector3.up : Vector3.down;
                _v.Add(c - _origin); _n.Add(n); _uv.Add(Vector2.zero);
                for (int k = 0; k <= sides; k++) { float a = 2 * Mathf.PI * k / sides; var o = new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a)) * r; _v.Add(c + o - _origin); _n.Add(n); _uv.Add(new Vector2(o.x, o.z) / _tile); }
                for (int k = 1; k <= sides; k++) { _t.Add(s); _t.Add(up ? s + k : s + k + 1); _t.Add(up ? s + k + 1 : s + k); }
                Pieces++;
            }

            public Mesh Mesh(string name)
            {
                if (_v.Count == 0) return null;
                var m = new Mesh { name = name, indexFormat = _v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                m.SetVertices(_v); m.SetNormals(_n); m.SetUVs(0, _uv); m.SetTriangles(_t, 0);
                m.RecalculateTangents(); m.RecalculateBounds();
                return m;
            }
        }
    }
}
