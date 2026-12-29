using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using HarmonyLib;
using TLDRevamp.Multiplayer;

namespace Biomes
{
    /// Which worlds are Biomes worlds. A new game takes the new-game Terrain dropdown's pick (TLD Revamp's dropdown, our
    /// TerrainSource); its landscape is written beside each save (Ext) and by its seed; a loaded save goes by its side file, one without by the list; a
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
                set[seed] = Parse(f);
            }
            return set;
        }

        /// The words after a line's first one.
        static (bool cross, RoadStyle.Styles roads, Core.Landforms.CanyonRoads canyon, Core.Water.RiverStyles rivers, bool junctions) Parse(string[] f)
        {
            bool cross = false, junctions = false; var roads = RoadStyle.Styles.Flat; var canyon = Core.Landforms.CanyonRoads.Floor; var rivers = Core.Water.RiverStyles.Classic;
            for (int i = 1; i < f.Length; i++)
            {
                if (f[i] == "crossroads") cross = true;
                else if (f[i] == "junctions") junctions = true;
                else if (f[i].StartsWith("roads=") && RoadStyle.TryParse(f[i].Substring(6), out var st)) roads = st;
                else if (f[i].StartsWith("canyon=") && Enum.TryParse(f[i].Substring(7), true, out Core.Landforms.CanyonRoads ck)) canyon = ck;
                else if (f[i].StartsWith("rivers=") && Enum.TryParse(f[i].Substring(7), true, out Core.Water.RiverStyles rv)) rivers = rv;
            }
            return (cross, roads, canyon, rivers, junctions);
        }

        static string Options((bool cross, RoadStyle.Styles roads, Core.Landforms.CanyonRoads canyon, Core.Water.RiverStyles rivers, bool junctions) o) => (o.cross ? " crossroads" : "") + " roads=" + o.roads + " canyon=" + o.canyon + " rivers=" + o.rivers + (o.junctions ? " junctions" : "");

        static void Write(Dictionary<int, (bool cross, RoadStyle.Styles roads, Core.Landforms.CanyonRoads canyon, Core.Water.RiverStyles rivers, bool junctions)> set)
        {
            var p = ListPath();
            if (p == null) return;
            var lines = new List<string> { "# Biomes: the seeds of the worlds started with the Biomes landscape. Delete a line to give a world its old terrain back." };
            foreach (var kv in set) lines.Add(kv.Key.ToString(CultureInfo.InvariantCulture) + Options(kv.Value));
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
            // the pause menu's Restart: the same seed again, over a world (and its saves) without Biomes
            bool overPlain = _inWorld && !Active && Seed == seed;
            _inWorld = !menu; Seed = seed;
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
                // The list speaks for the saves without a side file (made before Biomes 0.2.1): a new game with the seed of
                // such a world must leave its line alone. It was removed or rewritten here, and Restart in the pause menu
                // starts the same seed with whatever is picked for new games: every save of that world then loaded with
                // other land, roads and houses (issue 60).
                var list = Read();
                if (Active && !overPlain && !list.ContainsKey(seed)) { list[seed] = (cross, roads, canyon, rivers, cross); Write(list); }
            }
            else
            {
                var entry = _side;
                Active = _side.HasValue;
                if (!_sideRead && Read().TryGetValue(seed, out var listed)) { entry = listed; Active = true; }
                if (entry.HasValue) (cross, roads, canyon, rivers, junctions) = entry.Value;
                Source = _sideRead ? "save" : "save, list";
            }
            _made = (cross, roads, canyon, rivers, junctions);
            FarForest.Reset();
            RoadSmoothing(ms, !Active);
            if (Active)
            {
                RoadStyle.Apply(roads, canyon, rivers);
                Crossroads = cross; JunctionRoom = cross && junctions;
                RoadLine.Stop(); Landscape.Stop();
                Landscape.Crossroads = cross;
                TerrainApi.Use(Landscape.Chosen);
                _open = ms;   // (the land itself: Open, once the game has set the seed)
            }
            else
            {
                Crossroads = false; _open = null;
                TerrainApi.Use(null);
                RoadLine.Stop();
                Landscape.Stop();
            }
            if (!menu) Plugin.Log.LogInfo($"world {seed} ({Source}): Biomes {(Active ? (cross ? "on, crossroads" : "on") + ", " + RoadStyle.Current + " roads, canyon " + Core.Landforms.CanyonRoad + ", " + RoadStyle.RiversCurrent + " rivers" : "off")}");
        }

        static mapSettingScript _open;

        /// The land opens here, not in FStart's prefix: there the game hasn't set the world's seed yet. Loading a save from
        /// inside a world, the threads of the world before still ask for land in that moment; the road's points were drawn
        /// with the wrong seed then and kept, and the save stood in a world of other roads and land (issue 60).
        [HarmonyPatch(typeof(mapSettingScript), nameof(mapSettingScript.RestartMap))]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        static void Open(mapSettingScript __instance)
        {
            if (_open == null || _open != __instance) return;
            _open = null;
            try
            {
                // the hills' noise too: the game seeds it next, with the same values
                if (__instance.terrainGenSettings != null) foreach (var t in __instance.terrainGenSettings) if (t != null) t.FStart(__instance);
                RoadLine.Start(__instance, Crossroads);
                Landscape.Start(Seed, __instance, Crossroads);
                RoadWarm.WorldStarted();   // (off unless RoadWarm.On)
            }
            catch (Exception e) { Plugin.Once("world opening", e); Active = false; TerrainApi.Use(null); }
        }

        // ------------------------------------------------------------------ the side file: each save's own landscape

        /// Beside every save made in a Biomes world, and beside one of a plain world whose seed is on the list.
        public const string Ext = ".biomes";
        static bool _inWorld, _sideRead;
        static (bool cross, RoadStyle.Styles roads, Core.Landforms.CanyonRoads canyon, Core.Water.RiverStyles rivers, bool junctions)? _side;
        static (bool cross, RoadStyle.Styles roads, Core.Landforms.CanyonRoads canyon, Core.Water.RiverStyles rivers, bool junctions) _made;

        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.Save), new[] { typeof(savedata), typeof(UnityEngine.Texture2D), typeof(string), typeof(bool) })]
        [HarmonyPostfix]
        static void AfterSave(string _text, bool __runOriginal)
        {
            if (!__runOriginal || !_inWorld) return;
            try
            {
                string path = pathscript.SaveDataName(pathscript.UnDuckStringBecauseItIsDuckedByDefault(_text)) + Ext;
                if (Active) File.WriteAllText(path, "biomes" + Options(_made) + "\n");
                else if (Read().ContainsKey(Seed)) File.WriteAllText(path, "none\n");
                else Del(path);
            }
            catch (Exception e) { Plugin.Log.LogError("save: " + Ext + " not written: " + e.Message); }
        }

        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.ReadSave))]
        [HarmonyPostfix]
        static void AfterReadSave(string _name)
        {
            _side = null; _sideRead = false;
            try
            {
                if (!File.Exists(_name + Ext)) return;
                var f = File.ReadAllText(_name + Ext).Trim().Split(' ');
                if (f[0] == "biomes") _side = Parse(f);
                _sideRead = f[0] == "biomes" || f[0] == "none";   // (anything else: a broken file, the list decides)
            }
            catch (Exception e) { Plugin.Log.LogError("load: " + Ext + " not read: " + e.Message); }
        }

        /// The game's autosave rotation (1 to 2 to 3) moves the side files the same way.
        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.AutoSave))]
        [HarmonyPrefix, HarmonyPriority(Priority.Last)]
        static void RotateWithAutosaves(bool __runOriginal)
        {
            if (!__runOriginal) return;
            try
            {
                string d1 = pathscript.SaveDataName(pathscript.autosaveName1), d2 = pathscript.SaveDataName(pathscript.autosaveName2), d3 = pathscript.SaveDataName(pathscript.autosaveName3);
                if (!File.Exists(d1)) return;
                if (File.Exists(d2)) { Del(d3 + Ext); Mv(d2 + Ext, d3 + Ext); }
                Del(d2 + Ext); Mv(d1 + Ext, d2 + Ext);
            }
            catch (Exception e) { Plugin.Log.LogWarning("autosave rotation of " + Ext + ": " + e.Message); }
        }
        static void Del(string p) { if (File.Exists(p)) File.Delete(p); }
        static void Mv(string a, string b) { if (File.Exists(a)) File.Move(a, b); }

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
