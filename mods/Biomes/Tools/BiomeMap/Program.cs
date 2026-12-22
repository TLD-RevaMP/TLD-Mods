using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Biomes.Core;

/// Draws a Biomes world off-game: `BiomeMap <seed> <outdir>`.
///   map-<seed>.png        the biome regions around the main road (x -40..40 km, z -120..120 km, north up), shaded by height
///   <biome>-<seed>.png    a 6 x 6 km close-up of each biome near the road, shaded by height
///   stats-<seed>.txt      biome stretches along the main road, road grades, canyon crossings, timing
/// Off-game the main road is the straight line x = 0, and "today's hills" use an approximation of the game's noise.
static class Program
{
    static readonly Dictionary<Biome, (int r, int g, int b)> Colour = new()
    {
        [Biome.Hills] = (120, 145, 85), [Biome.Forest] = (40, 95, 45), [Biome.Dunes] = (230, 195, 125),
        [Biome.Mesas] = (195, 115, 75), [Biome.SaltFlat] = (238, 238, 228), [Biome.CanyonLand] = (170, 85, 45),
        [Biome.Mountains] = (135, 135, 140), [Biome.Prairie] = (185, 190, 95), [Biome.Badlands] = (110, 100, 105),
        [Biome.Taiga] = (95, 130, 125), [Biome.WinterForest] = (200, 215, 225), [Biome.Swamp] = (70, 95, 60),
    };

    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "probe")
        {
            // probe <seed> <x> <z0> <z1> <step>: weights and heights along a line of constant x
            var pw = new World(int.Parse(args[1], CultureInfo.InvariantCulture));
            double px = double.Parse(args[2], CultureInfo.InvariantCulture);
            for (double z = double.Parse(args[3], CultureInfo.InvariantCulture); z <= double.Parse(args[4], CultureInfo.InvariantCulture); z += double.Parse(args[5], CultureInfo.InvariantCulture))
            {
                var bw = pw.Regions.Weights(px, z);
                var parts = Enumerable.Range(0, bw.Count).Select(k => $"{bw.Get(k)} {bw.Weight(k):0.00} ({pw.Forms.Landform(bw.Get(k), px, z, Math.Abs(px)):0})");
                Console.WriteLine($"z {z:0} region {pw.Regions.RegionWeights(px, z).Own} own {bw.Own} border {bw.BorderDistance:0} land {pw.Landform(px, z, bw):0.0} h {pw.Height(px, z, bw):0.0} road {pw.RoadHeight(px, z):0.0} blend {pw.RoadBlend(px, z):0.00} | {string.Join(", ", parts)}");
            }
            return 0;
        }
        if (args.Length > 0 && args[0] == "bridges")
        {
            // bridges <seed> <z0> <z1>: the bridged stretches of the main road (x = 0): where, how long, how deep
            var bw2 = new World(int.Parse(args[1], CultureInfo.InvariantCulture));
            double z0 = double.Parse(args[2], CultureInfo.InvariantCulture), z1 = double.Parse(args[3], CultureInfo.InvariantCulture);
            double start = double.NaN, deep = 0;
            for (double z = z0; z <= z1; z += 5)
            {
                bool b = bw2.Bridge(0, z);
                if (b) { if (double.IsNaN(start)) { start = z; deep = 0; } deep = Math.Max(deep, bw2.RoadHeight(0, z) - bw2.Height(0, z)); }
                else if (!double.IsNaN(start)) { Console.WriteLine($"z {start:0}-{z:0} length {z - start:0} m, deepest {deep:0} m, biome {bw2.Regions.Weights(0, start).Own}"); start = double.NaN; }
            }
            return 0;
        }
        if (args.Length > 0 && args[0] == "roadat")
        {
            // roadat <seed> <x> <z> <r0> <r1> <step>: height at x/z if the main road ran along x = r (game roads wander)
            var rw = new World(int.Parse(args[1], CultureInfo.InvariantCulture));
            double qx = double.Parse(args[2], CultureInfo.InvariantCulture), qz = double.Parse(args[3], CultureInfo.InvariantCulture);
            for (double r = double.Parse(args[4], CultureInfo.InvariantCulture); r <= double.Parse(args[5], CultureInfo.InvariantCulture); r += double.Parse(args[6], CultureInfo.InvariantCulture))
            {
                double rr = r;
                rw.RoadDistance = (x, z) => Math.Abs(x - rr);
                Console.WriteLine($"road at x {r:0}: h {rw.Height(qx, qz):0.00} road {rw.RoadHeight(qx, qz):0.00}");
            }
            return 0;
        }
        if (args.Length > 0 && args[0] == "grid")
        {
            // grid <seed>: heights at the points Probe.Grid reads in the game (to the last bit), for comparing
            var gw = new World(int.Parse(args[1], CultureInfo.InvariantCulture));
            double[] gxs = { -12000, -6000, -800, 300, 6000, 12000 }, gzs = { -60000, 0, 5000, 20000, 50000, 100000, 250000, 400000 };
            foreach (var z in gzs)
                foreach (var x in gxs)
                {
                    var bw = gw.Regions.Weights(x, z);
                    Console.WriteLine(string.Join(" ", new[] { x, z, gw.Height(x, z, bw), gw.RoadHeight(x, z) }.Select(v => v.ToString("R", CultureInfo.InvariantCulture))) + " " + bw.Own + " " + bw.Of(Biome.Hills).ToString("R", CultureInfo.InvariantCulture));
                }
            return 0;
        }
        if (args.Length > 0 && args[0] == "spots")
        {
            // spots <seed>: for each biome the first place north of the start where the road (x = 0) is well inside it
            var sw2 = new World(int.Parse(args[1], CultureInfo.InvariantCulture));
            var found = new Dictionary<Biome, double>();
            for (double z = 2000; z < 1500000 && found.Count < (int)Biome.Count; z += 250)
            {
                var bw = sw2.Regions.Weights(0, z);
                if (found.ContainsKey(bw.Own) || bw.BorderDistance < 1500) continue;
                found[bw.Own] = z;
            }
            foreach (var kv in found.OrderBy(k => k.Value)) Console.WriteLine($"{kv.Key} {kv.Value:0}");
            return 0;
        }
        if (args.Length > 0 && args[0] == "water")
        {
            // water <seed> <outdir>: a 24 x 60 km strip along the road at 30 m, then close-ups of the first lake and
            // the first river crossing of the road north of the start
            var ww = new World(int.Parse(args[1], CultureInfo.InvariantCulture));
            string wd = args.Length > 2 ? args[2] : ".";
            Directory.CreateDirectory(wd);
            Render(ww, Path.Combine(wd, $"water-strip-{args[1]}.png"), -12000, 0, 30, 800, 2000, true, out _);
            for (double z = 0; z < 400000; z += 100)
                if (ww.Waters.RiverUnder(0, z, ww.Regions.Weights(0, z)) > 0.5)
                {
                    Render(ww, Path.Combine(wd, $"water-crossing-{args[1]}.png"), -1500, z - 1500, 3.75, 800, 800, true, out _);
                    Console.WriteLine($"river crossing at z {z:0}: level {ww.Waters.RiverLevel(0, z, 0):0.0} road {ww.RoadHeight(0, z):0.0} bed {ww.Height(0, z):0.0} bridge {ww.Bridge(0, z, 4)}");
                    break;
                }
            for (int j = 0; j < 30; j++)
            {
                bool done = false;
                for (int i = -2; i <= 1 && !done; i++)
                {
                    var l = ww.Waters.LakeOf(i, j);
                    if (!l.Exists) continue;
                    Render(ww, Path.Combine(wd, $"water-lake-{args[1]}.png"), l.X - 3000, l.Z - 3000, 7.5, 800, 800, false, out var lh);
                    Console.WriteLine($"lake at {l.X:0} {l.Z:0}: radius {l.Radius:0}, level {l.Level:0.0}, depth {l.Depth:0.0}, ground {lh.Min():0}..{lh.Max():0}, road {ww.RoadDistance(l.X, l.Z):0} m away");
                    done = true;
                }
                if (done) break;
            }
            int lakes = 0; for (int j = -30; j < 30; j++) for (int i = -3; i <= 2; i++) if (ww.Waters.LakeOf(i, j).Exists) lakes++;
            Console.WriteLine($"lakes within ~50 km of the road over 1080 km: {lakes}");
            return 0;
        }
        if (args.Length > 0 && args[0] == "patches")
        {
            // patches <seed>: how many patch cells near the main road hold a patch, and of what
            var pw = new World(int.Parse(args[1], CultureInfo.InvariantCulture));
            var count = new Dictionary<Biome, int>(); int cells = 0, gated = 0, nearBorder = 0;
            for (int j = -125; j < 125; j++)
                for (int i = -1; i <= 0; i++)
                {
                    cells++;
                    var b = pw.Regions.PatchAt(i, j);
                    if (b != Biome.Count) { count.TryGetValue(b, out int c); count[b] = c + 1; }
                }
            Console.WriteLine($"{cells} patch cells along the road: " + string.Join(", ", count.Select(kv => $"{kv.Key} {kv.Value}")));
            return 0;
        }
        int seed = args.Length > 0 ? int.Parse(args[0], CultureInfo.InvariantCulture) : 12345;
        string dir = args.Length > 1 ? args[1] : ".";
        Directory.CreateDirectory(dir);
        var world = new World(seed);
        var report = new StringBuilder();
        report.AppendLine($"Biomes world, seed {seed} (off-game: main road = straight line x = 0; today's hills approximated)");

        var sw = Stopwatch.StartNew();
        Render(world, Path.Combine(dir, $"map-{seed}.png"), -40000, -120000, 100, 800, 2400, true, out _);
        report.AppendLine($"map: 800 x 2400 samples at 100 m in {sw.ElapsedMilliseconds} ms");

        RoadStats(world, report);
        Closeups(world, seed, dir, report);
        Timing(world, report);
        File.WriteAllText(Path.Combine(dir, $"stats-{seed}.txt"), report.ToString());
        Console.Write(report);
        return 0;
    }

    /// Height-shaded picture of an area: biome colour (blended by weight) times light from the north-west.
    static void Render(World w, string path, double x0, double z0, double step, int nx, int nz, bool road, out double[] heights)
    {
        var h = new double[nx * nz];
        var col = new (double r, double g, double b)[nx * nz];
        var wet = new double[nx * nz];
        Parallel.For(0, nz, j =>
        {
            for (int i = 0; i < nx; i++)
            {
                double x = x0 + i * step, z = z0 + j * step;
                var bw = w.Regions.Weights(x, z);
                h[j * nx + i] = w.Height(x, z, bw);
                double r = 0, g = 0, b = 0;
                for (int k = 0; k < bw.Count; k++) { var c = Colour[bw.Get(k)]; r += c.r * bw.Weight(k); g += c.g * bw.Weight(k); b += c.b * bw.Weight(k); }
                col[j * nx + i] = (r, g, b);
                double level = w.WaterLevel(x, z);
                wet[j * nx + i] = double.IsNaN(level) ? -1 : level - h[j * nx + i];
            }
        });
        heights = h;
        var px = new byte[nx * nz * 3];
        for (int j = 0; j < nz; j++)
            for (int i = 0; i < nx; i++)
            {
                double hx = h[j * nx + Math.Min(i + 1, nx - 1)] - h[j * nx + Math.Max(i - 1, 0)];
                double hz = h[Math.Min(j + 1, nz - 1) * nx + i] - h[Math.Max(j - 1, 0) * nx + i];
                // normal of the surface, light from the north-west and above
                double ex = -hx / (2 * step), ez = -hz / (2 * step);
                double len = Math.Sqrt(ex * ex + ez * ez + 1);
                double light = (ex * -0.5 + ez * 0.5 + 0.7) / (len * Math.Sqrt(0.5 * 0.5 + 0.5 * 0.5 + 0.7 * 0.7));
                double shade = 0.45 + 0.55 * Math.Clamp(light, 0, 1);
                var c = col[j * nx + i];
                int row = nz - 1 - j;                       // north (+z) up
                int o = (row * nx + i) * 3;
                if (road && Math.Abs(x0 + i * step) < step * 0.6) { px[o] = 40; px[o + 1] = 40; px[o + 2] = 40; continue; }
                if (wet[j * nx + i] > 0)
                {
                    // water: blue, darker with depth
                    double d = Math.Clamp(wet[j * nx + i] / 8, 0, 1);
                    px[o] = (byte)(60 - 40 * d); px[o + 1] = (byte)(120 - 60 * d); px[o + 2] = (byte)(200 - 50 * d);
                    continue;
                }
                px[o] = (byte)Math.Clamp(c.r * shade, 0, 255);
                px[o + 1] = (byte)Math.Clamp(c.g * shade, 0, 255);
                px[o + 2] = (byte)Math.Clamp(c.b * shade, 0, 255);
            }
        Png.Write(path, nx, nz, px);
    }

    /// Along the main road: how long each biome lasts, how steep the road's ground gets, where canyons cross.
    static void RoadStats(World w, StringBuilder report)
    {
        const double step = 100, from = -1000000, to = 1000000;
        var runs = new List<(Biome b, double km)>(); var starts = new List<double>();
        Biome cur = Biome.Count; double start = from;
        var steep = new Dictionary<Biome, int>(); var steepAt = new List<string>();
        double maxGrade = 0; var grades = new List<double>();
        double prevLand = w.RoadHeight(0, from);
        var crossings = new List<(double z, double width, double depth)>();
        double cutStart = double.NaN, cutDepth = 0; int descentSteps = 0;
        for (double z = from; z <= to; z += step)
        {
            var bw = w.Regions.Weights(0, z);
            Biome b = bw.Own;
            if (b != cur) { if (cur != Biome.Count) { runs.Add((cur, (z - start) / 1000)); starts.Add(start); } cur = b; start = z; }
            double land = w.RoadHeight(0, z);
            double g = Math.Abs(land - prevLand) / step;
            grades.Add(g); maxGrade = Math.Max(maxGrade, g); prevLand = land;
            if (g > 0.12) { steep.TryGetValue(b, out int c); steep[b] = c + 1; if (steepAt.Count < 8) steepAt.Add($"{z / 1000:0.0} km {b} {g * 100:0}%"); }
            // a bridge: the ground under the road drops away and is not pulled up to it
            bool bridge = land - w.Height(0, z, bw) > 8 && w.RoadBlend(0, z) < 0.5;
            if (bridge) { if (double.IsNaN(cutStart)) { cutStart = z; cutDepth = 0; } cutDepth = Math.Max(cutDepth, land - w.Height(0, z, bw)); }
            else if (!double.IsNaN(cutStart)) { crossings.Add((cutStart, z - cutStart, cutDepth)); cutStart = double.NaN; }
            // a descent: the road itself goes down into a main canyon
            w.Forms.CanyonCuts(0, z, w.RoadDistance(0, z), out double mainCut, out _);
            if (mainCut * Noise.SmoothStep(0.5, 0.95, bw.Of(Biome.CanyonLand)) > 15) descentSteps++;
        }
        runs.Add((cur, (to - start) / 1000)); starts.Add(start);
        report.AppendLine($"\nalong the main road, z -1000..1000 km: {runs.Count} stretches (merged regions of one biome)");
        var lens = runs.Select(r => r.km).OrderBy(v => v).ToList();
        report.AppendLine($"  stretch km: min {lens.First():0.0}, 10% {Pct(lens, 0.1):0.0}, median {Pct(lens, 0.5):0.0}, 90% {Pct(lens, 0.9):0.0}, max {lens.Last():0.0}");
        foreach (var g in runs.GroupBy(r => r.b).OrderByDescending(g => g.Sum(r => r.km)))
            report.AppendLine($"  {g.Key,-10} {g.Sum(r => r.km) / 20:0.0}% of the road, {g.Count()} stretches, median {Pct(g.Select(r => r.km).OrderBy(v => v).ToList(), 0.5):0.0} km");
        int sameTwice = 0;
        for (int i = 1; i < runs.Count; i++) if (runs[i].b == runs[i - 1].b) sameTwice++;
        report.AppendLine($"  same biome twice in a row: {sameTwice}");
        report.AppendLine("  driving north from the start: " + string.Join(", ", runs.Select((r, i) => (r, z: starts[i])).Where(t => t.z + t.r.km * 1000 > 0).Take(14).Select(t => $"{t.r.b} {t.r.km:0.0} km")));
        // the large regions alone (patches left out), and the patches on their own
        var regionRuns = new List<double>(); Biome rcur = Biome.Count; double rstart = from;
        var patchRuns = new List<double>(); double pstart = double.NaN;
        for (double z = from; z <= to; z += step)
        {
            var rw = w.Regions.RegionWeights(0, z);
            if (rw.Own != rcur) { if (rcur != Biome.Count) regionRuns.Add((z - rstart) / 1000); rcur = rw.Own; rstart = z; }
            bool inPatch = w.Regions.Weights(0, z).Own != rw.Own;
            if (inPatch && double.IsNaN(pstart)) pstart = z;
            else if (!inPatch && !double.IsNaN(pstart)) { patchRuns.Add((z - pstart) / 1000); pstart = double.NaN; }
        }
        regionRuns.Sort(); patchRuns.Sort();
        report.AppendLine($"  regions alone: {regionRuns.Count}, km: 10% {Pct(regionRuns, 0.1):0.0}, 25% {Pct(regionRuns, 0.25):0.0}, median {Pct(regionRuns, 0.5):0.0}, 75% {Pct(regionRuns, 0.75):0.0}, 90% {Pct(regionRuns, 0.9):0.0}, max {regionRuns.Last():0.0}");
        report.AppendLine($"  patches crossed: {patchRuns.Count} (one every {2000.0 / Math.Max(1, patchRuns.Count):0} km), km: median {Pct(patchRuns, 0.5):0.0}, max {(patchRuns.Count > 0 ? patchRuns.Last() : 0):0.0}");
        grades.Sort();
        report.AppendLine($"  ground grade over 100 m (landform layer): median {Pct(grades, 0.5) * 100:0.0}%, 99% {Pct(grades, 0.99) * 100:0.0}%, max {maxGrade * 100:0.0}%");
        report.AppendLine($"  100 m steps steeper than 12%: " + string.Join(", ", steep.Select(kv => $"{kv.Key} {kv.Value}")) + " | first: " + string.Join("; ", steepAt));
        report.AppendLine($"  road height (averaged over {2 * World.RoadSpan:0} m) grade above: the road layer");
        report.AppendLine($"  bridges: {crossings.Count}, lengths m: median {Pct(crossings.Select(c => c.width).OrderBy(v => v).ToList(), 0.5):0}, max {(crossings.Count > 0 ? crossings.Max(c => c.width) : 0):0}; drop max {(crossings.Count > 0 ? crossings.Max(c => c.depth) : 0):0} m");
        foreach (var c in crossings.Take(8)) report.AppendLine($"    at z {c.z / 1000:0.0} km: {c.width:0} m long, {c.depth:0} m drop");
        report.AppendLine($"  road inside main canyons (descents): {descentSteps * step / 1000:0.0} km of road");
    }

    static double Pct(List<double> sorted, double p) => sorted.Count == 0 ? 0 : sorted[Math.Min(sorted.Count - 1, (int)(p * sorted.Count))];

    /// A 6 x 6 km close-up of each biome: the nearest spot to the start, within 25 km of the road, deep inside a region.
    static void Closeups(World w, int seed, string dir, StringBuilder report)
    {
        report.AppendLine("\nclose-ups (6 x 6 km at 7.5 m):");
        for (var b = Biome.Hills; b < Biome.Count; b++)
        {
            bool found = false;
            for (double r = 0; r < 600000 && !found; r += 3000)
                foreach (double z in new[] { r, -r })
                {
                    for (double x = -24000; x <= 24000 && !found; x += 3000)
                    {
                        var bw = w.Regions.Weights(x, z);
                        if (bw.Own != b || bw.BorderDistance < (b == Biome.SaltFlat || b == Biome.Mesas || b == Biome.Hills ? 1500 : 3500)) continue;
                        string name = $"{b.ToString().ToLowerInvariant()}-{seed}.png";
                        Render(w, Path.Combine(dir, name), x - 3000, z - 3000, 7.5, 800, 800, false, out var hs);
                        report.AppendLine($"  {b,-10} centre x {x / 1000:0} km z {z / 1000:0} km, height {hs.Min():0}..{hs.Max():0} m -> {name}");
                        found = true;
                    }
                    if (found) break;
                }
            if (!found) report.AppendLine($"  {b,-10} not found within 600 km of the start");
        }
    }

    /// The cost of one height sample (single thread), the number the game pays per terrain vertex.
    static void Timing(World w, StringBuilder report)
    {
        var rnd = new Random(1);
        int n = 200000;
        double sink = 0;
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < n; i++) sink += w.Height(rnd.NextDouble() * 200000 - 100000, rnd.NextDouble() * 200000 - 100000);
        double us = sw.Elapsed.TotalMilliseconds * 1000 / n;
        report.AppendLine($"\none height sample: {us:0.00} us (single thread, uncached){(sink == 0.5 ? "" : "")}");
    }
}

