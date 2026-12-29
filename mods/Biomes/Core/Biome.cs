namespace Biomes.Core
{
    /// The landscapes. Their order is part of the world: never reorder, only append.
    public enum Biome : byte
    {
        Hills,      // the game's own height and biome noise ("today's hills")
        Forest,
        Dunes,
        Mesas,
        SaltFlat,
        CanyonLand,
        Mountains,
        Prairie,
        Badlands,
        Taiga,
        WinterForest,   // snow-covered broadleaf woods with a few snowy pines and bare trees
        Swamp,          // flat wet land at water level, many shallow pools, dead trees (milestone 3)
        ExtremePeaks,   // Alpine ranges: 2-3 km peaks, snow and rock above wide green valleys, passes (2026-12-13)
        Count
    }

    /// The game's three biome numbers, which its roads, buildings, weather, footsteps and scenery read.
    public enum GameBiome { Desert = 0, Snow = 1, Grass = 2 }

    public static class Biomes
    {
        public static bool IsDry(Biome b) => b == Biome.Dunes || b == Biome.Mesas || b == Biome.SaltFlat || b == Biome.CanyonLand || b == Biome.Badlands;
        /// Woods and wetland: kept apart from the dry biomes by a prairie strip.
        public static bool IsWooded(Biome b) => b == Biome.Forest || b == Biome.Taiga || b == Biome.WinterForest || b == Biome.Swamp;

        public static GameBiome Game(Biome b)
        {
            switch (b)
            {
                case Biome.Dunes: case Biome.Mesas: case Biome.SaltFlat: case Biome.CanyonLand: case Biome.Badlands: return GameBiome.Desert;
                case Biome.Taiga: case Biome.WinterForest: return GameBiome.Snow;
                default: return GameBiome.Grass;
            }
        }
    }
}
