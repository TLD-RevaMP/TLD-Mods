using System;
using System.Collections;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;

namespace CrazyTerrain
{
    /// Terrains that make their own ground instead of the game's: the 2023 terrain (TLD Revamp's, or the TerrainChoice
    /// mod's) and landscapes from add-on mods (TLD Revamp's TerrainApi: Biomes). Crazy Terrain reshapes the game's
    /// ground, so it can do nothing to a new game with one of those: its row says so and the world counts as not crazy.
    /// All by reflection: none of them has to be installed.
    internal static class OtherGround
    {
        static bool _looked;
        static FieldInfo _revampPick, _modPick, _name;
        static PropertyInfo _sources, _chosen;

        static void Look()
        {
            if (_looked) return;
            _looked = true;
            _revampPick = Find("TLDRevamp.WorldGen.TerrainChoice")?.GetField("Selected", AccessTools.all);
            _modPick = Find("TerrainChoice.Plugin")?.GetField("NewGameTerrain", AccessTools.all);
            _sources = Find("TLDRevamp.Multiplayer.TerrainApi")?.GetProperty("Sources", AccessTools.all);   // TLD Revamp's mod API 10
            var source = Find("TLDRevamp.Multiplayer.TerrainSource");
            _chosen = source?.GetProperty("ChosenForNewGame", AccessTools.all);
            _name = source?.GetField("Name", AccessTools.all);
        }

        static Type Find(string name)
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = a.GetType(name, false);
                if (t != null) return t;
            }
            return null;
        }

        /// A name that fits the row: a long one by its first word.
        static string Short(string name)
        {
            if (string.IsNullOrEmpty(name)) return "this";
            return name.Length <= 10 ? name : name.Split(' ')[0].Length <= 10 ? name.Split(' ')[0] : "this";
        }

        /// The terrain picked for the next new game when it has its own ground ("2023", "Biomes"), else null.
        public static string ForNewGame()
        {
            try
            {
                Look();
                if (_modPick != null)
                {
                    // the TerrainChoice mod: OldTerrain, OldTerrain04. RevaMP leaves its own pick alone while it is there.
                    if (((_modPick.GetValue(null) as ConfigEntryBase)?.BoxedValue?.ToString() ?? "").StartsWith("OldTerrain")) return "2023";
                }
                else if (_revampPick != null && _revampPick.GetValue(null)?.ToString() == "OldTerrain") return "2023";
                if (_chosen != null && _sources?.GetValue(null, null) is IEnumerable all)
                    foreach (var s in all)
                        if ((bool)_chosen.GetValue(s, null)) return Short(_name?.GetValue(s) as string);
            }
            catch (Exception e) { Plugin.Once("reading the terrain picked for new games", e); }
            return null;
        }
    }
}
