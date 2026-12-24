using System;
using System.Collections.Concurrent;

namespace Biomes.Core
{
    /// Rivers and lakes (milestone 3): where water stands and how the land is carved for it. Pure maths like the rest
    /// of the core, so every machine gets the same water from the seed.
    ///
    /// Water level. The game's land is not made by flowing water, so a river can't follow it downhill; instead every
    /// river and lake takes its level from the land smoothed over a few hundred metres (Smooth), lowered a little. A
    /// river's surface then slopes gently with the land; where the land rises across its path the river cuts a valley
    /// through it. Rivers are kept out of steep land (mountains, mesas, dunes, salt flats, badlands, canyon land: those
    /// get their water another way or none), so the slope of the water stays small.
    ///
    /// Rivers are the zero lines of a warped noise, like the canyons: a distance to the line (from the noise and its
    /// slope) gives the channel's profile. Lakes are basins on a jittered grid of cells, each with one flat level,
    /// never near the main road (a shore view, not a flooded road). Where a river crosses the road the road keeps its
    /// own height and a bridge spans it (World.RoadBlend, World.Bridge).
    public sealed class Water
    {
        readonly uint _s;
        readonly World _w;

        public Water(World world, int seed)
        {
            _w = world;
            _s = Noise.Hash((uint)seed, 300);
            // (the method groups handed to Average and SlopeOver, made once: a method group passed as a Func is a new
            // delegate at every call, ~0.4 KB of garbage per ground height in all)
            _lf25F = Lf25; _riverBaseF = RiverBase; _creekSideF = CreekSide; _localSmoothF = LocalSmooth;
        }

        readonly Func<double, double, double> _lf25F, _riverBaseF, _creekSideF, _localSmoothF;

        uint S(uint i) => Noise.Hash(_s, i);

        /// Which rivers a world has: Classic (the noise lines, as before the 2026-12-19 rivers effort) or Network (option
        /// A: RiverNet, each river one continuous line across the road's land, its water only ever going down).
        public enum RiverKinds { Classic, Network }
        public static RiverKinds Kind = RiverKinds.Classic;

        /// A world's rivers, all their switches at once (Biomes' world setting Rivers, written down with the world's seed):
        ///  - Classic: the noise rivers as they were before the 2026-12-19 rivers effort (every world made before).
        ///  - Repaired: option B of the effort (picked 2026-12-20): the same rivers, no longer broken by the
        ///    presence noise, swamps, hills, the grade at the road or a fading end there (breaks per 100 km of river
        ///    86 / 9.3 / 14 -> 4.9 / 7.1 / 8.9 on seeds 12345 / 777 / 98765).
        ///  - Network: option A (RiverNet): continuous by construction, fewer rivers, straight by the road.
        ///  - Long: Repaired's rivers going on over steeper land and through the badlands (2026-12-23, "you
        ///    cannot look into the far and see rivers": the steep rule cut a river every ~5 km, and it stopped at those lands'
        ///    borders; the middle piece 4.9 -> 15+ km on seed 12345). They still end at mountains, mesas, canyon land
        ///    (it has rivers of its own), dunes and salt flats.
        public enum RiverStyles { Classic, Repaired, Network, Long }

        /// Long's steepest land.
        public static double LongFull = 0.14, LongDry = 0.22;
        /// Long has no pools (TerraceStep 0): its water goes down smoothly with the land. In pools it was a staircase, seen
        /// close by (playtest 2026-12-24: "more like terrain but water"): slopes to 28 % at each step, now to 18 at the worst
        /// place and 1 % at most. (LongDrop: a pool's share that is its drop, were they on.)
        public static double LongDrop = 0.5;

        /// The switches of a river style (statics: before the world is made).
        public static void Use(RiverStyles s)
        {
            bool b = s == RiverStyles.Repaired || s == RiverStyles.Long, l = s == RiverStyles.Long;
            Kind = s == RiverStyles.Network ? RiverKinds.Network : RiverKinds.Classic;
            PresentLo = b ? -0.6 : -0.15; PresentHi = b ? -0.4 : 0.1;
            RiversInSwamps = b; RiversInDryLand = false; RiversInBadlands = l; SlopeFull = l ? LongFull : 0.06; SlopeDry = l ? LongDry : 0.10; NoHillRivers = !b; TiltFade = b;
            GradeFull = l ? 0.10 : b ? 0.025 : 0.04; GradeDry = l ? 0.16 : b ? 0.035 : 0.06; StepsByRoad = l; TerraceDrop = l ? LongDrop : 0.2; TerraceStep = l ? 0 : 1.2;
            FaintRoad = b ? 0.3 : Wet; Landforms.WideDunes = l;
        }
        RiverNet _net;
        public RiverNet Net => _net ??= new RiverNet(_w, this, Noise.Hash(_s, 900));
        /// (Network: Line's value is the signed distance to the nearest river line times this, like the old noise's slope)
        const double NetLineScale = 1.5e-4;
        /// (Network: how far (m) from a river's line its valley can reach)
        static double NetReach => MaxHalfWidth + 24 + RiverNet.MaxCut / RiverNet.ValleySlope;

        /// Off for comparisons (and the milestone 1 land).
        public bool On = true;

        // ------------------------------------------------------------------ the smoothed land (water levels)

        /// A cached grid of one function, bilinear between its corners.
        public sealed class Grid
        {
            readonly double _cell; readonly int _block; readonly Func<double, double, double> _f;
            readonly ConcurrentDictionary<long, float[]> _blocks = new ConcurrentDictionary<long, float[]>();
            public Grid(double cell, int block, Func<double, double, double> f) { _cell = cell; _block = block; _f = f; }

            public double At(double x, double z)
            {
                double size = _cell * _block;
                long bx = (long)Math.Floor(x / size), bz = (long)Math.Floor(z / size);
                long key = bx * 4000037L + bz;
                int m = _block + 1;
                if (!_blocks.TryGetValue(key, out var g))
                {
                    // (a corner is worked out when a point in one of its cells is first asked for: an intersection asks for
                    // one height, and working out the block's other 285 corners took half its road's planning, 2026-12-23)
                    g = new float[m * m];
                    for (int k = 0; k < g.Length; k++) g[k] = float.NaN;
                    if (_blocks.Count > 20000) _blocks.Clear();
                    g = _blocks.GetOrAdd(key, g);
                }
                double fx = (x - bx * size) / _cell, fz = (z - bz * size) / _cell;
                int ix = Math.Min(_block - 1, (int)fx), iz = Math.Min(_block - 1, (int)fz);
                double tx = fx - ix, tz = fz - iz;
                float c00 = Corner(g, m, ix, iz, bx, bz), c10 = Corner(g, m, ix + 1, iz, bx, bz), c01 = Corner(g, m, ix, iz + 1, bx, bz), c11 = Corner(g, m, ix + 1, iz + 1, bx, bz);
                double a = c00 + (c10 - c00) * tx;
                double b = c01 + (c11 - c01) * tx;
                return a + (b - a) * tz;
            }

            float Corner(float[] g, int m, int i, int j, long bx, long bz)
            {
                float v = g[j * m + i];
                if (!float.IsNaN(v)) return v;
                double size = _cell * _block;
                return g[j * m + i] = (float)_f(bx * size + i * _cell, bz * size + j * _cell);   // (two threads at once: the same number)
            }
        }

        Grid _smooth, _lf100, _lf25;

        /// The landform itself on cached grids (100 m and 25 m): the averages below read these, so each landform is
        /// worked out once per cell instead of once per average that needs it (2026-12-09 in the game: a landform
        /// costs tens of microseconds there, and new ground took 16 % longer with the averages made from it directly).
        double Lf100(double x, double z) => (_lf100 ??= new Grid(100, 16, (px, pz) => _w.Landform(px, pz))).At(x, z);
        double Lf25(double x, double z) => (_lf25 ??= new Grid(25, 16, (px, pz) => _w.Landform(px, pz))).At(x, z);

        /// The landform averaged over a disc of 750 m (seventeen samples on two rings), on a cached 100 m grid: what
        /// rivers and lakes take their level from.
        public double Smooth(double x, double z) => (_smooth ??= new Grid(100, 16, (px, pz) => Average(Lf100, px, pz, 350, 750))).At(x, z);

        /// The landform averaged over 120 m (nine samples): a valley's floor, which a river follows down where it runs
        /// into a valley below the wide average (else it would stand on banks above the valley).
        public double LocalSmooth(double x, double z) => Average(_lf25F, x, z, 120, 0);

        static double Average(Func<double, double, double> f, double x, double z, double r1, double r2)
        {
            double sum = f(x, z); int n = 1;
            for (int k = 0; k < 8; k++)
            {
                double ang = k * Math.PI / 4, ang2 = ang + Math.PI / 8;
                sum += f(x + r1 * Math.Cos(ang), z + r1 * Math.Sin(ang)); n++;
                if (r2 > 0) { sum += f(x + r2 * Math.Cos(ang2), z + r2 * Math.Sin(ang2)); n++; }
            }
            return sum / n;
        }

        // ------------------------------------------------------------------ rivers

        /// How much river the land allows here, 0..1: rivers run through the gentle, not-dry biomes.
        public double RiverRoom(BiomeWeights w) => Room(w, RiversInSwamps, RiversInDryLand, NoHillRivers, RiversInBadlands);

