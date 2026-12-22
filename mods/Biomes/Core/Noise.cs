using System;

namespace Biomes.Core
{
    /// Deterministic noise for the world's shape. Every machine in a multiplayer session must compute the same heights
    /// to the last bit, so this uses only integer hashing and IEEE-exact double operations (+ - * / floor sqrt): no
    /// sin, cos, exp or pow, whose last bits can differ between runtimes and CPUs.
    public static class Noise
    {
        /// A 32-bit hash of a lattice point and a seed.
        public static uint Hash(int x, int z, uint seed)
        {
            unchecked
            {
                uint h = seed ^ 0x9E3779B9u;
                h ^= (uint)x * 0x27D4EB2Du;
                h = (h ^ (h >> 15)) * 0x85EBCA6Bu;
                h ^= (uint)z * 0x165667B1u;
                h = (h ^ (h >> 13)) * 0xC2B2AE35u;
                h ^= h >> 16;
                return h;
            }
        }

        public static uint Hash(uint a, uint b)
        {
            unchecked
            {
                uint h = a * 0x9E3779B1u ^ b * 0x85EBCA77u;
                h = (h ^ (h >> 15)) * 0x2C1B3C6Du;
                h = (h ^ (h >> 12)) * 0x297A2D39u;
                return h ^ (h >> 15);
            }
        }

        /// A uniform number in [0, 1) from a hash.
        public static double Unit(uint h) => (h >> 8) * (1.0 / 16777216.0);

        // 16 unit gradient vectors, 22.5 degrees apart, written out (not computed with cos/sin)
        static readonly double[] GX = { 1, 0.9238795325112867, 0.7071067811865476, 0.3826834323650898, 0, -0.3826834323650898, -0.7071067811865476, -0.9238795325112867, -1, -0.9238795325112867, -0.7071067811865476, -0.3826834323650898, 0, 0.3826834323650898, 0.7071067811865476, 0.9238795325112867 };
        static readonly double[] GZ = { 0, 0.3826834323650898, 0.7071067811865476, 0.9238795325112867, 1, 0.9238795325112867, 0.7071067811865476, 0.3826834323650898, 0, -0.3826834323650898, -0.7071067811865476, -0.9238795325112867, -1, -0.9238795325112867, -0.7071067811865476, -0.3826834323650898 };

        static double Grad(int ix, int iz, uint seed, double dx, double dz)
        {
            int g = (int)(Hash(ix, iz, seed) & 15);
            return GX[g] * dx + GZ[g] * dz;
        }

        static uint HashX(int x, uint seed)
        {
            unchecked
            {
                uint h = seed ^ 0x9E3779B9u;
                h ^= (uint)x * 0x27D4EB2Du;
                return (h ^ (h >> 15)) * 0x85EBCA6Bu;
            }
        }

        static uint HashZ(uint h, int z)
        {
            unchecked
            {
                h ^= (uint)z * 0x165667B1u;
                h = (h ^ (h >> 13)) * 0xC2B2AE35u;
                h ^= h >> 16;
                return h;
            }
        }

        static double GradH(uint h, double dx, double dz)
        {
            int g = (int)(h & 15);
            return GX[g] * dx + GZ[g] * dz;
        }

        static double Fade(double t) => t * t * t * (t * (t * 6 - 15) + 10);

        /// 2D gradient noise, about -1..1, on a lattice of 1 unit.
        public static double Gradient(double x, double z, uint seed)
        {
            double fx = Math.Floor(x), fz = Math.Floor(z);
            int ix = (int)(long)fx, iz = (int)(long)fz;
            double dx = x - fx, dz = z - fz;
            // (Hash(x, z, seed) worked out in two halves: the x half is the same for both z of a column, 2026-12-15;
            // the same numbers as Grad's)
            uint hx0 = HashX(ix, seed), hx1 = HashX(ix + 1, seed);
            double n00 = GradH(HashZ(hx0, iz), dx, dz);
            double n10 = GradH(HashZ(hx1, iz), dx - 1, dz);
            double n01 = GradH(HashZ(hx0, iz + 1), dx, dz - 1);
            double n11 = GradH(HashZ(hx1, iz + 1), dx - 1, dz - 1);
            double u = Fade(dx), v = Fade(dz);
            double a = n00 + (n10 - n00) * u, b = n01 + (n11 - n01) * u;
            return (a + (b - a) * v) * 1.41421356237;
        }

        /// Fractal noise: octaves of Gradient, each twice as fine and half as strong. About -1..1.
        public static double Fbm(double x, double z, double wavelength, int octaves, uint seed)
        {
            double sum = 0, amp = 1, norm = 0, f = 1.0 / wavelength;
            for (int i = 0; i < octaves; i++)
            {
                sum += Gradient(x * f, z * f, seed + (uint)i * 0x632BE5ABu) * amp;
                norm += amp;
                amp *= 0.5;
                f *= 2.0;
            }
            return sum / norm;
        }

        /// Ridged fractal noise: sharp crests where the noise crosses zero, 0..1 (1 = on a ridge).
        public static double Ridged(double x, double z, double wavelength, int octaves, uint seed)
        {
            double sum = 0, amp = 1, norm = 0, f = 1.0 / wavelength, weight = 1;
            for (int i = 0; i < octaves; i++)
            {
                double n = 1 - Math.Abs(Gradient(x * f, z * f, seed + (uint)i * 0x632BE5ABu));
                n *= n;
                n *= weight;
                weight = Clamp01(n * 1.5);
                sum += n * amp;
                norm += amp;
                amp *= 0.5;
                f *= 2.0;
            }
            return sum / norm;
        }

        /// Cellular (Worley) noise: the distances to the nearest and second nearest of one random point per cell
        /// (`cell` metres). F2 - F1 is 0 on the borders between cells and largest at their points.
        public static void Worley(double x, double z, double cell, uint seed, out double f1, out double f2)
        {
            double gx = x / cell, gz = z / cell;
            int ix = (int)Math.Floor(gx), iz = (int)Math.Floor(gz);
            f1 = f2 = double.MaxValue;
            for (int j = -1; j <= 1; j++)
                for (int i = -1; i <= 1; i++)
                {
                    uint h = Hash(ix + i, iz + j, seed);
                    double px = ix + i + 0.15 + 0.7 * Unit(h), pz = iz + j + 0.15 + 0.7 * Unit(Hash(h, 1));
                    double dx = gx - px, dz = gz - pz, d = Math.Sqrt(dx * dx + dz * dz) * cell;
                    if (d < f1) { f2 = f1; f1 = d; } else if (d < f2) f2 = d;
                }
        }

        public static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
        public static double Lerp(double a, double b, double t) => a + (b - a) * t;

        public static double SmoothStep(double e0, double e1, double v)
        {
            double t = Clamp01((v - e0) / (e1 - e0));
            return t * t * (3 - 2 * t);
        }

        /// -1..1 noise to 0..1, spread a little so the ends are reached.
        public static double To01(double n) => Clamp01(0.5 + 0.75 * n);
    }
}
