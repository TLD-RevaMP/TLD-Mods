using System;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace CrazyTerrain
{
    /// The ground of the game's built-in maps is terrainGenSettings.Height: the sum of terrainNoises, each a list of
    /// noise layers (wavelength freq in metres, amplitude ampl in metres, octaves) under a mask and a sideways warp.
    /// The detailed terrain, the distant terrain, the roads (each road point takes the ground's height), the buildings
    /// and the scenery all read it, on the main thread and on TLD Revamp's worker threads alike.
    ///
    /// So the shape is a change of those numbers, made once when the world's settings start (terrainGenSettings.FStart,
    /// from mapSettingScript.RestartMap, before any tile, road or building exists):
    ///  - every height layer's amplitude times HeightScale: taller mountains and deeper valleys;
    ///  - every height layer's wavelength (and its warp) times WidthScale: narrower, steeper hills below 1;
    ///  - one more entry in terrainNoises, unmasked: bumps and ridges a few hundred metres across;
    ///  - the snow line (and its noise) times HeightScale, so the snow lies where the game has it.
    /// The masks (where the game puts hills at all) stay as they are, so the world keeps its layout and its biomes.
    ///
    /// Before FStart the map's own numbers are put back (as its prefab has them), so FStart seeds every layer exactly as
    /// the game does (the biome layers too, which come after the terrain layers in the same Random), and a second
    /// FStart never stacks the change. The bump layer takes its own seed from the world's.
    [HarmonyPatch]
    internal static class Terrain
    {
        sealed class Original
        {
            public terrainGenSettings.Noises[] Noises;
            public double SnowMin, SnowMax;
            public terrainGenSettings.noiseSetting SnowNoise;
        }

        static readonly ConditionalWeakTable<terrainGenSettings, Original> Originals = new ConditionalWeakTable<terrainGenSettings, Original>();

        /// Set while the diagnostics build a copy of the game's own ground (Diag.Vanilla): no shape for it.
        internal static bool Bypass;

        /// The bump layer: wavelength and amplitude per unit of Bumps (metres), three octaves.
        internal const float BumpWavelength = 160f, BumpAmplitude = 22f;

        public static long Applied;
        public static string LastApplied = "";

        static Original OriginalOf(terrainGenSettings s) =>
            Originals.GetValue(s, x => new Original { Noises = Copy(x.terrainNoises), SnowMin = x.snowMinHeight, SnowMax = x.snowMaxHeight, SnowNoise = x.snowHeightNoise });

        /// The map's own layers as it had them before any FStart (their seeds come from FStart).
        internal static terrainGenSettings.Noises[] OriginalNoises(terrainGenSettings s) => Copy(OriginalOf(s).Noises);

        /// The map's own terrain layers and snow line onto another setting (the diagnostics' copy of the game's ground).
        internal static void CopyOriginal(terrainGenSettings from, terrainGenSettings to)
        {
            var o = OriginalOf(from);
            to.terrainNoises = Copy(o.Noises);
            to.snowMinHeight = o.SnowMin; to.snowMaxHeight = o.SnowMax;
            to.snowHeightNoise = o.SnowNoise;
        }

        internal static terrainGenSettings.Noises[] Copy(terrainGenSettings.Noises[] src)
        {
            if (src == null) return null;
            var a = (terrainGenSettings.Noises[])src.Clone();
            for (int i = 0; i < a.Length; i++)
                if (a[i].noises != null) a[i].noises = (terrainGenSettings.noiseSetting[])a[i].noises.Clone();
            return a;
        }

        [HarmonyPatch(typeof(terrainGenSettings), nameof(terrainGenSettings.FStart))]
        [HarmonyPrefix]
        private static void BeforeStart(terrainGenSettings __instance)
        {
            try
            {
                if (__instance.terrainNoises == null) return;
                var o = OriginalOf(__instance);
                __instance.terrainNoises = Copy(o.Noises);
                __instance.snowMinHeight = o.SnowMin; __instance.snowMaxHeight = o.SnowMax;
                __instance.snowHeightNoise = o.SnowNoise;
            }
            catch (Exception e) { Plugin.Once("restoring the map's terrain layers", e); }
        }

        [HarmonyPatch(typeof(terrainGenSettings), nameof(terrainGenSettings.FStart))]
        [HarmonyPostfix]
        private static void AfterStart(terrainGenSettings __instance, mapSettingScript _setting)
        {
            try
            {
                if (Bypass || __instance.terrainNoises == null || !World.Shapes(_setting)) return;
                var shape = World.Current;
                __instance.terrainNoises = Shaped(__instance.terrainNoises, shape, _setting.seed);
                // the snow line rises with the mountains, so snow lies where the game has it (the biomes keep their places)
                __instance.snowMinHeight *= shape.HeightScale; __instance.snowMaxHeight *= shape.HeightScale;
                __instance.snowHeightNoise.ampl *= shape.HeightScale;
                Applied++;
                LastApplied = World.Current + " on '" + __instance.name + "' (" + __instance.terrainNoises.Length + " layer groups)";
                Plugin.Log.LogInfo("terrain: " + LastApplied);
            }
            catch (Exception e) { Plugin.Once("shaping the terrain", e); }
        }

        /// The world's layers (already seeded by FStart) with the shape: a new array, the given one is left as it is.
        internal static terrainGenSettings.Noises[] Shaped(terrainGenSettings.Noises[] seeded, Shape shape, int seed)
        {
            var a = Copy(seeded);
            if (!shape.On) return a;
            float h = shape.HeightScale, w = shape.WidthScale;
            for (int i = 0; i < a.Length; i++)
            {
                var n = a[i];
                n.deformNoiseDir.freq *= w;
                n.deformNoiseStr.freq *= w;
                n.deformNoiseStr.ampl *= w;   // the warp: metres sideways, as wide as the hills
                if (n.noises != null)
                    for (int j = 0; j < n.noises.Length; j++)
                    {
                        n.noises[j].ampl *= h;
                        n.noises[j].freq *= w;
                    }
                a[i] = n;
            }
            if (!Landforms.Patched) return a;   // our entries need the hook that computes them
            var extra = new System.Collections.Generic.List<terrainGenSettings.Noises>();
            if (shape.Bumps > 0f) extra.Add(Landforms.MarkBumps(BumpLayer(shape.Bumps, seed)));
            if (shape.Mountains > 0f) extra.Add(Landforms.Mountains(shape.Mountains, shape.Intensity, seed));
            if (shape.Cliffs > 0f) extra.Add(Landforms.Cliffs(shape.Cliffs, shape.Intensity, seed));
            if (shape.Canyons > 0f) extra.Add(Landforms.Canyons(shape.Canyons, shape.Intensity, seed));
            int n0 = a.Length;
            Array.Resize(ref a, n0 + extra.Count);
            for (int i = 0; i < extra.Count; i++) a[n0 + i] = extra[i];
            return a;
        }

        /// Unmasked (a mask or warp of freq 0 counts as none in the game's code): ridges a few hundred metres across with
        /// finer bumps on them. coverage 0, transition 1: the layer's whole 0..1 range, as the game's own layers use it.
        internal static terrainGenSettings.Noises BumpLayer(float bumps, int seed)
        {
            var rnd = new System.Random(unchecked(seed * 31 + 0x43724154));   // "CrAT"
            var ridges = new terrainGenSettings.noiseSetting
            {
                nf = terrainGenSettings.NoiseFunction.invSqr,
                freq = BumpWavelength, ampl = BumpAmplitude * bumps,
                coverage = 0f, transition = 1f,
                octaves = 2, lacunarity = 0.5f, persistence = 0.45f,
            };
            ridges.FStart(rnd.Next(int.MinValue, int.MaxValue));
            var fine = new terrainGenSettings.noiseSetting
            {
                nf = terrainGenSettings.NoiseFunction.def,
                freq = BumpWavelength * 0.3f, ampl = BumpAmplitude * 0.25f * bumps,
                coverage = 0f, transition = 1f,
                octaves = 1, lacunarity = 0.5f, persistence = 0.5f,
            };
            fine.FStart(rnd.Next(int.MinValue, int.MaxValue));
            return new terrainGenSettings.Noises
            {
                maskNoise = new terrainGenSettings.noiseSetting(),
                deformNoiseDir = new terrainGenSettings.noiseSetting(),
                deformNoiseStr = new terrainGenSettings.noiseSetting(),
                noises = new[] { ridges, fine },
            };
        }
    }
}
