using System;
using System.Collections.Generic;

namespace Biomes.Core
{
    /// A road link planned over the land (Extreme Peaks, 2026-12-13/14): points about every Step m from the
    /// link's first dot to its second, with the road's height at each.
    public sealed class RoadPlan
    {
        public double[] X, Z, Y;
        public int Count => X.Length;
        /// How much of the link's length the plan adds over the straight line, and its steepest grade (tests, the log).
        public double Detour, MaxGrade, Climb;
        /// How many hairpin turns it has (serpentines on steep cols' headwalls, Router.Serpentine).
        public int Hairpins;
    }

    /// The route-finder. A road link (dot to dot) is planned only where the land is hard (the Extreme Peaks for now);
    /// elsewhere the road keeps the game's own line (Plan returns null).
    ///
    /// 1. The land as it is, without anything the road does to it (World.NaturalHeight), on a grid of Cell metres
    ///    in a band along the link.
    /// 2. The cheapest way across it (A*, 16 directions). A step costs its length, more for the height it climbs or
    ///    drops (so valleys come first), and much more past MaxGrade. Where a direct climb is too steep, the way that
    ///    stays under it zigzags across the slope: switchbacks come out of the costs, nothing draws them.
    /// 3. The grid's corners pulled straight where the land allows (string pulling), then rounded into curves that
    ///    tighten and ease out (corner cutting), and resampled every Step.
    /// 4. The height: the land along the way, averaged, then held to MaxGrade (cut and fill), from the first dot's
    ///    height to the second's.
    ///
    /// Only the world's seed and the link's dots go in: the same road in every game of a session.
    public sealed class Router
    {
        public static bool On = true;
        public const double Cell = 40, Step = 5, MaxGrade = 0.08;
        /// Climbing or dropping a metre costs as much as this many metres of road: the road keeps to the valleys.
        public static double ClimbCost = 6;
        /// How hard land outside the road's reachable heights is avoided (m off it for each len of extra cost, squared).
        public static double BandSoft = 8;
        /// How much of the Extreme Peaks along a link makes it planned.
        public const double PlanBelow = 0.02;   // the peaks' valley and cols reach into their foothills too

        /// Planned roads in the forests and plains too (playtest 2026-12-14: "it's not Denmark", the road
        /// should go up and down with the land like a roller coaster): 0 off; else the share of forest or plain land
        /// every point along a link needs for it to be planned. There a climb costs less (ForestClimbCost: the road
        /// goes over the rolls rather than round them all) and the height follows the land closer (ForestSmooth m
        /// either way, the peaks' 40). chosen: "planned + hills" from in-game shots and profiles, 2026-12-15: share
        /// 0.4, climb cost 1, smoothing 15 m, with Landforms' short hills (28 m every ~350 m): a crest of 8-14 m every
        /// 300-400 m of road, under 8 %, ~2 % longer roads, ~30 ms a link.
        public static double PlanForests = 0.4, ForestClimbCost = 1, ForestSmooth = 15;

        /// What kind of land a planning is for (the cost of a climb and the height's smoothing): set per Plan, per
        /// thread (the game plans links on several).
        [ThreadStatic] static double _climbCost, _smooth;
        [ThreadStatic] static bool _forest, _peaks, _peaks2;
        [ThreadStatic] static double _maxGrade;
        /// The grade limit of the plan being made (MaxGrade; RoughMaxGrade on mesa and badlands links).
        static double Mg => _maxGrade > 0 ? _maxGrade : MaxGrade;

        /// Mesa and badlands links planned too (playtest 2026-12-14: "building a road there is hard, so the road
        /// should be challenging and treacherous"; the road should reflect how hard the land is): 0 off; else the share of
        /// mesa or badlands land every point along a link needs. A climb costs little there (the road goes over the
        /// ridges and down the gullies rather than round them), its height follows the land closely (RoughSmooth m), up
        /// to RoughMaxGrade.
        public static double PlanRough = 0.4, RoughClimbCost = 0.5, RoughSmooth = 10, RoughMaxGrade = 0.10, RoughMost = 0.7;
        static double RoughShare(BiomeWeights w) => w.Of(Biome.Mesas) + w.Of(Biome.Badlands);

        /// Mountain links planned too (most of the link with the mountains' share at least PlanMountains; 0 off): the game's
        /// own road over the averaged layer climbed 12.5 % over 100 m there and turned 31 degrees in one corner where two
        /// links met (in the game, 148-182 km on seed 12345). Searched as wide as the peaks' links, up to RoughMaxGrade.
        public static double PlanMountains = 0.5, MountClimbCost = 3, MountSmooth = 25;

        /// Every other link planned too (swamp, dunes, salt flats, canyon land, the old hills, mixed links), link kind 5:
        /// the game's own road there turned 18-26 degrees in one corner where links met, and in canyon land climbed
        /// 23.9 % over 100 m (in the game, seed 12345, 2026-12-15). As the forests' links; up to RoughMaxGrade where
        /// canyon land or mesas or badlands are on it (OtherSteep).
        public static bool PlanOther = true;
        /// Canyon land links planned (kind 6), up to CanyonMaxGrade: its road goes down into the canyons.
        public static bool PlanCanyon = false;
        public static double CanyonMaxGrade = 0.14;
        bool OtherSteep(double ax, double az, double bx, double bz)
        {
            double len = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            int n = Math.Max(2, (int)(len / 250));
            for (int i = 0; i <= n; i++) { double t = (double)i / n; var w = _w.Regions.Weights(ax + (bx - ax) * t, az + (bz - az) * t); if (w.Of(Biome.CanyonLand) + w.Of(Biome.Mesas) + w.Of(Biome.Badlands) + w.Of(Biome.Mountains) > 0.3) return true; }
            return false;
        }
        /// How many grid cells (Cell m) the way may be pulled straight over in the Extreme Peaks (40 elsewhere).
        public static int PeaksPullReach = 10;

        /// In the Extreme Peaks the valley floor's middle costs FloorCost more per metre (from FloorBand0 m inside its
        /// edge, in full from FloorBand1): the road keeps to the foot of a wall, following its spurs and side valleys, a
        /// mountain road along the valley side, not a straight across a flat floor kilometres long (playtest
        /// 2026-12-14: "insane boring"). 0: off.
        public static double FloorCost = 0, FloorBand0 = 120, FloorBand1 = 260;
        double FloorPenalty(double x, double z)
        {
            double f = _w.Forms.FloorInside(x, z);
            return double.IsNaN(f) ? 0 : FloorCost * Noise.SmoothStep(FloorBand0, FloorBand1, f) * Noise.SmoothStep(0.5, 0.9, _w.Regions.Weights(x, z).Of(Biome.ExtremePeaks));
        }

        /// How far either side of its dots' line a forest or plain link is searched (m).
        public static double ForestMargin = 400;

        static double ForestShare(BiomeWeights w) => w.Of(Biome.Forest) + w.Of(Biome.Taiga) + w.Of(Biome.WinterForest) + w.Of(Biome.Prairie);

        readonly World _w;
        public Router(World w) { _w = w; }

        /// Crossroads worlds: the straight lines of the links near the link a - b (ax, az, bx, bz each, itself left out).
        /// A road stays on its own side of the middle between its line and theirs, so two planned roads never cross or
        /// run into one another. Null: a main road alone.
        public Func<double, double, double, double, double[]> Others;
        /// The heading of the road that leaves the dot x, z toward fx, fz, and how many roads meet there (0: unknown).
        public delegate int HeadingFunc(double x, double z, double fx, double fz, out double hx, out double hz);
        public HeadingFunc Heading;
        /// How far (m) either side of its line a link of a crossroads world is searched at most (RoadLine counts on it).
        public const double NetMargin = 600;
        [ThreadStatic] static double[] _others;
        /// A crossroads world plans ~20 links per 10 km chunk and asks for every one in sight as it starts (~1900 at
        /// once, 50 ms each on a slow machine: the start took 45 s longer, 2026-12-23). So its links are searched on a
        /// coarser grid, a little more straight at the goal, pulled straight over the heights the grid already has, and
        /// their profile is read every 10 m. A main road's plans stay as they are, to the bit.
        public static double NetCell = 50, NetPull = 1.2;
        [ThreadStatic] static double _cell;
        [ThreadStatic] static Func<double, double, double> _gridHeight;
        /// Land heights the searches asked for (tests: a plan's cost).
        [ThreadStatic] public static long Heights;
        /// Where the plans' time goes (timer ticks), and the cells searched against the cells there are.
        public static long TSearch, TPull, TBends, TProfile, NHeights, NCells;
        public static string Cost()
        {
            double ms = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            return $"search {TSearch * ms:F0} ms ({NHeights} heights of {NCells} cells), pull {TPull * ms:F0}, bends {TBends * ms:F0}, profile {TProfile * ms:F0}";
        }
        [ThreadStatic] static double _oax, _oaz, _obx, _obz;

