using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Biomes.Core;
using HarmonyLib;
using UnityEngine.Rendering;
using UnityEngine;

namespace Biomes
{
    /// The scenery of a Biomes world: which of the game's scattered objects (cacti, rocks, dead trees, grass tufts, the
    /// big rock formations) grow in which biome and how densely, and forests of cartoony low-poly trees (TreeMaker).
    ///
    /// The game's scenery spawner (objGenScript) picks one biome number per 1 km chunk and scales each category by
    /// its multiplier for that number (three numbers: desert, snow, grass). In a Biomes world the spawner's own lookup
    /// returns a Biomes biome instead (3 + the biome, so 0-2 keep their meaning), every category's multiplier list is
    /// extended with a value per Biomes biome, and tree categories are added. Where biomes fade into each other
    /// a chunk takes one of them at random by weight, so a forest thins out into the prairie chunk by chunk.
    [HarmonyPatch]
    public static class Scenery
    {
        public const int Offset = 3;                          // the game's own numbers stay 0..2
        public static readonly int AboveTreeLine = Offset + (int)Biome.Count;   // bare mountain tops
        public static readonly int Codes = AboveTreeLine + 1;
        public static long ChunksAsked;
        public static string Trees = "none";

        /// Density per Biomes biome for each of the game's categories (by name), in Biome order, then above the tree line.
        static readonly Dictionary<string, float[]> GameCategories = new Dictionary<string, float[]>
        {
            //                       Hills Forest Dunes Mesas Salt  Canyon Mount Prair Badl  Taiga  WinF  Swamp Peaks AboveTL
            ["Cacti"] =      new[] { 1f,   0f,    1f,   1f,   0f,   0.6f,  0f,   0f,   0.3f, 0f,    0f, 0f, 0f,    0f },
            ["Grass"] =      new[] { 1f,   0.5f,  0.2f, 0.4f, 0f,   0.3f,  0.5f, 1f,   0.1f, 0.25f, 0.15f, 1.2f, 0.6f, 0.2f },
            ["SmallRocks"] = new[] { 1f,   0.3f,  0.6f, 1f,   0.05f,1f,    1f,   0.25f,1f,   0.5f,  0.4f, 0.15f, 1.2f,  1.5f },
            ["Rocks"] =      new[] { 1f,   0.3f,  0.5f, 1f,   0f,   1.5f,  1.5f, 0.2f, 1f,   0.5f,  0.4f, 0.05f, 1.6f,  2f },
            ["Trees"] =      new[] { 0f,   0f,    0.1f, 0.2f, 0f,   0.3f,  0f,   0f,   0.4f, 0f,    0f, 0.3f, 0f,    0f },   // the game's tree: dead stubs in dry land only; green land gets ours
            ["BigRocks"] =   new[] { 1f,   0f,    0f,   0f,   0f,   0f,    0f,   0f,   0f,   0f,    0f, 0f, 0f,    0f },   // the game's huge formations: only in today's hills (2026-12-08 one stood 48 m high across the road in a mesa field, 120 m off the road was not enough)
            ["SmallRocksApril"] = new[] { 1f, 1f, 1f,   1f,   1f,   1f,    1f,   1f,   1f,   1f,    1f, 1f, 1f,    1f },
        };

