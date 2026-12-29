using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using TLDRevamp.Multiplayer;

namespace Biomes
{
    /// Many distinct landscapes (forests, deserts, canyons, mountains, prairie, badlands, taiga; later water) as a
    /// new-game terrain: "Biomes" on TLD Revamp's new-game Terrain dropdown. A separate mod that needs TLD Revamp:
    /// RevaMP computes the terrain on worker threads, routes the game's terrain to Biomes (TerrainApi), keeps the
    /// world the same on every machine and carries the host's choice to joiners.
    [BepInPlugin(Guid, "Biomes", Version)]
    [BepInDependency("tldrevamp.core")]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "tldrevamp.biomes", Version = "0.2.1";

        internal static ManualLogSource Log;

        /// Tests: every new game is a Biomes world, whatever the dropdown says.
        public static bool ForceForNewGames;

        /// Where the trees come from: Code (the placeholders made in code) or a model pack in TreePacks (psx, crow,
        /// quat). Read when a world starts; the bridge may set it before a new game for comparisons.
        public static string TreeSource = "elb";

        /// Forests: tree chance per grid point, grid spacing (m) and draw distance (m), from the settings (Settings).
        public static float ForestDensity = 0.6f, ForestSpacing = 9.5f, ForestDrawDistance = 350f;

        private void Awake()
        {
            Log = Logger;
            TileProf.MainThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
            // test switches: their own file, not in the mods list's settings card (that shows this plugin's Config)
            var dev = new BepInEx.Configuration.ConfigFile(System.IO.Path.Combine(BepInEx.Paths.ConfigPath, Guid + ".dev.cfg"), true);
            ForceForNewGames = dev.Bind("Debug", "ForceForNewGames", false, "Tests only: every new game is a Biomes world.").Value;
            TreeSource = dev.Bind("Trees", "Source", "elb", new ConfigDescription("Where the forest trees come from (testing): Code, psx, crow, quat, veg, arb or elb (psx + veg + arb).",
                new AcceptableValueList<string>("Code", "psx", "crow", "quat", "veg", "arb", "elb"))).Value;
            bool ahead = dev.Bind("Trees", "ReadAhead", true, "Tests: read the tree models on a worker from the plugin's start (false: at the world's start, on the main thread, as before 2026-12-19).").Value;
            if (ahead && TreeSource != "Code") PackTrees.ReadAhead();   // the tree models, read on a worker while the game is at its menu
            RoadWarm.On = dev.Bind("Roads", "WarmAhead", true, "Tests: build the main road's tables (path, distance and height grids) on a background thread ahead of the player (RoadWarm). false: built where first asked, as before 2026-12-20.").Value;
            // TLD Revamp API 10: a road nobody needs this frame waits while its link is warmed (RoadRoute.LinkReady); by
            // reflection, so this build still loads on an older TLD Revamp (the field isn't there: every road at once)
            var linkReady = typeof(TerrainSource).GetField("LinkReady");
            if (linkReady != null)
            {
                linkReady.SetValue(Landscape.Source, (Func<double, double, double, double, bool>)RoadRoute.LinkReady);
                linkReady.SetValue(Landscape.CrossSource, (Func<double, double, double, double, bool>)RoadRoute.LinkReady);
            }
            RoadStyle.BindOptions(Landscape.Source, Landscape.CrossSource, Landscape.OldCrossSource);
            var course = typeof(TerrainSource).GetField("LinkCourse");   // API 11, by reflection as well
            if (course != null) foreach (var s in new[] { Landscape.Source, Landscape.CrossSource }) course.SetValue(s, (Func<double, double, double, double, double[]>)RoadRoute.LinkCourse);
            Log.LogInfo("TLD Revamp link readiness (API 10): " + (linkReady != null ? "used" : "not available"));
            TerrainApi.Register(Landscape.Source);
            TerrainApi.Register(Landscape.CrossSource);
            var mod = MpApi.RegisterMod("biomes", "Biomes", Version, typeof(Plugin).Assembly);   // every player needs it (a joiner's world is the host's: WorldChoice)
            Settings.Bind(Config, mod);
            RoadStyle.Bind(Config, mod);
            new Harmony(Guid).PatchAll(typeof(Plugin).Assembly);
            var go = new UnityEngine.GameObject("BiomesRunner") { hideFlags = UnityEngine.HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<Runner>();
            Log.LogInfo($"Biomes {Version}: on the new-game Terrain dropdown");
        }

        /// The game destroys BepInEx's manager object, so a plugin's own Update never runs: this object does.
        private class Runner : UnityEngine.MonoBehaviour
        {
            private void Update()
            {
                long t0 = Perf.Start(), t1 = t0;
                try { Bridges.Tick(); }
                catch (Exception e) { Once("runner", e); }
                Perf.Add(Perf.Part.Bridges, t1); t1 = Perf.Start();
                try { WaterRings.Tick(); WaterSurfaces.Tick(); }
                catch (Exception e) { Once("water", e); }
                try { FarWater.Tick(); }
                catch (Exception e) { Once("far water", e); }
                Perf.Add(Perf.Part.Water, t1);
                try { Mist.Tick(); }
                catch (Exception e) { Once("mist", e); }
                try { RockTint.Tick(); }
                catch (Exception e) { Once("rock tint", e); }
                t1 = Perf.Start();
                try { FarRoad.Tick(); }
                catch (Exception e) { Once("far road", e); }
                Perf.Add(Perf.Part.FarRoad, t1);
                Perf.Add(Perf.Part.Runner, t0);
            }

            private void LateUpdate()
            {
                long t0 = Perf.Start();
                try { FarForest.GpuDraw(); }
                catch (Exception e) { Once("gpu trees", e); }
                Perf.Add(Perf.Part.GpuDraw, t0);
                try { FrameLog.Tick(); }
                catch (Exception e) { Once("frame log", e); }
            }

            private void FixedUpdate()
            {
                try { Buoyancy.FixedStep(); }
                catch (Exception e) { Once("buoyancy", e); }
            }

            private void OnGUI()
            {
                try { Swimming.OnGUI(); }
                catch (Exception e) { Once("breath bar", e); }
            }
        }

        static readonly HashSet<string> _logged = new HashSet<string>();
        internal static void Once(string what, Exception e)
        {
            if (_logged.Add(what)) Log.LogError(what + " failed: " + e);
        }
    }
}
