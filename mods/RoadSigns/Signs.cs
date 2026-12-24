using System;
using System.Collections.Generic;
using System.Diagnostics;
using RoadSigns.Core;
using TLDRevamp.Multiplayer;
using UnityEngine;

namespace RoadSigns
{
    /// The signs around the player: at every mouth of a side road on the main road within BuildM, a fingerpost on the side
    /// road's right as you turn in, a few metres in, its plate pointing along the side road and saying what you get
    /// following that road (Core.Routes). Built once its route is known (the road chunks it runs through are loaded into
    /// the graph first), removed beyond RemoveM. Each machine builds its own from the same atlas: nothing is shared but
    /// (later) the route numbers.
    public static class Signs
    {
        /// Mouth signs are built well ahead along the main road (side roads can be 2-4 km apart): a 700 m radius left
        /// whole stretches of the main road without a sign, and the walk/plate work started only just before the
        /// junction. Intersection signs stay close to the player (bounded work).
        public static float BuildM = 3500f, RemoveM = 4200f, InM = 11f, AsideM = 6.5f, EveryS = 0.5f;
        /// The big sign on the main road stands this far before its intersection, its middle this far right of the road.
        public static float BigBeforeM = 250f, BigLeastM = 70f, BigAsideM = 9.5f;
        public static float JunctionBuildM = 700f, JunctionRemoveM = 1100f, JunctionBeforeM = 13f, JunctionAsideM = 6.5f;
        /// Side-road signs are white (asked for 2026-12-20); the other looks stay for comparison shots.
        public static SignLook Look = SignLook.White;
        public static double LastTickMs, MaxTickMs, MaxBuildMs, BuildMsSum;
        public static long Builds, Over1, Over4, Ticks, TickOver1, TickOver4, GcSteps;
        public static double MaxBuildNoGcMs, MaxTickNoGcMs;
        /// The last steps over 4 ms: what, how long, and how many seconds into the world (a one-off at the start is a
        /// first use; a steady cost shows all along).
        public static readonly List<string> SlowLog = new List<string>();
        static float _worldStart;
        static readonly string[] KindNames = { "walk", "picture", "post", "model", "place", "add" };
        /// What the Mono heap did during a slow step: grown (the allocator took more memory from the system) and how
        /// much was allocated.
        static string Heap(long heap0, long used0)
        {
            long dh = UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong() - heap0, du = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong() - used0;
            return " (heap " + (dh / 1024) + " KB, used " + (du / 1024) + " KB)";
        }
        static void Slow(string what, double ms)
        {
            if (SlowLog.Count >= 60) SlowLog.RemoveAt(0);
            SlowLog.Add(what + " " + ms.ToString("F1") + " ms at " + (Time.realtimeSinceStartup - _worldStart).ToString("F0") + " s");
        }
        static readonly Queue<Sign> Waiting = new Queue<Sign>();

        public enum SignKind { Mouth, Junction, Big }
        public sealed class Sign
        {
            public SignKind Kind;
            public long Mouth; public Link First; public Walk Walk; public SignModel Model;
            /// Intersection sign: the junction dot, the approach branch it stands beside, the outgoing branch toward
            /// Route 1, the route distance back to Route 1, the signed turn and the board's facing (toward the driver).
            public long At; public Link Approach, Out; public double BackM, TurnDeg; public Vector3 FaceDir;
            public bool HasPos;
            /// Its route being followed (a few links a frame), and the route of the road it ends at (EndsAtRoad).
            public Walker Walker, EndWalker;
            public double Gx, Gy, Gz; public Vector3 Dir;
            public GameObject Go;
            /// Its plate's renderer (Retro sets its light every frame).
            public Renderer Plate;
            public string Why = ""; public bool Failed;
            /// The big sign: where along the main road it stands (Road, from its dot From, M metres), the farthest it may
            /// stand from here on (a rock hid it farther out), and how often its view was looked at again.
            public Link Road; public long From; public double M, MaxBefore = double.MaxValue; public int Looks; public float LookAt; public bool Anywhere;
            /// Where a map puts its route's number (150 m along its side road from the mouth, or halfway if shorter).
            public double Ax = double.NaN, Az;
            /// Made over frames: its walk and place (step 0), each face's picture (1, 2), the post (3).
            public int Step;
            public RenderTexture Left, Right;
        }
        public static readonly Dictionary<(long, (long, long)), Sign> All = new Dictionary<(long, (long, long)), Sign>();
        static readonly Dictionary<long, (Link Out, double Dist, List<JunctionWay> Ways)> JunctionCache = new Dictionary<long, (Link, double, List<JunctionWay>)>();
        static float _at;
        static int _world = -1;

        /// A sign whose making failed: out of the way, so the others are still made. It is not tried again until it is out of
        /// reach and back.
        public static void Fault()
        {
            if (Waiting.Count == 0) return;
            var w = Waiting.Dequeue();
            w.Failed = true; w.Why = "failed: see the log";
        }

