using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Biomes
{
    /// Crossroads worlds made since 2026-12-23: every road, the side roads too, is planned over the land as the main
    /// road of a main-road world is (Core.Router), instead of the game's own line over smoothed land.
    ///
    /// Two layers, so nothing ever waits on itself (an earlier try asked for the roads while working them out, and the
    /// world never started):
    ///  1. the net: which dots are linked, as straight lines (Of: RoadLine makes it from the seed alone). Everything that
    ///     shapes the land before a road is planned asks only this: the landscapes' borders, the peaks' valleys, the room
    ///     at junctions, how a canyon lies to the roads.
    ///  2. the roads: each link's way, planned over that land (RoadLine.CrossPath).
    public static class RoadNet
    {
        /// One chunk's links: ax, az, bx, bz per link, whether each is the main road's, and the game's own line for each
        /// (RoadPath's numbers; what a link the planner leaves alone follows).
        public sealed class Net { public double[] Links = new double[0]; public bool[] Main = new bool[0]; public double[][] Lines = new double[0][]; public long I, J; public static readonly Net None = new Net(); }

        /// This world has it (WorldChoice.JunctionRoom, crossroads only).
        public static bool On => Landscape.Crossroads && WorldChoice.JunctionRoom;
        /// Crossroads without it: 0.1.0's worlds, the game's own roads.
        public static bool OldCross => Landscape.Crossroads && !WorldChoice.JunctionRoom;

        const double Cell = 1000;
        /// How far links are known from a point: past everything the land does by its distance to one (the peaks' walls
        /// end ~2.7 km out, the borders' ramps 3 km). Beyond: Far.
        const double Reach = 4000, Far = 8000, DotReach = 500;

        sealed class Near { public double[] Links; public double[] Dots; }
        static readonly ConcurrentDictionary<(long, long), Near> _cells = new ConcurrentDictionary<(long, long), Near>();
        static readonly ConcurrentDictionary<(long, long), Dot[]> _dots = new ConcurrentDictionary<(long, long), Dot[]>();
        [ThreadStatic] static Near _last; [ThreadStatic] static long _li, _lj; [ThreadStatic] static int _le;
        static int _epoch = 1;

        public static void Clear() { WorldBegins(); Interlocked.Increment(ref _epoch); _cells.Clear(); _dots.Clear(); _heights.Clear(); }

        static Near At(double x, double z)
        {
            long i = (long)Math.Floor(x / Cell), j = (long)Math.Floor(z / Cell);
            if (_last != null && _li == i && _lj == j && _le == _epoch) return _last;
            int e = _epoch;
            if (!_cells.TryGetValue((i, j), out var n))
            {
                double x0 = i * Cell, z0 = j * Cell, x1 = x0 + Cell, z1 = z0 + Cell;
                var l = new List<double>(); var d = new List<double>();
                Links(x0 - Reach, z0 - Reach, x1 + Reach, z1 + Reach, (net, k) =>
                {
                    for (int q = 0; q < 4; q++) l.Add(net.Links[4 * k + q]);
                    for (int q = 0; q < 4; q += 2)
                    {
                        double px = net.Links[4 * k + q], pz = net.Links[4 * k + q + 1];
                        if (px > x0 - DotReach && px < x1 + DotReach && pz > z0 - DotReach && pz < z1 + DotReach) { d.Add(px); d.Add(pz); }
                    }
                });
                n = new Near { Links = l.ToArray(), Dots = d.ToArray() };
                if (_cells.Count > 40000) _cells.Clear();
                _cells[(i, j)] = n; if (e != _epoch) _cells.TryRemove((i, j), out _);   // (the world went meanwhile: RoadLine.Keep)
            }
            _last = n; _li = i; _lj = j; _le = e;
            return n;
        }

        /// Every link whose bounding box meets the rectangle.
        static void Links(double x0, double z0, double x1, double z1, Action<Net, int> each)
        {
            double c = RoadLine.ChunkSize;
            // (a chunk holds its links up and right, so the ones below and left of the rectangle reach into it)
            for (long i = (long)Math.Floor(x0 / c + 0.5) - 1; i <= (long)Math.Floor(x1 / c + 0.5); i++)
                for (long j = (long)Math.Floor(z0 / c + 0.5) - 1; j <= (long)Math.Floor(z1 / c + 0.5); j++)
                {
                    var n = RoadLine.NetOf(i, j);
                    for (int k = 0; 4 * k < n.Links.Length; k++)
                    {
                        double ax = n.Links[4 * k], az = n.Links[4 * k + 1], bx = n.Links[4 * k + 2], bz = n.Links[4 * k + 3];
                        if (Math.Max(ax, bx) < x0 || Math.Min(ax, bx) > x1 || Math.Max(az, bz) < z0 || Math.Min(az, bz) > z1) continue;
                        each(n, k);
                    }
                }
        }

        /// The distance to the nearest link's straight line (Far when none is within Reach or so).
        public static double Distance(double x, double z)
        {
            var l = At(x, z).Links; double b = Reach * Reach; bool any = false;
            for (int k = 0; k + 3 < l.Length; k += 4) { double d = Core.Router.Segment2(x, z, l[k], l[k + 1], l[k + 2], l[k + 3]); if (d < b) { b = d; any = true; } }
            // (past Reach everything the land does by it is over; the last bit runs out to Far, no step)
            double r = any ? Math.Sqrt(b) : Reach;
            return r < Reach - 500 ? r : r + (Far - r) * Core.Noise.SmoothStep(Reach - 500, Reach, r);
        }

        /// The distance to the nearest dot (DotReach when none is nearer).
        public static double DotDistance(double x, double z)
        {
            var d = At(x, z).Dots; double b = DotReach * DotReach;
            for (int k = 0; k + 1 < d.Length; k += 2) b = Math.Min(b, (d[k] - x) * (d[k] - x) + (d[k + 1] - z) * (d[k + 1] - z));
            return Math.Sqrt(b);
        }

        static readonly ConcurrentDictionary<(long, long), double> _heights = new ConcurrentDictionary<(long, long), double>();
        /// The road layer's height at a dot, kept: each of the 3-5 links that end there asks for it.
        public static double DotHeight(Core.World w, double x, double z)
        {
            var key = ((long)Math.Round(x * 10), (long)Math.Round(z * 10));
            if (_heights.TryGetValue(key, out double h)) return h;
            if (_heights.Count > 100000) _heights.Clear();
            int e = _epoch; _heights[key] = h = w.RoadHeightPlain(x, z);
            if (e != _epoch) _heights.TryRemove(key, out _);
            return h;
        }

        const double AxisReach = 1200;

        /// Core.Landforms.AxisFunc: the way the roads run here, from their straight links.
        public static void Axis(double x, double z, out double xx, out double xz)
        {
            var l = At(x, z).Links; double sw = 0; xx = xz = 0;
            for (int k = 0; k + 3 < l.Length; k += 4)
            {
                double d2 = Core.Router.Segment2(x, z, l[k], l[k + 1], l[k + 2], l[k + 3]);
                if (d2 >= AxisReach * AxisReach) continue;
                double dx = l[k + 2] - l[k], dz = l[k + 3] - l[k + 1], len2 = dx * dx + dz * dz; if (len2 < 1) continue;
                double w = 1 - Math.Sqrt(d2) / AxisReach; w *= w * w; sw += w; xx += w * dx * dx / len2; xz += w * dx * dz / len2;
            }
            if (sw > 1e-12) { xx /= sw; xz /= sw; } else { xx = 0; xz = 0; }   // no road: north
        }

        /// The links that could meet the way of the link a - b (all but itself): ax, az, bx, bz each. Core.Router.Others.
        public static double[] Others(double ax, double az, double bx, double bz)
        {
            const double r = 1600; var l = new List<double>();
            Links(Math.Min(ax, bx) - r, Math.Min(az, bz) - r, Math.Max(ax, bx) + r, Math.Max(az, bz) + r, (n, k) =>
            {
                double cx = n.Links[4 * k], cz = n.Links[4 * k + 1], dx = n.Links[4 * k + 2], dz = n.Links[4 * k + 3];
                if (Same(cx, cz, ax, az) && Same(dx, dz, bx, bz) || Same(cx, cz, bx, bz) && Same(dx, dz, ax, az)) return;
                l.Add(cx); l.Add(cz); l.Add(dx); l.Add(dz);
            });
            return l.ToArray();
        }

        static bool Same(double ax, double az, double bx, double bz) => Math.Abs(ax - bx) < 0.5 && Math.Abs(az - bz) < 0.5;

        // ------------------------------------------------------------------ dots

        /// A dot and the ways its links leave it (unit vectors, the main road's first), and the heading each takes there.
        public sealed class Dot { public double X, Z; public double[] Ux, Uz, Hx, Hz; public int Roads => Ux.Length; }

        /// Chunk i/j's dots.
        public static Dot[] DotsOf(long i, long j)
        {
            if (_dots.TryGetValue((i, j), out var r)) return r;
            int e = _epoch;
            double c = RoadLine.ChunkSize, x0 = (i - 0.5) * c, z0 = (j - 0.5) * c;
            var at = new SortedDictionary<(double, double), List<(bool main, double ux, double uz)>>();
            Links(x0, z0, x0 + c, z0 + c, (n, k) =>
            {
                for (int e = 0; e < 2; e++)
                {
                    double px = n.Links[4 * k + 2 * e], pz = n.Links[4 * k + 2 * e + 1], qx = n.Links[4 * k + 2 - 2 * e], qz = n.Links[4 * k + 3 - 2 * e];
                    if (px < x0 || px >= x0 + c || pz < z0 || pz >= z0 + c) continue;
                    double l = Math.Sqrt((qx - px) * (qx - px) + (qz - pz) * (qz - pz)); if (l < 1) continue;
                    if (!at.TryGetValue((px, pz), out var ways)) at[(px, pz)] = ways = new List<(bool, double, double)>();
                    ways.Add((n.Main[k], (qx - px) / l, (qz - pz) / l));
                }
            });
            var o = new List<Dot>();
            foreach (var kv in at)
            {
                var w = kv.Value; w.Sort((p, q) => p.main != q.main ? (p.main ? -1 : 1) : p.ux != q.ux ? p.ux.CompareTo(q.ux) : p.uz.CompareTo(q.uz));
                int m = w.Count; var d = new Dot { X = kv.Key.Item1, Z = kv.Key.Item2, Ux = new double[m], Uz = new double[m], Hx = new double[m], Hz = new double[m] };
                for (int k = 0; k < m; k++) { d.Hx[k] = d.Ux[k] = w[k].ux; d.Hz[k] = d.Uz[k] = w[k].uz; }
                // two roads run on through the dot as one where they leave it nearly opposite (the main road's two first,
                // then the straightest pairs); the others leave it straight along their own line
                var used = new bool[m];
                while (true)
                {
                    int p = -1, q = -1; double best = Math.Cos(Through * Math.PI / 180);
                    for (int a = 0; a < m; a++) for (int b = a + 1; b < m; b++)
                    {
                        if (used[a] || used[b]) continue;
                        double dot = d.Ux[a] * d.Ux[b] + d.Uz[a] * d.Uz[b]; if (w[a].main && w[b].main) dot -= 10;
                        if (dot < best) { best = dot; p = a; q = b; }
                    }
                    if (p < 0) break;
                    used[p] = used[q] = true;
                    double tx = d.Ux[p] - d.Ux[q], tz = d.Uz[p] - d.Uz[q], l = Math.Sqrt(tx * tx + tz * tz); if (l < 1e-6) continue;
                    d.Hx[p] = tx / l; d.Hz[p] = tz / l; d.Hx[q] = -tx / l; d.Hz[q] = -tz / l;
                }
                o.Add(d);
            }
            _dots[(i, j)] = r = o.ToArray(); if (e != _epoch) _dots.TryRemove((i, j), out _);
            return r;
        }

        /// Two roads leaving a dot at more than this angle to each other run through it as one.
        const double Through = 125;

        static Dot DotAt(double x, double z)
        {
            double c = RoadLine.ChunkSize;
            foreach (var d in DotsOf((long)Math.Floor(x / c + 0.5), (long)Math.Floor(z / c + 0.5))) if (Same(d.X, d.Z, x, z)) return d;
            return null;
        }

        /// Core.Router.HeadingFunc: the heading at the dot of its link that leaves toward (fx, fz); how many roads meet there.
        public static int Heading(double x, double z, double fx, double fz, out double hx, out double hz)
        {
            hx = hz = 0; var d = DotAt(x, z); if (d == null) return 0;
            double l = Math.Sqrt(fx * fx + fz * fz), best = -2; if (l < 1e-6) return d.Roads;
            for (int k = 0; k < d.Roads; k++) { double c = (d.Ux[k] * fx + d.Uz[k] * fz) / l; if (c > best) { best = c; hx = d.Hx[k]; hz = d.Hz[k]; } }
            return d.Roads;
        }

        /// Core.Junctions.Finder: the dots three or more roads meet at, within `reach` m of a rectangle.
        public static void JunctionsIn(double x0, double z0, double x1, double z1, double reach, List<(double x, double z)> into)
        {
            double c = RoadLine.ChunkSize; x0 -= reach; z0 -= reach; x1 += reach; z1 += reach;
            for (long i = (long)Math.Floor(x0 / c + 0.5); i <= (long)Math.Floor(x1 / c + 0.5); i++)
                for (long j = (long)Math.Floor(z0 / c + 0.5); j <= (long)Math.Floor(z1 / c + 0.5); j++)
                    foreach (var d in DotsOf(i, j)) if (d.Roads >= 3 && d.X >= x0 && d.X <= x1 && d.Z >= z0 && d.Z <= z1) into.Add((d.X, d.Z));
        }

        // ------------------------------------------------------------------ the planned roads

        /// Set while a link is planned on this thread: asking for a road's way then would wait on itself.
        [ThreadStatic] public static bool Planning;
        public static int Asked;   // times that happened (0, or the land has a new question about roads in it)

        /// Half the processor's threads; while a world is coming up (nobody is driving yet) all but one.
        public static int Threads => Math.Max(1, Math.Min(12, Starting ? Environment.ProcessorCount - 1 : Environment.ProcessorCount / 2));
        static int _startedAt = int.MinValue;
        static bool Starting => unchecked(Environment.TickCount - _startedAt) is >= 0 and < 45000;
        public static void WorldBegins() => _startedAt = Environment.TickCount;

        /// Each link's points (RoadLine.RoadPath's numbers): its plan's, or the game's line where it has none.
        public static List<double[]> Roads(Net net)
        {
            int n = net.Main.Length; var lines = new double[n][];
            void One(int k)
            {
                var a = new Vector3d(net.Links[4 * k], 0, net.Links[4 * k + 1]); var b = new Vector3d(net.Links[4 * k + 2], 0, net.Links[4 * k + 3]);
                lines[k] = RoadLine.PlannedLine(RoadRoute.PlanFor(a, b), a) ?? RoadLine.GameLines(net)[k];
            }
            if (n > 1 && Threads > 1) Parallel.For(0, n, new ParallelOptions { MaxDegreeOfParallelism = Threads }, One);
            else for (int k = 0; k < n; k++) One(k);
            return new List<double[]>(lines);
        }
    }
}
