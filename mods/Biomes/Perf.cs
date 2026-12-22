using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace Biomes
{
    /// Frame-time probe (tests only, bridge `call Biomes.Perf.*`): every frame's time and where it went, while a flight
    /// moves the player along the game's own road at a fixed speed. Off (and free: one bool test per hooked call) unless
    /// a recording runs.
    ///
    /// Parts, each timed in the frame it ran in (inclusive, main thread):
    ///  genOurs / genGame     the scenery spawner making chunk records (categoryClass.UpdGen), Biomes' categories / the game's
    ///  placeOurs / placeGame its place/remove step (categoryClass.UpdPlaceRemove; ours = FarForest)
    ///  objgen                the whole spawner (objGenScript.Upd)
    ///  map                   mapSettingScript.Update (roads, buildings, spawner, terrain chunks)
    ///  terrain               terrainGenScript.Upd (the terrain tiles: RevaMP builds them on workers, places them here)
    ///  runner                Biomes' own per-frame work (water, mist, far road...)
    /// A frame's time is the time between two of the recorder's Updates: the parts summed over the same interval.
    [HarmonyPatch]
    public static class Perf
    {
        public static bool On;
        static readonly Stopwatch Clock = Stopwatch.StartNew();
        static readonly double TickMs = 1000.0 / Stopwatch.Frequency;

        public enum Part { GenOurs, GenGame, PlaceOurs, PlaceGame, ObjGen, Map, Terrain, Runner, Roads, Pois, Water, FarRoad, Bridges, ForestWork, BridgeBuild, Gather, GpuDraw, Count }
        static readonly long[] _acc = new long[(int)Part.Count];
        /// Counters other code bumps while recording (FarForest: trees made/destroyed, card meshes built).
        public static int Instantiated, Destroyed, Built;

        static bool IsOurs(objGenScript.categoryClass c) => c?.name != null && c.name.StartsWith("Biomes");

        [HarmonyPatch(typeof(objGenScript.categoryClass), nameof(objGenScript.categoryClass.UpdGen))]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        static void GenPre(out long __state) => __state = On ? Clock.ElapsedTicks : 0;
        [HarmonyPatch(typeof(objGenScript.categoryClass), nameof(objGenScript.categoryClass.UpdGen))]
        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        static void GenPost(objGenScript.categoryClass __instance, long __state) { if (On && __state != 0) _acc[(int)(IsOurs(__instance) ? Part.GenOurs : Part.GenGame)] += Clock.ElapsedTicks - __state; }

        [HarmonyPatch(typeof(objGenScript.categoryClass), nameof(objGenScript.categoryClass.UpdPlaceRemove))]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        static void PlacePre(out long __state) => __state = On ? Clock.ElapsedTicks : 0;
        [HarmonyPatch(typeof(objGenScript.categoryClass), nameof(objGenScript.categoryClass.UpdPlaceRemove))]
        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        static void PlacePost(objGenScript.categoryClass __instance, long __state) { if (On && __state != 0) _acc[(int)(IsOurs(__instance) ? Part.PlaceOurs : Part.PlaceGame)] += Clock.ElapsedTicks - __state; }

        [HarmonyPatch(typeof(objGenScript), nameof(objGenScript.Upd))]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        static void ObjPre(out long __state) => __state = On ? Clock.ElapsedTicks : 0;
        [HarmonyPatch(typeof(objGenScript), nameof(objGenScript.Upd))]
        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        static void ObjPost(long __state) { if (On && __state != 0) _acc[(int)Part.ObjGen] += Clock.ElapsedTicks - __state; }

        [HarmonyPatch(typeof(mapSettingScript), "Update")]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        static void MapPre(out long __state) => __state = On ? Clock.ElapsedTicks : 0;
        [HarmonyPatch(typeof(mapSettingScript), "Update")]
        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        static void MapPost(long __state) { if (On && __state != 0) _acc[(int)Part.Map] += Clock.ElapsedTicks - __state; }

        [HarmonyPatch(typeof(terrainGenScript), nameof(terrainGenScript.Upd))]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        static void TerrainPre(out long __state) => __state = On ? Clock.ElapsedTicks : 0;
        [HarmonyPatch(typeof(terrainGenScript), nameof(terrainGenScript.Upd))]
        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        static void TerrainPost(long __state) { if (On && __state != 0) _acc[(int)Part.Terrain] += Clock.ElapsedTicks - __state; }

        [HarmonyPatch(typeof(roadGenScript), nameof(roadGenScript.Upd), new[] { typeof(bool) })]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        static void RoadPre(out long __state) => __state = On ? Clock.ElapsedTicks : 0;
        [HarmonyPatch(typeof(roadGenScript), nameof(roadGenScript.Upd), new[] { typeof(bool) })]
        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        static void RoadPost(long __state) { if (On && __state != 0) _acc[(int)Part.Roads] += Clock.ElapsedTicks - __state; }

        [HarmonyPatch(typeof(poiGenScript), nameof(poiGenScript.Upd))]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        static void PoiPre(out long __state) => __state = On ? Clock.ElapsedTicks : 0;
        [HarmonyPatch(typeof(poiGenScript), nameof(poiGenScript.Upd))]
        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        static void PoiPost(long __state) { if (On && __state != 0) _acc[(int)Part.Pois] += Clock.ElapsedTicks - __state; }

        /// Biomes' own per-frame work (Plugin.Runner) times itself through these.
        public static long Start() => On ? Clock.ElapsedTicks : 0;
        public static void Add(Part p, long t0) { if (On && t0 != 0) _acc[(int)p] += Clock.ElapsedTicks - t0; }

        // ------------------------------------------------------------------ the recording

        struct Row
        {
            public float T, Dt, X, Z, Y;
            public float[] Parts;
            public int Gc, Inst, Destr, Built, Objs;
            public float HeapMb;
            public string Biome;
            public int Missing, Pending, PendingNear;
        }

        static readonly List<Row> _rows = new List<Row>();
        /// Tests: every 15 frames, count Biomes' tree records within the full-model distance with no tree standing
        /// (Missing) and tree chunks in range whose records aren't made yet (Pending; PendingNear: those that can reach into
        /// the full-model distance, i.e. trees that should stand there and don't exist yet). Costs a few ms: off in timing runs.
        public static bool Coverage;
        static int _missing, _pending, _pendingNear;

        static void Count(Vector3d me)
        {
            _missing = 0; _pending = 0; _pendingNear = 0;
            // (within 0.8 of the full-model distance: a patch is near by its centre, so at the edge a tree can be a picture)
            double near = FarForest.NearM * (FarForest.Gpu ? 0.8 : 1), near2 = near * near;
            foreach (var gen in UnityEngine.Object.FindObjectsOfType<objGenScript>())
                foreach (var c in gen.categories)
                {
                    if (c?.name == null || !c.name.StartsWith("Biomes") || (Scenery.KindOf(c.name, out var k) && TreeMaker.IsUnder(k))) continue;
                    foreach (var kv in c.generatedChunks)
                    {
                        if (!kv.Value.generated)
                        {
                            _pending++;
                            if (SquareNear(kv.Key, c.chunkSize, me, near2)) _pendingNear++;
                            continue;
                        }
                        if (FarForest.Gpu) { _missing += FarForest.MissingNear(c, kv.Key, kv.Value, me, near2); continue; }
                        foreach (var o in kv.Value.objs.Values)
                        {
                            if (!o.place) break;
                            double dx = o.gpos.x - me.x, dz = o.gpos.z - me.z;
                            if (dx * dx + dz * dz < near2 && ReferenceEquals(o.obj, null)) _missing++;
                        }
                    }
                }
        }
        /// Can chunk `key` (side `size`) hold a spot within near2 (squared m) of `me`? The key is the chunk's corner
        /// (mainscript.GetChunkPos rounds down); taken as its centre too, so the answer errs towards "near".
        static bool SquareNear(Vector3d key, double size, Vector3d me, double near2)
        {
            double Gap(double v, double lo, double hi) => v < lo ? lo - v : v > hi ? v - hi : 0;
            double ax = Gap(me.x, key.x, key.x + size), az = Gap(me.z, key.z, key.z + size);
            double bx = Gap(me.x, key.x - size / 2, key.x + size / 2), bz = Gap(me.z, key.z - size / 2, key.z + size / 2);
            return Math.Min(ax * ax + az * az, bx * bx + bz * bz) < near2;
        }
        static string _name = "", _summary = "";
        static Recorder _rec;

        /// Fly along the road from where the player is: `metres` far at `speed` m/s, `above` m over the road, writing
        /// BepInEx/biomes-perf/<name>.csv. `warm` seconds of flight first that are not recorded (the spawner catching up
        /// after the teleport to the start). Returns at once; Result() tells when it is done.
        public static string Fly(string name, float metres, float speed, float above, float warm)
        {
            if (mainscript.s == null || mainscript.s.player == null) return "not in game";
            if (_rec != null) UnityEngine.Object.Destroy(_rec.gameObject);
            var go = new GameObject("BiomesPerf") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            _rec = go.AddComponent<Recorder>();
            _rec.Metres = metres; _rec.Speed = speed; _rec.Above = above; _rec.Warm = warm;
            _name = name; _summary = "";
            _rows.Clear();
            return "flying " + name;
        }

        /// Record standing still for `seconds` (no flight).
        public static string Still(string name, float seconds) { var r = Fly(name, 0, 0, 0, 0); if (_rec != null) _rec.StillS = seconds; return r; }

        /// To the road at `km` north (Biomes: its road line; the game's world: x 0, the flight then finds the road),
        /// floating `above` m over the ground in fly mode, facing north.
        public static string GoTo(double km, float above)
        {
            if (mainscript.s == null || mainscript.s.player == null) return "not in game";
            double z = km * 1000, x = 0;
            if (WorldChoice.Active) { x = RoadLine.XAt(z); if (double.IsNaN(x)) x = 0; }
            var gen = UnityEngine.Object.FindObjectOfType<objGenScript>();
            double y = gen != null && gen.terrain != null ? gen.terrain.Height(new Vector3d(x, 0, z)) : 50;
            if (Landscape.World != null) y = Math.Max(y, Landscape.World.RoadHeight(x, z));
            var k = kaposztaleves.s;
            if (k != null) { k.settings.fly = true; k.settings.god = true; }
            var p = mainscript.s.player;
            p.Teleport(mainscript.UnityPosFromGlobal(new Vector3d(x, y + above + 1, z)), Vector3.zero);
            if (p.RB != null) p.RB.velocity = Vector3.zero;
            return "at " + F(x) + "," + F(y) + "," + F(z);
        }

        /// Tests: every loaded road piece's bridge flags from a worker thread against the same check on the main thread.
        public static string VerifyBridges()
        {
            var w = Landscape.World;
            if (w == null) return "not in a Biomes world";
            int pieces = 0, bones = 0, differ = 0, over = 0;
            foreach (var rg in UnityEngine.Object.FindObjectsOfType<roadGenScript>())
                if (rg.chunks != null)
                    foreach (var ch in rg.chunks.Values)
                        if (ch.roads != null)
                            foreach (var road in ch.roads)
                                if (road?.roadElements != null)
                                    foreach (var el in road.roadElements)
                                    {
                                        if (el?.bonePos == null || el.bonePos.Count < 2) continue;
                                        var b = new List<Vector3d>(el.bonePos);
                                        var main = Bridges.Over(w, b);
                                        var work = System.Threading.Tasks.Task.Run(() => Bridges.Over(w, b)).Result;
                                        pieces++; bones += b.Count;
                                        for (int i = 0; i < main.Length; i++) { if (main[i] != work[i]) differ++; if (main[i]) over++; }
                                    }
            return $"{{\"pieces\":{pieces},\"bones\":{bones},\"overGap\":{over},\"differ\":{differ}}}";
        }

        public static string VerifyFarRoad() => FarRoad.VerifyBiomes();

        /// Tests: two quads in front of the camera, left Biomes/TreeCut, right Standard cut-out, with the texture of the first
        /// template's leaves (or white); `on` 0 removes them.
        public static string ShaderQuads(int on, float cutoff)
        {
            foreach (var g in GameObject.FindObjectsOfType<Transform>()) if (g != null && g.name == "BiomesShaderQuad") UnityEngine.Object.Destroy(g.gameObject);
            if (on == 0) return "removed";
            Texture tex = Texture2D.whiteTexture; Material leafStd = null;
            foreach (var t in PackTrees.Templates)
            {
                var r = t != null ? t.GetComponentInChildren<MeshRenderer>(true) : null;
                if (r == null) continue;
                foreach (var m in r.sharedMaterials) if (m != null && m.shader == Shaders.TreeCut) { tex = m.mainTexture; break; }
                if (tex != Texture2D.whiteTexture) break;
            }
            var cam = mainscript.s.player.Cam;
            for (int i = 0; i < 2; i++)
            {
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                q.name = "BiomesShaderQuad";
                UnityEngine.Object.Destroy(q.GetComponent<Collider>());
                q.transform.position = cam.transform.position + cam.transform.forward * 3f + cam.transform.right * (i == 0 ? -0.8f : 0.8f);
                q.transform.rotation = Quaternion.LookRotation(cam.transform.forward);
                Material m;
                if (i == 0) m = Shaders.TreeCut != null ? Shaders.Cut(tex, cutoff) : new Material(Shader.Find("Standard"));
                else { m = new Material(Shader.Find("Standard")) { mainTexture = tex }; m.SetFloat("_Mode", 1f); m.SetFloat("_Cutoff", cutoff); m.EnableKeyword("_ALPHATEST_ON"); m.renderQueue = 2450; }
                q.GetComponent<MeshRenderer>().sharedMaterial = m;
            }
            return "quads with " + (tex != null ? tex.name : "none") + " (left Biomes/TreeCut, right Standard)";
        }

        /// Tests: the first tree templates' materials and submeshes (shader, cutoff, texture, colour, queue, triangles).
        public static string LeafInfo(int n)
        {
            var sb = new StringBuilder(); int k = 0;
            foreach (var t in PackTrees.Templates)
            {
                if (t == null || k++ >= n) continue;
                var r = t.GetComponentInChildren<MeshRenderer>(true); var mf = r != null ? r.GetComponent<MeshFilter>() : null;
                sb.Append(t.name).Append(": ");
                if (r == null || mf == null) { sb.Append("no renderer; "); continue; }
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    int tris = i < mf.sharedMesh.subMeshCount ? (int)mf.sharedMesh.GetIndexCount(i) / 3 : -1;
                    sb.Append("[").Append(i).Append(" ").Append(m != null ? m.shader.name : "null");
                    if (m != null) sb.Append(" cut=").Append(m.HasProperty("_Cutoff") ? m.GetFloat("_Cutoff").ToString("0.00") : "-").Append(" tex=").Append(m.mainTexture != null ? m.mainTexture.name + "/" + ((Texture2D)m.mainTexture).format : "none")
                        .Append(" col=").Append(m.color).Append(" q=").Append(m.renderQueue).Append(" kw=").Append(string.Join("+", m.shaderKeywords)).Append(" pass=").Append(m.passCount);
                    sb.Append(" tris=").Append(tris).Append("] ");
                }
                sb.Append("; ");
            }
            return sb.ToString();
        }

        /// Tests: load a shader bundle built in the Unity editor (plugins/Biomes/<file>) and report its shaders.
        public static string LoadShaders(string file)
        {
            var path = Path.Combine(BepInEx.Paths.PluginPath, "Biomes", file);
            var ab = AssetBundle.LoadFromFile(path);
            if (ab == null) return "no bundle at " + path;
            var sb = new StringBuilder();
            foreach (var sh in ab.LoadAllAssets<Shader>()) sb.Append(sh.name).Append(" supported=").Append(sh.isSupported).Append(" passes=").Append(sh.passCount).Append("; ");
            foreach (var cs in ab.LoadAllAssets<ComputeShader>()) sb.Append("compute ").Append(cs.name).Append("; ");
            sb.Append("gfx ").Append(SystemInfo.graphicsDeviceType).Append(" compute=").Append(SystemInfo.supportsComputeShaders).Append(" indirect=").Append(SystemInfo.supportsIndirectArgumentsBuffer);
            ab.Unload(false);
            return sb.ToString();
        }

        /// What Bridges.Tick's scan walks over, and how long each step takes.
        public static string BridgeScan()
        {
            var sw = Stopwatch.StartNew();
            var gens = UnityEngine.Object.FindObjectsOfType<roadGenScript>();
            double tFind = sw.Elapsed.TotalMilliseconds;
            int chunks = 0, roads = 0, els = 0, refNull = 0, alive = 0;
            foreach (var rg in gens)
            {
                if (rg.chunks == null) continue;
                foreach (var ch in rg.chunks.Values)
                {
                    chunks++;
                    if (ch.roads == null) continue;
                    foreach (var road in ch.roads)
                    {
                        roads++;
                        if (road?.roadElements == null) continue;
                        foreach (var el in road.roadElements) { els++; if (el == null || ReferenceEquals(el.obj, null)) refNull++; }
                    }
                }
            }
            double tWalk = sw.Elapsed.TotalMilliseconds - tFind;
            foreach (var rg in gens)
                if (rg.chunks != null)
                    foreach (var ch in rg.chunks.Values)
                        if (ch.roads != null)
                            foreach (var road in ch.roads)
                                if (road?.roadElements != null)
                                    foreach (var el in road.roadElements) if (el?.obj != null) alive++;
            double tNull = sw.Elapsed.TotalMilliseconds - tFind - tWalk;
            return $"{{\"gens\":{gens.Length},\"chunks\":{chunks},\"roads\":{roads},\"elements\":{els},\"refNull\":{refNull},\"alive\":{alive},\"findMs\":{F(tFind)},\"walkMs\":{F(tWalk)},\"nullChecksMs\":{F(tNull)}}}";
        }

        /// "running" or the summary of the last recording.
        public static string Result() => _rec != null ? "running " + _rows.Count : _summary;

        /// The spawner's per-frame budget (the game's: 3 placed, 3 removed per category).
        public static string Budget()
        {
            var sb = new StringBuilder();
            foreach (var gen in UnityEngine.Object.FindObjectsOfType<objGenScript>()) sb.Append(gen.name).Append(" place ").Append(gen.placePerFrame).Append(" remove ").Append(gen.removePerFrame).Append(" chunkDivider ").Append(gen.chunkDivider).Append("; ");
            return sb.ToString();
        }

        class Recorder : MonoBehaviour
        {
            public float Metres, Speed, Above, Warm, StillS;
            long _last; int _gc; float _flown, _t; bool _recording;
            Vector3d _pos, _dir;
            bool _flyWas, _godWas;

            void Start()
            {
                var k = kaposztaleves.s;
                if (k != null) { _flyWas = k.settings.fly; _godWas = k.settings.god; if (Speed > 0) { k.settings.fly = true; k.settings.god = true; } }
                _pos = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
                var f = mainscript.s.player.BodyRot != null ? mainscript.s.player.BodyRot.forward : Vector3.forward;
                _dir = new Vector3d(f.x, 0, f.z); Norm(ref _dir);
                if (Speed > 0) { var on = Road(_pos); if (on.HasValue) _pos = on.Value; }
                _recording = Warm <= 0;
                Begin();
            }

            void Begin() { _last = Clock.ElapsedTicks; _gc = GC.CollectionCount(0); Array.Clear(_acc, 0, _acc.Length); Instantiated = Destroyed = Built = 0; On = true; }

            static void Norm(ref Vector3d v) { double m = Math.Sqrt(v.x * v.x + v.z * v.z); if (m < 1e-6) { v = new Vector3d(0, 0, 1); return; } v.x /= m; v.z /= m; v.y = 0; }

            /// The road's point nearest to p (the game's road bones), or none.
            static Vector3d? Road(Vector3d p)
            {
                var roads = mapSettingScript.RoadsNear(p);
                if (roads == null || roads.Count == 0) return null;
                var r = roadGenScript.NearestPointOnRoadBone(p, roads, out var at);
                return r != null ? at : (Vector3d?)null;
            }

            void Update()
            {
                long now = Clock.ElapsedTicks;
                float dt = (float)((now - _last) * TickMs);
                _last = now;
                if (_recording)
                {
                    var parts = new float[(int)Part.Count];
                    for (int i = 0; i < parts.Length; i++) { parts[i] = (float)(_acc[i] * TickMs); _acc[i] = 0; }
                    int gc = GC.CollectionCount(0);
                    var b = Landscape.World != null ? Landscape.World.Regions.Weights(_pos.x, _pos.z).Own.ToString() : "game";
                    if (Coverage && Time.frameCount % 15 == 0) Count(_pos);
                    _rows.Add(new Row { T = _t, Dt = dt, X = (float)_pos.x, Z = (float)_pos.z, Y = (float)_pos.y, Parts = parts, Gc = gc - _gc, Inst = Instantiated, Destr = Destroyed, Built = Built, HeapMb = GC.GetTotalMemory(false) / 1048576f, Biome = b, Objs = 0, Missing = _missing, Pending = _pending, PendingNear = _pendingNear });
                    _gc = gc; Instantiated = Destroyed = Built = 0;
                    _t += dt / 1000f;
                }
                else Array.Clear(_acc, 0, _acc.Length);

                if (Speed > 0)
                {
                    // real time, as a car would cover it (a long frame moves further), at most 0.5 s at once
                    float step = Speed * Mathf.Min(dt / 1000f, 0.5f);
                    var ahead = new Vector3d(_pos.x + _dir.x * 40, _pos.y, _pos.z + _dir.z * 40);
                    var target = Road(ahead);
                    if (target.HasValue)
                    {
                        var d = new Vector3d(target.Value.x - _pos.x, 0, target.Value.z - _pos.z); Norm(ref d);
                        // turn smoothly (no snapping to a side road's bone for one frame)
                        _dir = new Vector3d(_dir.x * 0.85 + d.x * 0.15, 0, _dir.z * 0.85 + d.z * 0.15); Norm(ref _dir);
                    }
                    _pos.x += _dir.x * step; _pos.z += _dir.z * step;
                    var on = Road(_pos);
                    if (on.HasValue) { _pos.x += (on.Value.x - _pos.x) * 0.2; _pos.z += (on.Value.z - _pos.z) * 0.2; _pos.y = on.Value.y; }
                    _flown += step;
                    var p = mainscript.s.player;
                    var u = mainscript.UnityPosFromGlobal(new Vector3d(_pos.x, _pos.y + Above + 1.0, _pos.z));
                    if (p.RB != null) { p.RB.velocity = Vector3.zero; p.RB.position = u; }
                    p.transform.position = u;
                    float yaw = (float)(Math.Atan2(_dir.x, _dir.z) * 180.0 / Math.PI);
                    p.BodyRot.eulerAngles = new Vector3(0f, yaw, 0f);
                    p.FxRot = Above > 10 ? 15f : 3f;
                    if (!_recording && _flown >= Warm * Speed) { _recording = true; _flown = 0; Begin(); }
                    if (_recording && _flown >= Metres) Finish();
                }
                else if (_recording && _t >= StillS) Finish();
            }

            void Finish()
            {
                On = false;
                var k = kaposztaleves.s;
                if (k != null) { k.settings.fly = _flyWas; k.settings.god = _godWas; }
                _summary = Write();
                _rec = null;
                Destroy(gameObject);
            }
        }

        static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        static string Write()
        {
            var dir = Path.Combine(BepInEx.Paths.BepInExRootPath, "biomes-perf");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, _name + ".csv");
            var sb = new StringBuilder("t,dt,genOurs,genGame,placeOurs,placeGame,objgen,map,terrain,runner,roads,pois,water,farroad,bridges,forestWork,bridgeBuild,gather,gpuDraw,gc,inst,destr,built,heapMb,x,z,y,biome,missing,pending,pendingNear\n");
            foreach (var r in _rows)
            {
                sb.Append(F(r.T)).Append(',').Append(F(r.Dt));
                foreach (var p in r.Parts) sb.Append(',').Append(F(p));
                sb.Append(',').Append(r.Gc).Append(',').Append(r.Inst).Append(',').Append(r.Destr).Append(',').Append(r.Built).Append(',').Append(F(r.HeapMb))
                  .Append(',').Append(F(r.X)).Append(',').Append(F(r.Z)).Append(',').Append(F(r.Y)).Append(',').Append(r.Biome).Append(',').Append(r.Missing).Append(',').Append(r.Pending).Append(',').Append(r.PendingNear).Append('\n');
            }
            File.WriteAllText(path, sb.ToString());
            if (_rows.Count == 0) return "{\"frames\":0}";
            var dts = new List<float>(); double total = 0;
            foreach (var r in _rows) { dts.Add(r.Dt); total += r.Dt; }
            dts.Sort();
            float Pct(double q) => dts[Math.Min(dts.Count - 1, (int)Math.Floor(q * dts.Count))];
            float med = Pct(0.5);
            int over2 = 0, over33 = 0, over50 = 0;
            foreach (var d in dts) { if (d > 2 * med) over2++; if (d > 33.4f) over33++; if (d > 50f) over50++; }
            double min = total / 60000.0;
            return "{\"name\":\"" + _name + "\",\"frames\":" + _rows.Count + ",\"seconds\":" + F(total / 1000) + ",\"avgFps\":" + F(_rows.Count / (total / 1000)) +
                   ",\"medianMs\":" + F(med) + ",\"p99Ms\":" + F(Pct(0.99)) + ",\"p999Ms\":" + F(Pct(0.999)) + ",\"maxMs\":" + F(dts[dts.Count - 1]) +
                   ",\"over2xMedian\":" + over2 + ",\"over2xPerMin\":" + F(over2 / min) + ",\"over33\":" + over33 + ",\"over50\":" + over50 + ",\"csv\":\"" + path.Replace("\\", "/") + "\"}";
        }
    }
}
