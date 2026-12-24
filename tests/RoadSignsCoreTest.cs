using System;
using System.Collections.Generic;
using RoadSigns.Core;

// The road signs' route maths on hand-made road networks (no game): which way a route goes on at a dot, where it ends
// (back on the main road, at another road, a dead end, too far), its length, the main road's own length between the
// same two points (the saving), the next junction, places, and waiting for road chunks that aren't loaded.
// dotnet run --project tests/RoadSignsCoreTest.csproj
static class RoadSignsCoreTest
{
    static int fails, checks;
    static void Check(bool ok, string what) { checks++; if (!ok) { fails++; Console.WriteLine("FAIL " + what); } else Console.WriteLine("PASS " + what); }
    static bool Near(double a, double b, double tol = 1.0) => Math.Abs(a - b) <= tol;

    // dots: id -> position; every dot in chunk (0, 0) unless put elsewhere
    static readonly Dictionary<long, (double x, double z)> P = new Dictionary<long, (double, double)>();
    static readonly Dictionary<long, (int, int)> ChunkOf = new Dictionary<long, (int, int)>();
    static long Dot(long id, double x, double z, int ci = 0, int cj = 0) { P[id] = (x, z); ChunkOf[id] = (ci, cj); return id; }

    /// a link from a to b: straight, or bowed sideways by `bow` metres in its middle, points every 10 m
    static Link L(long a, long b, bool main = false, double bow = 0, int places = 0)
    {
        var (ax, az) = P[a]; var (bx, bz) = P[b];
        double len = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
        int n = Math.Max(1, (int)(len / 10));
        double nx = -(bz - az) / len, nz = (bx - ax) / len;
        var path = new double[(n + 1) * 2];
        for (int k = 0; k <= n; k++)
        {
            double t = (double)k / n, s = Math.Sin(t * Math.PI) * bow;
            path[k * 2] = ax + (bx - ax) * t + nx * s; path[k * 2 + 1] = az + (bz - az) * t + nz * s;
        }
        double l = 0;
        for (int k = 1; k <= n; k++) l += Math.Sqrt(Math.Pow(path[k * 2] - path[k * 2 - 2], 2) + Math.Pow(path[k * 2 + 1] - path[k * 2 - 1], 2));
        return new Link { A = a, B = b, Main = main, Length = l, Path = path, Places = places };
    }

    static (int, int)[] Around(int i, int j)
    {
        var a = new List<(int, int)>();
        for (int di = -1; di <= 1; di++) for (int dj = -1; dj <= 1; dj++) a.Add((i + di, j + dj));
        return a.ToArray();
    }

    static RoadGraph Graph(IEnumerable<Link> links, params (int, int)[] chunks)
    {
        var g = new RoadGraph(id => ChunkOf[id]);
        var byChunk = new Dictionary<(int, int), List<Link>>();
        foreach (var l in links)
        {
            var c = ChunkOf[l.A];
            if (!byChunk.TryGetValue(c, out var list)) byChunk[c] = list = new List<Link>();
            list.Add(l);
        }
        foreach (var c in chunks)
        {
            var nodes = new List<(long, double, double, bool)>();
            foreach (var kv in P) if (ChunkOf[kv.Key] == c) nodes.Add((kv.Key, kv.Value.x, kv.Value.z, false));
            g.AddChunk(c.Item1, c.Item2, nodes, byChunk.TryGetValue(c, out var ls) ? ls : new List<Link>());
        }
        return g;
    }

