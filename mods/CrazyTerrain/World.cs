using System;
using System.IO;
using HarmonyLib;

namespace CrazyTerrain
{
    /// The running world's shape. A new game takes the config's shape (the new-game row, the mods list's card), and it
    /// is kept with the world's saves: next to each save, `<save>.crazyterrain` holds the shape it was made with, written
    /// with every save of a crazy world (single player or the host; never a joiner) and moved along with the autosaves,
    /// as Vehicle Maintenance keeps its engine tables. Loading a save brings its terrain back; a save without that file
    /// (made without the mod, or with Crazy terrain off) loads with the game's terrain, since its cars, items and
    /// buildings were placed on that ground. A TLD Revamp joiner plays the host's shape (RevampLink, before its world
    /// loads).
    [HarmonyPatch]
    public static class World
    {
        public static Shape Current = Shape.Off;
        public static string Source = "none";      // "new game", "save", "host", ...
        public static int Seed;
        static mapSettingScript _map;
        /// The save the game read for the world now loading (its data file's path), or null for a new game.
        static string _readSave;

        public const string Extension = ".crazyterrain";
        const string Header = "# Crazy Terrain: the shape this world was made with (intensity height roughness width mountains cliffs canyons)";

        /// Does the running world's shape go onto this map's terrain settings?
        public static bool Shapes(mapSettingScript map) => map != null && ReferenceEquals(map, _map) && Current.On;

        static string SavePath(string text) => pathscript.SaveDataName(pathscript.UnDuckStringBecauseItIsDuckedByDefault(text));

        static Shape ReadShape(string savePath, out string why)
        {
            why = "no " + Extension + " file: the game's terrain";
            if (string.IsNullOrEmpty(savePath)) return Shape.Off;
            var p = savePath + Extension;
            if (!File.Exists(p)) return Shape.Off;
            foreach (var raw in File.ReadAllLines(p))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                if (Shape.TryParse(line, out var shape)) { why = Path.GetFileName(p); return shape; }
                why = Path.GetFileName(p) + " not readable ('" + line + "'): the game's terrain";
                return Shape.Off;
            }
            return Shape.Off;
        }

        // Every scene change goes through ResetStuff (new game, load, main menu, joining): no save read yet. Loading a
        // save reads it (ReadSave) before the map starts (LoadMap -> FStart).
        [HarmonyPatch(typeof(DataFromMenuScript), nameof(DataFromMenuScript.ResetStuff))]
        [HarmonyPostfix]
        static void WorldReset() => _readSave = null;

        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.ReadSave))]
        [HarmonyPostfix]
        static void FromReadSave(string _name) => _readSave = _name;   // already the data file's path

        /// The map starts generating (menuhandler.LoadMap -> FStart -> RestartMap -> terrainGenSettings.FStart).
        [HarmonyPatch(typeof(mapSettingScript), nameof(mapSettingScript.FStart))]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        static void BeforeMapStart(mapSettingScript __instance, int _seed, bool _newGame)
        {
            try { Start(__instance, _seed, _newGame); }
            catch (Exception e) { Plugin.Once("world choice", e); Current = Shape.Off; _map = null; }
        }

        static void Start(mapSettingScript map, int seed, bool newGame)
        {
            var d = DataFromMenuScript.s;
            if (menuhandler.s == null || !ReferenceEquals(map, menuhandler.s.currentMainMap) || d == null || d.mainmenu) return;   // the menu's map
            _map = map; Seed = seed;
            if (map.imageMapLoad != null || map.bspOpen != null || map.terrainGenSettings == null || map.terrainGenSettings.Count == 0)
            {
                Current = Shape.Off; Source = "not a generated map";
            }
            else if (RevampLink.TakeHostShape(out var host))
            {
                Current = host; Source = "the TLD Revamp host's";
            }
            else if (d.multi && !syncScript.IsHostOrSingle())
            {
                Current = Shape.Off; Source = "the game's own multiplayer join: nothing carries the host's terrain";
            }
            else if (newGame)
            {
                Current = NewGameUi.Chosen(); Source = "new game";
            }
            else
            {
                Current = ReadShape(_readSave, out var why); Source = "save, " + why;
            }
            Plugin.Log.LogInfo($"world {seed} ({Source}): crazy terrain {Current}");
        }

        /// Every save of the world (the save screen's and the autosave): its shape beside it, or no file for the game's
        /// terrain (a file there from an earlier world of that name goes).
        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.Save))]
        [HarmonyPostfix]
        static void WithSave(string _text, bool __runOriginal)
        {
            if (!__runOriginal || RevampLink.InHostWorld) return;
            try
            {
                string path = SavePath(_text) + Extension;
                if (Current.On && _map != null) File.WriteAllText(path, Header + "\n" + Current.Describe() + "\n");
                else if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception e) { Plugin.Log.LogWarning("the world's shape wasn't saved: " + e.Message); }
        }

        /// The game's autosave rotation (autosave1 -> 2 -> 3, before writing the new autosave1) moves the save files;
        /// their shape files move the same way. Only when the autosave really runs, and last, after RevaMP's blockers.
        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.AutoSave))]
        [HarmonyPrefix, HarmonyPriority(Priority.Last)]
        static void RotateWithAutosaves(bool __runOriginal)
        {
            if (!__runOriginal) return;
            try
            {
                const string x = Extension;
                string d1 = pathscript.SaveDataName(pathscript.autosaveName1), d2 = pathscript.SaveDataName(pathscript.autosaveName2),
                       d3 = pathscript.SaveDataName(pathscript.autosaveName3);
                if (!File.Exists(d1)) return;
                if (File.Exists(d3) && File.Exists(d2)) Del(d3 + x);
                if (File.Exists(d2)) { Del(d3 + x); Mv(d2 + x, d3 + x); }
                Del(d2 + x); Mv(d1 + x, d2 + x);
            }
            catch (Exception e) { Plugin.Log.LogWarning("autosave rotation of the shape files: " + e.Message); }

            void Del(string p) { if (File.Exists(p)) File.Delete(p); }
            void Mv(string a, string b) { if (File.Exists(a)) File.Move(a, b); }
        }
    }
}