        /// The trees: from a model pack (PackTrees) or cartoony low-poly ones made in code (TreeMaker), density per
        /// Biomes biome as above. The bare and snowy broadleaf trees only come with the Vegetation pack (veg, elb).
        //                                                                    Hills Forest Dunes Mesas Salt Canyon Mount Prair Badl  Taiga WinF Swamp Peaks AboveTL
        static readonly (string name, TreeMaker.Kind kind, float[] density)[] TreeCategories =
        {
            ("BiomesLeafy",     TreeMaker.Kind.Leafy,      new[] { 0.06f, 1f,    0f,   0f,   0f,  0f,    0.15f, 0.03f, 0f,   0f,   0f, 0.12f, 0.12f,    0f }),
            ("BiomesBirch",     TreeMaker.Kind.Birch,      new[] { 0.02f, 0.35f, 0f,   0f,   0f,  0f,    0f,    0.02f, 0f,   0f,   0f, 0.1f, 0.05f,    0f }),
            ("BiomesLight",     TreeMaker.Kind.LeafyLight, new[] { 0.02f, 0.2f,  0f,   0f,   0f,  0f,    0f,    0.03f, 0f,   0f,   0f, 0.05f, 0f,    0f }),
            ("BiomesPine",      TreeMaker.Kind.Pine,       new[] { 0.01f, 0.35f, 0f,   0f,   0f,  0f,    0.7f,  0f,    0f,   0.15f,0f, 0.04f, 0.8f,    0f }),
            ("BiomesSnowPine",  TreeMaker.Kind.SnowPine,   new[] { 0f,    0f,    0f,   0f,   0f,  0f,    0f,    0f,    0f,   1f,   0.4f, 0f, 0f,  0f }),   // not in mountains: their tree line is below the snow
            ("BiomesSnowLeafy", TreeMaker.Kind.SnowLeafy,  new[] { 0f,    0f,    0f,   0f,   0f,  0f,    0f,    0f,    0f,   0f,   1f, 0f, 0f,    0f }),
            ("BiomesBare",      TreeMaker.Kind.Bare,       new[] { 0f,    0f,    0f,   0.02f,0f,  0.07f, 0f,    0f,    0.15f,0f,   0.15f, 0.45f, 0f, 0f }),   // dead trees in dry land (the only trees there); leafless ones among the snowy
            ("BiomesBush",      TreeMaker.Kind.Bush,       new[] { 0.08f, 1f,    0f,   0f,   0f,  0f,    0.3f,  0.12f, 0f,   0f,   0f, 0.6f, 0.25f,    0f }),
            ("BiomesSnowBush",  TreeMaker.Kind.SnowBush,   new[] { 0f,    0f,    0f,   0f,   0f,  0f,    0f,    0f,    0f,   0.2f, 0.5f, 0f, 0f,  0f }),
            // the forest floor (milestone 2): fallen logs and rocks as solid objects (grass: the game's own, Landscape)
            ("BiomesLogs",      TreeMaker.Kind.Log,        new[] { 0.02f, 0.3f,  0f,   0f,   0f,  0f,    0.15f, 0f,    0f,   0f,   0f, 0.4f, 0.15f,    0f }),
            ("BiomesSnowLogs",  TreeMaker.Kind.SnowLog,    new[] { 0f,    0f,    0f,   0f,   0f,  0f,    0f,    0f,    0f,   0.2f, 0.25f, 0f, 0f, 0f }),
            ("BiomesMossRocks", TreeMaker.Kind.MossRock,   new[] { 0.1f,  0.35f, 0f,   0f,   0f,  0f,    0.5f,  0.05f, 0f,   0f,   0f, 0.12f, 0.6f,    0f }),
            ("BiomesSnowRocks", TreeMaker.Kind.SnowRock,   new[] { 0f,    0f,    0f,   0f,   0f,  0f,    0f,    0f,    0f,   0.3f, 0.3f, 0f, 0f,  0.4f }),
        };

        // ------------------------------------------------------------------ the spawner's biome per chunk

        /// Replaces the spawner's terrainGenSettings.GetFirstBiomeInt(chunk) in categoryClass.UpdGen.
        public static int ChunkBiome(Vector3d chunk)
        {
            var w = Landscape.World;
            if (!WorldChoice.Active || w == null) return terrainGenSettings.GetFirstBiomeInt(chunk);
            ChunksAsked++;
            // a point inside the chunk and a roll, both from the chunk alone: the same on every machine
            uint h = Core.Noise.Hash((int)Math.Floor(chunk.x / 10.0), (int)Math.Floor(chunk.z / 10.0), (uint)WorldChoice.Seed ^ 0x51CE7u);
            double px = chunk.x + Core.Noise.Unit(h) * 500, pz = chunk.z + Core.Noise.Unit(Core.Noise.Hash(h, 1)) * 500;
            var bw = w.Regions.Weights(px, pz);
            double roll = Core.Noise.Unit(Core.Noise.Hash(h, 2)), sum = 0;
            Biome b = bw.Own;
            for (int i = 0; i < bw.Count; i++) { sum += bw.Weight(i); if (roll < sum) { b = bw.Get(i); break; } }
            if (b == Biome.Mountains)
            {
                double ground = w.Height(px, pz, bw);
                double line = 380 + 120 * Core.Noise.Fbm(px, pz, 3000, 3, 78);   // the tree line, below the snow
                if (ground > line) return AboveTreeLine;
            }
            if (b == Biome.ExtremePeaks)
            {
                double ground = w.Height(px, pz, bw);
                if (ground > Landscape.PeaksTreeLine + 150 * Core.Noise.Fbm(px, pz, 3000, 3, 80)) return AboveTreeLine;
            }
            return Offset + (int)b;
        }

