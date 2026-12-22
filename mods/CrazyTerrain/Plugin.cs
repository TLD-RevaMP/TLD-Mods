using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace CrazyTerrain
{
    /// Crazy Terrain: taller mountains, deeper valleys and rougher ground. The game's ground is a sum of noise layers
    /// (terrainGenSettings.terrainNoises); this changes their heights and widths and adds a layer of ridges, on the
    /// map's own settings before its world generates (Terrain). Roads, buildings, scenery, the distant terrain and
    /// TLD Revamp's worker-thread terrain all read those settings, so everything follows the new ground.
    ///
    /// The shape is set in the config, which TLD Revamp's mods list shows on the mod's Settings card, and the intensity
    /// also on the game's new-game screen (NewGameUi). Each world keeps the shape it was started with (World): loading a
    /// save brings its terrain back, and a world made without the mod stays the game's. With TLD Revamp's multiplayer
    /// every player needs the mod, and a joiner gets the host's shape before its world loads (RevampLink).
    [BepInPlugin(Guid, "Crazy Terrain", Version)]
    [BepInDependency("tldrevamp.core", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "tldrevamp.crazyterrain", Version = "0.1.0";

        internal static ManualLogSource Log;
        internal static ConfigEntry<string> Intensity, Height, Roughness, Width, Mountains, Cliffs, Canyons;

        private void Awake()
        {
            Log = Logger;
            // the mods list's card sorts by section, then key: the intensity alone in the first section
            Intensity = Config.Bind("NewGame", "CrazyTerrain", "100%", new ConfigDescription("Overall intensity.", Choices.Intensity.Acceptable));
            Canyons = Config.Bind("Shape", "Canyons", "Some", new ConfigDescription("Flat floors, steep walls.", Choices.Landform.Acceptable));
            Cliffs = Config.Bind("Shape", "Cliffs", "Some", new ConfigDescription("Stepped mesas.", Choices.Landform.Acceptable));
            Height = Config.Bind("Shape", "Height", "x1.5", new ConfigDescription("The game's hills and valleys.", Choices.Height.Acceptable));
            Width = Config.Bind("Shape", "HillWidth", "x1", new ConfigDescription("Narrower is steeper.", Choices.Width.Acceptable));
            Mountains = Config.Bind("Shape", "Mountains", "Some", new ConfigDescription("Ridged ranges.", Choices.Landform.Acceptable));
            Roughness = Config.Bind("Shape", "Roughness", "Low", new ConfigDescription("Ridges and bumps.", Choices.Roughness.Acceptable));

            var go = new GameObject("CrazyTerrainRunner") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            go.AddComponent<Runner>();

            var harmony = new Harmony(Guid);
            harmony.PatchAll(typeof(Plugin).Assembly);
            Landforms.CheckPatched(Guid);
            Landforms.PatchRevamp(harmony);
            bool revamp = false;
            try { revamp = RevampLink.Register(Version); }
            catch (Exception e) { Log.LogWarning("TLD Revamp mod registration: " + e.Message); }
            RevampLink.Init(harmony);
            Log.LogInfo($"Crazy Terrain {Version}: new worlds {Shape.ForNewGame()}; TLD Revamp {(revamp ? "found: joiners get the host's terrain" : "not found; local play only")}");
        }

        static readonly HashSet<string> _logged = new HashSet<string>();
        internal static void Once(string what, Exception e)
        {
            if (_logged.Add(what)) Log.LogError(what + " failed: " + e);
        }

        /// The game destroys BepInEx's manager object, so a plugin's own Update never runs: this object does.
        private class Runner : MonoBehaviour
        {
            private void Update()
            {
                try { NewGameUi.Tick(); }
                catch (Exception e) { Once("the new-game row", e); }
                try { Diag.Tick(); }
                catch (Exception e) { Once("diag", e); }
            }
        }
    }
}
