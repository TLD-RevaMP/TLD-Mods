using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Biomes
{
    /// GPU trees (Settings: Graphics.GpuTrees): the near forest drawn by the graphics card in batches instead of one game
    /// object per tree.
    ///
    /// Why (bench, 2026-12-15, i5-3470 + GTX 1080 Ti, Ultra, forest at 42.3 km standing still): ~9300 near trees as
    /// objects, 81-92 fps; the same with their renderers hidden, 155 fps. Unity's cost per object (culling, shadow
    /// passes, setting up each draw) was about half of every frame, and a forest could only come a few hundred trees a
    /// frame. Here a near patch keeps, per model part (mesh, submesh, material), the matrices of its trees; each frame the
    /// patches in view (and near enough to cast shadows into it) go to Unity in one RenderMeshInstanced call per model
    /// part (1023 trees a call at most). Same meshes, same materials (the game's Standard shader, instanced), so the same
    /// look; a patch's trees are all there the moment it turns near.
    ///
    /// Trees still need to be solid: a pool of plain capsule colliders, each the size and place of its tree's own, for
    /// the trees within ColliderM of the player.
    public static partial class FarForest
    {
        /// The near forest drawn in batches (GPU instancing) instead of as objects.
        public static bool Gpu;
        /// Trees within this distance (m) of the player are solid.
        public static float ColliderM = 80f;
        /// Patches nearer than this (m) are always drawn (shadows from behind, the car's mirrors); beyond it only those in
        /// the camera's view widened by ViewMarginM.
        public static float AlwaysM = 70f, ViewMarginM = 30f;
        public static int GpuCells, GpuTrees, GpuCalls, GpuColliders;   // GpuTrees: instances (tree parts) drawn
        /// Tests: skip the main pass / the shadow pass of GPU trees (what each costs).
        public static bool SkipMain, SkipShadows, SkipProxies;
        /// Trees farther than this (m) cast no shadow (0: as far as the game draws shadows). Settings: Trees.ShadowDistance.
        public static float TreeShadowM;
        /// Tests: smoothed ms a frame of gathering the matrices (incl. colliders) and of handing the batches to Unity.
        public static double GpuCopyMs, GpuSubmitMs;
        public static string GpuError = "";

        /// One model part of a tree template: what Unity draws, and where it sits on the tree.
        sealed class Part
        {
            public Mesh Mesh; public int Sub; public Material Mat; public Matrix4x4 Local; public int Layer;
            public ShadowCastingMode Cast; public bool Receive; public Part Light;   // the lighter version for the middle distance (FarForest.Light), once made
            public Matrix4x4[] Frame = new Matrix4x4[256]; public int Count;          // this frame's instances every camera may draw (close to the player)
            public Matrix4x4[] FrameFar = new Matrix4x4[256]; public int CountFar;    // those further off, in the player's view: for the player's camera only
        }

        /// A template's parts and its collider.
        sealed class Model
        {
            public readonly List<Part> Parts = new List<Part>();
            public Vector3 RootScale;
            public CapsuleCollider Capsule;   // the template's own (size, place); null: none
            public int Layer; public string Tag;
        }

        /// A near patch's trees as matrices, per part.
        sealed class CellDraw
        {
            public readonly Dictionary<Part, List<Matrix4x4>> ByPart = new Dictionary<Part, List<Matrix4x4>>();
            public Bounds Bounds;
            public Vector3d Origin;   // the world origin the matrices were made for
            public readonly List<GameObject> Colliders = new List<GameObject>();
            public readonly List<objGenScript.objClass> ColliderOf = new List<objGenScript.objClass>();
        }

        static readonly Dictionary<GameObject, Model> _models = new Dictionary<GameObject, Model>();
        static readonly List<Part> _parts = new List<Part>();
        static readonly List<(Cell cell, objGenScript.categoryClass c)> _drawn = new List<(Cell, objGenScript.categoryClass)>();
        static readonly Stack<GameObject> _colliderPool = new Stack<GameObject>();
        static GameObject _colliderHolder;
        static readonly Plane[] _planes = new Plane[6];
        static bool _gpuDirty = true, _shadowOn; static float _realWas;
        static float _shadowM;
        static Vector3 _mainAt, _mainFwd, _shadowAt;
        static Vector3d _drawOrigin;

        static Model ModelOf(GameObject prefab)
        {
            if (_models.TryGetValue(prefab, out var m)) return m;
            m = new Model { RootScale = prefab.transform.localScale, Capsule = prefab.GetComponent<CapsuleCollider>(), Layer = prefab.layer, Tag = prefab.tag };
            var toRoot = prefab.transform.worldToLocalMatrix;
            foreach (var r in prefab.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                var mats = r.sharedMaterials;
                var local = toRoot * r.transform.localToWorldMatrix;
                for (int s = 0; s < mf.sharedMesh.subMeshCount && s < mats.Length; s++)
                {
                    if (mats[s] == null) continue;
                    if (!mats[s].enableInstancing) mats[s].enableInstancing = true;
                    var p = new Part { Mesh = mf.sharedMesh, Sub = s, Mat = Shaders.Batch(mats[s]), Local = local, Layer = r.gameObject.layer, Cast = r.shadowCastingMode, Receive = r.receiveShadows };
                    m.Parts.Add(p); _parts.Add(p); _lightTodo.Enqueue(p);
                }
            }
            _models[prefab] = m;
            return m;
        }

        /// A near patch's trees into matrices (they are drawn from the next frame on).
        static void GpuAdd(objGenScript.categoryClass c, Cell cell)
        {
            var d = cell.Gpu ??= new CellDraw();
            Fill(c, cell, d);
            if (!cell.InGpu) { _drawn.Add((cell, c)); cell.InGpu = true; }
        }

        static void Fill(objGenScript.categoryClass c, Cell cell, CellDraw d)
        {
            _gpuDirty = true;
            foreach (var l in d.ByPart.Values) l.Clear();
            d.Origin = mainscript.s.visszarakva;
            bool any = false; var min = Vector3.zero; var max = Vector3.zero;
            foreach (var o in cell.Objs)
            {
                var prefab = c.prefabs[o.prefabIndex].prefab;
                if (prefab == null) continue;
                var m = ModelOf(prefab);
                var pos = mainscript.UnityPosFromGlobal(o.gpos);
                var root = Matrix4x4.TRS(pos, Quaternion.Euler(o.rot), m.RootScale * o.scale);
                foreach (var p in m.Parts)
                {
                    if (!d.ByPart.TryGetValue(p, out var list)) d.ByPart[p] = list = new List<Matrix4x4>();
                    list.Add(root * p.Local);
                }
                if (!any) { min = max = pos; any = true; } else { min = Vector3.Min(min, pos); max = Vector3.Max(max, pos); }
            }
            // trees stand up to ~35 m tall and ~10 m wide around their foot
            d.Bounds = new Bounds((min + max) * 0.5f, max - min);
            d.Bounds.Expand(new Vector3(20f, 0f, 20f));
            d.Bounds.max += new Vector3(0, 40f, 0);
            d.Bounds.min -= new Vector3(0, 5f, 0);
        }

        static void GpuRemove(Cell cell)
        {
            if (!cell.InGpu) return;
            _gpuDirty = true;
            cell.InGpu = false;
            DropShadow(cell);
            if (cell.Gpu != null) { foreach (var go in cell.Gpu.Colliders) ReleaseCollider(go); cell.Gpu.Colliders.Clear(); cell.Gpu.ColliderOf.Clear(); }
            for (int i = _drawn.Count - 1; i >= 0; i--) if (ReferenceEquals(_drawn[i].cell, cell)) { _drawn.RemoveAt(i); break; }
        }

        static void GpuReset()
        {
            _gpuDirty = true;
            _proxies.Clear();
            foreach (var (cell, _) in _drawn) { cell.InGpu = false; DropShadow(cell); if (cell.Gpu != null) { foreach (var go in cell.Gpu.Colliders) if (go != null) UnityEngine.Object.Destroy(go); cell.Gpu.Colliders.Clear(); } }
            _drawn.Clear();
            foreach (var go in _colliderPool) if (go != null) UnityEngine.Object.Destroy(go);
            _colliderPool.Clear();
        }

        // ------------------------------------------------------------------ colliders

        /// Tests: the costliest GpuDraw frame since the last ResetGpuWorst, split by step.
        public static double GpuWorstMs; public static string GpuWorst = "";
        /// Tests: every patch's shadow mesh thrown away (made again on demand), after a change to ShadowProxyCrown.
        public static string DropShadows() { foreach (var (cell, _) in _drawn) DropShadow(cell); _proxies.Clear(); _gpuDirty = true; return "ok"; }
        public static string ResetGpuWorst() { GpuWorstMs = 0; GpuWorst = ""; return "ok"; }
        static int _collidersTaken;

        static GameObject TakeCollider(Model m)
        {
            _collidersTaken++;
            GameObject go = null;
            while (_colliderPool.Count > 0 && go == null) go = _colliderPool.Pop();
            if (go == null)
            {
                if (_colliderHolder == null) _colliderHolder = new GameObject("BiomesTreeColliders");
                go = new GameObject("BiomesTree");
                go.transform.SetParent(_colliderHolder.transform, false);
                go.AddComponent<CapsuleCollider>();
            }
            var cap = go.GetComponent<CapsuleCollider>();
            var src = m.Capsule;
            cap.center = src.center; cap.radius = src.radius; cap.height = src.height; cap.direction = src.direction; cap.sharedMaterial = src.sharedMaterial;
            go.layer = m.Layer;
            try { go.tag = m.Tag; } catch { }
            go.SetActive(true);
            return go;
        }

        static void ReleaseCollider(GameObject go)
        {
            if (go == null) return;
            go.SetActive(false);
            _colliderPool.Push(go);
        }

        /// Colliders for the drawn patches near the player (and none for the rest).
        static void Colliders(Vector3d me)
        {
            double inR = ColliderM + CellM * 0.71, outR = inR + 20;
            int n = 0;
            foreach (var (cell, c) in _drawn)
            {
                double dx = cell.Centre.x - me.x, dz = cell.Centre.z - me.z, d2 = dx * dx + dz * dz;
                var d = cell.Gpu;
                if (d.Colliders.Count == 0 && d2 < inR * inR)
                {
                    foreach (var o in cell.Objs)
                    {
                        var prefab = c.prefabs[o.prefabIndex].prefab;
                        if (prefab == null) continue;
                        var m = ModelOf(prefab);
                        if (m.Capsule == null) continue;
                        var go = TakeCollider(m);
                        go.transform.SetPositionAndRotation(mainscript.UnityPosFromGlobal(o.gpos), Quaternion.Euler(o.rot));
                        go.transform.localScale = m.RootScale * o.scale;
                        d.Colliders.Add(go); d.ColliderOf.Add(o);
                    }
                }
                else if (d.Colliders.Count > 0 && d2 > outR * outR)
                {
                        foreach (var go in d.Colliders) ReleaseCollider(go);
                    d.Colliders.Clear(); d.ColliderOf.Clear();
                }
                n += d.Colliders.Count;
            }
            GpuColliders = n;
        }

        /// The world's origin shifted (FollowOrigin, right after the game's shift): matrices made again, colliders moved.
        static void GpuShift()
        {
            foreach (var (cell, c) in _drawn)
            {
                Fill(c, cell, cell.Gpu);
                var d = cell.Gpu;
                for (int i = 0; i < d.Colliders.Count; i++)
                    if (d.Colliders[i] != null) d.Colliders[i].transform.position = mainscript.UnityPosFromGlobal(d.ColliderOf[i].gpos);
            }
        }

        // ------------------------------------------------------------------ drawing

        /// Once a frame (the plugin's LateUpdate): the visible patches' trees to Unity, a call per model part.
        public static void GpuDraw()
        {
            SetNear();
            if (!Gpu || _drawn.Count == 0 || mainscript.s == null || mainscript.s.player == null) { GpuCells = GpuTrees = GpuCalls = 0; return; }
            try
            {
                long tStart = System.Diagnostics.Stopwatch.GetTimestamp();
                HookMirrors();
                var cam = mainscript.s.player.Cam != null ? mainscript.s.player.Cam : Camera.main;
                if (cam == null) return;
                var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
                int madeBefore = _collidersTaken;
                Colliders(me);
                long tColl = System.Diagnostics.Stopwatch.GetTimestamp();
                var origin = mainscript.s.visszarakva;
                if (origin.x != _drawOrigin.x || origin.y != _drawOrigin.y || origin.z != _drawOrigin.z)
                {
                    _drawOrigin = origin;   // (an origin set some other way than the game's shift: FollowOrigin did that one)
                    foreach (var (cell, c) in _drawn) if (cell.Gpu.Origin.x != origin.x || cell.Gpu.Origin.y != origin.y || cell.Gpu.Origin.z != origin.z) Fill(c, cell, cell.Gpu);
                }
                if (BlockM != _blockMWas) { _blockMWas = BlockM; _blocks.Clear(); _gpuDirty = true; }
                var camPos = cam.transform.position; var camFwd = cam.transform.forward;
                bool shadows = Settings.Shadows && QualitySettings.shadows != ShadowQuality.Disable;
                float shadowM = (TreeShadowM > 0 ? Mathf.Min(QualitySettings.shadowDistance, TreeShadowM) : QualitySettings.shadowDistance) + 20f;
                // the batches are gathered again only when they can have changed: patches came or went, the camera moved
                // 4 m or turned 3 degrees (the view's 30 m margin covers that), for shadows 10 m (they don't depend on the
                // view). Gathering every frame was ~3 ms a frame on the bench processor.
                if (_lightTodo.Count > 0) MakeLight(_lightTodo.Dequeue());
                if (LightM != _lightMWas) { _lightMWas = LightM; _gpuDirty = true; }
                if (Mirrors != _mirrorsWas) { _mirrorsWas = Mirrors; _gpuDirty = true; }
                if (PerCamera != _perCameraWas || cam.farClipPlane != _camFarWas || MirrorM() != _mirrorMWas) { _perCameraWas = PerCamera; _gpuDirty = true; }
                bool shadowAgain = _gpuDirty || shadows != _shadowOn || shadowM != _shadowM || ProxyFromM != _proxyMWas || RealM != _realWas || (camPos - _shadowAt).sqrMagnitude > 100f;
                bool mainAgain = shadowAgain || (camPos - _mainAt).sqrMagnitude > 16f || Vector3.Angle(camFwd, _mainFwd) > 3f;
                if (mainAgain)
                {
                    GeometryUtility.CalculateFrustumPlanes(cam, _planes);
                    for (int i = 0; i < 6; i++) _planes[i].distance += ViewMarginM;
                    foreach (var p in _parts) { p.Count = 0; p.CountFar = 0; }
                    if (shadowAgain) { foreach (var bl in _blocks.Values) bl.Empty(); _proxies.Clear(); }
                    int cells = 0, trees = 0, treesView = 0;
                    _anyAll = _anyView = false;
                    // (mirrors off: only the probes' 25 m and the patches around the player kept as before)
                    // mirrors: a car mirror draws to at most the mirror distance from a spot a few metres from the player;
                    // a flat mirror (reflectionPlaneScript) from the player's mirror image, up to twice its range away
                    var gs = settingsscript.s != null ? settingsscript.s.S : null;
                    float mirrorM = gs != null && gs.BMirrors ? gs.FMirrorDrawDistance + Mathf.Max(5f, reflectionMainScript.s != null ? 2f * reflectionMainScript.s.enableReflectionRange : 0f) : 0f;
                    float others = !PerCamera ? float.MaxValue : Mirrors ? -1f : Mathf.Max(AlwaysM, mirrorM);
                    // (a patch reaching past the player's camera's far plane stays with every camera: the far camera shows its rest)
                    float camFar = cam.farClipPlane - ViewMarginM; _camFarWas = cam.farClipPlane; _mirrorMWas = MirrorM();
                    OthersM = PerCamera ? others : 0;
                    bool perTree = PerTree; float realTo = RealM + RealBandM * 0.5f + 5f;
                    foreach (var (cell, c) in _drawn)
                    {
                        var d = cell.Gpu;
                        var b = d.Bounds;
                        float dist = Mathf.Sqrt((b.ClosestPoint(camPos) - camPos).sqrMagnitude);
                        bool light = LightM > 0 && dist > LightM, lightShadow = LightM > 0 && dist > LightShadowM;
                        // shadows: every patch within the shadow distance, in view or not (a tree behind the camera can throw
                        // its shadow into the view), in 200 m blocks with their own bounds, so each shadow cascade draws only
                        // the blocks it covers (one batch for all of them drew every tree into every cascade: ~5 ms at 4K)
                        bool seen = dist <= AlwaysM || GeometryUtility.TestPlanesAABB(_planes, b);
                        bool casts = shadows && dist < shadowM, picture = casts && ProxyFromM > 0 && dist > ProxyFromM && ShadowMesh(c, cell) != null;
                        if (shadowAgain && picture)
                            _proxies.Add(cell);   // further off: its trees' pictures cast the shadow (FarForest.ShadowProxyM)
                        else if (shadowAgain && casts)
                        {
                            AddTo(_blocks, cell, d, b, lightShadow);
                        }
                        if (!seen) continue;
                        // (gathered again every 4 m: as much further than the last real tree)
                        if (perTree && dist > realTo) continue;
                        cells++;
                        if (dist > others && dist + b.size.magnitude < camFar)
                        {
                            if (!_anyView) { _anyView = true; _viewBounds = b; } else _viewBounds.Encapsulate(b);
                            foreach (var kv in d.ByPart)
                            {
                                var p = light && kv.Key.Light != null ? kv.Key.Light : kv.Key; var list = kv.Value;
                                if (perTree) { int was = p.CountFar; p.CountFar = CopyNear(list, ref p.FrameFar, was, camPos, realTo); trees += p.CountFar - was; treesView += p.CountFar - was; continue; }
                                int need = p.CountFar + list.Count;
                                if (p.FrameFar.Length < need) Array.Resize(ref p.FrameFar, Math.Max(need, p.FrameFar.Length * 2));
                                list.CopyTo(p.FrameFar, p.CountFar); p.CountFar = need;
                                trees += list.Count; treesView += list.Count;
                            }
                            continue;
                        }
                        if (!_anyAll) { _anyAll = true; _allBounds = b; } else _allBounds.Encapsulate(b);
                        foreach (var kv in d.ByPart)
                        {
                            var p = light && kv.Key.Light != null ? kv.Key.Light : kv.Key; var list = kv.Value;
                            if (perTree) { int was = p.Count; p.Count = CopyNear(list, ref p.Frame, was, camPos, realTo); trees += p.Count - was; continue; }
                            int need = p.Count + list.Count;
                            if (p.Frame.Length < need) Array.Resize(ref p.Frame, Math.Max(need, p.Frame.Length * 2));
                            list.CopyTo(p.Frame, p.Count); p.Count = need;
                            trees += list.Count;
                        }
                    }
                    GpuCells = cells; GpuTrees = trees; GpuTreesView = treesView; GpuTreesAll = trees - treesView;
                    _mainAt = camPos; _mainFwd = camFwd;
                    if (shadowAgain) { _shadowAt = camPos; _shadowOn = shadows; _shadowM = shadowM; _proxyMWas = ProxyFromM; _realWas = RealM; }
                    _gpuDirty = false;
                }
                long tSubmit = System.Diagnostics.Stopwatch.GetTimestamp();
                GpuCopyMs = GpuCopyMs * 0.95 + 0.05 * (tSubmit - tStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                int calls = 0;
                ViewCameras(cam);
                if (Ambient) AmbientNow();
                foreach (var p in _parts)
                {
                    if (SkipMain || (p.Count == 0 && p.CountFar == 0)) continue;
                    var rp = Params(p, ShadowCastingMode.Off);
                    if (p.Count > 0)
                    {
                        rp.worldBounds = PerCamera && _anyAll ? _allBounds : new Bounds(camPos, Vector3.one * 4000f);
                        for (int start = 0; start < p.Count; start += 1023) { Lit(ref rp, Math.Min(1023, p.Count - start)); Graphics.RenderMeshInstanced(rp, p.Mesh, p.Sub, p.Frame, Math.Min(1023, p.Count - start), start); calls++; }
                    }
                    if (p.CountFar > 0)
                    {
                        rp.worldBounds = _anyView ? _viewBounds : new Bounds(camPos, Vector3.one * 4000f);
                        for (int v = 0; v < Math.Max(1, _viewCams.Count); v++)
                        {
                            rp.camera = _viewCams.Count > 0 ? _viewCams[v] : null;
                            for (int start = 0; start < p.CountFar; start += 1023) { Lit(ref rp, Math.Min(1023, p.CountFar - start)); Graphics.RenderMeshInstanced(rp, p.Mesh, p.Sub, p.FrameFar, Math.Min(1023, p.CountFar - start), start); calls++; }
                        }
                    }
                }
                foreach (var bl in _blocks.Values)
                {
                    if (!bl.Used || SkipShadows) continue;
                    foreach (var kv in bl.Parts)
                    {
                        var p = kv.Key; var sp = kv.Value;
                        if (sp.Count == 0) continue;
                        var rp = Params(p, ShadowCastingMode.ShadowsOnly);
                        rp.worldBounds = bl.Bounds;
                        for (int start = 0; start < sp.Count; start += 1023) { Graphics.RenderMeshInstanced(rp, p.Mesh, p.Sub, sp.M, Math.Min(1023, sp.Count - start), start); calls++; }
                    }
                }
                var proxyMat = _proxies.Count > 0 && !SkipShadows && !SkipProxies ? ProxyMaterial() : null;
                if (proxyMat != null)
                {
                    var rp = new RenderParams(proxyMat) { shadowCastingMode = ShadowCastingMode.ShadowsOnly, receiveShadows = false, layer = 0 };
                    foreach (var cell in _proxies)
                    {
                        if (cell.Shadow == null) continue;
                        Graphics.RenderMesh(rp, cell.Shadow, 0, Matrix4x4.Translate(mainscript.UnityPosFromGlobal(cell.ShadowAnchor))); calls++;
                    }
                }
                GpuShadowProxies = _proxies.Count;
                long tEnd = System.Diagnostics.Stopwatch.GetTimestamp();
                GpuSubmitMs = GpuSubmitMs * 0.95 + 0.05 * (tEnd - tSubmit) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                GpuCalls = calls;
                double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency, total = (tEnd - tStart) * f;
                if (total > GpuWorstMs)
                {
                    GpuWorstMs = total;
                    GpuWorst = $"{{\"ms\":{total:0.0},\"colliders\":{(tColl - tStart) * f:0.0},\"made\":{_collidersTaken - madeBefore},\"gather\":{(tSubmit - tColl) * f:0.0},\"main\":{(mainAgain ? 1 : 0)},\"shadow\":{(shadowAgain ? 1 : 0)},\"submit\":{(tEnd - tSubmit) * f:0.0},\"calls\":{calls},\"drawn\":{_drawn.Count}}}";
                }
            }
            catch (Exception e) { GpuError = e.ToString(); Plugin.Once("gpu trees", e); Gpu = false; }
        }

        /// Tests (Perf.Coverage): the trees of chunk `key` of category c within near2 (squared m) of `me` that are drawn
        /// neither as objects nor by the graphics card: a chunk not taken in yet counts all of them (in GPU mode a tree
        /// has no object, so the object count alone called every near tree missing).
        internal static int MissingNear(objGenScript.categoryClass c, Vector3d key, objGenScript.chunkClass ch, Vector3d me, double near2)
        {
            List<Cell> cells = null;
            if (_cells.TryGetValue(c, out var d)) d.TryGetValue(key, out cells);
            int n = 0;
            if (cells == null)
            {
                foreach (var o in ch.objs.Values)
                {
                    if (!o.place) break;
                    double dx = o.gpos.x - me.x, dz = o.gpos.z - me.z;
                    if (dx * dx + dz * dz < near2 && ReferenceEquals(o.obj, null)) n++;
                }
                return n;
            }
            foreach (var cell in cells)
            {
                if (cell.InGpu) continue;
                foreach (var o in cell.Objs)
                {
                    double dx = o.gpos.x - me.x, dz = o.gpos.z - me.z;
                    if (dx * dx + dz * dz < near2 && ReferenceEquals(o.obj, null)) n++;
                }
            }
            return n;
        }

        /// Size (m) of the shadow blocks: smaller = each cascade draws fewer trees (graphics card), more batches (processor).
        public static double BlockM = 200;
        static double _blockMWas = 200;
        sealed class ShadowPart { public Matrix4x4[] M = new Matrix4x4[128]; public int Count; }
        sealed class Block
        {
            public bool Used; public Bounds Bounds; public readonly Dictionary<Part, ShadowPart> Parts = new Dictionary<Part, ShadowPart>();
            public void Empty() { Used = false; foreach (var sp in Parts.Values) sp.Count = 0; }
        }

        /// A patch's trees into its block, their lighter models if asked for.
        static void AddTo(Dictionary<long, Block> blocks, Cell cell, CellDraw d, Bounds b, bool light)
        {
            long key = ((long)Math.Floor(cell.Centre.x / BlockM) << 32) ^ (long)(uint)(int)Math.Floor(cell.Centre.z / BlockM);
            if (!blocks.TryGetValue(key, out var bl)) blocks[key] = bl = new Block();
            if (!bl.Used) { bl.Used = true; bl.Bounds = b; } else bl.Bounds.Encapsulate(b);
            foreach (var kv in d.ByPart)
            {
                var part = light && kv.Key.Light != null ? kv.Key.Light : kv.Key;
                if (!bl.Parts.TryGetValue(part, out var sp)) bl.Parts[part] = sp = new ShadowPart();
                int need = sp.Count + kv.Value.Count;
                if (sp.M.Length < need) Array.Resize(ref sp.M, Math.Max(need, sp.M.Length * 2));
                kv.Value.CopyTo(sp.M, sp.Count); sp.Count = need;
            }
        }
        static readonly Dictionary<long, Block> _blocks = new Dictionary<long, Block>();
        /// The patches whose shadows come from their pictures this frame (ShadowProxyM), and how many.
        static readonly List<Cell> _proxies = new List<Cell>();
        static float _proxyMWas;
        public static int GpuShadowProxies;

        /// Each camera draws only the trees it can show (2026-12-15). Unity culls a batch as a whole by its bounds, not
        /// tree by tree, and the batch went to every camera with bounds of 4 km: the far camera (it starts at 200 m,
        /// beyond every full tree), each mirror (5 a frame) and each reflection probe face worked through the whole
        /// forest in view of the player, to show none or a few of its trees. Now two batches a part:
        /// - the patches within OthersM of the player (those every other camera can reach: mirrors end at the game's
        ///   mirror distance, probes at 25 m), to every camera, with the bounds of just those patches (so the far
        ///   camera's near plane drops it);
        /// - the patches further off in the player's view, to the cameras that show the world on the screen from close
        ///   up (the player's, and any other such: a cinematic or replay camera), not to the far camera, the mirrors,
        ///   the probes or other cameras drawing into a picture.
        /// The player's camera draws the same trees as before; a mirror or probe draws the ones it drew before that it
        /// could show. Off: one batch for every camera, as before.
        public static bool PerCamera = true;
        /// Tests: how far "close to the player" reaches now (m), and the instances in each batch.
        public static float OthersM; public static int GpuTreesAll, GpuTreesView;
        static Bounds _allBounds, _viewBounds; static bool _anyAll, _anyView, _perCameraWas = true;
        static float _camFarWas, _mirrorMWas;
        static readonly Camera[] _camBuf = new Camera[32];
        static readonly List<Camera> _viewCams = new List<Camera>(4);
        public static int GpuViewCams;

        static float MirrorM()
        {
            var gs = settingsscript.s != null ? settingsscript.s.S : null;
            return gs != null && gs.BMirrors ? gs.FMirrorDrawDistance : 0f;
        }

        /// The cameras the far batch goes to: the player's, and every other enabled camera that draws the world's
        /// Default layer to the screen from close up (near plane under 50 m: the game's far camera starts at 200 m).
        static void ViewCameras(Camera cam)
        {
            _viewCams.Clear();
            int n = Camera.GetAllCameras(_camBuf);
            for (int i = 0; i < n; i++)
            {
                var c = _camBuf[i]; _camBuf[i] = null;
                if (c == null) continue;
                if (c == cam || (c.targetTexture == null && c.nearClipPlane < 50f && (c.cullingMask & 1) != 0 && c.cameraType == CameraType.Game)) _viewCams.Add(c);
            }
            if (_viewCams.Count == 0 && cam != null) _viewCams.Add(cam);
            GpuViewCams = _viewCams.Count;
        }

        /// Tests: the names of the cameras the far batch goes to.
        public static string ViewCamNames()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var c in _viewCams) if (c != null) sb.Append(c.name).Append(" near ").Append(c.nearClipPlane).Append(" far ").Append(c.farClipPlane).Append("; ");
            return sb.ToString();
        }

        static RenderParams Params(Part p, ShadowCastingMode cast) => new RenderParams(p.Mat)
        {
            layer = p.Layer,
            receiveShadows = p.Receive,
            shadowCastingMode = cast,
            // asking for probes on instanced draws made every tree black on an AMD card (7800 XT); Off leaves a batch without
            // the scene's ambient light (an object gets it either way): Lit() hands it over for the draws that are seen
            lightProbeUsage = LightProbeUsage.Off,
            reflectionProbeUsage = ReflectionProbeUsage.Off,
        };

        // The ambient light for batches. The Standard shader's instanced variants read it per instance, from arrays the
        // caller has to fill. (The sun needs Biomes/TreeBatch: see there.) The game has one ambient light for the whole
        // world, so every instance gets the same; in a few array sizes, as a draw uploads its whole array.
        static readonly int[] LitSizes = { 32, 128, 512, 1023 };
        static readonly MaterialPropertyBlock[] _lit = new MaterialPropertyBlock[LitSizes.Length];
        static SphericalHarmonicsL2 _litFor;
        /// Tests: off draws the batches without ambient light, as before.
        public static bool Ambient = true;
        public static int GpuLitMade;

        /// Once a frame before drawing: the arrays made again when the ambient light changed (the time of day, a storm).
        static void AmbientNow()
        {
            var now = RenderSettings.ambientProbe;
            bool same = _lit[0] != null;
            for (int c = 0; same && c < 3; c++) for (int k = 0; k < 9; k++) if (Mathf.Abs(now[c, k] - _litFor[c, k]) > 0.002f) { same = false; break; }
            if (same) return;
            _litFor = now; GpuLitMade++;
            for (int i = 0; i < LitSizes.Length; i++)
            {
                var block = _lit[i] ??= new MaterialPropertyBlock(); var sh = new SphericalHarmonicsL2[LitSizes[i]]; var open = new Vector4[LitSizes[i]];
                for (int k = 0; k < sh.Length; k++) { sh[k] = now; open[k] = Vector4.one; }
                block.CopySHCoefficientArraysFrom(sh); block.CopyProbeOcclusionArrayFrom(open);
            }
        }

        static void Lit(ref RenderParams rp, int count)
        {
            if (!Ambient) return;
            int i = 0; while (i < LitSizes.Length - 1 && LitSizes[i] < count) i++;
            rp.lightProbeUsage = LightProbeUsage.CustomProvided; rp.matProps = _lit[i];
        }

        public static string GpuStats => $"{{\"on\":{(Gpu ? "true" : "false")},\"patches\":{_drawn.Count},\"drawnPatches\":{GpuCells},\"instances\":{GpuTrees},\"calls\":{GpuCalls},\"colliders\":{GpuColliders},\"pooledColliders\":{_colliderPool.Count},\"parts\":{_parts.Count},\"copyMs\":{GpuCopyMs:0.00},\"submitMs\":{GpuSubmitMs:0.00},\"error\":\"{GpuError.Split('\n')[0].Replace("\"", "'")}\"}}";
    }
}