        /// The same for creeks and lakes, which keep the rivers' first rules (no swamps, no dry land, none in the hills).
        public double StillRoom(BiomeWeights w) => Room(w, false, false, true);

        static double Room(BiomeWeights w, bool inSwamps, bool inDryLand, bool noHills, bool inBadlands = false)
        {
            double no = w.Of(Biome.Dunes) + w.Of(Biome.SaltFlat) + w.Of(Biome.Mesas) + w.Of(Biome.Mountains) + w.Of(Biome.ExtremePeaks);
            if (!inSwamps) no += w.Of(Biome.Swamp);
            if (!inDryLand) no += (inBadlands ? 0 : w.Of(Biome.Badlands)) + w.Of(Biome.CanyonLand);
            // nor in the game's own hills, steeper than a river's pools can step down (Terrace): there they ran in pieces,
            // and their bridges cut rocky gorges into the hills (the 2026-12-19 river audit, seed 777 at 63 and 242 km)
            if (noHills) no += 0.5 * w.Of(Biome.Hills);
            return Noise.SmoothStep(0.35, 0.05, no);
        }

        /// A river's channel half-width (m) and depth (m) here, at full strength.
        public const double MinHalfWidth = 9, MaxHalfWidth = 32, MinDepth = 2.2, MaxDepth = 4.5;
        /// How far (m) beyond the channel its banks slope back to the land.
        public const double Bank = 110;
        /// How far below the smoothed land the water stands.
        public const double RiverDrop = 3;
        /// From this strength on a river has water (and its channel is carved in full).
        public const double Wet = 0.1;
        /// A river carves its channel (and holds water in it) in full from strength Wet, none at FadeLo: between the two
        /// its channel blends into the land.
        public static double FadeLo = 0.02;
        /// The rivers' presence (a 30 km noise): none under PresentLo, in full from PresentHi.
        public static double PresentLo = -0.15, PresentHi = 0.1;
        /// Rivers go on through swamps, and through the badlands and canyon land (off: they fade out there).
        public static bool RiversInSwamps = false, RiversInDryLand = false;
        /// The badlands alone (style Long). The canyon land keeps its own river: a second one there met it 6 m higher or lower.
        public static bool RiversInBadlands = false;
        const double FarNoise = 0.06;
        /// A swamp's pools: patches of a pool noise well inside the swamp (not near the road), each with its water a
        /// little under the land averaged over 120 m, carved like small lakes: below the level where the patch is
        /// strong (over 0.5: water), a bank just above it around (so no water edge stands over lower ground). Returns
        /// the patch's strength 0..1 and the pool's level. (A level that followed the wide average flooded every valley
        /// in a swamp's 2.4 km fade, and an absolute one the whole fade and its road: seed 777 at -588.6 km.)
        public double SwampPool(double x, double z, BiomeWeights w, double roadDist, out double level)
        {
            level = double.NaN;
            double sw = w.Of(Biome.Swamp);
            if (sw < 0.6) return 0;
            double m = Noise.SmoothStep(0.02, 0.3, Noise.Fbm(x, z, 180, 2, S(80))) * Noise.SmoothStep(0.6, 0.8, sw) * Noise.SmoothStep(25, 70, roadDist);
            if (m <= 0) return 0;
            if (RiversInSwamps || Kind == RiverKinds.Network)
            {
                // (a river going on through the swamp: no pool on its channel or banks, the two levels fought there)
                River(x, z, w, out double rdist, out double rhw, out _, out double rst);
                if (rst > FadeLo) m *= Noise.SmoothStep(rhw + 0.5 * Bank, rhw + Bank, rdist);
                if (m <= 0) return 0;
            }
            level = LocalSmooth(x, z) - 0.15;
            // only on flat land: where the swamp blends into steeper neighbours the level would tilt
            double gx = LocalSmooth(x + 30, z) - LocalSmooth(x - 30, z), gz = LocalSmooth(x, z + 30) - LocalSmooth(x, z - 30);
            m *= Noise.SmoothStep(0.025, 0.012, Math.Sqrt(gx * gx + gz * gz) / 60);
            return m;
        }

        /// The river nearest x/z: the distance to its middle line (m), its half-width and depth here, its strength
        /// (0: no river), all 0/MaxValue where there is none.
        public void River(double x, double z, BiomeWeights w, out double dist, out double halfWidth, out double depth, out double strength)
            => River(x, z, w, out dist, out halfWidth, out depth, out strength, out _, out _);

        /// The same, and the nearest point of the river's middle line (cx, cz), where its level is taken: one level
        /// across the river's width.
        public void River(double x, double z, BiomeWeights w, out double dist, out double halfWidth, out double depth, out double strength, out double cx, out double cz)
        {
            dist = double.MaxValue; halfWidth = 0; depth = 0; strength = 0; cx = x; cz = z;
            if (!On) return;
            double room = Kind == RiverKinds.Network ? 1 : RiverRoom(w);
            if (room <= 0) return;
            // the last answer on this thread: a terrain tile's point asks it for its height (Carve), its colour (Level) and
            // the road's pull (RiverUnder), one after another (4.4 us each off-game, most of a point's cost). Its only
            // inputs are x, z and the room (w enters only through it), so the answer is the same to the bit.
            if (ReferenceEquals(_rOwner, this) && _rx == x && _rz == z && _rRoom == room)
            {
                dist = _rDist; halfWidth = _rHw; depth = _rDepth; strength = _rStrength; cx = _rCx; cz = _rCz;
                return;
            }
            RiverUncached(x, z, room, out dist, out halfWidth, out depth, out strength, out cx, out cz);
            RiverWorked++;
            _rOwner = this; _rx = x; _rz = z; _rRoom = room;
            _rDist = dist; _rHw = halfWidth; _rDepth = depth; _rStrength = strength; _rCx = cx; _rCz = cz;
        }

        /// Tests: how often this thread worked a river out in full (the last answer not reused).
        [ThreadStatic] public static long RiverWorked;
        [ThreadStatic] static Water _rOwner;
        [ThreadStatic] static double _rx, _rz, _rRoom, _rDist, _rHw, _rDepth, _rStrength, _rCx, _rCz;

        void RiverUncached(double x, double z, double room, out double dist, out double halfWidth, out double depth, out double strength, out double cx, out double cz)
        {
            dist = double.MaxValue; halfWidth = 0; depth = 0; strength = 0; cx = x; cz = z;
            if (Kind == RiverKinds.Network)
            {
                if (!Net.Nearest(x, z, NetReach, out dist, out halfWidth, out strength, out cx, out cz, out _)) { dist = double.MaxValue; strength = 0; return; }
                if (strength <= 0.02) { strength = 0; dist = double.MaxValue; return; }
                double nsize = Noise.To01(Noise.Fbm(cx, cz, 12000, 2, S(2)));
                depth = (MinDepth + (MaxDepth - MinDepth) * nsize) * (0.5 + 0.5 * strength);
                return;
            }
            // the rivers' own presence: long stretches of river and long stretches without
            double present = Noise.SmoothStep(PresentLo, PresentHi, Noise.Fbm(x, z, 30000, 2, S(1)));
            strength = room * present;
            if (strength <= 0.02) { strength = 0; return; }
            // the middle line: a zero of a warped noise, its distance from the noise over the size of its slope. The
            // noise's slope stays under 3e-4 per m (measured over 200 000 points), so where the noise is above
            // FarNoise the point is over 200 m from any river: done after one noise
            double n = Line(x, z);
            if (Math.Abs(n) > FarNoise) { strength = 0; return; }
            const double e = 2;
            double nx = Line(x + e, z), nz = Line(x, z + e);
            double gx = (nx - n) / e, gz = (nz - n) / e, grad = Math.Sqrt(gx * gx + gz * gz);
            if (grad < 1e-9) { strength = 0; return; }
            dist = Math.Abs(n) / grad;
            if (dist > MaxHalfWidth + Bank) { strength = 0; dist = double.MaxValue; return; }
            cx = x - n * gx / (grad * grad); cz = z - n * gz / (grad * grad);
            // near the main road (which runs north) a river crosses it, never runs along it: a bridge along the road
            // would be kilometres long. Where the river's line runs within ~50 degrees of north it fades out there.
            double rd = _w.RoadDistance(x, z);
            if (rd < 900) strength *= NearRoad(x, z, gx, gz, grad, cx, cz, rd, out _, out _);
            // not where even the smoothed land is steep: the water's surface would tilt
            if (strength > 0.02)
            {
                // (over 300 m and a wider band: measured over 100 m on the rolling relief the slope crossed the band
                // within metres along the line, so rivers ended abruptly, a dry channel and its banks cut off square,
                // and came back further on: playtest 2026-12-14, rivers stopping and starting)
                strength *= Noise.SmoothStep(SlopeDry, SlopeFull, Math.Max(SlopeOver(_riverBaseF, cx, cz, 150), SlopeOver(_riverBaseF, cx, cz, 60)));
            }
            if (strength <= 0.02) { strength = 0; dist = double.MaxValue; return; }
            double size = Noise.To01(Noise.Fbm(x, z, 12000, 2, S(2)));
            halfWidth = (MinHalfWidth + (MaxHalfWidth - MinHalfWidth) * size) * (0.4 + 0.6 * strength);
            depth = (MinDepth + (MaxDepth - MinDepth) * size) * (0.5 + 0.5 * strength);
        }