        public static void Tick()
        {
            AtlasGraph.Check();
            if (!AtlasGraph.Ready || mainscript.s == null || mainscript.s.player == null) { Clear(); return; }
            if (RoadAtlas.World != _world) { Clear(); _world = RoadAtlas.World; _worldStart = Time.realtimeSinceStartup; }
            // follow the game's floating origin every frame
            foreach (var s in All.Values)
                if (s.Go != null) s.Go.transform.position = mainscript.UnityPosFromGlobal(new Vector3d(s.Gx, s.Gy, s.Gz));
            // one piece of work a frame: the scan (every EveryS), else a chunk into the graph, else one step of one sign
            // (a part of its route walk, what it says, its place, a face's picture, the post)
            bool scan = Time.realtimeSinceStartup >= _at;
            long heap0 = UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong(), used0 = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
            var c0 = CpuClock.On && !scan ? CpuClock.Now() : default;
            if (!scan && AtlasGraph.Pump()) { Kind(5, AtlasGraph.AddMsLast); Cpu(c0, AtlasGraph.AddMsLast, out string cs); if (AtlasGraph.AddMsLast > 2.0) Slow("add" + Heap(heap0, used0) + cs, AtlasGraph.AddMsLast); if (Noise) { NoiseStep(); if (_noiseLast > 1.0) Slow("noise", _noiseLast); } return; }
            if (!scan && Waiting.Count > 0)
            {
                var bs = Stopwatch.StartNew();
                int gc0 = GC.CollectionCount(0);
                var w = Waiting.Peek();
                if (w.Go != null || !All.ContainsValue(w)) Waiting.Dequeue();
                else if (Make(w)) Waiting.Dequeue();
                else if (w.Step == 0 && w.Why != "") { Waiting.Dequeue(); }   // waiting for chunks or ground: asked again by the scan
                double bm = bs.Elapsed.TotalMilliseconds; if (bm > MaxBuildMs) MaxBuildMs = bm; BuildMsSum += bm; Builds++;
                // a garbage collection during the step is the whole game's, not the step's: counted apart
                if (GC.CollectionCount(0) != gc0) { if (bm > 1.0) GcSteps++; }
                else { Cpu(c0, bm, out string cs); if (bm > 1.0) Over1++; if (bm > 4.0) Over4++; if (bm > 2.0) Slow(KindNames[_lastKind] + Heap(heap0, used0) + cs, bm); if (bm > MaxBuildNoGcMs) MaxBuildNoGcMs = bm; Kind(_lastKind, bm); }
            }
            // the control runs every frame, after this frame's own work (it samples the same seconds as the steps)
            if (Noise) { NoiseStep(); if (_noiseLast > 1.0) Slow("noise", _noiseLast); }
            if (!scan) return;
            _at = Time.realtimeSinceStartup + EveryS;
            var sw = Stopwatch.StartNew();
            int tgc0 = GC.CollectionCount(0);
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            RoadAtlas.ChunkAt(me.x, me.z, out int pi, out int pj);
            for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++) AtlasGraph.Ask(pi + a, pj + b);
            var g = AtlasGraph.Graph;
            for (int a = -1; a <= 1; a++)
                for (int b = -1; b <= 1; b++)
                {
                    if (!AtlasGraph.MainNodes.TryGetValue((pi + a, pj + b), out var mains)) continue;
                    foreach (var n in mains)
                    {
                        if (!g.Pos(n, out double x, out double z) || Dist(x, z, me) > BuildM) continue;
                        if (!g.Complete(n, out var need)) { AtlasGraph.Ask(need.i, need.j); continue; }
                        bool side = false;
                        foreach (var l in g.At(n))
                        {
                            if (l.Main) continue;
                            var key = (n, l.Key);
                            if (!All.TryGetValue(key, out var s)) All[key] = s = new Sign { Kind = SignKind.Mouth, Mouth = n, First = l };
                            if (s.Go == null && !s.Failed && !Waiting.Contains(s)) Waiting.Enqueue(s);
                            side = true;
                        }
                        // and before it, on each side of the main road, the big sign for the drivers coming in there
                        if (side) foreach (var l in g.At(n))
                        {
                            if (!l.Main) continue;
                            var key = (n, l.Key);
                            if (!All.TryGetValue(key, out var s)) All[key] = s = new Sign { Kind = SignKind.Big, At = n, Approach = l };
                            if (s.Go == null && !s.Failed && !Waiting.Contains(s)) Waiting.Enqueue(s);
                        }
                    }
                }
            // side-road junctions: a board on every approach that has an outgoing arm back to Route 1
            for (int a = -1; a <= 1; a++)
                for (int b = -1; b <= 1; b++)
                {
                    int ci = pi + a, cj = pj + b;
                    if (!g.HasChunk(ci, cj)) continue;
                    foreach (var n in g.NodesIn(ci, cj))
                    {
                        if (g.OnMain(n) || !g.Pos(n, out double x, out double z) || Dist(x, z, me) > JunctionBuildM) continue;
                        if (!JunctionCache.TryGetValue(n, out var plan))
                        {
                            if (!g.Complete(n, out var need)) { AtlasGraph.Ask(need.i, need.j); continue; }
                            if (g.At(n).Count < 3) continue;
                            var ways = new List<JunctionWay>();
                            if (!Routes.JunctionWays(g, n, ways, out bool waits, out var jneed)) { if (waits) AtlasGraph.Ask(jneed.i, jneed.j); continue; }
                            plan = (ways[0].Out, ways[0].Distance, ways);
                            JunctionCache[n] = plan;
                        }
                        foreach (var w in plan.Ways)
                        {
                            var key = (n, w.Approach.Key);
                            if (!All.TryGetValue(key, out var s)) All[key] = s = new Sign
                            {
                                Kind = SignKind.Junction, At = n, Approach = w.Approach, Out = w.Out,
                                BackM = w.Distance, TurnDeg = w.TurnDeg
                            };
                            if (s.Go == null && !s.Failed && !Waiting.Contains(s)) Waiting.Enqueue(s);
                        }
                    }
                }
            var gone = new List<(long, (long, long))>();
            foreach (var kv in All)
            {
                double remove = kv.Value.Kind == SignKind.Junction ? JunctionRemoveM : RemoveM;
                if (!g.Pos(kv.Key.Item1, out double x, out double z) || Dist(x, z, me) > remove)
                {
                    if (kv.Value.Go != null) UnityEngine.Object.Destroy(kv.Value.Go);
                    Drop(kv.Value);
                    gone.Add(kv.Key);
                }
            }
            foreach (var k in gone) All.Remove(k);
            LookAgain(me);
            LastTickMs = sw.Elapsed.TotalMilliseconds; if (LastTickMs > MaxTickMs) MaxTickMs = LastTickMs;
            Ticks++;
            if (GC.CollectionCount(0) != tgc0) { if (LastTickMs > 1.0) GcSteps++; }
            else { if (LastTickMs > 1.0) TickOver1++; if (LastTickMs > 4.0) { TickOver4++; Slow("tick", LastTickMs); } if (LastTickMs > MaxTickNoGcMs) MaxTickNoGcMs = LastTickMs; }
        }

