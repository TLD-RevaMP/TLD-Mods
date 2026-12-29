using System;
using System.Collections.Generic;

namespace RoadSigns.Core
{
    /// What a corner sign shows: one bend, a sharp one, a hairpin, a left-right (or right-left), or more bends in a row.
    public enum CornerKind { Curve, Sharp, Hairpin, Reverse, Winding }

    /// One corner (or a few close together) as a driver going along the course meets it: where it starts and ends (metres
    /// along the course), its first bend's side (-1 left, +1 right), and the speed it is driven at in comfort.
    public sealed class Corner
    {
        public CornerKind Kind;
        public double Start, End, Radius, TurnDeg;
        public int Side, Kmh, Bends;
    }

    /// Finds the corners worth a warning in a road's course. No Unity (tests/RoadSignsCoreTest).
    public static class Corners
    {
        /// The course is read every StepM; a bend is where its direction, over WindowM, turns tighter than BendM radius.
        public const double StepM = 5, WindowM = 30, BendM = 230;
        /// A bend is worth a sign when it is this tight and turns this much (a long one that keeps turning: a little wider).
        public const double TightM = 115, LeastDeg = 28, LongM = 150, LongDeg = 75;
        /// Bends closer together than this share one sign.
        public const double NearM = 90;
        /// The sideways push a comfortable driver takes (m/s2): the speed on the plate.
        public const double SideMs2 = 3.2;

        /// The corners along a course of x, z pairs, in the direction it runs.
        public static List<Corner> Find(IReadOnlyList<double> path)
        {
            var found = new List<Corner>();
            Resample(path, out var x, out var z);
            int n = x.Count, half = (int)(WindowM / 2 / StepM);
            if (n < 2 * half + 3) return found;
            // how much the direction turns at each point, per metre (right: +)
            var k = new double[n];
            for (int i = half; i < n - half; i++)
            {
                double ax = x[i] - x[i - half], az = z[i] - z[i - half], bx = x[i + half] - x[i], bz = z[i + half] - z[i];
                k[i] = Math.Atan2(az * bx - ax * bz, ax * bx + az * bz) / (half * StepM);
            }
            const double least = 1 / BendM;
            for (int i = half; i < n - half; i++)
            {
                if (Math.Abs(k[i]) < least) continue;
                int side = Math.Sign(k[i]), j = i; double turn = 0, max = 0;
                while (j < n - half && Math.Sign(k[j]) == side && Math.Abs(k[j]) >= least) { turn += Math.Abs(k[j]) * StepM; max = Math.Max(max, Math.Abs(k[j])); j++; }
                double r = 1 / max, deg = turn * 180 / Math.PI, start = i * StepM, end = (j - 1) * StepM; i = j - 1;
                if (!(r <= TightM && deg >= LeastDeg || r <= LongM && deg >= LongDeg)) continue;
                int kmh = Speed(r);
                var last = found.Count > 0 ? found[found.Count - 1] : null;
                if (last != null && start - last.End < NearM)
                {
                    // the same way round again right behind it: one bend with a kink; the other way: a left-right
                    bool same = last.Bends == 1 && last.Side == side && start - last.End < 25;
                    last.End = end; last.Kmh = Math.Min(last.Kmh, kmh); last.Radius = Math.Min(last.Radius, r);
                    if (same) { last.TurnDeg += deg; last.Kind = One(last.Radius, last.TurnDeg); }
                    else { last.Bends++; last.Kind = last.Bends == 2 && _lastSide != side ? CornerKind.Reverse : CornerKind.Winding; }
                    _lastSide = side;
                    continue;
                }
                found.Add(new Corner { Start = start, End = end, Radius = r, TurnDeg = deg, Side = side, Kmh = kmh, Bends = 1, Kind = One(r, deg) });
                _lastSide = side;
            }
            return found;
        }
        [ThreadStatic] static int _lastSide;

        static CornerKind One(double r, double deg) => deg >= 135 && r < 60 ? CornerKind.Hairpin : deg >= 65 && r < 80 ? CornerKind.Sharp : CornerKind.Curve;

        /// The speed for a bend of radius r, in tens of km/h.
        public static int Speed(double r) => Math.Max(20, (int)Math.Round(Math.Sqrt(SideMs2 * r) * 3.6 / 10) * 10);

        /// Where the sign for corner c stands, metres along the course: Before m ahead of it, and past the corner before
        /// (so nobody reads it in the middle of a bend); double.NaN: no room.
        public static double SignAt(List<Corner> all, int index, double before, double leastBefore)
        {
            double at = all[index].Start - before;
            if (index > 0) at = Math.Max(at, all[index - 1].End + 15);
            return at > 0 && all[index].Start - at >= leastBefore ? at : double.NaN;
        }

        static void Resample(IReadOnlyList<double> p, out List<double> x, out List<double> z)
        {
            x = new List<double>(); z = new List<double>(); if (p.Count < 4) return;
            double left = 0; x.Add(p[0]); z.Add(p[1]);
            for (int i = 2; i + 1 < p.Count; i += 2)
            {
                double ax = p[i - 2], az = p[i - 1], dx = p[i] - ax, dz = p[i + 1] - az, l = Math.Sqrt(dx * dx + dz * dz); if (l < 1e-9) continue;
                double at = StepM - left;
                while (at <= l) { x.Add(ax + dx * at / l); z.Add(az + dz * at / l); at += StepM; }
                left = l - (at - StepM);
            }
        }

        /// The point `m` metres along the course, and its direction there.
        public static bool Point(IReadOnlyList<double> p, double m, out double x, out double z, out double dx, out double dz)
        {
            x = z = dx = dz = 0;
            for (int i = 2; i + 1 < p.Count; i += 2)
            {
                double ex = p[i] - p[i - 2], ez = p[i + 1] - p[i - 1], l = Math.Sqrt(ex * ex + ez * ez); if (l < 1e-9) continue;
                if (m <= l) { dx = ex / l; dz = ez / l; x = p[i - 2] + dx * m; z = p[i - 1] + dz * m; return true; }
                m -= l;
            }
            return false;
        }

        public static double Length(IReadOnlyList<double> p)
        {
            double s = 0; for (int i = 2; i + 1 < p.Count; i += 2) { double ex = p[i] - p[i - 2], ez = p[i + 1] - p[i - 1]; s += Math.Sqrt(ex * ex + ez * ez); }
            return s;
        }
    }
}
