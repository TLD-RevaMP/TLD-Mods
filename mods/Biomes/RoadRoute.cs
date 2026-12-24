using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Biomes
{
    /// The main road's path, decided by Biomes (Extreme Peaks, 2026-12-13: roads that climb a range over a pass
    /// in hairpins now and then, cross a canyon short and square and run along its rim). The game makes a road link
    /// by stepping from its start dot toward its end dot and pushing each step sideways (roadGenScript.PointOnRoad), so
    /// its road can wobble but never turn back on itself. Here a link's road follows Path instead: the game's road
    /// builder (roadClass.Generate) is replaced by one that lays the road's points every BoneM along it, and Biomes' own
    /// copy of the road (RoadLine) follows the same Path, so the two always agree.
    ///
    /// Path starts as the game's own line (its PointOnRoad), so a world looks as before until a route is planned; a
    /// test switch puts a pair of hairpins on one link (TestHairpin).
    ///
    /// The main road (Biomes) and, in crossroads worlds made since 2026-12-23, every road (RoadNet). The same in every game of a
    /// session: Path depends only on the world's seed and the link's dots.
    public static class RoadRoute
    {
        public static bool On = true;
        public const double BoneM = 10, SampleM = 2;

        /// Test: a pair of hairpins on the link that passes HairpinZ (north of the start), RoadRoute.TestHairpin.
        public static bool TestHairpin;
        public static double HairpinZ = 1500, HairpinR = 16, HairpinLeg = 120;

        /// Does Biomes lay this link's road? Main road links of a Biomes main-road-only world.
        public static bool Ours(roadGenScript.roadClass road) =>
            On && road != null && WorldChoice.Active && (RoadNet.On || !Landscape.Crossroads && road.roadType == roadGenScript.roadTypeEmu.mainRoad);

        /// The link's path as x, z pairs about every SampleM, from its first dot to its second (exactly both ends).
        static readonly ConcurrentDictionary<(long, long, long, long), Core.RoadPlan> _plans = new ConcurrentDictionary<(long, long, long, long), Core.RoadPlan>();
        static readonly Core.RoadPlan NoPlan = new Core.RoadPlan();
        public static int Planned, Unplanned;
        /// Log each plan (finding a freeze, 2026-12-14).
        public static bool Trace = false;
        static int _mainTraces;
        /// Plans made on the main thread, and their time (ms) in all.
        public static int MainPlans; public static long MainMs;

        /// The route-finder's plan for the link from dot a to dot b, worked out once and kept (null: the game's line).
        /// Biomes main-road worlds only.
        public static Core.RoadPlan PlanFor(Vector3d a, Vector3d b)
        {
            var w = Landscape.World;
            if (!On || w == null || RoadNet.OldCross || !Core.Router.On) return null;
            if (RoadNet.On) return CrossPlan(w, a, b);
            var key = ((long)Math.Round(a.x * 10), (long)Math.Round(a.z * 10), (long)Math.Round(b.x * 10), (long)Math.Round(b.z * 10));
            if (_plans.TryGetValue(key, out var p)) return p == NoPlan ? null : p;
            if (Trace) Plugin.Log.LogInfo($"route: planning {a.x:F0},{a.z:F0} -> {b.x:F0},{b.z:F0} on thread {System.Threading.Thread.CurrentThread.ManagedThreadId}");
            if (_warming) _warmPlans++;   // (links planned for a warm-up's own lookups: its neighbours' paths; counted, see Warm)
            if (Trace && System.Threading.Thread.CurrentThread.ManagedThreadId == 1 && _mainTraces++ < 6) Plugin.Log.LogInfo("route: asked on the main thread by " + Environment.StackTrace);
            var t0 = System.Diagnostics.Stopwatch.StartNew();
            // the ends' heights as the game gives its dots (the road layer there; Biomes' own copy of the road keeps its
            // dots at 0, no height lookup, and the road dived to it: 94-250 m under the land, 2026-12-14)
            p = w.Routes.Plan(a.x, a.z, w.RoadHeightPlain(a.x, a.z), b.x, b.z, w.RoadHeightPlain(b.x, b.z)) ?? NoPlan;
            if (Trace) Plugin.Log.LogInfo($"route: {(p == NoPlan ? "not planned" : p.Count + " points")} in {t0.ElapsedMilliseconds} ms");
            if (_plans.Count > 4000) { _plans.Clear(); _warmQueued.Clear(); _warmDone.Clear(); }   // (all three at once: a link queued but not done can't stay waiting)
            // off the main thread (FarRoad's worker plans ~15 km ahead): the lookups laying the link will make, made now,
            // so their caches (the water's and the land's grids, the regions') are warm when the game lays it on the main
            // thread; cold, a link took up to 580 ms to lay, 0.02-0.35 s warm (2026-12-15, 315 km on seed 12345)
            // (never from inside a warm-up: its heights ask for the neighbouring chunks' paths, which plan and warm, and
            // the chain ran out across the whole world and the world never finished loading)
            // (a job of its own: not under the road paths' lock the planning may be in, which the main thread can wait on)
            if (WarmAhead && !_warming && System.Threading.Thread.CurrentThread.ManagedThreadId != 1 && _warmQueued.TryAdd(key, 0))
            {
                var wp = p == NoPlan ? null : p;
                WarmPool.Later(() => { if (ReferenceEquals(Landscape.World, w)) { Warm(w, a, b, wp); if (ReferenceEquals(Landscape.World, w)) _warmDone[key] = 0; } });
            }
            _plans[key] = p; if (!ReferenceEquals(Landscape.World, w)) _plans.TryRemove(key, out _);   // (a plan for a world that is gone)
            if (p == NoPlan) Unplanned++; else Planned++;
            if (System.Threading.Thread.CurrentThread.ManagedThreadId == 1) { MainPlans++; MainMs += t0.ElapsedMilliseconds; }
            return p == NoPlan ? null : p;
        }

        /// A crossroads link's plan: made from its lower end (by x, then z) whichever way it is asked, so the game's link and
        /// Biomes' copy of it always agree. No warm-up of its own (a chunk has ~20 links, and the land asks for them all).
        static Core.RoadPlan CrossPlan(Core.World w, Vector3d a, Vector3d b)
        {
            bool turn = a.x > b.x || a.x == b.x && a.z > b.z;
            if (turn) (a, b) = (b, a);
            var key = ((long)Math.Round(a.x * 10), (long)Math.Round(a.z * 10), (long)Math.Round(b.x * 10), (long)Math.Round(b.z * 10));
            if (!_plans.TryGetValue(key, out var p))
            {
                bool was = RoadNet.Planning; RoadNet.Planning = true; var t0 = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    double ya = RoadNet.DotHeight(w, a.x, a.z), yb = RoadNet.DotHeight(w, b.x, b.z); System.Threading.Interlocked.Add(ref CrossDotMs, t0.ElapsedMilliseconds);
                    p = w.Routes.Plan(a.x, a.z, ya, b.x, b.z, yb) ?? NoPlan;
                }
                finally { RoadNet.Planning = was; }
                if (!ReferenceEquals(Landscape.World, w)) return p == NoPlan ? null : p;
                if (_plans.Count > 40000) _plans.Clear();
                if (_plans.TryAdd(key, p)) { if (p == NoPlan) System.Threading.Interlocked.Increment(ref Unplanned); else System.Threading.Interlocked.Increment(ref Planned); System.Threading.Interlocked.Add(ref CrossPlanMs, t0.ElapsedMilliseconds); }
            }
            if (p == NoPlan) return null;
            if (!turn) return p;
            var r = new Core.RoadPlan { X = (double[])p.X.Clone(), Z = (double[])p.Z.Clone(), Y = (double[])p.Y.Clone(), Detour = p.Detour, MaxGrade = p.MaxGrade, Climb = p.Climb, Hairpins = p.Hairpins };
            Array.Reverse(r.X); Array.Reverse(r.Z); Array.Reverse(r.Y);
            return r;
        }
        public static long CrossPlanMs, CrossDotMs;

        /// The game makes the road of every chunk within chunkDist of the player when it comes in reach, on the main thread:
        /// cold, a link took up to 580 ms (2026-12-15). One chunk beyond its reach (north and south) is made ahead on a
        /// worker (RoadLine.Path: the plans, and each link's lookups warmed), so when the game gets there it is warm.
        [HarmonyLib.HarmonyPatch(typeof(roadGenScript), nameof(roadGenScript.UpdChunksNeeded), new Type[0])]
        static class AheadOfGame
        {
            [HarmonyLib.HarmonyPostfix]
            static void Post(roadGenScript __instance)
            {
                try
                {
                    if (!WarmAhead || !On || !WorldChoice.Active || Landscape.Crossroads || Landscape.World == null || RoadLine.ChunkSize <= 0) return;
                    var need = __instance.chunksNeeded; if (need == null || need.Count == 0) return;
                    double lo = double.MaxValue, hi = double.MinValue;
                    foreach (var c in need) { if (c.z < lo) lo = c.z; if (c.z > hi) hi = c.z; }
                    long n0 = (long)Math.Floor(lo / RoadLine.ChunkSize) - 1, n1 = (long)Math.Floor(hi / RoadLine.ChunkSize) + 1;
                    Ahead(n0); Ahead(n1);
                }
                catch (Exception e) { Plugin.Once("road ahead", e); }
            }
        }

        static readonly HashSet<long> _ahead = new HashSet<long>();
        static Core.World _aheadWorld;

        static void Ahead(long n)
        {
            var w = Landscape.World;
            if (!ReferenceEquals(w, _aheadWorld)) { _ahead.Clear(); _aheadWorld = w; }
            if (!_ahead.Add(n)) return;
            System.Threading.ThreadPool.QueueUserWorkItem(_ => { try { if (ReferenceEquals(Landscape.World, w)) { RoadLine.Path(n); AheadMade++; } } catch (Exception e) { Plugin.Once("road ahead job", e); } });
        }

        public static int AheadMade;

        public static bool WarmAhead = true;
        public static long Warmed;

        /// The link warm-ups' own few threads, clamp(cores / 4, 1, 3) as TreeGen's: on the thread pool ~170 of them ran at
        /// once in a world's first seconds, and as Wine ignores thread priorities they took the main thread's turns
        /// (more frames over 100 ms, 2026-12-20). Links TLD Revamp is waiting for (LinkReady) go first, then the ones
        /// warmed ahead (PlanFor).
        static class WarmPool
        {
            static readonly System.Collections.Concurrent.ConcurrentQueue<Action> _soon = new System.Collections.Concurrent.ConcurrentQueue<Action>(),
                _later = new System.Collections.Concurrent.ConcurrentQueue<Action>();
            static readonly System.Threading.SemaphoreSlim _work = new System.Threading.SemaphoreSlim(0);
            static int _started;
            public static int Threads => Math.Max(1, Math.Min(3, Environment.ProcessorCount / 4));
            public static void Soon(Action a) { Start(); _soon.Enqueue(a); _work.Release(); }
            public static void Later(Action a) { Start(); _later.Enqueue(a); _work.Release(); }
            static void Start()
            {
                if (System.Threading.Interlocked.CompareExchange(ref _started, 1, 0) != 0) return;
                for (int i = 0; i < Threads; i++)
                    new System.Threading.Thread(Run) { IsBackground = true, Name = "Biomes link warm " + i }.Start();
            }
            static void Run()
            {
                while (true)
                {
                    _work.Wait();
                    if (!_soon.TryDequeue(out var a) && !_later.TryDequeue(out a)) continue;
                    try { a(); } catch (Exception e) { Plugin.Once("link warm pool", e); }
                }
            }
        }

        /// Links whose warm-up was queued, and those whose warm-up finished (this world).
        static readonly ConcurrentDictionary<(long, long, long, long), byte> _warmQueued = new ConcurrentDictionary<(long, long, long, long), byte>(),
            _warmDone = new ConcurrentDictionary<(long, long, long, long), byte>();
        public static long LinkAsks, LinkNotReady;

        /// TerrainSource.LinkCourse (TLD Revamp API 11): the course of the link from dot a to dot b where Biomes plans it,
        /// x, z every 10 m (null: the game's own), for maps and road signs. Worker threads.
        public static double[] LinkCourse(double ax, double az, double bx, double bz)
        {
            if (!WorldChoice.Active) return null;
            bool was = _warming; _warming = true;   // (a map looks far ahead: its plans warm nothing)
            Core.RoadPlan plan;
            try { plan = PlanFor(new Vector3d(ax, 0, az), new Vector3d(bx, 0, bz)); } finally { _warming = was; }
            if (plan == null) return null;
            var xz = new List<double>(); var y = new List<double>();
            ResamplePlan(plan, 10, xz, y);
            return xz.ToArray();
        }

        /// TerrainSource.LinkReady (TLD Revamp API 10): can the link from dot a to dot b be laid now without a cold stall?
        /// Laying it (Build -> Lay) asks a ford dip at every bone, and cold that builds the river grids and the road
        /// tables under them: 0.2-0.6 s on the main thread for a link 40-80 km off (2026-12-20, TLD Revamp's PureRoads
        /// fitting buildings and distant tiles to roads). Not warmed yet: the warm-up (plan, then the ground, colour and
        /// ford dip along it) is queued on a worker, once, and the answer is false until it is done; TLD Revamp then makes
        /// the road in a later frame, the same road. Main-road links of Biomes main-road worlds only: anything else is
        /// ready.
        public static bool LinkReady(double ax, double az, double bx, double bz)
        {
            var w = Landscape.World;
            if (!On || !WarmAhead || w == null || RoadNet.OldCross || !Core.Router.On || !WorldChoice.Active) return true;
            System.Threading.Interlocked.Increment(ref LinkAsks);
            var key = ((long)Math.Round(ax * 10), (long)Math.Round(az * 10), (long)Math.Round(bx * 10), (long)Math.Round(bz * 10));
            if (_warmDone.ContainsKey(key)) return true;
            if (_warmQueued.TryAdd(key, 0))
            {
                var a = new Vector3d(ax, 0, az); var b = new Vector3d(bx, 0, bz);
                WarmPool.Soon(() =>
                {
                    try
                    {
                        if (!ReferenceEquals(Landscape.World, w)) return;
                        _warming = true;   // (its own plan must not queue a second warm-up)
                        Core.RoadPlan plan;
                        try { plan = PlanFor(a, b); } finally { _warming = false; }
                        Warm(w, a, b, plan);
                    }
                    catch (Exception e) { Plugin.Once("link warm", e); }
                    // (done, also after a failure, so no road waits for ever; but never into a newer world, where the same
                    // seed's same key would count as warm while still cold)
                    finally { if (ReferenceEquals(Landscape.World, w)) _warmDone[key] = 0; }
                });
            }
            System.Threading.Interlocked.Increment(ref LinkNotReady);
            return false;
        }

        /// The ground, its colour (biome) and a ford's dip along a link, every BoneM (the plan's way, else the dots' line).
        [ThreadStatic] static bool _warming;
        [ThreadStatic] static int _warmPlans;
        /// A warm-up's lookups can plan its neighbouring chunks' links (their paths), never warm them: a handful. Over
        /// WarmPlansMax it stops (logged once): a chain running away again (the first version planned across the world).
        public const int WarmPlansMax = 200;
        public static int WarmStopped;

        static void Warm(Core.World w, Vector3d a, Vector3d b, Core.RoadPlan plan)
        {
            _warming = true; _warmPlans = 0;
            try
            {
                if (plan != null)
                {
                    for (int i = 0; i < plan.Count && _warmPlans <= WarmPlansMax; i += (int)Math.Max(1, BoneM / Core.Router.Step)) WarmAt(w, plan.X[i], plan.Z[i]);
                }
                else
                {
                    double len = Math.Sqrt((b.x - a.x) * (b.x - a.x) + (b.z - a.z) * (b.z - a.z));
                    for (double t = 0; t <= len && _warmPlans <= WarmPlansMax; t += BoneM) WarmAt(w, a.x + (b.x - a.x) * t / len, a.z + (b.z - a.z) * t / len);
                }
                if (_warmPlans > WarmPlansMax && System.Threading.Interlocked.Increment(ref WarmStopped) == 1)
                    Plugin.Log.LogWarning($"route warm: stopped at {a.x:F0},{a.z:F0} -> {b.x:F0},{b.z:F0} after {_warmPlans} links planned for one warm-up (a runaway chain)");
            }
            catch (Exception e) { Plugin.Once("route warm", e); }
            finally { _warming = false; MaxWarmPlans = Math.Max(MaxWarmPlans, _warmPlans); }
        }

        /// The most links planned for one warm-up so far (tests).
        public static int MaxWarmPlans;

        static void WarmAt(Core.World w, double x, double z)
        {
            double h = w.Height(x, z);
            Landscape.Colour(x, z, h);
            w.Waters.FordDipAt(x, z);
            // the road layer too: laying the link asks the game's biome of every road piece, Biome(pos) = Biome(pos,
            // Height(pos)), and with no road list that height is the road layer (70-80 ms a cold link, 2026-12-20)
            w.RoadHeight(x, z);
            System.Threading.Interlocked.Increment(ref Warmed);
        }

        /// The plans made so far: (a.x, a.z, b.x, b.z) in tenths of a metre, and the plan.
        public static IEnumerable<KeyValuePair<(long, long, long, long), Core.RoadPlan>> Plans()
        {
            foreach (var kv in _plans) if (kv.Value != NoPlan) yield return kv;
        }

        /// A new world: the plans of the last one go.
        public static void Clear() { _plans.Clear(); _warmQueued.Clear(); _warmDone.Clear(); Planned = Unplanned = 0; }

        /// A plan resampled every `step` m along it: x, z pairs and the road's height at each (exactly both ends).
        public static void ResamplePlan(Core.RoadPlan plan, double step, List<double> xz, List<double> y)
        {
            xz.Clear(); y.Clear();
            int n = plan.Count;
            var cum = new double[n];
            for (int i = 1; i < n; i++) { double dx = plan.X[i] - plan.X[i - 1], dz = plan.Z[i] - plan.Z[i - 1]; cum[i] = cum[i - 1] + Math.Sqrt(dx * dx + dz * dz); }
            double total = cum[n - 1];
            int count = Math.Max(1, (int)Math.Round(total / step)), seg = 1;
            for (int k = 0; k <= count; k++)
            {
                double at = total * k / count;
                while (seg < n - 1 && cum[seg] < at) seg++;
                double l = cum[seg] - cum[seg - 1], t = l > 1e-9 ? (at - cum[seg - 1]) / l : 0;
                xz.Add(plan.X[seg - 1] + (plan.X[seg] - plan.X[seg - 1]) * t);
                xz.Add(plan.Z[seg - 1] + (plan.Z[seg] - plan.Z[seg - 1]) * t);
                y.Add(plan.Y[seg - 1] + (plan.Y[seg] - plan.Y[seg - 1]) * t);
            }
        }

        public static List<double> Path(roadGenScript s, roadGenScript.roadClass road)
        {
            Vector3d a = s.chunks[road.chunk1].dots[road.id1].pos, b = s.chunks[road.chunk2].dots[road.id2].pos;
            var plan = RoadNet.On || road.roadType == roadGenScript.roadTypeEmu.mainRoad ? PlanFor(a, b) : null;
            if (plan != null)
            {
                var pl = new List<double>(plan.Count * 2);
                for (int i = 0; i < plan.Count; i++) { pl.Add(plan.X[i]); pl.Add(plan.Z[i]); }
                return pl;
            }
            return GamePath(s, road);
        }

        /// The game's own line of a link, every SampleM.
        public static List<double> GamePath(roadGenScript s, roadGenScript.roadClass road)
        {
            Vector3d a = s.chunks[road.chunk1].dots[road.id1].pos, b = s.chunks[road.chunk2].dots[road.id2].pos;
            double len = Math.Sqrt((b.x - a.x) * (b.x - a.x) + (b.z - a.z) * (b.z - a.z));
            int n = Math.Max(2, (int)Math.Ceiling(len / SampleM));
            var p = new List<double>((n + 1) * 2);
            for (int i = 0; i <= n; i++)
            {
                double t = (double)i / n;
                var q = i == 0 ? a : i == n ? b : s.PointOnRoad(road, new Vector3d(a.x + (b.x - a.x) * t, 0, a.z + (b.z - a.z) * t), false);
                p.Add(q.x); p.Add(q.z);
            }
            if (TestHairpin) Hairpins(p);
            return p;
        }

        /// The test hairpins: where the path passes HairpinZ heading north, it turns right round a hairpin, runs back
        /// south HairpinLeg, turns round a second hairpin and runs north again, then rejoins the path.
        static void Hairpins(List<double> p)
        {
            int k = -1;
            for (int i = 2; i + 2 < p.Count; i += 2)
                if (p[i - 1] < HairpinZ && p[i + 1] >= HairpinZ) { k = i; break; }
            if (k < 0) return;
            double px = p[k], pz = p[k + 1], R = HairpinR, L = HairpinLeg;
            // the road's heading here (forward f, right r): the hairpins are laid out in that frame
            double fx = p[k] - p[k - 2], fz = p[k + 1] - p[k - 1], fl = Math.Sqrt(fx * fx + fz * fz);
            fx /= fl; fz /= fl;
            double rx = fz, rz = -fx;
            // where it rejoins: the path's point 60 m further ahead
            int j = k;
            while (j + 2 < p.Count && (p[j] - px) * fx + (p[j + 1] - pz) * fz < L * 0.5 + 60) j += 2;
            if (j + 2 >= p.Count) return;
            var d = new List<double>();
            // local (u right, v forward) to world
            void Add(double u, double v) { d.Add(px + rx * u + fx * v); d.Add(pz + rz * u + fz * v); }
            void Arc(double cu, double cv, double from, double to)
            {
                int m = (int)Math.Ceiling(Math.Abs(to - from) * R / SampleM);
                for (int i = 1; i <= m; i++) { double ang = from + (to - from) * i / m; Add(cu + R * Math.Cos(ang), cv + R * Math.Sin(ang)); }
            }
            void Line(double u0, double v0, double u1, double v1)
            {
                double l = Math.Sqrt((u1 - u0) * (u1 - u0) + (v1 - v0) * (v1 - v0));
                int m = Math.Max(1, (int)Math.Ceiling(l / SampleM));
                for (int i = 1; i <= m; i++) Add(u0 + (u1 - u0) * i / m, v0 + (v1 - v0) * i / m);
            }
            // heading forward at P: a right-hand hairpin round (R, 0) to heading back at 2R
            Arc(R, 0, Math.PI, 0);
            Line(2 * R, 0, 2 * R, -L);
            // a left-hand hairpin round (3R, -L) to heading forward again at 4R
            Arc(3 * R, -L, Math.PI, 2 * Math.PI);
            // forward, then a gentle bend back onto the path where it rejoins
            double ju = (p[j] - px) * rx + (p[j + 1] - pz) * rz, jv = (p[j] - px) * fx + (p[j + 1] - pz) * fz;
            Line(4 * R, -L, 4 * R, jv - 50);
            int bend = 12;
            for (int i = 1; i <= bend; i++)
            {
                double t = (double)i / bend, sm = t * t * (3 - 2 * t);
                Add(4 * R + (ju - 4 * R) * sm, (jv - 50) + 50 * t);
            }
            p.RemoveRange(k + 2, j - k);
            p.InsertRange(k + 2, d);
        }

        /// The path resampled every `step` metres along it (exactly both ends): x, z pairs, and each point's share of the
        /// path's length (for the height's hold near the dots, as the game's PointOnRoad does by distance along the link).
        public static void Resample(List<double> p, double step, List<double> xz, List<double> share)
        {
            xz.Clear(); share.Clear();
            int n = p.Count / 2;
            var cum = new double[n];
            for (int i = 1; i < n; i++) { double dx = p[2 * i] - p[2 * i - 2], dz = p[2 * i + 1] - p[2 * i - 1]; cum[i] = cum[i - 1] + Math.Sqrt(dx * dx + dz * dz); }
            double total = cum[n - 1];
            int count = Math.Max(1, (int)Math.Round(total / step));
            int seg = 1;
            for (int k = 0; k <= count; k++)
            {
                double at = total * k / count;
                while (seg < n - 1 && cum[seg] < at) seg++;
                double l = cum[seg] - cum[seg - 1], t = l > 1e-9 ? (at - cum[seg - 1]) / l : 0;
                xz.Add(p[2 * seg - 2] + (p[2 * seg] - p[2 * seg - 2]) * t);
                xz.Add(p[2 * seg - 1] + (p[2 * seg + 1] - p[2 * seg - 1]) * t);
                share.Add(total > 0 ? at / total : 0);
            }
        }

        static readonly System.Reflection.FieldInfo _marginMin = AccessTools.Field(typeof(roadGenScript), "startEndHeightMarginMin"),
                                                    _marginMax = AccessTools.Field(typeof(roadGenScript), "startEndHeightMarginMax"),
                                                    _offset = AccessTools.Field(typeof(roadGenScript), "offsetty");

        /// The road's height at a point a share of the way along its link: the road layer there, held to the end dot's
        /// height near each end (as the game's PointOnRoad), plus the generator's offset.
        static double Height(roadGenScript s, Vector3d a, Vector3d b, double x, double z, double share)
        {
            double y = s.terrainSettings != null ? s.terrainSettings.Height(new Vector3d(x, 0, z)) : 0;
            double mn = _marginMin != null ? Convert.ToDouble(_marginMin.GetValue(s)) : 0.1, mx = _marginMax != null ? Convert.ToDouble(_marginMax.GetValue(s)) : 0.25;
            double t = mainscript.Sine01FromLinear01(Mathd.InverseLerp(mn, mx, 0.5 - Math.Abs(share - 0.5)));
            y = Mathd.Lerp(share < 0.5 ? a.y : b.y, y, t);
            if (_offset != null) y += Convert.ToDouble(_offset.GetValue(s));
            return y;
        }

        public static int Built, Failed;

        /// The game's nearest point on a road, for a Biomes main road. It took the nearest of every second element's
        /// middle point and searched only that element and its two neighbours: on a winding road the nearest middle can
        /// be on the other leg of a hairpin, and then the point next to it on this leg was never looked at. Scenery
        /// spaced off the road by it stood on the road (3 rocks on the test hairpins, 2026-12-13). Here every element's
        /// middle counts, and every element whose middle is within an element's length of the nearest is searched; the
        /// rest (between which neighbours, the perpendicular, the slope) is the game's own, unchanged. On a straight
        /// road the answer is the game's.
        [HarmonyPatch(typeof(roadGenScript), nameof(roadGenScript.NearestPointOnRoadBone), new[] { typeof(Vector3d), typeof(roadGenScript.roadClass), typeof(Vector3d), typeof(float) },
            new[] { ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Out, ArgumentType.Out })]
        static class NearestBone
        {
            static bool Prefix(Vector3d _gpos, roadGenScript.roadClass _nearRoad, out Vector3d _perpendicular, out float slope, ref Vector3d __result)
            {
                _perpendicular = Vector3d.zero; slope = 0f;
                if (!NearestOn || !Ours(_nearRoad) || _nearRoad.roadElements == null || _nearRoad.roadElements.Count == 0) return true;
                try { __result = Nearest(_gpos, _nearRoad, out _perpendicular, out slope); return false; }
                catch (Exception e) { Plugin.Once("road nearest", e); return true; }
            }
        }

        /// (off: the game's own search, for comparing)
        public static bool NearestOn = true;

        static Vector3d Nearest(Vector3d gpos, roadGenScript.roadClass road, out Vector3d perpendicular, out float slope)
        {
            var els = road.roadElements;
            // every element's middle: the nearest, and how long an element is (its first to last point)
            double best = double.MaxValue, span = 0;
            for (int i = 0; i < els.Count; i++)
            {
                var b = els[i].bonePos; if (b == null || b.Count == 0) continue;
                double d = Flat(b[b.Count / 2], gpos);
                if (d < best) best = d;
                if (b.Count > 1) span = Math.Max(span, Flat(b[0], b[b.Count - 1]));
            }
            Vector3d p = gpos; int ne = -1, nb = -1; double nd = double.MaxValue;
            for (int i = 0; i < els.Count; i++)
            {
                var b = els[i].bonePos; if (b == null || b.Count == 0) continue;
                if (Flat(b[b.Count / 2], gpos) > best + span) continue;
                for (int k = 0; k < b.Count; k++)
                {
                    double d = Flat(b[k], gpos);
                    if (d < nd) { nd = d; ne = i; nb = k; p = b[k]; }
                }
            }
            // the game's own from here: the neighbour on the point's side, and the point between them
            Vector3d prev = p, next = p;
            if (nb - 1 >= 0) prev = els[ne].bonePos[nb - 1];
            else if (ne - 1 >= 0) prev = els[ne - 1].bonePos[els[ne - 1].bonePos.Count - 1];
            if (ne >= 0)
            {
                if (nb + 1 < els[ne].bonePos.Count) next = els[ne].bonePos[nb + 1];
                else if (ne + 1 < els.Count) next = els[ne + 1].bonePos[1];
            }
            Vector3d toPos = gpos - p, toPrev = prev - p;
            toPos.y = 0.0; toPrev.y = 0.0;
            toPos = toPos.normalized; toPrev = toPrev.normalized;
            Vector3d other = !(Vector3d.Dot(toPos, toPrev) > 0.0) ? next : prev;
            Vector3d a = p, b2 = other, a0 = p, b0 = other, g0 = gpos;
            a0.y = 0.0; b0.y = 0.0; g0.y = 0.0;
            double len = (a0 - b0).magnitude;
            if (len == 0.0) { perpendicular = Vector3d.zero; slope = 0f; return a; }
            perpendicular = Vector3d.Cross((b0 - a0).normalized, Vector3d.up);
            var r = Vector3d.Lerp(b2, a, Vector3d.Project(g0 - b0, (a0 - b0).normalized).magnitude / len);
            slope = Vector3.Angle((Vector3)(b2 - a), Vector3.ProjectOnPlane((Vector3)(b2 - a), Vector3.up));
            return r;
        }

        static double Flat(Vector3d a, Vector3d b) { double dx = a.x - b.x, dz = a.z - b.z; return Math.Sqrt(dx * dx + dz * dz); }

        /// The game's road builder for a Biomes main road link: the road's points every BoneM along Path, in elements
        /// of ten as the game makes them (each element's last point is the next one's first, and the next one's second
        /// point follows straight after), each element registered with its inner chunk and given its biome's road.
        [HarmonyPatch(typeof(roadGenScript.roadClass), nameof(roadGenScript.roadClass.Generate))]
        static class Build
        {
            static bool Prefix(roadGenScript.roadClass __instance, roadGenScript _roadgen)
            {
                if (!Ours(__instance)) return true;
                try { Lay(__instance, _roadgen); Built++; return false; }
                catch (Exception e) { Failed++; Plugin.Once("road route", e); __instance.roadElements.Clear(); return true; }
            }
        }

        /// A ford's dip at a planned road's point: a plan's heights are the road's own, undipped (as RoadLine.RoadY); the
        /// game's unplanned links take the dip from the road layer. Without it a planned road stood 0.4 m over the ford's
        /// water and the creek crossed it dry (2026-12-15, every ford of the forests' planned roads).
        static double FordDip(double x, double z)
        {
            var w = Landscape.World;
            return w != null ? w.Waters.FordDipAt(x, z) : 0;
        }

        static void Lay(roadGenScript.roadClass road, roadGenScript s)
        {
            Vector3d a = s.chunks[road.chunk1].dots[road.id1].pos, b = s.chunks[road.chunk2].dots[road.id2].pos;
            var t0 = System.Diagnostics.Stopwatch.StartNew();
            var xz = new List<double>(); var share = new List<double>(); var py = new List<double>();
            var plan = PlanFor(a, b);
            double planMs = t0.Elapsed.TotalMilliseconds;
            double off = _offset != null ? Convert.ToDouble(_offset.GetValue(s)) : 0;
            if (plan != null) ResamplePlan(plan, BoneM, xz, py); else Resample(Path(s, road), BoneM, xz, share);
            double pathMs = t0.Elapsed.TotalMilliseconds - planMs;
            int n = plan != null ? py.Count : share.Count;
            Vector3d P(int i) => i == 0 ? a : i == n - 1 ? b
                : new Vector3d(xz[2 * i], plan != null ? py[i] + off - FordDip(xz[2 * i], xz[2 * i + 1]) : Height(s, a, b, xz[2 * i], xz[2 * i + 1], share[i]), xz[2 * i + 1]);
            var chunk = s.chunks[road.selfChunk];
            // the link's kind of road (Core.RoadKinds, by its northern dot: a stretch changes at a dot, as a real road
            // changes at a junction); only the pieces' look: the link stays the game's main road
            var look = RoadNet.On ? road.roadType : LookOf(Math.Max(a.z, b.z));   // (crossroads: the road's own kind)
            Terrain = s.terrainSettings;
            roadGenScript.roadElementClass el = null;
            void NewElement(Vector3d at)
            {
                el = new roadGenScript.roadElementClass();
                road.roadElements.Add(el);
                s.UpdInnerChunk(at, chunk, road, road.selfID);
                if (s.terrainSettings != null)
                {
                    int biome = s.terrainSettings.GetBiomeInt(at);
                    el.biome = biome;
                    el.roadID = itemdatabase.s.RoadID(s.terrainSettings.GetBiomeIntNoSnow(at), biome == 1, look);
                }
            }
            NewElement(a);
            el.bonePos.Add(a);
            for (int i = 1; i < n; i++)
            {
                var q = P(i);
                if (i < n - 1 && el.bonePos.Count >= 10)
                {
                    el.bonePos.Add(q);
                    NewElement(q);
                    el.bonePos.Add(q);
                    if (i + 1 < n - 1) { i++; el.bonePos.Add(P(i)); }
                    continue;
                }
                el.bonePos.Add(q);
            }
            if (s.temporaryHeightSmoothing) SmoothHeights(road, a, b);
            road.generated = true;
            double ms = t0.Elapsed.TotalMilliseconds;
            LayMs += ms; if (ms > LayMaxMs) LayMaxMs = ms;
            if (Trace && ms > 10) Plugin.Log.LogInfo($"route: laid {a.x:F0},{a.z:F0} -> {b.x:F0},{b.z:F0} ({(plan != null ? "planned" : "game's")}) in {ms:F0} ms: plan {planMs:F0}, path {pathMs:F0}, bones {ms - planMs - pathMs:F0}, {road.roadElements.Count} pieces");
        }

        /// Tests (with Trace): the game's road generator's slow steps (over 30 ms), logged with where the player is.
        [HarmonyLib.HarmonyPatch(typeof(roadGenScript), "Upd2")]
        static class TimeUpd2
        {
            [HarmonyLib.HarmonyPrefix] static void Pre(out System.Diagnostics.Stopwatch __state) { __state = Trace ? System.Diagnostics.Stopwatch.StartNew() : null; }
            [HarmonyLib.HarmonyPostfix] static void Post(System.Diagnostics.Stopwatch __state)
            {
                if (__state == null || __state.ElapsedMilliseconds < 30) return;
                var p = mainscript.s != null && mainscript.s.player != null ? mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position) : default;
                Plugin.Log.LogInfo($"route: roadGen Upd2 {__state.ElapsedMilliseconds} ms at z {p.z:F0}");
            }
        }

        /// Time spent laying links (ms, all and the longest one).
        public static double LayMs, LayMaxMs;

        /// The main road's look at a link whose northern dot is at z: the game's road type whose pieces it gets.
        public static roadGenScript.roadTypeEmu LookOf(double northDotZ)
        {
            var w = Landscape.World;
            int k = w == null ? Core.RoadKinds.Main : Core.RoadKinds.At(w.Seed, northDotZ - 1);
            return k == Core.RoadKinds.Side ? roadGenScript.roadTypeEmu.sideRoad : k == Core.RoadKinds.Empty ? roadGenScript.roadTypeEmu.sideRoadEmpty : roadGenScript.roadTypeEmu.mainRoad;
        }

        /// The main map's terrain settings, for the far road's biome look (FarRoad), kept from the last link laid.
        public static terrainGenSettings Terrain;

        /// The game's temporaryHeightSmoothing, as its Generate does it (off in the beta's maps).
        static void SmoothHeights(roadGenScript.roadClass road, Vector3d a, Vector3d b)
        {
            double lo = Math.Min(a.y, b.y), hi = Math.Max(a.y, b.y);
            if (lo == hi) return;
            double mid = (a.y + b.y) * 0.5, span = hi - lo;
            foreach (var el in road.roadElements)
                for (int k = 0; k < el.bonePos.Count; k++)
                {
                    var v = el.bonePos[k];
                    v.y = Mathd.Lerp(mid - span * 0.5, mid + span * 0.5, Mathd.InverseLerp(lo, hi, v.y));
                    el.bonePos[k] = v;
                }
        }

        public static string Stats => "{\"built\":" + Built + ",\"failed\":" + Failed + ",\"hairpin\":" + (TestHairpin ? "true" : "false") + "}";
    }
}