        /// The probe's control: in frames with no work, the same small piece of work (~0.1 ms) timed, to show how often
        /// the main thread itself goes over 1 ms here (other threads, the machine), whatever the step.
        public static bool Noise, NoiseAlloc;
        static double _noiseLast;
        /// With CpuClock on: steps (sign steps and adds; the noise control apart) over 1 ms and not, each with or without
        /// a context switch of the main thread during it, and their CPU time.
        public static long SlowSwitched, SlowClean, FastSwitched, FastClean, NoiseSlowSwitched, NoiseSlowClean, NoiseFastSwitched, NoiseFastClean;
        public static double SlowCpuMs, SlowWallMs;
        static void Cpu(CpuClock.Mark c0, double wallMs, out string text, bool noise = false)
        {
            text = "";
            if (!CpuClock.On) return;
            var c1 = CpuClock.Now();
            bool sw = CpuClock.Switched(c0, c1), slow = wallMs > 1.0;
            if (noise) { if (slow) { if (sw) NoiseSlowSwitched++; else NoiseSlowClean++; } else { if (sw) NoiseFastSwitched++; else NoiseFastClean++; } return; }
            if (slow) { if (sw) SlowSwitched++; else SlowClean++; SlowWallMs += wallMs; if (c0.Cpu100ns >= 0 && c1.Cpu100ns >= 0) SlowCpuMs += (c1.Cpu100ns - c0.Cpu100ns) / 10000.0; }
            else { if (sw) FastSwitched++; else FastClean++; }
            text = " [" + CpuClock.Delta(c0, c1) + "]";
        }
        static object _keep; static string _keepS;
        public static long NoiseCount, NoiseOver1;
        public static double NoiseMax;
        static double _sink;
        static void NoiseStep()
        {
            var t = Stopwatch.StartNew();
            double a = 0; for (int k = 1; k < 20000; k++) a += Math.Sqrt(k);
            _sink = a;
            // the allocating control: about what a sign step allocates (lists, small objects, a string)
            if (NoiseAlloc) { for (int k = 0; k < 20; k++) { var l = new List<(long, double)>(64); l.Add((k, a)); _keep = l; } _keepS = "x" + a.ToString("F1"); }
            double ms = t.Elapsed.TotalMilliseconds; _noiseLast = ms; NoiseCount++; if (ms > 1.0) NoiseOver1++; if (ms > NoiseMax) NoiseMax = ms;
        }

        static double Dist(double x, double z, Vector3d p) => Math.Sqrt((x - p.x) * (x - p.x) + (z - p.z) * (z - p.z));

        /// One step of making a sign (true: done, or nothing more to do now): its route followed to the end (loading the
        /// chunks it needs first) and its place on the loaded ground, then a face's picture, the other's, the post.
        static bool Make(Sign s)
        {
            var t0 = Stopwatch.StartNew();
            // one picture per face, drawn only when no sign has one saying the same (most signs: both faces alike)
            if (s.Step == 1) { s.Left = SignArt.Render(Face(s, true), Look); s.Step = 2; Clock(1, t0); return false; }
            if (s.Step == 2)
            {
                if (s.Kind != SignKind.Mouth) { s.Step = 3; return false; }   // their backs are bare
                long drawn = SignArt.Drawn;
                s.Right = SignArt.Render(Face(s, false), Look);
                s.Step = 3; Clock(1, t0);
                if (SignArt.Drawn != drawn) return false;   // drawn now: the post next frame
            }
            if (s.Step == 3)
            {
                var pos = mainscript.UnityPosFromGlobal(new Vector3d(s.Gx, s.Gy, s.Gz));
                s.Go = s.Kind == SignKind.Big ? SignPost.BuildBig(pos, s.FaceDir, s.Left) : s.Kind == SignKind.Junction
                    ? SignPost.BuildBoard(pos, s.FaceDir, s.Left)
                    : SignPost.Build(pos, s.Dir, s.Left, s.Right, Look);
                s.Plate = s.Go.transform.Find("plate")?.GetComponent<Renderer>();
                s.Left = s.Right = null; s.Step = 0; s.Why = "built";
                if (s.Kind == SignKind.Mouth) Along(s.First, s.Mouth, 150.0, out s.Ax, out s.Az);
                Clock(2, t0);
                return true;
            }
            return Prepare(s, t0);
        }