        /// Debug: what River() multiplies its strength by at x/z (room, presence, road grade, across the road, the land's
        /// slope) and the distance to the middle line; NaN distance where no line is near.
        public (double room, double present, double grade, double across, double slope, double dist, double rd) RiverFactors(double x, double z)
        {
            var w = _w.Regions.Weights(x, z);
            double room = RiverRoom(w), present = Noise.SmoothStep(PresentLo, PresentHi, Noise.Fbm(x, z, 30000, 2, S(1)));
            double n = Line(x, z); const double e = 2;
            if (Math.Abs(n) > FarNoise) return (room, present, 1, 1, 1, double.NaN, double.NaN);
            double gx = (Line(x + e, z) - n) / e, gz = (Line(x, z + e) - n) / e, gg = Math.Sqrt(gx * gx + gz * gz);
            double dist = Math.Abs(n) / gg, cx = x - n * gx / (gg * gg), cz = z - n * gz / (gg * gg);
            double rd = _w.RoadDistance(x, z), gradeF = 1, acrossF = 1;
            if (rd < 900) NearRoad(x, z, gx, gz, gg, cx, cz, rd, out gradeF, out acrossF);
            double slopeF = Noise.SmoothStep(SlopeDry, SlopeFull, Math.Max(SlopeOver(_riverBaseF, cx, cz, 150), SlopeOver(_riverBaseF, cx, cz, 60)));
            return (room, present, gradeF, acrossF, slopeF, dist, rd);
        }

        /// Debug: walk a river's middle line from near x/z both ways (half m each way, every step m) and give at each point
        /// the factors River() multiplies its strength by, the level, the ground and the water there.
        public string RiverWalk(double x, double z, double half, double step)
        {
            var sb = new System.Text.StringBuilder();
            double n0 = Line(x, z); const double e = 2;
            double gx0 = (Line(x + e, z) - n0) / e, gz0 = (Line(x, z + e) - n0) / e, g0 = gx0 * gx0 + gz0 * gz0;
            if (g0 < 1e-18) return "no line";
            double sx = x - n0 * gx0 / g0, sz = z - n0 * gz0 / g0;
            for (int dir = -1; dir <= 1; dir += 2)
            {
                double px = sx, pz = sz;
                for (double t = 0; t <= half; t += step)
                {
                    double n = Line(px, pz), gx = (Line(px + e, pz) - n) / e, gz = (Line(px, pz + e) - n) / e, gg = Math.Sqrt(gx * gx + gz * gz);
                    px -= n * gx / (gg * gg); pz -= n * gz / (gg * gg);
                    if (dir == 1 || t > 0)
                    {
                        var w = _w.Regions.Weights(px, pz);
                        double room = RiverRoom(w), present = Noise.SmoothStep(PresentLo, PresentHi, Noise.Fbm(px, pz, 30000, 2, S(1)));
                        double rd = _w.RoadDistance(px, pz), gradeF = 1, acrossF = 1;
                        if (rd < 900) NearRoad(px, pz, gx, gz, gg, px, pz, rd, out gradeF, out acrossF);
                        double s150 = SlopeOver(_riverBaseF, px, pz, 150), s60 = SlopeOver(_riverBaseF, px, pz, 60);
                        double slopeF = Noise.SmoothStep(SlopeDry, SlopeFull, Math.Max(s150, s60));
                        River(px, pz, w, out double dd, out double hw, out double dep, out double st);
                        sb.Append($"{(dir * t):0} ({px:0},{pz:0}) rd {rd:0} room {room:0.00} present {present:0.00} grade {gradeF:0.00} across {acrossF:0.00} slope {slopeF:0.00} ({s150:0.000}/{s60:0.000}) st {st:0.00} hw {hw:0} level {RiverLevel(px, pz, rd):0.00} base {RiverBase(px, pz):0.00} ground {_w.Height(px, pz):0.00} water {Level(px, pz):0.00}\n");
                    }
                    // along the line (its tangent), this way
                    double tx = -gz / gg * dir, tz = gx / gg * dir;
                    px += tx * step; pz += tz * step;
                }
            }
            return sb.ToString();
        }

        /// How much of a river near the road is left (0..1), and its two fades: along it the water tilts with the road's
        /// grade where its level is held under the road (RiverLevel: not where that tilt is over ~1.5 %, a river at an
        /// angle beside a steep stretch); and a river running along the road, close to it, fades (a bridge along the
        /// road would be kilometres long).
        /// (Each only where it matters: applied everywhere within 700 m, the grade fade dried 53 % of the river line near
        /// the road on seed 12345 and the rivers stopped short of the bridge on one side, playtest 2026-12-14.)
        /// The level a river would be held at near the road (RiverLevel's `under`), from the road's plain surface at its
        /// nearest point (no fords: they ask the rivers).
        double HeldPlain(double x, double z, out double under)
        {
            double rd = _w.RoadDistance(x, z);
            _w.RoadDir(x, z, out double rdx, out double rdz);
            double px, pz; var f = _w.RoadNearest;
            if (f == null || !f(x, z, out px, out pz))
            {
                double ax = x + rdz * rd, az = z - rdx * rd, bx = x - rdz * rd, bz = z + rdx * rd;
                bool a = _w.RoadDistance(ax, az) <= _w.RoadDistance(bx, bz);
                px = a ? ax : bx; pz = a ? az : bz;
            }
            double road = _w.RoadSurfacePlain(px, pz);
            if (double.IsNaN(road)) road = _w.RoadHeightPlain(x, z);
            under = road - RoadRoom + RoadRamp * Math.Max(0, rd - 40);
            return Math.Min(Terrace(RiverBase(x, z)), under);
        }

        double NearRoad(double x, double z, double gx, double gz, double grad, double cx, double cz, double rd, out double gradeF, out double acrossF)
        {
            gradeF = acrossF = 1;
            _w.RoadDir(x, z, out double rdx, out double rdz);
            double along = Math.Abs(-gz * rdx + gx * rdz) / grad;   // the river's line against the road's direction
            double across = Math.Sqrt(Math.Max(0, 1 - along * along));   // 1: straight across the road
            if (rd < 700)
            {
                double rdc = _w.RoadDistance(cx, cz);
                // (the road layer, not its surface: the surface asks about rivers (fords), which asked this again)
                RoadNearest(cx, cz, rdc, out double grade, false);
                double under = _w.RoadHeightPlain(cx, cz) - RoadRoom + RoadRamp * Math.Max(0, rdc - 40);
                if (TiltFade) HeldPlain(cx, cz, out under);
                double held = Noise.SmoothStep(-1.0, 0.5, RiverBase(cx, cz) - under);   // 1: its level is the road's
                double tilt = grade * along;
                if (TiltFade && held > 0)
                {
                    // the held level's own slope along the river (its line's tangent, 25 m each way): where a river passes
                    // a sloping road at an angle the nearest road point runs along the road faster than the river goes,
                    // and grade x along understated it (6 % water over 50 m, the 2026-12-19 rivers effort, seed 98765)
                    double tx = -gz / grad, tz = gx / grad;
                    // (from the road layer, as `under` above: the road's surface asks about fords, which ask this)
                    double l1 = HeldPlain(cx + 25 * tx, cz + 25 * tz, out _), l2 = HeldPlain(cx - 25 * tx, cz - 25 * tz, out _);
                    tilt = Math.Max(tilt, Math.Abs(l1 - l2) / 50);
                }
                gradeF = 1 - held * (1 - Noise.SmoothStep(GradeDry, GradeFull, tilt));
            }
            // (only when nearly along it, within ~20 degrees: at 50 the river stopped short of the road on both sides,
            // two pieces with a gap, playtest 2026-12-14; crossing at an angle, a longer bridge. Within
            // AlongReach: beyond, its banks are clear of the road; out to 700 m it left gaps where a river bent)
            acrossF = Noise.Lerp(Noise.SmoothStep(0.25, 0.42, across), 1, Noise.SmoothStep(AlongReach - 100, AlongReach, rd));
            return gradeF * acrossF;
        }

        /// Where a river's level is held at the road's (under a bridge) and the river runs at an angle to a sloping road,
        /// its water tilts with the road's grade along it: it fades from GradeFull, gone at GradeDry. (0.012/0.02 until
        /// 2026-12-19: rivers dried 100-130 m from the road where they met it at an angle on a slope, a dry gap beside
        /// the bridge from the air, seed 12345 49 km; 4 % of the river line near the road on seed 98765, now 0.)
        public static double GradeFull = 0.04, GradeDry = 0.06;
        /// The fade measures the held water's own slope along the river too (off: the road's grade along it only).
        public static bool TiltFade = false;
        /// Within 60 m + RiverBridgeRamp of the road a river has water only from this strength (Wet before).
        public static double FaintRoad = Wet;

        /// How far from the road (m) a river running along it fades out (its half-width and banks clear of the road).
        public static double AlongReach = 130;

        /// How far (m) beyond a river's channel the ground beside a bridge comes down from the road (RiverUnder).
        public static double RiverBridgeRamp = 60;

