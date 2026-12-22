using System.Collections.Generic;

namespace RoadSigns.Core
{
    public enum PlaceSort { None, Fuel, Shop, Workshop, House, Water }

    /// Which of the game's buildings a sign counts as a place worth stopping at (asked for 2026-12-20: only those with good
    /// item spawns), by prefab name. The list comes from the game's own building generator and each building's item
    /// spawners (plan M0: useful loot 5 or more), and the waterworks for its water.
    public static class PlaceKinds
    {
        public static readonly Dictionary<string, PlaceSort> ByPrefab = new Dictionary<string, PlaceSort>
        {
            { "YellowFoodKut", PlaceSort.Shop },
            { "Muhely", PlaceSort.Workshop },
            { "Mansion", PlaceSort.House },
            { "NagyBenzinkut", PlaceSort.Fuel },
            { "OldHouse", PlaceSort.House },
            { "LegjobbBenzinkut", PlaceSort.Fuel },
            { "Turrethaz", PlaceSort.House },
            { "OLDPETROLSTATION", PlaceSort.Fuel },
            { "Benzinkut01", PlaceSort.Fuel },
            // asked for 2026-12-20: "it's important for people that need water" (useful loot 5.5, a water symbol)
            { "Vizmu", PlaceSort.Water },
        };

        public static PlaceSort Of(string prefab) => prefab != null && ByPrefab.TryGetValue(prefab, out var k) ? k : PlaceSort.None;

        /// One more place of this sort on the link.
        public static void Count(Link l, PlaceSort s)
        {
            if (s == PlaceSort.None) return;
            l.Places++;
            if (s == PlaceSort.Fuel) l.Fuel++; else if (s == PlaceSort.Shop) l.Shops++; else if (s == PlaceSort.Workshop) l.Workshops++; else if (s == PlaceSort.Water) l.Water++; else l.Houses++;
        }
    }
}