        /// The model as one face's readers see it: a loop for them when the route meets the main road again behind them.
        /// A reader of the face left of the way in comes along the main road from that side; which way along the main
        /// road that is, against where the route rejoins it (Walk.Route1Dir: +1 the way the main road's links run).
        internal static SignModel Face(Sign s, bool leftOfWayIn)
        {
            var m = s.Model;
            if (s.Kind == SignKind.Big) return m;
            // an intersection board speaks to the driver coming up to it alone. (Its back had the same with the arrow
            // mirrored: at a junction of five roads four boards could be read from one spot, three of them wrong there.)
            if (s.Kind == SignKind.Junction) return m;
            if (m.End != RouteEnd.Rejoins || s.Walk.Route1Dir == 0) return m;
            // the main road's direction at the mouth, the way its links run (A to B)
            Link fwd = null, back = null;
            foreach (var l in AtlasGraph.Graph.At(s.Mouth)) if (l.Main) { if (l.A == s.Mouth) fwd = l; else back = l; }
            double tx, tz;
            if (fwd != null) fwd.Leaving(s.Mouth, 100, out tx, out tz);
            else if (back != null) { back.Leaving(s.Mouth, 100, out tx, out tz); tx = -tx; tz = -tz; }
            else return m;
            double dx = s.Dir.x, dz = s.Dir.z;
            double sx = leftOfWayIn ? -dz : dz, sz = leftOfWayIn ? dx : -dx;     // the readers' side
            // they come from their side and go on past the mouth: along the main road away from their side
            double along = -(sx * tx + sz * tz);       // > 0: they travel the way the links run
            bool ahead = along >= 0 ? s.Walk.Route1Dir > 0 : s.Walk.Route1Dir < 0;
            if (ahead) return m;
            var c = (SignModel)m.Clone(); c.Loop = true;
            return c;
        }

        /// The longest step of each kind: its route walk (0), a plate picture (1), the post (2), what it says (3), its
        /// place (4).
        public static readonly double[] MaxStepMs = new double[6];
        /// How long a frame's share of a route walk may take (ms): a long route is hundreds of links, several
        /// milliseconds in one frame (2026-12-20), so it is followed over frames.
        public static double WalkBudgetMs = 0.4;
        static void Clock(int kind, Stopwatch t) { double ms = t.Elapsed.TotalMilliseconds; if (ms > MaxStepMs[kind]) MaxStepMs[kind] = ms; _lastKind = kind; }
        static int _lastKind;
        /// Steps over 1 ms by kind (0 walk, 1 picture, 2 post, 3 what it says, 4 place, 5 a chunk into the graph) and
        /// how many of each kind ran.
        public static readonly long[] KindOver1 = new long[6], KindCount = new long[6];
        static void Kind(int kind, double ms) { KindCount[kind]++; if (ms > 1.0) KindOver1[kind]++; }

        static bool Prepare(Sign s, Stopwatch t0)
        {
            s.Why = "";
            var g = AtlasGraph.Graph;
            if (s.Kind == SignKind.Big) return PrepareBig(s, g, t0);
            if (s.Kind == SignKind.Junction)
            {
                if (s.Model == null) { s.Model = SignModel.JunctionFrom(s.BackM, s.TurnDeg); Clock(3, t0); return false; }
                try { if (!PlaceJunction(s)) return false; s.Step = 1; return false; }
                finally { Clock(4, t0); }
            }
            // one part a frame: the walk (itself over as many frames as it needs), then what the sign says, then its place
            if (s.Walk == null)
            {
                if (s.Walker == null) s.Walker = new Walker(g, s.Mouth, s.First);
                bool stopped = Walk(s.Walker, t0);
                Clock(0, t0);
                if (!stopped) return false;                       // more of it next frame
                if (!s.Walker.Done) { Waits(s, s.Walker.Walk.Need); return false; }
                s.Walk = s.Walker.Walk; s.Walker = null;
                return false;
            }
            if (s.Model == null)
            {
                try
                {
                    string endsAt = null;
                    if (s.Walk.End == RouteEnd.EndsAtRoad)
                    {
                        // the road it stops at: the straightest one there, its route's number (its route followed over
                        // frames as well)
                        if (s.EndWalker == null)
                        {
                            var last = s.Walk.Links[s.Walk.Links.Count - 1];
                            long at = s.Walk.Links.Count > 1 ? Shared(s.Walk.Links[s.Walk.Links.Count - 2], last) : s.Mouth;
                            long end = last.Other(at);
                            foreach (var l in g.At(end)) if (l != last && !l.Main) { s.EndWalker = new Walker(g, end, l); break; }
                        }
                        if (s.EndWalker != null)
                        {
                            if (!s.EndWalker.Done)
                            {
                                if (!Walk(s.EndWalker, t0)) return false;
                                if (!s.EndWalker.Done) { Waits(s, s.EndWalker.Walk.Need); return false; }
                                return false;                         // its number next frame
                            }
                            int en = RouteNumbers.Get(s.EndWalker.Walk.Id);
                            if (en == 0) { s.Why = "waiting for the host's number of the road it ends at"; return false; }
                            endsAt = en.ToString();
                        }
                    }
                    int number = RouteNumbers.Get(s.Walk.Id);
                    if (number == 0) { s.Why = "waiting for the host's number"; return false; }
                    s.Model = SignModel.From(s.Walk, number.ToString(), endsAt);
                    s.EndWalker = null;
                    return false;
                }
                finally { Clock(3, t0); }
            }
            try
            {
                if (!Place(s)) return false;
                s.Step = 1;
                return false;
            }
            finally { Clock(4, t0); }
        }