        /// The land's slope (along RiverBase, over 120 and 300 m) from which a river fades and at which it is gone.
        /// (0.024/0.040 until 2026-12-19: a river's surface followed the land and tilted, so it dried wherever the land
        /// was steeper; a fifth of every river line was dry, rivers in pieces. Now a river steps down in pools, Terrace.)
        public static double SlopeFull = 0.06, SlopeDry = 0.10;

        /// A river's level in pools (2026-12-19, "many issues related to its rivers": rivers stopping and
        /// starting): flat for most of each TerraceStep m its base falls, then a short drop (TerraceDrop of it, a small
        /// rapid) to the next pool; never over the base (inside its banks). 0: the base as it is (a tilted surface).
        public static double TerraceStep = 1.2, TerraceDrop = 0.2, BankLead = 0.2;
        /// No rivers in the game's own hills (RiverRoom). Off: as before 2026-12-19.
        public static bool NoHillRivers = true;
        public static double Terrace(double b)
        {
            if (TerraceStep <= 0) return b;
            double q = b / TerraceStep, fl = Math.Floor(q);
            return TerraceStep * (fl + Noise.SmoothStep(1 - TerraceDrop, 1, q - fl));
        }
        /// The banks' level for a base b: the pool's, rising to the next pool's a little before the water drops to it.
        public static double TerraceBank(double b)
        {
            if (TerraceStep <= 0) return b;
            double q = b / TerraceStep, fl = Math.Floor(q);
            return TerraceStep * (fl + Noise.SmoothStep(1 - TerraceDrop - BankLead, 1 - TerraceDrop, q - fl));
        }

        /// Whether a river's level at its middle point x/z is in a drop between pools (or within `margin` of the base's
        /// fall of one): tests skip those when they measure how gentle a water surface is.
        /// Tests: the base of the river whose channel x/z is in, at its middle line (what its level is made from); NaN
        /// where no river is.
        public double RiverBaseAt(double x, double z)
        {
            River(x, z, _w.Regions.Weights(x, z), out double d, out double hw, out _, out double st, out double cx, out double cz);
            if (Kind == RiverKinds.Network) return st > 0 && d < hw ? Net.BaseNear(cx, cz) : double.NaN;
            return st > 0 && d < hw ? (StepsByRoad ? LakeHeld(cx, cz, SteppedBase(cx, cz, 0)) : RiverBase(cx, cz)) : double.NaN;
        }

        public bool InDrop(double x, double z, double margin)
        {
            if (TerraceStep <= 0) return false;
            double q = (StepsByRoad ? SteppedBase(x, z, 0) : RiverBase(x, z)) / TerraceStep, f = q - Math.Floor(q);
            return f > 1 - TerraceDrop - margin / TerraceStep || f < margin / TerraceStep;
        }

        /// How much of Landforms' short hills there is here, 0..1: none along rivers and creeks (they run through flat
        /// valley floors between the rises), by their lines' noise alone (no land: the land asks this). In full wherever
        /// their water can be (from a strength of 0.02 on: a fading river's thin water stood over the hills' dips).
        public double ShortRoom(double x, double z)
        {
            if (!On) return 1;
            var bw = _w.Regions.Weights(x, z);
            double room = RiverRoom(bw), croom = StillRoom(bw);
            if (room <= 0 && croom <= 0) return 1;
            double f = 1;
            double present = room * Noise.SmoothStep(PresentLo, PresentHi, Noise.Fbm(x, z, 30000, 2, S(1)));
            if (present > 0.004) f = 1 - (1 - Noise.SmoothStep(ShortQuietRiver, ShortQuietRiver * 2.5, Math.Abs(Line(x, z)))) * Noise.SmoothStep(0.004, 0.025, present);
            double cpresent = croom * Noise.SmoothStep(-0.1, 0.15, Noise.Fbm(x, z, 14000, 2, S(31)));
            if (cpresent > 0.004) f = Math.Min(f, 1 - (1 - Noise.SmoothStep(ShortQuietCreek, ShortQuietCreek * 2.5, Math.Abs(CreekLine(x, z)))) * Noise.SmoothStep(0.004, 0.025, cpresent));
            return f;
        }

        /// Line noise (river, creek) under which the short hills are gone (and from 2.5 times it in full).
        public static double ShortQuietRiver = 0.016, ShortQuietCreek = 0.012;

        /// Tests: the river line noise (a river's middle line is its zero).
        public double LineValue(double x, double z) => Kind == RiverKinds.Network ? Net.SignedKept(x, z) * NetLineScale : Line(x, z);

        double Line(double x, double z)
        {
            if (Kind == RiverKinds.Network) return Net.Signed(x, z) * NetLineScale;
            // the last answer on this thread: the short hills (ShortRoom) and the river (River) ask it at the same point
            if (ReferenceEquals(_lOwner, this) && _lx == x && _lz == z) return _ln;
            double wx = x + 1500 * Noise.Fbm(x, z, 9000, 3, S(3));
            double wz = z + 1500 * Noise.Fbm(z, x, 9000, 3, S(4));
            double n = Noise.Fbm(wx, wz, 16000, 3, S(5));
            var jn = _w.Junctions; if (jn != null && !_bare) n += jn.River(x, z);
            _lOwner = this; _lx = x; _lz = z; _ln = n;
            return n;
        }

        [ThreadStatic] static Water _lOwner;
        [ThreadStatic] static double _lx, _lz, _ln;

        // ------------------------------------------------------------------ canyon rivers

        /// A river down the middle of a main canyon's flat floor (canyon land only, deep inside it): its water 1 m
        /// under the floor, a channel a fifth of the floor's width, 2 m deep. Only where the floor is gentle (the canyons
        /// grow shallower toward the road, their floor climbing there: the river fades out).
        public const double CanyonChannel = 0.05, CanyonDrop = 1.0, CanyonDepth = 2.0;

        /// Its strength (0: none), the distance in the canyon's own measure (t / CanyonChannel: under 1 in the
        /// channel) and the water's level.
        public double CanyonRiver(double x, double z, BiomeWeights w, double roadDist, out double tc, out double level)
        {
            tc = double.MaxValue; level = double.NaN;
            if (!On) return 0;
            double cs = World.CanyonStrength(w);
            // not near the road: the road runs on the floor there (no room for a bridge over the water)
            double st = Noise.SmoothStep(0.93, 0.99, cs) * Noise.SmoothStep(300, 800, roadDist);
            if (st <= 0) return 0;
            _w.Forms.MainCanyon(x, z, roadDist, out double t, out double depth);
            if (t > 0.25) return 0;
            // (beside a junction the canyon's floor climbs to it: the river ends well before)
            if (_w.Junctions != null) { st *= Noise.SmoothStep(0.9, 1, _w.Junctions.Canyon(x, z)); if (st <= 0) return 0; }
            tc = t / CanyonChannel;
            level = CanyonFloor(x, z, w, roadDist) - CanyonDrop;
            // the floor's slope, each point with its own biome weights (the canyon's strength falls off at its edge)
            double sx = FloorAt(x + 50, z) - FloorAt(x - 50, z), sz = FloorAt(x, z + 50) - FloorAt(x, z - 50);
            st *= Noise.SmoothStep(0.035, 0.02, Math.Sqrt(sx * sx + sz * sz) / 100);
            return st;
        }

        double FloorAt(double x, double z) => CanyonFloor(x, z, _w.Regions.Weights(x, z), _w.RoadDistance(x, z));

        /// The canyon's floor height here (its landform less its full depth, as World.Land cuts it on the floor).
        double CanyonFloor(double x, double z, BiomeWeights w, double roadDist)
        {
            _w.Forms.MainCanyon(x, z, roadDist, out _, out double depth);
            return _w.Landform(x, z, w, roadDist) - depth * World.CanyonStrength(w);
        }

        // ------------------------------------------------------------------ creeks and fords

        /// Creeks: a second, smaller network (3-5 m half-width, under a metre deep) through the same land as the rivers.
        /// They cross the road at grade, not under a bridge: where a creek's own level is near the road's surface, a
        /// ford (its water stands FordDepth over the road, cars drive through); where the road stands well above it,
        /// the creek ends at the road's embankment (a culvert under it, not drawn).
        public const double CreekMinHalfWidth = 2.5, CreekMaxHalfWidth = 5, CreekMinDepth = 0.5, CreekMaxDepth = 1.0, CreekBank = 35, FordDepth = 0.2, FordDip = 0.6;
        /// How far either side of the creek's middle line a ford's dip reaches (m): the game builds the road from points
        /// every 10 m, straight between, so a dip must be some of those long to show in the road (a 12 m one was lost).
        public const double FordDipHalf = 18;
        /// On the road and beside it (RoadSide shapes this to the road), a ford's water reaches as far as the dipped road
        /// is under it: it ends where the road comes up out of it, along a curve, not cut at the creek's edge.
        public const double FordWaterRoadDist = 6;
        /// The dip's steepest slope, for turning a depth into a distance at the water's edge (CreekInside).
        const double DipSlope = FordDip * 1.5 / FordDipHalf;
        /// How far over the dip (as worked out here) a ford's water still reaches, for the game's straight road between
        /// its points (where the road is higher, it hides the water).
        const double FordWaterSlack = 0.12;

        const double CreekFarNoise = 0.045;