        // ------------------------------------------------------------------ nothing grows under water

        public static long Drowned;

        /// Replaces the spawner's objs.Add(spot, object) in categoryClass.UpdGen: a spot under a river or lake
        /// (Core.Water) is left out, the game's own scenery and Biomes' alike. From the seed alone, so the same on
        /// every machine.
        public static void AddUnlessWet(Dictionary<Vector3d, objGenScript.objClass> objs, Vector3d key, objGenScript.objClass obj)
        {
            var w = Landscape.World;
            if (WorldChoice.Active && w != null && obj != null)
            {
                double level = w.WaterLevel(obj.gpos.x, obj.gpos.z);
                if (!double.IsNaN(level) && w.Height(obj.gpos.x, obj.gpos.z) < level - 0.05) { Drowned++; return; }   // under ice too: nothing grows through it
            }
            objs.Add(key, obj);
        }

        [HarmonyPatch(typeof(objGenScript.categoryClass), nameof(objGenScript.categoryClass.UpdGen))]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> SkipWetSpots(IEnumerable<CodeInstruction> instructions)
        {
            var add = AccessTools.Method(typeof(Dictionary<Vector3d, objGenScript.objClass>), "Add");
            var ours = AccessTools.Method(typeof(Scenery), nameof(AddUnlessWet));
            int n = 0;
            foreach (var ins in instructions)
            {
                if (ins.Calls(add)) { ins.opcode = System.Reflection.Emit.OpCodes.Call; ins.operand = ours; n++; }
                yield return ins;
            }
            if (n != 1) Plugin.Log.LogWarning("scenery: expected one spot added in the spawner, found " + n + " (scenery may stand in water)");
        }

        [HarmonyPatch(typeof(objGenScript.categoryClass), nameof(objGenScript.categoryClass.UpdGen))]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> UseChunkBiome(IEnumerable<CodeInstruction> instructions)
        {
            var game = AccessTools.Method(typeof(terrainGenSettings), nameof(terrainGenSettings.GetFirstBiomeInt), new[] { typeof(Vector3d) });
            var ours = AccessTools.Method(typeof(Scenery), nameof(ChunkBiome));
            int n = 0;
            foreach (var ins in instructions)
            {
                if (ins.Calls(game)) { ins.operand = ours; n++; }
                yield return ins;
            }
            if (n != 1) Plugin.Log.LogWarning("scenery: expected one biome lookup in the spawner, found " + n + " (scenery stays the game's)");
        }

        /// Rock sounds get the chunk's biome number: map ours back to the game's three.
        [HarmonyPatch(typeof(soundplayscript), nameof(soundplayscript.FStart))]
        [HarmonyPrefix]
        private static void GameNumberForSounds(ref int _currentBiome)
        {
            if (_currentBiome >= Offset) _currentBiome = GameNumber(_currentBiome);
        }

        public static int GameNumber(int code)
        {
            if (code < Offset) return code;
            if (code >= AboveTreeLine) return 2;
            return (int)Core.Biomes.Game((Biome)(code - Offset));
        }

        // ------------------------------------------------------------------ the categories

