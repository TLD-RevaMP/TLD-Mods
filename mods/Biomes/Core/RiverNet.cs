using System;
using System.Collections.Concurrent;

namespace Biomes.Core
{
    /// Rivers option A (the 2026-12-19 rivers effort): each river is one continuous line across the land on both sides of
    /// the main road (which runs north), from a source out of sight on one side to a mouth out of sight on the other. Its
    /// water only ever goes down along it (the smoothed land along its line, a running lowest from its upstream end), its
    /// channel widens downstream, and where the land rises over it a valley is cut. A river is either there in full or
    /// not at all (dropped whole where it would need a deep gorge near the road or crosses land with no rivers), so it
    /// never breaks into pieces. Rivers lie about Spacing apart along the road; a river's line is a curve z(x).
    public sealed class RiverNet
    {
        readonly World _w; readonly Water _water; readonly uint _s;

        /// About how far apart (m) rivers cross the road, how far (m) a river's line strays north or south of its own
        /// mean, its meanders, and how far (m) each side of the road it is made in full (beyond, it fades out: its
        /// source and its mouth, out of sight).
        public static double Spacing = 7000, Stray = 2000, StrayWave = 9000, Meander = 140, MeanderWave = 1300, Reach = 7000, EndFade = 1200;
        /// The share of river places that have one (wetter climates more), the deepest cut (m) into rising land allowed
        /// within the road's sight (deeper: the river is dropped), and the valley walls' slope (m up per m out).
        public static double Keep = 0.8, MaxCut = 45, ValleySlope = 0.18;
        /// Within about this far (m) of the road a river's line runs nearly straight across it (in full from 4x).
        public static double StraightM = 250;
        /// How deep (m) a river's valley may be within RoadCutReach (m) of the road (deeper: no river there).
        public static double RoadCut = 10, RoadCutReach = 400;
        const double Step = 50;
        /// How far (m) each side of the road a river must run on unbroken (else there is none).
        public static double MinRun = 2500;

        public RiverNet(World w, Water water, uint seed) { _w = w; _water = water; _s = seed; }

        uint S(uint i) => Noise.Hash(_s, i);

        /// River k's line at x: its z.
        public double LineZ(int k, double x)
        {
            double mean = k * Spacing + (Noise.Unit(Noise.Hash((uint)k, S(1))) - 0.5) * 0.5 * Spacing;
            double kk = k * 977.0;
            // (near the road it crosses nearly square: its stray held at its value at the road, its meanders smaller;
            // running along the road over a long bridge, the road climbed beside it in a cutting, ground over the road)
            double straight = Noise.SmoothStep(StraightM, StraightM * 4, Math.Abs(x));
            double stray = Noise.Fbm(x, kk, StrayWave, 3, S(2)), at0 = Noise.Fbm(0, kk, StrayWave, 3, S(2));
            return mean + Stray * Noise.Lerp(at0, stray, straight) + Meander * (0.35 + 0.65 * straight) * Noise.Fbm(x, kk + 500, MeanderWave, 2, S(3));
        }

        sealed class Table
        {
            public bool Keep; public double X0, XA, XB; public double[] Base; public double[] HalfWidth; public bool FlowsEast;
        }
        readonly ConcurrentDictionary<int, Table> _tables = new ConcurrentDictionary<int, Table>();

        Table Of(int k)
        {
            if (_tables.TryGetValue(k, out var t)) return t;
            t = Build(k);
            return _tables.GetOrAdd(k, t);
        }

