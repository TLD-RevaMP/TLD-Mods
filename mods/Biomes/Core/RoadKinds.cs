using System;

namespace Biomes.Core
{
    /// The main road changes its kind every 50-100 km (2026-12-14: in the beta the main road is the same road all
    /// the way and few drive the side roads; in Biomes it changes): a stretch of the main road's own kind, then one of a
    /// lesser road (the game's side road or its empty road, by its texture), then the main road again, and so on. The
    /// game's road pieces of every kind have one shape; only their texture differs, so this is the piece's look, not its
    /// width or its place. A stretch is picked from the seed alone: the same road in every game of a session.
    public static class RoadKinds
    {
        public const int Main = 0, Side = 1, Empty = 2;
        public static bool On = true;
        /// The stretches' spacing (m): one boundary every Mean, each moved up to Jitter/2 either way (50-100 km apart).
        public const double Mean = 75000, Jitter = 25000;

        static double Boundary(int seed, long i) => i * Mean + Jitter * (Unit(seed, i, 1) - 0.5);

        static double Unit(int seed, long i, uint salt) => Noise.Hash((uint)(i * 2654435761L) ^ salt, (uint)seed * 2246822519u + salt) / 4294967296.0;

        /// The stretch z is in (its number).
        public static long Stretch(int seed, double z)
        {
            long i = (long)Math.Floor(z / Mean);
            if (z < Boundary(seed, i)) i--;
            else if (z >= Boundary(seed, i + 1)) i++;
            return i;
        }

        /// Where stretch i starts and ends (m of z).
        public static (double z0, double z1) Bounds(int seed, long i) => (Boundary(seed, i), Boundary(seed, i + 1));

        /// The kind of road at z: even stretches the main road, odd ones a lesser road (side 60 %, empty 40 %).
        public static int At(int seed, double z)
        {
            if (!On) return Main;
            long i = Stretch(seed, z);
            if ((i & 1) == 0) return Main;
            return Unit(seed, i, 7) < 0.6 ? Side : Empty;
        }
    }
}