        /// Before the spawner starts (inside the map's start, after WorldChoice decided): extend the categories.
        [HarmonyPatch(typeof(objGenScript), nameof(objGenScript.FStart))]
        [HarmonyPrefix]
        private static void BeforeSpawnerStart(objGenScript __instance)
        {
            if (!WorldChoice.Active || __instance.categories == null) return;
            try
            {
                foreach (var c in __instance.categories)
                {
                    if (c.biomeMultipliers == null) continue;
                    while (c.biomeMultipliers.Count > Offset) c.biomeMultipliers.RemoveAt(c.biomeMultipliers.Count - 1);
                    while (c.biomeMultipliers.Count < Offset) c.biomeMultipliers.Add(0f);
                    if (GameCategories.TryGetValue(c.name, out var dens))
                    {
                        // Today's hills keep the game's own: its grass value (the game's hills are "grass")
                        float hills = c.biomeMultipliers[2];
                        foreach (var d in dens) c.biomeMultipliers.Add(d);
                        c.biomeMultipliers[Offset + (int)Biome.Hills] = hills;
                    }
                    else for (int i = Offset; i < Codes; i++) c.biomeMultipliers.Add(c.biomeMultipliers[2]);
                    // the game's big rocks keep 4 m off the road, measured from their centre: one of a few metres stood
                    // 1.6 m into the road in canyon land (2026-12-09, where Biomes has many rocks); 9 m, as our trees
                    if (c.name == "Rocks" || c.name == "BigRocks") c.minDistFromRoad = Math.Max(c.minDistFromRoad, 9f);
                    // small rocks and grass tufts never on the asphalt: the game lets a small rock within 5 m of the road's
                    // middle keep a quarter of its chance (nearRoadMultiplier), and grass has no distance at all; in the
                    // peaks, rich in small rocks, 5 rocks and a tuft stood on the serpentine (2026-12-14). Strictly none
                    // within 4.5 m of the middle now; beyond it, as the game.
                    if (c.name == "SmallRocks" || c.name == "SmallRocksApril" || c.name == "Grass")
                    {
                        if (c.minDistFromRoad < OffAsphalt || c.nearRoadMultiplier != 0f) { c.minDistFromRoad = Math.Max(c.minDistFromRoad, OffAsphalt); c.nearRoadMultiplier = 0f; }
                    }
                }
                AddTrees(__instance);
            }
            catch (Exception e) { Plugin.Once("scenery", e); }
        }

        /// How far from the road's middle small scattered objects keep at the least (m): its asphalt and a little more.
        public const float OffAsphalt = 4.5f;

        static readonly Dictionary<string, TreeMaker.Kind> _kinds = new Dictionary<string, TreeMaker.Kind>();
        public static bool KindOf(string category, out TreeMaker.Kind kind) => _kinds.TryGetValue(category ?? "", out kind);

        /// A tree category's density, spacing and draw distance from the settings (Settings).
        static void Size(objGenScript.categoryClass c, TreeMaker.Kind kind)
        {
            bool bush = kind == TreeMaker.Kind.Bush || kind == TreeMaker.Kind.SnowBush;
            bool bare = kind == TreeMaker.Kind.Bare;   // lone dead trees: a wider grid, so they stand apart
            bool sparse = TreeMaker.IsUnder(kind);   // logs and rocks: here and there
            c.chanceMultiplier = Plugin.ForestDensity * (bush ? 0.6f : 1f);
            c.gridSize = bush ? Plugin.ForestSpacing * 0.6f : bare ? Plugin.ForestSpacing * 2.5f : sparse ? Plugin.ForestSpacing * 3f : Plugin.ForestSpacing;
            c.drawDistMin = c.drawDistMax = DrawFor(kind, Plugin.ForestDrawDistance);
            foreach (var p in c.prefabs) if (p?.prefab != null) Shadows(p.prefab, Settings.Shadows);
        }

        /// How far a kind is drawn for the tree draw distance: bushes are small, logs and rocks low.
        static float DrawFor(TreeMaker.Kind kind, float draw) =>
            kind == TreeMaker.Kind.Bush || kind == TreeMaker.Kind.SnowBush ? draw * 0.45f : TreeMaker.IsUnder(kind) ? draw * 0.6f : draw;

        static void Shadows(GameObject go, bool on)
        {
            foreach (var r in go.GetComponentsInChildren<MeshRenderer>(true))
                if (r.gameObject.name != "impostor") r.shadowCastingMode = on ? ShadowCastingMode.On : ShadowCastingMode.Off;
        }

        static IEnumerable<objGenScript.categoryClass> Ours()
        {
            foreach (var gen in UnityEngine.Object.FindObjectsOfType<objGenScript>())
                if (gen.categories != null)
                    foreach (var c in gen.categories)
                        if (c?.name != null && c.name.StartsWith("Biomes") && _kinds.ContainsKey(c.name)) yield return c;
        }