        /// How far x, z is past the middle toward another link's line (m, 0 or less on its own side).
        static double Past(double x, double z)
        {
            var o = _others; if (o == null) return 0;
            double own = Math.Sqrt(Segment2(x, z, _oax, _oaz, _obx, _obz)), b = double.MaxValue;
            for (int k = 0; k + 3 < o.Length; k += 4) b = Math.Min(b, Segment2(x, z, o[k], o[k + 1], o[k + 2], o[k + 3]));
            return b == double.MaxValue ? -1e9 : own - Math.Sqrt(b);
        }

        public static double Segment2(double x, double z, double ax, double az, double bx, double bz)
        {
            double dx = bx - ax, dz = bz - az, len2 = dx * dx + dz * dz;
            double t = len2 > 0 ? ((x - ax) * dx + (z - az) * dz) / len2 : 0;
            t = t < 0 ? 0 : t > 1 ? 1 : t;
            double ex = ax + t * dx - x, ez = az + t * dz - z;
            return ex * ex + ez * ez;
        }

        /// Does this link need planning: is it in the Extreme Peaks somewhere along or near it?
        public bool Wants(double ax, double az, double bx, double bz) => Kind(ax, az, bx, bz) != 0;

        /// 1: a link in the Extreme Peaks (or near them), 2: all in forest or plain land (PlanForests), 3: all in mesa or
        /// badlands land (PlanRough), 4: mostly mountains (PlanMountains), 5: any other (PlanOther), 0: not planned.
        public int Kind(double ax, double az, double bx, double bz)
        {
            if (!On) return 0;
            double len = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            int n = Math.Max(2, (int)(len / 250));
            bool forest = PlanForests > 0, rough = PlanRough > 0;
            int roughPoints = 0, mountPoints = 0;
            bool canyon = false;   // (canyon land stays the game's: its road goes down into the canyons, too steep a plan's way; 35-45 m cuts)
            for (int i = 0; i <= n; i++)
            {
                double t = (double)i / n, x = ax + (bx - ax) * t, z = az + (bz - az) * t;
                var w = _w.Regions.Weights(x, z);
                if (w.Of(Biome.ExtremePeaks) > PlanBelow) return 1;
                if (forest && ForestShare(w) < PlanForests) forest = false;
                // (rough: most of the link, none of it in the mountains: the game's links are 3-8 km and seldom lie all
                // in one biome; all of it asked, no badlands link was planned in the game, 2026-12-15)
                if (RoughShare(w) >= PlanRough) roughPoints++;
                if (w.Of(Biome.Mountains) > 0.3) rough = false;
                if (w.Of(Biome.Mountains) >= PlanMountains) mountPoints++;
                if (w.Of(Biome.CanyonLand) > 0.2) canyon = true;
            }
            if (rough && roughPoints < RoughMost * (n + 1)) rough = false;
            if (forest) return 2;
            if (rough) return 3;
            if (mountPoints >= RoughMost * (n + 1) && PlanMountains > 0) return 4;
            return PlanOther && !canyon ? 5 : canyon && (PlanCanyon || Others != null) ? 6 : 0;   // (a crossroads world: its net of short links gave the game's own line 27 m bends there)
        }