        /// The big sign: its place first (it says how far ahead the intersection is), then what its side roads' own signs
        /// say, once those are known.
        static bool PrepareBig(Sign s, RoadGraph g, Stopwatch t0)
        {
            if (!s.HasPos) { PlaceBig(s, g); Clock(4, t0); return false; }
            var roads = new List<(SignModel m, bool ahead, double saving, (long, long) key)>();
            foreach (var l in g.At(s.At))
            {
                if (l.Main) continue;
                if (!All.TryGetValue((s.At, l.Key), out var o) || o.Model == null || o.Walk == null) { s.Why = "waiting for its side roads"; return false; }
                var m = (SignModel)o.Model.Clone();
                bool ahead = Advance.Ahead(s.At, s.Approach, o.Walk);
                m.Turn = Advance.Turn(s.At, s.Approach, l);
                m.Loop = o.Walk.End == RouteEnd.Rejoins && o.Walk.Route1Dir != 0 && !ahead;
                roads.Add((m, ahead, m.Saving, l.Key));
            }
            // the best shortcut on top, the rest as their links are numbered (the same on every machine); three at most
            roads.Sort((a, b) => Routes.CmpKey(a.key, b.key));
            int best = Advance.Best(roads.ConvertAll(r => (r.ahead, r.saving)));
            if (best > 0) { var r = roads[best]; roads.RemoveAt(best); roads.Insert(0, r); }
            if (roads.Count > 3) roads.RemoveRange(3, roads.Count - 3);
            s.Model = new SignModel { Route = "1", Roads = roads.ConvertAll(r => r.m).ToArray(), Best = best >= 0 ? 0 : -1, AheadM = (int)Math.Round(s.BackM / 50.0) * 50 };
            s.Step = 1;
            Clock(3, t0);
            return false;
        }

        /// Where the big sign goes: about BigBeforeM before the intersection along the main road, right of the drivers
        /// coming in, clear of the side roads and other signs, on ground near the road's height.
        static bool PlaceBig(Sign s, RoadGraph g)
        {
            s.Why = "no room beside the main road";
            for (double want = BigBeforeM; want >= BigLeastM; want -= 30)
            {
                if (want > s.MaxBefore) continue;
                double m0 = want;
                if (!Advance.Back(g, s.At, s.Approach, ref m0, 60.0, BigLeastM, out var link, out long from, out double m, out bool waits, out var need))
                {
                    if (waits) { AtlasGraph.Ask(need.i, need.j); s.Why = "waiting for chunk " + need; }
                    return false;
                }
                if (!RoadPoint(link, from, m, BigAsideM, true, out double fx, out double fz, out double dx, out double dz)) continue;
                if (!RoadPoint(link, from, m, 0, true, out double rx, out double rz, out _, out _)) continue;
                if (MainDist(g, fx, fz) < BigAsideM - 1.5 || NearOtherSign(s, fx, fz, 9.0)) continue;
                bool onRoad = false;
                foreach (var l in g.At(s.At)) if (!l.Main && PathDist(l, fx, fz) < SignPost.BigL / 2f + 5.0) onRoad = true;
                if (onRoad) continue;
                if (!Ground(rx, rz, out double roadY) || !Ground(fx, fz, out double y)) { s.Why = "ground not loaded"; return false; }
                // a building, a rock or a steep bank there: nearer the intersection
                if (Math.Abs(y - roadY) > 3.0) continue;
                // seen from the road: a rock or a building between the drivers and the board, and it goes nearer
                if (!s.Anywhere && Hidden(link, from, m, fx, Math.Max(y, roadY - 0.5), fz, dx, dz)) { s.Why = "hidden from the road"; continue; }
                s.Gx = fx; s.Gy = Math.Max(y, roadY - 0.5); s.Gz = fz; s.HasPos = true;
                s.FaceDir = new Vector3((float)dx, 0, (float)dz);
                s.BackM = m0; s.Road = link; s.From = from; s.M = m;
                s.Why = "";
                return true;
            }
            // hidden wherever it could stand: its usual place then, and it stays there
            if (s.Why == "hidden from the road" || s.Looks > 0) { s.MaxBefore = double.MaxValue; s.Looks = MaxLooks; s.Anywhere = true; }
            return false;
        }

        /// The game puts its rocks down after the ground, so a sign can stand before the rock in front of it does: near the
        /// player its view is looked at again, and a hidden sign goes nearer the intersection. One sign a scan.
        const int MaxLooks = 5;
        static void LookAgain(Vector3d me)
        {
            float now = Time.realtimeSinceStartup;
            foreach (var s in All.Values)
            {
                if (s.Kind != SignKind.Big || s.Go == null || s.Looks >= MaxLooks || now < s.LookAt || Dist(s.Gx, s.Gz, me) > 600) continue;
                s.LookAt = now + 2f; s.Looks++;
                if (!Hidden(s.Road, s.From, s.M, s.Gx, s.Gy, s.Gz, s.FaceDir.x, s.FaceDir.z, s.Go.transform)) return;
                UnityEngine.Object.Destroy(s.Go);
                s.Go = null; s.Plate = null; s.Model = null; s.Step = 0; s.HasPos = false;
                s.MaxBefore = s.BackM - 20; s.Looks = 1;
                Waiting.Enqueue(s);
                return;
            }
        }