    static int Main()
    {
        // the main road: north from (0, 0), a bend out west between 5 and 15 km (so a side road east of it is shorter)
        long m0 = Dot(1, 0, 0), m1 = Dot(2, 0, 5000), m2 = Dot(3, -4000, 10000), m3 = Dot(4, 0, 15000), m4 = Dot(5, 0, 20000);
        var main = new[] { L(m0, m1, true, places: 1), L(m1, m2, true, places: 2), L(m2, m3, true), L(m3, m4, true) };
        // 1. a shortcut: from m1 east of the bend to s1, straight on to m3; a road leaves at s1 too (a junction)
        long s1 = Dot(10, 1500, 10000), s1x = Dot(11, 6000, 10500);
        var sc1 = L(m1, s1, places: 3); var sc2 = L(s1, m3, places: 1); var sx = L(s1, s1x);
        // 2. a road west from m0 that meets a crossing road and stops there (no straight way on)
        long w1 = Dot(20, -3000, 0), w2 = Dot(21, -6000, 0), w3 = Dot(22, -6000, 3000), w5 = Dot(23, -6000, -3000), w4 = Dot(24, -3000, 4000);
        var ww1 = L(m0, w1); var ww2 = L(w1, w2); var ww3 = L(w2, w3); var ww5 = L(w2, w5); var ww4 = L(w1, w4);
        // 3. a dead end east of m3
        long d1 = Dot(30, 3000, 15500);
        var dd = L(m3, d1, places: 2);
        // 4. a road east from m4 that goes on and on
        long e1 = Dot(40, 12000, 20000), e2 = Dot(41, 24000, 20500), e3 = Dot(42, 36000, 20000), e4 = Dot(43, 48000, 20000);
        var ee = new[] { L(m4, e1), L(e1, e2), L(e2, e3), L(e3, e4) };
        // 5. a loop: from m3 west, back onto the main road south at m1... (bowed so it leaves m3 heading west)
        long lp = Dot(50, -7000, 8000);
        var lp1 = L(m3, lp, bow: 500); var lp2 = L(lp, m1, bow: -300);
        var all = new List<Link>(main) { sc1, sc2, sx, ww1, ww2, ww3, ww5, ww4, dd, lp1, lp2 };
        all.AddRange(ee);
        var g = Graph(all, Around(0, 0));
        foreach (var l in main) { }   // main dots are marked by their main links
        Check(g.OnMain(m2) && !g.OnMain(s1), "dots on the main road are known from its links");

        var a = Routes.Follow(g, m1, sc1);
        double route1 = main[1].Length + main[2].Length;
        Check(a.End == RouteEnd.Rejoins && a.Rejoin == m3, "the shortcut rejoins the main road at m3");
        Check(Near(a.Length, sc1.Length + sc2.Length), $"its length is its links' ({a.Length:F0} m)");
        Check(Near(a.Route1, route1) && a.Route1Dir == 1, $"the main road between the two: {a.Route1:F0} m, north");
        Check(a.Saving > 2000 && Near(a.Saving, route1 - a.Length), $"saves {a.Saving:F0} m");
        Check(Near(a.NextJunction, sc1.Length), "the next junction is s1, where another road leaves");
        Check(a.Places == 4 && a.Route1Places == 2, $"places: {a.Places} on it, {a.Route1Places} on the main road between");
        Check(a.Links.Count == 2 && a.Id == (Math.Min(m1, s1), Math.Max(m1, s1)), "its links in order; its identity the smallest link");
        var back = Routes.Follow(g, m3, sc2);
        Check(back.End == RouteEnd.Rejoins && back.Rejoin == m1 && back.Id == a.Id && back.Route1Dir == -1, "from the other end: the same route (same identity), rejoining south");

        var b = Routes.Follow(g, m0, ww1);
        Check(b.End == RouteEnd.EndsAtRoad, "the west road stops at the crossing road (no way on within 50 degrees)");
        Check(Near(b.Length, ww1.Length + ww2.Length) && Near(b.NextJunction, ww1.Length), $"after {b.Length:F0} m; its first junction at w1");
        Check(double.IsNaN(b.Saving), "no saving for a road that doesn't rejoin");

        var c = Routes.Follow(g, m3, dd);
        Check(c.End == RouteEnd.DeadEnd && Near(c.Length, dd.Length) && c.Places == 2 && double.IsNaN(c.NextJunction), "a dead end: its length and places, no junction");

        var e = Routes.Follow(g, m4, ee[0]);
        Check(e.End == RouteEnd.NoReturn, "the east road goes too far from the main road: no return");

        var f = Routes.Follow(g, m3, lp1);
        Check(f.End == RouteEnd.Rejoins && f.Rejoin == m1 && f.Route1Dir == -1, "the loop comes back onto the main road south of where it left");

        // the pairing: four roads at a dot, two straight lines through it
        long x0 = Dot(60, 50000, 50000), xa = Dot(61, 50000, 53000), xb = Dot(62, 50000, 47000), xc = Dot(63, 53000, 50300), xd = Dot(64, 47000, 49800);
        var la = L(x0, xa); var lb = L(x0, xb); var lc = L(x0, xc); var ld = L(x0, xd);
        var gx = new RoadGraph(id => ChunkOf[id]);
        gx.AddChunk(0, 0, new[] { (x0, 50000.0, 50000.0, false) }, new[] { la, lb, lc, ld });
        Check(Routes.Continue(gx, x0, la) == lb && Routes.Continue(gx, x0, lb) == la && Routes.Continue(gx, x0, lc) == ld, "a crossroads pairs the two straight lines");

        // a chunk not loaded yet: the walk waits and says which
        long far1 = Dot(70, 9000, 25000, 1, 2);
        var lf = L(m4, far1);
        var gp = Graph(new List<Link>(main) { lf }, Around(0, 0));
        var p = Routes.Follow(gp, m4, lf);
        Check(p.End == RouteEnd.Pending && p.Need == (1, 2), $"a road into an unloaded chunk waits for chunk {p.Need}");

        // the game's walk: a few links a frame (here one), the same answers as all at once
        int stepsMax = 0; bool same = true;
        foreach (var (mouth, first) in new[] { (m1, sc1), (m3, sc2), (m0, ww1), (m3, dd), (m4, ee[0]), (m3, lp1) })
        {
            var whole = Routes.Follow(g, mouth, first);
            var wk = new Walker(g, mouth, first); int steps = 1;
            while (!wk.Step(1)) steps++;
            var st = wk.Walk; stepsMax = Math.Max(stepsMax, steps);
            same &= st.End == whole.End && st.Rejoin == whole.Rejoin && Near(st.Length, whole.Length) && st.Id == whole.Id && st.Links.Count == whole.Links.Count
                    && st.Places == whole.Places && st.Route1Dir == whole.Route1Dir && st.Route1Places == whole.Route1Places
                    && (double.IsNaN(whole.Route1) ? double.IsNaN(st.Route1) : Near(st.Route1, whole.Route1))
                    && (double.IsNaN(whole.NextJunction) ? double.IsNaN(st.NextJunction) : Near(st.NextJunction, whole.NextJunction));
        }
        Check(same && stepsMax >= 4, $"a walk one link a step ends as the whole walk ({stepsMax} steps at most)");

        // a walk waiting for a chunk goes on from where it stopped once the chunk is in
        var pw = new Walker(gp, m4, lf);
        Check(pw.Step(100) && pw.Walk.End == RouteEnd.Pending && !pw.Done, "a walker into an unloaded chunk waits");
        gp.AddChunk(1, 2, new[] { (far1, 9000.0, 25000.0, false) }, new Link[0]);
        foreach (var (ci, cj) in Around(1, 2)) if (!gp.HasChunk(ci, cj)) gp.AddChunk(ci, cj, new (long, double, double, bool)[0], new Link[0]);
        Check(pw.Step(100) && pw.Done && pw.Walk.End == RouteEnd.DeadEnd && Near(pw.Walk.Length, lf.Length) && pw.Walk.Links.Count == 1,
              $"then it goes on: {pw.Walk.End}, {pw.Walk.Links.Count} link (not counted twice)");

        // places are counted once every chunk around the route's dots is in: one missing waits; a place given to a link
        // meanwhile (its chunk came later) is counted
        var gs = Graph(all, (0, 0), (0, -1), (-1, 0), (1, 0), (0, 1), (1, 1), (-1, 1), (1, -1));   // (-1, -1) missing
        var sw = new Walker(gs, m3, dd);
        Check(sw.Step(1000) && !sw.Done && sw.Walk.End == RouteEnd.Pending && sw.Walk.Need == (-1, -1), $"a dead end waits for its places' last chunk ({sw.Walk.Need})");
        dd.Fuel += 1;
        gs.AddChunk(-1, -1, new (long, double, double, bool)[0], new Link[0]);
        Check(sw.Step(1000) && sw.Done && sw.Walk.End == RouteEnd.DeadEnd && sw.Walk.Fuel == dd.Fuel && sw.Walk.Places == dd.Places,
              $"then it ends, with the place that came meanwhile (fuel {sw.Walk.Fuel})");
        dd.Fuel -= 1;

        // ---- junction signs: which arm leads back to Route 1, actual route distance, and the signed turn per approach
        // 4-way at j1 on a side road from the main road (m10-m11), with north/south/east arms off it
        long qm0 = Dot(100, 0, 0), qm1 = Dot(101, 0, 2000), qj1 = Dot(102, 1000, 2000);
        long qn = Dot(103, 1000, 3000), qs = Dot(104, 1000, 1000), qe = Dot(105, 2000, 2000);
        var qmain = L(qm0, qm1, true);
        var qwest = L(qm1, qj1); var qeast = L(qj1, qe); var qnorth = L(qj1, qn); var qsouth = L(qj1, qs);
        var gq = Graph(new List<Link> { qmain, qwest, qeast, qnorth, qsouth }, Around(0, 0));
        var qways = new List<JunctionWay>();
        Check(Routes.JunctionWays(gq, qj1, qways, out bool qw, out _) && !qw && qways.Count == 3, $"a 4-way junction plans one sign per approach except the arm toward Route 1 ({qways.Count} ways)");
        JunctionWay WayFor(List<JunctionWay> ws, Link approach) { foreach (var w in ws) if (w.Approach == approach) return w; return null; }
        var wEast = WayFor(qways, qeast); var wNorth = WayFor(qways, qnorth); var wSouth = WayFor(qways, qsouth);
        Check(wEast != null && wEast.Out == qwest && Near(wEast.Distance, qwest.Length) && Near(wEast.TurnDeg, 0, 1),
              $"from the east arm: straight on west to Route 1, {wEast?.Distance:F0} m, turn {wEast?.TurnDeg:F0} deg");
        Check(wNorth != null && wNorth.Out == qwest && Near(wNorth.Distance, qwest.Length) && Near(wNorth.TurnDeg, 90, 1),
              $"from the north arm: a right turn onto the west arm toward Route 1 ({wNorth?.TurnDeg:F0} deg)");
        Check(wSouth != null && wSouth.Out == qwest && Near(wSouth.Distance, qwest.Length) && Near(wSouth.TurnDeg, -90, 1),
              $"from the south arm: a left turn onto the west arm toward Route 1 ({wSouth?.TurnDeg:F0} deg)");
        Check(WayFor(qways, qwest) == null, "no sign for a driver coming from the Route 1 side (the way back is behind them)");

        // a second junction further along the route, where the route ends at another road: the west arm leads back through
        // j1 to the mouth (two links, 2000 m); north/south arms are the crossing road's branches
        // make a fresh endpoint so the route is mouth-j1-j2, with j2 straight east of j1 (the route goes on through j1)
        long qj2b = Dot(109, 2000, 2000), qn2b = Dot(110, 2000, 3000), qs2b = Dot(111, 2000, 1000);
        var qmid = L(qj1, qj2b); var qn2l = L(qj2b, qn2b); var qs2l = L(qj2b, qs2b);
        var gq2 = Graph(new List<Link> { qmain, qwest, qnorth, qsouth, qmid, qn2l, qs2l }, Around(0, 0));
        var q2ways = new List<JunctionWay>();
        Check(Routes.JunctionWays(gq2, qj2b, q2ways, out bool qw2, out _) && !qw2 && q2ways.Count == 2, $"a route ending at a crossing road still plans a sign for each crossing approach ({q2ways.Count})");
        var wN2 = WayFor(q2ways, qn2l); var wS2 = WayFor(q2ways, qs2l);
        double back2 = qwest.Length + qmid.Length;
        Check(wN2 != null && wN2.Out == qmid && Near(wN2.Distance, back2) && Near(wN2.TurnDeg, 90, 1) &&
              wS2 != null && wS2.Out == qmid && Near(wS2.Distance, back2) && Near(wS2.TurnDeg, -90, 1),
              $"both crossing approaches point along the ending route toward its mouth, actual distance {wN2?.Distance:F0} m");
        var q1ways = new List<JunctionWay>();
        Check(Routes.JunctionWays(gq2, qj1, q1ways, out _, out _) && WayFor(q1ways, qmid) != null && Near(WayFor(q1ways, qmid).Distance, qwest.Length),
              $"the junction before it signs its own outward approach back toward the mouth ({WayFor(q1ways, qmid)?.Distance:F0} m)");
        Check(Routes.BackWay(gq2, qj2b, qmid, out double bw, out _, out _) && Near(bw, back2), $"BackWay follows the straightest turns to the main road ({bw:F0} m)");

        // a junction whose continuation arm isn't loaded yet waits for the chunk (then the same answer)
        long pj = Dot(112, 2000, 2000, 1, 0);
        var pv = L(qj1, pj);   // qj1 is in chunk (0,0), pj in chunk (1,0) which is not loaded
        var gpj = Graph(new List<Link> { qmain, qwest, qnorth, qsouth, pv }, (0, 0), (0, -1), (-1, 0));
        var pways = new List<JunctionWay>();
        Check(!Routes.JunctionWays(gpj, qj1, pways, out bool pwait, out var pneed) && pwait,
              $"a junction arm into an unloaded chunk waits (chunk {pneed})");

        // the big sign before an intersection: a straight main road of 100 m links, side roads at its dots 5 and 2
        var am = new long[8]; for (int i = 0; i < 8; i++) am[i] = Dot(200 + i, 0, i * 100);
        var aml = new List<Link>(); for (int i = 1; i < 8; i++) aml.Add(L(am[i - 1], am[i], true));
        long aeast = Dot(210, 1000, 500), awest = Dot(211, -1000, 200);
        var ae = L(am[5], aeast); var aw = L(am[2], awest);
        var ag = Graph(new List<Link>(aml) { ae }, Around(0, 0));
        double am0 = 250;
        Check(Advance.Back(ag, am[5], aml[4], ref am0, 60, 70, out var al, out long afrom, out double amm, out bool awt, out _) && !awt &&
              al == aml[2] && afrom == am[3] && Near(amm, 50) && Near(am0, 250), $"250 m back along the main road is 50 m into the third link ({am0:F0}, {amm:F0})");
        var ag2 = Graph(new List<Link>(aml) { ae, aw }, Around(0, 0));
        am0 = 400;
        Check(Advance.Back(ag2, am[5], aml[4], ref am0, 60, 70, out _, out _, out _, out _, out _) && Near(am0, 240), $"an earlier intersection 300 m back: the sign stands 60 m after it ({am0:F0})");
        Check(Advance.Turn(am[5], aml[4], ae) == 1 && Advance.Turn(am[5], aml[5], ae) == -1, "a road east is right for a driver going north, left for one going south");
        var arw = new Walk { End = RouteEnd.Rejoins, Route1Dir = 1 };
        Check(Advance.Ahead(am[5], aml[4], arw) && !Advance.Ahead(am[5], aml[5], arw), "rejoining north is ahead for a driver going north, behind for one going south");
        Check(Advance.Best(new[] { (true, 1.2), (false, 9.0), (true, 7.8), (true, -3.0) }) == 2 && Advance.Best(new[] { (false, 9.0), (true, -1.0), (true, double.NaN) }) == -1,
              "the best shortcut saves the most of those ahead; none when nothing ahead saves");

        // corner signs: courses made of straights and arcs (length or radius, degrees; right: +), a point every 10 m
        static List<double> Course(params (double m, double deg)[] parts)
        {
            var o = new List<double> { 0, 0 }; double x = 0, z = 0, h = 0;
            foreach (var (m, deg) in parts)
            {
                double len = deg == 0 ? m : m * Math.Abs(deg) * Math.PI / 180; int n = (int)Math.Max(1, Math.Round(len / 10));
                for (int k = 0; k < n; k++) { double t = deg * Math.PI / 180 / n; h += t / 2; x += Math.Sin(h) * len / n; z += Math.Cos(h) * len / n; h += t / 2; o.Add(x); o.Add(z); }
            }
            return o;
        }
        string Say(List<Corner> l) => string.Join(", ", l.ConvertAll(c => $"{c.Kind} {c.Side} {c.Kmh} at {c.Start:F0}-{c.End:F0} r{c.Radius:F0} {c.TurnDeg:F0}"));
        Check(Corners.Find(Course((2000, 0))).Count == 0, "a straight road gets no corner sign");
        Check(Corners.Find(Course((500, 0), (400, 60), (500, 0))).Count == 0, "nor does a wide bend (400 m)");
        Check(Corners.Find(Course((500, 0), (60, 15), (500, 0))).Count == 0, "nor a tight one that hardly turns");
        var co = Corners.Find(Course((500, 0), (100, 50), (500, 0)));
        Check(co.Count == 1 && co[0].Kind == CornerKind.Curve && co[0].Side == 1 && co[0].Kmh is 60 or 70 && Math.Abs(co[0].Start - 500) < 25, "a bend of 100 m to the right: " + Say(co));
        co = Corners.Find(Course((500, 0), (50, -90), (500, 0)));
        Check(co.Count == 1 && co[0].Kind == CornerKind.Sharp && co[0].Side == -1 && co[0].Kmh is 40 or 50, "a sharp left: " + Say(co));
        co = Corners.Find(Course((500, 0), (25, 170), (500, 0)));
        Check(co.Count == 1 && co[0].Kind == CornerKind.Hairpin && co[0].Kmh is 30 or 40, "a hairpin: " + Say(co));
        co = Corners.Find(Course((500, 0), (60, 60), (40, 0), (60, -60), (500, 0)));
        Check(co.Count == 1 && co[0].Kind == CornerKind.Reverse && co[0].Side == 1, "right, then left at once: one sign: " + Say(co));
        co = Corners.Find(Course((500, 0), (60, 60), (40, 0), (60, -60), (40, 0), (60, 60), (500, 0)));
        Check(co.Count == 1 && co[0].Kind == CornerKind.Winding && co[0].Bends == 3, "three in a row: a winding road: " + Say(co));
        co = Corners.Find(Course((500, 0), (60, 60), (200, 0), (60, -60), (500, 0)));
        Check(co.Count == 2 && Near(Corners.SignAt(co, 0, 130, 45), co[0].Start - 130) && Corners.SignAt(co, 1, 130, 45) >= co[1].Start - 130 && Corners.SignAt(co, 1, 130, 45) > co[0].End, "two apart: a sign each, the second's after the first bend: " + Say(co));
        var cb = Course((500, 0), (100, 50), (500, 0)); var cr = new List<double>(); for (int k = cb.Count - 2; k >= 0; k -= 2) { cr.Add(cb[k]); cr.Add(cb[k + 1]); }
        co = Corners.Find(cr); Check(co.Count == 1 && co[0].Side == -1, "driven the other way the right bend is a left one");
        Check(Corners.Point(cb, 250, out double cpx, out double cpz, out double cdx, out double cdz) && Near(cpx, 0) && Near(cpz, 250) && Near(cdz, 1), "a point along the course");

        Console.WriteLine($"Road signs core: {checks - fails} of {checks} checks passed");
        return fails == 0 ? 0 : 1;
    }
}