        /// The peaks' largest share along a link (every 250 m of its dots' line).
        double MaxPeaks(double ax, double az, double bx, double bz)
        {
            double len = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az)), m = 0;
            int n = Math.Max(2, (int)(len / 250));
            for (int i = 0; i <= n; i++) { double t = (double)i / n; m = Math.Max(m, _w.Regions.Weights(ax + (bx - ax) * t, az + (bz - az) * t).Of(Biome.ExtremePeaks)); }
            return m;
        }

        /// Under this largest share of the peaks a peaks link's height is smoothed as a forest road's.
        public static double FootPeaks = 0.5;

        public RoadPlan Plan(double ax, double az, double ay, double bx, double bz, double by)
        {
            int kind = Kind(ax, az, bx, bz);
            if (kind == 0) return null;
            _climbCost = kind == 1 ? ClimbCost : kind == 3 ? RoughClimbCost : kind == 4 ? MountClimbCost : ForestClimbCost;
            _smooth = kind == 1 ? 40 : kind == 3 ? RoughSmooth : kind == 4 ? MountSmooth : ForestSmooth;
            _forest = kind >= 2;
            _maxGrade = kind == 6 ? CanyonMaxGrade : kind == 3 || kind == 4 || (kind == 5 && OtherSteep(ax, az, bx, bz)) ? RoughMaxGrade : MaxGrade;
            _peaks = kind == 1 && FloorCost > 0;
            _peaks2 = kind == 1;
            // a link that only touches the peaks' edge runs mostly through their neighbours' land, with its short hills:
            // its height follows that land as a forest road's does (smoothed over 40 m it cut 17 m into them, seed 1)
            if (kind == 1 && ForestSmooth < 40 && MaxPeaks(ax, az, bx, bz) < FootPeaks) _smooth = ForestSmooth;
            // the road's character changing along the world (Landforms.Dynamic): over longer hills a planned forest road
            // goes round more of them (a climb costs more) and follows the land a little looser, as Rolling and Hilly did
            if (kind == 2 && Landforms.Dynamic != Landforms.DynamicRoads.Off)
            {
                _w.Forms.Character((ax + bx) / 2, (az + bz) / 2, out _, out double hills, out _);
                double hf = Noise.Clamp01(hills / 45);
                _climbCost = Noise.Lerp(ForestClimbCost, 5, hf); _smooth = Noise.Lerp(ForestSmooth, 25, hf);
            }
            double dx = bx - ax, dz = bz - az, len = Math.Sqrt(dx * dx + dz * dz);
            if (len < 4 * Cell) return null;
            _cell = Others != null ? NetCell : Cell;
            _others = Others?.Invoke(ax, az, bx, bz); _oax = ax; _oaz = az; _obx = bx; _obz = bz;
            // the headwalls of steep cols get serpentines (Serpentine); the stretches between are searched
            var walls = Headwalls(ax, az, bx, bz);
            var px = new List<double>(); var pz = new List<double>(); var tag = new List<int>();
            double sx = ax, sz = az, sy = ay;
            DotHeading(ax, az, bx - ax, bz - az, out double shx, out double shz);
            // headwalls closer than 400 m (a col's two faces, over its top) make one serpentine
            var groups = new List<List<(double z0, double z1)>>();
            foreach (var wl in walls)
                if (groups.Count > 0 && Math.Abs(wl.z0 - groups[groups.Count - 1][groups[groups.Count - 1].Count - 1].z1) < 400) groups[groups.Count - 1].Add(wl);
                else groups.Add(new List<(double, double)> { wl });
            foreach (var grp in groups)
            {
                // (300 m of floor either side for the first and last legs to swing in and out: ending where its last U
                // did, the road left it at a right angle; never nearer a dot than 250 m)
                int sd = Math.Sign(bz - az);
                double sa = grp[0].z0 - sd * 300, sb = grp[grp.Count - 1].z1 + sd * 300;
                if ((sa - az) * sd < 250) sa = az + sd * 250;
                if ((bz - sb) * sd < 250) sb = bz - sd * 250;
                if ((sa - sz) * sd < 0) sa = grp[0].z0;
                var serp = Serpentine(grp, sa, sb);
                Dump?.Invoke("serpentine", serp.ConvertAll(q => q.x), serp.ConvertAll(q => q.z));
                double ex = serp[0].x, ez = serp[0].z;
                // (no leads at a serpentine's ends: its first and last legs swing off the valley's line there)
                if (!Stretch(sx, sz, sy, shx, shz, ex, ez, _w.NaturalHeight(ex, ez), 0, 0, px, pz, tag)) return null;
                for (int k = 1; k < serp.Count; k++) { px.Add(serp[k].x); pz.Add(serp[k].z); tag.Add(serp[k].tag); }
                var (tx, tz, _) = serp[serp.Count - 1];
                sx = tx; sz = tz; sy = _w.NaturalHeight(tx, tz);
                shx = shz = 0;
            }
            double bhx, bhz;
            if (Heading != null) { DotHeading(bx, bz, ax - bx, az - bz, out bhx, out bhz); bhx = -bhx; bhz = -bhz; }   // (its way back from b, turned round)
            else DotHeading(bx, bz, bx - ax, bz - az, out bhx, out bhz);
            if (!Stretch(sx, sz, sy, shx, shz, bx, bz, by, bhx, bhz, px, pz, tag)) return null;
            long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
            Dump?.Invoke("leads", px, pz);
            var frozen = Fillet(px, pz, tag);
            Dump?.Invoke("fillet", px, pz);
            var plan = Resample(px, pz, frozen, out var still);
            Ease(plan, 6, still);
            plan.Hairpins = tag.FindAll(t => t == 4).Count;
            long t3 = System.Diagnostics.Stopwatch.GetTimestamp();
            Profile(plan, ay, by);
            System.Threading.Interlocked.Add(ref TProfile, System.Diagnostics.Stopwatch.GetTimestamp() - t3); System.Threading.Interlocked.Add(ref TBends, t3 - t2);
            if (Heading != null) Level(plan, Heading(ax, az, bx - ax, bz - az, out _, out _) >= 3, Heading(bx, bz, ax - bx, az - bz, out _, out _) >= 3);
            double total = 0;
            for (int k = 1; k < plan.Count; k++) total += Math.Sqrt((plan.X[k] - plan.X[k - 1]) * (plan.X[k] - plan.X[k - 1]) + (plan.Z[k] - plan.Z[k - 1]) * (plan.Z[k] - plan.Z[k - 1]));
            plan.Detour = total / len - 1;
            return plan;
        }

        /// One stretch of the way, (sx, sz) to (ex, ez) at heights sy, ey, searched on the grid, pulled straight, with a
        /// straight lead at each end along the given heading (none if it is 0, 0); its points go on px/pz (the first
        /// only when px is empty), tagged 1 (kept) at the ends and leads, 0 between.
        bool Stretch(double sx, double sz, double sy, double shx, double shz, double ex, double ez, double ey, double ehx, double ehz, List<double> px, List<double> pz, List<int> tag)
        {
            double dx = ex - sx, dz = ez - sz, len = Math.Sqrt(dx * dx + dz * dz);
            var qx = new List<double>(); var qz = new List<double>();
            qx.Add(sx); qz.Add(sz);
            if (len >= 4 * _cell)
            {
                double fx = dx / len, fz = dz / len, rx = fz, rz = -fx;   // along the stretch, and across it
                // (forest and plain links: a narrow band, they wind little; the full width made a 7 km link 23 000 height
            // samples, 300-500 ms in the game, on the main thread where the game asked for it, 2026-12-15)
            double margin = _forest ? ForestMargin : Math.Min(2600, Math.Max(1200, 0.6 * len)), pad = 4 * _cell;
                if (_others != null) margin = Math.Min(margin, NetMargin);
                int nu = (int)Math.Ceiling((len + 2 * pad) / _cell) + 1, nv = (int)Math.Ceiling(2 * margin / _cell) + 1;
                double u0 = -pad, v0 = -margin;
                var H = new double[nu * nv];
                var P = _peaks || _others != null ? new double[nu * nv] : null;
                // (each cell's height when the search first gets to it: most of the band it never does, and the heights
                // are nearly all of a plan's cost)
                for (int m = 0; m < H.Length; m++) H[m] = double.NaN;
                void Land(int m)
                {
                    double u = u0 + m % nu * _cell, v = v0 + m / nu * _cell, x = sx + fx * u + rx * v, z = sz + fz * u + rz * v;
                    H[m] = _w.NaturalHeight(x, z); Heights++;
                    if (P == null) return;
                    if (_peaks) P[m] = FloorPenalty(x, z);
                    // (40 m short of the middle already: two roads side by side need their shoulders)
                    if (_others != null) { double past = Past(x, z) + 40; if (past > 0) P[m] += Math.Min(30, past * past / 400); }
                }
                int si = (int)Math.Round(-u0 / _cell), sj = (int)Math.Round(-v0 / _cell);
                int gi = (int)Math.Round((len - u0) / _cell), gj = sj;
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp(), h0 = Heights;
                var cells = Search(H, P, Land, nu, nv, si, sj, gi, gj, sy, ey);
                System.Threading.Interlocked.Add(ref TSearch, System.Diagnostics.Stopwatch.GetTimestamp() - t0); System.Threading.Interlocked.Add(ref NHeights, Heights - h0); System.Threading.Interlocked.Add(ref NCells, H.Length);
                if (cells == null) return false;
                if (_others != null)
                    _gridHeight = (x, z) =>
                    {
                        double gu = ((x - sx) * fx + (z - sz) * fz - u0) / _cell, gv = ((x - sx) * rx + (z - sz) * rz - v0) / _cell;
                        if (gu < 0 || gv < 0 || gu >= nu - 1 || gv >= nv - 1) return _w.NaturalHeight(x, z);
                        int i0 = (int)gu, j0 = (int)gv, c0 = j0 * nu + i0; double tu = gu - i0, tv = gv - j0;
                        if (double.IsNaN(H[c0])) Land(c0); if (double.IsNaN(H[c0 + 1])) Land(c0 + 1); if (double.IsNaN(H[c0 + nu])) Land(c0 + nu); if (double.IsNaN(H[c0 + nu + 1])) Land(c0 + nu + 1);
                        double p = H[c0] + (H[c0 + 1] - H[c0]) * tu, q = H[c0 + nu] + (H[c0 + nu + 1] - H[c0 + nu]) * tu;
                        return p + (q - p) * tv;
                    };
                for (int k = 1; k + 1 < cells.Count; k++)
                {
                    int c = cells[k]; double u = u0 + (c % nu) * _cell, v = v0 + (c / nu) * _cell;
                    double x = sx + fx * u + rx * v, z = sz + fz * u + rz * v;
                    // not right next to an end: its own cell rounds past it, and the road hooked back into it
                    if ((x - sx) * (x - sx) + (z - sz) * (z - sz) < 2.25 * _cell * _cell || (x - ex) * (x - ex) + (z - ez) * (z - ez) < 2.25 * _cell * _cell) continue;
                    qx.Add(x); qz.Add(z);
                }
            }
            qx.Add(ex); qz.Add(ez);
            Dump?.Invoke("grid", qx, qz);
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            try { Pull(qx, qz); } finally { _gridHeight = null; }
            System.Threading.Interlocked.Add(ref TPull, System.Diagnostics.Stopwatch.GetTimestamp() - t1);
            Dump?.Invoke("pulled", qx, qz);
            var qt = new List<int>(); for (int k = 0; k < qx.Count; k++) qt.Add(0);
            qt[0] = 1; qt[qt.Count - 1] = 1;
            Leads(qx, qz, qt, len, shx, shz, ehx, ehz);
            int from = px.Count == 0 ? 0 : 1;
            if (from == 1) tag[tag.Count - 1] = Math.Max(tag[tag.Count - 1], qt[0]);
            for (int k = from; k < qx.Count; k++) { px.Add(qx[k]); pz.Add(qz[k]); tag.Add(qt[k]); }
            return true;
        }

        /// The valley's heading at z, the way the link runs (dir: +1 north, -1 south); 0, 0 off the game.
        void ValleyHeading(double z, int dir, out double hx, out double hz)
        {
            hx = hz = 0;
            double c1 = _w.Forms.ValleyCentre(z - 60), c2 = _w.Forms.ValleyCentre(z + 60);
            if (double.IsNaN(c1) || double.IsNaN(c2)) return;
            double l = Math.Sqrt((c2 - c1) * (c2 - c1) + 120 * 120);
            hx = (c2 - c1) / l * dir; hz = 120 / l * dir;
        }

        /// Hairpins (2026-12-14: rare, never on flat ground, legs across the slope). Where the valley's floor
        /// climbs faster than the road may (a steep col's headwall, Landforms.SteepCol), the road climbs it in a
        /// serpentine: long legs across the floor, each at RoadGrade, joined by hairpin turns of HairpinRadius. The grid
        /// search made that climb of rows of short zigzags (the "robot" look, 2026-12-14), so it is laid out here.
        /// How far (in 10 m steps) a hairpin may move from its even spacing to sit at its share of the height.
        public static int HairpinReach = 40;
        public const double RoadGrade = 0.07, HairpinRadius = 40, WallGrade = 0.09;   // (20 m: the game lays a road from points 10 m apart, 30 degrees a point there, and the asphalt's edge stood out in flaps)

        /// The headwalls along a link (z where each starts and ends, in the link's direction): stretches of the
        /// valley's centre line steeper than WallGrade that the road could not climb straight.
        List<(double z0, double z1)> Headwalls(double ax, double az, double bx, double bz)
        {
            var walls = new List<(double, double)>();
            if (_w.Forms.DotLine == null || Math.Abs(bz - az) < 0.8 * Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az))) return walls;
            int dir = Math.Sign(bz - az), n = (int)(Math.Abs(bz - az) / 20);
            if (n < 20) return walls;
            var h = new double[n + 1];
            for (int i = 0; i <= n; i++)
            {
                double z = az + dir * 20.0 * i, c = _w.Forms.ValleyCentre(z);
                if (double.IsNaN(c)) return walls;
                h[i] = _w.NaturalHeight(c, z);
            }
            var hs = new double[n + 1];
            for (int i = 0; i <= n; i++) { double sum = 0; int c = 0; for (int m = Math.Max(0, i - 2); m <= Math.Min(n, i + 2); m++) { sum += h[m]; c++; } hs[i] = sum / c; }
            // steep up (+1) or down (-1) the way the link runs, over 200 m; a col's two faces are two headwalls; parts of
            // one face less than 300 m apart are one (a bumpy 11 % face read as bits under 10 %, 2026-12-14)
            var steep = new int[n + 1];
            for (int i = 0; i + 10 <= n; i++)
            {
                double g = (hs[i + 10] - hs[i]) / 200;
                if (Math.Abs(g) > WallGrade) for (int m = i; m <= i + 10; m++) steep[m] = Math.Sign(g);
            }
            int keep = (int)(250 / 20);   // (clear of the dots: their leads)
            for (int i = keep; i <= n - keep; i++)
            {
                int sg = steep[i];
                if (sg == 0) continue;
                int j = i;
                for (int m = i + 1; m <= n - keep && m <= j + 15; m++)
                {
                    if (steep[m] == -sg) break;
                    if (steep[m] == sg) j = m;
                }
                double d = (j - i) * 20.0, r = Math.Abs(hs[j] - hs[i]), need = r / RoadGrade;
                // only a steep col's face, in the peaks (not a canyon's wall in their foothills: the way crosses those)
                double zm = az + dir * 20.0 * (i + j) / 2, cm = _w.Forms.ValleyCentre(zm);
                bool col = _w.Forms.StepPresence(zm) >= 0.5 && _w.Regions.Weights(cm, zm).Of(Biome.ExtremePeaks) >= 0.5;
                Dump?.Invoke($"wall {az + dir * 20.0 * i}..{az + dir * 20.0 * j} rise {r:F0} need {need:F0} col {col}", new List<double>(), new List<double>());
                if (col && need > d + 250) walls.Add((az + dir * 20.0 * i, az + dir * 20.0 * j));
                i = j;
            }
            return walls;
        }

        /// The serpentine up (or down) one headwall, or a col's two faces and over its top: corner points (tag 1 where it
        /// leaves and rejoins the valley's centre, 2 at each hairpin). Legs cross the floor within its flat part, enough
        /// of them on each face that each climbs at RoadGrade; over a top the sides keep alternating.
        List<(double x, double z, int tag)> Serpentine(List<(double z0, double z1)> grp, double za, double zb)
        {
            double half = double.MaxValue;
            for (double z = Math.Min(za, zb); z <= Math.Max(za, zb); z += 100) half = Math.Min(half, _w.Forms.ValleyHalf(z));
            half -= 150;   // (its flat part: the edge weaves in by up to 150 m)
            double wl = Math.Max(240, Math.Min(600, 2 * (half - 60)));
            // which side it swings to first: the seed's choice for this col (the same in every game)
            int side = ((long)Math.Floor(za / 1000) * 7919 + _w.Seed) % 2 == 0 ? 1 : -1;
            // the valley's centre line over the serpentine, every 10 m of z, and across it (square to its heading): legs run
            // square across the valley (it winds: legs laid east-west off a centre ~800 m further over ran up the slope,
            // 2026-12-14), each corner where its z is the face's share, so each leg climbs the same
            int nc = (int)(Math.Abs(zb - za) / 10) + 1;
            var cx = new double[nc + 1]; var cz = new double[nc + 1];
            for (int i = 0; i <= nc; i++) { cz[i] = za + (zb - za) * i / nc; cx[i] = _w.Forms.ValleyCentre(cz[i]); }
            (double x, double z) Across(int i, double off)
            {
                int i0 = Math.Max(0, i - 3), i1 = Math.Min(nc, i + 3);
                double hx = cx[i1] - cx[i0], hz = cz[i1] - cz[i0], hl = Math.Sqrt(hx * hx + hz * hz);
                return (cx[i] + off * hz / hl, cz[i] - off * hx / hl);
            }
            // (a point at a fractional index along the centre line)
            (double x, double z) AcrossF(double fi, double off)
            {
                int i0 = Math.Max(0, Math.Min(nc, (int)Math.Floor(fi))), i1 = Math.Min(nc, i0 + 1);
                double t = Math.Max(0, Math.Min(1, fi - i0));
                var (x0, z0) = Across(i0, off); var (x1, z1) = Across(i1, off);
                return (x0 + (x1 - x0) * t, z0 + (z1 - z0) * t);
            }
            (double x, double z) Out(int i)   // across the valley, unit
            {
                int i0 = Math.Max(0, i - 3), i1 = Math.Min(nc, i + 3);
                double hx = cx[i1] - cx[i0], hz = cz[i1] - cz[i0], hl = Math.Sqrt(hx * hx + hz * hz);
                return (hz / hl, -hx / hl);
            }
            double step = Math.Abs(zb - za) / nc;
            // 1. the turns: each where the land at its side of the floor reaches its share of the face's height (the land
            // is not level across the floor: the col's front curves and has bumps; placed by z alone, a leg climbed 15 %)
            var turns = new List<(int i, double off)>();
            int turn = 0, from = 0, loopSteps = (int)Math.Ceiling(2 * HairpinRadius / step);
            foreach (var (z0, z1) in grp)
            {
                double c0 = _w.Forms.ValleyCentre(z0), c1 = _w.Forms.ValleyCentre(z1);
                double h0 = _w.NaturalHeight(c0, z0), h1 = _w.NaturalHeight(c1, z1), r = Math.Abs(h1 - h0);
                int legs = Math.Max(2, (int)Math.Ceiling(r / RoadGrade / wl));
                int i1 = (int)Math.Round((z1 - za) / (zb - za) * nc);
                for (int k = 1; k <= legs; k++)
                {
                    double ht = h0 + (h1 - h0) * (k - 0.5) / legs, off = (turn++ % 2 == 0 ? side : -side) * wl / 2;
                    // (within HairpinReach of the even spacing: searched further, one went ~700 m up the valley)
                    int nominal = (int)Math.Round((z0 + (z1 - z0) * (k - 0.5) / legs - za) / (zb - za) * nc);
                    int best = Math.Min(i1, Math.Max(from, nominal)); double bh = double.MaxValue;
                    for (int i = Math.Max(from, nominal - HairpinReach); i <= Math.Min(i1, nominal + HairpinReach); i++)
                    {
                        var (ax2, az2) = Across(i, off);
                        double dh = Math.Abs(_w.NaturalHeight(ax2, az2) - ht);
                        if (dh < bh) { bh = dh; best = i; }
                    }
                    turns.Add((best, off));
                    from = Math.Min(i1, best + loopSteps + 4);
                }
                from = Math.Max(from, i1);
            }
            // 2. the road: legs that follow the slope (each point where the land is at the leg's own steady climb, so it
            // bends with the land instead of running as a ruler line), and at each turn a U: the legs arrive side by side,
            // square across the valley, and the road swings round a half circle bulging out toward the wall (straight
            // legs met in V corners, sharper than they had to be, 12-14: "robotic")
            var pts = new List<(double, double, int)> { (cx[0], cz[0], 1) };
            double pi = 0, po = 0;
            for (int t = 0; t <= turns.Count; t++)
            {
                bool last = t == turns.Count;
                double qi = last ? nc : turns[t].i, qo = last ? 0 : turns[t].off;
                Leg(pts, pi, po, qi, qo, t == 0, last);
                if (last) break;
                // the U
                int ib = Math.Min(nc, turns[t].i + loopSteps);
                var (axp, azp) = Across(turns[t].i, qo); var (bxp, bzp) = Across(ib, qo);
                double mx = (axp + bxp) / 2, mz = (azp + bzp) / 2, rr = Math.Sqrt((axp - mx) * (axp - mx) + (azp - mz) * (azp - mz));
                var (ox, oz) = Out((turns[t].i + ib) / 2); double sg = Math.Sign(qo);
                if (rr > 1)
                {
                    double ux = (axp - mx) / rr, uz = (azp - mz) / rr;
                    int m = Math.Max(6, (int)Math.Ceiling(Math.PI * rr / Step / 2));
                    for (int q = 1; q < m; q++)
                    {
                        double th = Math.PI * q / m;
                        pts.Add((mx + rr * (ux * Math.Cos(th) + sg * ox * Math.Sin(th)), mz + rr * (uz * Math.Cos(th) + sg * oz * Math.Sin(th)), q == m / 2 ? 4 : 3));
                    }
                }
                pts.Add((bxp, bzp, 3));
                pi = ib; po = qo;
            }
            return pts;

            // a leg from (index fi0, offset o0) to (fi1, o1), its first point already laid: points every ~25 m of the
            // way across, each moved along the valley to where the land is at the leg's share of the climb, smoothed;
            // square across at both ends (at a U); the first and last legs swing in from the valley's line instead
            void Leg(List<(double, double, int)> list, double fi0, double o0, double fi1, double o1, bool first, bool lastLeg)
            {
                var (x0, z0) = AcrossF(fi0, o0); var (x1, z1) = AcrossF(fi1, o1);
                double ha = _w.NaturalHeight(x0, z0), hb = _w.NaturalHeight(x1, z1);
                int n = Math.Max(8, (int)Math.Ceiling(Math.Abs(o1 - o0) / 25));
                var fi = new double[n + 1]; var oo = new double[n + 1];
                const int Square = 3;   // points at a U's end of a leg that run square across (into and out of the U)
                for (int j = 0; j <= n; j++)
                {
                    double f = (double)j / n, w = Math.PI / 2 * f, nom;
                    // the first leg leaves the valley's line along it and swings across into the first U; the last swings
                    // back the other way; the others run across from U to U
                    if (first) { oo[j] = o1 * (1 - Math.Cos(w)); nom = fi0 + (fi1 - fi0) * Math.Sin(w); }
                    else if (lastLeg) { oo[j] = o0 * (1 - Math.Sin(w)); nom = fi0 + (fi1 - fi0) * (1 - Math.Cos(w)); }
                    else { oo[j] = o0 + (o1 - o0) * f; nom = fi0 + (fi1 - fi0) * f; }
                    fi[j] = nom;
                    // (the swing in and out keeps its own smooth curve: searched, it ran up the face early and met the U
                    // in a kink)
                    bool fixedEnd = j == 0 || j == n || first || lastLeg || j <= Square || j >= n - Square;
                    if (fixedEnd) { fi[j] = first || lastLeg ? nom : j <= Square ? fi0 : j >= n - Square ? fi1 : nom; continue; }
                    double ht = ha + (hb - ha) * f, lo = Math.Min(fi0, fi1), hi = Math.Max(fi0, fi1), bd = double.MaxValue;
                    for (double c = Math.Max(lo, nom - 20); c <= Math.Min(hi, nom + 20); c += 1)
                    {
                        var (sx, sz) = AcrossF(c, oo[j]);
                        double d = Math.Abs(_w.NaturalHeight(sx, sz) - ht) + 0.05 * Math.Abs(c - nom);
                        if (d < bd) { bd = d; fi[j] = c; }
                    }
                }
                // the slope-following middle eases into the square ends over 8 points (a jump between them was a hook
                // of 6-12 m radius just before each U)
                for (int j = 1; j < n; j++)
                {
                    if (first || lastLeg) break;
                    double e0 = 1 - Noise.SmoothStep(Square, Square + 8, j), e1 = 1 - Noise.SmoothStep(Square, Square + 8, n - j);
                    if (e0 > 0) fi[j] += (fi0 - fi[j]) * e0;
                    if (e1 > 0) fi[j] += (fi1 - fi[j]) * e1;
                }
                // smoothed well, the fixed ends kept (on the flat floor before a step every place is at the height, and
                // the raw search jumped about: a 4 m kink into the first U)
                int s0 = Square + 1, s1 = n - Square - 1;
                for (int pass = 0; pass < (first || lastLeg ? 0 : 30); pass++)
                    for (int j = s0; j <= s1; j++) fi[j] = (fi[j - 1] + 2 * fi[j] + fi[j + 1]) / 4;
                for (int j = 1; j <= n; j++) if (fi1 >= fi0 ? fi[j] < fi[j - 1] : fi[j] > fi[j - 1]) fi[j] = fi[j - 1];
                for (int j = 1; j <= n; j++)
                {
                    var (px2, pz2) = AcrossF(j == n ? fi1 : fi[j], j == n ? o1 : oo[j]);
                    list.Add((px2, pz2, j == n && lastLeg ? 1 : 3));
                }
            }
        }

        /// At each dot the road leaves along one heading, the same for both links that meet there: the dot line's
        /// direction 150 m either side (links are planned one by one, and each met its dot from its own way: a sharp
        /// kink at every dot, 2026-12-14). A straight lead along it from each end; Fillet rounds it into the rest.
        bool Leads(List<double> px, List<double> pz, List<int> tag, double len, double hax, double haz, double hbx, double hbz)
        {
            int n = px.Count;
            if (n < 2) return false;
            bool la = hax != 0 || haz != 0, lb = hbx != 0 || hbz != 0;
            if (!la && !lb) return false;
            double lead = Math.Min(80, 0.12 * len);
            double ax = px[0], az = pz[0], bx = px[n - 1], bz = pz[n - 1];
            // inner points too close to an end to curve away from its lead go
            for (int k = n - 2; k >= 1; k--)
            {
                double da = Math.Sqrt((px[k] - ax) * (px[k] - ax) + (pz[k] - az) * (pz[k] - az)), db = Math.Sqrt((px[k] - bx) * (px[k] - bx) + (pz[k] - bz) * (pz[k] - bz));
                if ((la && da < 1.6 * lead) || (lb && db < 1.6 * lead)) { px.RemoveAt(k); pz.RemoveAt(k); tag.RemoveAt(k); }
            }
            if (la) { px.Insert(1, ax + hax * lead); pz.Insert(1, az + haz * lead); tag.Insert(1, 1); }
            if (lb) { px.Insert(px.Count - 1, bx - hbx * lead); pz.Insert(pz.Count - 1, bz - hbz * lead); tag.Insert(tag.Count - 1, 1); }
            return true;
        }

        /// The road's heading at the dot (x, z), pointing the way of (fx, fz); false off the game (no dot line).
        bool DotHeading(double x, double z, double fx, double fz, out double hx, out double hz)
        {
            hx = hz = 0;
            if (Heading != null) return Heading(x, z, fx, fz, out hx, out hz) > 0;
            var line = _w.Forms.DotLine;
            if (line == null) return false;
            var (x1, _) = line(z - 150); var (x2, _) = line(z + 150);
            if (double.IsNaN(x1) || double.IsNaN(x2)) return false;
            // the line's own x at the dot must be the dot (else this is not a dot of the line: leave it)
            var (x0, _) = line(z);
            if (double.IsNaN(x0) || Math.Abs(x0 - x) > 1) return false;
            double l = Math.Sqrt((x2 - x1) * (x2 - x1) + 300 * 300);
            hx = (x2 - x1) / l; hz = 300 / l;
            if (hx * fx + hz * fz < 0) { hx = -hx; hz = -hz; }
            return true;
        }

        /// Debug: each stage's points (tests).
        public static Action<string, List<double>, List<double>> Dump;

        static readonly int[] DI = { 1, 1, 0, -1, -1, -1, 0, 1, 2, 1, -1, -2, -2, -1, 1, 2 };
        static readonly int[] DJ = { 0, 1, 1, 1, 0, -1, -1, -1, 1, 2, 2, 1, -1, -2, -2, -1 };

        /// A* over the grid: the cells of the cheapest way from the start to the goal, or null. (A version that kept the
        /// heading, to bend gradually, spiralled up to cols in loops that cross themselves, 2026-12-14: the corners are
        /// made into curves afterwards instead, Fillet.)
        static List<int> Search(double[] H, double[] P, Action<int> land, int nu, int nv, int si, int sj, int gi, int gj, double ay, double by)
        {
            int n = nu * nv, start = sj * nu + si, goal = gj * nu + gi;
            var g = new double[n]; var from = new int[n]; var closed = new bool[n]; var walked = new double[n];
            for (int k = 0; k < n; k++) { g[k] = double.MaxValue; from[k] = -1; }
            g[start] = 0; land(start);
            var heap = new Heap();
            heap.Push(start, 0);
            double Hx(int c) { int i = c % nu, j = c / nu; double a = (i - gi) * _cell, b = (j - gj) * _cell; return Math.Sqrt(a * a + b * b); }
            double pull = _others != null ? NetPull : 1;
            while (heap.Count > 0)
            {
                int c = heap.Pop();
                if (closed[c]) continue;
                if (c == goal) break;
                closed[c] = true;
                int ci = c % nu, cj = c / nu;
                for (int d = 0; d < 16; d++)
                {
                    int ni = ci + DI[d], nj = cj + DJ[d];
                    if (ni < 0 || nj < 0 || ni >= nu || nj >= nv) continue;
                    int m = nj * nu + ni;
                    if (closed[m]) continue;
                    if (double.IsNaN(H[m])) land(m);
                    double len = Math.Sqrt(DI[d] * DI[d] + DJ[d] * DJ[d]) * _cell;
                    double dh = Math.Abs(H[m] - H[c]), grade = dh / len;
                    double cost = len + _climbCost * dh;
                    if (P != null) cost += len * P[m];
                    if (grade > Mg) { double over = (grade - Mg) / Mg; cost += len * 60 * over * over; }
                    // the heights the road can be at here: within MaxGrade of the start over the way walked so far, and of
                    // the goal over the straight distance left. Land outside that band is a cut or a bank the road can't
                    // avoid: each step's own grade could be fine while the land climbed early and levelled off, the road
                    // climbing evenly through it in a cut 50 m deep (2026-12-14). So the way winds where the ends need it.
                    double wk = walked[c] + len, left = Hx(m);
                    double lo = Math.Max(ay - Mg * wk, by - Mg * left), hi = Math.Min(ay + Mg * wk, by + Mg * left);
                    double off = lo > hi ? lo - hi + Math.Abs(H[m] - (lo + hi) / 2) : Math.Max(0, Math.Max(lo - H[m], H[m] - hi));
                    if (off > 4) cost += len * ((off - 4) / BandSoft) * ((off - 4) / BandSoft);
                    double ng = g[c] + cost;
                    if (ng < g[m]) { g[m] = ng; from[m] = c; walked[m] = wk; heap.Push(m, ng + pull * Hx(m)); }
                }
            }
            if (from[goal] < 0 && goal != start) return null;
            var path = new List<int>();
            for (int c = goal; c >= 0; c = from[c]) path.Add(c);
            path.Reverse();
            return path;
        }

        /// String pulling: from each kept point, on to the farthest point the straight way to which stays near the land
        /// (within MaxCut of its height between, the grade between under MaxGrade): the grid's stair steps go.
        const double MaxCut = 8;
        void Pull(List<double> px, List<double> pz)
        {
            var kx = new List<double> { px[0] }; var kz = new List<double> { pz[0] };
            int i = 0;
            double hx = double.NaN, hz = 0;   // the last kept piece's heading
            while (i < px.Count - 1)
            {
                int best = i + 1;
                int reach = _peaks2 ? PeaksPullReach : 40;   // (in the peaks' valleys no straights over ~PeaksPullReach cells)
                for (int j = i + 2; j < px.Count && j < i + reach; j++)
                    if (Straight(px[i], pz[i], px[j], pz[j])) best = j;
                double dx = px[best] - px[i], dz = pz[best] - pz[i], l = Math.Sqrt(dx * dx + dz * dz);
                if (l > 0) { hx = dx / l; hz = dz / l; }
                kx.Add(px[best]); kz.Add(pz[best]);
                i = best;
            }
            px.Clear(); pz.Clear(); px.AddRange(kx); pz.AddRange(kz);
        }

        /// Does a piece heading (dx, dz) turn at most PullTurn from the last kept piece? (a sharper corner between two
        /// long straights rounds into a tight bend: 4-6 m, 2026-12-14)
        const double PullTurn = 55 * Math.PI / 180;
        static bool Gentle(double hx, double hz, double dx, double dz)
        {
            if (double.IsNaN(hx)) return true;
            double l = Math.Sqrt(dx * dx + dz * dz);
            if (l <= 0) return false;
            double c = (hx * dx + hz * dz) / l;
            return Math.Acos(Math.Max(-1, Math.Min(1, c))) <= PullTurn;
        }

        double LandAt(double x, double z) => _gridHeight != null ? _gridHeight(x, z) : _w.NaturalHeight(x, z);

        bool Straight(double x0, double z0, double x1, double z1)
        {
            double l = Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0));
            double h0 = LandAt(x0, z0), h1 = LandAt(x1, z1);
            if (Math.Abs(h1 - h0) / l > Mg * 0.95) return false;
            int n = Math.Max(2, (int)(l / 25));
            // (nor back across the valley floor's middle the search kept away from)
            if (_peaks)
            {
                double p0 = Math.Max(FloorPenalty(x0, z0), FloorPenalty(x1, z1)) + 0.15 * FloorCost;
                for (int k = 1; k < n; k++) { double t = (double)k / n; if (FloorPenalty(x0 + (x1 - x0) * t, z0 + (z1 - z0) * t) > p0) return false; }
            }
            for (int k = 1; k < n; k++)
            {
                double t = (double)k / n, h = LandAt(x0 + (x1 - x0) * t, z0 + (z1 - z0) * t);
                if (Math.Abs(h - (h0 + (h1 - h0) * t)) > MaxCut) return false;
                if (_others != null && Past(x0 + (x1 - x0) * t, z0 + (z1 - z0) * t) > 0) return false;
            }
            return true;
        }

        /// The corners made into curves. Each corner of the pulled way becomes an arc tangent to both its pieces: a gentle
        /// bend gets a wide one (up to MaxRadius), a sharp one where the road doubles back a hairpin (MinRadius) tucked
        /// inside the corner, its two legs converging into it, ~2 x MinRadius apart at the turn, as real ones are. An
        /// arc's tangent points stay within the middle of each piece, so neighbouring curves never overlap. Then a light
        /// smoothing, so a straight eases into a curve instead of meeting a circle.
        public const double MinRadius = 18, MaxRadius = 250;
        /// `tag` per point: 0 a corner that may go, 1 one that stays (ends, leads), 2 a hairpin of a serpentine (stays,
        /// rounded at HairpinRadius). Returns, per point of the curve, whether it is a serpentine's (kept as laid out).
        static List<bool> Fillet(List<double> px, List<double> pz, List<int> tag)
        {
            // corners with too little room for their curve go first (the way runs straight past them): an ordinary
            // corner whose arc would be under MinRadius, a reversal whose legs are too short for a U
            for (bool dropped = true; dropped && px.Count > 2;)
            {
                dropped = false;
                for (int k = 1; k + 1 < px.Count; k++)
                {
                    double ax = px[k] - px[k - 1], az = pz[k] - pz[k - 1], bx = px[k + 1] - px[k], bz = pz[k + 1] - pz[k];
                    double la = Math.Sqrt(ax * ax + az * az), lb = Math.Sqrt(bx * bx + bz * bz);
                    if (la < 1e-6 || lb < 1e-6) { int g = tag[k] == 0 ? k : la < 1e-6 && tag[k - 1] == 0 ? k - 1 : lb < 1e-6 && tag[k + 1] == 0 ? k + 1 : -1; if (g < 0) continue; px.RemoveAt(g); pz.RemoveAt(g); tag.RemoveAt(g); dropped = true; break; }
                    if (tag[k] >= 2) continue;
                    double turn = Math.Acos(Math.Max(-1, Math.Min(1, (ax * bx + az * bz) / (la * lb))));
                    double room = Math.Min(k == 1 ? la * 0.6 : la * 0.48, k + 2 == px.Count ? lb * 0.6 : lb * 0.48);
                    bool u = turn > HairpinTurn && tag[k] == 0 && tag[k - 1] < 2 && tag[k + 1] < 2 && k > 1 && k + 2 < px.Count && UFits(la, k + 2 == px.Count ? lb * 0.6 : lb * 0.48, turn, room);
                    bool tooTight = !u && turn > 0.01 && (turn > Math.PI - 0.05 || room / Math.Tan(turn / 2) < MinBend);
                    if (tooTight)
                    {
                        // kept corners (leads, a serpentine's ends) stay: a free neighbour goes instead
                        int drop = tag[k] == 0 ? k : k + 2 < px.Count && tag[k + 1] == 0 ? k + 1 : k > 1 && tag[k - 1] == 0 ? k - 1 : -1;
                        if (drop < 0) continue;
                        px.RemoveAt(drop); pz.RemoveAt(drop); tag.RemoveAt(drop); dropped = true; break;
                    }
                }
            }
            int n = px.Count;
            var still = new List<bool>();
            if (n < 3) { for (int k = 0; k < n; k++) still.Add(false); return still; }
            var ox = new List<double> { px[0] }; var oz = new List<double> { pz[0] };
            still.Add(false);
            for (int k = 1; k + 1 < n; k++)
            {
                while (still.Count < ox.Count) still.Add(false);
                if (tag[k] >= 3) { ox.Add(px[k]); oz.Add(pz[k]); still.Add(true); continue; }   // (a serpentine's laid-out leg or U)
                double ax = px[k] - px[k - 1], az = pz[k] - pz[k - 1], bx = px[k + 1] - px[k], bz = pz[k + 1] - pz[k];
                double la = Math.Sqrt(ax * ax + az * az), lb = Math.Sqrt(bx * bx + bz * bz);
                ax /= la; az /= la; bx /= lb; bz /= lb;
                double turn = Math.Acos(Math.Max(-1, Math.Min(1, ax * bx + az * bz)));
                if (turn < 0.01) { ox.Add(px[k]); oz.Add(pz[k]); continue; }
                double side = ax * bz - az * bx >= 0 ? 1 : -1;
                double room = Math.Min(k == 1 ? la * 0.6 : la * 0.48, k + 2 == n ? lb * 0.6 : lb * 0.48);
                if (tag[k] == 2)
                {
                    // a serpentine's hairpin: a tight arc tucked into the corner, the legs straight up to it
                    double th = Math.Tan(turn / 2), rh = Math.Min(HairpinRadius, room / th), tlh = rh * th;
                    double hsx = px[k] - ax * tlh, hsz = pz[k] - az * tlh;
                    double hcx = hsx - az * rh * side, hcz = hsz + ax * rh * side;
                    double h0 = Math.Atan2(hsz - hcz, hsx - hcx);
                    int hm = Math.Max(3, (int)Math.Ceiling(turn * rh / Step));
                    for (int q = 0; q <= hm; q++)
                    {
                        double ang = h0 + side * turn * q / hm;
                        ox.Add(hcx + rh * Math.Cos(ang)); oz.Add(hcz + rh * Math.Sin(ang)); still.Add(true);
                    }
                    continue;
                }
                if (turn > HairpinTurn && tag[k] == 0 && tag[k - 1] < 2 && tag[k + 1] < 2 && k > 1 && k + 2 < n && UFits(la, k + 2 == n ? lb * 0.6 : lb * 0.48, turn, room))
                {
                    // a switchback: a U, not a V. The road runs on a little before the corner, turns round a half circle of
                    // MinRadius toward the side the next leg leaves on, and comes out 2 x MinRadius beside where it went
                    // in, heading back; then it eases onto the next leg (legs side by side at the turn, as real ones)
                    double sBack = Math.Min(room, UMinLeg);
                    double p1x = px[k] - ax * sBack, p1z = pz[k] - az * sBack;
                    double nx = -az * side, nz = ax * side;                    // toward the turn's inside
                    double cx = p1x + nx * MinRadius, cz = p1z + nz * MinRadius;
                    double a0 = Math.Atan2(p1z - cz, p1x - cx);
                    int m = Math.Max(4, (int)Math.Ceiling(Math.PI * MinRadius / Step));
                    for (int q = 0; q <= m; q++)
                    {
                        double ang = a0 + side * Math.PI * q / m;
                        ox.Add(cx + MinRadius * Math.Cos(ang)); oz.Add(cz + MinRadius * Math.Sin(ang));
                    }
                    // then a smooth curve (Hermite) from the U's end, heading back, onto the next leg
                    double p2x = p1x + 2 * nx * MinRadius, p2z = p1z + 2 * nz * MinRadius;
                    double ql = Math.Min(k + 2 == n ? lb * 0.6 : lb * 0.48, 90), qx = px[k] + bx * ql, qz = pz[k] + bz * ql;
                    double span = Math.Sqrt((qx - p2x) * (qx - p2x) + (qz - p2z) * (qz - p2z));
                    int hm = Math.Max(2, (int)Math.Ceiling(span / Step));
                    for (int q = 1; q <= hm; q++)
                    {
                        double t = (double)q / hm, h00 = 2 * t * t * t - 3 * t * t + 1, h10 = t * t * t - 2 * t * t + t, h01 = -2 * t * t * t + 3 * t * t, h11 = t * t * t - t * t;
                        ox.Add(h00 * p2x + h10 * span * -ax + h01 * qx + h11 * span * bx);
                        oz.Add(h00 * p2z + h10 * span * -az + h01 * qz + h11 * span * bz);
                    }
                    continue;
                }
                double tanHalf = Math.Tan(turn / 2);
                double r = Math.Min(MaxRadius, room / tanHalf);   // at least MinRadius: smaller corners were dropped above
                double tl = r * tanHalf;
                double sx = px[k] - ax * tl, sz = pz[k] - az * tl;        // where the arc leaves the first piece
                double ccx = sx - az * r * side, ccz = sz + ax * r * side;
                double b0 = Math.Atan2(sz - ccz, sx - ccx);
                int mm = Math.Max(2, (int)Math.Ceiling(turn * r / Step));
                for (int q = 0; q <= mm; q++)
                {
                    double ang = b0 + side * turn * q / mm;
                    ox.Add(ccx + r * Math.Cos(ang)); oz.Add(ccz + r * Math.Sin(ang));
                }
            }
            ox.Add(px[n - 1]); oz.Add(pz[n - 1]);
            while (still.Count < ox.Count) still.Add(false);
            px.Clear(); pz.Clear(); px.AddRange(ox); pz.AddRange(oz);
            return still;
        }

        /// The tightest ordinary bend (m): a corner with no room for it goes, the way running straight past it. With 18 m
        /// (as a hairpin's) the grid's stair steps stayed as rows of small S-wiggles (2026-12-14), and the game's road
        /// builder lays bends that tight with flaps of asphalt sticking out.
        public static double MinBend = 70;

        /// A corner turning more than this is a switchback (a U), and the legs it needs at least. Never at the first or
        /// last corner (the leads from the dots, Leads: a U there turned the road back to its dot).
        const double HairpinTurn = 110 * Math.PI / 180, UMinLeg = 30;

        /// Whether a U fits a corner: room before it for the run-in, and the next leg long enough that the curve out
        /// of the U meets it ahead of the U's end (a short next leg made the curve double back: cusps, 2026-12-14).
        static bool UFits(double la, double bRoom, double turn, double room)
        {
            if (room < UMinLeg * 0.6) return false;
            double sBack = Math.Min(room, UMinLeg), ql = Math.Min(bRoom, 90);
            return ql * -Math.Cos(turn) >= sBack + 2 * MinRadius + 10;
        }

        /// `still` in: per point of the curve, a serpentine's; out: per sample, on a piece between two such points.
        static RoadPlan Resample(List<double> px, List<double> pz, List<bool> frozen, out bool[] still)
        {
            var cum = new double[px.Count];
            for (int k = 1; k < px.Count; k++) cum[k] = cum[k - 1] + Math.Sqrt((px[k] - px[k - 1]) * (px[k] - px[k - 1]) + (pz[k] - pz[k - 1]) * (pz[k] - pz[k - 1]));
            double total = cum[px.Count - 1];
            int n = Math.Max(1, (int)Math.Round(total / Step));
            var plan = new RoadPlan { X = new double[n + 1], Z = new double[n + 1], Y = new double[n + 1] };
            still = new bool[n + 1];
            int seg = 1;
            for (int k = 0; k <= n; k++)
            {
                double at = total * k / n;
                while (seg < px.Count - 1 && cum[seg] < at) seg++;
                double l = cum[seg] - cum[seg - 1], t = l > 1e-9 ? (at - cum[seg - 1]) / l : 0;
                plan.X[k] = px[seg - 1] + (px[seg] - px[seg - 1]) * t;
                plan.Z[k] = pz[seg - 1] + (pz[seg] - pz[seg - 1]) * t;
                still[k] = frozen[seg - 1] && frozen[seg];
            }
            return plan;
        }

        /// A light smoothing of the resampled way (the ends kept): each pass moves every point a third of the way to its
        /// neighbours' middle, which eases a straight into an arc over a few tens of metres without widening a hairpin
        /// much.
        static void Ease(RoadPlan plan, int passes, bool[] still)
        {
            int n = plan.Count;
            for (int p = 0; p < passes; p++)
            {
                double prevX = plan.X[0], prevZ = plan.Z[0];
                for (int k = 1; k + 1 < n; k++)
                {
                    double mx = (prevX + plan.X[k + 1]) / 2, mz = (prevZ + plan.Z[k + 1]) / 2;
                    prevX = plan.X[k]; prevZ = plan.Z[k];
                    if (still[k]) continue;   // (a serpentine stays as laid out: its hairpins and straight legs)
                    plan.X[k] += (mx - plan.X[k]) / 3; plan.Z[k] += (mz - plan.Z[k]) / 3;
                }
            }
        }

        /// Where three or more roads meet, each comes in level: the first LevelFlat m at the dot's height, its own height
        /// again by LevelOut (else a road climbing through a junction stood over the side of the one joining it).
        public const double LevelFlat = 12, LevelOut = 110;
        static void Level(RoadPlan p, bool atA, bool atB)
        {
            int n = p.Count; double ya = p.Y[0], yb = p.Y[n - 1];
            for (int k = 0; k < n; k++)
            {
                double da = k * Step, db = (n - 1 - k) * Step;
                if (atA && da < LevelOut) p.Y[k] = ya + (p.Y[k] - ya) * Noise.SmoothStep(LevelFlat, LevelOut, da);
                if (atB && db < LevelOut) p.Y[k] = yb + (p.Y[k] - yb) * Noise.SmoothStep(LevelFlat, LevelOut, db);
            }
            double worst = 0, climb = 0; for (int k = 1; k < n; k++) { double d = Math.Abs(p.Y[k] - p.Y[k - 1]); worst = Math.Max(worst, d / Step); climb += d; }
            p.MaxGrade = worst; p.Climb = climb;
        }

        /// The road's height along the plan: the land averaged over ~80 m, held between the two dots' heights and to
        /// MaxGrade between neighbours (forward and back).
        void Profile(RoadPlan plan, double ay, double by)
        {
            int n = plan.Count;
            var h = new double[n];
            // (the land as the game makes it under the road)
            int every = _others != null ? 2 : 1;
            for (int k = 0; k < n; k++) if (k % every == 0 || k == n - 1) h[k] = _w.CorridorHeight(plan.X[k], plan.Z[k]);
            if (every == 2) for (int k = 1; k < n - 1; k += 2) h[k] = (h[k - 1] + h[k + 1]) / 2;
            var s = new double[n];
            int w = (int)Math.Round((_smooth > 0 ? _smooth : 40) / Step);
            for (int k = 0; k < n; k++)
            {
                double sum = 0; int c = 0;
                for (int m = Math.Max(0, k - w); m <= Math.Min(n - 1, k + w); m++) { sum += h[m]; c++; }
                s[k] = sum / c;
            }
            double total = (n - 1) * Step;
            // a grade the ends allow at all
            double g = Math.Max(Mg, Math.Abs(by - ay) / Math.Max(1, total) * 1.05);
            // within reach of both ends at that grade first (so the ends need no jump), then neighbour to neighbour
            for (int k = 0; k < n; k++)
            {
                double sk = k * Step, lo = Math.Max(ay - g * sk, by - g * (total - sk)), hi = Math.Min(ay + g * sk, by + g * (total - sk));
                s[k] = lo > hi ? (lo + hi) / 2 : Math.Max(lo, Math.Min(hi, s[k]));
            }
            s[0] = ay; s[n - 1] = by;
            for (int k = 1; k < n; k++) s[k] = Math.Max(s[k - 1] - g * Step, Math.Min(s[k - 1] + g * Step, s[k]));
            for (int k = n - 2; k > 0; k--) s[k] = Math.Max(s[k + 1] - g * Step, Math.Min(s[k + 1] + g * Step, s[k]));
            double worst = 0, climb = 0;
            for (int k = 1; k < n; k++) { double d = Math.Abs(s[k] - s[k - 1]); worst = Math.Max(worst, d / Step); climb += d; }
            plan.Y = s; plan.MaxGrade = worst; plan.Climb = climb;
        }

        /// A binary heap of cells by priority (netstandard2.1 has no PriorityQueue).
        sealed class Heap
        {
            readonly List<int> _c = new List<int>(); readonly List<double> _p = new List<double>();
            public int Count => _c.Count;
            public void Push(int c, double p)
            {
                _c.Add(c); _p.Add(p);
                int i = _c.Count - 1;
                while (i > 0) { int up = (i - 1) / 2; if (_p[up] <= _p[i]) break; Swap(i, up); i = up; }
            }
            public int Pop()
            {
                int top = _c[0], last = _c.Count - 1;
                _c[0] = _c[last]; _p[0] = _p[last]; _c.RemoveAt(last); _p.RemoveAt(last);
                int i = 0;
                while (true)
                {
                    int l = 2 * i + 1, r = l + 1, m = i;
                    if (l < _c.Count && _p[l] < _p[m]) m = l;
                    if (r < _c.Count && _p[r] < _p[m]) m = r;
                    if (m == i) break;
                    Swap(i, m); i = m;
                }
                return top;
            }
            void Swap(int a, int b) { (_c[a], _c[b]) = (_c[b], _c[a]); (_p[a], _p[b]) = (_p[b], _p[a]); }
        }
    }
}