        /// Whether something stands between a driver 45 or 90 m before the board and its lower half (each side of it).
        static bool Hidden(Link link, long from, double m, double x, double y, double z, double dx, double dz, Transform own = null)
        {
            foreach (double back in new[] { 45.0, 90.0 })
            {
                if (!RoadPoint(link, from, m + back, 2.0, true, out double ex, out double ez, out _, out _) || !Ground(ex, ez, out double ey)) continue;
                var eye = mainscript.UnityPosFromGlobal(new Vector3d(ex, ey + 1.4, ez));
                foreach (double side in new[] { -SignPost.BigL * 0.4, SignPost.BigL * 0.4 })
                {
                    var to = mainscript.UnityPosFromGlobal(new Vector3d(x + dz * side, y + SignPost.BigY - SignPost.BigH * 0.3, z - dx * side));
                    if (Physics.Linecast(eye, to, out var hit, ~0, QueryTriggerInteraction.Ignore) && hit.distance > 6f
                        && hit.rigidbody == null && (own == null || !hit.transform.IsChildOf(own))) return true;      // (not a car on the road)
                }
            }
            return false;
        }

        internal static bool Ground(double x, double z, out double y)
        {
            y = 0;
            var up = mainscript.UnityPosFromGlobal(new Vector3d(x, 0, z));
            if (!Physics.Raycast(new Vector3(up.x, 3000f, up.z), Vector3.down, out var hit, 6000f, ~0, QueryTriggerInteraction.Ignore)) return false;
            y = mainscript.GlobalFromUnityPos(hit.point).y;
            return true;
        }

        /// The distance from (x, z) to link l.
        internal static double PathDist(Link l, double x, double z)
        {
            double best = double.MaxValue;
            var p = l.Path;
            for (int k = 2; k < p.Length; k += 2)
            {
                double ax = p[k - 2], az = p[k - 1], ddx = p[k] - ax, ddz = p[k + 1] - az, l2 = ddx * ddx + ddz * ddz;
                double t = l2 > 0 ? Math.Max(0, Math.Min(1, ((x - ax) * ddx + (z - az) * ddz) / l2)) : 0;
                double ex = ax + ddx * t - x, ez = az + ddz * t - z;
                best = Math.Min(best, Math.Sqrt(ex * ex + ez * ez));
            }
            return best;
        }

        /// A walk followed until it stops (true: finished, or waiting for a chunk) or this frame's share is used.
        static bool Walk(Walker w, Stopwatch t0)
        {
            while (t0.Elapsed.TotalMilliseconds < WalkBudgetMs) if (w.Step(2)) return true;
            return false;
        }

        static void Waits(Sign s, (int i, int j) need)
        {
            AtlasGraph.Ask(need.i, need.j);
            s.Why = "waiting for chunk " + need + ": " + AtlasGraph.Why(need.i, need.j);
        }

        static long Shared(Link a, Link b) => a.A == b.A || a.A == b.B ? a.A : a.B;


        /// A point `m` metres along link l from dot `from`, its direction there, and the point `aside` metres to the
        /// right of that direction (in the x/z plane).
        static bool RoadPoint(Link l, long from, double m, double aside, bool rightOfTravelTowardsFrom, out double fx, out double fz, out double dx, out double dz)
        {
            var path = l.Path; int cnt = path.Length / 2; bool fromA = l.A == from;
            double walked = 0; double px = 0, pz = 0; dx = dz = 0; bool found = false;
            for (int k = 1; k < cnt; k++)
            {
                int i0 = fromA ? k - 1 : cnt - k, i1 = fromA ? k : cnt - k - 1;
                double ax = path[i0 * 2], az = path[i0 * 2 + 1], bx = path[i1 * 2], bz = path[i1 * 2 + 1];
                double seg = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                if (walked + seg >= m && seg > 0) { double t = (m - walked) / seg; px = ax + (bx - ax) * t; pz = az + (bz - az) * t; dx = (bx - ax) / seg; dz = (bz - az) / seg; found = true; break; }
                walked += seg;
            }
            if (!found) { fx = fz = 0; return false; }
            // direction leaving `from`: right of that is (dz, -dx); right of travelling toward `from` is (-dz, dx)
            double rx = rightOfTravelTowardsFrom ? -dz : dz, rz = rightOfTravelTowardsFrom ? dx : -dx;
            fx = px + rx * aside; fz = pz + rz * aside;
            return true;
        }

        /// Where the post goes: InM along the side road from its mouth, AsideM to its right as you turn in, and kept
        /// clear of the main road; on the loaded ground (false until it is loaded there).
        static bool Place(Sign s)
        {
            bool groundMiss = false;
            for (double inM = InM; inM <= InM + 40; inM += 6)
            {
                if (!RoadPoint(s.First, s.Mouth, inM, AsideM, false, out double fx, out double fz, out double dx, out double dz)) return false;
                if (MainDist(AtlasGraph.Graph, fx, fz) < 8.0) continue;
                if (NearOtherSign(s, fx, fz, 3.2)) continue;
                var up = mainscript.UnityPosFromGlobal(new Vector3d(fx, 0, fz));
                if (!Physics.Raycast(new Vector3(up.x, 3000f, up.z), Vector3.down, out var hit, 6000f, ~0, QueryTriggerInteraction.Ignore)) { groundMiss = true; continue; }
                var gpos = mainscript.GlobalFromUnityPos(hit.point);
                s.Gx = fx; s.Gy = gpos.y; s.Gz = fz; s.HasPos = true;
                s.Dir = new Vector3((float)dx, 0, (float)dz);
                return true;
            }
            s.Why = groundMiss ? "ground not loaded" : "no room beside the main road";
            return false;
        }