        /// Draw distance and shadows into a running world (the spawner reads the draw distance every frame and only
        /// sizes its chunks by it: where trees stand does not change).
        public static void ApplyGraphics(int draw, bool shadows)
        {
            if (!WorldChoice.Active) return;
            foreach (var c in Ours())
            {
                var kind = _kinds[c.name];
                c.drawDistMin = c.drawDistMax = DrawFor(kind, draw);
                bool on = shadows;
                foreach (var p in c.prefabs) if (p?.prefab != null) Shadows(p.prefab, on);
                foreach (var ch in c.generatedChunks.Values) foreach (var o in ch.objs.Values) if (o.obj != null) Shadows(o.obj, on);
            }
        }

        /// A new forest density mid-world (the host's arriving, or the setting changed): the trees around go and the
        /// spawner makes them again with the new density.
        public static void Rebuild()
        {
            if (!WorldChoice.Active) return;
            int n = 0;
            FarForest.Reset();
            foreach (var c in Ours())
            {
                foreach (var ch in c.generatedChunks.Values) foreach (var o in ch.objs.Values) if (o.obj != null) { UnityEngine.Object.Destroy(o.obj); o.obj = null; }
                c.generatedChunks.Clear(); c.chunksNeeded.Clear(); c.chunksToRemove.Clear(); c.destroyed.Clear();
                Size(c, _kinds[c.name]);
                c.lastDrawDist = -1;   // chunk size and grid again from the new spacing
                n++;
            }
            Plugin.Log.LogInfo($"scenery: forest density {Settings.WorldDensity}: {n} tree kinds made again");
        }

        static void AddTrees(objGenScript gen)
        {
            var template = gen.categories.Find(c => c.name == "Trees");
            if (template == null) { Trees = "no Trees category to copy"; return; }
            gen.categories.RemoveAll(c => c.name != null && c.name.StartsWith("Biomes"));
            var made = new List<string>();
            int k = 0;
            foreach (var (name, kind, density) in TreeCategories)
            {
                var variants = Plugin.TreeSource == "Code" ? TreeMaker.Templates(kind) : PackTrees.Catalog(Plugin.TreeSource, kind);
                if (variants == null || variants.Length == 0) continue;   // e.g. a pack without bushes
                var c = new objGenScript.categoryClass();
                foreach (var f in typeof(objGenScript.categoryClass).GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (f.Name == "biomes" || f.Name == "chunksNeeded" || f.Name == "chunksToRemove" || f.Name == "generatedChunks" || f.Name == "destroyed" || f.Name == "script") continue;
                    f.SetValue(c, f.GetValue(template));
                }
                c.name = name;
                c.rndCategoryOffset = template.rndCategoryOffset + 7919 * (++k);
                c.prefabs = new List<objGenScript.prefabClass>();
                foreach (var v in variants) c.prefabs.Add(new objGenScript.prefabClass { chance = 1f, prefab = v, randomScale = new List<objGenScript.randomPropertyClass>() });
                c.chance = new List<objGenScript.randomPropertyClass> { new objGenScript.randomPropertyClass { chance = 1f, min = 1f, max = 1f } };
                bool bush = kind == TreeMaker.Kind.Bush || kind == TreeMaker.Kind.SnowBush;
                _kinds[name] = kind;
                Size(c, kind);
                c.tollas = 0.5f;                 // anywhere in its cell: no rows
                c.minDistFromRoad = bush ? 4f : 9f;
                c.drawDistPercent = 1f;
                c.useRandomScale = true;
                c.randomScale = new List<objGenScript.randomPropertyClass> { new objGenScript.randomPropertyClass { chance = 1f, min = 0.85f, max = 1.5f } };
                c.useRandomRotY = true;
                c.useRandomRotXZ = false;
                c.biomeMultipliers = new List<float> { 0f, 0f, 0f };
                c.biomeMultipliers.AddRange(density);
                gen.categories.Add(c);
                made.Add(name);
            }
            PackTrees.DropAhead();
            Trees = string.Join(", ", made);
            Plugin.Log.LogInfo("scenery: trees " + Trees);
        }
    }
}