/// A minimal PNG writer (8-bit RGB).
static class Png
{
    public static void Write(string path, int w, int h, byte[] rgb)
    {
        using var fs = File.Create(path);
        fs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var ihdr = new byte[13];
        Be(ihdr, 0, w); Be(ihdr, 4, h); ihdr[8] = 8; ihdr[9] = 2;
        Chunk(fs, "IHDR", ihdr);
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true))
            for (int y = 0; y < h; y++) { z.WriteByte(0); z.Write(rgb, y * w * 3, w * 3); }
        Chunk(fs, "IDAT", ms.ToArray());
        Chunk(fs, "IEND", Array.Empty<byte>());
    }

    static void Be(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

    static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; Be(len, 0, data.Length); s.Write(len);
        var t = Encoding.ASCII.GetBytes(type); s.Write(t); s.Write(data);
        uint c = Crc(Crc(0xFFFFFFFFu, t), data) ^ 0xFFFFFFFFu;
        var cb = new byte[4]; Be(cb, 0, (int)c); s.Write(cb);
    }

    static uint[] _table;
    static uint Crc(uint c, byte[] data)
    {
        if (_table == null)
        {
            _table = new uint[256];
            for (uint n = 0; n < 256; n++) { uint k = n; for (int i = 0; i < 8; i++) k = (k & 1) != 0 ? 0xEDB88320u ^ (k >> 1) : k >> 1; _table[n] = k; }
        }
        foreach (byte b in data) c = _table[(c ^ b) & 0xFF] ^ (c >> 8);
        return c;
    }
}