        /// Where an intersection sign goes: JunctionBeforeM before the junction along its approach road, JunctionAsideM
        /// to the driver's right, clear of the main road and of mouth signs; the board faces the approaching driver.
        static bool PlaceJunction(Sign s)
        {
            // the arrow tip's way (leaving the junction along the outgoing arm), and the local approach direction
            s.Out.Leaving(s.At, 50.0, out double ox, out double oz);
            s.Dir = new Vector3((float)ox, 0, (float)oz);
            s.Approach.Leaving(s.At, 50.0, out double alx, out double alz);
            s.FaceDir = new Vector3((float)alx, 0, (float)alz);
            bool groundMiss = false;
            for (double before = JunctionBeforeM; before <= JunctionBeforeM + 42; before += 6)
            {
                if (before > s.Approach.Length * 0.5 + 0.5) break;
                if (!RoadPoint(s.Approach, s.At, before, JunctionAsideM, true, out double fx, out double fz, out _, out _)) break;
                if (MainDist(AtlasGraph.Graph, fx, fz) < 8.0) continue;
                if (NearMouthSign(fx, fz, 4.5) || NearOtherSign(s, fx, fz, 3.2)) continue;
                var up = mainscript.UnityPosFromGlobal(new Vector3d(fx, 0, fz));
                if (!Physics.Raycast(new Vector3(up.x, 3000f, up.z), Vector3.down, out var hit, 6000f, ~0, QueryTriggerInteraction.Ignore)) { groundMiss = true; continue; }
                var gpos = mainscript.GlobalFromUnityPos(hit.point);
                s.Gx = fx; s.Gy = gpos.y; s.Gz = fz; s.HasPos = true;
                return true;
            }
            s.Why = groundMiss ? "ground not loaded" : "no room beside the junction road";
            return false;
        }

        /// Another sign already placed this close (avoid overlapping posts when two branches meet).
        static bool NearOtherSign(Sign self, double x, double z, double tol)
        {
            double tol2 = tol * tol;
            foreach (var o in All.Values)
            {
                if (o == self || !o.HasPos) continue;
                double dx = o.Gx - x, dz = o.Gz - z;
                if (dx * dx + dz * dz < tol2) return true;
            }
            return false;
        }

        /// A route sign, a direction board or a big sign this close.
        internal static bool NearAny(double x, double z, double tol) => NearOtherSign(null, x, z, tol);

        /// Whether a main-road mouth sign would stand this close (a junction just off the main road must not overlap it).
        static bool NearMouthSign(double x, double z, double tol)
        {
            var g = AtlasGraph.Graph;
            RoadAtlas.ChunkAt(x, z, out int ci, out int cj);
            double reach = 90.0 + tol, reach2 = reach * reach, tol2 = tol * tol;
            for (int i = ci - 1; i <= ci + 1; i++)
                for (int j = cj - 1; j <= cj + 1; j++)
                    if (AtlasGraph.MainNodes.TryGetValue((i, j), out var mains))
                        foreach (var n in mains)
                        {
                            if (!g.Pos(n, out double mx, out double mz)) continue;
                            double mdx = mx - x, mdz = mz - z;
                            if (mdx * mdx + mdz * mdz > reach2) continue;
                            foreach (var l in g.At(n))
                            {
                                if (l.Main) continue;
                                for (double inM = InM; inM <= InM + 40; inM += 6)
                                {
                                    if (!RoadPoint(l, n, inM, AsideM, false, out double px, out double pz, out _, out _)) break;
                                    double dx = px - x, dz = pz - z;
                                    if (dx * dx + dz * dz < tol2) return true;
                                }
                            }
                        }
            return false;
        }

        /// The distance from (x, z) to the main road (its links at the main dots of the 3 x 3 chunks around).
        static double MainDist(RoadGraph g, double x, double z)
        {
            double best = double.MaxValue;
            RoadAtlas.ChunkAt(x, z, out int ci, out int cj);
            for (int i = ci - 1; i <= ci + 1; i++)
            for (int j = cj - 1; j <= cj + 1; j++)
            if (AtlasGraph.MainNodes.TryGetValue((i, j), out var mains))
                foreach (var n in mains)
                    foreach (var l in g.At(n))
                    {
                        if (!l.Main) continue;
                        var p = l.Path;
                        for (int k = 2; k < p.Length; k += 2)
                        {
                            double ax = p[k - 2], az = p[k - 1], bx = p[k], bz = p[k + 1], ddx = bx - ax, ddz = bz - az, l2 = ddx * ddx + ddz * ddz;
                            double t = l2 > 0 ? Math.Max(0, Math.Min(1, ((x - ax) * ddx + (z - az) * ddz) / l2)) : 0;
                            double qx = ax + ddx * t - x, qz = az + ddz * t - z;
                            best = Math.Min(best, Math.Sqrt(qx * qx + qz * qz));
                        }
                    }
            return best;
        }