        public void Creek(double x, double z, BiomeWeights w, out double dist, out double halfWidth, out double depth, out double strength, out double cx, out double cz)
        {
            dist = double.MaxValue; halfWidth = 0; depth = 0; strength = 0; cx = x; cz = z;
            if (!On) return;
            double room = StillRoom(w);
            if (room <= 0) return;
            double present = Noise.SmoothStep(-0.1, 0.15, Noise.Fbm(x, z, 14000, 2, S(31)));
            strength = room * present;
            if (strength <= 0.02) { strength = 0; return; }
            double n = CreekLine(x, z);
            if (Math.Abs(n) > CreekFarNoise) { strength = 0; return; }
            const double e = 2;
            double nx = CreekLine(x + e, z), nz = CreekLine(x, z + e);
            double gx = (nx - n) / e, gz = (nz - n) / e, grad = Math.Sqrt(gx * gx + gz * gz);
            if (grad < 1e-9) { strength = 0; return; }
            dist = Math.Abs(n) / grad;
            if (dist > CreekMaxHalfWidth + CreekBank) { strength = 0; dist = double.MaxValue; return; }
            cx = x - n * gx / (grad * grad); cz = z - n * gz / (grad * grad);
            double rd = _w.RoadDistance(x, z);
            if (rd < 400)
            {
                _w.RoadDir(x, z, out double rdx, out double rdz);
                double along = Math.Abs(-gz * rdx + gx * rdz) / grad;
                // a ford across the road, at 60 degrees or more: at a shallower angle its water lay along the road
                // for 20-30 m, a flat sheet (2026-12-13)
                double across = Math.Sqrt(Math.Max(0, 1 - along * along));
                strength *= Noise.Lerp(Noise.SmoothStep(0.8, 0.92, across), 1, Noise.SmoothStep(120, 400, rd));
            }
            if (strength > 0.02)
            {
                // (over 240 m: see River's; over 60 m it cut creeks off within 10 m, a channel's banks left standing
                // over the lower land beyond: 2.7 m, seed 1 at -70.3 km)
                strength *= Noise.SmoothStep(0.023, 0.011, Math.Max(SlopeOver(_creekSideF, cx, cz, 120), SlopeOver(_creekSideF, cx, cz, 45)));
            }
            // a creek ends before it reaches a river or a lake: two levels side by side (a ford beside a river's
            // bridge, a creek's bank over a river's water) made steps and covered water
            if (strength > 0.02)
            {
                River(x, z, w, out double rdist, out double rhw, out _, out double rst);
                if (rst > 0.02) strength *= Noise.SmoothStep(rhw + 40, rhw + Bank + 40, rdist);
                var lake = LakeAt(x, z, out double ls);
                if (lake != null) strength *= Noise.SmoothStep(1.1, ShoreOut, ls);
            }
            if (strength <= 0.02) { strength = 0; dist = double.MaxValue; return; }
            double size = Noise.To01(Noise.Fbm(x, z, 6000, 2, S(32)));
            halfWidth = (CreekMinHalfWidth + (CreekMaxHalfWidth - CreekMinHalfWidth) * size) * (0.6 + 0.4 * strength);
            depth = (CreekMinDepth + (CreekMaxDepth - CreekMinDepth) * size) * (0.6 + 0.4 * strength);
        }

        double CreekLine(double x, double z)
        {
            double wx = x + 500 * Noise.Fbm(x, z, 3000, 3, S(33));
            double wz = z + 500 * Noise.Fbm(z, x, 3000, 3, S(34));
            double n = Noise.Fbm(wx, wz, 7000, 3, S(35));
            var jn = _w.Junctions; if (jn != null && !_bare) n += jn.Creek(x, z);
            return n;
        }

        /// The lines without the junctions' push: what Junctions measures the push from.
        [ThreadStatic] static bool _bare;
        public double BareRiverLine(double x, double z) { bool was = _bare; _bare = true; _lOwner = null; try { return Line(x, z); } finally { _bare = was; _lOwner = null; } }
        public double BareCreekLine(double x, double z) { bool was = _bare; _bare = true; try { return CreekLine(x, z); } finally { _bare = was; } }

        /// A creek's level before the road: a little under the land around it.
        /// The slope (rise per metre) of f at x/z, over 2r.
        static double SlopeOver(Func<double, double, double> f, double x, double z, double r)
        {
            double sx = f(x + r, z) - f(x - r, z), sz = f(x, z + r) - f(x, z - r);
            return Math.Sqrt(sx * sx + sz * sz) / (2 * r);
        }

        double CreekBase(double x, double z) => Math.Min(Smooth(x, z) - 1.2, LocalSmooth(x, z) - 0.4);

        /// How much of a ford there is at a creek's middle-line point near the road, 0..1: its own level within about a
        /// metre and a half of the road's surface there.
        public double Fordness(double cx, double cz)
        {
            double road = _w.RoadSurfacePlain(cx, cz);
            double gap = road - CreekBase(cx, cz);
            if (double.IsNaN(gap)) return 0;
            double f = Noise.SmoothStep(1.8, 1.2, gap) * Noise.SmoothStep(-1.0, -0.4, gap);
            // only where the road is nearly level: a ford's water follows the road's surface across it
            double grade = Math.Abs(_w.RoadSurfacePlain(cx, cz + 20) - _w.RoadSurfacePlain(cx, cz - 20)) / 40;
            f *= Noise.SmoothStep(0.035, 0.02, grade);
            // one or the other, not a half-ford with its water part way between
            return Noise.SmoothStep(0.48, 0.52, f);
        }

        /// A creek's level at its middle line: near the road either FordDepth over the bottom of the road's dip (a
        /// ford) or at least 1.2 m under the road (it ends at the embankment), blended in over 40-200 m.
        public double CreekLevel(double cx, double cz, double roadDist)
        {
            double level = CreekSide(cx, cz);
            if (roadDist < 200)
            {
                double road = _w.RoadSurfacePlain(cx, cz);
                if (double.IsNaN(road)) return level;
                double f = Fordness(cx, cz);
                double near = Noise.Lerp(Math.Min(level, road - 1.2), road - FordDip + FordDepth, f);
                level = Noise.Lerp(near, level, Noise.SmoothStep(40, 200, roadDist));
            }
            return level;
        }

        /// Is the water here a river's (not a creek's, a lake's or a pool's)?
        public bool RiverHere(double x, double z)
        {
            var w = _w.Regions.Weights(x, z);
            River(x, z, w, out double dist, out double hw, out _, out double st);
            if (st >= Wet && dist < hw) return true;
            return CanyonRiver(x, z, w, _w.RoadDistance(x, z), out double ctc, out _) >= Wet && ctc < 1;
        }

        /// How far inside a creek's water a point is (metres; negative outside), NaN where no creek runs near: the water's
        /// exact edge, where the surface is cut when it is drawn (WaterSurfaces: a creek is narrower than its grid).
        public double CreekInside(double x, double z)
        {
            if (!On) return double.NaN;
            var w = _w.Regions.Weights(x, z);
            Creek(x, z, w, out double kd, out double khw, out _, out double kst, out double cx, out double cz);
            if (kst < Wet || kd == double.MaxValue) return double.NaN;
            double inside = khw - kd;
            // in a ford's dip next to the road: as far as the dipped road is under the water (Level), its depth turned
            // into metres by the dip's slope, so the cut follows the road coming up out of the water
            if (kd < FordDipHalf && _w.RoadDistance(x, z) < FordWaterRoadDist && Fordness(cx, cz) > 0.5)
            {
                double road = _w.RoadSurface(x, z), level = CreekLevel(cx, cz, _w.RoadDistance(x, z));
                if (!double.IsNaN(road)) inside = Math.Max(inside, (level + FordWaterSlack - road) / DipSlope);
            }
            return inside;
        }

        /// A ford's dip in the road (m, 0 elsewhere): the road goes down into the creek, deepest on the creek's middle
        /// line, and comes back up to its own height FordDipHalf out. The water is FordDepth deep in the middle and
        /// thins to nothing where the tarmac comes out of it (a flat sheet of even depth on flat road, with cut ends, did not look like a creek
        /// crossing a road, 2026-12-13). Measured from the undipped road (RoadSurfacePlain, Fordness).
        public double FordDipAt(double x, double z)
        {
            if (!On) return 0;
            var w = _w.Regions.Weights(x, z);
            Creek(x, z, w, out double kd, out double khw, out _, out double kst, out double cx, out double cz);
            if (kst < Wet - 0.03 || kd == double.MaxValue) return 0;
            double span = FordDipHalf;
            if (kd >= span) return 0;
            double f = Fordness(cx, cz);
            if (f <= 0) return 0;
            // from the road's height at the creek's middle line (where the water's level is taken), blending back to
            // the road's own height at the dip's ends: on a gently sloping road the water stays FordDepth deep in the
            // middle, not deeper on the downhill side
            double plain = _w.RoadSurfacePlain(x, z), centre = _w.RoadSurfacePlain(cx, cz);
            if (double.IsNaN(plain) || double.IsNaN(centre)) return 0;
            // full wherever the creek has water (its level counts on the whole dip); fading only below that, where it is dry
            return f * Noise.SmoothStep(Wet - 0.03, Wet, kst) * (1 - Noise.SmoothStep(0, span, kd)) * Math.Max(0, FordDip + plain - centre);
        }

