using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace Biomes.Core
{
    /// Crossroads worlds: the land makes room for the places where three or more roads meet. A river or a creek whose
    /// line runs too close to one bends round it, and a canyon stops short of it on both sides, so an intersection
    /// stands on solid ground and the bridges are on the roads leading to it (playtest 2026-12-14: "crossroads form an
    /// intersection on a bridge"). From the seed alone: the junctions come from the same roads in every game of it.
    public sealed class Junctions
    {
        /// The junctions within `reach` m of the square x0..x1, z0..z1 (the game: RoadLine.JunctionsIn).
        public delegate void Finder(double x0, double z0, double x1, double z1, double reach, List<(double x, double z)> into);

        /// How far a river's middle stays off a junction: its widest channel's bridge (1.3 half-widths, then the ground's
        /// ramp, Water.RiverUnder) ends before it. The push is whole out to RiverFull and gone at RiverReach: long enough
        /// that the line only bends (its slope there stays under half the noise's own).
        public const double RiverClear = 130, RiverFull = 130, RiverReach = 900;
        public const double CreekClear = 60, CreekFull = 60, CreekReach = 420;
        /// A canyon's depth: none within CanyonNone of a junction, whole from CanyonWhole.
        public const double CanyonNone = 70, CanyonWhole = 300;

        const double Cell = 1000;

        sealed class Near { public double[] X, Z, River, Creek; }

        readonly Finder _find;
        readonly Func<double, double, double> _river, _creek;
        readonly ConcurrentDictionary<(long, long), Near> _cells = new ConcurrentDictionary<(long, long), Near>();
        readonly ConcurrentDictionary<(long, long), (double river, double creek)> _push = new ConcurrentDictionary<(long, long), (double, double)>();

        public Junctions(Finder find, Func<double, double, double> riverLine, Func<double, double, double> creekLine) { _find = find; _river = riverLine; _creek = creekLine; }

        [ThreadStatic] static Junctions _owner;
        [ThreadStatic] static long _ci, _cj;
        [ThreadStatic] static Near _last;

        Near At(double x, double z)
        {
            long i = (long)Math.Floor(x / Cell), j = (long)Math.Floor(z / Cell);
            if (ReferenceEquals(_owner, this) && _ci == i && _cj == j) return _last;
            if (!_cells.TryGetValue((i, j), out var n))
            {
                var l = new List<(double x, double z)>();
                _find(i * Cell, j * Cell, (i + 1) * Cell, (j + 1) * Cell, RiverReach, l);
                n = new Near { X = new double[l.Count], Z = new double[l.Count], River = new double[l.Count], Creek = new double[l.Count] };
                for (int k = 0; k < l.Count; k++)
                {
                    n.X[k] = l[k].x; n.Z[k] = l[k].z;
                    (n.River[k], n.Creek[k]) = _push.GetOrAdd(((long)Math.Round(l[k].x * 10), (long)Math.Round(l[k].z * 10)), _ => (Push(_river, l[k].x, l[k].z, RiverClear), Push(_creek, l[k].x, l[k].z, CreekClear)));
                }
                if (_cells.Count > 40000) _cells.Clear();
                _cells[(i, j)] = n;
            }
            _owner = this; _ci = i; _cj = j; _last = n;
            return n;
        }

        /// What to add to a line's noise at a junction so its zero (the middle line) passes `clear` m from it, on the side
        /// it already runs.
        static double Push(Func<double, double, double> line, double x, double z, double clear)
        {
            const double e = 40;
            double n = line(x, z), gx = (line(x + e, z) - line(x - e, z)) / (2 * e), gz = (line(x, z + e) - line(x, z - e)) / (2 * e), g = Math.Sqrt(gx * gx + gz * gz);
            double want = clear * g - Math.Abs(n);
            return want <= 0 ? 0 : n < 0 ? -want : want;
        }

        /// Added to the river line's (the creek line's) noise here.
        public double River(double x, double z)
        {
            var n = At(x, z); double s = 0;
            for (int k = 0; k < n.X.Length; k++) if (n.River[k] != 0) s += n.River[k] * Fade(x - n.X[k], z - n.Z[k], RiverFull, RiverReach);
            return s;
        }

        public double Creek(double x, double z)
        {
            var n = At(x, z); double s = 0;
            for (int k = 0; k < n.X.Length; k++) if (n.Creek[k] != 0) s += n.Creek[k] * Fade(x - n.X[k], z - n.Z[k], CreekFull, CreekReach);
            return s;
        }

        static double Fade(double dx, double dz, double full, double reach)
        {
            double d2 = dx * dx + dz * dz;
            return d2 >= reach * reach ? 0 : 1 - Noise.SmoothStep(full, reach, Math.Sqrt(d2));
        }

        /// How much of a canyon's depth is left here, 0..1.
        public double Canyon(double x, double z)
        {
            var n = At(x, z); double f = 1;
            for (int k = 0; k < n.X.Length; k++)
            {
                double dx = x - n.X[k], dz = z - n.Z[k], d2 = dx * dx + dz * dz;
                if (d2 < CanyonWhole * CanyonWhole) f = Math.Min(f, Noise.SmoothStep(CanyonNone, CanyonWhole, Math.Sqrt(d2)));
            }
            return f;
        }
    }
}
