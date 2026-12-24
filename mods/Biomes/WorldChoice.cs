using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using HarmonyLib;
using TLDRevamp.Multiplayer;

namespace Biomes
{
    /// Which worlds are Biomes worlds. A new game takes the new-game Terrain dropdown's pick (TLD Revamp's dropdown, our
    /// TerrainSource) and is written down by its seed; a loaded save is a Biomes world when its seed is on the list; a
    /// joiner's world is the host's (TerrainApi.HostSource, from the join handshake: the joiner's own start of the
    /// host's world counts as a new game there). The game's saves are never touched.
    [HarmonyPatch]
    public static class WorldChoice
    {
        public static bool Active;
        public static int Seed;
        public static string Source = "none";
        public static bool Crossroads;
        /// This crossroads world has room made for its junctions (Core.Junctions): every one made since Biomes 0.1.1.
        public static bool JunctionRoom;
        public const string FileName = "Biomes-worlds.txt";

        static string ListPath()
        {
            try { return Path.Combine(pathscript.SavePath(), FileName); }
            catch { return null; }
        }

        /// The seeds on the list, whether each world has side roads and its road style (a line "seed [crossroads]
        /// [roads=Style] [canyon=Kind] [rivers=Style] [junctions]"; no junctions: a crossroads world made with 0.1.0; no style: Flat, the worlds made before the styles; no canyon: Floor,
        /// the worlds made before the canyon roads; no rivers: Classic, the worlds made before the river styles).
        public static Dictionary<int, (bool cross, RoadStyle.Styles roads, Core.Landforms.CanyonRoads canyon, Core.Water.RiverStyles rivers, bool junctions)> Read()
        {
            var set = new Dictionary<int, (bool, RoadStyle.Styles, Core.Landforms.CanyonRoads, Core.Water.RiverStyles, bool)>();
            var p = ListPath();
            if (p == null || !File.Exists(p)) return set;
            foreach (var raw in File.ReadAllLines(p))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                var f = line.Split(' ');
                if (!int.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int seed)) continue;
                bool cross = false, junctions = false; var roads = RoadStyle.Styles.Flat; var canyon = Core.Landforms.CanyonRoads.Floor; var rivers = Core.Water.RiverStyles.Classic;
                for (int i = 1; i < f.Length; i++)
                {
                    if (f[i] == "crossroads") cross = true;
                    else if (f[i] == "junctions") junctions = true;
                    else if (f[i].StartsWith("roads=") && RoadStyle.TryParse(f[i].Substring(6), out var st)) roads = st;
                    else if (f[i].StartsWith("canyon=") && Enum.TryParse(f[i].Substring(7), true, out Core.Landforms.CanyonRoads ck)) canyon = ck;
                    else if (f[i].StartsWith("rivers=") && Enum.TryParse(f[i].Substring(7), true, out Core.Water.RiverStyles rv)) rivers = rv;
                }
                set[seed] = (cross, roads, canyon, rivers, junctions);
            }
            return set;
        }

        static void Write(Dictionary<int, (bool cross, RoadStyle.Styles roads, Core.Landforms.CanyonRoads canyon, Core.Water.RiverStyles rivers, bool junctions)> set)
        {
            var p = ListPath();
            if (p == null) return;
            var lines = new List<string> { "# Biomes: the seeds of the worlds started with the Biomes landscape. Delete a line to give a world its old terrain back." };
            foreach (var kv in set) lines.Add(kv.Key.ToString(CultureInfo.InvariantCulture) + (kv.Value.cross ? " crossroads" : "") + " roads=" + kv.Value.roads + " canyon=" + kv.Value.canyon + " rivers=" + kv.Value.rivers + (kv.Value.junctions ? " junctions" : ""));
            File.WriteAllLines(p, lines);
        }

        /// Runs before TLD Revamp's own FStart prefix, which then routes the terrain to the source we chose.
        [HarmonyPatch(typeof(mapSettingScript), nameof(mapSettingScript.FStart))]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void BeforeMapStart(mapSettingScript __instance, int _seed, bool _newGame)
        {
            try { Start(__instance, _seed, _newGame); }
            catch (Exception e) { Plugin.Once("world choice", e); Active = false; TerrainApi.Use(null); }
        }

        public static void Start(mapSettingScript ms, int seed, bool newGame)
        {
            bool menu = DataFromMenuScript.s != null && DataFromMenuScript.s.mainmenu;
            Seed = seed;
            bool cross = false, junctions = true;
            var roads = RoadStyle.ForNewGames;
            var canyon = RoadStyle.CanyonForNewGames;
            var rivers = RoadStyle.RiversForNewGames;
            if (menu) Active = false;
            else if (TerrainApi.HostSource != null)
            {
                // a joiner's world is the host's, whatever this machine picked or saved; and it is not written down
                // here (the world is the host's, not one of this player's own)
                junctions = TerrainApi.HostSource != Landscape.OldCrossSource.Id;
                cross = TerrainApi.HostSource == Landscape.CrossSource.Id || !junctions;
                Active = TerrainApi.HostSource == Landscape.Source.Id || cross;
                RoadStyle.TakeHost(ref roads, ref canyon, ref rivers);   // and made with the host's choices, not with this player's
                Source = "host";
            }
            else if (newGame)
            {
                cross = Landscape.CrossSource.ChosenForNewGame;
                Active = Landscape.Source.ChosenForNewGame || cross || Plugin.ForceForNewGames;
                Source = "new game";
                var list = Read();
                if (Active) list[seed] = (cross, roads, canyon, rivers, cross); else list.Remove(seed);
                Write(list);
            }
            else
            {
                var list = Read();
                Active = list.TryGetValue(seed, out var entry);
                cross = entry.cross; roads = entry.roads; canyon = entry.canyon; rivers = entry.rivers; junctions = entry.junctions;
                Source = "save";
            }
            FarForest.Reset();
            RoadSmoothing(ms, !Active);
            if (Active)
            {
                RoadStyle.Apply(roads, canyon, rivers);
                Crossroads = cross; JunctionRoom = cross && junctions;
                RoadLine.Start(ms, cross);
                Landscape.Start(seed, ms, cross);
                TerrainApi.Use(Landscape.Chosen);
                RoadWarm.WorldStarted();   // (off unless RoadWarm.On)
            }
            else
            {
                Crossroads = false;
                TerrainApi.Use(null);
                RoadLine.Stop();
                Landscape.Stop();
            }
            if (!menu) Plugin.Log.LogInfo($"world {seed} ({Source}): Biomes {(Active ? (cross ? "on, crossroads" : "on") + ", " + RoadStyle.Current + " roads, canyon " + Core.Landforms.CanyonRoad + ", " + RoadStyle.RiversCurrent + " rivers" : "off")}");
        }

        static readonly Dictionary<roadGenScript, bool> _smoothing = new Dictionary<roadGenScript, bool>();

        /// The game squeezes the heights of a road chunk's dots toward the chunk's mean (temporaryHeightSmoothing) and
        /// blends the road to them near each dot, so near a dot the road can stand far above the land Biomes made for
        /// it (2026-12-09: 12 m in badlands, 21 m in a prairie strip, hundreds of road points over 8 m). Biomes' own
        /// road height already keeps the road gentle (at most 12 % over 100 m on every test seed), so in its worlds the
        /// generators don't smooth; set at the map's start, before anything copies them, and put back for other worlds.
        static void RoadSmoothing(mapSettingScript ms, bool on)
        {
            if (ms?.roadGens == null) return;
            foreach (var rg in ms.roadGens)
            {
                if (rg == null) continue;
                if (!on) { if (!_smoothing.ContainsKey(rg)) _smoothing[rg] = rg.temporaryHeightSmoothing; rg.temporaryHeightSmoothing = false; }
                else if (_smoothing.TryGetValue(rg, out bool was)) { rg.temporaryHeightSmoothing = was; _smoothing.Remove(rg); }
            }
        }
    }
}