        /// How far inside a creek's own channel a point is (metres; negative outside), NaN where no creek runs near: unlike
        /// CreekInside, not the ford's water spread over the road's dip (where the grass lies flat: the channel only).
        public double CreekChannelInside(double x, double z)
        {
            if (!On) return double.NaN;
            var w = _w.Regions.Weights(x, z);
            Creek(x, z, w, out double kd, out double khw, out _, out double kst, out _, out _);
            if (kst < Wet || kd == double.MaxValue) return double.NaN;
            return khw - kd;
        }

        /// Is there a ford's water on the road here (tests, cars)?
        public bool Ford(double x, double z, BiomeWeights w)
        {
            Creek(x, z, w, out double dist, out double hw, out _, out double st, out double cx, out double cz);
            return st >= Wet && dist < hw && Fordness(cx, cz) > 0.5;
        }

        // ------------------------------------------------------------------ lakes

        public const double LakeCell = 18000, LakeMinRadius = 350, LakeMaxRadius = 1300, LakeRoadGap = 450;
        readonly ConcurrentDictionary<long, Lake> _lakes = new ConcurrentDictionary<long, Lake>();

        public sealed class Lake
        {
            public bool Exists;
            public double X, Z, Radius, Level, Depth;
            public static readonly Lake None = new Lake();
        }

        /// The lake of cell i/j (Lake.None if it has none).
        public Lake LakeOf(int i, int j)
        {
            long key = (long)i * 4000037L + j;
            if (_lakes.TryGetValue(key, out var l)) return l;
            l = MakeLake(i, j);
            if (_lakes.Count > 20000) _lakes.Clear();
            _lakes[key] = l;
            return l;
        }

        Lake MakeLake(int i, int j)
        {
            if (!On) return Lake.None;
            uint h = Noise.Hash(i, j, S(10));
            double cx = (i + 0.5 + (Noise.Unit(h) - 0.5) * 0.6) * LakeCell, cz = (j + 0.5 + (Noise.Unit(Noise.Hash(h, 1)) - 0.5) * 0.6) * LakeCell;
            var w = _w.Regions.Weights(cx, cz);
            double room = StillRoom(w) * (0.4 + 0.6 * Noise.SmoothStep(0.3, 0.7, _w.Regions.Wetness(cx, cz)));
            if (Noise.Unit(Noise.Hash(h, 2)) > 0.75 * room) return Lake.None;
            double r = LakeMinRadius + (LakeMaxRadius - LakeMinRadius) * Noise.Unit(Noise.Hash(h, 3));
            if (_w.RoadDistance(cx, cz) < r * 1.6 + LakeRoadGap) return Lake.None;
            // the level: below the smoothed land at the middle and below the land around the shore, so the water
            // stays inside its basin
            double level = Smooth(cx, cz);
            for (int k = 0; k < 12; k++)
            {
                double ang = k * Math.PI / 6;
                level = Math.Min(level, Lf100(cx + r * 1.45 * Math.Cos(ang), cz + r * 1.45 * Math.Sin(ang)));
            }
            return new Lake { Exists = true, X = cx, Z = cz, Radius = r, Level = level - 1.2, Depth = 5 + 9 * Noise.Unit(Noise.Hash(h, 4)) };
        }

        /// The lake whose basin holds x/z and how far into it (s: 0 middle, 1 shore, up to ShoreOut on the bank), or
        /// null.
        public Lake LakeAt(double x, double z, out double s)
        {
            s = double.MaxValue;
            if (!On) return null;
            int ci = (int)Math.Floor(x / LakeCell), cj = (int)Math.Floor(z / LakeCell);
            Lake best = null;
            for (int i = ci - 1; i <= ci + 1; i++)
                for (int j = cj - 1; j <= cj + 1; j++)
                {
                    var l = LakeOf(i, j);
                    if (!l.Exists) continue;
                    double dx = x - l.X, dz = z - l.Z;
                    double d = Math.Sqrt(dx * dx + dz * dz);
                    if (d > l.Radius * (ShoreOut + 0.3)) continue;
                    // an irregular shore: the radius wobbles with the direction and a little noise
                    double wob = 1 + 0.22 * Noise.Fbm(x, z, l.Radius * 0.9, 2, S(11));
                    double ss = d / (l.Radius * wob);
                    if (ss < s) { s = ss; best = l; }
                }
            return s <= ShoreOut ? best : null;
        }

        public const double ShoreOut = 1.5;

        // ------------------------------------------------------------------ the land with its water

        /// The land carved for rivers and lakes: `land` is the land without water (World.Land's), `roadDist` the
        /// distance to the main road. Banks never stand below the water beside them.
        public double Carve(double x, double z, double land, BiomeWeights w, double roadDist)
        {
            if (!On) return land;
            double h = land;

            River(x, z, w, out double dist, out double hw, out double depth, out double strength, out double rcx, out double rcz);
            if (Kind == RiverKinds.Network && strength > 0 && dist < NetReach)
            {
                // a valley: the channel, a low bank holding the water (raised over lower land beside it), and walls
                // ValleySlope up from it, lowering the land wherever it stands over them
                double level = RiverLevel(rcx, rcz, roadDist, out double bankLevel), t = dist / hw;
                double carved;
                if (t < 1) carved = level - depth * (1 - t * t);
                else
                {
                    // (banks from the leading step, TerraceBank, as the classic rivers': by a drop a bank point's own level
                    // was the lower pool's, under the upper pool's water beside it)
                    double rise = Noise.SmoothStep(hw, hw + 4, dist);
                    double hold = Noise.Lerp(level, Math.Max(level, bankLevel) + 0.35, rise);
                    double wall = hold + RiverNet.ValleySlope * Math.Max(0, dist - hw - 4);
                    carved = Math.Min(land, wall);
                    carved = Noise.Lerp(Math.Max(carved, hold), carved, Noise.SmoothStep(hw + 8, hw + 24, dist));
                }
                // under a bridge (where the road does not pull the ground to it) the ground stays under the road: walls
                // made steeper or shallower near the road stood as rock faces along that band (2026-12-19 shots)
                double span = hw * 1.3 + RiverBridgeRamp;
                if (roadDist < span + 40)
                {
                    double road = _w.RoadSurfacePlain(x, z);
                    if (!double.IsNaN(road)) carved = Math.Min(carved, Noise.Lerp(road - 1.0, carved, Noise.SmoothStep(span, span + 40, roadDist)));
                }
                h = Noise.Lerp(land, carved, Noise.SmoothStep(FadeLo, Wet, strength));
            }
            else if (strength > 0 && dist < hw + Bank)
            {
                double level = RiverLevel(rcx, rcz, roadDist, out double bankLevel);
                double t = dist / hw;
                double carved;
                if (t < 1) carved = level - depth * (1 - t * t);
                else
                {
                    double bank = Math.Max(bankLevel + 0.35 + 0.02 * (dist - hw), land);   // never below the water beside it
                    carved = Noise.Lerp(bankLevel + 0.35, bank, Noise.SmoothStep(hw, hw + Bank, dist));
                    carved = Math.Max(carved, level + 0.2);
                    // rising from the water's own level over the first metres: no step at the water's edge
                    carved = Noise.Lerp(level, carved, Noise.SmoothStep(hw, hw + 4, dist));
                    // (into the land itself by the reach's edge: where the land is lower than the bank, a 0.43 m step
                    // there, 2026-12-14, with the rolling relief)
                    carved = Noise.Lerp(carved, land, Noise.SmoothStep(hw + 0.8 * Bank, hw + Bank, dist));
                }
                h = Noise.Lerp(land, carved, Noise.SmoothStep(FadeLo, Wet, strength));
            }
            double pm = SwampPool(x, z, w, roadDist, out double pl);
            if (pm > 0)
            {
                // under the level inside the pool (up to 0.9 m deep), a bank just above it round the edge; continuous
                // all the way (the floor meets the bank at the waterline, the bank fades into the land where the pool
                // patch ends: a 0.26 m jump at a pool's edge before, seed 777)
                if (pm > 0.5) h = pl - 0.05 - 0.85 * (pm - 0.5) * 2;
                else
                {
                    double bank = Noise.Lerp(pl - 0.05, Math.Max(h, pl + 0.12), Noise.SmoothStep(0.5, 0.38, pm));
                    h = Noise.Lerp(h, bank, Noise.SmoothStep(0, 0.12, pm));
                }
            }
            var lake = LakeAt(x, z, out double s);
            if (lake != null)
            {
                double carved;
                if (s < 1) carved = lake.Level - lake.Depth * Math.Pow(1 - s * s, 0.6);
                else carved = Math.Max(Noise.Lerp(lake.Level + 0.4, h, Noise.SmoothStep(1, ShoreOut, s)), lake.Level + 0.25 * (s - 1) / (ShoreOut - 1) + 0.2);
                // (the shore's least height fades out by the reach's edge: on land lower than the lake it was a 0.43 m
                // step there, 2026-12-14, with the rolling relief)
                if (s >= 1) carved = Noise.Lerp(carved, h, Noise.SmoothStep(1 + 0.8 * (ShoreOut - 1), ShoreOut, s));
                h = s < 1 ? Math.Min(h, carved) : carved;
            }
            double cst = CanyonRiver(x, z, w, roadDist, out double ctc, out double clevel);
            if (cst > 0 && ctc < 1) h = Noise.Lerp(h, Math.Min(h, clevel - CanyonDepth * (1 - ctc * ctc)), Noise.SmoothStep(0.02, Wet, cst));
            // creeks last: their channels cut through a lake's or a pool's raised shore
            Creek(x, z, w, out double kd, out double khw, out double kdepth, out double kst, out double kcx, out double kcz);
            if (kst > 0 && kd < khw + CreekBank)
            {
                double level = CreekLevel(kcx, kcz, roadDist);
                double t = kd / khw;
                double carved = t < 1 ? level - kdepth * (1 - t * t)
                                      : Math.Max(Noise.Lerp(level + 0.25, Math.Max(h, level + 0.25), Noise.SmoothStep(khw, khw + CreekBank, kd)), level + 0.15);
                if (t >= 1) carved = Noise.Lerp(level, carved, Noise.SmoothStep(khw, khw + 3, kd));   // no step at the water's edge
                if (t >= 1) carved = Noise.Lerp(carved, h, Noise.SmoothStep(khw + 0.8 * CreekBank, khw + CreekBank, kd));   // nor at the reach's
                h = Noise.Lerp(h, carved, Noise.SmoothStep(0.02, Wet, kst));
            }
            return h;
        }