        Table Build(int k)
        {
            var t = new Table { X0 = -Reach - EndFade };
            int n = (int)((2 * (Reach + EndFade)) / Step) + 1;
            var land = new double[n];
            bool ok = Noise.Unit(Noise.Hash((uint)k, S(4))) < Keep;
            double no = 0; int seen = 0;
            for (int i = 0; i < n; i++)
            {
                double x = t.X0 + i * Step, z = LineZ(k, x);
                land[i] = _water.Smooth(x, z) - Water.RiverDrop;
                if (Math.Abs(x) <= Reach)
                {
                    var bw = _w.Regions.Weights(x, z);
                    no += bw.Of(Biome.Dunes) + bw.Of(Biome.SaltFlat) + bw.Of(Biome.Mesas) + bw.Of(Biome.Mountains) + bw.Of(Biome.ExtremePeaks) + bw.Of(Biome.CanyonLand) + bw.Of(Biome.Badlands);
                    seen++;
                    // under the main road: the water comes down to RoadRoom under the road's surface, on a ramp of RoadRamp
                    // per metre toward it (as the classic rivers; a crossing between two of these points was missed when
                    // only points within 30 m were held, and where the road ran in a cutting its bridge had ground over it)
                    double rd = _w.RoadDistance(x, z);
                    if (rd < 150)
                    {
                        double road = _w.RoadSurfacePlain(x, z);
                        if (!double.IsNaN(road)) land[i] = Math.Min(land[i], road - Water.RoadRoom + Water.RoadRamp * Math.Max(0, rd - 40));
                    }
                }
            }
            // (a river through dry land or mountains near the road: none here at all)
            if (seen > 0 && no / seen > 0.15) ok = false;
            // which way it flows: toward the lower side (the land's average over each half within reach)
            double west = 0, east = 0; int nw = 0, ne = 0;
            for (int i = 0; i < n; i++) { double x = t.X0 + i * Step; if (Math.Abs(x) > Reach) continue; if (x < 0) { west += land[i]; nw++; } else { east += land[i]; ne++; } }
            t.FlowsEast = west / Math.Max(1, nw) > east / Math.Max(1, ne);
            // its water from its source down: the lowest land so far; where the land ahead rises over that by more than
            // MaxCut the river cannot go on (it would need a gorge): a new one starts there. The one crossing the road is
            // this river, from its source to where it ends
            var lv = new double[n]; var seg = new int[n];
            double run = double.MaxValue; int sg = 0;
            for (int j = 0; j < n; j++)
            {
                int i = t.FlowsEast ? j : n - 1 - j;
                if (run != double.MaxValue && land[i] - run > MaxCut) { sg++; run = double.MaxValue; }
                run = Math.Min(run, land[i]);
                lv[i] = run; seg[i] = sg;   // (stepped into pools below, as the classic rivers' levels)
            }
            int mid = (int)Math.Round(-t.X0 / Step), lo = mid, hi = mid;
            while (lo > 0 && seg[lo - 1] == seg[mid]) lo--;
            while (hi < n - 1 && seg[hi + 1] == seg[mid]) hi++;
            t.XA = t.X0 + lo * Step; t.XB = t.X0 + hi * Step;
            // (it must run on in full well beyond sight of the road both ways)
            if (t.XA > -MinRun || t.XB < MinRun) ok = false;
            // and by the road its valley must be shallow: the road crosses on a bridge of the usual length, and its fill
            // on either side stood as walls into a deeper one (34 m, seed 12345 at 64 km)
            for (int i = 0; i < n; i++) if (Math.Abs(t.X0 + i * Step) <= RoadCutReach && land[i] - lv[i] > RoadCut) ok = false;
            var hw = new double[n];
            for (int i = 0; i < n; i++)
            {
                double along = (t.FlowsEast ? i : n - 1 - i) / (double)(n - 1);
                hw[i] = Water.MinHalfWidth + (Water.MaxHalfWidth - Water.MinHalfWidth) * (0.15 + 0.85 * Noise.SmoothStep(0, 1, along)) * (0.6 + 0.4 * Noise.Unit(Noise.Hash((uint)k, S(5))));
            }
            t.Keep = ok; t.Base = lv; t.HalfWidth = hw;
            return t;
        }

        static double At(double[] a, double x0, double x)
        {
            double f = (x - x0) / Step; int i = (int)Math.Floor(f);
            if (i < 0) return a[0];
            if (i >= a.Length - 1) return a[a.Length - 1];
            double u = f - i; return a[i] + (a[i + 1] - a[i]) * u;
        }

