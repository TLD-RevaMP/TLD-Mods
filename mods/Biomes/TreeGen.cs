using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace Biomes
{
    /// Biomes' tree spots worked out on worker threads instead of in one frame.
    ///
    /// The game's scenery spawner makes a chunk's records (where each object stands, which model, turned and scaled how)
    /// in one go on the main thread (categoryClass.UpdGen), one new chunk per category per frame. For the game's rocks and
    /// cacti that is cheap; a Biomes forest asks the ground height at thousands of spots per chunk (a 500 m chunk at
    /// Ultra is 67 x 67 spots, and about 70 % of them hold a tree), and each height is the whole Biomes landscape. On the
    /// bench (i5-3470) a forest flight at 90 km/h spent 38 % of its time there, single frames up to 2.4 s (2026-12-14).
    ///
    /// Here, for Biomes' own categories only, a chunk's spots are computed by the game's own steps, in the game's order,
    /// with the game's random numbers, on a worker: the records come out exactly as the game's (multiplayer players get the
    /// same trees, a sparser density is still a subset of a denser one). What a worker can't safely read is gathered on
    /// the main thread first: the roads and buildings near each 100 m tile (RevaMP's SceneryTileSync tile lists, the
    /// same lists the game uses), the chunk's destroyed spots. The rest is the landscape (Biomes' World, thread-safe, as
    /// RevaMP's own terrain workers use it), the road bones and the buildings' align points (plain data).
    ///
    /// The chunk joins the spawner when its worker is done (FarForest then places it); a chunk RevaMP regenerates (a road
    /// or building arrived after it was made: SceneryTileSync) is made again the same way and merged by RevaMP's own
    /// Merge. At a world's first frame (the game's instant update, a load) the chunks are waited for, as the game did.
    /// Falls back to the game's own generation if RevaMP's tile lists are off or anything is missing.
    [HarmonyPatch]
    public static class TreeGen
    {
        public static bool On = true;
        /// Worker threads: a quarter of the processor's threads, 1 to 3 (as RevaMP's AsyncTerrain sizes its tile jobs).
        /// Wine runs every thread at the same priority (BelowNormal is ignored), so on a small processor the workers take
        /// turns with the game's main and render threads: on 4 threads (bench, 2026-12-15, terrain 1 tile at once) 2
        /// workers left 60 frames over 50 ms in a 90 s 4K drive at 120 km/h, 1 worker 28 (p99 51.4 -> 46.9 ms), trees
        /// kept up either way. Lowered at runtime, the extra workers park.
        public static int Threads = DefaultThreads();
        static int DefaultThreads() => Math.Max(1, Math.Min(MaxThreads, Environment.ProcessorCount / 4));
        const int MaxThreads = 3;
        public static long Made, Regens, Merged, Dropped, Failed, SpotsDone, Redone;
        public static double WorkMs;
        public static string LastError = "";
        /// Bumped when records changed by a merge (FarForest re-reads the chunk's cells).
        public static long Changes;

        class Job
        {
            public objGenScript.categoryClass C;
            public Vector3d Key;
            public objGenScript.chunkClass Chunk;   // the spawner's chunk the records are for
            public bool Regen;
            public long Seq;
            public double Dist;
            // inputs gathered on the main thread
            public int Seed;
            public Dictionary<Vector3d, objGenScript.tileClass> Tiles;
            public List<Vector3d> Destroyed;
            // results
            public Dictionary<Vector3d, objGenScript.objClass> Objs;
            public Dictionary<Vector3d, int> Biomes;
            public Exception Error;
            public double Ms;
        }

        static readonly object _lock = new object();
        static readonly List<Job> _queue = new List<Job>();
        static readonly List<Job> _done = new List<Job>();
        static readonly Dictionary<objGenScript.categoryClass, Dictionary<Vector3d, Job>> _pending = new Dictionary<objGenScript.categoryClass, Dictionary<Vector3d, Job>>();
        static readonly Dictionary<objGenScript.categoryClass, Dictionary<Vector3d, long>> _regenSeq = new Dictionary<objGenScript.categoryClass, Dictionary<Vector3d, long>>();
        static long _seq;
        static Thread[] _workers;
        static int _busy;
        static readonly AutoResetEvent _wake = new AutoResetEvent(false);

        // RevaMP: tile lists at the tile (SceneryTileSync) and its Merge
        static bool _looked;
        static FieldInfo _syncEnabled, _fastEnabled, _fastPatched;
        static MethodInfo _merge;

        static void Look()
        {
            if (_looked) return;
            _looked = true;
            var sync = AccessTools.TypeByName("TLDRevamp.Fixes.SceneryTileSync");
            var fast = AccessTools.TypeByName("TLDRevamp.Fixes.ObjGenFast");
            if (sync != null) { _syncEnabled = AccessTools.Field(sync, "Enabled"); _merge = AccessTools.Method(sync, "Merge"); }
            if (fast != null) { _fastEnabled = AccessTools.Field(fast, "Enabled"); _fastPatched = AccessTools.Field(fast, "Patched"); }
        }

        /// RevaMP computes the tile lists at the tile's own position: then they don't depend on which object asked
        /// first, and the main thread can fill them for a whole chunk before the worker runs.
        static bool TilesAtTile()
        {
            Look();
            try
            {
                return _syncEnabled != null && _fastEnabled != null && _fastPatched != null && _merge != null &&
                       (bool)_syncEnabled.GetValue(null) && (bool)_fastEnabled.GetValue(null) && (int)_fastPatched.GetValue(null) == 1;
            }
            catch { return false; }
        }

        static bool Ours(objGenScript.categoryClass c) =>
            On && WorldChoice.Active && c?.name != null && c.name.StartsWith("Biomes") && c.useTile && c.script != null && c.script.terrain != null &&
            c.script.mapSetting != null && c.script.mapSetting.imageMapLoad == null && TilesAtTile();

        // ------------------------------------------------------------------ the spawner's generation step, ours

        [HarmonyPatch(typeof(objGenScript.categoryClass), nameof(objGenScript.categoryClass.UpdGen))]
        [HarmonyPrefix, HarmonyPriority(Priority.Low)]
        static bool Gen(objGenScript.categoryClass __instance, bool _moreFrame, bool __runOriginal)
        {
            if (!__runOriginal) return false;   // RevaMP regenerated a chunk of it this frame: no new ones this frame (its rule)
            if (!Ours(__instance)) return true;
            try { Run(__instance, _moreFrame); return false; }
            catch (Exception e) { LastError = e.ToString(); Plugin.Once("tree spots", e); On = false; return true; }
        }

        static void Run(objGenScript.categoryClass c, bool moreFrame)
        {
            Start();
            c.UpdChunksNeeded();
            Collect();
            if (!_pending.TryGetValue(c, out var mine)) _pending[c] = mine = new Dictionary<Vector3d, Job>();
            var me = c.script.mapSetting.GetFirstGenAround();
            List<Job> wait = null;
            for (int i = 0; i < c.chunksNeeded.Count; i++)
            {
                var key = c.chunksNeeded[i];
                if (!c.generatedChunks.TryGetValue(key, out var chunk)) c.generatedChunks.Add(key, chunk = new objGenScript.chunkClass());
                if (chunk.generated) continue;
                double dx = key.x - me.x, dz = key.z - me.z;
                if (mine.TryGetValue(key, out var have)) { if (ReferenceEquals(have.Chunk, chunk)) { have.Dist = dx * dx + dz * dz; if (!moreFrame) (wait ??= new List<Job>()).Add(have); continue; } Cancel(have); }
                var job = Gather(c, key, chunk, false);
                job.Dist = dx * dx + dz * dz;
                mine[key] = job;
                Enqueue(job);
                if (!moreFrame) (wait ??= new List<Job>()).Add(job);
            }
            // the game's instant update (a world's first frame): its chunks complete before it returns, as the game's
            if (wait != null) { Help(wait); Collect(); }

            // the game's own removal step, unchanged: chunks no longer needed lose their place, and go once empty
            c.chunksToRemove.Clear();
            foreach (var kv in c.generatedChunks)
            {
                if (c.chunksNeeded.Contains(kv.Key)) continue;
                int count = 0;
                foreach (var o in kv.Value.objs) { o.Value.place = false; if (o.Value.obj != null) count++; }
                if (count == 0) c.chunksToRemove.Add(kv.Key);
            }
            for (int i = 0; i < c.chunksToRemove.Count; i++)
            {
                c.generatedChunks.Remove(c.chunksToRemove[i]);
                if (mine.TryGetValue(c.chunksToRemove[i], out var j) && !j.Regen) { mine.Remove(c.chunksToRemove[i]); Cancel(j); }
            }
        }

        /// RevaMP's SceneryTileSync regenerates a chunk whose roads or buildings changed: for ours, on a worker too.
        [HarmonyPatch]
        static class Regenerate
        {
            static MethodBase TargetMethod() => AccessTools.Method(AccessTools.TypeByName("TLDRevamp.Fixes.ObjGenFast"), "Regenerate");
            static bool Prepare() => AccessTools.TypeByName("TLDRevamp.Fixes.ObjGenFast") != null && AccessTools.Method(AccessTools.TypeByName("TLDRevamp.Fixes.ObjGenFast"), "Regenerate") != null;

            static bool Prefix(objGenScript.categoryClass cat, Vector3d key, objGenScript.chunkClass chunk)
            {
                if (!Ours(cat)) return true;
                try
                {
                    Start();
                    var job = TreeGen.Gather(cat, key, chunk, true);
                    var me = cat.script.mapSetting.GetFirstGenAround();
                    double dx = key.x - me.x, dz = key.z - me.z;
                    job.Dist = dx * dx + dz * dz - 1e12;   // before new chunks: it may stand on a new road
                    if (!_regenSeq.TryGetValue(cat, out var seqs)) _regenSeq[cat] = seqs = new Dictionary<Vector3d, long>();
                    seqs[key] = job.Seq;
                    Enqueue(job);
                    Regens++;
                    return false;
                }
                catch (Exception e) { LastError = e.ToString(); Plugin.Once("tree spots again", e); return true; }
            }
        }

        // ------------------------------------------------------------------ main thread: inputs and results

        static Job Gather(objGenScript.categoryClass c, Vector3d key, objGenScript.chunkClass chunk, bool regen)
        {
            long t0 = Perf.Start();
            try { return GatherInner(c, key, chunk, regen); }
            finally { Perf.Add(Perf.Part.Gather, t0); }
        }

        static Job GatherInner(objGenScript.categoryClass c, Vector3d key, objGenScript.chunkClass chunk, bool regen)
        {
            var s = c.script;
            var job = new Job { C = c, Key = key, Chunk = chunk, Regen = regen, Seq = ++_seq, Seed = s.mapSetting.seed, Tiles = new Dictionary<Vector3d, objGenScript.tileClass>() };
            // every 100 m tile a spot of this chunk can land in (cell grid + jitter), its lists as the game keeps them
            double g = c.gridSize, j = Math.Abs(c.tollas) * g + 1e-3, t = s.tileSize;
            double x0 = key.x + c.offset - j, z0 = key.z + c.offset - j, span = (c.resolution - 1) * g + 2 * j;
            for (double x = x0; x <= x0 + span + t; x += t)
                for (double z = z0; z <= z0 + span + t; z += t)
                {
                    var tile = mainscript.GetChunkPos(new Vector3d(Math.Min(x, x0 + span), 0, Math.Min(z, z0 + span)), s.tileSize);
                    if (job.Tiles.ContainsKey(tile)) continue;
                    if (!s.tiles.TryGetValue(tile, out var tc))
                    {
                        // as RevaMP fills them (SceneryTileSync.Lists): at the tile, canonically ordered (its RoadsNear/POIsNear postfixes)
                        tc = new objGenScript.tileClass { nearRoads = mapSettingScript.RoadsNear(tile), poisNear = mapSettingScript.POIsNear(tile, s.tileSize) };
                        s.tiles.Add(tile, tc);
                    }
                    job.Tiles[tile] = new objGenScript.tileClass { nearRoads = tc.nearRoads, poisNear = tc.poisNear };   // the lists themselves are replaced, never changed
                }
            if (c.saveDestroy)
            {
                job.Destroyed = new List<Vector3d>();
                foreach (var kv in c.destroyed) job.Destroyed.AddRange(kv.Value);
            }
            return job;
        }

        static void Collect()
        {
            List<Job> done;
            lock (_lock) { if (_done.Count == 0) return; done = new List<Job>(_done); _done.Clear(); }
            foreach (var job in done)
            {
                var c = job.C;
                WorkMs += job.Ms;
                // a road or building arrived while the worker ran (RevaMP replaced a tile's lists): RevaMP regenerates only
                // finished chunks, so this one is made again from the new lists
                if (job.Error == null && Stale(job))
                {
                    Redone++;
                    var again = Gather(c, job.Key, job.Chunk, job.Regen);
                    again.Dist = job.Dist;
                    if (job.Regen) { if (_regenSeq.TryGetValue(c, out var rs) && rs.TryGetValue(job.Key, out var l) && l == job.Seq) rs[job.Key] = again.Seq; else { Dropped++; continue; } }
                    else if (_pending.TryGetValue(c, out var pm) && pm.TryGetValue(job.Key, out var pj) && ReferenceEquals(pj, job)) pm[job.Key] = again;
                    else { Dropped++; continue; }
                    Enqueue(again);
                    continue;
                }
                if (job.Error != null) { Failed++; LastError = job.Error.ToString(); Plugin.Once("tree spots (worker)", job.Error); }
                if (!job.Regen)
                {
                    if (_pending.TryGetValue(c, out var mine) && mine.TryGetValue(job.Key, out var j) && ReferenceEquals(j, job)) mine.Remove(job.Key);
                    if (job.Error != null || !c.generatedChunks.TryGetValue(job.Key, out var now) || !ReferenceEquals(now, job.Chunk) || now.generated) { Dropped++; continue; }
                    foreach (var kv in job.Biomes) if (!c.biomes.ContainsKey(kv.Key)) c.biomes.Add(kv.Key, kv.Value);
                    now.objs = job.Objs;
                    now.generated = true;
                    Made++;
                }
                else
                {
                    if (!_regenSeq.TryGetValue(c, out var seqs) || !seqs.TryGetValue(job.Key, out var latest) || latest != job.Seq) { Dropped++; continue; }
                    seqs.Remove(job.Key);
                    if (job.Error != null || !c.generatedChunks.TryGetValue(job.Key, out var now) || !ReferenceEquals(now, job.Chunk) || !now.generated) { Dropped++; continue; }
                    foreach (var kv in job.Biomes) if (!c.biomes.ContainsKey(kv.Key)) c.biomes.Add(kv.Key, kv.Value);
                    _merge.Invoke(null, new object[] { c, now, job.Objs });
                    Merged++; Changes++;
                }
            }
        }

        static bool Stale(Job job)
        {
            var tiles = job.C.script.tiles;
            foreach (var kv in job.Tiles)
                if (tiles.TryGetValue(kv.Key, out var now) && (!ReferenceEquals(now.nearRoads, kv.Value.nearRoads) || !ReferenceEquals(now.poisNear, kv.Value.poisNear))) return true;
            return false;
        }

        /// A new world or a rebuilt forest: nothing of the old one's work is used.
        public static void Reset()
        {
            lock (_lock) { _queue.Clear(); _done.Clear(); }
            _pending.Clear(); _regenSeq.Clear();
        }

        public static string Stats
        {
            get { int q; lock (_lock) q = _queue.Count; return $"{{\"on\":{(On ? "true" : "false")},\"threads\":{Threads},\"queued\":{q},\"busy\":{_busy},\"made\":{Made},\"regens\":{Regens},\"merged\":{Merged},\"dropped\":{Dropped},\"redone\":{Redone},\"failed\":{Failed},\"spots\":{SpotsDone},\"workMs\":{Math.Round(WorkMs)},\"error\":\"{LastError.Split('\n')[0].Replace("\"", "'")}\"}}"; }
        }

        /// Tests: up to `max` generated chunks of Biomes' categories made again by the game's own UpdGen (with RevaMP's and
        /// Biomes' patches, the worker path off) and compared record by record with what the workers made.
        public static string Verify(int max)
        {
            var fast = AccessTools.TypeByName("TLDRevamp.Fixes.ObjGenFast");
            var regen = fast != null ? AccessTools.Field(fast, "_regenerating") : null;
            if (regen == null) return "no RevaMP ObjGenFast._regenerating";
            int chunks = 0, records = 0, same = 0, missing = 0, extra = 0, differ = 0, orderDiffers = 0;
            string first = "", extraFirst = "";
            bool was = On;
            On = false;
            try
            {
                foreach (var gen in UnityEngine.Object.FindObjectsOfType<objGenScript>())
                    foreach (var c in gen.categories)
                    {
                        if (c?.name == null || !c.name.StartsWith("Biomes")) continue;
                        foreach (var kv in new List<KeyValuePair<Vector3d, objGenScript.chunkClass>>(c.generatedChunks))
                        {
                            if (chunks >= max) break;
                            if (!kv.Value.generated) continue;
                            chunks++;
                            var fresh = new objGenScript.chunkClass();
                            var keepG = c.generatedChunks; var keepN = c.chunksNeeded;
                            c.generatedChunks = new Dictionary<Vector3d, objGenScript.chunkClass> { { kv.Key, fresh } };
                            c.chunksNeeded = new List<Vector3d> { kv.Key };
                            regen.SetValue(null, c);
                            try { c.UpdGen(true); }
                            finally { c.generatedChunks = keepG; c.chunksNeeded = keepN; regen.SetValue(null, null); }
                            var a = new List<objGenScript.objClass>(kv.Value.objs.Values);
                            var b = new List<objGenScript.objClass>(fresh.objs.Values);
                            for (int i = 0; i < Math.Min(a.Count, b.Count); i++) if (!a[i].gposID.Equals(b[i].gposID)) { orderDiffers++; break; }
                            foreach (var o in fresh.objs)
                            {
                                records++;
                                if (!kv.Value.objs.TryGetValue(o.Key, out var m)) { missing++; if (first == "") first = c.name + " missing " + o.Key; continue; }
                                var n = o.Value;
                                if (m.prefabIndex == n.prefabIndex && m.seed == n.seed && m.rot.Equals(n.rot) && m.scale == n.scale && m.gpos.Equals(n.gpos) && m.chunkID.Equals(n.chunkID) && m.posID.Equals(n.posID)) same++;
                                else { differ++; if (first == "") first = $"{c.name} {o.Key}: prefab {m.prefabIndex}/{n.prefabIndex} seed {m.seed}/{n.seed} scale {m.scale}/{n.scale} gpos {m.gpos.x:R} {m.gpos.y:R} {m.gpos.z:R} / {n.gpos.x:R} {n.gpos.y:R} {n.gpos.z:R} rot {m.rot.x:R},{m.rot.y:R},{m.rot.z:R} / {n.rot.x:R},{n.rot.y:R},{n.rot.z:R} chunkID {m.chunkID.x},{m.chunkID.z} / {n.chunkID.x},{n.chunkID.z} posID {m.posID.x:R},{m.posID.z:R} / {n.posID.x:R},{n.posID.z:R} place {m.place}/{n.place}"; }
                            }
                            foreach (var o in kv.Value.objs) if (!fresh.objs.ContainsKey(o.Key)) { extra++; if (extraFirst == "") extraFirst = c.name + " extra " + o.Key + " y " + o.Value.gpos.y + " placed " + (o.Value.obj != null); }
                        }
                    }
            }
            finally { On = was; }
            return $"{{\"chunks\":{chunks},\"records\":{records},\"same\":{same},\"missing\":{missing},\"extra\":{extra},\"differ\":{differ},\"orderDiffers\":{orderDiffers},\"first\":\"{first}\",\"extraFirst\":\"{extraFirst}\"}}";
        }

        // ------------------------------------------------------------------ the workers

        static void Start()
        {
            if (_workers != null) return;
            int n = MaxThreads;   // (all made, the ones over Threads parked: Threads can be raised at runtime too)
            _workers = new Thread[n];
            for (int i = 0; i < n; i++)
            {
                int index = i;
                _workers[i] = new Thread(() => Work(index)) { IsBackground = true, Name = "Biomes trees " + i, Priority = System.Threading.ThreadPriority.BelowNormal };
                _workers[i].Start();
            }
        }

        static void Enqueue(Job job) { lock (_lock) _queue.Add(job); _wake.Set(); }
        static void Cancel(Job job) { lock (_lock) _queue.Remove(job); }

        static Job Take()
        {
            lock (_lock)
            {
                if (_queue.Count == 0) return null;
                int best = 0;
                for (int i = 1; i < _queue.Count; i++) if (_queue[i].Dist < _queue[best].Dist) best = i;
                var j = _queue[best];
                _queue.RemoveAt(best);
                return j;
            }
        }

        static void Work(int index)
        {
            while (true)
            {
                if (index >= Threads) { Thread.Sleep(200); continue; }   // parked (Threads lowered; not on _wake: it would take a wake-up meant for a working one)
                var job = Take();
                if (job == null) { _wake.WaitOne(200); continue; }
                Interlocked.Increment(ref _busy);
                Do(job);
                Interlocked.Decrement(ref _busy);
                lock (_lock) _done.Add(job);
            }
        }

        /// The main thread waits for these, doing queued work itself meanwhile.
        static void Help(List<Job> wait)
        {
            while (true)
            {
                bool all = true;
                lock (_lock) foreach (var j in wait) if (!_done.Contains(j)) { all = false; break; }
                if (all) return;
                Job mine;
                lock (_lock)
                {
                    mine = null;
                    foreach (var j in wait) if (_queue.Remove(j)) { mine = j; break; }
                }
                if (mine != null) { Do(mine); lock (_lock) _done.Add(mine); }
                else Thread.Sleep(1);
            }
        }

        static void Do(Job job)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try { Spots(job); }
            catch (Exception e) { job.Error = e; }
            job.Ms = sw.Elapsed.TotalMilliseconds;
        }

        /// The game's objGenScript.categoryClass.UpdGen for one chunk, as RevaMP and Biomes patch it (tile lists at the
        /// tile, Biomes' biome per chunk, nothing under water), step for step: the same numbers in the same order.
        static void Spots(Job job)
        {
            var c = job.C;
            var script = c.script;
            var terrain = script.terrain;
            var objs = new Dictionary<Vector3d, objGenScript.objClass>();
            var biomes = new Dictionary<Vector3d, int>();
            int resolution = c.resolution;
            float offset = c.offset, gridSize = c.gridSize, tollas = c.tollas, chunkSize = c.chunkSize;
            var chunkKey = job.Key;
            long spots = 0;
            var rnd = _rnd ??= new SeededRandom();
            var chunkDraws = new Dictionary<Vector3d, (int sel, float next)>();
            for (int j = 0; j < resolution; j++)
            {
                for (int k = 0; k < resolution; k++)
                {
                    Vector3d posID = chunkKey + new Vector3d(1f, 0f, 1f) * offset + new Vector3d(k, 0f, j) * gridSize;
                    Vector3d chunkID = mainscript.GetChunkPos(posID, chunkSize);
                    float chanceMultiplierBiome = 1f;
                    if (biomes.TryGetValue(chunkID, out var biomeInt)) chanceMultiplierBiome *= c.biomeMultipliers[biomeInt];   // (the category's own list is the main thread's: the same numbers, from the seed alone)
                    else
                    {
                        int biome = Scenery.ChunkBiome(chunkID);
                        biomes.Add(chunkID, biome);
                        chanceMultiplierBiome *= c.biomeMultipliers[biome];
                    }
                    // chunkRnd's two numbers depend on the 1 km chunk only: worked out once per chunk
                    if (!chunkDraws.TryGetValue(chunkID, out var draws))
                    {
                        var chunkRnd = rnd.Reset(job.Seed + c.rndCategoryOffset + chunkID.GetHashCode());
                        int sc = Select(c.chance, chunkRnd);
                        draws = (sc, (float)chunkRnd.NextDouble());
                        chunkDraws.Add(chunkID, draws);
                    }
                    int selectedChance = draws.sel;
                    float chunkNext = draws.next;
                    var objRnd = rnd.Reset(job.Seed + c.rndCategoryOffset + posID.GetHashCode() + Mathd.Round((posID - chunkID).sqrMagnitude).GetHashCode());
                    float currentChance = Mathf.Lerp(c.chance[selectedChance].min, c.chance[selectedChance].max, chunkNext) * c.chanceMultiplier * chanceMultiplierBiome;
                    float r = (float)objRnd.NextDouble();
                    if (r > currentChance * script.globalChanceMultiplier) continue;
                    spots++;
                    float tollasx = (float)objRnd.NextDouble();
                    float tollasz = (float)objRnd.NextDouble();
                    Vector3d gpos = posID;
                    gpos.x += Mathf.Lerp(0f - tollas, tollas, tollasx) * gridSize;
                    gpos.z += Mathf.Lerp(0f - tollas, tollas, tollasz) * gridSize;
                    Vector3d gposID = gpos;
                    if (c.saveDestroy && job.Destroyed != null && job.Destroyed.Contains(gposID)) continue;
                    List<roadGenScript.roadClass> roadsNear = null;
                    List<poiGenScript.poiClass> poisNear = null;
                    if (c.useTerrainHeight || c.useRemoveInsidePOI || c.minDistFromRoad > 0f || c.maxDistFromRoad > 0f || c.minDistFromPOI > 0f)
                    {
                        var tile = mainscript.GetChunkPos(gpos, script.tileSize);
                        if (!job.Tiles.TryGetValue(tile, out var tc)) throw new InvalidOperationException("tile " + tile + " not gathered for chunk " + chunkKey);
                        roadsNear = tc.nearRoads;
                        poisNear = tc.poisNear;
                    }
                    if (c.minDistFromRoad > 0f)
                    {
                        bool roadTooClose = false;
                        for (int l = 0; l < roadsNear.Count; l++)
                        {
                            Vector3d roadpoint = roadGenScript.NearestPointOnRoadBone(gpos, roadsNear[l]);
                            roadpoint.y = gpos.y;
                            if ((roadpoint - gpos).magnitude < (double)c.minDistFromRoad && (c.nearRoadMultiplier == 0f || r > currentChance * c.nearRoadMultiplier)) { roadTooClose = true; break; }
                        }
                        if (roadTooClose) continue;
                    }
                    if (c.maxDistFromRoad > 0f)
                    {
                        bool roadTooFar = true;
                        for (int m = 0; m < roadsNear.Count; m++)
                        {
                            Vector3d roadpoint = roadGenScript.NearestPointOnRoadBone(gpos, roadsNear[m]);
                            roadpoint.y = gpos.y;
                            if ((roadpoint - gpos).magnitude < (double)c.maxDistFromRoad) { roadTooFar = false; break; }
                        }
                        if (roadTooFar) continue;
                    }
                    if (c.minDistFromPOI > 0f)
                    {
                        bool poiTooClose = false;
                        for (int n = 0; n < poisNear.Count; n++)
                        {
                            Vector3d poipoint = poisNear[n].pos;
                            poipoint.y = gpos.y;
                            if ((poipoint - gpos).magnitude < (double)c.minDistFromPOI) { poiTooClose = true; break; }
                        }
                        if (poiTooClose) continue;
                    }
                    if (c.useRemoveInsidePOI)
                    {
                        bool inPoiQuad = false;
                        for (int num = 0; num < poisNear.Count && !inPoiQuad; num++)
                        {
                            for (int q = 0; q < poisNear[num].terrainHoleQuads.Count; q++)
                                if (mainscript.IsPointInRectangle(gpos, poisNear[num].terrainHoleQuads[q].corners)) { inPoiQuad = true; break; }
                            if (inPoiQuad) break;
                            for (int q = 0; q < poisNear[num].noObjQuads.Count; q++)
                                if (mainscript.IsPointInRectangle(gpos, poisNear[num].noObjQuads[q].corners)) { inPoiQuad = true; break; }
                        }
                        if (inPoiQuad) continue;
                    }
                    if (c.useTerrainHeight) gpos.y = terrain.Height(gpos, roadsNear, poisNear);
                    gpos.y += c.offsetty;
                    var obj = new objGenScript.objClass();
                    obj.seed = objRnd.Next(int.MinValue, int.MaxValue);
                    float lmaxChance = 0f;
                    for (int p = 0; p < c.prefabs.Count; p++) lmaxChance = c.prefabs[p].chance == 0f ? lmaxChance + 1 : lmaxChance + c.prefabs[p].chance;
                    float selected = (float)objRnd.NextDouble() * lmaxChance;
                    for (int p = 0; p < c.prefabs.Count; p++)
                    {
                        if (c.prefabs[p].chance == 0f) selected--; else selected -= c.prefabs[p].chance;
                        if (selected <= 0f) { obj.prefabIndex = p; break; }
                    }
                    if (c.useRandomRotY) obj.rot.y = (float)objRnd.NextDouble() * 360f;
                    if (c.useRandomRotXZ)
                    {
                        int sel = Select(c.randomRotXZ, objRnd);
                        float min = c.randomRotXZ[sel].min, max = c.randomRotXZ[sel].max;
                        if (objRnd.Next(0, 2) == 0) { min = 0f - min; max = 0f - max; }
                        obj.rot.x = Mathf.Lerp(min, max, (float)objRnd.NextDouble());
                        obj.rot.z = Mathf.Lerp(min, max, (float)objRnd.NextDouble());
                    }
                    var pf = c.prefabs[obj.prefabIndex];
                    if (pf.useOverrideRandomScale)
                    {
                        int sel = Select(pf.randomScale, objRnd);
                        obj.scale = Mathf.Lerp(pf.randomScale[sel].min, pf.randomScale[sel].max, (float)objRnd.NextDouble());
                    }
                    else if (c.useRandomScale)
                    {
                        int sel = Select(c.randomScale, objRnd);
                        obj.scale = Mathf.Lerp(c.randomScale[sel].min, c.randomScale[sel].max, (float)objRnd.NextDouble());
                    }
                    else obj.scale = 1f;
                    obj.chunkID = chunkID;
                    obj.posID = posID;
                    obj.gposID = gposID;
                    obj.gpos = gpos;
                    obj.place = true;
                    Scenery.AddUnlessWet(objs, gposID, obj);
                }
            }
            job.Objs = objs;
            job.Biomes = biomes;
            Interlocked.Add(ref SpotsDone, spots);
        }

        [ThreadStatic] static SeededRandom _rnd;

        /// System.Random(seed)'s numbers (the seeded algorithm .NET and Mono share: Knuth's subtractive generator) from one
        /// reused object. The spawner makes two Randoms per tree spot (each an object and a 56-number array): on the workers
        /// that was tens of megabytes of garbage per 500 m of forest, and the game's collector then stopped the game for
        /// 0.6-1 s at a time instead of 40-60 ms (bench, 2026-12-14). Checked against System.Random in game (CheckRandom).
        public sealed class SeededRandom
        {
            const int MBIG = int.MaxValue, MSEED = 161803398;
            readonly int[] _a = new int[56];
            int _inext, _inextp;

            public SeededRandom Reset(int seed)
            {
                var a = _a;
                Array.Clear(a, 0, 56);
                int subtraction = seed == int.MinValue ? int.MaxValue : Math.Abs(seed);
                int mj = MSEED - subtraction;
                a[55] = mj;
                int mk = 1;
                for (int i = 1; i < 55; i++)
                {
                    int ii = 21 * i % 55;
                    a[ii] = mk;
                    mk = mj - mk;
                    if (mk < 0) mk += MBIG;
                    mj = a[ii];
                }
                for (int k = 1; k < 5; k++)
                    for (int i = 1; i < 56; i++)
                    {
                        a[i] -= a[1 + (i + 30) % 55];
                        if (a[i] < 0) a[i] += MBIG;
                    }
                _inext = 0; _inextp = 21;
                return this;
            }

            int Sample32()
            {
                int n = _inext, p = _inextp;
                if (++n >= 56) n = 1;
                if (++p >= 56) p = 1;
                int r = _a[n] - _a[p];
                if (r == MBIG) r--;
                if (r < 0) r += MBIG;
                _a[n] = r;
                _inext = n; _inextp = p;
                return r;
            }

            public double NextDouble() => Sample32() * (1.0 / MBIG);

            public int Next(int min, int max)
            {
                long range = (long)max - min;
                if (range <= int.MaxValue) return (int)(NextDouble() * range) + min;
                int result = Sample32();
                if (Sample32() % 2 == 0) result = -result;
                double d = result;
                d += int.MaxValue - 1;
                d /= 2.0 * int.MaxValue - 1;
                return (int)((long)(d * range) + min);
            }
        }

        /// Tests: SeededRandom against System.Random for `n` seeds (all calls the spawner makes, in its order).
        public static string CheckRandom(int n)
        {
            var mine = new SeededRandom(); var gen = new System.Random(12345); int bad = 0; string first = "";
            for (int i = 0; i < n; i++)
            {
                int seed = i < 4 ? new[] { 0, int.MinValue, int.MaxValue, -1 }[i] : gen.Next(int.MinValue, int.MaxValue);
                var a = new System.Random(seed); mine.Reset(seed);
                for (int k = 0; k < 8; k++)
                {
                    bool ok;
                    if (k == 3) { int x = a.Next(int.MinValue, int.MaxValue), y = mine.Next(int.MinValue, int.MaxValue); ok = x == y; }
                    else if (k == 6) { int x = a.Next(0, 2), y = mine.Next(0, 2); ok = x == y; }
                    else { double x = a.NextDouble(), y = mine.NextDouble(); ok = x == y; }
                    if (!ok) { bad++; if (first == "") first = "seed " + seed + " call " + k; break; }
                }
            }
            return $"{{\"seeds\":{n},\"bad\":{bad},\"first\":\"{first}\"}}";
        }

        /// objGenScript.SelectRandomProperty without its static scratch fields (not safe on two threads).
        static int Select(List<objGenScript.randomPropertyClass> list, SeededRandom rnd)
        {
            float lmax = 0f;
            for (int i = 0; i < list.Count; i++) lmax = list[i].chance == 0f ? lmax + 1 : lmax + list[i].chance;
            float selected = (float)rnd.NextDouble() * lmax;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].chance == 0f) selected--; else selected -= list[i].chance;
                if (selected <= 0f) return i;
            }
            return -1;
        }
    }
}