        /// A river's level before the road: the wide average lowered, or a valley's floor where that is lower.
        double BaseLevel(double x, double z) => Math.Min(Smooth(x, z) - RiverDrop, LocalSmooth(x, z) - 1.2);

        /// A river's water level here (at its middle line): the smoothed land, lowered; near the main road also kept 3.5 m under the road,
        /// so every bridge has room above the water.
        /// How far (m) beside its middle line a river's (a creek's) level is kept under the land: across a slope the
        /// water sits in a notch cut into it, not on a bank raised over the land below (that bank ended in the air where
        /// the river faded out, 2026-12-14, with the rolling relief).
        public const double RiverSideDrop = 45, CreekSideDrop = 18;
        double CrossDrop(double cx, double cz, double d) => d * SlopeOver(_localSmoothF, cx, cz, 80);

        /// A river's (a creek's) level away from the road: what the slope fades measure.
        public double RiverBase(double x, double z) => BaseLevel(x, z) - CrossDrop(x, z, RiverSideDrop);
        double CreekSide(double x, double z) => CreekBase(x, z) - CrossDrop(x, z, CreekSideDrop);

        /// Near the road a river comes down to RoadRoom under the road's height where it passes under it, on a ramp of
        /// RoadRamp per metre toward it (a river's level by the road was a blend over 250-900 m toward the road's height
        /// beside it: where the road there stood ~20 m under the land the water tilted 5 %, 2026-12-14).
        public const double RoadRoom = 4.5, RoadRamp = 0.025, RoadReach = 2400;

        /// The road's height (the layer, with its dips) at its point nearest x/z, rd away.
        double RoadNearest(double x, double z, double rd, out double grade) => RoadNearest(x, z, rd, out grade, true);

        /// (height false: the grade only, NaN for the height). The road's real surface (in the game its own height,
        /// RoadLine): at 232.46 km on seed 12345 the game's road ran 6 m under the road layer (a planned profile) and
        /// a river taken from the layer stood 1.2 m over it, 2026-12-14.
        double RoadNearest(double x, double z, double rd, out double grade, bool height)
        {
            _w.RoadDir(x, z, out double rdx, out double rdz);
            double px, pz;
            var f = _w.RoadNearest;
            if (f == null || !f(x, z, out px, out pz))
            {
                double ax = x + rdz * rd, az = z - rdx * rd, bx = x - rdz * rd, bz = z + rdx * rd;
                bool a = _w.RoadDistance(ax, az) <= _w.RoadDistance(bx, bz);
                px = a ? ax : bx; pz = a ? az : bz;
            }
            grade = Math.Abs(_w.RoadSurfacePlain(px + rdx * 25, pz + rdz * 25) - _w.RoadSurfacePlain(px - rdx * 25, pz - rdz * 25)) / 50;
            if (double.IsNaN(grade)) grade = 0;
            if (!height) return double.NaN;
            double road = _w.RoadSurfacePlain(px, pz), layer = _w.RoadHeight(px, pz);
            return double.IsNaN(road) ? layer : Math.Min(road, layer);
        }

        /// A river's level at a point of its middle line (one level across its width). roadDist: the distance of the
        /// point asked about (only a hint: the middle line's own is used).
        public double RiverLevel(double x, double z, double roadDist) => RiverLevel(x, z, roadDist, out _);

        /// As RiverLevel, and the level its banks hold (bank): at a drop between pools the upper pool's, from a little
        /// before the water drops (else the upper pool's water stood beside the lower pool's banks, up to a step over them).
        public double RiverLevel(double x, double z, double roadDist, out double bank)
        {
            if (Kind == RiverKinds.Network)
            {
                Net.Nearest(x, z, 60, out _, out _, out _, out _, out _, out double nb);
                bank = TerraceBank(nb); return Terrace(nb);
            }
            if (StepsByRoad) { double raw = LakeHeld(x, z, SteppedBase(x, z, roadDist)); bank = TerraceBank(raw); return Terrace(raw); }
            double b = RiverBase(x, z);
            double level = Terrace(b);
            bank = TerraceBank(b);
            if (roadDist < RoadReach + 2 * MaxHalfWidth)
            {
                double rd = _w.RoadDistance(x, z);
                if (rd < RoadReach)
                {
                    double under = RoadNearest(x, z, rd, out _) - RoadRoom + RoadRamp * Math.Max(0, rd - 40);
                    // (gone by RoadReach: there under the ramp's top, 58 m over the road)
                    double held = Noise.Lerp(Math.Min(level, under), level, Noise.SmoothStep(RoadReach - 500, RoadReach, rd));
                    if (held < level) bank = held;   // (held under a bridge: its banks as its water)
                    level = held;
                }
            }
            return level;
        }

        /// Style Long: a river held down by the road (RiverLevel) goes down to it in pools and small rapids too. Before, its
        /// level there was one tilted sheet, and where that tilted over 2.5 % the river was left out: gaps beside sloping
        /// roads, seen from the air (2026-12-23).
        public static bool StepsByRoad = false;
        double SteppedBase(double x, double z, double roadDist)
        {
            double b = RiverBase(x, z);
            if (roadDist >= RoadReach + 2 * MaxHalfWidth) return b;
            double rd = _w.RoadDistance(x, z);
            if (rd >= RoadReach) return b;
            double under = _w.RiverRoom != null ? _w.RiverRoom(x, z) : double.NaN;
            if (double.IsNaN(under)) under = RoadNearest(x, z, rd, out _) - RoadRoom + RoadRamp * Math.Max(0, rd - 40);
            return Noise.Lerp(Math.Min(b, under), b, Noise.SmoothStep(RoadReach - 500, RoadReach, rd));
        }

        /// Style Long: a river comes to a lake at the lake's own level, on a ramp of LakeRamp per metre from LakeReach m off its
        /// shore. Before, each kept its own level up to the shore, and where the lake lay lower the river's water ended in a
        /// wall over it (40 m at one lake, seed -1992048220, 2026-12-24). Raised at most LakeRaise m (its banks are the land).
        public const double LakeRamp = 0.05, LakeReach = 1600, LakeRaise = 2.5;
        double LakeHeld(double x, double z, double level)
        {
            int ci = (int)Math.Floor(x / LakeCell), cj = (int)Math.Floor(z / LakeCell);
            for (int i = ci - 1; i <= ci + 1; i++)
                for (int j = cj - 1; j <= cj + 1; j++)
                {
                    var l = LakeOf(i, j); if (!l.Exists) continue;
                    double dx = x - l.X, dz = z - l.Z, d = Math.Sqrt(dx * dx + dz * dz);
                    if (d > l.Radius * 1.3 + LakeReach) continue;
                    d = Math.Max(0, d - l.Radius * (1 + 0.22 * Noise.Fbm(x, z, l.Radius * 0.9, 2, S(11))));   // (from its shore, as LakeAt has it)
                    if (d >= LakeReach) continue;
                    double held = Math.Max(Math.Min(level, l.Level + LakeRamp * d), Math.Min(level + LakeRaise, l.Level - LakeRamp * d));
                    level = Noise.Lerp(held, level, Noise.SmoothStep(LakeReach - 400, LakeReach, d));
                }
            return level;
        }

        /// The water's surface height at x/z, NaN where there is no water (rivers: inside the channel where the river is
        /// strong enough; lakes: inside the shore).
        /// The water level of the river whose middle line passes within reach m of x/z (up to ~200 m), taken at its
        /// nearest point on that line; NaN where none passes or it has no water there. For the game's distant terrain
        /// layer (a point every ~122 m), which otherwise runs over a 20-40 m river channel (FarSkyline.RiverUnder).
        public double RiverWaterNear(double x, double z, double reach)
        {
            if (!On) return double.NaN;
            double n = Line(x, z);
            if (Math.Abs(n) > FarNoise) return double.NaN;
            const double e = 2;
            double gx = (Line(x + e, z) - n) / e, gz = (Line(x, z + e) - n) / e, gg = gx * gx + gz * gz;
            if (gg < 1e-18) return double.NaN;
            double dist = Math.Abs(n) / Math.Sqrt(gg);
            if (dist > reach) return double.NaN;
            double cx = x - n * gx / gg, cz = z - n * gz / gg;
            return Level(cx, cz);
        }

