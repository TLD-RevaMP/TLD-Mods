using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace Biomes
{
    /// Where the main road runs, before the road generator gets there: the landforms shape themselves around it (passes
    /// through mountains, no mesa on the road, flatter dunes beside it), at any distance and on worker threads.
    ///
    /// A Biomes world runs on TLD Revamp's "main road only" layout: in each 10 km road chunk (x = 0) the game puts 2 to 4
    /// dots, the southmost and northmost on x = 0, and the road runs from one to the next with some sideways noise
    /// (a few hundred m). The dots come from the game's own seeded random per chunk, so a hidden copy of the map's road
    /// generator (never placed, never connected) makes exactly the dots the real one will make, on every machine: the
    /// road's line is then the line through them, in order from south to north.
    ///
    /// The ground must never depend on what happens to be loaded (two players would get different heights), so the
    /// line comes only from this copy, never from the real generator.
    /// Tests: where the main road's lazily built tables cost time (a cache miss: the lock's wait plus the build), on the
    /// main thread and elsewhere, built here or waited for (another thread built it meanwhile). Counts while
    /// TileProf.On. Bridge: get Biomes.RoadProf.Json.
    public static class RoadProf
    {
        public const int Path = 0, MainDots = 1, Dots = 2, FineBlock = 3, OtherBlock = 4, N = 5;
        static readonly string[] Names = { "path", "mainDots", "dots", "fineBlock", "otherBlock" };
        // (nested: a path's build makes dots, a block's corners make paths) a "built here" bit per depth
        [ThreadStatic] static int _depth;
        [ThreadStatic] static uint _built;
        // [main/other][built/waited][kind]
        static readonly long[] _ticks = new long[2 * 2 * N], _calls = new long[2 * 2 * N];
        public static long Miss() { if (_depth < 31) _depth++; _built &= ~(1u << _depth); return TileProf.On ? System.Diagnostics.Stopwatch.GetTimestamp() : 0; }
        public static void MarkBuilt() => _built |= 1u << _depth;
        /// (FrameLog) the main thread's ticks so far in builds (built: true) or waits behind the lock (false), all kinds.
        public static long MainTicks(bool built)
        {
            long t = 0; int o = built ? 0 : N;
            for (int i = 0; i < N; i++) t += Interlocked.Read(ref _ticks[o + i]);
            return t;
        }
        [ThreadStatic] static double _atX, _atZ;
        public static void At(double x, double z) { _atX = x; _atZ = z; }
        public static void Done(int kind, long t0)
        {
            bool built = ((_built >> _depth) & 1) != 0;
            int depth = _depth;
            if (_depth > 0) _depth--;
            if (t0 == 0) return;
            long dt = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            if (built && depth == 1) Who(kind, dt);
            int k = ((Thread.CurrentThread.ManagedThreadId == TileProf.MainThread ? 0 : 1) * 2 + (built ? 0 : 1)) * N + kind;
            Interlocked.Add(ref _ticks[k], dt); Interlocked.Increment(ref _calls[k]);
        }
        public static string Reset() { Array.Clear(_ticks, 0, _ticks.Length); Array.Clear(_calls, 0, _calls.Length); lock (_who) { _who.Clear(); _whoSeen = 0; } return "ok"; }

        /// Who builds the tables (outermost builds, any thread): every WhoEvery-th build's stack, its first three frames
        /// outside RoadLine/RoadProf/RoadWarm-free helpers (Biomes' or the game's), with the time of all builds reusing
        /// that answer per thread. Bridge: get Biomes.RoadProf.WhoJson.
        public static int WhoEvery = 5;
        static readonly System.Collections.Generic.Dictionary<string, long[]> _who = new System.Collections.Generic.Dictionary<string, long[]>();
        static long _whoSeen;
        /// (FrameLog, main thread only) this frame's builds by caller: ticks.
        public static readonly System.Collections.Generic.Dictionary<string, long> FrameWho = new System.Collections.Generic.Dictionary<string, long>();
        [ThreadStatic] static string _whoLast;
        static void Who(int kind, long dt)
        {
            if (Thread.CurrentThread.ManagedThreadId == TileProf.MainThread) _whoLast = null;
            if (_whoLast == null || Interlocked.Increment(ref _whoSeen) % WhoEvery == 0)
            {
                var sb = new System.Text.StringBuilder(Thread.CurrentThread.ManagedThreadId == TileProf.MainThread ? "main: " : "other: ");
                int n = 0;
                try
                {
                    var st = new System.Diagnostics.StackTrace(2, false);
                    for (int i = 0; i < st.FrameCount && n < 8; i++)
                    {
                        var m = st.GetFrame(i)?.GetMethod();
                        var t = m?.DeclaringType;
                        string tn = t != null ? t.Name : m?.Name ?? "?";
                        if (tn == "RoadLine" || tn == "RoadProf" || tn.StartsWith("<")) continue;
                        if (n++ > 0) sb.Append(" < ");
                        sb.Append(tn).Append('.').Append(m?.Name);
                    }
                }
                catch (Exception e) { sb.Append("stack failed ").Append(e.GetType().Name); }
                _whoLast = sb.ToString();
            }
            string key = Names[kind] + " " + _whoLast;
            // where (blocks): the 10 km chunk along the road and 2 km across, for the main thread's builds
            if ((kind == FineBlock || kind == OtherBlock) && Thread.CurrentThread.ManagedThreadId == TileProf.MainThread)
                key += $" @z{Math.Floor(_atZ / 10000)} x{Math.Floor(_atX / 2000) * 2}";
            lock (_who)
            {
                if (!_who.TryGetValue(key, out var a)) _who[key] = a = new long[2];
                a[0]++; a[1] += dt;
            }
            if (Thread.CurrentThread.ManagedThreadId == TileProf.MainThread)
            {
                FrameWho.TryGetValue(key, out long had);
                FrameWho[key] = had + dt;
            }
        }
        /// {"kind main|other: A.M < B.M": [builds, ms], ...}, most time first.
        public static string WhoJson
        {
            get
            {
                double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                var sb = new System.Text.StringBuilder("{");
                lock (_who)
                {
                    var keys = new System.Collections.Generic.List<string>(_who.Keys);
                    keys.Sort((a, b) => _who[b][1].CompareTo(_who[a][1]));
                    for (int i = 0; i < keys.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        sb.Append('"').Append(keys[i].Replace("\"", "'")).Append("\":[").Append(_who[keys[i]][0]).Append(',').Append((_who[keys[i]][1] * f).ToString("F1", ci)).Append(']');
                    }
                }
                return sb.Append('}').ToString();
            }
        }
        /// {"main built":{"path":[calls, ms], ...}, "main waited":..., "other built":..., "other waited":...}
        public static string Json
        {
            get
            {
                var sb = new System.Text.StringBuilder("{");
                string[] parts = { "main built", "main waited", "other built", "other waited" };
                double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                for (int p = 0; p < 4; p++)
                {
                    if (p > 0) sb.Append(',');
                    sb.Append('"').Append(parts[p]).Append("\":{");
                    for (int i = 0; i < N; i++)
                    {
                        if (i > 0) sb.Append(',');
                        sb.Append('"').Append(Names[i]).Append("\":[").Append(_calls[p * N + i]).Append(',').Append((_ticks[p * N + i] * f).ToString("F1", ci)).Append(']');
                    }
                    sb.Append('}');
                }
                return sb.Append('}').ToString();
            }
        }
    }

    public static class RoadLine
    {
        static roadGenScript _shadow;
        /// Tests: chunks whose road points were drawn before the game had set the world's seed (must stay 0).
        public static long WrongSeed; public static string WrongSeedBy = "";
        static readonly object _lock = new object();
        static readonly ConcurrentDictionary<long, double[]> _chunks = new ConcurrentDictionary<long, double[]>();
        static double _chunkSize = 10000;
        public static long ChunksMade;

        /// At the map's start (main thread): a copy of its road generator's dot settings, in main-road-only mode.
        public static void Start(mapSettingScript ms, bool crossroads = false)
        {
            Stop();
            var real = ms != null && ms.roadGens != null && ms.roadGens.Count > 0 ? ms.roadGens[0] : null;
            if (real == null) return;
            var go = new GameObject("BiomesRoadLine") { hideFlags = HideFlags.HideAndDontSave };
            go.SetActive(false);   // never Awake, never Start: only UpdDotChunk is called, by hand
            UnityEngine.Object.DontDestroyOnLoad(go);
            var s = go.AddComponent<roadGenScript>();
            s.mapSetting = ms;
            s.terrainSettings = null;   // no heights: only where the dots are
            s.hasMainRoad = true;
            // crossroads worlds (Landscape.Crossroads): every road, side roads too; TLD Revamp's ChunkLinks fix (a patch on
            // ConnectDots) gives this copy the same third chunk per link as every player's real generator
            Cross = crossroads;   // from the world's pick: TLD Revamp sets the real generator's mode after this
            s.hasSideRoad = Cross;
            s.emptySideRoadChance = real.emptySideRoadChance;
            s.chunkSize = real.chunkSize;
            s.minDotCount = real.minDotCount;
            s.maxDotCount = real.maxDotCount;
            s.marginPercent = real.marginPercent;
            s.minDistPercent = real.minDistPercent;
            s.maxTries = real.maxTries;
            s.temporaryHeightSmoothing = real.temporaryHeightSmoothing;
            s.temporaryMaxHeightDifference = real.temporaryMaxHeightDifference;
            s.offsetty = 0;
            _offset = real.offsetty;
            _holdMin = Field(real, "startEndHeightMarginMin", 0.1); _holdMax = Field(real, "startEndHeightMarginMax", 0.25);
            if (s.chunks == null) s.chunks = new Dictionary<Vector3d, roadGenScript.dotChunkClass>();
            _chunkSize = real.chunkSize;
            _next = s;
        }

        /// The new world's road and its land (setWorld) go out together, under the lock the paths are made in, and nothing
        /// worked out before that is kept: with the road known and the land not yet, a path was made without its plan.
        public static void Publish(Action setWorld)
        {
            lock (_lock) { _shadow = _next; _next = null; setWorld(); Forget(); }
        }
        static roadGenScript _next;

        static void Forget()
        {
            _epoch++;   // before the clearing: see Keep
            _chunks.Clear(); _mainDots.Clear();
            _paths.Clear(); _cross.Clear(); _fields.Clear(); _nets.Clear(); RoadNet.Clear(); RoadRoute.Clear(); FarRoad.Clear();
            _fine.Clear(); _coarse.Clear(); _fineY.Clear(); _held.Clear(); _fineB.Clear();
        }

        public static void Stop()
        {
            lock (_lock)
            {
                if (_shadow != null) UnityEngine.Object.Destroy(_shadow.gameObject);
                if (_next != null) UnityEngine.Object.Destroy(_next.gameObject);
                _shadow = _next = null; Cross = false;
                Forget();
                ChunksMade = 0; PathsMade = 0; PathError = "";
            }
        }

        public static bool Ready => _shadow != null;
        public static double ChunkSize => _chunkSize;

        /// The dots of main-road chunk n (centre z = n * chunk size), as x, z pairs from south to north.
        /// The line through the road generator's own dots (the main road's general line, whatever way the road itself
        /// takes between them): its x at z, and how far in z the nearest dot is. NaN until the road is known.
        [ThreadStatic] static bool _inDotLine;
        static volatile bool _dotLineSeen;
        public static (double x, double gap) DotLine(double z)
        {
            if (!Exact || _shadow == null || _inDotLine) return (double.NaN, 1e9);
            _inDotLine = true;
            if (RoadRoute.Trace && !_dotLineSeen) { _dotLineSeen = true; Plugin.Log.LogInfo($"road line: first dot line at z {z:F0} on thread {Thread.CurrentThread.ManagedThreadId}"); }
            try { return DotLineAt(z); }
            finally { _inDotLine = false; }
        }

        /// The z of the main road's dots either side of z (the link z is on), NaN where not known.
        public static (double z0, double z1) DotLink(double z)
        {
            if (!Exact || _shadow == null || _inDotLine) return (double.NaN, double.NaN);
            _inDotLine = true;
            try { DotLineAt(z, out double z0, out double z1); return (z0, z1); }
            finally { _inDotLine = false; }
        }

        static (double x, double gap) DotLineAt(double z) => DotLineAt(z, out _, out _);

        static (double x, double gap) DotLineAt(double z, out double z0, out double z1)
        {
            long n = (long)Math.Floor(z / _chunkSize + 0.5);
            double bz = double.MinValue, bx = 0, az = double.MaxValue, ax = 0;
            for (long c = n - 1; c <= n + 1; c++)
            {
                var d = MainDots(c);
                if (d == null) continue;
                for (int i = 0; i + 1 < d.Length; i += 2)
                {
                    double dz = d[i + 1];
                    if (dz <= z && dz > bz) { bz = dz; bx = d[i]; }
                    if (dz >= z && dz < az) { az = dz; ax = d[i]; }
                }
            }
            z0 = bz == double.MinValue ? double.NaN : bz; z1 = az == double.MaxValue ? double.NaN : az;
            if (bz == double.MinValue && az == double.MaxValue) return (double.NaN, 1e9);
            if (bz == double.MinValue) return (ax, az - z);
            if (az == double.MaxValue) return (bx, z - bz);
            double t = az > bz ? (z - bz) / (az - bz) : 0;
            return (bx + (ax - bx) * t, Math.Min(z - bz, az - z));
        }

        static readonly ConcurrentDictionary<long, double[]> _mainDots = new ConcurrentDictionary<long, double[]>();

        /// The dots of chunk n the main road goes through (x, z pairs, south to north): the ends of the chunk's main-road
        /// links as the game joins them (ConnectDots, as Path). Not every dot: a chunk has dots off the main road too, and
        /// the Extreme Peaks' valley followed them, swinging ~2 km off the road (2026-12-14).
        public static double[] MainDots(long n)
        {
            if (_mainDots.TryGetValue(n, out var d)) return d;
            long t0 = RoadProf.Miss(); try { return MainDotsRaw(n); } finally { RoadProf.Done(RoadProf.MainDots, t0); }
        }
        static double[] MainDotsRaw(long n)
        {
            if (_mainDots.TryGetValue(n, out var d)) return d;
            lock (_lock)
            {
                if (_mainDots.TryGetValue(n, out d)) return d;
                RoadProf.MarkBuilt();
                var s = _shadow;
                if (s == null) return null;
                if (s.mapSetting != null && s.mapSetting.seed != WorldChoice.Seed) { WrongSeed++; WrongSeedBy = "chunk " + n + " seed " + s.mapSetting.seed + " thread " + Thread.CurrentThread.ManagedThreadId + " " + Environment.StackTrace; }
                var key = new Vector3d(0, 0, n * _chunkSize);
                bool had = s.chunks.TryGetValue(key, out var kept);
                s.chunks.Remove(key);
                var ts = s.terrainSettings;
                s.terrainSettings = null;
                var dots = new List<Vector3d>();
                try
                {
                    s.UpdDotChunk(key);
                    if (s.chunks.TryGetValue(key, out var c0) && c0.dots.Count > 0)
                    {
                        s.ConnectDots(key, key, c0.dots, c0.dots, null, key);
                        var seen = new HashSet<int>();
                        void Add(roadGenScript.roadClass r)
                        {
                            // (chunk keys by place: == on the game's Vector3d is not its dictionary's Equals, and matched nothing)
                            if (Same(r.chunk1, key) && r.id1 < c0.dots.Count && seen.Add(r.id1)) dots.Add(c0.dots[r.id1].pos);
                            if (Same(r.chunk2, key) && r.id2 < c0.dots.Count && seen.Add(r.id2)) dots.Add(c0.dots[r.id2].pos);
                        }
                        if (c0.mainRoad.Count > 0) foreach (int i in c0.mainRoad) Add(c0.roads[i]);
                        else foreach (var r in c0.roads) if (r.roadType == roadGenScript.roadTypeEmu.mainRoad) Add(r);
                        // a chunk with one dot (no links inside): that dot is the road's
                        if (dots.Count == 0 && c0.dots.Count == 1) dots.Add(c0.dots[0].pos);
                    }
                }
                finally
                {
                    s.terrainSettings = ts;
                    s.chunks.Remove(key);
                    if (had) s.chunks[key] = kept;
                }
                dots.Sort((a, b) => a.z.CompareTo(b.z));
                d = new double[dots.Count * 2];
                for (int i = 0; i < dots.Count; i++) { d[2 * i] = dots[i].x; d[2 * i + 1] = dots[i].z; }
                _mainDots[n] = d;
                return d;
            }
        }

        static bool Same(Vector3d a, Vector3d b) => Math.Abs(a.x - b.x) < 0.5 && Math.Abs(a.z - b.z) < 0.5;

        public static double[] Dots(long n)
        {
            if (_chunks.TryGetValue(n, out var d)) return d;
            long t0 = RoadProf.Miss(); try { return DotsRaw(n); } finally { RoadProf.Done(RoadProf.Dots, t0); }
        }
        static double[] DotsRaw(long n)
        {
            if (_chunks.TryGetValue(n, out var d)) return d;
            lock (_lock)
            {
                if (_chunks.TryGetValue(n, out d)) return d;
                RoadProf.MarkBuilt();
                var s = _shadow;
                if (s == null) return null;
                var key = new Vector3d(0, 0, n * _chunkSize);
                s.chunks.Remove(key);
                // the dots' places only: without the height lookup (a dot's height asks the land, the Extreme Peaks' land
                // asks for the dot line, and that asked for these dots again: the world froze at its start, 2026-12-14)
                var ts = s.terrainSettings;
                s.terrainSettings = null;
                try { s.UpdDotChunk(key); }
                finally { s.terrainSettings = ts; }
                var dots = new List<Vector3d>();
                if (s.chunks.TryGetValue(key, out var chunk)) foreach (var dot in chunk.dots) dots.Add(dot.pos);
                s.chunks.Remove(key);
                dots.Sort((a, b) => a.z.CompareTo(b.z));
                d = new double[dots.Count * 2];
                for (int i = 0; i < dots.Count; i++) { d[2 * i] = dots[i].x; d[2 * i + 1] = dots[i].z; }
                _chunks[n] = d;
                ChunksMade++;
                return d;
            }
        }

        /// The distance (m) from x/z to the main road: its exact path (Path) where it is known, else the line through
        /// the dots. Before the map has started: the distance to x = 0.
        public static double Distance(double x, double z)
        {
            // one point's height asks several times (landform, region blend, canyon cut, road blend, colour): the last
            // answer per thread (2026-12-09: a height cost 28-40 us, an exact distance 4.7)
            if (_memo && _memoEpoch == _epoch && x == _mx && z == _mz) return _md;
            int epoch = _epoch;
            double d = Measure(x, z);
            _mx = x; _mz = z; _md = d; _memo = true; _memoEpoch = epoch;
            return d;
        }

        [ThreadStatic] static double _mx, _mz, _md;
        [ThreadStatic] static bool _memo;
        /// A new world: forget each thread's last answer (another road).
        static volatile int _epoch;

        /// Keep what a thread worked out, unless the world it began in is gone (epoch: _epoch as it began): threads of the
        /// world before go on for a moment while the next one starts, and what they kept then was used in the next world.
        static void Keep<T>(ConcurrentDictionary<long, T> d, long key, T v, int epoch) { d[key] = v; if (epoch != _epoch) d.TryRemove(key, out _); }
        [ThreadStatic] static int _memoEpoch;

        static double Measure(double x, double z)
        {
            if (Exact && _shadow != null && Cross) return Grid ? FieldDistance(x, z) : ExactDistance(x, z, CrossFar);
            if (Exact && _shadow != null)
            {
                double coarse = DotDistance(x, z);
                if (coarse > FarM) return coarse;   // far off: the path's few hundred m of wander hardly matter there
                if (Grid) return GridDistance(x, z);
                return ExactDistance(x, z, coarse);
            }
            return DotDistance(x, z);
        }

        /// The road distance from a grid: exact at the corners of its cells, built lazily in blocks of BlockCells and
        /// kept, bilinear in between (continuous; at most ~half a cell off at the road's centre, where no landform
        /// reacts to tens of metres). 2026-12-09 on the bench: the exact query cost ~4.7 us, a height 2-3 times as much
        /// as with the dot line, and new ground took 11.5 s to build after a jump against 7.7.
        public static volatile bool Grid = true;
        /// Fine cells near the road, coarse ones farther out (the distance is smooth there: a coarse cell is as good),
        /// switching where the coarse grid says NearM (both within well under a metre there).
        public const double FineM = 20, CoarseM = 100, NearM = 600;
        const int BlockCells = 20;
        static readonly ConcurrentDictionary<long, float[]> _fine = new ConcurrentDictionary<long, float[]>(), _coarse = new ConcurrentDictionary<long, float[]>();
        public static long BlocksMade;

        static double GridDistance(double x, double z)
        {
            double d = Interp(_coarse, CoarseM, x, z, CornerDistance);
            return d > NearM ? d : Interp(_fine, FineM, x, z, CornerDistance);
        }

        /// The distance to the nearest road's exact path (no grid: tests).
        public static double ExactDist(double x, double z) => ExactDistance(x, z, Cross ? CrossFar : DotDistance(x, z));

        static double CornerDistance(double x, double z)
        {
            if (!Cross) return ExactDistance(x, z, DotDistance(x, z));
            // the straight links bound the search: the road is within LinkWander of them. Beyond 5 km the land reacts to
            // no road distance any more (the widest: a mountain pass, 4 km), so the link distance stands for it there
            // (2026-12-09: unbounded searches far from roads made a crossroads world run at 8 fps)
            double u = LinkDistance(x, z);
            if (u > 5000) return u;
            double best = u + LinkWander;
            foreach (var p in Near(x, z))
                if (p != null && p != RoadPath.None) best = Math.Min(best, p.Distance(x, z, best));
            return best;
        }

        /// The distance on a field's edge: from the point alone, so both fields get the same. Which chunks' paths can matter
        /// is told by their links (NetOf, cheap): planning every road two chunks away cost seconds of loading.
        static double EdgeDistance(double x, double z)
        {
            long m = (long)Math.Floor(x / _chunkSize + 0.5), n = (long)Math.Floor(z / _chunkSize + 0.5);
            // (a chunk holds its links up and right: those two below or left of an edge can still reach it)
            Span<double> line = stackalloc double[16]; double u = CrossFar;
            for (int c = 0; c < 16; c++)
            {
                var l = NetOf(m - 2 + c / 4, n - 2 + c % 4).Links; double d = double.MaxValue;
                for (int k = 0; k + 3 < l.Length; k += 4) d = Math.Min(d, Segment(x, z, l[k], l[k + 1], l[k + 2], l[k + 3]));
                line[c] = d; u = Math.Min(u, d);
            }
            if (u > EdgeReach) return u;
            double best = u + LinkWander;
            for (int c = 0; c < 16; c++)
            {
                if (line[c] - LinkWander > best) continue;
                var p = CrossPath(m - 2 + c / 4, n - 2 + c % 4);
                if (p != null && p != RoadPath.None) best = Math.Min(best, p.Distance(x, z, best));
            }
            return best;
        }
        /// Past this the land reacts to no road any more (the widest: a mountain pass, 4 km), its wander included.
        const double EdgeReach = 4700;

        const double LinkWander = 700;

        /// Crossroads: the distance to the nearest road's straight link between its dots (9 chunks around).
        static double LinkDistance(double x, double z)
        {
            double best = CrossFar;
            foreach (var p in Near(x, z))
            {
                if (p == null || p == RoadPath.None) continue;
                var l = p.Links;
                for (int i = 0; i + 3 < l.Length; i += 4) best = Math.Min(best, Segment(x, z, l[i], l[i + 1], l[i + 2], l[i + 3]));
            }
            return best;
        }

        /// Crossroads worlds: a point with no road path in reach counts as this far from a road.
        const double CrossFar = 8000;
        public static bool Cross;

        /// A height or blend grid cell whose corners differ by more than this (per FineM of cell) is not interpolated:
        /// worked out exactly (distance grids change by metres across a cell, and keep their interpolation).
        const float InterpExactAbove = 0.6f;

        static double Interp(ConcurrentDictionary<long, float[]> blocks, double cell, double x, double z, Func<double, double, double> exact, bool exactWhereUneven = false)
        {
            double block = cell * BlockCells;
            long bx = (long)Math.Floor(x / block), bz = (long)Math.Floor(z / block);
            long key = bx * 4000037L + bz;
            int m = BlockCells + 1;
            if (!blocks.TryGetValue(key, out var g))
            {
                int epoch = _epoch; long tb = RoadProf.Miss(); RoadProf.MarkBuilt(); RoadProf.At(x, z);
                g = new float[m * m];
                for (int j = 0; j < m; j++)
                    for (int i = 0; i < m; i++)
                    {
                        double px = bx * block + i * cell, pz = bz * block + j * cell;
                        g[j * m + i] = (float)exact(px, pz);
                    }
                if (blocks.Count > 30000) blocks.Clear();   // ~50 MB at most; rebuilt on demand
                Keep(blocks, key, g, epoch); Interlocked.Increment(ref BlocksMade);
                RoadProf.Done(blocks == _fine ? RoadProf.FineBlock : RoadProf.OtherBlock, tb);
            }
            double fx = (x - bx * block) / cell, fz = (z - bz * block) / cell;
            int ix = Math.Min(BlockCells - 1, (int)fx), iz = Math.Min(BlockCells - 1, (int)fz);
            double tx = fx - ix, tz = fz - iz;
            // where the corners disagree a lot (two legs of a hairpin in one cell, a bridge's end): the exact value
            float c00 = g[iz * m + ix], c10 = g[iz * m + ix + 1], c01 = g[(iz + 1) * m + ix], c11 = g[(iz + 1) * m + ix + 1];
            float lo = Math.Min(Math.Min(c00, c10), Math.Min(c01, c11)), hi = Math.Max(Math.Max(c00, c10), Math.Max(c01, c11));
            if (exactWhereUneven && hi - lo > InterpExactAbove * cell / FineM) return exact(x, z);
            double a = g[iz * m + ix] + (g[iz * m + ix + 1] - g[iz * m + ix]) * tx;
            double b = g[(iz + 1) * m + ix] + (g[(iz + 1) * m + ix + 1] - g[(iz + 1) * m + ix]) * tx;
            return a + (b - a) * tz;
        }

        static double ExactDistance(double x, double z, double coarse)
        {
            double best = Cross ? CrossFar : double.MaxValue;
            foreach (var p in Near(x, z))
            {
                if (p == null || p == RoadPath.None) { if (Cross) continue; return coarse; }
                best = Math.Min(best, p.Distance(x, z, best));
            }
            return best == double.MaxValue ? coarse : best;
        }

        /// The paths that can hold the road nearest to x/z: the main road's chunk and its neighbours along it, or in a
        /// crossroads world the 3 x 3 chunks around (each holds its own roads and its links up and right).
        static IEnumerable<RoadPath> Near(double x, double z)
        {
            long n = (long)Math.Floor(z / _chunkSize + 0.5);
            if (!Cross)
            {
                for (long c = n - 1; c <= n + 1; c++) yield return Path(c);
                yield break;
            }
            long m = (long)Math.Floor(x / _chunkSize + 0.5);
            // the point's own chunk first (and the ones below and left of it, whose links reach up and right into it):
            // the nearest road is found there mostly, and the other chunks' searches then stop early
            yield return CrossPath(m, n); yield return CrossPath(m, n - 1); yield return CrossPath(m - 1, n);
            for (long i = m - 1; i <= m + 1; i++)
                for (long j = n - 1; j <= n + 1; j++)
                    if (!(i == m && (j == n || j == n - 1)) && !(i == m - 1 && j == n)) yield return CrossPath(i, j);
        }

        // ------------------------------------------------------------------ crossroads: distance fields

        /// Crossroads worlds: the distance to the nearest road from a field per 10 km chunk at FieldM, built once: the
        /// cells near the roads of the 3 x 3 chunks around get their exact distance, then a two-pass sweep (8 neighbours,
        /// straight and diagonal steps) carries it outward (within a few % far from the roads, exact near them).
        /// From the seed alone. (A grid filled by exact searches per corner made a crossroads world run at 2-8 fps:
        /// most land there is near some road, so the fine grid was built almost everywhere.)
        public const double FieldM = 20;
        static readonly ConcurrentDictionary<long, float[]> _fields = new ConcurrentDictionary<long, float[]>();
        public static long FieldsMade, EdgeTicks;
        public static bool EdgesKnow = true;   // off: as before, for comparisons

        /// For tests: the distances are worked out again (EdgesKnow switched).
        public static void ForgetDistances() { _epoch++; _fields.Clear(); _fine.Clear(); _coarse.Clear(); _fineY.Clear(); _held.Clear(); _fineB.Clear(); }

        static double FieldDistance(double x, double z)
        {
            long m = (long)Math.Floor(x / _chunkSize + 0.5), n = (long)Math.Floor(z / _chunkSize + 0.5);
            var f = Field(m, n);
            int N = (int)Math.Round(_chunkSize / FieldM) + 1;
            double ox = (m - 0.5) * _chunkSize, oz = (n - 0.5) * _chunkSize;
            double fx = (x - ox) / FieldM, fz = (z - oz) / FieldM;
            int ix = Math.Max(0, Math.Min(N - 2, (int)Math.Floor(fx))), iz = Math.Max(0, Math.Min(N - 2, (int)Math.Floor(fz)));
            double tx = Math.Max(0, Math.Min(1, fx - ix)), tz = Math.Max(0, Math.Min(1, fz - iz));
            double a = f[iz * N + ix] + (f[iz * N + ix + 1] - f[iz * N + ix]) * tx;
            double b = f[(iz + 1) * N + ix] + (f[(iz + 1) * N + ix + 1] - f[(iz + 1) * N + ix]) * tx;
            return a + (b - a) * tz;
        }

        static float[] Field(long m, long n)
        {
            long key = (m + 100000) * 1000003L + (n + 100000000);
            if (_fields.TryGetValue(key, out var f)) return f;
            int epoch = _epoch;
            int N = (int)Math.Round(_chunkSize / FieldM) + 1;
            f = new float[N * N]; long ft = 0;
            for (int k = 0; k < f.Length; k++) f[k] = (float)CrossFar;
            double ox = (m - 0.5) * _chunkSize, oz = (n - 0.5) * _chunkSize;
            const int R = 2;   // cells round a segment that get the exact distance
            for (long i = m - 1; i <= m + 1; i++)
                for (long j = n - 1; j <= n + 1; j++)
                {
                    var p = CrossPath(i, j);
                    if (p == null || p == RoadPath.None) continue;
                    long s0 = System.Diagnostics.Stopwatch.GetTimestamp(); p.Seed(f, N, ox, oz, FieldM, R); ft += System.Diagnostics.Stopwatch.GetTimestamp() - s0;
                }
            // its edge knows the roads outside it: without them a road 2 km past the edge lowered the mountain on its own
            // side only, a sheer wall 100 m high along the 10 km line (a playtest's picture, 2026-12-24). The exact distance
            // to every road, so the two fields that share an edge have the same numbers on it; the sweeps carry it in.
            // (Worlds made with Biomes 0.1.0 keep their land.)
            if (RoadNet.On && EdgesKnow)
            {
                long e0 = System.Diagnostics.Stopwatch.GetTimestamp();
                for (int k = 0; k < N; k++)
                {
                    double along = k * FieldM, end = (N - 1) * FieldM;
                    f[k] = (float)EdgeDistance(ox + along, oz); f[(N - 1) * N + k] = (float)EdgeDistance(ox + along, oz + end);
                    f[k * N] = (float)EdgeDistance(ox, oz + along); f[k * N + N - 1] = (float)EdgeDistance(ox + end, oz + along);
                }
                Interlocked.Add(ref EdgeTicks, System.Diagnostics.Stopwatch.GetTimestamp() - e0);
            }
            // two sweeps: forward (up and left neighbours), then backward
            float s = (float)FieldM, d = (float)(FieldM * Math.Sqrt(2));
            for (int zi = 0; zi < N; zi++)
                for (int xi = 0; xi < N; xi++)
                {
                    int k = zi * N + xi; float v = f[k];
                    if (xi > 0) v = Math.Min(v, f[k - 1] + s);
                    if (zi > 0) { v = Math.Min(v, f[k - N] + s); if (xi > 0) v = Math.Min(v, f[k - N - 1] + d); if (xi < N - 1) v = Math.Min(v, f[k - N + 1] + d); }
                    f[k] = v;
                }
            for (int zi = N - 1; zi >= 0; zi--)
                for (int xi = N - 1; xi >= 0; xi--)
                {
                    int k = zi * N + xi; float v = f[k];
                    if (xi < N - 1) v = Math.Min(v, f[k + 1] + s);
                    if (zi < N - 1) { v = Math.Min(v, f[k + N] + s); if (xi < N - 1) v = Math.Min(v, f[k + N + 1] + d); if (xi > 0) v = Math.Min(v, f[k + N - 1] + d); }
                    f[k] = v;
                }
            if (_fields.Count > 64) _fields.Clear();   // ~1 MB each
            Interlocked.Add(ref FieldTicks, ft); Keep(_fields, key, f, epoch); Interlocked.Increment(ref FieldsMade);
            return f;
        }

        // ------------------------------------------------------------------ the road's own height

        /// What the road generator reads for a height (Biomes' road layer, World.RoadHeight); set with the world.
        public static volatile Func<double, double, double> RoadLayer;

        /// How strongly the ground is pulled to the road at a point (World.RoadBlend: 0 where a side canyon drops away
        /// under a bridge); set with the world.
        public static volatile Func<double, double, double> BlendLayer;
        static double _offset, _holdMin = 0.1, _holdMax = 0.25;
        static readonly ConcurrentDictionary<long, float[]> _fineY = new ConcurrentDictionary<long, float[]>(), _fineB = new ConcurrentDictionary<long, float[]>();

        static double Field(roadGenScript r, string name, double fallback)
        {
            var f = HarmonyLib.AccessTools.Field(typeof(roadGenScript), name);
            return f != null ? Convert.ToDouble(f.GetValue(r)) : fallback;
        }

        /// The height of the road's surface at its point nearest to x/z, as the game makes it (PointOnRoad with
        /// heights: the road layer there, lerped to the link's end dot's height near each end, plus the generator's
        /// offset); from a grid of FineM cells within the road's reach. NaN where the path isn't known.
        public static double RoadY(double x, double z)
        {
            if (!Exact || _shadow == null || RoadLayer == null) return double.NaN;
            return Interp(_fineY, FineM, x, z, ExactRoadY, true);
        }

        /// Crossroads worlds: how high a river may stand here for every road within its reach (Core.Water.RoadRoom under each, on a
        /// ramp away from it); NaN where none is. By the nearest road alone the level jumped where two roads are equally far, by
        /// as much as the two differ in height (2 m across a river, 2026-12-24).
        public static double RiverRoom(double x, double z)
        {
            if (!Exact || _shadow == null || RoadLayer == null || !Cross) return double.NaN;
            double block = HeldM * HeldCells; long bx = (long)Math.Floor(x / block), bz = (long)Math.Floor(z / block), key = bx * 4000037L + bz;
            if (!_held.TryGetValue(key, out var g)) { if (_held.Count > 4000) _held.Clear(); int epoch = _epoch; Keep(_held, key, g = HeldBlock(bx * block, bz * block), epoch); }
            const int m = HeldCells + 1; double fx = (x - bx * block) / HeldM, fz = (z - bz * block) / HeldM;
            int ix = Math.Min(HeldCells - 1, (int)fx), iz = Math.Min(HeldCells - 1, (int)fz); double tx = fx - ix, tz = fz - iz;
            double a = g[iz * m + ix] + (g[iz * m + ix + 1] - g[iz * m + ix]) * tx, b = g[(iz + 1) * m + ix] + (g[(iz + 1) * m + ix + 1] - g[(iz + 1) * m + ix]) * tx, h = a + (b - a) * tz;
            return h > 1e4 ? double.NaN : h;
        }
        const double HeldM = 40; const int HeldCells = 20;
        static readonly ConcurrentDictionary<long, float[]> _held = new ConcurrentDictionary<long, float[]>();
        public static long HeldTicks, HeldBlocks;

        /// A block's grid of it. The roads near the block are looked up once; each point then takes, for every road, that road's
        /// own nearest place. (A road over RoadReach away counts for nothing: by the point alone, so blocks agree on their edges.)
        static float[] HeldBlock(double x0, double z0)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            const int m = HeldCells + 1; double half = HeldM * HeldCells / 2, reach = Core.Water.RoadReach, far = reach + half * 1.42; var layer = RoadLayer;
            var g = new float[m * m]; for (int q = 0; q < g.Length; q++) g[q] = 1e6f;
            var segs = new List<int>();
            foreach (var p in Near(x0 + half, z0 + half))
            {
                if (p == null || p == RoadPath.None) continue;
                p.SegsNear(x0 + half, z0 + half, far, segs);   // (in the order of the roads)
                for (int from = 0; from < segs.Count;)
                {
                    int line = p.LineOf(segs[from]), to = from + 1; while (to < segs.Count && p.LineOf(segs[to]) == line) to++;
                    var low = new float[to - from]; for (int k = 0; k < low.Length; k++) low[k] = float.NaN;
                    for (int j = 0; j < m; j++)
                        for (int i = 0; i < m; i++)
                        {
                            double x = x0 + i * HeldM, z = z0 + j * HeldM, best = reach * reach; int at = -1;
                            for (int k = from; k < to; k++) { double d2 = p.Dist2(segs[k], x, z); if (d2 < best) { best = d2; at = k; } }
                            if (at < 0) continue;
                            int seg = segs[at]; double y = p.Y(seg, p.Along(seg, x, z), layer, _offset);
                            if (float.IsNaN(low[at - from])) { p.PointAt(seg, 0.5, out double px, out double pz); low[at - from] = (float)layer(px, pz); }
                            y = Math.Min(y, low[at - from]) - Core.Water.RoadRoom + Core.Water.RoadRamp * Math.Max(0, Math.Sqrt(best) - 40);
                            if (y < g[j * m + i]) g[j * m + i] = (float)y;
                        }
                    from = to;
                }
            }
            Interlocked.Add(ref HeldTicks, System.Diagnostics.Stopwatch.GetTimestamp() - t0); Interlocked.Increment(ref HeldBlocks);
            return g;
        }

        public static double ExactRoadY(double x, double z)
        {
            var layer = RoadLayer;
            if (layer == null || !NearestOnPath(x, z, out var p, out int seg, out double t)) return double.NaN;
            return p.Y(seg, t, layer, _offset);
        }

        /// The road blend (World.RoadBlend) at the road's point nearest to x/z: whether the road is bridged there, which
        /// decides whether the ground beside it is shaped to it. NaN where the path isn't known.
        public static double RoadCentreBlend(double x, double z)
        {
            if (!Exact || _shadow == null || BlendLayer == null) return double.NaN;
            return Interp(_fineB, FineM, x, z, ExactCentreBlend, true);
        }

        public static double ExactCentreBlend(double x, double z)
        {
            var layer = BlendLayer;
            if (layer == null || !NearestOnPath(x, z, out var p, out int seg, out double t)) return double.NaN;
            return p.Blend(seg, t, layer);
        }

        /// The road's point nearest to x/z (false where the path isn't known).
        public static bool Nearest(double x, double z, out double nx, out double nz)
        {
            nx = x; nz = z;
            if (!Exact || _shadow == null || !NearestOnPath(x, z, out var p, out int seg, out double t)) return false;
            p.PointAt(seg, t, out nx, out nz);
            return true;
        }

        static bool NearestOnPath(double x, double z, out RoadPath path, out int seg, out double t)
        {
            path = null; seg = -1; t = 0;
            double best = double.MaxValue;
            foreach (var p in Near(x, z))
            {
                if (p == null || p == RoadPath.None) { if (Cross) continue; return false; }
                if (p.Nearest(x, z, ref best, out int s, out double u)) { path = p; seg = s; t = u; }
            }
            return path != null;
        }

        /// The direction (east, north; a unit vector, either way along it) of the road nearest to x/z: rivers and
        /// creeks cross a road, never run along it. North where no road is known.
        public static void Direction(double x, double z, out double dx, out double dz)
        {
            dx = 0; dz = 1;
            if (!NearestOnPath(x, z, out var p, out int seg, out _)) return;
            p.Direction(seg, out dx, out dz);
        }

        /// The road's own path, as the game will build it (RoadPath), instead of the line through its dots: the real
        /// road wanders up to ~1.8 km off that line (2026-12-09, placed road pieces on seeds 12345 and 4242), so the
        /// land's room for it had to be ~1 km wide; with the path the land can come close (Landforms).
        public static volatile bool Exact = true;
        /// Beyond this from the dot line the dot line is used (the path is within ~2 km of it).
        public const double FarM = 6000;
        public static long PathsMade;
        public static string PathError = "";

        /// The line through the dots (this chunk's and its neighbours', joined south to north).
        public static double DotDistance(double x, double z)
        {
            if (_shadow == null) return Math.Abs(x);
            long n = (long)Math.Floor(z / _chunkSize + 0.5);
            double best = double.MaxValue;
            double px = double.NaN, pz = double.NaN;
            for (long c = n - 1; c <= n + 1; c++)
            {
                var d = Dots(c);
                if (d == null) return Math.Abs(x);
                for (int i = 0; i < d.Length; i += 2)
                {
                    double qx = d[i], qz = d[i + 1];
                    if (!double.IsNaN(px)) best = Math.Min(best, Segment(x, z, px, pz, qx, qz));
                    px = qx; pz = qz;
                }
            }
            return best == double.MaxValue ? Math.Abs(x) : best;
        }

        // ------------------------------------------------------------------ the exact path

        static readonly ConcurrentDictionary<long, RoadPath> _paths = new ConcurrentDictionary<long, RoadPath>();

        /// Tests (RoadWarm.Census): one line per cached path and grid block, hashed bit for bit; returns the count.
        internal static int TablesCensus(List<string> lines)
        {
            int n = 0;
            foreach (var kv in _paths)
            {
                ulong h = 14695981039346656037UL;
                var p = kv.Value;
                if (p != null) for (int i = 0; i < p.PointCount; i++) for (int k = 0; k < PointSize; k++) h = RoadWarm.Mix(h, RoadWarm.Bits(p.Num(i, k)));
                lines.Add($"path {kv.Key} {(p == null ? -1 : p.PointCount)} {h:x16}"); n++;
            }
            void Blocks(string name, ConcurrentDictionary<long, float[]> d)
            {
                foreach (var kv in d)
                {
                    ulong h = 14695981039346656037UL;
                    foreach (var f in kv.Value) h = RoadWarm.Mix(h, (ulong)(uint)BitConverter.SingleToInt32Bits(f));
                    lines.Add($"{name} {kv.Key} {h:x16}"); n++;
                }
            }
            Blocks("fine", _fine); Blocks("coarse", _coarse); Blocks("fineY", _fineY); Blocks("fineB", _fineB);
            return n;
        }

        /// The main road of chunk n (from its south dot) to the next chunk's south dot, as the game builds it: the copy
        /// of the road generator links the dots as the real one does (ConnectDots inside the chunk, then to the chunk
        /// north of it, as ConnectChunks does) and follows each main-road link with the game's own PointOnRoad (its
        /// sideways noise). Every machine gets the same path (seeded dots, links and noise). Null if it can't be made.
        public static RoadPath Path(long n)
        {
            if (_paths.TryGetValue(n, out var p)) return p;
            long t0 = RoadProf.Miss(); try { return PathRaw(n); } finally { RoadProf.Done(RoadProf.Path, t0); }
        }
        static RoadPath PathRaw(long n)
        {
            if (_paths.TryGetValue(n, out var p)) return p;
            lock (_lock)
            {
                if (_paths.TryGetValue(n, out p)) return p;
                RoadProf.MarkBuilt();
                var s = _shadow;
                if (s == null) return null;
                if (RoadRoute.Trace) Plugin.Log.LogInfo($"road line: path {n} on thread {Thread.CurrentThread.ManagedThreadId}");
                // the dots of the chunks around first: a planned link asks for the dot line (the Extreme Peaks' valley)
                // while this path is being made, and Dots borrows the same generator
                for (long c = n - 2; c <= n + 3; c++) MainDots(c);
                if (RoadRoute.Trace) Plugin.Log.LogInfo($"road line: path {n} dots ready");
                try
                {
                    var k0 = new Vector3d(0, 0, n * _chunkSize);
                    var kN = new Vector3d(0, 0, (n + 1) * _chunkSize);
                    s.chunks.Clear();
                    s.UpdDotChunk(k0); s.UpdDotChunk(kN);
                    // inside the chunk: the game's own links and its walk from the southmost dot to the northmost one
                    s.ConnectDots(k0, k0, s.chunks[k0].dots, s.chunks[k0].dots, null, k0);
                    var c0 = s.chunks[k0];
                    var roads = new List<roadGenScript.roadClass>();
                    if (c0.mainRoad.Count > 0) foreach (int i in c0.mainRoad) roads.Add(c0.roads[i]);
                    else foreach (var r in c0.roads) if (r.roadType == roadGenScript.roadTypeEmu.mainRoad) roads.Add(r);   // as TLD Revamp keeps them
                    // to the next chunk: its northmost dot to the next one's southmost, as TLD Revamp's main-road-only
                    // fix joins them (MainRoadOnlyRoads, the pair the game itself would join)
                    if (c0.dots.Count > 0 && s.chunks[kN].dots.Count > 0)
                    {
                        s.ConnectWithRoad(kN, 0, k0, c0.dots.Count - 1, k0, roadGenScript.roadTypeEmu.mainRoad);
                        roads.Add(c0.roads[c0.roads.Count - 1]);
                    }
                    var lines = new List<double[]>();
                    foreach (var road in roads)
                    {
                        Vector3d a = s.chunks[road.chunk1].dots[road.id1].pos, b = s.chunks[road.chunk2].dots[road.id2].pos;
                        double len = Math.Sqrt((b.x - a.x) * (b.x - a.x) + (b.z - a.z) * (b.z - a.z));
                        if (len < 1) continue;
                        if (RoadRoute.On)
                        {
                            // the road Biomes lays (RoadRoute: the game's builder follows the same path)
                            var xz = new List<double>(); var share = new List<double>(); var py = new List<double>();
                            var plan = RoadRoute.PlanFor(a, b);
                            if (plan != null)
                            {
                                // a planned link (the route-finder): its own heights
                                RoadRoute.ResamplePlan(plan, RouteStepM, xz, py);
                                var pp = new double[py.Count * PointSize];
                                for (int i = 0; i < py.Count; i++)
                                {
                                    int o = i * PointSize;
                                    pp[o] = xz[2 * i]; pp[o + 1] = xz[2 * i + 1]; pp[o + 2] = 1; pp[o + 3] = a.x; pp[o + 4] = a.z; pp[o + 5] = py[i];
                                }
                                lines.Add(pp);
                                continue;
                            }
                            RoadRoute.Resample(RoadRoute.Path(s, road), RouteStepM, xz, share);
                            var rp = new double[share.Count * PointSize];
                            for (int i = 0; i < share.Count; i++)
                            {
                                double lin = Mathd.InverseLerp(_holdMin, _holdMax, 0.5 - Math.Abs(share[i] - 0.5));
                                var end = share[i] < 0.5 ? a : b;
                                int o = i * PointSize;
                                rp[o] = xz[2 * i]; rp[o + 1] = xz[2 * i + 1]; rp[o + 2] = mainscript.Sine01FromLinear01(lin); rp[o + 3] = end.x; rp[o + 4] = end.z; rp[o + 5] = double.NaN;
                            }
                            lines.Add(rp);
                            continue;
                        }
                        int steps = Math.Max(2, (int)Math.Ceiling(len / StepM));
                        // per point: x, z, how far the road's height has left its end dot's (the game's
                        // Sine01FromLinear01 over startEndHeightMargin) and that dot's x, z
                        var pts = new double[(steps + 1) * PointSize];
                        for (int i = 0; i <= steps; i++)
                        {
                            double t = (double)i / steps;
                            var q = s.PointOnRoad(road, new Vector3d(a.x + (b.x - a.x) * t, 0, a.z + (b.z - a.z) * t), false);
                            double lin = Mathd.InverseLerp(_holdMin, _holdMax, 0.5 - Math.Abs(t - 0.5));
                            var end = t < 0.5 ? a : b;
                            int o = i * PointSize;
                            pts[o] = q.x; pts[o + 1] = q.z; pts[o + 2] = mainscript.Sine01FromLinear01(lin); pts[o + 3] = end.x; pts[o + 4] = end.z; pts[o + 5] = double.NaN;
                        }
                        lines.Add(pts);
                    }
                    s.chunks.Clear();
                    p = lines.Count > 0 ? new RoadPath(lines) : null;
                    if (p == null) PathError = "chunk " + n + ": no main road links";
                }
                catch (Exception e) { PathError = e.Message; Plugin.Once("road path", e); p = null; s.chunks.Clear(); }
                // a chunk whose path can't be made keeps the dot line, and is not tried again for every query
                p ??= RoadPath.None;
                _paths[n] = p; if (p != RoadPath.None) PathsMade++;
                if (RoadRoute.Trace) Plugin.Log.LogInfo($"road line: path {n} done");
                return p;
            }
        }

        static readonly ConcurrentDictionary<long, RoadPath> _cross = new ConcurrentDictionary<long, RoadPath>();

        /// Crossroads worlds: chunk i/j's roads (main and side, the "empty" side roads too: the game builds those, only
        /// without buildings along them) as the game
        /// builds them: the copy makes the dots of the 3 x 3 chunks around, links the dots inside this chunk and the
        /// two neighbours it links to (their links count in the game's test for a shared neighbour), then this chunk's
        /// links up and right (ConnectChunks stores a link in the lower / left chunk), and follows each with the game's
        /// PointOnRoad.
        public static RoadPath CrossPath(long i, long j)
        {
            if (RoadNet.On) return PlannedCrossPath(i, j);
            long key = (i + 100000) * 1000003L + (j + 100000000);
            if (_cross.TryGetValue(key, out var p)) return p;
            lock (_lock)
            {
                if (_cross.TryGetValue(key, out p)) return p;
                var s = _shadow;
                if (s == null) return null;
                try
                {
                    var c = new Vector3d(i * _chunkSize, 0, j * _chunkSize);
                    var up = new Vector3d(i * _chunkSize, 0, (j + 1) * _chunkSize);
                    var right = new Vector3d((i + 1) * _chunkSize, 0, j * _chunkSize);
                    s.chunks.Clear();
                    for (long a = -1; a <= 2; a++)
                        for (long b = -1; b <= 2; b++)
                            s.UpdDotChunk(new Vector3d((i + a) * _chunkSize, 0, (j + b) * _chunkSize));
                    foreach (var k in new[] { c, up, right }) s.ConnectDots(k, k, s.chunks[k].dots, s.chunks[k].dots, null, k);
                    s.ConnectDots(up, c, s.chunks[up].dots, s.chunks[c].dots, null, c);
                    s.ConnectDots(right, c, s.chunks[right].dots, s.chunks[c].dots, null, c);
                    var lines = new List<double[]>(); var mains = new List<bool>(); var links = new List<double>();
                    foreach (var road in s.chunks[c].roads)
                    {
                        var pts = Sample(s, road);
                        if (pts == null) continue;
                        lines.Add(pts); mains.Add(road.roadType == roadGenScript.roadTypeEmu.mainRoad);
                        Vector3d a = s.chunks[road.chunk1].dots[road.id1].pos, b = s.chunks[road.chunk2].dots[road.id2].pos;
                        links.Add(a.x); links.Add(a.z); links.Add(b.x); links.Add(b.z);
                    }
                    s.chunks.Clear();
                    p = lines.Count > 0 ? new RoadPath(lines, mains) { Links = links.ToArray() } : null;
                }
                catch (Exception e) { PathError = e.Message; Plugin.Once("cross road path", e); p = null; s.chunks.Clear(); }
                p ??= RoadPath.None;
                _cross[key] = p; if (p != RoadPath.None) PathsMade++;
                return p;
            }
        }

        static readonly ConcurrentDictionary<long, RoadNet.Net> _nets = new ConcurrentDictionary<long, RoadNet.Net>();
        public static long NetWait, NetMake, NetsMade, FieldTicks;
        static readonly ConcurrentDictionary<long, object> _crossMaking = new ConcurrentDictionary<long, object>();

        /// Chunk i/j's links (RoadNet.Net), from the seed alone: which dots are joined, made as CrossPath makes them.
        public static RoadNet.Net NetOf(long i, long j)
        {
            long key = (i + 100000) * 1000003L + (j + 100000000);
            if (_nets.TryGetValue(key, out var net)) return net;
            var t0 = System.Diagnostics.Stopwatch.StartNew();
            lock (_lock)
            {
                if (_nets.TryGetValue(key, out net)) return net;
                long w0 = t0.ElapsedTicks;
                if (_shadow == null) return RoadNet.Net.None;
                net = MakeNet(i, j, false);
                Interlocked.Add(ref NetWait, w0); Interlocked.Add(ref NetMake, t0.ElapsedTicks - w0); Interlocked.Increment(ref NetsMade);
                return _nets[key] = net;
            }
        }

        /// The game's own lines of a net's links, for the few it has no plan for (they cost more than the links).
        public static double[][] GameLines(RoadNet.Net net)
        {
            lock (_lock)
            {
                if (net.Lines != null) return net.Lines;
                var l = _shadow == null ? null : MakeNet(net.I, net.J, true).Lines;
                return net.Lines = l != null && l.Length == net.Main.Length ? l : new double[net.Main.Length][];
            }
        }

        static RoadNet.Net MakeNet(long i, long j, bool withLines)
        {
            var s = _shadow; RoadNet.Net net;
            {
                try
                {
                    var c = new Vector3d(i * _chunkSize, 0, j * _chunkSize);
                    var up = new Vector3d(i * _chunkSize, 0, (j + 1) * _chunkSize);
                    var right = new Vector3d((i + 1) * _chunkSize, 0, j * _chunkSize);
                    s.chunks.Clear();
                    for (long a = -1; a <= 2; a++)
                        for (long b = -1; b <= 2; b++)
                            s.UpdDotChunk(new Vector3d((i + a) * _chunkSize, 0, (j + b) * _chunkSize));
                    foreach (var k in new[] { c, up, right }) s.ConnectDots(k, k, s.chunks[k].dots, s.chunks[k].dots, null, k);
                    s.ConnectDots(up, c, s.chunks[up].dots, s.chunks[c].dots, null, c);
                    s.ConnectDots(right, c, s.chunks[right].dots, s.chunks[c].dots, null, c);
                    var lines = new List<double[]>(); var mains = new List<bool>(); var links = new List<double>();
                    foreach (var road in s.chunks[c].roads)
                    {
                        Vector3d a = s.chunks[road.chunk1].dots[road.id1].pos, b = s.chunks[road.chunk2].dots[road.id2].pos;
                        if (Math.Sqrt((b.x - a.x) * (b.x - a.x) + (b.z - a.z) * (b.z - a.z)) < 1) continue;
                        if (withLines) lines.Add(GameLine(s, road, a, b)); mains.Add(road.roadType == roadGenScript.roadTypeEmu.mainRoad);
                        links.Add(a.x); links.Add(a.z); links.Add(b.x); links.Add(b.z);
                    }
                    s.chunks.Clear();
                    net = new RoadNet.Net { Links = links.ToArray(), Main = mains.ToArray(), Lines = withLines ? lines.ToArray() : null, I = i, J = j };
                }
                catch (Exception e) { PathError = e.Message; Plugin.Once("road net", e); net = RoadNet.Net.None; s.chunks.Clear(); }
                return net;
            }
        }

        /// The game's own line of a link (its PointOnRoad) as RoadPath's numbers, sampled as RoadRoute lays it.
        static double[] GameLine(roadGenScript s, roadGenScript.roadClass road, Vector3d a, Vector3d b)
        {
            var xz = new List<double>(); var share = new List<double>();
            RoadRoute.Resample(RoadRoute.GamePath(s, road), RouteStepM, xz, share);
            var rp = new double[share.Count * PointSize];
            for (int i = 0; i < share.Count; i++)
            {
                double lin = Mathd.InverseLerp(_holdMin, _holdMax, 0.5 - Math.Abs(share[i] - 0.5));
                var end = share[i] < 0.5 ? a : b;
                int o = i * PointSize;
                rp[o] = xz[2 * i]; rp[o + 1] = xz[2 * i + 1]; rp[o + 2] = mainscript.Sine01FromLinear01(lin); rp[o + 3] = end.x; rp[o + 4] = end.z; rp[o + 5] = double.NaN;
            }
            return rp;
        }

        /// A plan as RoadPath's numbers (null: no plan).
        public static double[] PlannedLine(Core.RoadPlan plan, Vector3d a)
        {
            if (plan == null) return null;
            var xz = new List<double>(); var py = new List<double>();
            RoadRoute.ResamplePlan(plan, RouteStepM, xz, py);
            var pp = new double[py.Count * PointSize];
            for (int i = 0; i < py.Count; i++)
            {
                int o = i * PointSize;
                pp[o] = xz[2 * i]; pp[o + 1] = xz[2 * i + 1]; pp[o + 2] = 1; pp[o + 3] = a.x; pp[o + 4] = a.z; pp[o + 5] = py[i];
            }
            return pp;
        }

        /// CrossPath with every link planned (RoadNet): not under the road lock, so the planning can run on several threads.
        static RoadPath PlannedCrossPath(long i, long j)
        {
            long key = (i + 100000) * 1000003L + (j + 100000000);
            if (_cross.TryGetValue(key, out var p)) return p;
            if (RoadNet.Planning)
            {
                // the land asked for a road's way while one is being planned: it would wait on itself. No road here, said once
                if (Interlocked.Increment(ref RoadNet.Asked) == 1) Plugin.Log.LogError("road net: the land asked for a road while planning one: " + Environment.StackTrace);
                return RoadPath.None;
            }
            if (_shadow == null) return null;
            int epoch = _epoch;
            lock (_crossMaking.GetOrAdd(key, _ => new object()))
            {
                if (_cross.TryGetValue(key, out p)) return p;
                try
                {
                    var net = NetOf(i, j); var lines = RoadNet.Roads(net);
                    p = lines.Count > 0 ? new RoadPath(lines, new List<bool>(net.Main)) { Links = net.Links } : RoadPath.None;
                }
                catch (Exception e) { PathError = e.Message; Plugin.Once("planned cross path", e); p = RoadPath.None; }
                if (epoch != _epoch) return RoadPath.None;   // the world went meanwhile
                _cross[key] = p; if (p != RoadPath.None) Interlocked.Increment(ref PathsMade);
                return p;
            }
        }

        /// Crossroads worlds: the road (its path and polyline) these points lie on.
        public static (RoadPath path, int line) RoadOf(IList<Vector3d> points)
        {
            var sum = new Dictionary<(RoadPath, int), (double d2, int n)>(); var l = new List<(int line, double d2, int seg)>();
            foreach (var q in points)
                foreach (var p in Near(q.x, q.z))
                {
                    if (p == null || p == RoadPath.None) continue;
                    l.Clear(); p.LinesNear(q.x, q.z, 30, l);
                    foreach (var (line, d2, _) in l) { sum.TryGetValue((p, line), out var s); sum[(p, line)] = (s.d2 + d2, s.n + 1); }
                }
            (RoadPath, int) best = (null, -1); double least = double.MaxValue; int most = 0;
            foreach (var kv in sum) if (kv.Value.n > most || kv.Value.n == most && kv.Value.d2 < least) { best = kv.Key; most = kv.Value.n; least = kv.Value.d2; }
            return best;
        }

        /// Does road `own` end at x/z (a dot)? `first`: it is the lowest of the roads that end there (by its other end), `roads`: how many do.
        public static bool EndsAt(double x, double z, (RoadPath path, int line) own, out bool first, out int roads)
        {
            first = false; roads = 0; if (own.path == null) return false;
            bool Ends(RoadPath p, int l, out double ox, out double oz)
            {
                int a = p.LineStarts[l], b = (l + 1 < p.LineStarts.Length ? p.LineStarts[l + 1] : p.PointCount) - 1;
                double da = Math.Abs(p.Num(a, 0) - x) + Math.Abs(p.Num(a, 1) - z), db = Math.Abs(p.Num(b, 0) - x) + Math.Abs(p.Num(b, 1) - z);
                int o = da < db ? b : a; ox = p.Num(o, 0); oz = p.Num(o, 1);
                return Math.Min(da, db) < 1;
            }
            if (!Ends(own.path, own.line, out double mx, out double mz)) return false;
            first = true;
            foreach (var p in Near(x, z))
            {
                if (p == null || p == RoadPath.None) continue;
                for (int l = 0; l < p.LineStarts.Length; l++)
                    if (Ends(p, l, out double ox, out double oz)) { roads++; if (ox < mx || ox == mx && oz < mz) first = false; }
            }
            return true;
        }

        /// The distance from x/z to the nearest road other than `own`, `reach` when none is nearer.
        public static double OtherRoad(double x, double z, (RoadPath path, int line) own, double reach)
        {
            double best = reach * reach; var l = new List<(int line, double d2, int seg)>();
            foreach (var p in Near(x, z))
            {
                if (p == null || p == RoadPath.None) continue;
                l.Clear(); p.LinesNear(x, z, reach, l);
                foreach (var (line, d2, _) in l) if ((p != own.path || line != own.line) && d2 < best) best = d2;
            }
            return Math.Sqrt(best);
        }

        /// A road link followed with the game's own PointOnRoad every StepM: per point x, z, how far the road's height
        /// has left its end dot's (Sine01FromLinear01 over startEndHeightMargin) and that dot's x, z.
        static double[] Sample(roadGenScript s, roadGenScript.roadClass road)
        {
            Vector3d a = s.chunks[road.chunk1].dots[road.id1].pos, b = s.chunks[road.chunk2].dots[road.id2].pos;
            double len = Math.Sqrt((b.x - a.x) * (b.x - a.x) + (b.z - a.z) * (b.z - a.z));
            if (len < 1) return null;
            int steps = Math.Max(2, (int)Math.Ceiling(len / StepM));
            var pts = new double[(steps + 1) * PointSize];
            for (int i = 0; i <= steps; i++)
            {
                double t = (double)i / steps;
                var q = s.PointOnRoad(road, new Vector3d(a.x + (b.x - a.x) * t, 0, a.z + (b.z - a.z) * t), false);
                double lin = Mathd.InverseLerp(_holdMin, _holdMax, 0.5 - Math.Abs(t - 0.5));
                var end = t < 0.5 ? a : b;
                int o = i * PointSize;
                pts[o] = q.x; pts[o + 1] = q.z; pts[o + 2] = mainscript.Sine01FromLinear01(lin); pts[o + 3] = end.x; pts[o + 4] = end.z; pts[o + 5] = double.NaN;
            }
            return pts;
        }

        /// Where the main road crosses z (its x; the first crossing if it doubles back), from its exact path; NaN if
        /// the path can't be made.
        public static double XAt(double z)
        {
            long n = (long)Math.Floor(z / _chunkSize + 0.5);
            for (long c = n - 1; c <= n + 1; c++)
            {
                var p = Cross ? CrossPath(0, c) : Path(c);
                if (p == null || p == RoadPath.None) continue;
                double x = p.XAt(z);
                if (!double.IsNaN(x)) return x;
            }
            return double.NaN;
        }

        /// The path's sample spacing (m): the noise's finest octave has a 500 m wavelength.
        const double StepM = 20;
        /// A routed road's points (RoadRoute): finer, so a hairpin's turn is followed, not cut across.
        const double RouteStepM = 5;
        /// Numbers per path point: x, z, hold (0 at a dot: its height; 1: the road layer's), end dot x, z.
        public const int PointSize = 6;   // x, z, hold, end dot x, z, planned height (NaN: from the road layer)

        /// A chunk's main road as polylines, with its segments binned along z for fast nearest-distance queries.
        public sealed class RoadPath
        {
            public static readonly RoadPath None = new RoadPath(new List<double[]>());
            const double Bin = 250;
            readonly double[] _seg;          // ax, az, bx, bz per segment
            readonly int[][] _bins;          // segment indices per z bin
            readonly double _z0;
            readonly double[] _pt;           // PointSize numbers per point
            readonly int[] _segPt;           // the point a segment starts at (it ends at the next one)
            readonly int[] _lineStart;       // the first point of each polyline
            /// Its polylines: the first point of each, and each point's numbers (PointSize per point).
            public int[] LineStarts => _lineStart;
            public int PointCount => _pt.Length / PointSize;
            public double Num(int point, int k) => _pt[point * PointSize + k];
            readonly float[] _y;             // each point's road height, worked out when first asked (NaN: not yet)
            readonly float[] _b;             // each point's road blend, likewise

            int[] _segLine;                  // the polyline each segment belongs to (made when first asked)
            int[] SegLine()
            {
                var l = _segLine; if (l != null) return l;
                l = new int[_segPt.Length];
                for (int i = 0, k = 0; i < l.Length; i++) { while (k + 1 < _lineStart.Length && _segPt[i] >= _lineStart[k + 1]) k++; l[i] = k; }
                return _segLine = l;
            }

            /// Every polyline with a point within `reach` m of x/z: its nearest distance (squared), and that segment.
            public void LinesNear(double x, double z, double reach, List<(int line, double d2, int seg)> into)
            {
                if (_cells == null || _cells.Count == 0) return;
                int from = into.Count; var sl = SegLine(); double r2 = reach * reach;
                int i0 = Math.Max((int)Math.Floor((x - reach) / Cell), _ci0), i1 = Math.Min((int)Math.Floor((x + reach) / Cell), _ci1), j0 = Math.Max((int)Math.Floor((z - reach) / Cell), _cj0), j1 = Math.Min((int)Math.Floor((z + reach) / Cell), _cj1);
                for (int ci = i0; ci <= i1; ci++)
                    for (int cj = j0; cj <= j1; cj++)
                    {
                        if (!_cells.TryGetValue(CellKey(ci, cj), out var ids)) continue;
                        foreach (int i in ids)
                        {
                            double d2 = Segment2(x, z, _seg[4 * i], _seg[4 * i + 1], _seg[4 * i + 2], _seg[4 * i + 3]);
                            if (d2 > r2) continue;
                            int at = -1; for (int k = from; k < into.Count; k++) if (into[k].line == sl[i]) { at = k; break; }
                            if (at < 0) into.Add((sl[i], d2, i));
                            // (equal: the lower segment, so the order the cells were filled in doesn't count)
                            else if (d2 < into[at].d2 || d2 == into[at].d2 && i < into[at].seg) into[at] = (sl[i], d2, i);
                        }
                    }
            }

            readonly bool[] _main;           // per segment: the main road's (crossroads worlds; null: all are)
            /// Crossroads paths: each road's straight link between its two dots (ax, az, bx, bz): the road wanders
            /// at most ~600 m off it (PointOnRoad's sideways noise), a cheap bound for searches.
            public double[] Links = new double[0];

            public RoadPath(List<double[]> lines) : this(lines, null) { }

            public RoadPath(List<double[]> lines, List<bool> mains)
            {
                var segMain = new List<bool>();
                var seg = new List<double>();
                var pt = new List<double>();
                var segPt = new List<int>();
                double zmin = double.MaxValue, zmax = double.MinValue;
                const int P = PointSize;
                var starts = new List<int>();
                foreach (var l in lines)
                {
                    int first = pt.Count / P;
                    starts.Add(first);
                    pt.AddRange(l);
                    for (int i = 0; i + 2 * P - 1 < l.Length; i += P)
                    {
                        seg.Add(l[i]); seg.Add(l[i + 1]); seg.Add(l[i + P]); seg.Add(l[i + P + 1]);
                        segPt.Add(first + i / P);
                        segMain.Add(mains == null || mains[lines.IndexOf(l)]);
                        zmin = Math.Min(zmin, Math.Min(l[i + 1], l[i + P + 1])); zmax = Math.Max(zmax, Math.Max(l[i + 1], l[i + P + 1]));
                    }
                }
                _pt = pt.ToArray();
                _lineStart = starts.ToArray();
                _main = mains == null ? null : segMain.ToArray();
                _segPt = segPt.ToArray();
                _y = new float[_pt.Length / P];
                _b = new float[_y.Length];
                for (int i = 0; i < _y.Length; i++) _y[i] = _b[i] = float.NaN;
                _seg = seg.ToArray();
                _z0 = zmin;
                int nb = Math.Max(1, (int)Math.Ceiling((zmax - zmin) / Bin) + 1);
                var bins = new List<int>[nb];
                for (int k = 0; k < nb; k++) bins[k] = new List<int>();
                for (int i = 0; i < _seg.Length / 4; i++)
                {
                    double a = Math.Min(_seg[4 * i + 1], _seg[4 * i + 3]), b = Math.Max(_seg[4 * i + 1], _seg[4 * i + 3]);
                    for (int k = (int)((a - _z0) / Bin); k <= (int)((b - _z0) / Bin) && k < nb; k++) bins[k].Add(i);
                }
                _bins = Array.ConvertAll(bins, l => l.ToArray());
                // a 2D index for nearest-segment searches: a crossroads chunk's roads cover its whole square, and with the
                // z bins alone a query scanned tens of thousands of segments (2026-12-09: 1 fps, roads placed after 10
                // minutes)
                var cells = new Dictionary<long, List<int>>();
                _ci0 = int.MaxValue; _cj0 = int.MaxValue; _ci1 = int.MinValue; _cj1 = int.MinValue;
                for (int i = 0; i < _seg.Length / 4; i++)
                {
                    int a0 = (int)Math.Floor(Math.Min(_seg[4 * i], _seg[4 * i + 2]) / Cell), a1 = (int)Math.Floor(Math.Max(_seg[4 * i], _seg[4 * i + 2]) / Cell);
                    int b0 = (int)Math.Floor(Math.Min(_seg[4 * i + 1], _seg[4 * i + 3]) / Cell), b1 = (int)Math.Floor(Math.Max(_seg[4 * i + 1], _seg[4 * i + 3]) / Cell);
                    for (int ci = a0; ci <= a1; ci++)
                        for (int cj = b0; cj <= b1; cj++)
                        {
                            long key = CellKey(ci, cj);
                            if (!cells.TryGetValue(key, out var l)) cells[key] = l = new List<int>();
                            l.Add(i);
                            _ci0 = Math.Min(_ci0, ci); _ci1 = Math.Max(_ci1, ci); _cj0 = Math.Min(_cj0, cj); _cj1 = Math.Max(_cj1, cj);
                        }
                }
                _cells = new Dictionary<long, int[]>(cells.Count);
                foreach (var kv in cells) _cells[kv.Key] = kv.Value.ToArray();
            }

            const double Cell = 200;
            readonly Dictionary<long, int[]> _cells;
            int _ci0, _cj0, _ci1, _cj1;
            static long CellKey(int ci, int cj) => (long)ci * 4000037L + cj;

            /// The nearest segment to x/z by rings of cells outward, if its squared distance is below b2 (lowered).
            int Search(double x, double z, ref double b2, out double tOut)
            {
                tOut = 0;
                int found = -1;
                if (_cells == null || _cells.Count == 0) return -1;
                // the whole path farther than the best so far: nothing to look at
                double bx = Math.Max(0, Math.Max(_ci0 * Cell - x, x - (_ci1 + 1) * Cell)), bz = Math.Max(0, Math.Max(_cj0 * Cell - z, z - (_cj1 + 1) * Cell));
                if (b2 != double.MaxValue && bx * bx + bz * bz > b2) return -1;
                int pi = (int)Math.Floor(x / Cell), pj = (int)Math.Floor(z / Cell);
                int maxR = Math.Max(Math.Max(Math.Abs(pi - _ci0), Math.Abs(pi - _ci1)), Math.Max(Math.Abs(pj - _cj0), Math.Abs(pj - _cj1)));
                for (int r = 0; r <= maxR; r++)
                {
                    double gap = Math.Max(0, (r - 1) * Cell);
                    if (b2 != double.MaxValue && gap * gap > b2) break;
                    // the ring's cells that lie inside the path's cells only
                    int i0 = Math.Max(pi - r, _ci0), i1 = Math.Min(pi + r, _ci1);
                    for (int ci = i0; ci <= i1; ci++)
                    {
                        bool edgeCol = ci == pi - r || ci == pi + r;
                        if (edgeCol)
                        {
                            int j0 = Math.Max(pj - r, _cj0), j1 = Math.Min(pj + r, _cj1);
                            for (int cj = j0; cj <= j1; cj++) Check(x, z, ci, cj, ref b2, ref found, ref tOut);
                        }
                        else
                        {
                            if (pj - r >= _cj0 && pj - r <= _cj1) Check(x, z, ci, pj - r, ref b2, ref found, ref tOut);
                            if (r > 0 && pj + r >= _cj0 && pj + r <= _cj1) Check(x, z, ci, pj + r, ref b2, ref found, ref tOut);
                        }
                    }
                }
                return found;
            }

            void Check(double x, double z, int ci, int cj, ref double b2, ref int found, ref double tOut)
            {
                if (!_cells.TryGetValue(CellKey(ci, cj), out var ids)) return;
                foreach (int i in ids)
                {
                    double ax = _seg[4 * i], az = _seg[4 * i + 1], dx = _seg[4 * i + 2] - ax, dz = _seg[4 * i + 3] - az;
                    double len2 = dx * dx + dz * dz;
                    double u = len2 > 0 ? ((x - ax) * dx + (z - az) * dz) / len2 : 0;
                    u = u < 0 ? 0 : u > 1 ? 1 : u;
                    double ex = ax + u * dx - x, ez = az + u * dz - z, d2 = ex * ex + ez * ez;
                    if (d2 < b2) { b2 = d2; found = i; tOut = u; }
                }
            }

            public double Distance(double x, double z, double best)
            {
                double b2 = best == double.MaxValue ? double.MaxValue : best * best;
                Search(x, z, ref b2, out _);
                return b2 == double.MaxValue ? best : Math.Sqrt(b2);
            }

            /// The nearest segment and where on it (0..1), if nearer than `best` (which it then lowers); false if not.
            public bool Nearest(double x, double z, ref double best, out int seg, out double t)
            {
                double b2 = best == double.MaxValue ? double.MaxValue : best * best;
                seg = Search(x, z, ref b2, out t);
                if (seg < 0) return false;
                best = Math.Sqrt(b2);
                return true;
            }

            /// Writes the exact distance to this path into the cells of field f (N x N, origin ox/oz, cell m) within r
            /// cells of each segment, where smaller than what is there.
            public void Seed(float[] f, int N, double ox, double oz, double m, int r)
            {
                for (int i = 0; i < _seg.Length / 4; i++)
                {
                    double ax = _seg[4 * i], az = _seg[4 * i + 1], bx = _seg[4 * i + 2], bz = _seg[4 * i + 3];
                    int x0 = (int)Math.Floor((Math.Min(ax, bx) - ox) / m) - r, x1 = (int)Math.Ceiling((Math.Max(ax, bx) - ox) / m) + r;
                    int z0 = (int)Math.Floor((Math.Min(az, bz) - oz) / m) - r, z1 = (int)Math.Ceiling((Math.Max(az, bz) - oz) / m) + r;
                    if (x1 < 0 || z1 < 0 || x0 >= N || z0 >= N) continue;
                    x0 = Math.Max(0, x0); z0 = Math.Max(0, z0); x1 = Math.Min(N - 1, x1); z1 = Math.Min(N - 1, z1);
                    for (int zi = z0; zi <= z1; zi++)
                        for (int xi = x0; xi <= x1; xi++)
                        {
                            float d = (float)Math.Sqrt(Segment2(ox + xi * m, oz + zi * m, ax, az, bx, bz));
                            int k = zi * N + xi;
                            if (d < f[k]) f[k] = d;
                        }
                }
            }

            /// Segment `seg`'s direction (a unit vector).
            public void Direction(int seg, out double dx, out double dz)
            {
                dx = _seg[4 * seg + 2] - _seg[4 * seg]; dz = _seg[4 * seg + 3] - _seg[4 * seg + 1];
                double l = Math.Sqrt(dx * dx + dz * dz);
                if (l < 1e-9) { dx = 0; dz = 1; } else { dx /= l; dz /= l; }
            }

            /// The segments with a point within `reach` m of x/z, in order.
            public void SegsNear(double x, double z, double reach, List<int> into)
            {
                into.Clear(); double r2 = reach * reach;
                for (int i = 0; i < _seg.Length / 4; i++) if (Dist2(i, x, z) <= r2) into.Add(i);
            }
            public double Dist2(int i, double x, double z) => Segment2(x, z, _seg[4 * i], _seg[4 * i + 1], _seg[4 * i + 2], _seg[4 * i + 3]);
            public int LineOf(int seg) => SegLine()[seg];

            /// How far along segment `seg` (0..1) its point nearest to x/z is.
            public double Along(int seg, double x, double z)
            {
                double ax = _seg[4 * seg], az = _seg[4 * seg + 1], dx = _seg[4 * seg + 2] - ax, dz = _seg[4 * seg + 3] - az, l = dx * dx + dz * dz;
                return l < 1e-9 ? 0 : Math.Max(0, Math.Min(1, ((x - ax) * dx + (z - az) * dz) / l));
            }

            /// The point at segment `seg`, `t` along it.
            public void PointAt(int seg, double t, out double x, out double z)
            {
                x = _seg[4 * seg] + (_seg[4 * seg + 2] - _seg[4 * seg]) * t;
                z = _seg[4 * seg + 1] + (_seg[4 * seg + 3] - _seg[4 * seg + 1]) * t;
            }

            /// The road's height at segment `seg`, `t` along it.
            public double Y(int seg, double t, Func<double, double, double> layer, double offset)
            {
                int a = _segPt[seg];
                double ya = PointY(a, layer, offset), yb = PointY(a + 1, layer, offset);
                return ya + (yb - ya) * t;
            }

            /// The road blend at segment `seg`, `t` along it.
            public double Blend(int seg, double t, Func<double, double, double> layer)
            {
                int a = _segPt[seg];
                double ba = PointB(a, layer), bb = PointB(a + 1, layer);
                return ba + (bb - ba) * t;
            }

            double PointB(int i, Func<double, double, double> layer)
            {
                // (a planned road too: it lay on the ground everywhere while only the Extreme Peaks' links were planned, which
                // have no rivers; the forests' planned roads filled every river they crossed with ground up to the road,
                // no bridge, 2026-12-15)
                float c = _b[i];
                if (!float.IsNaN(c)) return c;
                int o = i * PointSize;
                double b = layer(_pt[o], _pt[o + 1]);
                _b[i] = (float)b;
                return _b[i];
            }

            double PointY(int i, Func<double, double, double> layer, double offset)
            {
                float c = _y[i];
                if (!float.IsNaN(c)) return c;
                int o = i * PointSize;
                double planned = _pt[o + 5];
                // (the stored float, also the first time: a grid corner asked first and one asked later got the
                // double and its float, so the road-height grid differed by which thread came first, 2026-12-20)
                if (!double.IsNaN(planned)) { _y[i] = (float)(planned + offset); return _y[i]; }
                double here = layer(_pt[o], _pt[o + 1]), hold = _pt[o + 2];
                // PointOnRoad: the dot's height (its road layer plus the offset) lerped to the layer here, plus the offset
                double y = hold >= 1 ? here : (layer(_pt[o + 3], _pt[o + 4]) + offset) * (1 - hold) + here * hold;
                y += offset;
                _y[i] = (float)y;
                return _y[i];
            }

            public double XAt(double z)
            {
                int k = (int)Math.Floor((z - _z0) / Bin);
                if (k < 0 || k >= _bins.Length) return double.NaN;
                foreach (int i in _bins[k])
                {
                    if (_main != null && !_main[i]) continue;
                    double az = _seg[4 * i + 1], bz = _seg[4 * i + 3];
                    if ((z - az) * (z - bz) > 0 || az == bz) continue;
                    double t = (z - az) / (bz - az);
                    return _seg[4 * i] + t * (_seg[4 * i + 2] - _seg[4 * i]);
                }
                return double.NaN;
            }

            static double Segment2(double x, double z, double ax, double az, double bx, double bz)
            {
                double dx = bx - ax, dz = bz - az, len2 = dx * dx + dz * dz;
                double t = len2 > 0 ? ((x - ax) * dx + (z - az) * dz) / len2 : 0;
                t = t < 0 ? 0 : t > 1 ? 1 : t;
                double ex = ax + t * dx - x, ez = az + t * dz - z;
                return ex * ex + ez * ez;
            }
        }

        static double Segment(double x, double z, double ax, double az, double bx, double bz)
        {
            double dx = bx - ax, dz = bz - az;
            double len2 = dx * dx + dz * dz;
            double t = len2 > 0 ? ((x - ax) * dx + (z - az) * dz) / len2 : 0;
            t = t < 0 ? 0 : t > 1 ? 1 : t;
            double ex = ax + t * dx - x, ez = az + t * dz - z;
            return Math.Sqrt(ex * ex + ez * ez);
        }
    }
}