        /// The menu's warm-up: one made-up sign through the walk, what it says and its place (the ground isn't there: it
        /// stops at the ray), then its faces; the route numbers it took are given back.
        internal static string WarmSteps(long mouth, Link first)
        {
            var s = new Sign { Mouth = mouth, First = first };
            var t = Stopwatch.StartNew();
            var mark = RouteNumbers.Mark();
            try
            {
                for (int k = 0; k < 40 && s.Step == 0; k++) { s.Why = ""; t.Restart(); Prepare(s, t); }   // each a frame's share
                if (s.Model != null) { Face(s, true); Face(s, false); }
                Kind(0, 0); Clock(0, t);
                return (s.Walk != null ? s.Walk.End.ToString() : "no walk") + (s.Model != null ? ", said" : ", not said") + (s.Why != "" ? " (" + s.Why + ")" : "");
            }
            catch (Exception e) { return "failed: " + e.Message; }
            finally { RouteNumbers.Restore(mark); }
        }

        /// The menu's warm-up: an intersection sign's model, faces and place once.
        internal static string WarmJunction(long at, Link approach, Link back, double distance, double turnDeg)
        {
            var s = new Sign { Kind = SignKind.Junction, At = at, Approach = approach, Out = back, BackM = distance, TurnDeg = turnDeg };
            var t = Stopwatch.StartNew();
            try
            {
                for (int k = 0; k < 20 && s.Step == 0; k++) { s.Why = ""; t.Restart(); Prepare(s, t); }
                if (s.Model != null) { Face(s, true); Face(s, false); }
                return s.Model != null ? "junction said" + (s.Why != "" ? " (" + s.Why + ")" : "") : "junction not said";
            }
            catch (Exception e) { return "failed: " + e.Message; }
        }

        /// The menu's warm-up: the scan's collections (by their real key types) used once and emptied.
        internal static void WarmScan(long n)
        {
            var g = AtlasGraph.Graph;
            if (AtlasGraph.MainNodes.TryGetValue((0, 0), out var mains))
                foreach (var d in mains)
                {
                    g.Pos(d, out _, out _); g.Complete(d, out _);
                    foreach (var l in g.At(d))
                    {
                        if (l.Main) continue;
                        var key = (d, l.Key);
                        if (!All.TryGetValue(key, out var s)) All[key] = s = new Sign { Kind = SignKind.Mouth, Mouth = d, First = l };
                        if (s.Go == null && !s.Failed && !Waiting.Contains(s)) Waiting.Enqueue(s);
                        All.ContainsValue(s);
                    }
                }
            var gone = new List<(long, (long, long))>();
            foreach (var kv in All) gone.Add(kv.Key);
            foreach (var k in gone) All.Remove(k);
            if (Waiting.Count > 0) Waiting.Peek();
            Waiting.Clear(); All.Clear();
        }

        /// For other mods (the Head Unit's map, by reflection): every built sign's route number and where a map puts it,
        /// as (x, z, number) triples.
        public static double[] Anchors()
        {
            var list = new List<double>();
            foreach (var s in All.Values)
                if (s.Go != null && s.Walk != null && !double.IsNaN(s.Ax) && s.Model != null && int.TryParse(s.Model.Route, out int n))
                { list.Add(s.Ax); list.Add(s.Az); list.Add(n); }
            return list.ToArray();
        }

        /// The point `m` metres along link l from dot `from` (halfway if it is shorter than twice that).
        static void Along(Link l, long from, double m, out double x, out double z)
        {
            var p = l.Path; int cnt = p.Length / 2; bool fromA = l.A == from;
            m = Math.Min(m, l.Length / 2);
            double walked = 0; x = p[fromA ? 0 : p.Length - 2]; z = p[fromA ? 1 : p.Length - 1];
            for (int k = 1; k < cnt; k++)
            {
                int i0 = fromA ? k - 1 : cnt - k, i1 = fromA ? k : cnt - k - 1;
                double ax = p[i0 * 2], az = p[i0 * 2 + 1], bx = p[i1 * 2], bz = p[i1 * 2 + 1];
                double seg = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                if (walked + seg >= m && seg > 0) { double t = (m - walked) / seg; x = ax + (bx - ax) * t; z = az + (bz - az) * t; return; }
                walked += seg; x = bx; z = bz;
            }
        }

        /// Every cost counter back to zero.
        public static void ResetCosts()
        {
            LastTickMs = MaxTickMs = MaxBuildMs = BuildMsSum = 0; Builds = Over1 = Over4 = Ticks = TickOver1 = TickOver4 = GcSteps = 0;
            MaxBuildNoGcMs = MaxTickNoGcMs = 0; SlowLog.Clear(); _worldStart = Time.realtimeSinceStartup;
            Array.Clear(MaxStepMs, 0, MaxStepMs.Length); Array.Clear(KindOver1, 0, KindOver1.Length); Array.Clear(KindCount, 0, KindCount.Length);
            NoiseCount = NoiseOver1 = 0; NoiseMax = 0;
            SlowSwitched = SlowClean = FastSwitched = FastClean = NoiseSlowSwitched = NoiseSlowClean = NoiseFastSwitched = NoiseFastClean = 0;
            SlowCpuMs = SlowWallMs = 0;
        }

        public static void Clear()
        {
            Waiting.Clear(); JunctionCache.Clear();
            foreach (var s in All.Values) { if (s.Go != null) UnityEngine.Object.Destroy(s.Go); Drop(s); }
            All.Clear();
        }

        /// Every sign made again (a new look).
        public static void Rebuild() { foreach (var s in All.Values) { if (s.Go != null) UnityEngine.Object.Destroy(s.Go); s.Go = null; s.Step = 0; Drop(s); } }

        /// A sign's pictures made but not on a post yet.
        static void Drop(Sign s)
        {
            SignArt.Release(s.Left); SignArt.Release(s.Right);
            s.Left = s.Right = null;
        }
    }
}