        /// The river nearest x/z within reach (m): its distance, half-width, strength (1 in full, fading at its ends),
        /// its line's nearest point and its unstepped water level there (Water steps it); false where none.
        public bool Nearest(double x, double z, double reach, out double dist, out double halfWidth, out double strength, out double cx, out double cz, out double level)
        {
            dist = double.MaxValue; halfWidth = 0; strength = 0; cx = x; cz = z; level = double.NaN;
            if (Math.Abs(x) > Reach + EndFade) return false;
            int k0 = (int)Math.Round(z / Spacing);
            bool found = false;
            for (int k = k0 - 1; k <= k0 + 1; k++)
            {
                double lz = LineZ(k, x);
                double dz = z - lz;
                if (Math.Abs(dz) > reach * 4 + 50) continue;
                double slope = (LineZ(k, x + 5) - LineZ(k, x - 5)) / 10;
                double norm = Math.Sqrt(1 + slope * slope);
                double d = Math.Abs(dz) / norm;
                if (d > reach || d >= dist) continue;
                var t = Of(k);
                if (!t.Keep) continue;
                double px = x + dz * slope / (norm * norm), pz = LineZ(k, px);
                dist = d; cx = px; cz = pz;
                halfWidth = At(t.HalfWidth, t.X0, px);
                // (unstepped: Water steps it (Terrace) and its banks (TerraceBank) from this; stepped per 50 m point and
                // interpolated, every point on its own step where the land fell over 1.2 m in 50 m, the steps ran back
                // into one tilted surface)
                level = At(t.Base, t.X0, px);
                strength = Noise.SmoothStep(t.XA, t.XA + EndFade, px) * (1 - Noise.SmoothStep(t.XB - EndFade, t.XB, px));
                found = true;
            }
            return found;
        }

        /// Tests: the unstepped level (the running lowest land) of the river nearest x/z within 60 m, NaN where none.
        public double BaseNear(double x, double z)
        {
            if (!Nearest(x, z, 60, out _, out _, out _, out double cx, out double cz, out _)) return double.NaN;
            int k0 = (int)Math.Round(cz / Spacing);
            for (int k = k0 - 1; k <= k0 + 1; k++) { var t = Of(k); if (t.Keep && Math.Abs(LineZ(k, cx) - cz) < 1) return At(t.Base, t.X0, cx); }
            return double.NaN;
        }

        /// Tests: whether river k is there, and where it starts and ends (x).
        public bool Kept(int k, out double xa, out double xb) { var t = Of(k); xa = t.XA; xb = t.XB; return t.Keep; }

        /// Tests: as Signed, kept rivers only (not for the land: it builds their tables from the land).
        public double SignedKept(double x, double z)
        {
            int k0 = (int)Math.Round(z / Spacing);
            double best = 1e9;
            for (int k = k0 - 1; k <= k0 + 1; k++)
            {
                double dz = z - LineZ(k, x);
                if (Math.Abs(dz) < Math.Abs(best) && Of(k).Keep) best = dz;
            }
            return Math.Abs(best) > 0.3 * Spacing ? 1e9 : best;
        }

        /// A signed distance-like value to the nearest kept river's line (m, positive north), for what follows the old
        /// line noise's zero (Water.Line): huge where none is near.
        public double Signed(double x, double z)
        {
            // (geometry only, kept or not: the land asks this (short hills keep off river lines) while a river's table is
            // being built from the land; and no sign flip half way between two rivers)
            int k0 = (int)Math.Round(z / Spacing);
            double best = 1e9;
            for (int k = k0 - 1; k <= k0 + 1; k++)
            {
                double dz = z - LineZ(k, x);
                if (Math.Abs(dz) < Math.Abs(best)) best = dz;
            }
            return Math.Abs(best) > 0.3 * Spacing ? 1e9 : best;
        }
    }
}