        public double Level(double x, double z) => Level(x, z, _w.Regions.Weights(x, z), _w.RoadDistance(x, z));

        /// While set on a thread, its Level leaves out creeks and fords (the far water: 5-10 m wide, a dot here and there).
        [ThreadStatic] public static bool NoCreeks;

        public double Level(double x, double z, BiomeWeights w, double roadDist)
        {
            if (!On) return double.NaN;
            if (SwampPool(x, z, w, roadDist, out double pl) > 0.5) return pl;
            var lake = LakeAt(x, z, out double s);
            if (lake != null && s < 1) return lake.Level;
            River(x, z, w, out double dist, out double hw, out double rdepth, out double strength, out double rcx, out double rcz);
            // (a fading end's thin water only away from the road: at the road a river is a bridge, a creek a ford or a
            // culvert, both only at full strength)
            double faint = roadDist < 60 + RiverBridgeRamp ? FaintRoad : 0.02;   // (and over a bridge ramp's lowered ground: a fading end there stood over it)
            if (strength > faint && dist < hw)
            {
                // water only where the carved ground is under it: as a river fades out its channel blends back into the
                // land (Carve), so its water narrows to nothing, instead of ending in a straight cut across a channel
                // that went on dry, its edge over lower ground (playtest 2026-12-14: bad river ends)
                double rl = RiverLevel(rcx, rcz, roadDist), t = dist / hw, un = _w.Uncarved(x, z, w), sw = Noise.SmoothStep(FadeLo, Wet, strength);
                double bottom = Noise.Lerp(un, rl - rdepth * (1 - t * t), sw);
                // (a fading end: no water standing over the natural land by more than its thinned channel's depth: there
                // it was the banks the carving built, not land, that held it, and past them it hung in the air)
                if (bottom < rl - 0.02 && (sw >= 1 || rl - un <= 0.1 + rdepth * (1 - t * t) * sw)) return rl;
            }
            double cst = CanyonRiver(x, z, w, roadDist, out double ctc, out double clevel);
            if (cst > faint && ctc < 1)
            {
                // (as a river's: a fading canyon river's channel was carved almost in full, dry 2 m under its floor)
                double cbottom = Noise.Lerp(_w.Uncarved(x, z, w), clevel - CanyonDepth * (1 - ctc * ctc), Noise.SmoothStep(0.02, Wet, cst));
                if (cbottom < clevel - 0.02) return clevel;
            }
            if (NoCreeks) return double.NaN;
            Creek(x, z, w, out double kd, out double khw, out double kdep, out double kst, out double kcx, out double kcz);
            if (kst > faint && kd < khw)
            {
                double kl = CreekLevel(kcx, kcz, roadDist), kt = kd / khw, kun = _w.Uncarved(x, z, w), ksw = Noise.SmoothStep(0.02, Wet, kst);
                double kbottom = Noise.Lerp(kun, kl - kdep * (1 - kt * kt), ksw);
                if (kbottom < kl - 0.02 && (ksw >= 1 || kl - kun <= 0.1 + kdep * (1 - kt * kt) * ksw)) return kl;
            }
            if (kst >= Wet && kd < FordDipHalf && roadDist < FordWaterRoadDist && Fordness(kcx, kcz) > 0.5)
            {
                // only where the dipped road is under the water (beyond, the road has come up out of it)
                // (+ FordWaterSlack: between its points the game's road is straight, up to ~10 cm under this curve)
                double fl = CreekLevel(kcx, kcz, roadDist), road = _w.RoadSurface(x, z);
                if (!double.IsNaN(road) && road < fl + FordWaterSlack) return fl;
            }
            return double.NaN;
        }

        /// How far (m) past the water's edge Sheet goes on.
        public const double SheetOut = 12;

        /// The water's surface at x/z, going on under its banks to SheetOut m past its edge (NaN beyond): what is drawn, so
        /// the ground itself cuts the shore and no gap is left between the two. The level (Level) wherever there is water.
        public double Sheet(double x, double z)
        {
            if (!On) return double.NaN;
            double l = Level(x, z);
            return double.IsNaN(l) ? SheetDry(x, z) : l;
        }

        /// Sheet where Level is known to be NaN.
        public double SheetDry(double x, double z)
        {
            if (!On) return double.NaN;
            var w = _w.Regions.Weights(x, z); double rd = _w.RoadDistance(x, z);
            if (SwampPool(x, z, w, rd, out double pl) > 0.25) return pl;
            var lake = LakeAt(x, z, out double s);
            if (lake != null && (s - 1) * lake.Radius < SheetOut) return lake.Level;
            River(x, z, w, out double dist, out double hw, out _, out double st, out double cx, out double cz);
            if (st > 0.02 && dist < hw + SheetOut) return RiverLevel(cx, cz, rd);
            if (CanyonRiver(x, z, w, rd, out double tc, out double cl) > 0.02 && tc < 1.5) return cl;
            if (NoCreeks) return double.NaN;
            Creek(x, z, w, out double kd, out double khw, out _, out double kst, out double kx, out double kz);
            return kst > 0.02 && kd < khw + SheetOut ? CreekLevel(kx, kz, rd) : double.NaN;
        }

        /// Quick and never wrong the other way: false only where no river, lake, pool or canyon river has water within reach
        /// m of x/z (reach up to ~150 m; creeks aside). The far water asks it for a block before each of its points.
        public bool AnyNear(double x, double z, double reach)
        {
            if (!On) return false;
            if (Kind == RiverKinds.Network) return true;   // (a net of its own: no quick answer)
            // (the line's noise changes by under 3e-4 a metre (RiverUncached), so this far from 0 no river's water is in reach;
            // at intersections, whose rivers are led round them, the wider rule)
            if (Math.Abs(Line(x, z)) <= (_w.Junctions != null ? FarNoise : Math.Min(FarNoise, 3.3e-4 * (MaxHalfWidth + 20 + reach)))) return true;
            int ci = (int)Math.Floor(x / LakeCell), cj = (int)Math.Floor(z / LakeCell);
            for (int i = ci - 1; i <= ci + 1; i++)
                for (int j = cj - 1; j <= cj + 1; j++)
                {
                    var l = LakeOf(i, j); if (!l.Exists) continue;
                    double dx = x - l.X, dz = z - l.Z, r = l.Radius * 1.35 + reach;
                    if (dx * dx + dz * dz < r * r) return true;
                }
            foreach (var (ox, oz) in Around)
            {
                var w = _w.Regions.Weights(x + ox * reach, z + oz * reach);
                if (w.Of(Biome.Swamp) > 0.4 || w.Of(Biome.CanyonLand) > 0.6) return true;
            }
            return false;
        }
        static readonly (double, double)[] Around = { (0, 0), (0.7, 0.7), (-0.7, 0.7), (0.7, -0.7), (-0.7, -0.7) };

        /// The water's flow here (m/s, east and north): along a river's or a creek's middle line, toward its lower end,
        /// fastest in the middle; still in lakes and pools (milestone 4: floating things drift downstream).
        public void Flow(double x, double z, out double fx, out double fz)
        {
            fx = fz = 0;
            if (!On) return;
            var w = _w.Regions.Weights(x, z);
            River(x, z, w, out double dist, out double hw, out _, out double st, out double cx, out double cz);
            double speed = 0.8;
            if (!(st >= Wet && dist < hw))
            {
                Creek(x, z, w, out dist, out hw, out _, out st, out cx, out cz);
                speed = 0.4;
                if (!(st >= Wet && dist < hw)) return;
            }
            // the line's direction: across the way from the point to its middle (or any, on the middle itself)
            double ax = cx - x, az = cz - z, len = Math.Sqrt(ax * ax + az * az);
            double tx, tz;
            if (len > 0.5) { tx = -az / len; tz = ax / len; }
            else { tx = 1; tz = 0; }
            // downstream: toward the lower level 60 m along the line
            if (BaseLevel(cx + tx * 60, cz + tz * 60) > BaseLevel(cx - tx * 60, cz - tz * 60)) { tx = -tx; tz = -tz; }
            double t = dist / hw;
            double v = speed * (1 - t * t) * st;
            fx = tx * v; fz = tz * v;
        }

        /// Frozen water: in the snowy biomes (taiga, winter forest) rivers and lakes are ice, walked and driven on.
        public bool Frozen(double x, double z) => Frozen(_w.Regions.Weights(x, z));
        public static bool Frozen(BiomeWeights w) => w.Of(Biome.Taiga) + w.Of(Biome.WinterForest) >= 0.5;

        /// Is a river's channel (with its near banks) under the road here? 1 in it, 0 well clear of it.
        public double RiverUnder(double x, double z, BiomeWeights w)
        {
            if (!On) return 0;
            River(x, z, w, out double dist, out double hw, out _, out double strength);
            if (strength < Wet) return 0;
            // (the ground comes down from the road's height to the channel over RiverBridgeRamp m: over 25 m its slope at
            // each bridge end was steep enough for the rock texture, pink patches by every bridge, 2026-12-15)
            return 1 - Noise.SmoothStep(hw * 1.3, hw * 1.3 + RiverBridgeRamp, dist);
        }
    }
}
