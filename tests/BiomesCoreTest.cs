using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Biomes.Core;

// The Biomes world off-game (mods/Biomes/Core): the same numbers on every run and machine, regions of the planned size,
// no jumps in the ground, a drivable main road that never runs into a wall. Off-game the main road is the straight line
// x = 0 and "today's hills" use the core's own approximation of the game's noise. `--print` lists the measured values.
static class BiomesCoreTest
{
    static int fails;
    static bool print;
    static void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) fails++; }
    static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    static readonly int[] Seeds = { 12345, 1, 777, 424242, -98765 };

    // Heights at fixed points of seed 12345, to the last bit: a change here changes every Biomes world already started
    // (and two machines that disagree would see different land). Update them only on purpose, with a note in the commit.
    static readonly (double x, double z, string h)[] Pinned =
    {
        (0, 0, "48.15645505018264"), (300, 9000, "34.91254865638099"), (300, 38250, "53.54208762485486"), (1200, 92000, "83.5548799117711"), (300, 95000, "38.204233132670865"),
        (-4500, 14500, "567.009229024584"), (300, 363500, "63.50832625569579"), (8000, -250000, "412.91346067752477"), (-20000, 651250, "16.05429186902635"),
    };

    static string RiverContinuity(World w, double km, double xr)
    {
        const double C = 25;
        int nx = (int)(2 * xr / C), nz = (int)(km * 1000 / C);
        var cell = new byte[nx * nz];   // 0 none, 1 wet, 2 dry
        var near = new bool[nx * nz];
        var prev = new double[nx + 1]; var cur = new double[nx + 1];
        for (int i = 0; i <= nx; i++) prev[i] = w.Waters.LineValue(-xr + i * C, 0);
        long wetCross = 0, dryCross = 0;
        for (int j = 0; j < nz; j++)
        {
            double z1 = (j + 1) * C;
            for (int i = 0; i <= nx; i++) cur[i] = w.Waters.LineValue(-xr + i * C, z1);
            for (int i = 0; i < nx; i++)
            {
                double a = prev[i], b = prev[i + 1], c2 = cur[i], d = cur[i + 1];
                bool pos = a > 0 || b > 0 || c2 > 0 || d > 0, neg = a < 0 || b < 0 || c2 < 0 || d < 0;
                if (!(pos && neg)) continue;
                double x = -xr + (i + 0.5) * C, z = j * C + 0.5 * C;
                // the line point nearest the cell's middle
                double n = w.Waters.LineValue(x, z), gx = (w.Waters.LineValue(x + 2, z) - n) / 2, gz = (w.Waters.LineValue(x, z + 2) - n) / 2, gg = gx * gx + gz * gz;
                double px = gg > 1e-18 ? x - n * gx / gg : x, pz = gg > 1e-18 ? z - n * gz / gg : z;
                bool wet = !double.IsNaN(w.WaterLevel(px, pz));
                int k = j * nx + i; cell[k] = wet ? (byte)1 : (byte)2;
                double rd = w.RoadDistance(px, pz);
                near[k] = rd < 700;
                if (rd < 15) { if (wet) wetCross++; else dryCross++; }
            }
            var t = prev; prev = cur; cur = t;
        }
        // components (8 neighbours) of wet cells and of dry cells
        var comp = new int[nx * nz]; int nWet = 0, nDry = 0; var stack = new Stack<int>();
        var dryTouch = new List<HashSet<int>>(); var dryLen = new List<int>(); var dryNear = new List<bool>();
        long wetCells = 0, dryCells = 0, wetNear = 0, dryNearCells = 0;
        for (int k0 = 0; k0 < cell.Length; k0++)
        {
            if (cell[k0] == 0) continue;
            if (cell[k0] == 1) { wetCells++; if (near[k0]) wetNear++; } else { dryCells++; if (near[k0]) dryNearCells++; }
            if (comp[k0] != 0 || cell[k0] != 1) continue;
            nWet++; comp[k0] = nWet; stack.Push(k0);
            while (stack.Count > 0)
            {
                int k = stack.Pop(), ci = k % nx, cj = k / nx;
                for (int dj = -1; dj <= 1; dj++) for (int di = -1; di <= 1; di++)
                {
                    int ii = ci + di, jj = cj + dj; if (ii < 0 || jj < 0 || ii >= nx || jj >= nz) continue;
                    int q = jj * nx + ii; if (cell[q] == 1 && comp[q] == 0) { comp[q] = nWet; stack.Push(q); }
                }
            }
        }
        for (int k0 = 0; k0 < cell.Length; k0++)
        {
            if (cell[k0] != 2 || comp[k0] != 0) continue;
            nDry++; comp[k0] = -nDry; var touch = new HashSet<int>(); int len = 0; bool nr = false; stack.Push(k0);
            while (stack.Count > 0)
            {
                int k = stack.Pop(), ci = k % nx, cj = k / nx; len++; nr |= near[k];
                for (int dj = -1; dj <= 1; dj++) for (int di = -1; di <= 1; di++)
                {
                    int ii = ci + di, jj = cj + dj; if (ii < 0 || jj < 0 || ii >= nx || jj >= nz) continue;
                    int q = jj * nx + ii;
                    if (cell[q] == 2 && comp[q] == 0) { comp[q] = -nDry; stack.Push(q); }
                    else if (cell[q] == 1) touch.Add(comp[q]);
                }
            }
            dryTouch.Add(touch); dryLen.Add(len); dryNear.Add(nr);
        }
        int breaks = 0, ends = 0, breaksNear = 0; long breakCells = 0;
        var isBreak = new bool[nDry + 1];
        for (int d = 0; d < nDry; d++)
        {
            if (dryTouch[d].Count >= 2) { breaks++; breakCells += dryLen[d]; if (dryNear[d]) breaksNear++; isBreak[d + 1] = true; }
            else if (dryTouch[d].Count == 1) ends++;
        }
        // why the cells of breaks are dry: the factor that is lowest (under 0.5), else "water level" (strong, but no water)
        var why = new Dictionary<string, int>();
        for (int k = 0; k < cell.Length; k++)
        {
            if (cell[k] != 2 || !isBreak[-comp[k]]) continue;
            double x = -xr + (k % nx + 0.5) * C, z = (k / nx) * C + 0.5 * C;
            var f = w.Waters.RiverFactors(x, z);
            var list = new (string, double)[] { ("room", f.room), ("present", f.present), ("grade", f.grade), ("along road", f.across), ("slope", f.slope) };
            string r = "no water (level/ground)"; double lo = 0.5;
            foreach (var (nm, v) in list) if (v < lo) { lo = v; r = nm; }
            if (r == "room") { var bw = w.Regions.Weights(x, z); r = "room (" + bw.Own + ")"; }
            why[r] = why.TryGetValue(r, out int c0) ? c0 + 1 : 1;
        }
        Console.WriteLine("break cells by cause: " + string.Join(", ", why.OrderByDescending(p => p.Value).Select(p => p.Key + " " + p.Value)));
        double riverKm = wetCells * C / 1000.0;
        return $"river {F(Math.Round(riverKm))} km in {nWet} pieces; breaks {breaks} ({F(Math.Round(breakCells * C / 1000.0, 1))} km dry, {breaksNear} within 700 m of the road), ends {ends}; per 100 km of river: {F(Math.Round(breaks * 100 / Math.Max(1, riverKm), 1))} breaks, {F(Math.Round(ends * 100 / Math.Max(1, riverKm), 1))} ends; near the road (700 m) dry {F(Math.Round(dryNearCells * 100.0 / Math.Max(1, wetNear + dryNearCells), 1))} % of the line; road crossings with water {wetCross} cells, dry {dryCross} cells";
    }

    static int Main(string[] args)
    {
        print = args.Contains("--print");
        if (Environment.GetEnvironmentVariable("MORAINE") is string mo) Landforms.MoraineHeight = double.Parse(mo, CultureInfo.InvariantCulture);
        foreach (var (ev, set) in new (string, Action<double>)[] { ("VMEANDER", v => Landforms.MeanderShort = v), ("VMWAVE", v => Landforms.MeanderShortWave = v), ("VHALF", v => Landforms.ValleyHalfMin = v), ("VHALFR", v => Landforms.ValleyHalfRange = v), ("VMOUND", v => Landforms.MoundHeight = v), ("VALONG", v => Landforms.AlongHeight = v), ("FLOORCOST", v => Router.FloorCost = v), ("FLOORB0", v => Router.FloorBand0 = v), ("FLOORB1", v => Router.FloorBand1 = v), ("PCLIMB", v => Router.ClimbCost = v), ("PULLREACH", v => Router.PeaksPullReach = (int)v), ("PLANROUGH", v => Router.PlanRough = v), ("RCLIMB", v => Router.RoughClimbCost = v), ("RSMOOTH", v => Router.RoughSmooth = v), ("RMAXG", v => Router.RoughMaxGrade = v), ("RSLOPE", v => World.RoughRoadSlope = v), ("PLANMOUNT", v => Router.PlanMountains = v), ("PLANOTHER", v => Router.PlanOther = v > 0), ("PLANCANYON", v => Router.PlanCanyon = v > 0), ("FOLLOWDOTS", v => World.FollowDotLine = v > 0), ("CANYONROAD", v => Landforms.CanyonRoad = (Landforms.CanyonRoads)(int)v), ("RIMNARROW", v => Landforms.RimNarrow = v), ("DYNAMIC", v => Landforms.Dynamic = (Landforms.DynamicRoads)(int)v), ("DYNBIAS", v => Landforms.DynamicBias = v), ("TERRACE", v => Water.TerraceStep = v), ("BANKLEAD", v => Water.BankLead = v), ("SLOPEFULL", v => Water.SlopeFull = v), ("SLOPEDRY", v => Water.SlopeDry = v), ("FADELO", v => Water.FadeLo = v), ("PRESLO", v => Water.PresentLo = v), ("PRESHI", v => Water.PresentHi = v), ("NOHILLRIV", v => Water.NoHillRivers = v > 0), ("RIVSWAMP", v => Water.RiversInSwamps = v > 0), ("TILTFADE", v => Water.TiltFade = v > 0), ("FAINTROAD", v => Water.FaintRoad = v), ("RIVNET", v => Water.Kind = v > 0 ? Water.RiverKinds.Network : Water.RiverKinds.Classic), ("LONGDROP", v => Water.LongDrop = v), ("LONGFULL", v => Water.LongFull = v), ("LONGDRY", v => Water.LongDry = v), ("RIVERS", v => Water.Use((Water.RiverStyles)(int)v)), ("NETSPACING", v => RiverNet.Spacing = v), ("NETCUT", v => RiverNet.MaxCut = v), ("NETROADCUT", v => RiverNet.RoadCut = v), ("RIVDRY", v => Water.RiversInDryLand = v > 0), ("GRADEFULL", v => Water.GradeFull = v), ("GRADEDRY", v => Water.GradeDry = v), ("NOISEWAVE", v => Landforms.NoiseWave = v), ("WANDER", v => Landforms.Wander = v), ("WANDERWAVE", v => Landforms.WanderWave = v), ("RIMCLEAR", v => Landforms.RimClear = v), ("RIMREACH", v => Landforms.RimReach = v), ("RIMA0", v => Landforms.RimAcross0 = v), ("RIMA1", v => Landforms.RimAcross1 = v), ("CANYONG", v => Router.CanyonMaxGrade = v), ("MCLIMB", v => Router.MountClimbCost = v), ("MSMOOTH", v => Router.MountSmooth = v), ("RMOST", v => Router.RoughMost = v), ("MESACLEAR", v => Landforms.MesaClear = v), ("MESARAMP", v => Landforms.MesaClearRamp = v), ("BADROUGH", v => Landforms.BadlandsRoadRough = v) })
            if (Environment.GetEnvironmentVariable(ev) is string evs) set(double.Parse(evs, CultureInfo.InvariantCulture));
        if (Environment.GetEnvironmentVariable("SLOPEDRY") is string sd) Water.SlopeDry = double.Parse(sd, CultureInfo.InvariantCulture);
        if (Environment.GetEnvironmentVariable("SLOPEFULL") is string sf) Water.SlopeFull = double.Parse(sf, CultureInfo.InvariantCulture);
        if (Environment.GetEnvironmentVariable("QUIETRIVER") is string qr) Water.ShortQuietRiver = double.Parse(qr, CultureInfo.InvariantCulture);
        if (Environment.GetEnvironmentVariable("QUIETCREEK") is string qc) Water.ShortQuietCreek = double.Parse(qc, CultureInfo.InvariantCulture);
        if (Environment.GetEnvironmentVariable("ALONGREACH") is string ar) Water.AlongReach = double.Parse(ar, CultureInfo.InvariantCulture);
        if (Environment.GetEnvironmentVariable("SHORTRELIEF") is string sr) Landforms.ShortRelief = double.Parse(sr, CultureInfo.InvariantCulture);
        if (Environment.GetEnvironmentVariable("SHORTWAVE") is string sw2) Landforms.ShortWave = double.Parse(sw2, CultureInfo.InvariantCulture);
        if (Environment.GetEnvironmentVariable("PLANFOREST") is string pf) Router.PlanForests = double.Parse(pf, CultureInfo.InvariantCulture);
        if (Environment.GetEnvironmentVariable("FCLIMB") is string fc) Router.ForestClimbCost = double.Parse(fc, CultureInfo.InvariantCulture);
        if (Environment.GetEnvironmentVariable("FOOTPEAKS") is string fp) Router.FootPeaks = double.Parse(fp, CultureInfo.InvariantCulture);
        if (Environment.GetEnvironmentVariable("FMARGIN") is string fm) Router.ForestMargin = double.Parse(fm, CultureInfo.InvariantCulture);
        if (Environment.GetEnvironmentVariable("FSMOOTH") is string fsm) Router.ForestSmooth = double.Parse(fsm, CultureInfo.InvariantCulture);
        if (Environment.GetEnvironmentVariable("ROADSPAN") is string rspan) World.RoadSpan = double.Parse(rspan, CultureInfo.InvariantCulture);
        int mi = Array.IndexOf(args, "--peakmap");
        if (mi >= 0)
        {
            // debug: the Extreme Peaks' height (no road valley) on a grid, as a raw file of floats (n n, x0 z0 size)
            var mw = new World(12345); int n = int.Parse(args[mi + 1]);
            mw.Forms.DotLine = z => (0.0, Math.Abs(z - Math.Round(z / 3000) * 3000));
            if (args.Contains("--nocirques")) Landforms.CirqueDepth = 0;
            double x0 = double.Parse(args[mi + 2], System.Globalization.CultureInfo.InvariantCulture), z0 = double.Parse(args[mi + 3], System.Globalization.CultureInfo.InvariantCulture), size = double.Parse(args[mi + 4], System.Globalization.CultureInfo.InvariantCulture);
            using var fs = new System.IO.BinaryWriter(System.IO.File.Create(args[mi + 5]));
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                    fs.Write((float)(args.Contains("--natural") ? mw.NaturalHeight(x0 + i * size / n, z0 + j * size / n) : mw.Forms.PeaksFloor(x0 + i * size / n, z0 + j * size / n) + mw.Forms.PeaksRise(x0 + i * size / n, z0 + j * size / n)));
            return 0;
        }
        int rs = Array.IndexOf(args, "--riverspots");
        if (rs >= 0)
        {
            // debug: river middle points within 400 m of the road (x = 0), one per 3 km, with their biome and width
            var rw = new World(int.Parse(args[rs + 1])); double last = double.MinValue; int found = 0;
            for (double z = 2000; z < 400000 && found < 12; z += 40)
                for (double x = -400; x <= 400; x += 20)
                {
                    var b = rw.Regions.Weights(x, z);
                    rw.Waters.River(x, z, b, out double d, out double hw, out _, out double st, out double cx, out double cz);
                    if (st < 0.5 || d > 3 || z - last < 3000) continue;
                    Console.WriteLine($"river {F(Math.Round(cx))} {F(Math.Round(cz))} hw {F(Math.Round(hw))} {b.Own} level {F(Math.Round(rw.WaterLevel(cx, cz), 1))}");
                    last = z; found++; break;
                }
            return 0;
        }
        if (args.Contains("--heightcost"))
        {
            // debug: one height's cost (us) over 3 x 3 km beside the road, wet places included
            var cw = new World(12345); double sink = 0; int n = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (double zc in new[] { 2000.0, 48000, 96000, 121000, -70000 })
                for (double z = zc; z < zc + 3000; z += 37)
                    for (double x = -1500; x < 1500; x += 37) { sink += cw.Height(x, z); n++; }
            Console.WriteLine($"height {F(sw.Elapsed.TotalMilliseconds * 1000 / n)} us over {n} points ({sink != 0})");
            return 0;
        }
        if (args.Contains("--costs"))
        {
            // debug: what one height costs in the peaks and elsewhere (us), and the main road's dots per chunk
            var cw = new World(12345);
            var sw = System.Diagnostics.Stopwatch.StartNew(); double sink = 0; int n = 20000;
            for (int i = 0; i < n; i++) sink += cw.Forms.PeaksRise(5000 + i * 1.7, 346000 + i * 0.9);
            double rise = sw.Elapsed.TotalMilliseconds * 1000 / n; sw.Restart();
            for (int i = 0; i < n; i++) sink += cw.Height(5000 + i * 1.7, 346000 + i * 0.9);
            double h = sw.Elapsed.TotalMilliseconds * 1000 / n; sw.Restart();
            for (int i = 0; i < n; i++) sink += cw.Landform(5000 + i * 1.7, 346000 + i * 0.9, cw.Regions.Weights(5000 + i * 1.7, 346000 + i * 0.9), 1e9);
            double lf = sw.Elapsed.TotalMilliseconds * 1000 / n;
            Console.WriteLine($"peaks rise {F(rise)} us, height {F(h)} us, landform (no road) {F(lf)} us ({sink > 0})");
            return 0;
        }
        if (args.Contains("--valley"))
        {
            var vw = new World(12345);
            for (double z = 333000; z <= 363000; z += 3000)
            {
                double best = double.MaxValue, bx = 0;
                for (double x = -4000; x <= 4000; x += 50) { double d = vw.Forms.ValleyDistance(x, z); if (d < best) { best = d; bx = x; } }
                Console.WriteLine($"z {F(z / 1000)} km: valley centre x {F(bx)}, biome {vw.Regions.Weights(0, z).Own}, EP weight at x=-8 km {F(vw.Regions.Weights(-8000, z).Of(Biome.ExtremePeaks))}");
            }
            return 0;
        }
        int rdi = Array.IndexOf(args, "--roadat");
        if (rdi >= 0)
        {
            // debug: the main road's height and biome mix along z (seed, z)
            var dw = new World(int.Parse(args[rdi + 1])); double dz0 = double.Parse(args[rdi + 2], System.Globalization.CultureInfo.InvariantCulture);
            for (double dz = dz0 - 600; dz <= dz0 + 600; dz += 100)
            {
                var bw = dw.Regions.Weights(0, dz); var mix = new List<string>();
                for (int i = 0; i < bw.Count; i++) mix.Add(bw.Get(i) + " " + F(Math.Round(bw.Weight(i), 3)));
                Console.WriteLine($"z {F(dz / 1000)} km: road {F(Math.Round(dw.RoadHeight(0, dz), 1))}, land {F(Math.Round(dw.Landform(0, dz, bw, 0), 1))} [{string.Join(", ", mix)}]");
            }
            return 0;
        }
        int coli = Array.IndexOf(args, "--cols");
        if (coli >= 0)
        {
            var cw = new World(int.Parse(args[coli + 1]));
            var vals = new List<double>();
            for (double z = -600000; z <= 600000; z += 500) vals.Add(cw.Forms.ColNoise(z));
            vals.Sort();
            Console.WriteLine($"col noise p50 {F(vals[vals.Count / 2])} p90 {F(vals[vals.Count * 9 / 10])} p95 {F(vals[vals.Count * 95 / 100])} p98 {F(vals[vals.Count * 98 / 100])}");
            for (double z = -600000; z <= 600000; z += 500)
                if (cw.Forms.ValleyCol(z) > 100 && cw.Regions.Weights(0, z).Of(Biome.ExtremePeaks) > 0.5) Console.WriteLine($"col {F(cw.Forms.ValleyCol(z))} m at {F(z / 1000)} km");
            return 0;
        }
        int rti = Array.IndexOf(args, "--route");
        if (rti >= 0)
        {
            // debug: plan links of `len` m from (x0, z0) north for `count` links; their stats, and the points and the land
            // around them to files (route.txt: x z y per point, links split by blank lines)
            var rw = new World(int.Parse(args[rti + 1]));
            rw.Forms.DotLine = z => (0.0, Math.Abs(z - Math.Round(z / 3000) * 3000));   // test dots every 3 km on x = 0
            double x0 = double.Parse(args[rti + 2], System.Globalization.CultureInfo.InvariantCulture), z0 = double.Parse(args[rti + 3], System.Globalization.CultureInfo.InvariantCulture);
            double llen = double.Parse(args[rti + 4], System.Globalization.CultureInfo.InvariantCulture); int count = int.Parse(args[rti + 5]);
            using var o = new System.IO.StreamWriter(args[rti + 6]);
            for (int k = 0; k < count; k++)
            {
                double az = z0 + k * llen, bz = az + llen;
                double ay = rw.NaturalHeight(x0, az), by = rw.NaturalHeight(x0, bz);
                var swr = System.Diagnostics.Stopwatch.StartNew();
                var plan = rw.Routes.Plan(x0, az, ay, x0, bz, by);
                double ms = swr.Elapsed.TotalMilliseconds;
                if (plan == null) { Console.WriteLine($"link {k}: not planned ({F(ms)} ms)"); continue; }
                Console.WriteLine($"link {k}: {plan.Count} points, detour {F(plan.Detour * 100)} %, steepest {F(plan.MaxGrade * 100)} %, climb {F(plan.Climb)} m, {F(ms)} ms");
                for (int i = 0; i < plan.Count; i++) o.WriteLine($"{F(plan.X[i])} {F(plan.Z[i])} {F(plan.Y[i])}");
                o.WriteLine();
            }
            return 0;
        }
        if (args.Contains("--peakstats"))
        {
            // debug: the Extreme Peaks' height over their floor on a 200 m grid over 60 x 60 km, and the steepest slope
            var pw = new World(12345); var hs = new List<double>(); double steep = 0;
            for (double px = 0; px < 60000; px += 200)
                for (double pz = 300000; pz < 360000; pz += 200)
                {
                    double h = pw.Forms.PeaksRise(px, pz); hs.Add(h);
                    double s1 = Math.Abs(pw.Forms.PeaksRise(px + 50, pz) - h) / 50; if (s1 > steep) steep = s1;
                }
            hs.Sort();
            Console.WriteLine($"rise: p10 {F(hs[hs.Count / 10])} p50 {F(hs[hs.Count / 2])} p90 {F(hs[hs.Count * 9 / 10])} p99 {F(hs[hs.Count * 99 / 100])} max {F(hs[hs.Count - 1])}; steepest over 50 m {F(steep)}; share over 1500 m {F(hs.Count(v => v > 1500) / (double)hs.Count)}");
            return 0;
        }
        int ri = Array.IndexOf(args, "--crossat");
        if (ri >= 0)
        {
            // debug: crossroads road heights and the biome mix around a point (seed, x, z)
            var cw = new World(int.Parse(args[ri + 1])) { Crossroads = true };
            double cx0 = double.Parse(args[ri + 2], System.Globalization.CultureInfo.InvariantCulture), cz0 = double.Parse(args[ri + 3], System.Globalization.CultureInfo.InvariantCulture);
            for (double d = -400; d <= 400; d += 100)
            {
                var bw = cw.Regions.Weights(cx0 + d, cz0);
                var mix = new List<string>();
                for (int i = 0; i < bw.Count; i++) mix.Add(bw.Get(i) + " " + F(bw.Weight(i)));
                Console.WriteLine($"x {F(cx0 + d)}: road {F(cw.RoadHeight(cx0 + d, cz0))}  [{string.Join(", ", mix)}]");
            }
            return 0;
        }
        int di = Array.IndexOf(args, "--fordat");
        if (di >= 0)
        {
            // debug: a ford sample's numbers (seed, z)
            var dw = new World(int.Parse(args[di + 1])); double dz = double.Parse(args[di + 2], System.Globalization.CultureInfo.InvariantCulture);
            var dbw = dw.Regions.Weights(0, dz);
            dw.Waters.Creek(0, dz, dbw, out double kd, out double khw, out _, out double kst, out double cx, out double cz);
            Console.WriteLine($"kd {kd} khw {khw} span {Water.FordDipHalf} kst {kst} c ({cx},{cz}) fness {dw.Waters.Fordness(cx, cz)} level {dw.WaterLevel(0, dz)} plain {dw.RoadSurfacePlain(0, dz)} centre {dw.RoadSurfacePlain(cx, cz)} dip {dw.Waters.FordDipAt(0, dz)} surface {dw.RoadSurface(0, dz)} creekLevel {dw.Waters.CreekLevel(cx, cz, 0)} river {dw.Waters.RiverHere(0, dz)}");
            return 0;
        }
        int hp = Array.IndexOf(args, "--parts");
        if (hp >= 0)
        {
            // debug: the land's parts along x (seed z0 z1 step x...): weights, each biome's landform, the natural height
            bool gd = args[hp + 1] == "game";
            var pw = new World(gd ? 12345 : int.Parse(args[hp + 1])); var ci = System.Globalization.CultureInfo.InvariantCulture;
            var pl = DotLineOf(gd ? GameDots12345 : null);
            pw.Forms.DotLine = pl; pw.Forms.DotLink = DotLinkOf(gd ? GameDots12345 : null);
            pw.Regions.BandDistance = (xx, zz) => Math.Abs(xx - pl(zz).Item1);
            double pz0 = double.Parse(args[hp + 2], ci), pz1 = double.Parse(args[hp + 3], ci), pst = double.Parse(args[hp + 4], ci);
            var xs = args.Skip(hp + 5).Where(a => !a.StartsWith("--")).Select(a => double.Parse(a, ci)).ToArray();
            for (double zz = pz0; zz <= pz1; zz += pst)
                foreach (var xx in xs)
                {
                    var bw = pw.Regions.Weights(xx, zz);
                    var parts = string.Join(" ", Enumerable.Range(0, bw.Count).Select(i => $"{bw.Get(i)}:{F(Math.Round(bw.Weight(i), 2))}={F(Math.Round(pw.Forms.Landform(bw.Get(i), xx, zz, 1e9)))}/{F(Math.Round(pw.Forms.Landform(bw.Get(i), xx, zz, Math.Abs(xx))))}"));
                    Console.WriteLine($"z {F(zz)} x {F(xx)}: centre {F(Math.Round(pw.Forms.ValleyCentre(zz)))} belt {F(Math.Round(pw.BeltShare(zz), 3))} nat {F(Math.Round(pw.NaturalHeight(xx, zz), 1))} roadlayer {F(Math.Round(pw.RoadHeightPlain(xx, zz), 1))}  {parts}");
                }
            return 0;
        }
        int cl = Array.IndexOf(args, "--walls");
        if (cl >= 0)
        {
            // debug: per planned link, the land along the valley's centre: its rise and steepest 100 m
            var cw = new World(int.Parse(args[cl + 1]));
            cw.Forms.DotLine = zz => (0.0, Math.Abs(zz - Math.Round(zz / 3000) * 3000)); cw.Forms.DotLink = DotLinkOf(null);
            cw.Regions.BandDistance = (xx, zz) => Math.Abs(xx);
            for (double z = -600000; z < 600000; z += 3000)
            {
                if (!cw.Routes.Wants(0, z, 0, z + 3000)) continue;
                double lo = 1e9, hi = -1e9, steepest = 0, st = 0; double prev = double.NaN;
                for (double zz = z; zz <= z + 3000; zz += 20)
                {
                    double c = cw.Forms.ValleyCentre(zz), h = cw.NaturalHeight(c, zz);
                    lo = Math.Min(lo, h); hi = Math.Max(hi, h); st = Math.Max(st, cw.Forms.SteepAt(zz));
                    double c5 = cw.Forms.ValleyCentre(zz + 100), h5 = cw.NaturalHeight(c5, zz + 100);
                    steepest = Math.Max(steepest, Math.Abs(h5 - h) / 100);
                }
                if (hi - lo > 60) Console.WriteLine($"link {F(z / 1000)} km: rise {F(Math.Round(hi - lo))} m, steepest 100 m {F(Math.Round(steepest * 100, 1))} %, steep col {F(Math.Round(st, 2))}");
            }
            return 0;
        }
        if (args.Contains("--kinds")) { foreach (int seed in Seeds) RoadKindChecks(seed); Console.WriteLine(fails == 0 ? "all passed" : fails + " failed"); return fails == 0 ? 0 : 1; }
        if (Environment.GetEnvironmentVariable("ROADSPAN") is string rsp) World.RoadSpan = double.Parse(rsp, System.Globalization.CultureInfo.InvariantCulture);
        if (Environment.GetEnvironmentVariable("RELIEF") is string rel) Landforms.ReliefScale = double.Parse(rel, System.Globalization.CultureInfo.InvariantCulture);
        int bk = Array.IndexOf(args, "--breakat");
        if (bk >= 0)
        {
            // debug: the parts of the ground along a short line through a point (seed x z), every 5 mm over 10 cm
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var bw0 = new World(int.Parse(args[bk + 1])); double bx = double.Parse(args[bk + 2], ci), bz = double.Parse(args[bk + 3], ci);
            for (int i = -10; i <= 10; i++)
            {
                foreach (var (ax, az) in new[] { (1.0, 0.0), (0.0, 1.0) })
                {
                    double x = bx + ax * 0.005 * i, z = bz + az * 0.005 * i;
                    var w = bw0.Regions.Weights(x, z);
                    double land = bw0.Landform(x, z, w), lnd = bw0.Land(x, z, w), h = bw0.Height(x, z), wl = bw0.WaterLevel(x, z);
                    Console.WriteLine($"{(ax > 0 ? "x" : "z")} {i}: height {F(Math.Round(h, 4))} land {F(Math.Round(lnd, 4))} landform {F(Math.Round(land, 4))} water {F(Math.Round(wl, 3))} road dist {F(Math.Round(bw0.RoadDistance(x, z), 3))} {string.Join(" ", Enumerable.Range(0, w.Count).Select(k => w.Get(k) + ":" + F(Math.Round(w.Weight(k), 5))))}");
                }
            }
            return 0;
        }
        int wo = Array.IndexOf(args, "--water");
        if (wo >= 0) { print = true; WaterChecks(int.Parse(args[wo + 1]), new World(int.Parse(args[wo + 1]))); Console.WriteLine(fails == 0 ? "all passed" : fails + " failed"); return fails == 0 ? 0 : 1; }
        int chi = Array.IndexOf(args, "--character");
        if (chi >= 0)
        {
            // debug: the road's character (Landforms.Dynamic) along x = 0, 0-600 km every 250 m: share of each class
            // (flat, rolling, crests, hilly), how many class changes and their stretches, where the short hills can be
            var cw = new World(int.Parse(args[chi + 1]));
            int[] n = new int[4]; int changes = 0, last = -1; double since = 0; var lens = new List<double>(); int green = 0;
            for (double z = 0; z < 600000; z += 250)
            {
                var bw = cw.Regions.Weights(0, z);
                if (Landforms.ShortShare(bw) < 0.3) { continue; }   // no short hills here (dry land, swamp, peaks)
                green++;
                int k = (int)Math.Round(cw.Forms.CharacterValue(0, z) * 3);
                n[k]++;
                if (k != last) { if (last >= 0) { changes++; lens.Add(z - since); } since = z; last = k; }
            }
            lens.Sort();
            // the road layer's climb per km in each class (up and down, every 50 m), where that class holds for 500 m
            double[] climb = new double[4], km = new double[4];
            double prevY = double.NaN; int prevK = -1;
            for (double z = 0; z < 300000; z += 50)
            {
                double y = cw.RoadHeightPlain(0, z);
                int k = (int)Math.Round(cw.Forms.CharacterValue(0, z) * 3);
                if (!double.IsNaN(prevY) && k == prevK && Landforms.ShortShare(cw.Regions.Weights(0, z)) >= 0.3) { climb[k] += Math.Abs(y - prevY); km[k] += 0.05; }
                prevY = y; prevK = k;
            }
            Console.WriteLine($"  climb m/km: flat {F(climb[0] / Math.Max(0.01, km[0]))} ({F(km[0])} km), rolling {F(climb[1] / Math.Max(0.01, km[1]))} ({F(km[1])} km), crests {F(climb[2] / Math.Max(0.01, km[2]))} ({F(km[2])} km), hilly {F(climb[3] / Math.Max(0.01, km[3]))} ({F(km[3])} km)");
            Console.WriteLine($"  seed {args[chi + 1]} mode {Landforms.Dynamic} bias {Landforms.DynamicBias}: green {F(green * 0.25)} km: flat {n[0] * 100 / Math.Max(1, green)} %, rolling {n[1] * 100 / Math.Max(1, green)} %, crests {n[2] * 100 / Math.Max(1, green)} %, hilly {n[3] * 100 / Math.Max(1, green)} %; changes {changes}, stretch median {F(lens.Count > 0 ? lens[lens.Count / 2] / 1000 : 0)} km");
            return 0;
        }
        int rp = Array.IndexOf(args, "--roadprof");
        if (rp >= 0)
        {
            // debug: the road along x = 0 (seed, z0, z1, step): surface, the layer before fords, the ford dip, creek inside
            var rw = new World(int.Parse(args[rp + 1])); double z0 = double.Parse(args[rp + 2], CultureInfo.InvariantCulture), z1 = double.Parse(args[rp + 3], CultureInfo.InvariantCulture), st = double.Parse(args[rp + 4], CultureInfo.InvariantCulture);
            double prev = double.NaN;
            for (double z = z0; z <= z1; z += st)
            {
                double y = rw.RoadSurface(0, z), plain = rw.RoadHeightPlain(0, z), dip = rw.Waters.FordDipAt(0, z), ci = rw.Waters.CreekInside(0, z);
                Console.WriteLine($"  z {z}: surface {F(y)} plain {F(plain)} dip {F(dip)} creek {F(ci)} land {F(rw.Land(0, z))} grade {(double.IsNaN(prev) ? "" : F((y - prev) / st * 100) + "%")} {rw.Regions.Weights(0, z)}");
                prev = y;
            }
            return 0;
        }
        int ac = Array.IndexOf(args, "--across");
        if (ac >= 0)
        {
            // debug: a cross-section of the road at z (seed, z): height, land, blend, canyon cuts every 4 m
            var aw = new World(int.Parse(args[ac + 1])); double az = double.Parse(args[ac + 2], CultureInfo.InvariantCulture);
            Console.WriteLine($"road {F(aw.RoadSurface(0, az))} blend {F(aw.CentreBlend(0, az))} {aw.Regions.Weights(0, az)}");
            for (double x = -80; x <= 80; x += 4)
            {
                aw.Forms.CanyonCuts(x, az, aw.RoadDistance(x, az), out double cm, out double cs);
                Console.WriteLine($"  x {x,4}: height {F(aw.Height(x, az))} land {F(aw.Land(x, az, aw.Regions.Weights(x, az)))} roadblend {F(aw.RoadBlend(x, az))} main {F(cm)} side {F(cs)}");
            }
            return 0;
        }
        int rr = Array.IndexOf(args, "--regions");
        if (rr >= 0) { print = true; RoadAndRegions(int.Parse(args[rr + 1])); RoadEdge(int.Parse(args[rr + 1]), new World(int.Parse(args[rr + 1]))); Console.WriteLine(fails == 0 ? "all passed" : fails + " failed"); return fails == 0 ? 0 : 1; }
        int rl = Array.IndexOf(args, "--riverlengths");
        if (rl >= 0)
        {
            // debug: how long rivers run wet near the road: from river points found every 2.5 km along z (within 3 km of
            // x = 0), walk the line both ways (Water.RiverWalk, 50 m steps, up to 6 km each way) and take the wet run
            var rw = new World(int.Parse(args[rl + 1])); var runs = new List<double>();
            for (double z = 0; z < 300000; z += 2500)
                for (double x = -3000; x <= 3000; x += 500)
                {
                    var f = rw.Waters.RiverFactors(x, z);
                    if (double.IsNaN(f.dist) || f.dist > 260 || f.room * f.present < 0.1) continue;
                    var lines = rw.Waters.RiverWalk(x, z, 6000, 50).Split('\n');
                    // the walk lists one way (-) then the other (+); each line ends "water <level|NaN>"
                    var back = new List<bool>(); var fwd = new List<bool>();
                    foreach (var ln in lines)
                    {
                        if (ln.Length == 0) continue;
                        bool wet = !ln.EndsWith("water NaN"); string first = ln.Split(' ')[0];
                        if (first.StartsWith("-")) back.Add(wet); else fwd.Add(wet);
                    }
                    if (fwd.Count == 0 || !fwd[0]) continue;
                    int a = 0; while (a < back.Count && back[a]) a++;
                    int b = 0; while (b < fwd.Count && fwd[b]) b++;
                    runs.Add((a + b) * 50.0);
                    break;
                }
            runs.Sort();
            int nr = runs.Count;
            if (nr > 0) Console.WriteLine($"wet river runs {nr}: shortest {F(runs[0])} m, 10 % {F(runs[nr / 10])}, median {F(runs[nr / 2])}, under 500 m {runs.Count(v => v < 500)}, under 1 km {runs.Count(v => v < 1000)}, 12 km+ (to the walk's end) {runs.Count(v => v >= 11900)}");
            return 0;
        }
        int dc = Array.IndexOf(args, "--dotcuts");
        if (dc >= 0)
        {
            // debug: at test dots (x = 0, every LinkM m) how far the land stands over the road layer (the dots' height):
            // a planned road must come down to it, in a cutting either side
            var dw = new World(int.Parse(args[dc + 1])); var diffs = new List<(double d, double z, Biome b)>();
            for (double z = -600000; z <= 600000; z += LinkM)
            {
                // (the land around the dot, over 40 m: what a road following the land would be at)
                double land = 0; for (int k = -2; k <= 2; k++) land += dw.CorridorHeight(0, z + 20 * k); land /= 5;
                diffs.Add((land - dw.RoadHeightPlain(0, z), z, dw.Regions.Weights(0, z).Own));
            }
            diffs.Sort((a, b) => a.d.CompareTo(b.d));
            int nn = diffs.Count; Console.WriteLine($"dots {nn}: land over the dot's road height: median {F(Math.Round(diffs[nn / 2].d, 1))} m, 90 % {F(Math.Round(diffs[nn * 9 / 10].d, 1))}, 99 % {F(Math.Round(diffs[nn * 99 / 100].d, 1))}, max {F(Math.Round(diffs[nn - 1].d, 1))}; over 8 m: {diffs.Count(q => q.d > 8)}, under -8 m: {diffs.Count(q => q.d < -8)}");
            foreach (var q in diffs.Skip(nn - 6)) Console.WriteLine($"  {F(Math.Round(q.d, 1))} m at {F(q.z / 1000)} km ({q.b})");
            return 0;
        }
        int ba = Array.IndexOf(args, "--biomesalong");
        if (ba >= 0)
        {
            // debug: the biome runs along x = 0 (seed, km0, km1): where to look for a biome in the game
            var bw0 = new World(int.Parse(args[ba + 1])); double k0 = double.Parse(args[ba + 2], CultureInfo.InvariantCulture), k1 = double.Parse(args[ba + 3], CultureInfo.InvariantCulture);
            Biome cur = Biome.Count; double st0 = k0 * 1000;
            for (double z = k0 * 1000; z <= k1 * 1000; z += 250)
            {
                var b = bw0.Regions.Weights(0, z).Own;
                if (b != cur) { if (cur != Biome.Count) Console.WriteLine($"{cur} {F(st0 / 1000)} km +{F((z - st0) / 1000)}"); cur = b; st0 = z; }
            }
            return 0;
        }
        if (args.Contains("--pins"))
        {
            // debug: the pinned heights as they are now, in the table's own form (to update it on purpose)
            var pw0 = new World(12345);
            Console.WriteLine(string.Join(", ", Pinned.Select(pp => $"({F(pp.x)}, {F(pp.z)}, \"{pw0.Height(pp.x, pp.z).ToString("R", CultureInfo.InvariantCulture)}\")")));
            return 0;
        }
        int rwk = Array.IndexOf(args, "--riverwalk");
        if (rwk >= 0)
        {
            // debug: a river's middle line from x/z, half m each way (Water.RiverWalk), with the biome mix at each point
            var ww0 = new World(int.Parse(args[rwk + 1]));
            double x0 = double.Parse(args[rwk + 2], CultureInfo.InvariantCulture), z0 = double.Parse(args[rwk + 3], CultureInfo.InvariantCulture);
            double half = args.Length > rwk + 4 ? double.Parse(args[rwk + 4], CultureInfo.InvariantCulture) : 600;
            Console.Write(ww0.Waters.RiverWalk(x0, z0, half, 50));
            return 0;
        }
        int rpc = Array.IndexOf(args, "--riverpieces");
        if (rpc >= 0)
        {
            // debug: river middle-line points (within 6 m, strength over 0.02) on a 25 m grid within 1.5 km of the road,
            // z 0..km: share with water, share of carved bed without water (the pink gaps seen from the air), and how
            // often the water starts or stops along x
            var pw = new World(int.Parse(args[rpc + 1])); double km = double.Parse(args[rpc + 2], CultureInfo.InvariantCulture);
            long line = 0, wet = 0, bed = 0;
            for (double z = 0; z < km * 1000; z += 25)
                for (double x = -1500; x <= 1500; x += 25)
                {
                    var bw = pw.Regions.Weights(x, z);
                    pw.Waters.River(x, z, bw, out double d, out double hw, out _, out double st);
                    if (st <= 0.02 || d > 6) continue;
                    line++;
                    if (!double.IsNaN(pw.WaterLevel(x, z))) wet++;
                    else if (Noise.SmoothStep(Water.FadeLo, Water.Wet, st) > 0.25) bed++;
                }
            Console.WriteLine($"line points {line}: water {F(Math.Round(wet * 100.0 / Math.Max(1, line), 1))} %, carved bed without water {F(Math.Round(bed * 100.0 / Math.Max(1, line), 1))} %");
            return 0;
        }
        int wgr = Array.IndexOf(args, "--wetgrid");
        if (wgr >= 0)
        {
            // debug: around x0/z0 (r m, every step m) where the ground gets the water's mud colour (Landscape: a water
            // level there and the ground under level + 0.4) and whether water stands over it: 'W' water over the ground,
            // 'm' mud colour, ground above the water (no water seen), '.' neither; then counts
            var gw2 = new World(int.Parse(args[wgr + 1]));
            double x0 = double.Parse(args[wgr + 2], CultureInfo.InvariantCulture), z0 = double.Parse(args[wgr + 3], CultureInfo.InvariantCulture);
            double r = double.Parse(args[wgr + 4], CultureInfo.InvariantCulture), step = double.Parse(args[wgr + 5], CultureInfo.InvariantCulture);
            int nw = 0, nm = 0;
            for (double z = z0 + r; z >= z0 - r; z -= step)
            {
                var sb = new System.Text.StringBuilder();
                for (double x = x0 - r; x <= x0 + r; x += step)
                {
                    double lv = gw2.WaterLevel(x, z), h = gw2.Height(x, z);
                    char ch = double.IsNaN(lv) || h >= lv + 0.4 ? '.' : h < lv - 0.02 ? 'W' : 'm';
                    if (ch == 'W') nw++; else if (ch == 'm') nm++;
                    sb.Append(ch);
                }
                Console.WriteLine(sb.ToString());
            }
            Console.WriteLine($"water {nw}, mud without water {nm}");
            return 0;
        }
        int rct = Array.IndexOf(args, "--rivercont");
        if (rct >= 0)
        {
            // river continuity: the river middle lines (zeros of Water.Line) traced on a 25 m grid, x within xr of 0,
            // z 0..km; each line cell wet (water at its line point) or dry. Wet cells joined (8 neighbours) are river
            // pieces; a dry stretch touching two or more pieces is a break, touching one an end (0: no river there).
            var cw = new World(int.Parse(args[rct + 1])); double km = double.Parse(args[rct + 2], CultureInfo.InvariantCulture);
            double xr = args.Length > rct + 3 ? double.Parse(args[rct + 3], CultureInfo.InvariantCulture) : 3000;
            Console.WriteLine(RiverContinuity(cw, km, xr));
            return 0;
        }
        int nwk = Array.IndexOf(args, "--netwalk");
        if (nwk >= 0)
        {
            // debug (rivers option A): network river k along x every step m: its line, whether kept, level, water
            Water.Kind = Water.RiverKinds.Network;
            var nw = new World(int.Parse(args[nwk + 1])); int k = int.Parse(args[nwk + 2]);
            double wstep = args.Length > nwk + 3 ? double.Parse(args[nwk + 3], CultureInfo.InvariantCulture) : 500;
            for (double x = -7000; x <= 7000; x += wstep)
            {
                double z = nw.Waters.Net.LineZ(k, x);
                bool f = nw.Waters.Net.Nearest(x, z, 300, out double d, out double hw, out double st, out double cx, out double cz, out double lv);
                Console.WriteLine($"x {F(x)} z {F(Math.Round(z))}: found {f} d {F(Math.Round(d, 1))} hw {F(Math.Round(hw, 1))} st {F(Math.Round(st, 2))} level {F(Math.Round(lv, 2))} water {F(Math.Round(nw.WaterLevel(x, z), 2))} ground {F(Math.Round(nw.Height(x, z), 2))} land {F(Math.Round(nw.Waters.Smooth(x, z), 2))}");
            }
            return 0;
        }
        int ncn = Array.IndexOf(args, "--netcont");
        if (ncn >= 0)
        {
            // rivers option A, exact: each kept network river along its own line every 25 m within 3 km of the road
            // (x), z 0..km: wet or dry, breaks (dry runs between wet), the road crossings (one bridge each)
            Water.Kind = Water.RiverKinds.Network;
            var nw = new World(int.Parse(args[ncn + 1])); double km = double.Parse(args[ncn + 2], CultureInfo.InvariantCulture);
            int k0 = (int)Math.Floor(-0.5 * RiverNet.Spacing / RiverNet.Spacing) - 1, k1 = (int)Math.Ceiling(km * 1000 / RiverNet.Spacing) + 1;
            int kept = 0, places = 0, breaks = 0, cross = 0, crossWet = 0; long wet = 0, dry = 0, nearDry = 0, near = 0;
            for (int k = k0; k <= k1; k++)
            {
                double zm = nw.Waters.Net.LineZ(k, 0); if (zm < 0 || zm > km * 1000) continue;
                places++;
                if (!nw.Waters.Net.Kept(k, out _, out _)) continue;
                kept++;
                bool seenWet = false, inDry = false;
                for (double x = -3000; x <= 3000; x += 25)
                {
                    double z = nw.Waters.Net.LineZ(k, x);
                    bool w = !double.IsNaN(nw.WaterLevel(x, z));
                    if (w) { wet++; if (inDry && seenWet) breaks++; seenWet = true; inDry = false; } else { dry++; inDry = true; }
                    if (Math.Abs(x) < 700) { near++; if (!w) nearDry++; }
                }
                cross++; if (!double.IsNaN(nw.WaterLevel(0, nw.Waters.Net.LineZ(k, 0)))) crossWet++;
            }
            double rkm = wet * 25 / 1000.0;
            Console.WriteLine($"network: {kept} of {places} river places kept; river {F(Math.Round(rkm))} km within 3 km of the road, dry {F(Math.Round(dry * 100.0 / Math.Max(1, wet + dry), 1))} %, breaks {breaks} ({F(Math.Round(breaks * 100 / Math.Max(1, rkm), 1))} per 100 km); near the road dry {F(Math.Round(nearDry * 100.0 / Math.Max(1, near), 1))} %; road crossings {cross} ({crossWet} with water) = {F(Math.Round(cross * 100 / km, 1))} per 100 km of road");
            return 0;
        }
        int rg = Array.IndexOf(args, "--rivergaps");
        if (rg >= 0)
        {
            // debug: river middle-line points (within 6 m of it, where room and presence allow a river) on a 25 m grid
            // beside the road (x = 0), z from 0 to km: how many are dry, and by which fade (under 0.2)
            var gw = new World(int.Parse(args[rg + 1])); double km = double.Parse(args[rg + 2], CultureInfo.InvariantCulture);
            int[] all = new int[2], dry = new int[2], bySlope = new int[2], byAcross = new int[2], byGrade = new int[2];
            int runs = 0, shortGaps = 0; 
            for (double z = 0; z < km * 1000; z += 25)
                for (double x = -3000; x <= 3000; x += 25)
                {
                    var f = gw.Waters.RiverFactors(x, z);
                    if (double.IsNaN(f.dist) || f.dist > 6 || f.room * f.present < 0.3) continue;
                    int near = Math.Abs(x) < 700 ? 0 : 1;
                    all[near]++;
                    double st = f.room * f.present * f.grade * f.across * f.slope;
                    if (st >= Water.Wet) continue;
                    dry[near]++;
                    if (f.slope < 0.2) bySlope[near]++;
                    if (f.across < 0.2) byAcross[near]++;
                    if (f.grade < 0.2) byGrade[near]++;
                }
            for (int k = 0; k < 2; k++)
                Console.WriteLine($"{(k == 0 ? "within 700 m of the road" : "farther out")}: line points {all[k]}, dry {F(Math.Round(dry[k] * 100.0 / Math.Max(1, all[k]), 1))} % (slope {F(Math.Round(bySlope[k] * 100.0 / Math.Max(1, all[k]), 1))} %, along the road {F(Math.Round(byAcross[k] * 100.0 / Math.Max(1, all[k]), 1))} %, road grade {F(Math.Round(byGrade[k] * 100.0 / Math.Max(1, all[k]), 1))} %)");
            return 0;
        }
        int wz = Array.IndexOf(args, "--roadwater");
        if (wz >= 0)
        {
            var ww = new World(int.Parse(args[wz + 1])); double z0 = double.Parse(args[wz + 2], CultureInfo.InvariantCulture);
            for (double z = z0 - 40; z <= z0 + 40; z += 5)
            {
                var b = ww.Regions.Weights(0, z);
                ww.Waters.River(0, z, b, out double d, out double hw, out _, out double st);
                ww.Waters.Creek(0, z, b, out double kd, out double khw, out _, out double kst, out double kcx, out double kcz);
                var lk = ww.Waters.LakeAt(0, z, out double ls);
                Console.WriteLine($"{F(z)}: water {F(Math.Round(ww.WaterLevel(0, z), 2))} surface {F(Math.Round(ww.RoadSurface(0, z), 2))} layer {F(Math.Round(ww.RoadHeight(0, z), 2))} river {F(Math.Round(st, 2))} {F(Math.Round(Math.Min(d, 999)))}/{F(Math.Round(hw))} creek {F(Math.Round(kst, 2))} {F(Math.Round(Math.Min(kd, 999)))}/{F(Math.Round(khw))} ford {F(Math.Round(kst > 0 ? ww.Waters.Fordness(kcx, kcz) : 0, 2))} lake {(lk != null ? F(Math.Round(ls, 2)) : "-")} {b.Own}");
            }
            return 0;
        }
        int wp = Array.IndexOf(args, "--waterat");
        if (wp >= 0)
        {
            var ww = new World(int.Parse(args[wp + 1])); double z = double.Parse(args[wp + 3], CultureInfo.InvariantCulture);
            double x0 = double.Parse(args[wp + 2], CultureInfo.InvariantCulture);
            for (double x = x0 - 60; x <= x0 + 60; x += 7.5)
            {
                var b = ww.Regions.Weights(x, z);
                ww.Waters.River(x, z, b, out double d, out double hw, out _, out double st, out double cx, out double cz);
                Console.WriteLine($"{F(x)}: water {F(Math.Round(ww.WaterLevel(x, z), 2))} ground {F(Math.Round(ww.Height(x, z), 2))} river {F(Math.Round(st, 2))} d {F(Math.Round(Math.Min(d, 999)))}/{F(Math.Round(hw))} centre {F(Math.Round(cx))},{F(Math.Round(cz))} level {F(Math.Round(st > 0 ? ww.Waters.RiverLevel(cx, cz, ww.RoadDistance(x, z)) : double.NaN, 2))} base {F(Math.Round(st > 0 ? ww.Waters.RiverBase(cx, cz) : double.NaN, 2))} road {F(Math.Round(ww.RoadDistance(x, z)))} layer {F(Math.Round(ww.RoadHeight(cx, cz), 2))}");
            }
            return 0;
        }
        int wa = Array.IndexOf(args, "--water");
        if (wa >= 0) { int ws = int.Parse(args[wa + 1]); WaterChecks(ws, new World(ws)); Console.WriteLine(fails == 0 ? "all passed" : fails + " failed"); return fails == 0 ? 0 : 1; }
        int gr = Array.IndexOf(args, "--grades");
        if (gr >= 0)
        {
            // debug: the main road's grade over 100 m along x = 0 (seed): the steepest, by biome, and how much is over 6/9/12 %
            var gw = new World(int.Parse(args[gr + 1]));
            var steep = new Dictionary<Biome, double>(); double n = 0, o6 = 0, o9 = 0, o12 = 0, rise = 0, prevH = double.NaN;
            for (double zz = -600000; zz < 600000; zz += 50)
            {
                double a = gw.RoadHeight(0, zz), b = gw.RoadHeight(0, zz + 100), g = Math.Abs(b - a) / 100;
                var own = gw.Regions.Weights(0, zz).Own;
                if (!steep.TryGetValue(own, out double cur) || g > cur) steep[own] = g;
                n++; if (g > 0.06) o6++; if (g > 0.09) o9++; if (g > 0.12) o12++;
                if (!double.IsNaN(prevH)) rise += Math.Abs(a - prevH); prevH = a;
            }
            Console.WriteLine($"over 6 % {F(Math.Round(o6 / n * 100, 1))} %, over 9 % {F(Math.Round(o9 / n * 100, 1))} %, over 12 % {F(Math.Round(o12 / n * 100, 2))} %; climbed+descended {F(Math.Round(rise / 1200))} m per km");
            foreach (var kv in steep.OrderByDescending(k => k.Value)) Console.WriteLine($"  {kv.Key}: steepest {F(Math.Round(kv.Value * 100, 1))} %");
            return 0;
        }
        int ju = Array.IndexOf(args, "--jumps");
        if (ju >= 0)
        {
            // debug: where the ground jumps between neighbours 20 m apart (a break in the height function), seed z0 z1
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            int jseed = int.Parse(args[ju + 1]); double jz0 = double.Parse(args[ju + 2], ci), jz1 = double.Parse(args[ju + 3], ci);
            var jw = new World(jseed);
            var jl = DotLineOf(null);
            jw.Forms.DotLine = jl; jw.Forms.DotLink = DotLinkOf(null);
            jw.Regions.BandDistance = (xx, zz) => Math.Abs(xx);
            int found = 0; double worst = 0; double JumpAt = Environment.GetEnvironmentVariable("JUMPAT") is string ja ? double.Parse(ja, ci) : 25;
            for (double zz = jz0; zz < jz1 && found < 40; zz += 40)
            {
                double prev = double.NaN;
                for (double xx = -8000; xx <= 8000; xx += 40)
                {
                    double h = jw.Height(xx, zz), hz = jw.Height(xx, zz + 40);
                    double dxj = double.IsNaN(prev) ? 0 : Math.Abs(h - prev), dzj = Math.Abs(hz - h);
                    double j = Math.Max(dxj, dzj);
                    if (j > worst) worst = j;
                    if (j > JumpAt && found < 40) { found++; var bw = jw.Regions.Weights(xx, zz); Console.WriteLine($"jump {F(Math.Round(j))} m at {F(xx)},{F(zz)} ({(dxj > dzj ? "x" : "z")}) h {F(Math.Round(h))} biomes {string.Join(" ", Enumerable.Range(0, bw.Count).Select(i => bw.Get(i) + ":" + F(Math.Round(bw.Weight(i), 2))))}"); }
                    prev = h;
                }
            }
            Console.WriteLine($"worst jump {F(Math.Round(worst, 1))} m");
            return 0;
        }
        int ro = Array.IndexOf(args, "--routes");
        if (ro >= 0)
        {
            // debug: the planned-road checks of one seed alone (with CUTDUMP / LINKSTATS)
            if (args[ro + 1] == "game") RouteChecks(12345, GameDots12345); else RouteChecks(int.Parse(args[ro + 1]));
            Console.WriteLine(fails == 0 ? "all passed" : fails + " failed");
            return fails == 0 ? 0 : 1;
        }
        // --part k: one of the five parts (none needs another; run at once they take a quarter of the time). Without it: all
        int pa = Array.IndexOf(args, "--part"), part = pa >= 0 ? int.Parse(args[pa + 1]) : 0;
        if (part == 0 || part == 1) { Determinism(); Speed(); }
        if (part == 0 || part == 2) { foreach (int seed in Seeds) RoadAndRegions(seed); EveryBiome(); foreach (int seed in Seeds) Smooth(seed); }
        if (part == 0 || part == 3) { foreach (int seed in Seeds) CrossroadsGrades(seed); foreach (int seed in Seeds) RoadKindChecks(seed); }
        if (part == 0 || part == 4) RouteChecks(12345, GameDots12345);   // the game's own dots, unevenly apart
        if (part == 0 || part == 5) foreach (var st in new[] { Water.RiverStyles.Repaired, Water.RiverStyles.Long }) { Water.Use(st); Console.WriteLine(st + " rivers"); System.Threading.Tasks.Parallel.ForEach(Seeds, QuickWater); }
        Console.WriteLine(fails == 0 ? "all passed" : fails + " failed");
        return fails == 0 ? 0 : 1;
    }

    /// Water.AnyNear, the far water's quick test: no point with a river, lake, pool or canyon river in a block it calls dry.
    static void QuickWater(int seed)
    {
        var w = GameLike(seed); var r = new Random(seed); int dry = 0, blocks = 0, missed = 0, wet = 0; string where = "";
        Water.NoCreeks = true;
        for (int t = 0; t < 1500; t++)
        {
            double x = (r.NextDouble() - 0.5) * 60000, z = (r.NextDouble() - 0.5) * 900000; blocks++;
            bool any = w.Waters.AnyNear(x, z, 64 * 1.42); if (!any) dry++;
            bool found = false;
            for (int j = -4; j <= 4 && !found; j += 2) for (int i = -4; i <= 4 && !found; i += 2) found = !double.IsNaN(w.WaterLevel(x + i * 16, z + j * 16));
            // (and each point of its own, reach 0, as the far water asks)
            for (int j = -4; j <= 4; j += 4) for (int i = -4; i <= 4; i += 4) if (!double.IsNaN(w.WaterLevel(x + i * 16, z + j * 16)) && !w.Waters.AnyNear(x + i * 16, z + j * 16, 0)) { missed++; where = $" (point {x + i * 16:F0}, {z + j * 16:F0})"; }
            if (found) { wet++; if (!any) { missed++; where = $" ({x:F0}, {z:F0})"; } }
        }
        Water.NoCreeks = false;
        Check($"seed {seed}: the quick water test: {dry} of {blocks} blocks dry, {wet} with water, {missed} of them missed{where}", missed == 0 && wet > 10);
    }

    /// A world set up as the game sets it (RoadLine): the road's surface and its blend read from cached 10 m tables, its
    /// nearest point and direction known (off-game they are worked out from the road layer each time, which the game never does).
    static World GameLike(int seed)
    {
        var w = new World(seed);
        var ys = new System.Collections.Concurrent.ConcurrentDictionary<long, double>();
        var bs = new System.Collections.Concurrent.ConcurrentDictionary<long, double>();
        double Tab(System.Collections.Concurrent.ConcurrentDictionary<long, double> d, Func<double, double> f, double z)
        {
            long k = (long)Math.Floor(z / 10); double t = z / 10 - k;
            if (!d.TryGetValue(k, out double y0)) d[k] = y0 = f(k * 10.0);
            if (!d.TryGetValue(k + 1, out double y1)) d[k + 1] = y1 = f((k + 1) * 10.0);
            return y0 + (y1 - y0) * t;
        }
        Func<double, double> layer = zz => w.RoadHeightPlain(0, zz), blend = zz => w.RoadBlend(0, zz);
        w.RoadY = (x, z) => Tab(ys, layer, z);
        w.RoadCentreBlend = (x, z) => Tab(bs, blend, z);
        w.RoadNearest = (double x, double z, out double nx, out double nz) => { nx = 0; nz = z; return true; };
        w.RoadDirection = (double x, double z, out double dx, out double dz) => { dx = 0; dz = 1; };
        return w;
    }

    /// A ground height's cost: the terrain tiles and every tree spot ask it on worker threads, and at 120 km/h they
    /// fell behind when it cost 31 us (2026-12-15: holes in the ground, 0.45 KB of garbage per height, ~60 collections in
    /// 90 s; 9 us after the per-cell caches). Release build, beside the road in a forest with rivers; the median of three
    /// runs. And the caches are shared between threads: four threads give the same bits as one.
    static void Speed()
    {
        var w = GameLike(12345); var rnd = new Random(1);
        for (int i = 0; i < 20000; i++) w.Height(rnd.NextDouble() * 2000 - 1000, 42000 + rnd.NextDouble() * 9000);
        var us = new List<double>(); double bytes = 0, sink = 0; const int n = 30000;
        for (int run = 0; run < 3; run++)
        {
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < n; i++) sink += w.Height(rnd.NextDouble() * 2000 - 1000, 42000 + rnd.NextDouble() * 9000);
            us.Add(sw.Elapsed.TotalMilliseconds * 1000 / n);
            // (the first round not: a cache may still grow in it, once, when depends on the number of processor cores)
            if (run > 0) bytes = Math.Max(bytes, (GC.GetAllocatedBytesForCurrentThread() - a0) / (double)n);
        }
        us.Sort();
        Check($"a ground height costs under 15 us ({F(Math.Round(us[1], 1))} us, game-like, release)", us[1] < 15 && sink != 0);
        Check($"a ground height makes no garbage ({F(Math.Round(bytes, 2))} bytes)", bytes < 1);

        var one = GameLike(12345); var four = GameLike(12345);
        var r2 = new Random(9);
        var pts = Enumerable.Range(0, 6000).Select(i => i % 2 == 0 ? (x: r2.NextDouble() * 3000 - 1500, z: r2.NextDouble() * 1600000 - 800000)
                                                                   : (x: r2.NextDouble() * 40000 - 20000, z: r2.NextDouble() * 1600000 - 800000)).ToArray();
        var a = pts.Select(p => BitConverter.DoubleToInt64Bits(one.Height(p.x, p.z)) ^ BitConverter.DoubleToInt64Bits(one.WaterLevel(p.x, p.z))).ToArray();
        var b = new long[pts.Length];
        System.Threading.Tasks.Parallel.For(0, 4, t => { for (int i = t; i < pts.Length; i += 4) b[i] = BitConverter.DoubleToInt64Bits(four.Height(pts[i].x, pts[i].z)) ^ BitConverter.DoubleToInt64Bits(four.WaterLevel(pts[i].x, pts[i].z)); });
        Check("four threads give the same heights and water as one, to the bit", a.SequenceEqual(b));

        // a terrain tile's point asks its height, the road's pull and its water one after another: the river is worked
        // out once for the three (Water.River's last answer per thread). The same numbers as each asked alone on a
        // fresh world, in another order, and on four threads.
        var alone = GameLike(12345); var tile = GameLike(12345); var tile4 = GameLike(12345);
        long Three(World wd, double x, double z) => BitConverter.DoubleToInt64Bits(wd.Height(x, z)) ^ (BitConverter.DoubleToInt64Bits(wd.RoadBlend(x, z)) * 3) ^ (BitConverter.DoubleToInt64Bits(wd.WaterLevel(x, z)) * 5);
        var blendFirst = pts.Select(p => BitConverter.DoubleToInt64Bits(alone.RoadBlend(p.x, p.z))).ToArray();
        var levelNext = pts.Select(p => BitConverter.DoubleToInt64Bits(alone.WaterLevel(p.x, p.z))).ToArray();
        var heightLast = pts.Select(p => BitConverter.DoubleToInt64Bits(alone.Height(p.x, p.z))).ToArray();
        var apart = pts.Select((p, i) => heightLast[i] ^ (blendFirst[i] * 3) ^ (levelNext[i] * 5)).ToArray();
        var together = pts.Select(p => Three(tile, p.x, p.z)).ToArray();
        var together4 = new long[pts.Length];
        System.Threading.Tasks.Parallel.For(0, 4, t => { for (int i = t; i < pts.Length; i += 4) together4[i] = Three(tile4, pts[i].x, pts[i].z); });
        Check("a point's height, road pull and water asked together give the same as each alone, on one thread and four", apart.SequenceEqual(together) && apart.SequenceEqual(together4));

        var us3 = new List<double>(); var r3 = new Random(4);
        long worked0 = Water.RiverWorked;
        for (int i = 0; i < 2000; i++) { double x = r3.NextDouble() * 2000 - 1000, z = 42000 + r3.NextDouble() * 9000; sink += w.Height(x, z) + w.RoadBlend(x, z); double lv = w.WaterLevel(x, z); if (!double.IsNaN(lv)) sink += lv; }
        double perPoint = (Water.RiverWorked - worked0) / 2000.0;
        Check($"a tile point's river is worked out once for its height, road pull and water ({F(Math.Round(perPoint, 2))} times a point)", perPoint <= 1.05);
        for (int run = 0; run < 3; run++)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < n; i++) { double x = r3.NextDouble() * 2000 - 1000, z = 42000 + r3.NextDouble() * 9000; sink += w.Height(x, z) + w.RoadBlend(x, z); double lv = w.WaterLevel(x, z); if (!double.IsNaN(lv)) sink += lv; }
            us3.Add(sw.Elapsed.TotalMilliseconds * 1000 / n);
        }
        us3.Sort();
        Check($"a tile point's height, road pull and water cost under 22 us together ({F(Math.Round(us3[1], 1))} us, game-like, release)", us3[1] < 22);
    }

    static void Determinism()
    {
        var a = new World(12345);
        var pinnedOk = true;
        foreach (var (x, z, h) in Pinned)
        {
            string got = a.Height(x, z).ToString("R", CultureInfo.InvariantCulture);
            if (print) Console.WriteLine($"  pinned ({F(x)}, {F(z)}) = {got}");
            if (got != h) pinnedOk = false;
        }
        Check("pinned heights of seed 12345 unchanged", pinnedOk);

        // two worlds of one seed, and the order the points are asked in, give the same bits
        var b = new World(12345);
        var rnd = new Random(5);
        var pts = Enumerable.Range(0, 400).Select(_ => (x: (rnd.NextDouble() - 0.5) * 80000, z: (rnd.NextDouble() - 0.5) * 2000000)).ToArray();
        var first = pts.Select(p => BitConverter.DoubleToInt64Bits(a.Height(p.x, p.z))).ToArray();
        bool same = true;
        for (int i = pts.Length - 1; i >= 0; i--)
        {
            if (BitConverter.DoubleToInt64Bits(b.Height(pts[i].x, pts[i].z)) != first[i]) same = false;
            if (b.Regions.Weights(pts[i].x, pts[i].z).Own != a.Regions.Weights(pts[i].x, pts[i].z).Own) same = false;
        }
        Check("two worlds of one seed agree to the bit, in any order", same);
        Check("another seed gives other land", Enumerable.Range(0, 50).Count(i => new World(12346).Height(pts[i].x, pts[i].z) != a.Height(pts[i].x, pts[i].z)) > 40);
    }

    static readonly Dictionary<Biome, int> Seen = new Dictionary<Biome, int>();

    /// Along the main road, 2000 km: region lengths, the road's grade, bridges, and no ground above a bridged road.
    /// Since the land knows the road's exact path (2026-12-09) dunes, mesas and badlands come close to it: right beside
    /// the road (20 m out) the ground must still stay near the road's own height, so no mesa wall or terrace stands
    /// at the roadside (the game blends the ground to the road only over its last few metres). 15 m: the road's height
    /// is averaged over 900 m (gentle grades), so on a slope it runs a few metres in a cut or on a fill (seed 1: 12.3 m
    /// in badlands); a mesa wall would be 55 m or more.
    static void RoadSide(int seed, World w)
    {
        var worst = new Dictionary<Biome, (double d, double z)>();
        for (double z = -600000; z <= 600000; z += 50)
        {
            var own = w.Regions.Weights(0, z).Own;
            if (own != Biome.Dunes && own != Biome.Mesas && own != Biome.Badlands) continue;
            double road = w.RoadHeight(0, z);
            foreach (double x in new[] { -20.0, 20.0 })
            {
                if (!double.IsNaN(w.WaterLevel(x, z))) continue;   // (a river's bed under a bridge, no wall: Long rivers cross the badlands)
                double d = Math.Abs(w.Height(x, z) - road);
                if (!worst.TryGetValue(own, out var cur) || d > cur.d) worst[own] = (d, z);
            }
        }
        foreach (var kv in worst)
            if (print) Console.WriteLine($"  seed {seed}: {kv.Key} roadside ground at most {F(kv.Value.d)} m off the road's height (at {F(kv.Value.z / 1000)} km)");
        double max = 0; foreach (var kv in worst) max = Math.Max(max, kv.Value.d);
        Check($"seed {seed}: no wall beside the road in dunes, mesas and badlands (20 m out within 15 m of the road's height)", max <= 15);
    }

    /// Planned roads (Router, the Extreme Peaks): along every stretch of the peaks on the main road, links of 3 km
    /// between test dots on x = 0: each planned, ending exactly at its dots, no grade over Router.MaxGrade, no bend
    /// tighter than 12 m radius, a detour under 150 %, the same plan when asked again.
    /// The main road's dots on seed 12345 from 328 to 366 km as the game made them (2026-12-14): 2-6.6 km apart, one
    /// 216 m off the line. The tests' own dots are an even 3 km apart on x = 0.
    static readonly (double x, double z)[] GameDots12345 = { (1063, 328396.7), (0, 333585.6), (0, 338857.5), (0, 342922.1), (0, 349525.1), (-216, 351638.7), (0, 353960.4), (0, 360063.1), (0, 360355.3), (0, 366165.9) };

    /// The main road's kinds (RoadKinds): stretches 50-100 km, the kind changing at every boundary, the same when asked
    /// again; about half the road the main road's own kind.
    static void RoadKindChecks(int seed)
    {
        double shortest = 1e9, longest = 0, main = 0, total = 0; bool changes = true, same = true;
        var seen = new HashSet<int>();
        for (long i = -15; i < 15; i++)
        {
            var (z0, z1) = RoadKinds.Bounds(seed, i);
            shortest = Math.Min(shortest, z1 - z0); longest = Math.Max(longest, z1 - z0);
            int k = RoadKinds.At(seed, (z0 + z1) / 2), kPrev = RoadKinds.At(seed, z0 - 1);
            changes &= k != kPrev && RoadKinds.At(seed, z0 + 1) == k && RoadKinds.At(seed, z1 - 1) == k;
            same &= RoadKinds.Stretch(seed, (z0 + z1) / 2) == i && RoadKinds.At(seed, z0 + 10) == RoadKinds.At(seed, z0 + 10);
            if (k == RoadKinds.Main) main += z1 - z0; total += z1 - z0; seen.Add(k);
        }
        if (print) Console.WriteLine($"  seed {seed}: road stretches {F(Math.Round(shortest / 1000, 1))}-{F(Math.Round(longest / 1000, 1))} km, main road kind {F(Math.Round(main / total * 100))} %, kinds seen {string.Join(",", seen)}; at 0 km kind {RoadKinds.At(seed, 0)}, next change at {F(Math.Round(RoadKinds.Bounds(seed, RoadKinds.Stretch(seed, 0)).z1 / 1000, 1))} km");
        Check($"seed {seed}: the main road's kind stretches are 50-100 km", shortest >= 50000 && longest <= 100000);
        Check($"seed {seed}: the main road's kind changes at every stretch", changes && same);
        Check($"seed {seed}: all three kinds of road appear", seen.Count == 3);
    }

    static void RouteChecks(int seed) => RouteChecks(seed, null);

    /// The dot line through these dots (null: the tests' own, x = 0 with a dot every 3 km).
    /// The dots either side of z for that dot line.
    static Func<double, (double, double)> DotLinkOf((double x, double z)[] dots)
    {
        if (dots == null) return z => (Math.Floor((z + 600000) / LinkM) * LinkM - 600000, Math.Floor((z + 600000) / LinkM) * LinkM - 600000 + LinkM);
        return z =>
        {
            int k = 0; while (k + 2 < dots.Length && dots[k + 1].z < z) k++;
            return (dots[k].z, dots[k + 1].z);
        };
    }

    /// The test dots' spacing on x = 0 (LINKM; the game's are 3-8 km apart).
    static double LinkM = Environment.GetEnvironmentVariable("LINKM") is string lm0 ? double.Parse(lm0, CultureInfo.InvariantCulture) : 3000;

    static Func<double, (double, double)> DotLineOf((double x, double z)[] dots)
    {
        if (dots == null) return z => (0.0, Math.Abs(z + 600000 - Math.Round((z + 600000) / LinkM) * LinkM));
        return z =>
        {
            int k = 0; while (k + 2 < dots.Length && dots[k + 1].z < z) k++;
            var (x0, z0) = dots[k]; var (x1, z1) = dots[k + 1];
            double t = Math.Max(0, Math.Min(1, (z - z0) / (z1 - z0)));
            return (x0 + (x1 - x0) * t, Math.Min(Math.Abs(z - z0), Math.Abs(z - z1)));
        };
    }

    static void RouteChecks(int seed, (double x, double z)[] dots)
    {
        var w = new World(seed);
        if (Environment.GetEnvironmentVariable("HEADFLAT") is string hf) Landforms.HeadwallFlat = double.Parse(hf, System.Globalization.CultureInfo.InvariantCulture);
        if (Environment.GetEnvironmentVariable("HPREACH") is string hr) Router.HairpinReach = int.Parse(hr);
        if (Environment.GetEnvironmentVariable("HEADTOP") is string ht) Landforms.HeadwallTop = double.Parse(ht, System.Globalization.CultureInfo.InvariantCulture);
        if (Environment.GetEnvironmentVariable("HEADWALL") is string hw) Landforms.HeadwallGrade = double.Parse(hw, System.Globalization.CultureInfo.InvariantCulture);
        if (Environment.GetEnvironmentVariable("BANDSOFT") is string bs) Router.BandSoft = double.Parse(bs, System.Globalization.CultureInfo.InvariantCulture);
        var line = DotLineOf(dots);
        w.Forms.DotLine = line; w.Forms.DotLink = DotLinkOf(dots);
        // planning must never ask for the road (the road's way is what it works out: asking froze the game's world start)
        w.Regions.BandDistance = (x, z) => { var (lx, _) = line(z); return Math.Abs(x - lx); };   // as in the game: border ramps from the dot line
        int roadAsked = 0; var roadDist = w.Regions.RoadDistance;
        string firstAsk = null;
        w.Regions.RoadDistance = (x, z) => { if (roadAsked++ == 0) firstAsk = Environment.StackTrace; return roadDist(x, z); };
        int hairpins = 0, serpLinks = 0, fLinks = 0, fCrests = 0; double fClimb = 0, fLen = 0, fDetour = 0, fMs = 0, fCrestH = 0, fCrestSharp = 0;
        int cLinks = 0; double cCut = 0, cDetour = 0; string cCutAt = "";
        int mLinks = 0; double mLen = 0, mDetour = 0, mClimb = 0, mSteep = 0, mCut = 0, mMs = 0; string mCutAt = "";
        int rLinks = 0; double rLen = 0, rDetour = 0, rClimb = 0, rSteep = 0, rCut = 0, rFill = 0; string rCutAt = "";
        int pLinks = 0; double pStraight = 0, pStraightSum = 0, pClimb = 0, pLen = 0, pStraightWorst = 0; string pStraightAt = "";
        double uPrev2 = double.NaN, uWorst = 0; int uN = 0, uO9 = 0, uO12 = 0; string uWorstAt = "";
        var crestLinks = new List<(double z, int n, double best, double bx, double bz)>();
        int links = 0, unplanned = 0; double worstGrade = 0, tightest = double.MaxValue, worstDetour = 0, endOff = 0; bool same = true; string tightAt = "";
        double ms = 0, fill = 0, worstEndTurn = 0, deepestCut = 0, footCut = 0, dotOff = 0; string cutAt = "", footAt = "";
        double linkM = LinkM;   // (the game's are 3-8 km: LINKM)
        int nLinks = dots != null ? dots.Length - 1 : (int)(1200000 / linkM);
        for (int li = 0; li < nLinks; li++)
        {
            double z = dots != null ? dots[li].z : -600000 + linkM * li, lx0 = dots != null ? dots[li].x : 0, lz1 = dots != null ? dots[li + 1].z : z + linkM, lx1 = dots != null ? dots[li + 1].x : 0;
            if (!w.Routes.Wants(lx0, z, lx1, lz1))
            {
                // an unplanned link: the road layer's grade over 100 m along the straight dot line (no grade limit there)
                double len = Math.Sqrt((lx1 - lx0) * (lx1 - lx0) + (lz1 - z) * (lz1 - z)); int m = (int)(len / 50);
                double prev = double.NaN;
                for (int k = 0; k <= m; k++)
                {
                    double t = (double)k / m, h = w.RoadHeightPlain(lx0 + (lx1 - lx0) * t, z + (lz1 - z) * t);
                    if (k >= 2) { double g = Math.Abs(h - uPrev2) / 100; uN++; if (g > 0.09) uO9++; if (g > 0.12) uO12++; if (g > uWorst) { uWorst = g; uWorstAt = $"{F(Math.Round((z + (lz1 - z) * t) / 1000, 1))} km"; } }
                    uPrev2 = prev; prev = h;
                }
                continue;
            }
            double ay = w.RoadHeightPlain(lx0, z), by = w.RoadHeightPlain(lx1, lz1);   // as the game gives its dots (RoadRoute.PlanFor)
            // the road layer at a dot in the peaks: on the valley floor (it sampled the walls where the valley wound
            // off the straight line, and stood 410 m over the floor: every plan climbed to it, 2026-12-14)
            if (w.Regions.Weights(lx0, z).Of(Biome.ExtremePeaks) >= 0.9) dotOff = Math.Max(dotOff, Math.Abs(w.NaturalHeight(lx0, z) - ay));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Router.Dump = Environment.GetEnvironmentVariable("STAGEDUMP") == $"{seed}:{z}" ? (st, xs, zs) =>
            {
                Console.WriteLine($"  {st}: " + string.Join(" ", Enumerable.Range(0, xs.Count).Where(k => xs.Count < 60 || k % (xs.Count / 40) == 0).Select(k => $"({F(Math.Round(xs[k]))},{F(Math.Round(zs[k] - z))} {F(Math.Round(w.NaturalHeight(xs[k], zs[k])))})")));
            } : null;
            var plan = w.Routes.Plan(lx0, z, ay, lx1, lz1, by);
            Router.Dump = null;
            ms = Math.Max(ms, sw.Elapsed.TotalMilliseconds);
            links++;
            if (plan == null) { unplanned++; continue; }
            hairpins += plan.Hairpins; if (plan.Hairpins > 0) serpLinks++;
            {
                // straights and climbing on the peaks' links (their valley floor): the longest run within 4 degrees of
                // one heading, and the climbing + descending per km
                if (w.Routes.Kind(lx0, z, lx1, lz1) == 1 && w.Regions.Weights(0.5 * (lx0 + lx1), 0.5 * (z + lz1)).Of(Biome.ExtremePeaks) >= 0.9)
                {
                    double runStart = 0, runH = double.NaN, best = 0, along = 0, climb = 0;
                    for (int i = 1; i < plan.Count; i++)
                    {
                        double hx = plan.X[i] - plan.X[i - 1], hz = plan.Z[i] - plan.Z[i - 1], seg = Math.Sqrt(hx * hx + hz * hz);
                        double h = Math.Atan2(hx, hz) * 180 / Math.PI;
                        if (double.IsNaN(runH) || Math.Abs(((h - runH + 540) % 360) - 180) > 4) { runH = h; runStart = along; }
                        along += seg; best = Math.Max(best, along - runStart);
                        climb += Math.Abs(plan.Y[i] - plan.Y[i - 1]);
                    }
                    pLinks++; pStraight = Math.Max(pStraight, best); pStraightSum += best; pClimb += climb; pLen += along;
                    if (best > pStraightWorst) { pStraightWorst = best; pStraightAt = $"{F(z / 1000)} km"; }
                }
            }
            if (w.Routes.Kind(lx0, z, lx1, lz1) == 2) { fLinks++; fClimb += plan.Climb; fLen += (plan.Count - 1) * Router.Step; fDetour += plan.Detour; fMs += sw.Elapsed.TotalMilliseconds;
                // crests: zigzag over the profile, a turn counted once the road has come CrestH back from its last extreme;
                // sharpness = the drop within 150 m after a crest (how blind it is)
                double ch = Environment.GetEnvironmentVariable("CRESTH") is string chs ? double.Parse(chs, CultureInfo.InvariantCulture) : 6;
                int dir = 0, ext = 0, n = 0; double best = 0; int bestI = 0;
                for (int i = 1; i < plan.Count; i++)
                {
                    if (dir >= 0 && plan.Y[i] > plan.Y[ext]) { ext = i; dir = 1; continue; }
                    if (dir <= 0 && plan.Y[i] < plan.Y[ext]) { ext = i; dir = -1; continue; }
                    if (dir == 1 && plan.Y[ext] - plan.Y[i] >= ch)
                    {
                        int k = Math.Min(plan.Count - 1, ext + (int)(150 / Router.Step)), j = Math.Max(0, ext - (int)(150 / Router.Step));
                        double sharp = Math.Min(plan.Y[ext] - plan.Y[k], plan.Y[ext] - plan.Y[j]);
                        n++; fCrestSharp += sharp; fCrestH += plan.Y[ext] - plan.Y[i];
                        if (sharp > best) { best = sharp; bestI = ext; }
                        dir = -1; ext = i;
                    }
                    else if (dir == -1 && plan.Y[i] - plan.Y[ext] >= ch) { dir = 1; ext = i; }
                }
                fCrests += n; crestLinks.Add((z, n, best, plan.X[bestI], plan.Z[bestI]));
            }
            // (more only where the dots' own heights need it over the plan's length)
            double planLen = (plan.Count - 1) * Router.Step;
            int kindHere = w.Routes.Kind(lx0, z, lx1, lz1);
            double lim = kindHere == 6 ? Router.CanyonMaxGrade : kindHere >= 3 ? Router.RoughMaxGrade : Router.MaxGrade;   // (mesa, badlands, mountains, canyon land: steeper allowed)
            worstGrade = Math.Max(worstGrade, plan.MaxGrade - Math.Max(0, Math.Abs(by - ay) / planLen * 1.05 - lim) - (lim - Router.MaxGrade));
            if (kindHere == 6) { cLinks++; for (int i = 0; i < plan.Count; i += 4) { double c = w.CorridorHeight(plan.X[i], plan.Z[i]) - plan.Y[i]; bool nd = i * Router.Step < 150 || (plan.Count - 1 - i) * Router.Step < 150; if (!nd && c > cCut) { cCut = c; cCutAt = $"{F(z / 1000)} km"; } } cDetour = Math.Max(cDetour, plan.Detour); }
            if (kindHere == 4 || kindHere == 5)
            {
                mLinks++; mLen += planLen; mDetour += plan.Detour; mClimb += plan.Climb; mSteep = Math.Max(mSteep, plan.MaxGrade); mMs = Math.Max(mMs, sw.Elapsed.TotalMilliseconds);
                for (int i = 0; i < plan.Count; i += 4) { double c = w.CorridorHeight(plan.X[i], plan.Z[i]) - plan.Y[i]; if (c > mCut) { mCut = c; mCutAt = $"{F(z / 1000)} km"; } }
            }
            if (kindHere == 3)
            {
                rLinks++; rLen += planLen; rDetour += plan.Detour; rClimb += plan.Climb; rSteep = Math.Max(rSteep, plan.MaxGrade);
                for (int i = 0; i < plan.Count; i += 4) { double c = w.CorridorHeight(plan.X[i], plan.Z[i]) - plan.Y[i]; if (c > rCut) { rCut = c; rCutAt = $"{F(z / 1000)} km"; } rFill = Math.Max(rFill, -c); }
            }
            worstDetour = Math.Max(worstDetour, plan.Detour);
            endOff = Math.Max(endOff, Math.Abs(plan.X[0] - lx0) + Math.Abs(plan.Z[0] - z) + Math.Abs(plan.X[plan.Count - 1] - lx1) + Math.Abs(plan.Z[plan.Count - 1] - lz1));
            // the road on the land, not cut into it: the land's height at the road's line over the road's
            for (int i = 0; i < plan.Count; i += 4)
            {
                // (the land as the game makes it under the road: a neighbour's mesa in the foothill belt flattens there)
                double cut = w.CorridorHeight(plan.X[i], plan.Z[i]) - plan.Y[i];
                fill = Math.Max(fill, -cut);
                // (the peaks themselves; their foothill belt, where the land blends into a neighbour region, apart)
                bool core = w.Regions.Weights(plan.X[i], plan.Z[i]).Of(Biome.ExtremePeaks) >= 0.9;
                if (core && cut > deepestCut) { deepestCut = cut; cutAt = $"link at {F(z / 1000)} km, point {i} of {plan.Count}"; }
                // (not at the dots themselves: there the road is at the game's road layer, averaged over 900 m, as anywhere
                // in the world; outside the peaks a mountain dot stands up to ~25 m in its own cutting)
                bool nearDot = i * Router.Step < 150 || (plan.Count - 1 - i) * Router.Step < 150;
                if (!core && !nearDot && cut > footCut) { footCut = cut; footAt = $"link at {F(z / 1000)} km, point {i} of {plan.Count}"; }
            }
            if (Environment.GetEnvironmentVariable("LINKSTATS") == $"{seed}")
            {
                int tight = 0, wig = 0; double maxOff = 0, minR = 1e9; double rise = 0; int lastSign = 0;
                for (int i = 1; i + 1 < plan.Count; i++)
                {
                    double ax = plan.X[i] - plan.X[i - 1], az = plan.Z[i] - plan.Z[i - 1], bx = plan.X[i + 1] - plan.X[i], bz = plan.Z[i + 1] - plan.Z[i];
                    double turn = Math.Abs(Math.Atan2(ax * bz - az * bx, ax * bx + az * bz));
                    double r = turn > 1e-4 ? Router.Step / turn : 1e9; if (r < 30) tight++; minR = Math.Min(minR, r);
                    int sg = r < 150 ? Math.Sign(ax * bz - az * bx) : 0; if (sg != 0 && sg != lastSign) { if (lastSign != 0) wig++; lastSign = sg; }
                    maxOff = Math.Max(maxOff, Math.Abs(plan.X[i]));
                }
                for (int i = 0; i < plan.Count; i++) rise = Math.Max(rise, plan.Y[i] - Math.Min(ay, by));
                Console.WriteLine($"    link {F(z / 1000)} km: detour {F(Math.Round(plan.Detour * 100))} %, tight points {tight}, bend flips {wig}, min radius {F(Math.Round(minR))} m, widest {F(Math.Round(maxOff))} m off the line, rise {F(Math.Round(rise))} m, ep {F(Math.Round(w.Regions.Weights(0, z + 1500).Of(Biome.ExtremePeaks), 2))}");
            }
            if (Environment.GetEnvironmentVariable("PLANDUMP") == $"{seed}:{z}")
                for (int i = 0; i < plan.Count; i += 2) Console.WriteLine($"P {F(Math.Round(plan.X[i], 1))} {F(Math.Round(plan.Z[i], 1))} {F(Math.Round(plan.Y[i], 1))} {F(Math.Round(w.NaturalHeight(plan.X[i], plan.Z[i]), 1))} {F(Math.Round(w.RoadHeightPlain(line(plan.Z[i]).Item1, plan.Z[i]), 1))}");
            if (Environment.GetEnvironmentVariable("CUTDUMP") == $"{seed}:{z}")
                for (int i = 0; i < plan.Count; i += 20)
                    Console.WriteLine($"    {i}: x {F(Math.Round(plan.X[i]))} z {F(Math.Round(plan.Z[i]))} land {F(Math.Round(w.NaturalHeight(plan.X[i], plan.Z[i]), 1))} road {F(Math.Round(plan.Y[i], 1))} ep {F(Math.Round(w.Regions.Weights(plan.X[i], plan.Z[i]).Of(Biome.ExtremePeaks), 2))}");
            // each end leaves its dot along the dot line (north here): links meet without a kink
            if (plan.Count > 5)
                {
                    double ha = Math.Atan2(line(z + 150).Item1 - line(z - 150).Item1, 300), hb = Math.Atan2(line(lz1 + 150).Item1 - line(lz1 - 150).Item1, 300);
                    worstEndTurn = Math.Max(worstEndTurn, Math.Max(Math.Abs(Math.Atan2(plan.X[4] - plan.X[0], plan.Z[4] - plan.Z[0]) - ha), Math.Abs(Math.Atan2(plan.X[plan.Count - 1] - plan.X[plan.Count - 5], plan.Z[plan.Count - 1] - plan.Z[plan.Count - 5]) - hb)) * 180 / Math.PI);
                }
            for (int i = 1; i + 1 < plan.Count; i++)
            {
                double ax = plan.X[i] - plan.X[i - 1], az = plan.Z[i] - plan.Z[i - 1], bx = plan.X[i + 1] - plan.X[i], bz = plan.Z[i + 1] - plan.Z[i];
                double turn = Math.Abs(Math.Atan2(ax * bz - az * bx, ax * bx + az * bz)), ds = (Math.Sqrt(ax * ax + az * az) + Math.Sqrt(bx * bx + bz * bz)) / 2;
                if (turn > 1e-4 && ds / turn < tightest) { tightest = ds / turn; tightAt = $"link at {F(z / 1000)} km, point {i} of {plan.Count}"; }
            }
            if (links % 7 == 1)
            {
                var again = w.Routes.Plan(lx0, z, ay, lx1, lz1, by);
                same &= again != null && again.Count == plan.Count && again.X[plan.Count / 2] == plan.X[plan.Count / 2] && again.Y[plan.Count / 2] == plan.Y[plan.Count / 2];
            }
        }
        if (print) Console.WriteLine($"  seed {seed}: planned links {links - unplanned} of {links}; steepest {F(worstGrade * 100)} %, tightest bend {F(tightest)} m ({tightAt}), largest detour {F(worstDetour * 100)} %, ends off {F(endOff)} m, slowest {F(ms)} ms");
        Check($"seed {seed}: every link in the peaks is planned", unplanned == 0);
        Check($"seed {seed}: planned roads no steeper than {F(Router.MaxGrade * 100)} %", worstGrade <= Router.MaxGrade + 1e-6);
        Check($"seed {seed}: planned roads bend no tighter than 12 m", tightest >= 12);
        Check($"seed {seed}: planned roads end exactly at their dots", endOff < 0.01);
        Check($"seed {seed}: planned detours under 150 %", worstDetour < 1.5);
        if (print) Console.WriteLine($"  seed {seed}: hairpins {hairpins} on {serpLinks} links");
        if (print && fLinks > 0) Console.WriteLine($"  seed {seed}: forest/plain links {fLinks}: climbed+descended {F(Math.Round(fClimb / fLen * 1000, 1))} m per km, detour {F(Math.Round(fDetour / fLinks * 100, 1))} % on average, {F(Math.Round(fMs / fLinks))} ms each");
        if (print) Console.WriteLine($"  seed {seed}: unplanned links: over 9 % {F(Math.Round(uO9 * 100.0 / Math.Max(1, uN), 2))} %, over 12 % {F(Math.Round(uO12 * 100.0 / Math.Max(1, uN), 2))} %, steepest {F(Math.Round(uWorst * 100, 1))} % at {uWorstAt}");
        if (print && cLinks > 0) Console.WriteLine($"  seed {seed}: canyon links {cLinks}: deepest cut (off the dots) {F(Math.Round(cCut, 1))} m ({cCutAt}), largest detour {F(Math.Round(cDetour * 100))} %");
        if (print && mLinks > 0) Console.WriteLine($"  seed {seed}: mountain links {mLinks}: climbed+descended {F(Math.Round(mClimb / mLen * 1000, 1))} m per km, steepest {F(Math.Round(mSteep * 100, 1))} %, detour {F(Math.Round(mDetour / mLinks * 100, 1))} %, deepest cut {F(Math.Round(mCut, 1))} m ({mCutAt}), slowest {F(Math.Round(mMs))} ms");
        if (print && rLinks > 0) Console.WriteLine($"  seed {seed}: mesa/badlands links {rLinks}: climbed+descended {F(Math.Round(rClimb / rLen * 1000, 1))} m per km, steepest {F(Math.Round(rSteep * 100, 1))} %, detour {F(Math.Round(rDetour / rLinks * 100, 1))} %, deepest cut {F(Math.Round(rCut, 1))} m ({rCutAt}), highest fill {F(Math.Round(rFill, 1))} m");
        if (print && pLinks > 0) Console.WriteLine($"  seed {seed}: peaks valley links {pLinks}: longest straight {F(Math.Round(pStraightWorst))} m (at {pStraightAt}), {F(Math.Round(pStraightSum / pLinks))} m on average; climbed+descended {F(Math.Round(pClimb / pLen * 1000, 1))} m per km");
        if (print && fLinks > 0)
        {
            Console.WriteLine($"  seed {seed}: forest/plain crests {fCrests} ({F(Math.Round(fCrests / fLen * 1000, 2))} per km), sharpness {F(Math.Round(fCrestSharp / Math.Max(1, fCrests), 1))} m in 150 m");
            foreach (var c in crestLinks.OrderByDescending(c => c.best).Take(8))
                Console.WriteLine($"    crest link {F(c.z / 1000)} km: {c.n} crests, sharpest {F(Math.Round(c.best, 1))} m at ({F(Math.Round(c.bx))}, {F(Math.Round(c.bz))})");
        }
        if (print) Console.WriteLine($"  seed {seed}: deepest cut {F(deepestCut)} m ({cutAt}); in the foothills {F(footCut)} m ({footAt}); highest over the land {F(fill)} m");
        Check($"seed {seed}: planned roads cut no deeper than 12 m into the land ({F(deepestCut)})", deepestCut <= 12);
        // the peaks' foothill belt: the land blends into a neighbour region there; the peaks' valley is carried through it
        // (World.Landform; 40-98 m cuts before, 2026-12-14)
        Check($"seed {seed}: planned roads in the foothill belt cut no deeper than 15 m ({F(footCut)})", footCut <= 15);
        if (print) Console.WriteLine($"  seed {seed}: road layer at dots in the peaks at most {F(dotOff)} m off the valley floor");
        Check($"seed {seed}: the road layer at the peaks' dots is within 40 m of the valley floor ({F(dotOff)})", dotOff <= 40);
        Check($"seed {seed}: links leave and reach their dots along the dot line (within 8 degrees: {F(worstEndTurn)})", worstEndTurn <= 8);
        Check($"seed {seed}: the same plan when asked again", same);
        if (print && firstAsk != null && seed == -98765) Console.WriteLine("first road ask: " + firstAsk.Replace("\n", " | ").Substring(0, Math.Min(1500, firstAsk.Length)));
        Check($"seed {seed}: planning never asks for the road ({roadAsked} times)", roadAsked == 0);
    }

    /// The ground beside the road is shaped to it (World.RoadSide, 2026-12-09): level with the road out to its edge
    /// (RoadFlat), and from there back to the land no steeper than ~1 in 2 (the smooth step's steepest part of a 1 in 3
    /// average), wherever the land itself is gentler than that. Every biome, 600 km each way; not on bridges.
    static void RoadEdge(int seed, World w)
    {
        double worstEdge = 0, worstEdgeAt = 0, worstSlope = 0, worstSlopeAt = 0;
        for (double z = -600000; z <= 600000; z += 250)
        {
            if (w.CentreBlend(0, z) < 0.999) continue;   // a bridge
            if (w.Regions.Weights(0, z).Of(Biome.ExtremePeaks) > 0.02) continue;   // planned roads (RouteChecks), not this straight one
            double road = w.RoadSurface(0, z);
            foreach (double side in new[] { -1.0, 1.0 })
            {
                double edge = Math.Abs(w.Height(side * World.RoadFlat, z) - road);
                if (edge > worstEdge) { worstEdge = edge; worstEdgeAt = z; }
                double prev = w.Height(side * World.RoadFlat, z);
                for (double x = World.RoadFlat + 2; x <= World.RoadFlat + 60; x += 2)
                {
                    double h = w.Height(side * x, z), land = w.Land(side * x, z), landPrev = w.Land(side * (x - 2), z);
                    double slope = Math.Abs(h - prev) / 2, landSlope = Math.Abs(land - landPrev) / 2;
                    prev = h;
                    if (landSlope > 0.4) continue;   // the land's own steep ground (a mesa wall far out, a canyon side)
                    if (slope > worstSlope) { worstSlope = slope; worstSlopeAt = z; }
                }
            }
        }
        if (print) Console.WriteLine($"  seed {seed}: road edge at most {F(worstEdge)} m off (at {F(worstEdgeAt / 1000)} km), roadside slope at most {F(worstSlope)} (at {F(worstSlopeAt / 1000)} km)");
        Check($"seed {seed}: the ground is level with the road at its edge (within 0.3 m)", worstEdge <= 0.3);
        Check($"seed {seed}: the road's embankments and cuttings are no steeper than 1 in 1.8", worstSlope <= 0.56);
    }

    /// Rivers and lakes (milestone 3): the water covers its own ground; where the water ends, the dry ground beside it
    /// is not lower than the water (else the surface would end in the air beside a hole); a river's surface is gentle
    /// (at most 4 % between neighbours 30 m apart); no water on or near the road's surface (3 m below it at least).
    /// Whether two points of a river lie in different pools or in a drop between them (Water.Terrace): its surface
    /// steps there on purpose.
    static bool Pools(World w, double xa, double xb, double z)
    {
        if (Water.TerraceStep <= 0) return false;
        double ba = w.Waters.RiverBaseAt(xa, z), bb = w.Waters.RiverBaseAt(xb, z);
        if (double.IsNaN(ba) || double.IsNaN(bb)) return false;   // (lakes, creeks, pools: no steps)
        double qa = ba / Water.TerraceStep, qb = bb / Water.TerraceStep;
        double fa = qa - Math.Floor(qa), fb = qb - Math.Floor(qb);
        return Math.Floor(qa) != Math.Floor(qb) || fa > 1 - Water.TerraceDrop || fb > 1 - Water.TerraceDrop;
    }

    static void WaterChecks(int seed, World w)
    {
        const double step = 30;
        int wet = 0, uncovered = 0, edges = 0, leaks = 0, riverLeaks = 0; var leakList = new List<string>(); double worstLeak = 0, worstLeakZ = 0, worstSlope = 0, worstSlopeZ = 0, leakX = 0, slopeX = 0;
        for (double z0 = -240000; z0 <= 240000; z0 += 24000)
            for (double z = z0; z < z0 + 3000; z += step)
            {
                double prevLevel = double.NaN, prevH = 0;
                for (double x = -6000; x <= 6000; x += step)
                {
                    double h = w.Height(x, z), level = w.WaterLevel(x, z);
                    if (!double.IsNaN(level)) { wet++; if (Math.Min(w.Land(x, z), w.Height(x, z)) > level + 0.05) uncovered++; }   // the land: beside the road it may be raised over the water's edge (hidden, harmless); in a ford's dip the road brings it down
                    // at an edge: the waterline itself (to 0.25 m) and the ground in the 4 m past it; the water ends in
                    // the air where that ground is lower than the water (ground 30 m on may be lower behind a bank)
                    if (double.IsNaN(prevLevel) != double.IsNaN(level) && x > -6000)
                    {
                        edges++;
                        double wetX = double.IsNaN(level) ? x - step : x, dryX = double.IsNaN(level) ? x : x - step, lv = double.IsNaN(level) ? prevLevel : level;
                        for (int it = 0; it < 7; it++) { double mid = (wetX + dryX) / 2; double ml = w.WaterLevel(mid, z); if (double.IsNaN(ml)) dryX = mid; else { wetX = mid; lv = ml; } }
                        double dir = Math.Sign(dryX - wetX), lowest = double.MaxValue;
                        for (double o = 0; o <= 4; o += 0.5) lowest = Math.Min(lowest, w.Height(dryX + dir * o, z));
                        double drop = lv - lowest;
                        if (drop > 0.3)
                        {
                            leaks++; if (drop > worstLeak) { worstLeak = drop; worstLeakZ = z; leakX = dryX; }
                            var lw = w.Regions.Weights(wetX, z);
                            w.Waters.River(wetX, z, lw, out double ld, out double lhw, out _, out double lst);
                            if (lst > 0 && ld < lhw) riverLeaks++;
                            if (print && leakList.Count < 40) leakList.Add($"{F(wetX)},{F(z)} {F(drop)} m {(lst > 0 && ld < lhw ? "river " + F(lst) : "other")}");
                        }
                    }
                    // (a river's drops between its pools are meant: Water.Terrace)
                    if (!double.IsNaN(prevLevel) && !double.IsNaN(level) && !Pools(w, x - step, x, z)) { double sl = Math.Abs(level - prevLevel) / step; if (sl > worstSlope) { worstSlope = sl; worstSlopeZ = z; slopeX = x; } }
                    prevLevel = level; prevH = h;
                }
            }
        double roadWorst = double.MinValue, roadWorstZ = 0, fordWorst = 0, fordWorstZ = 0, dipGrade = 0; int roadWet = 0, fords = 0;
        for (double z = -600000; z <= 600000; z += 25)
        {
            double level = w.WaterLevel(0, z);
            if (double.IsNaN(level)) continue;
            var fbw = w.Regions.Weights(0, z);
            w.Waters.Creek(0, z, fbw, out double fd, out double fhw, out _, out double fst, out double fcx, out double fcz);
            double fness = fst >= Water.Wet && fd < Water.FordDipHalf ? w.Waters.Fordness(fcx, fcz) : 0;
            if (fness > 0.03 && fness < 0.97) continue;   // right on the switch between a ford and a culvert (rare)
            if (fness >= 0.97)
            {
                // a ford: the road dips into the creek; over it the water is at most FordDepth deep (plus the road's
                // own slope across the creek), and in the creek itself never under the road
                fords++;
                double depth = level - w.RoadSurface(0, z);
                double bad = Math.Max(depth - Water.FordDepth, fd < fhw ? -depth - 0.05 : double.MinValue);
                if (bad > fordWorst) { fordWorst = bad; fordWorstZ = z; }
                dipGrade = Math.Max(dipGrade, Math.Abs(w.RoadSurface(0, z + 2) - w.RoadSurface(0, z - 2)) / 4);
                continue;
            }
            roadWet++;
            // a river: 3 m under the road (a bridge's room); a creek: under the road's ground (it passes under the road)
            bool creek = !w.Waters.RiverHere(0, z);
            double up = creek ? level - (w.RoadSurface(0, z) - 0.5) : level - (w.RoadHeight(0, z) - 3);
            if (up > roadWorst) { roadWorst = up; roadWorstZ = z; }
        }
        if (print) Console.WriteLine($"  seed {seed}: (worst leak at x {F(leakX)}; river leaks {riverLeaks}: {string.Join("; ", leakList)}) water {wet} of the samples, {uncovered} ground above its water, edges {edges} ({leaks} leaking, worst {F(worstLeak)} m at {F(worstLeakZ / 1000)} km), steepest surface {F(worstSlope)} at {F(worstSlopeZ / 1000)} km; under the road {roadWet} samples, nearest {F(roadWorst + 3)} m under it at {F(roadWorstZ / 1000)} km");
        if (print && leaks > 0)
        {
            var lbw = w.Regions.Weights(leakX, worstLeakZ);
            w.Waters.River(leakX, worstLeakZ, lbw, out double ld, out double lhw, out _, out double lst);
            w.Waters.Creek(leakX, worstLeakZ, lbw, out double kd, out double khw, out _, out double kst, out _, out _);
            var lake = w.Waters.LakeAt(leakX, worstLeakZ, out double ls);
            for (double ox = -9; ox <= 9; ox += 1.5)
            {
                double xx = leakX + ox; var bb = w.Regions.Weights(xx, worstLeakZ);
                w.Waters.Creek(xx, worstLeakZ, bb, out double cd, out double chw, out double cdep, out double cst, out double ccx, out double ccz);
                Console.WriteLine($"    {F(ox)}: ground {F(Math.Round(w.Height(xx, worstLeakZ), 2))} uncarved {F(Math.Round(w.Uncarved(xx, worstLeakZ, bb), 2))} water {F(Math.Round(w.WaterLevel(xx, worstLeakZ), 2))} creek {F(Math.Round(cst, 2))} d {F(Math.Round(Math.Min(cd, 999)))} hw {F(Math.Round(chw, 1))} level {F(Math.Round(cst > 0 ? w.Waters.CreekLevel(ccx, ccz, w.RoadDistance(xx, worstLeakZ)) : double.NaN, 2))} lake {(w.Waters.LakeAt(xx, worstLeakZ, out double lss) is var lk && lk != null ? F(Math.Round(lss, 3)) + "@" + F(Math.Round(lk.Level, 2)) + "/" + F(Math.Round(lk.Depth, 1)) : "-")} pool {F(Math.Round(w.Waters.SwampPool(xx, worstLeakZ, bb, w.RoadDistance(xx, worstLeakZ), out double ppl), 2))}@{F(Math.Round(ppl, 2))}");
            }
            Console.WriteLine($"  seed {seed}: worst leak at {F(leakX)},{F(worstLeakZ)}: river {F(Math.Round(lst, 2))} ({F(Math.Round(ld))}/{F(Math.Round(lhw))} m), creek {F(Math.Round(kst, 2))} ({F(Math.Round(kd))}/{F(Math.Round(khw))} m), lake {(lake != null ? F(Math.Round(ls, 2)) : "-")}, pool {F(Math.Round(w.Waters.SwampPool(leakX, worstLeakZ, lbw, w.RoadDistance(leakX, worstLeakZ), out _), 2))}; {lbw.Own}");
        }
        if (print)
        {
            var sb = w.Regions.Weights(slopeX, worstSlopeZ);
            w.Waters.River(slopeX, worstSlopeZ, sb, out double sd, out double shw, out _, out double sst);
            w.Waters.Creek(slopeX, worstSlopeZ, sb, out double skd, out double skhw, out _, out double skst, out _, out _);
            var sl = w.Waters.LakeAt(slopeX, worstSlopeZ, out double sls);
            Console.WriteLine($"  seed {seed}: steepest at {F(slopeX)},{F(worstSlopeZ)}: river {F(Math.Round(sst, 2))} creek {F(Math.Round(skst, 2))} lake {(sl != null ? F(Math.Round(sls, 2)) : "-")} pool {F(Math.Round(w.Waters.SwampPool(slopeX, worstSlopeZ, sb, w.RoadDistance(slopeX, worstSlopeZ), out _), 2))} canyon {F(Math.Round(w.Waters.CanyonRiver(slopeX, worstSlopeZ, sb, w.RoadDistance(slopeX, worstSlopeZ), out _, out _), 2))}; {sb.Own}");
        }
        if (print && roadWet > 0 && roadWorst > 0)
            for (double zz = roadWorstZ - 75; zz <= roadWorstZ + 75; zz += 15)
            {
                var rb = w.Regions.Weights(0, zz);
                w.Waters.River(0, zz, rb, out double rd2, out double rhw2, out _, out double rst2);
                w.Waters.Creek(0, zz, rb, out double kd2, out double khw2, out _, out double kst2, out _, out _);
                Console.WriteLine($"    road z {F(zz)}: water {F(Math.Round(w.WaterLevel(0, zz), 2))} surface {F(Math.Round(w.RoadSurface(0, zz), 2))} layer {F(Math.Round(w.RoadHeight(0, zz), 2))} river {F(Math.Round(rst2, 2))} {F(Math.Round(Math.Min(rd2, 999)))}/{F(Math.Round(rhw2))} creek {F(Math.Round(kst2, 2))} {F(Math.Round(Math.Min(kd2, 999)))}/{F(Math.Round(khw2))} riverHere {w.Waters.RiverHere(0, zz)}");
            }
        Check($"seed {seed}: water covers its own ground", wet > 0 && uncovered == 0);
        Check($"seed {seed}: no water surface ending in the air (beside dry ground over 0.3 m lower)", leaks <= edges / 200);
        Check($"seed {seed}: water surfaces are gentle (at most 4 % over 30 m; the steepest {F(Math.Round(worstSlope * 100, 1))} % at {F(Math.Round(slopeX))}, {F(Math.Round(worstSlopeZ))}, {w.Regions.Weights(slopeX, worstSlopeZ).Get(0)})", worstSlope <= 0.04);
        Check($"seed {seed}: water under the road stays under it (rivers 3 m, creeks 0.5 m), but at fords ({fords} samples)", roadWet == 0 || roadWorst <= 0);
        Check($"seed {seed}: a ford's water is at most {Water.FordDepth} m deep over its dip (0.15 m for the road's slope; worst {F(fordWorst)} m over, at {F(fordWorstZ / 1000)} km)", fordWorst <= 0.15);
        Check($"seed {seed}: a ford's dip is never steeper than 12 % ({F(dipGrade * 100)} %)", dipGrade <= 0.12);
    }

    static void RoadAndRegions(int seed)
    {
        var w = new World(seed);
        const double from = -1000000, to = 1000000, step = 100;
        var regions = new List<double>(); var stretches = new List<double>();
        Biome rcur = Biome.Count, cur = Biome.Count; double rstart = from, start = from;
        double prevRoad = w.RoadHeight(0, from), maxGrade = 0, maxGradeAt = 0, worstWall = double.MinValue, worstWallAt = 0;
        int bridges = 0; double bridgeStart = double.NaN, longestBridge = 0, longestAt = 0;
        for (double z = from; z <= to; z += step)
        {
            var rw = w.Regions.RegionWeights(0, z);
            if (rw.Own != rcur) { if (rcur != Biome.Count) regions.Add((z - rstart) / 1000); rcur = rw.Own; rstart = z; }
            var bw = w.Regions.Weights(0, z);
            Seen[bw.Own] = Seen.TryGetValue(bw.Own, out int n) ? n + 1 : 1;
            if (bw.Own != cur) { if (cur != Biome.Count) stretches.Add((z - start) / 1000); cur = bw.Own; start = z; }

            double road = w.RoadHeight(0, z);
            double grade = Math.Abs(road - prevRoad) / step;
            // (in the Extreme Peaks the road is planned, RouteChecks; this straight line is not its road)
            // (nor on links the Router plans, the forests' and plains' too: RouteChecks holds those to 8 %)
            double lz0 = Math.Floor((z - step) / 3000) * 3000;
            bool plannedLink = w.Routes.Wants(0, lz0, 0, lz0 + 3000) || w.Routes.Wants(0, Math.Floor(z / 3000) * 3000, 0, Math.Floor(z / 3000) * 3000 + 3000);
            if (grade > maxGrade && !plannedLink && bw.Of(Biome.ExtremePeaks) < 0.02 && w.Regions.Weights(0, z - step).Of(Biome.ExtremePeaks) < 0.02) { maxGrade = grade; maxGradeAt = z; }
            prevRoad = road;

            // every 25 m: where the ground is not pulled to the road (a bridge), it must not stand above the road
            for (double zz = z; zz < z + step; zz += 25)
            {
                double blend = w.RoadBlend(0, zz);
                double r = w.RoadHeight(0, zz), g = w.Height(0, zz);
                if (blend < 0.5 && g - r > worstWall) { worstWall = g - r; worstWallAt = zz; }
            }
            bool bridge = w.Bridge(0, z);
            if (bridge && double.IsNaN(bridgeStart)) bridgeStart = z;
            if (!bridge && !double.IsNaN(bridgeStart)) { bridges++; if (z - bridgeStart > longestBridge) longestAt = bridgeStart; longestBridge = Math.Max(longestBridge, z - bridgeStart); bridgeStart = double.NaN; }
        }
        regions.Sort(); stretches.Sort();
        double med = regions[regions.Count / 2], p90 = regions[regions.Count * 9 / 10];
        if (print) Console.WriteLine($"  seed {seed}: regions {regions.Count}, median {F(med)} km, 90% {F(p90)} km, max {F(regions.Last())} km; stretches median {F(stretches[stretches.Count / 2])} km, shortest {F(stretches[0])} km; road grade max {F(maxGrade * 100)}% at {F(maxGradeAt / 1000)} km; bridges {bridges}, longest {F(longestBridge)} m at {F(longestAt / 1000)} km; ground above a bridged road at most {F(worstWall)} m at {F(worstWallAt / 1000)} km");
        // large biomes, a drive spends 30-40 km in one; small ones come as 5-10 km patches
        Check($"seed {seed}: regions along the road are 20-45 km at the median", med >= 20 && med <= 45);
        Check($"seed {seed}: nine in ten regions shorter than 60 km", p90 < 60);
        Check($"seed {seed}: main road never steeper than 12% over 100 m", maxGrade <= 0.12);
        Check($"seed {seed}: no ground above the road where it is bridged", worstWall <= 2);
        Check($"seed {seed}: bridges at most 1 km long", longestBridge <= 1000);
        RoadSide(seed, w);
        RoadEdge(seed, w);
        RouteChecks(seed);
        WaterChecks(seed, w);
    }

    static void EveryBiome()
    {
        var missing = new List<string>();
        for (var b = Biome.Hills; b < Biome.Count; b++) if (!Seen.ContainsKey(b)) missing.Add(b.ToString());
        if (print) Console.WriteLine("  along the roads of all seeds (100 m samples): " + string.Join(", ", Seen.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + " " + kv.Value)));
        Check("every biome is on the main road of one of the test seeds" + (missing.Count > 0 ? " (missing " + string.Join(", ", missing) + ")" : ""), missing.Count == 0);
    }

    /// No breaks in the ground: 2 cm apart it differs by at most 0.4 m (a slope of 20:1). A break (a weight or a cut that
    /// jumps) shows as metres at any spacing; the steepest wanted ground, the canyons' stepped walls, as centimetres.
    /// Random points within 30 km of the road, borders and canyon rims included.
    /// Crossroads worlds (side roads every way): the road layer, averaged over a disc, keeps any road gentle, north-south
    /// and east-west: at most 12 % over 100 m along lines both ways, 300 km each.
    static void CrossroadsGrades(int seed)
    {
        var w = new World(seed) { Crossroads = true };
        double worst = 0, wx = 0, wz = 0;
        for (int k = 0; k < 2; k++)
        {
            double prev = double.NaN;
            for (double s = -150000; s <= 150000; s += 100)
            {
                double x = k == 0 ? 3000 : s, z = k == 0 ? s : 4000;
                double h = w.RoadHeight(x, z);
                if (!double.IsNaN(prev)) { double g = Math.Abs(h - prev) / 100; if (g > worst) { worst = g; wx = x; wz = z; } }
                prev = h;
            }
        }
        if (print) Console.WriteLine($"  seed {seed}: crossroads road grade at most {F(worst * 100)} % (at {F(wx / 1000)}, {F(wz / 1000)} km)");
        Check($"seed {seed}: crossroads roads no steeper than 12 % over 100 m, both ways", worst <= 0.12);
    }

    /// No break in the ground: a jump is as big over 1 cm as over 2 cm, a slope twice as big over 2 cm. Since the canyon
    /// walls have real cliff faces (2026-12-09) a fixed limit per 2 cm can't tell them apart (a sheer face is 0.44 m
    /// per 2 cm), so: the part of the 2 cm step that isn't slope at most 0.1 m, and no ground steeper than 30 in 1.
    static void Smooth(int seed)
    {
        var w = new World(seed);
        var rnd = new Random(seed);
        double worstJump = 0, worstSlope = 0; double wx = 0, wz = 0;
        for (int i = 0; i < 40000; i++)
        {
            double x = (rnd.NextDouble() - 0.5) * 60000, z = (rnd.NextDouble() - 0.5) * 2000000;
            double h = w.Height(x, z);
            foreach (var (ax, az) in new[] { (1.0, 0.0), (0.0, 1.0) })
            {
                double d1 = w.Height(x + ax * 0.01, z + az * 0.01) - h, d2 = w.Height(x + ax * 0.02, z + az * 0.02) - h;
                double jump = Math.Abs(d2 - 2 * d1);
                if (jump > worstJump) { worstJump = jump; wx = x; wz = z; }
                worstSlope = Math.Max(worstSlope, Math.Abs(d2) / 0.02);
            }
        }
        if (print) Console.WriteLine($"  seed {seed}: largest jump {F(worstJump)} m at ({F(wx)}, {F(wz)}), {w.Regions.Weights(wx, wz).Own}; steepest {F(worstSlope)} in 1");
        Check($"seed {seed}: no break in the ground (a jump of at most 0.1 m, no slope over 30 in 1)", worstJump <= 0.1 && worstSlope <= 30);
    }
}
