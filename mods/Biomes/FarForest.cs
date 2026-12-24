using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace Biomes
{
    /// The far forest: Biomes trees beyond `NearM` are not game objects. The game's scenery spawner (objGenScript)
    /// still decides every tree (where, which, turned and scaled how) and keeps them in its chunks; for Biomes'
    /// tree categories its place/remove step is ours: a chunk near the player gets its trees as objects as before, a
    /// chunk farther away gets one mesh of picture cards for all its trees (Impostors), in one material for every tree
    /// kind (the pictures packed into one texture).
    ///
    /// Why (2026-12-08, the bench: i5-3470 + GTX 1080 Ti): the frame time went into the number of tree objects, not
    /// their triangles: winter forest 45 fps with ~5000 trees in range, 108 with them hidden; cards on each tree object
    /// (a LOD) gave only 45 -> 48. The processor was the limit (GPU ~40 %).
    [HarmonyPatch]
    public static partial class FarForest
    {
        public static float NearM = 150f;
        public static bool On = true;
        public static int Cards, Builds;
        public static string PoolStats => $"{{\"pooled\":{PoolSize()},\"made\":{Made},\"reused\":{Reused},\"toPool\":{Pooled},\"destroyed\":{Released},\"tracked\":{_modelOf.Count}}}";

        /// Patches drawn as cards now (diagnostics).
        public static int Chunks { get { int n = 0; foreach (var d in _cells.Values) foreach (var l in d.Values) foreach (var cell in l) if (cell.Shown) n++; return n; } }
        public static string LastError = "";

        public const double CellM = 50;

        /// A 50 m square of one category's chunk: its trees are objects (near) or one card mesh (far).
        class Cell
        {
            public readonly List<objGenScript.objClass> Objs = new List<objGenScript.objClass>();
            public Vector3d Centre, Anchor;   // Anchor: where its card mesh stands (global)
            public GameObject Mesh;
            public MeshRenderer R;
            public float Cut = Hidden, LastT = -1;   // its cards' alpha cutoff now: Hidden = none drawn, Shown = all
            public int Placed;        // how many of its trees stand as objects
            public bool Near, Needed;
            public CellDraw Gpu; public bool InGpu;   // GPU trees: its trees as matrices, and whether it is drawn
            public Mesh Shadow; public Vector3d ShadowAnchor;   // GPU trees: its trees' crossed pictures as one mesh, for their shadows further off (ShadowProxyM)
            public Square Square; public bool InSquare;   // drawn with its neighbours as one mesh (FarForest.Blocks): the square it is in, and whether that is what draws it
            public bool Shown;        // its card mesh switched on (tracked here: asking Unity each frame for every patch cost more than the work)
        }

        // the cards fade (Impostors.Dither: covered pixels have alpha 0.6-1): cutoff from Hidden to Shown and back over FadeS
        const float Hidden = 1.01f, Shown = 0.4f;
        public static float FadeS = 0.6f;   // Settings: PictureFade (0: at once)
        static MaterialPropertyBlock _mpb;

        // per category, per chunk of the spawner: its cells
        static readonly Dictionary<objGenScript.categoryClass, Dictionary<Vector3d, List<Cell>>> _cells = new Dictionary<objGenScript.categoryClass, Dictionary<Vector3d, List<Cell>>>();
        /// The spawner's chunk each key's cells were made from: the game can drop a chunk and make it again (new records)
        /// between two runs here (a teleport, a fast load); the cells of the old one then kept standing, never removed.
        static readonly Dictionary<objGenScript.categoryClass, Dictionary<Vector3d, objGenScript.chunkClass>> _from = new Dictionary<objGenScript.categoryClass, Dictionary<Vector3d, objGenScript.chunkClass>>();
        public static int Stale, Remade;
        static long _syncSeen = -1;
        static float _nextCheck;
        static readonly HashSet<objGenScript.categoryClass> _checkCats = new HashSet<objGenScript.categoryClass>();
        static System.Reflection.FieldInfo _syncField; static bool _syncLooked;

        /// How many chunks RevaMP's SceneryTileSync has made again (0 without it).
        static long TileSyncRuns()
        {
            if (!_syncLooked) { _syncLooked = true; var t = AccessTools.TypeByName("TLDRevamp.Fixes.SceneryTileSync"); _syncField = t != null ? AccessTools.Field(t, "ChunksRegenerated") : null; }
            try { return _syncField != null ? (long)_syncField.GetValue(null) : 0; } catch { return 0; }
        }

        /// Diagnostics: whether these objects are a cell's here (and its chunk still the spawner's, and the record still
        /// in that chunk).
        public static string Whose(HashSet<GameObject> objs)
        {
            int inCells = 0, chunkGone = 0, recordGone = 0, chunkSwapped = 0;
            foreach (var kv in _cells)
                foreach (var kc in kv.Value)
                    foreach (var cell in kc.Value)
                        foreach (var o in cell.Objs)
                            if (o.obj != null && objs.Contains(o.obj))
                            {
                                inCells++;
                                if (!kv.Key.generatedChunks.TryGetValue(kc.Key, out var ch)) chunkGone++;
                                else
                                {
                                    if (_from.TryGetValue(kv.Key, out var f) && f.TryGetValue(kc.Key, out var was) && !ReferenceEquals(was, ch)) chunkSwapped++;
                                    if (!ch.objs.TryGetValue(o.gposID, out var rec) || !ReferenceEquals(rec, o)) recordGone++;
                                }
                            }
            return $"in far forest cells {inCells} (chunk gone {chunkGone}, chunk swapped {chunkSwapped}, record not the chunk's {recordGone})";
        }
        static Material _atlasMat;
        static readonly Dictionary<GameObject, Rect> _rects = new Dictionary<GameObject, Rect>();
        static int _buildsThisFrame, _frame;
        static bool _atlasFailed;   // no pictures to pack: far trees stay objects, as without the far forest

        /// Ours: Biomes' trees (near objects, far cards). Its logs and rocks are few and solid: the game's own
        /// place/remove keeps them as objects.
        static bool Ours(objGenScript.categoryClass c)
        {
            if (!On || !WorldChoice.Active || c.name == null || !c.name.StartsWith("Biomes")) return false;
            return !Scenery.KindOf(c.name, out var k) || !TreeMaker.IsUnder(k);
        }

        [HarmonyPatch(typeof(objGenScript.categoryClass), nameof(objGenScript.categoryClass.UpdPlaceRemove))]
        [HarmonyPrefix]
        private static bool PlaceRemove(objGenScript.categoryClass __instance, bool _moreFrame)
        {
            if (!Ours(__instance)) return true;
            try { Run(__instance, _moreFrame); }
            catch (Exception e) { LastError = e.Message; Plugin.Once("far forest", e); On = false; Reset(); return true; }
            return false;
        }

        // ------------------------------------------------------------------ per-frame budget, pools

        /// Main-thread time per frame for placing and removing trees and building card meshes, all tree kinds together
        /// (ms). The game's own rule was 3 placed and 4 removed per kind per frame however long they took: at Ultra a
        /// forest needs thousands near the player, so they came late, and each instantiate of a leafy tree cost a lot.
        public static float BudgetMs = 1.5f;
        /// More when the trees near the player fall behind (fast driving or flying): up to this much on top, growing with
        /// the number of near patches still waiting for trees (at 60 m/s on the bench ~5400 near trees were missing
        /// with the game's rule, ~350 with 1.5 ms). Off (0) until measured on a quiet bench; 2.5 is the candidate.
        public static float BudgetExtraMs = 0f;
        static int _behindNow, _behind;
        static float _budget = 1.5f;
        /// Trees made, returned to a pool, taken from it, card meshes built (counters for the probes).
        public static long Made, Pooled, Reused, Released;
        /// Tests: the pool on, and how many switched-off trees it keeps at most.
        public static bool PoolOn = true;
        public static int PoolMax = 4000;
        /// A model not taken from the pool for this long (s) has its waiting trees destroyed, a few a frame: a forest's
        /// trees no longer wait in a winter forest (thousands of switched-off objects slowed the game, 2026-12-14).
        public static float PoolIdleS = 20f;
        static readonly Dictionary<GameObject, float> _lastTaken = new Dictionary<GameObject, float>();
        static readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        static long _frameStart;
        static int _budgetFrame = -1;
        static float _now;
        static bool _checkedThisFrame;

        // ------------------------------------------------------------------ the floating origin

        static Vector3d _origin = new Vector3d(double.NaN, 0, 0);
        public static int Shifts;

        /// The game shifts its world (every 4.5 km) in mainscript.VisszaRakas: Biomes' trees and cards follow at once.
        [HarmonyPatch(typeof(mainscript), nameof(mainscript.VisszaRakas))]
        [HarmonyPostfix]
        static void AfterShift() { try { FollowOrigin(); } catch (Exception e) { Plugin.Once("far forest origin", e); } }

        static void FollowOrigin()
        {
            if (mainscript.s == null) return;
            var now = mainscript.s.visszarakva;
            if (now.x == _origin.x && now.y == _origin.y && now.z == _origin.z) return;
            bool first = double.IsNaN(_origin.x);
            _origin = now;
            if (first) return;
            Shifts++;
            GpuShift(); BlocksReposition();
            // every tree of Biomes' tree kinds standing (also when the game places them: far pictures off), and the cards
            foreach (var kv in _cells)
                foreach (var cells in kv.Value.Values)
                    foreach (var cell in cells)
                        if (!(cell.Mesh is null) && cell.Mesh != null) cell.Mesh.transform.position = mainscript.UnityPosFromGlobal(cell.Anchor);
            foreach (var gen in UnityEngine.Object.FindObjectsOfType<objGenScript>())
                foreach (var c in gen.categories)
                {
                    if (c?.name == null || !c.name.StartsWith("Biomes")) continue;
                    foreach (var ch in c.generatedChunks.Values)
                        foreach (var o in ch.objs.Values)
                        {
                            var go = o.obj;
                            if (go is null || go == null || go.GetComponent<visszarako>() != null) continue;   // logs and rocks: the game moves them
                            go.transform.position = mainscript.UnityPosFromGlobal(o.gpos);
                        }
                }
        }

        /// Tests: how far Biomes' standing trees and card meshes are from where their global positions put them now (m).
        public static string CheckPositions()
        {
            double worst = 0; int trees = 0, cards = 0;
            foreach (var gen in UnityEngine.Object.FindObjectsOfType<objGenScript>())
                foreach (var c in gen.categories)
                {
                    if (c?.name == null || !c.name.StartsWith("Biomes")) continue;
                    foreach (var ch in c.generatedChunks.Values)
                        foreach (var o in ch.objs.Values)
                            if (o.obj != null && o.obj.activeInHierarchy) { trees++; worst = Math.Max(worst, (o.obj.transform.position - mainscript.UnityPosFromGlobal(o.gpos)).magnitude); }
                }
            foreach (var kv in _cells) foreach (var cells in kv.Value.Values) foreach (var cell in cells)
                if (cell.Mesh != null) { cards++; worst = Math.Max(worst, (cell.Mesh.transform.position - mainscript.UnityPosFromGlobal(cell.Anchor)).magnitude); }
            return $"{{\"trees\":{trees},\"cards\":{cards},\"worstM\":{worst.ToString(System.Globalization.CultureInfo.InvariantCulture)},\"shifts\":{Shifts},\"gameList\":{(mainscript.s != null ? mainscript.s.visszarakni.Count : -1)}}}";
        }

        static void FrameBegin()
        {
            int frame = Time.frameCount;
            if (_budgetFrame == frame) return;
            _budgetFrame = frame;
            _now = Time.time;   // read once a frame: every far patch fades by it (a native call per patch was a measurable share)
            if (Billboards) SetShade();
            FollowOrigin();   // (an origin set some other way than the game's shift)
            BlocksTick();
            _behind = _behindNow; _behindNow = 0;
            _budget = BudgetMs + Mathf.Clamp((_behind - 10) / 20f, 0f, BudgetExtraMs);
            Trim();
            _frameStart = _clock.ElapsedTicks;
            _buildsThisFrame = 0;
            _checkedThisFrame = false;
        }

        /// Time left this frame (at least one piece of work always happens, so nothing waits forever).
        static bool Spent(int doneThisCall) => doneThisCall > 0 && (_clock.ElapsedTicks - _frameStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency > _budget;

        /// Trees no longer needed wait here, switched off, for the next tree of the same model: switching one on and
        /// moving it costs a fraction of making it again (and of destroying the old one).
        static readonly Dictionary<GameObject, Stack<GameObject>> _pool = new Dictionary<GameObject, Stack<GameObject>>();
        static readonly Dictionary<GameObject, GameObject> _modelOf = new Dictionary<GameObject, GameObject>();

        static GameObject Take(objGenScript.categoryClass c, objGenScript.objClass o)
        {
            var prefab = c.prefabs[o.prefabIndex].prefab;
            var pos = mainscript.UnityPosFromGlobal(o.gpos);
            var rot = Quaternion.Euler(o.rot);
            _lastTaken[prefab] = _now;
            if (_pool.TryGetValue(prefab, out var stack))
                while (stack.Count > 0)
                {
                    var go = stack.Pop();
                    if (go == null) continue;
                    go.transform.SetPositionAndRotation(pos, rot);
                    go.transform.localScale = prefab.transform.localScale * o.scale;
                    go.SetActive(true);
                    Reused++;
                    return go;
                }
            var made = UnityEngine.Object.Instantiate(prefab, pos, rot, c.script.parent);
            made.transform.localScale *= o.scale;
            _modelOf[made] = prefab;
            Made++;
            return made;
        }

        static void Release(objGenScript.objClass o)
        {
            var go = o.obj;
            o.obj = null; o.placed = false;
            Perf.Destroyed++;
            if (go == null) return;
            if (!PoolOn || !_modelOf.TryGetValue(go, out var prefab) || _pool.Count > 0 && PoolSize() > PoolMax) { _modelOf.Remove(go); UnityEngine.Object.Destroy(go); Released++; return; }
            go.SetActive(false);
            if (!_pool.TryGetValue(prefab, out var stack)) _pool[prefab] = stack = new Stack<GameObject>();
            if (!_lastTaken.ContainsKey(prefab)) _lastTaken[prefab] = _now;
            stack.Push(go);
            Pooled++;
        }

        static readonly List<GameObject> _idle = new List<GameObject>();

        /// Up to 4 waiting trees a frame destroyed from the pools of models not taken for PoolIdleS.
        static void Trim()
        {
            if (_pool.Count == 0) return;
            int left = 4;
            _idle.Clear();
            foreach (var kv in _pool) if (kv.Value.Count > 0 && (!_lastTaken.TryGetValue(kv.Key, out var t) || _now - t > PoolIdleS)) _idle.Add(kv.Key);
            foreach (var prefab in _idle)
            {
                var st = _pool[prefab];
                while (st.Count > 0 && left > 0) { var go = st.Pop(); if (!(go is null)) { _modelOf.Remove(go); UnityEngine.Object.Destroy(go); Released++; } left--; }
                if (left == 0) break;
            }
            _poolSizeFrame = -1;
        }

        static int _poolSize, _poolSizeFrame = -1;
        static int PoolSize()
        {
            if (_poolSizeFrame == Time.frameCount) return _poolSize;
            _poolSizeFrame = Time.frameCount; _poolSize = 0;
            foreach (var st in _pool.Values) _poolSize += st.Count;
            return _poolSize;
        }

        /// A tree that may be someone else's (the game's own destroy, RevaMP's merge) or a pooled one of ours: gone for good.
        static void Kill(objGenScript.objClass o)
        {
            if (o.obj != null) { _modelOf.Remove(o.obj); UnityEngine.Object.Destroy(o.obj); }
            o.obj = null; o.placed = false;
        }

        static readonly List<(Cell cell, double d2)> _work = new List<(Cell, double)>();

        static void Run(objGenScript.categoryClass c, bool moreFrame)
        {
            var script = c.script;
            FrameBegin();
            if (!_cells.TryGetValue(c, out var chunks)) _cells[c] = chunks = new Dictionary<Vector3d, List<Cell>>();
            var me = script.mapSetting.GetFirstGenAround();
            int done = 0;
            double reach = NearNow + CellM * 0.71, leave = reach + 15;   // a patch turns back into cards a little further out than it turned into trees
            if (!_from.TryGetValue(c, out var from)) _from[c] = from = new Dictionary<Vector3d, objGenScript.chunkClass>();
            // A chunk's records replaced in place: RevaMP's SceneryTileSync makes a chunk again when a road (or a building)
            // arrives after it was made, removing what may no longer stand there and adding what may. Cells split before
            // kept the old records: their trees went up on the road (23-26 near the player after a teleport, 41 and 116 km,
            // seed 12345, 2026-12-14), and the new records never came. Checked when a chunk was made again, and every 2 s
            // anyway; one tree kind per frame (all of them in one frame was a hitch every 2 s).
            long changes = TileSyncRuns() + TreeGen.Changes;
            if (changes != _syncSeen || _now >= _nextCheck)
            {
                _syncSeen = changes; _nextCheck = _now + 2f;
                foreach (var cat in _cells.Keys) _checkCats.Add(cat);
            }
            if (!_checkedThisFrame && _checkCats.Remove(c))
            {
                _checkedThisFrame = true;
                List<Vector3d> changed = null;
                foreach (var kc in chunks)
                {
                    if (!c.generatedChunks.TryGetValue(kc.Key, out var ch)) continue;
                    int n = 0; bool same = true;
                    foreach (var cell in kc.Value)
                    {
                        int have = 0;
                        foreach (var o in cell.Objs)
                        {
                            n++;
                            if (!ch.objs.TryGetValue(o.gposID, out var rec) || !ReferenceEquals(rec, o)) { same = false; break; }
                            if (o.obj != null) have++;
                        }
                        if (!same) break;
                        cell.Placed = have;   // a tree destroyed by someone else is placed again
                    }
                    if (!same || n != ch.objs.Count) (changed ??= new List<Vector3d>()).Add(kc.Key);
                }
                if (changed != null)
                    foreach (var k in changed)
                    {
                        var ch = c.generatedChunks[k];
                        foreach (var cell in chunks[k])
                        {
                            foreach (var o in cell.Objs)
                                if (o.obj != null && (!ch.objs.TryGetValue(o.gposID, out var rec) || !ReferenceEquals(rec, o))) Kill(o);
                            DropMesh(cell); GpuRemove(cell);
                        }
                        chunks.Remove(k); from.Remove(k);
                        Remade++;
                    }
            }
            // chunks the spawner dropped, or dropped and made again (a new chunk under the same key): their cards and any
            // trees of theirs still standing go. Trees of an old chunk, made before the road there was known, stood on the
            // road, untracked by the spawner (2026-12-14: 23-26 on the road near the player after a teleport).
            List<Vector3d> gone = null;
            foreach (var k in chunks.Keys)
                if (!c.generatedChunks.TryGetValue(k, out var now) || (from.TryGetValue(k, out var was) && !ReferenceEquals(was, now))) (gone ??= new List<Vector3d>()).Add(k);
            if (gone != null)
                foreach (var k in gone)
                {
                    if (c.generatedChunks.ContainsKey(k)) Stale++;
                    foreach (var cell in chunks[k])
                    {
                        foreach (var o in cell.Objs) if (o.obj != null) Release(o);
                        DropMesh(cell); GpuRemove(cell);
                    }
                    chunks.Remove(k); from.Remove(k);
                }

            // what each patch needs now; the work nearest the player first, within the frame's budget. Every patch of every
            // kind is looked at only when the player moved 4 m, every 0.25 s, or when chunks changed (each frame it was
            // ~4 ms a frame at 120 km/h on the bench processor); in between only the patches still fading, and the work
            // found by the last look (each item checks its patch again when it runs).
            if (!_scans.TryGetValue(c, out var scan)) _scans[c] = scan = new Scan();
            int generated = 0; foreach (var kv in c.generatedChunks) if (kv.Value.generated) generated++;
            double mvx = me.x - scan.At.x, mvz = me.z - scan.At.z;
            bool full = scan.Gpu != Gpu || scan.Near != NearNow || scan.Generated != generated || scan.Chunks != chunks.Count || gone != null ||
                        mvx * mvx + mvz * mvz > 16 || _now - scan.T > 0.25f || _now < scan.T;
            _work.Clear();
            if (full)
            {
                scan.At = me; scan.T = _now; scan.Gpu = Gpu; scan.Near = NearNow; scan.Generated = generated;
                scan.Fading.Clear();
                foreach (var kv in c.generatedChunks)
                {
                    var chunk = kv.Value;
                    if (!chunk.generated) continue;
                    if (!chunks.TryGetValue(kv.Key, out var cells)) { chunks[kv.Key] = cells = Split(kv.Key, chunk); from[kv.Key] = chunk; }
                    bool needed = false;
                    foreach (var o in chunk.objs.Values) { needed = o.place; break; }   // the spawner sets all of a chunk's at once
                    foreach (var cell in cells)
                    {
                        double dx = cell.Centre.x - me.x, dz = cell.Centre.z - me.z, d2 = dx * dx + dz * dz;
                        cell.Needed = needed;
                        cell.Near = needed && d2 < (cell.Near ? leave * leave : reach * reach);
                        Look(c, cell, d2, scan);
                    }
                }
                scan.Chunks = chunks.Count;
                scan.Work.Clear(); scan.Work.AddRange(_work);
            }
            else
            {
                for (int i = scan.Fading.Count - 1; i >= 0; i--)
                {
                    var (cell, d2) = scan.Fading[i];
                    scan.Fading.RemoveAt(i);
                    Look(c, cell, d2, scan);
                }
                _work.AddRange(scan.Work);
            }
            long tw = Perf.Start();
            if (_work.Count > 1) _work.Sort((a, b) => a.d2.CompareTo(b.d2));
            foreach (var (cell, _) in _work)
            {
                if (Spent(done)) break;
                if (cell.Near && Gpu)
                {
                    if (!cell.InGpu) { GpuAdd(c, cell); done += 1 + cell.Objs.Count / 50; }
                    foreach (var o in cell.Objs) { if (o.obj == null) continue; if (Spent(done)) break; Release(o); cell.Placed--; done++; }
                    if (cell.Placed < 0) cell.Placed = 0;
                    if (PerTree && cell.Mesh is null && cell.Objs.Count > 0 && _buildsThisFrame < 12) { MakeCards(c, cell); done++; }
                }
                else if (cell.Near)
                {
                    // the trees come within the budget: the cards stay until all of them stand, then fade out over them
                    // (2026-12-08: swapping a patch in one frame, and the patch blinking out while its trees came, were
                    // "heavy pop" in the drive video)
                    foreach (var o in cell.Objs)
                    {
                        if (o.obj != null) continue;
                        if (Spent(done)) break;
                        o.obj = Take(c, o);
                        o.placed = true;
                        cell.Placed++; done++; Perf.Instantiated++;
                    }
                }
                else if (!cell.Needed)
                {
                    // the chunk is going: its trees and cards go
                    foreach (var o in cell.Objs) { if (o.obj == null) continue; if (Spent(done)) break; Release(o); cell.Placed--; done++; }
                    if (cell.Placed <= 0) { cell.Placed = 0; DropMesh(cell); }
                }
                else if (cell.Mesh is null)
                {
                    if (_buildsThisFrame >= 12) continue;
                    MakeCards(c, cell); done++;
                }
                else
                {
                    foreach (var o in cell.Objs) { if (o.obj == null) continue; if (Spent(done)) break; Release(o); cell.Placed--; done++; }
                    if (cell.Placed < 0) cell.Placed = 0;
                }
            }
            Perf.Add(Perf.Part.ForestWork, tw);
        }

        sealed class Scan
        {
            public Vector3d At = new Vector3d(double.NaN, 0, 0);
            public float T = -1, Near = -1; public bool Gpu; public int Generated = -1, Chunks = -1;
            public readonly List<(Cell cell, double d2)> Work = new List<(Cell, double)>();
            public readonly List<(Cell cell, double d2)> Fading = new List<(Cell, double)>();
        }
        static readonly Dictionary<objGenScript.categoryClass, Scan> _scans = new Dictionary<objGenScript.categoryClass, Scan>();

        /// The far trees' pictures are drawn once (2026-12-15). The game draws the land with two cameras, a far one from
        /// 200 m out and the player's near one to ~500-810 m (TLD Revamp's detailed terrain distance), and the pictures
        /// (150 m to the tree draw distance) stood on the Default layer both draw: every patch between 200 m and the
        /// near camera's end was drawn twice, the second over the first. A patch wholly inside the near camera's reach
        /// goes on a layer only that camera (and the mirrors) draws; one beyond it stays on Default for the far camera.
        public static bool CardsOnce = true;
        public static int CardsNearLayer = 1;   // TransparentFX: in the near camera's and the mirrors' masks, not in the far camera's
        static float _nearFar = 500f; static int _nearFarFrame = -1;

        /// Tests: the patches showing their pictures, and how many of them only the near camera draws.
        public static string CardStats()
        {
            int shown = 0, near = 0;
            foreach (var chunks in _cells.Values) foreach (var list in chunks.Values) foreach (var cell in list)
                if (cell.Shown && !(cell.Mesh is null)) { shown++; if (cell.Mesh.layer == CardsNearLayer) near++; }
            return shown + " shown, " + near + " near-camera only, near camera's far " + _nearFar;
        }

        static void LookAtCamera()
        {
            if (Time.frameCount == _nearFarFrame) return;
            _nearFarFrame = Time.frameCount;
            var cam = mainscript.s != null && mainscript.s.player != null ? mainscript.s.player.Cam : null;
            _nearFar = cam != null ? cam.farClipPlane : 0f;
        }

        static void CardLayer(Cell cell, double d2)
        {
            LookAtCamera();
            // (the patch's far corner, the trees' reach beyond their feet, and a margin for the camera standing off the player)
            int layer = CardsOnce && Math.Sqrt(d2) + CellM * 0.71 + 35 < _nearFar ? CardsNearLayer : 0;
            if (cell.Mesh.layer != layer) cell.Mesh.layer = layer;
        }

        /// One patch: its cards' fade a step on, and the work it needs into _work (cell.Near and cell.Needed already set).
        static void Look(objGenScript.categoryClass c, Cell cell, double d2, Scan scan)
        {
            if (!Gpu && cell.InGpu) GpuRemove(cell);   // GPU trees switched off: objects again
            if (cell.Square != null && (cell.Near && !PerTree || !cell.Needed)) Leave(cell);
            if (cell.Near)
            {
                if (Gpu)
                {
                    // GPU trees: the patch's matrices (all at once), then its cards fade out over them; objects
                    // left from before the switch go
                    if (!cell.InGpu || cell.Placed > 0) { _work.Add((cell, d2)); _behindNow++; }
                    // tree by tree (FarForest.Views): the pictures stay, each hides where its tree stands
                    else if (PerTree)
                    {
                        if (cell.Mesh is null) { if (cell.Objs.Count > 0 && !_atlasFailed) _work.Add((cell, d2)); return; }
                        if (!cell.Shown) { cell.Mesh.SetActive(true); cell.Shown = true; }
                        if (!cell.InSquare) CardLayer(cell, d2);
                        if (!FadeTo(cell, Shown)) scan.Fading.Add((cell, d2)); else Join(cell, d2);
                    }
                    else if (cell.Shown) { if (!FadeTo(cell, Hidden)) scan.Fading.Add((cell, d2)); }
                }
                else if (cell.Placed < cell.Objs.Count) { _work.Add((cell, d2)); _behindNow++; }
                else if (cell.Shown) { if (!FadeTo(cell, Hidden)) scan.Fading.Add((cell, d2)); }   // all trees stand: the cards fade out over them
            }
            else if (!cell.Needed) { GpuRemove(cell); if (cell.Placed > 0 || !(cell.Mesh is null)) _work.Add((cell, d2)); }
            else if (cell.Mesh is null) { if (cell.Objs.Count > 0 && !_atlasFailed) _work.Add((cell, d2)); }
            else
            {
                if (!cell.Shown) { cell.Mesh.SetActive(true); cell.Shown = true; }
                if (!cell.InSquare) CardLayer(cell, d2);
                // far: the cards fade in (also a patch first appearing at the edge of the forest), and only then
                // do the tree objects go; without cards (no pictures) the trees stay objects
                if (FadeTo(cell, Shown)) { GpuRemove(cell); if (cell.Placed > 0) _work.Add((cell, d2)); else Join(cell, d2); }
                else scan.Fading.Add((cell, d2));
            }
        }

        /// GPU trees: a patch's shadow from its trees' pictures (2026-12-15). Every tree went into the shadow maps with
        /// its full mesh, out to the shadow distance and into up to four cascades: half of all triangles drawn over a
        /// forest (12.4 of 25.3 million in the bench's air view) for shadows whose far cascades hold a few
        /// centimetres a texel. Beyond ShadowProxyM a patch casts its shadow from one mesh of two crossed pictures a
        /// tree (8 triangles a tree, the far pictures' atlas, alpha-tested) and its trees' own meshes cast none.
        /// 0: off, every tree casts its own shadow. Players: Settings Trees.PictureShadows (PictureShadowsM when on).
        public static float ShadowProxyM = 0f;
        public const float PictureShadowsM = 30f;
        /// How much of a picture casts the shadow: its alpha cutoff. The pictures' covered pixels have alpha 0.6-1
        /// in a fine pattern (Impostors.Dither), so 0.4 casts the whole outline (darker than the tree's own leaves,
        /// which let light through) and 0.8 about half of it.
        public static float ShadowProxyCut = 0.8f;
        /// The flat crown piece's half-width as a share of the tree's (0: none). Changing it takes effect on patches
        /// whose shadow mesh is made afterwards (tests: set ShadowProxyM to 0 and back after GpuReset).
        public static float ShadowProxyCrown = 0.85f;
        static Material _proxyMat;
        static Material ProxyMaterial()
        {
            if (_atlasMat == null) return null;
            if (_proxyMat == null || _proxyMat.mainTexture != _atlasMat.mainTexture) { if (_proxyMat != null) UnityEngine.Object.Destroy(_proxyMat); _proxyMat = new Material(_atlasMat) { name = "tree shadow pictures" }; }
            if (_proxyMat.GetFloat("_Cutoff") != ShadowProxyCut) _proxyMat.SetFloat("_Cutoff", ShadowProxyCut);
            return _proxyMat;
        }
        public static int ShadowProxyBuilds;

        /// The patch's crossed-pictures mesh, made on first use; null without tree pictures (then full shadows).
        static Mesh ShadowMesh(objGenScript.categoryClass c, Cell cell)
        {
            if (cell.Shadow != null) return cell.Shadow;
            if (_atlasFailed) return null;
            if (_atlasMat == null && !MakeAtlas()) { _atlasFailed = true; return null; }
            var v = _v; var uv = _uv; var n = _n; var t = _t;
            v.Clear(); uv.Clear(); n.Clear(); t.Clear();
            var key = cell.Centre;
            double baseY = cell.Objs.Count > 0 ? cell.Objs[0].gpos.y : key.y;
            foreach (var o in cell.Objs)
            {
                var prefab = c.prefabs[o.prefabIndex].prefab;
                if (prefab == null || !_rects.TryGetValue(prefab, out var rect) || !Impostors.Info.TryGetValue(prefab, out var info)) continue;
                var basePos = new Vector3((float)(o.gpos.x - key.x), (float)(o.gpos.y - baseY), (float)(o.gpos.z - key.z));
                var rot = Quaternion.Euler(o.rot); float sc = o.scale * prefab.transform.localScale.x;
                Impostors.AppendCards(info.bounds, rect, rot, sc, basePos, v, uv, n, t);
                // a flat piece through the crown, wearing the picture's upper part: upright pictures are edge-on to a
                // high sun and cast next to nothing then (the ground under the trees went light, window 48)
                if (ShadowProxyCrown > 0)
                {
                    var bd = info.bounds; float w = Mathf.Max(bd.size.x, bd.size.z) * 0.5f * ShadowProxyCrown;
                    var cc = new Vector3(bd.center.x, bd.min.y + bd.size.y * 0.6f, bd.center.z);
                    int s0 = v.Count;
                    v.Add(basePos + rot * ((cc + new Vector3(-w, 0, -w)) * sc)); v.Add(basePos + rot * ((cc + new Vector3(w, 0, -w)) * sc));
                    v.Add(basePos + rot * ((cc + new Vector3(w, 0, w)) * sc)); v.Add(basePos + rot * ((cc + new Vector3(-w, 0, w)) * sc));
                    float v0 = rect.yMin + rect.height * 0.35f;
                    uv.Add(new Vector2(rect.xMin, v0)); uv.Add(new Vector2(rect.xMax, v0)); uv.Add(new Vector2(rect.xMax, rect.yMax)); uv.Add(new Vector2(rect.xMin, rect.yMax));
                    for (int k = 0; k < 4; k++) n.Add(Vector3.up);
                    t.Add(s0); t.Add(s0 + 2); t.Add(s0 + 1); t.Add(s0); t.Add(s0 + 3); t.Add(s0 + 2);
                    t.Add(s0); t.Add(s0 + 1); t.Add(s0 + 2); t.Add(s0); t.Add(s0 + 2); t.Add(s0 + 3);
                }
            }
            if (v.Count == 0) return null;
            var mesh = new Mesh { name = "tree shadows " + c.name };
            if (v.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(v); mesh.SetUVs(0, uv); mesh.SetNormals(n); mesh.SetTriangles(t, 0);
            mesh.RecalculateBounds();
            cell.Shadow = mesh; cell.ShadowAnchor = new Vector3d(key.x, baseY, key.z);
            ShadowProxyBuilds++;
            return mesh;
        }

        static void DropShadow(Cell cell)
        {
            if (!(cell.Shadow is null)) UnityEngine.Object.Destroy(cell.Shadow);
            cell.Shadow = null;
        }

        static void DropMesh(Cell cell)
        {
            Leave(cell);
            DropShadow(cell);
            if (!(cell.Mesh is null)) UnityEngine.Object.Destroy(cell.Mesh);
            cell.Mesh = null; cell.R = null; cell.Cut = Hidden; cell.LastT = -1; cell.Shown = false;
        }

        /// Move a patch's cards a step towards `to` (Shown or Hidden); true once there. Hidden switches the mesh off.
        static bool FadeTo(Cell cell, float to)
        {
            float now = _now, dt = cell.LastT < 0 ? 0f : Mathf.Clamp(now - cell.LastT, 0f, 0.1f);
            cell.LastT = now;
            if (cell.Cut != to)
            {
                cell.Cut = FadeS <= 0f ? to : Mathf.MoveTowards(cell.Cut, to, (Hidden - Shown) / FadeS * Math.Max(dt, 1f / 120f));
                Apply(cell);
            }
            if (cell.Cut == Hidden && to == Hidden && cell.Shown) { cell.Mesh.SetActive(false); cell.Shown = false; cell.LastT = -1; }
            return cell.Cut == to;
        }

        /// Tests: every card mesh hidden (what the far pictures cost).
        public static bool HideCards;
        public static string ShowCards(int hide)
        {
            HideCards = hide != 0; int n = 0;
            foreach (var d in _cells.Values) foreach (var l in d.Values) foreach (var cell in l) if (cell.R != null) { cell.R.enabled = !HideCards; n++; }
            foreach (var b in _squares.Values) if (b.R != null) b.R.enabled = !HideCards;
            return "cards " + (HideCards ? "hidden" : "shown") + ": " + n;
        }

        static void Apply(Cell cell)
        {
            if (cell.R == null) return;
            if (HideCards) { cell.R.enabled = false; return; } else if (!cell.R.enabled) cell.R.enabled = true;
            _mpb ??= new MaterialPropertyBlock();
            cell.R.GetPropertyBlock(_mpb);
            _mpb.SetFloat("_Cutoff", cell.Cut);
            cell.R.SetPropertyBlock(_mpb);
        }

        /// A chunk's trees into 50 m cells.
        static List<Cell> Split(Vector3d key, objGenScript.chunkClass chunk)
        {
            var byCell = new Dictionary<long, Cell>();
            foreach (var o in chunk.objs.Values)
            {
                long ix = (long)Math.Floor((o.gpos.x - key.x) / CellM), iz = (long)Math.Floor((o.gpos.z - key.z) / CellM);
                long id = ix * 100003 + iz;
                if (!byCell.TryGetValue(id, out var cell))
                    byCell[id] = cell = new Cell { Centre = new Vector3d(key.x + (ix + 0.5) * CellM, key.y, key.z + (iz + 0.5) * CellM) };
                cell.Objs.Add(o);
                if (o.obj != null) cell.Placed++;
            }
            return new List<Cell>(byCell.Values);
        }

        static readonly List<Vector3> _v = new List<Vector3>(), _n = new List<Vector3>();
        static readonly List<Vector2> _uv = new List<Vector2>(), _uv2 = new List<Vector2>();
        static Material _boardMat;
        /// The far pictures' light (Biomes/CardBillboard: _BiomesShade), measured against the real trees at the same spots.
        public static bool Shade = true;
        public static float ShadeBright = 1.32f, ShadeCrown = 1.2f, ShadeNormals = 1f;
        static readonly int ShadeId = Shader.PropertyToID("_BiomesShade");
        static Texture2D _normals;

        static void SetShade() =>
            Shader.SetGlobalVector(ShadeId, new Vector4(ShadeBright, ShadeCrown, ShadeNormals, Shade && _normals != null ? 1 : 0));
        /// Far trees as one camera-facing picture each (Biomes/CardBillboard) instead of two crossed cards (Settings:
        /// Trees.FarBillboards). Switching rebuilds every far patch's cards.
        public static bool Billboards;
        public static void SetBillboards(bool on)
        {
            if (on == Billboards) return;
            Billboards = on;
            foreach (var d in _cells.Values) foreach (var l in d.Values) foreach (var cell in l) DropMesh(cell);
        }
        static readonly List<int> _t = new List<int>();

        /// One cell's trees as cards: one mesh, the atlas material.
        static GameObject Build(objGenScript.categoryClass c, Cell cell)
        {
            Builds++; Perf.Built++;
            if (_atlasMat == null && !MakeAtlas()) { _atlasFailed = true; return null; }
            var v = _v; var uv = _uv; var n = _n; var t = _t;
            v.Clear(); uv.Clear(); n.Clear(); t.Clear(); _uv2.Clear(); _uv3.Clear();
            bool views = Billboards && _viewMat != null;
            bool board = Billboards && Shaders.Billboard != null;   // one picture a tree, turned to the camera (Biomes/CardBillboard)
            var key = cell.Centre;
            double baseY = cell.Objs.Count > 0 ? cell.Objs[0].gpos.y : key.y;
            float reachXZ = 0, top = 0;
            foreach (var o in cell.Objs)
            {
                var prefab = c.prefabs[o.prefabIndex].prefab;
                if (prefab == null || !_rects.TryGetValue(prefab, out var rect) || !Impostors.Info.TryGetValue(prefab, out var info)) continue;
                var basePos = new Vector3((float)(o.gpos.x - key.x), (float)(o.gpos.y - baseY), (float)(o.gpos.z - key.z));
                float sc = o.scale * prefab.transform.localScale.x;
                if (views)
                {
                    var sh = Impostors.Sheets[prefab]; float w = sh.R * sc, y0 = sh.Y0 * sc, y1 = sh.Y1 * sc; int s0 = v.Count;
                    var slice = new Vector2(_slices[prefab], o.rot.y * Mathf.Deg2Rad);
                    for (int k = 0; k < 4; k++) { v.Add(basePos); n.Add(Vector3.up); _uv3.Add(slice); }
                    _uv2.Add(new Vector2(-w, y0)); _uv2.Add(new Vector2(w, y0)); _uv2.Add(new Vector2(w, y1)); _uv2.Add(new Vector2(-w, y1));
                    uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(1, 0)); uv.Add(new Vector2(1, 1)); uv.Add(new Vector2(0, 1));
                    t.Add(s0); t.Add(s0 + 2); t.Add(s0 + 1); t.Add(s0); t.Add(s0 + 3); t.Add(s0 + 2);
                    reachXZ = Mathf.Max(reachXZ, w); top = Mathf.Max(top, y1 + basePos.y);
                }
                else if (board)
                {
                    var b = info.bounds;
                    float w = Mathf.Max(b.size.x, b.size.z) * 0.5f * sc, y0 = b.min.y * sc, y1 = b.max.y * sc;
                    int s0 = v.Count;
                    for (int k = 0; k < 4; k++) { v.Add(basePos); n.Add(new Vector3(0, k < 2 ? 0 : 1, 0)); }   // (the shader reads the height in the tree from it)
                    _uv2.Add(new Vector2(-w, y0)); _uv2.Add(new Vector2(w, y0)); _uv2.Add(new Vector2(w, y1)); _uv2.Add(new Vector2(-w, y1));
                    uv.Add(new Vector2(rect.xMin, rect.yMin)); uv.Add(new Vector2(rect.xMax, rect.yMin)); uv.Add(new Vector2(rect.xMax, rect.yMax)); uv.Add(new Vector2(rect.xMin, rect.yMax));
                    t.Add(s0); t.Add(s0 + 2); t.Add(s0 + 1); t.Add(s0); t.Add(s0 + 3); t.Add(s0 + 2);
                    reachXZ = Mathf.Max(reachXZ, w); top = Mathf.Max(top, y1 + basePos.y);
                }
                else Impostors.AppendCards(info.bounds, rect, Quaternion.Euler(o.rot), sc, basePos, v, uv, n, t);
                Cards++;
            }
            if (v.Count == 0) return null;
            var go = new GameObject("far " + c.name);
            cell.Anchor = new Vector3d(key.x, baseY, key.z);
            go.transform.position = mainscript.UnityPosFromGlobal(cell.Anchor);
            var mesh = new Mesh { name = go.name };
            if (v.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(v); mesh.SetUVs(0, uv); mesh.SetNormals(n); mesh.SetTriangles(t, 0);
            if (board) mesh.SetUVs(1, _uv2);
            if (views) mesh.SetUVs(2, _uv3);
            mesh.RecalculateBounds();
            if (board)
            {
                // the pictures stand up from the feet the mesh holds: the bounds must hold the whole trees (culling)
                var bb = mesh.bounds;
                bb.Expand(new Vector3(2 * reachXZ, 0, 2 * reachXZ));
                bb.max = new Vector3(bb.max.x, Mathf.Max(bb.max.y, top), bb.max.z);
                mesh.bounds = bb;
            }
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            if (board && _boardMat == null) { _boardMat = Shaders.Board((Texture2D)_atlasMat.mainTexture); if (_normals != null) _boardMat.SetTexture("_BiomesNormals", _normals); }
            r.sharedMaterial = views ? _viewMat : board ? _boardMat : _atlasMat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            // (moved by Reposition when the world's origin shifts, not by the game's component: see PackTrees.Load)
            go.AddComponent<DestroyMesh>().Mesh = mesh;
            return go;
        }

        /// Every template's picture in one texture.
        /// Tests: how far the shown patches' cards have faded in (cutoff 1.01 = none drawn, 0.4 = all), as counts.
        public static string CutStats()
        {
            int shown = 0, full = 0, part = 0, none = 0; float worst = 0;
            foreach (var d in _cells.Values) foreach (var l in d.Values) foreach (var cell in l)
            {
                if (cell.Mesh is null || cell.Mesh == null || !cell.Shown) continue;
                shown++;
                if (cell.Cut <= Shown + 0.001f) full++; else if (cell.Cut >= Hidden - 0.001f) none++; else part++;
                if (cell.Cut > worst) worst = cell.Cut;
            }
            return "shown " + shown + ": fully faded in " + full + ", part way " + part + ", not at all " + none + ", highest cutoff " + worst.ToString("F2");
        }

        /// Tests: the far-picture texture saved as a PNG (alpha kept) into BepInEx/Biomes-probe.
        public static string SaveAtlas()
        {
            if (_atlasMat == null) return "no atlas yet";
            var t = (Texture2D)_atlasMat.mainTexture;
            var dir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "Biomes-probe");
            System.IO.Directory.CreateDirectory(dir);
            var path = System.IO.Path.Combine(dir, "atlas.png");
            System.IO.File.WriteAllBytes(path, t.EncodeToPNG());
            return path + " " + t.width + "x" + t.height + ", " + _rects.Count + " pictures";
        }

        /// Tests: every shown patch's cards fully faded in at once.
        public static string ShowAll()
        {
            int n = 0;
            foreach (var d in _cells.Values) foreach (var l in d.Values) foreach (var cell in l)
                if (!(cell.Mesh is null) && cell.Mesh != null && cell.Shown) { cell.Cut = Shown; Apply(cell); n++; }
            return "faded in " + n;
        }

        /// Tests: the far-picture texture's anisotropic filtering and mipmap bias, live.
        public static string TexTest(int aniso, float bias)
        {
            if (_atlasMat == null) return "no atlas yet";
            var t = (Texture2D)_atlasMat.mainTexture;
            t.anisoLevel = aniso; t.mipMapBias = bias;
            return t.name + " " + t.width + "x" + t.height + " mips " + t.mipmapCount + " aniso " + t.anisoLevel + " bias " + t.mipMapBias;
        }

        static bool MakeAtlas()
        {
            var keys = new List<GameObject>(); var texs = new List<Texture2D>();
            foreach (var kv in Impostors.Info) { if (kv.Key != null && kv.Value.tex != null) { keys.Add(kv.Key); texs.Add(kv.Value.tex); } }
            if (texs.Count == 0) { LastError = "no tree pictures"; return false; }
            var atlas = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "Biomes far trees", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            var rects = atlas.PackTextures(texs.ToArray(), 4, 4096, false);
            for (int i = 0; i < keys.Count; i++) _rects[keys[i]] = rects[i];
            _atlasMat = Impostors.CardMaterial(atlas);
            MakeNormals(keys, texs, rects, atlas.width, atlas.height);
            MakeViews(keys);
            Plugin.Log.LogInfo($"far forest: {texs.Count} tree pictures in a {atlas.width}x{atlas.height} texture");
            return true;
        }

        /// The second pictures in one texture, each where its first one is.
        static void MakeNormals(List<GameObject> keys, List<Texture2D> texs, Rect[] rects, int w, int h)
        {
            if (_normals != null) { UnityEngine.Object.Destroy(_normals); _normals = null; }
            if (Impostors.Normals.Count == 0) return;
            var px = new Color32[w * h]; var plain = new Color32(128, 230, 204, 255);
            for (int i = 0; i < px.Length; i++) px[i] = plain;
            for (int k = 0; k < keys.Count; k++)
            {
                if (!Impostors.Normals.TryGetValue(keys[k], out var n)) continue;
                int tw = texs[k].width, th = texs[k].height, x0 = Mathf.RoundToInt(rects[k].x * w), y0 = Mathf.RoundToInt(rects[k].y * h), rw = Mathf.RoundToInt(rects[k].width * w), rh = Mathf.RoundToInt(rects[k].height * h);
                for (int y = 0; y < rh; y++) for (int x = 0; x < rw; x++) px[(y0 + y) * w + x0 + x] = n[y * th / rh * tw + x * tw / rw];
            }
            _normals = new Texture2D(w, h, TextureFormat.RGBA32, true, true) { name = "Biomes far tree normals", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            _normals.SetPixels32(px); _normals.Apply(true, true);
        }

        /// A new world: nothing of the old one's far forest stays.
        public static void Reset()
        {
            BlocksReset();
            foreach (var d in _cells.Values) foreach (var l in d.Values) foreach (var cell in l) DropMesh(cell);
            _cells.Clear(); _from.Clear();
            TreeGen.Reset();
            foreach (var st in _pool.Values) foreach (var go in st) if (go != null) UnityEngine.Object.Destroy(go);
            _pool.Clear(); _modelOf.Clear(); _lastTaken.Clear();
            _origin = new Vector3d(double.NaN, 0, 0);
            GpuReset();
            _scans.Clear();
            // the next world may have other trees: their pictures packed again
            if (_atlasMat != null) { UnityEngine.Object.Destroy(_atlasMat.mainTexture); UnityEngine.Object.Destroy(_atlasMat); _atlasMat = null; }
            if (_boardMat != null) { UnityEngine.Object.Destroy(_boardMat); _boardMat = null; }
            DropViews();
            _rects.Clear();
            _atlasFailed = false;
        }

        internal class DestroyMesh : MonoBehaviour
        {
            public Mesh Mesh;
            void OnDestroy() { if (Mesh != null) Destroy(Mesh); }
        }
    }
}
