using System;
using BepInEx.Configuration;
using TLDRevamp.Multiplayer;

namespace Biomes
{
    /// Biomes' settings, for a wide range of PCs (2026-12-08). They are BepInEx config entries, so TLD Revamp's
    /// mods list shows them in the game (its Settings button on Biomes), and they apply at once. The list sorts by
    /// section, then key: the preset alone under Graphics (first), the rest under Trees. Test switches live in a
    /// separate file (Plugin), so players never see them. Water (draw distance, waves) has its own section; the
    /// preset sets its distance too.
    ///
    /// Two kinds:
    ///  - Graphics: each player's own (how far trees are drawn, how far they are full models, cards, fade, shadows).
    ///    They change what is drawn, never where a tree stands: the spawner puts trees on a fixed grid whatever its draw
    ///    distance, so players with different graphics settings still have the same trees.
    ///  - Forest density, also each player's own (2026-12-08: a host's density for everyone is a big issue for
    ///    weak PCs). Every density uses the same grid of tree spots and only the chance differs, and the spawner rolls
    ///    one fixed number per spot: so a sparser forest is exactly a part of a denser one (same spots, same models,
    ///    same turn). In multiplayer a tree only a denser player has is solid only for them; each car follows its
    ///    driver's game, so a dense driver can stop at a tree a sparse player does not see, never the other way round
    ///    in their own view. A change rebuilds the forest around you.
    ///
    /// Measured on the bench (i5-3470 + GTX 1080 Ti, 720p, 2026-12-08): the processor is the limit, and its cost is the
    /// number of tree objects, so Full tree distance is the setting that matters most for fps; tree draw distance adds
    /// cards (cheap); shadows made no difference there but help weaker graphics cards.
    public static class Settings
    {
        public enum Presets { Low, Medium, High, Ultra, Custom }
        public enum Densities { Sparse, Normal, Dense, VeryDense }

        static ConfigEntry<Presets> _preset;
        static ConfigEntry<int> _draw, _full, _water, _treeShadowM, _farWater;
        static ConfigEntry<bool> _cards, _shadows, _forestGrass, _waves, _mist, _gpu, _ownShaders, _boards, _pictureShadows;
        static ConfigEntry<float> _fade;
        static ConfigEntry<Densities> _density;
        static bool _presetting;

        /// The forest density in use now (this player's setting).
        public static Densities WorldDensity = Densities.Normal;

        // Low / Medium / High / Ultra: tree draw distance, full tree distance, shadows, forest density, water distance
        // (1200 m: about as far as the land is drawn in detail; further, water would show over far hills)
        static readonly (int draw, int full, bool shadows, Densities density, int water)[] PresetValues =
            { (400, 100, false, Densities.Sparse, 600), (800, 150, true, Densities.Normal, 1200), (1000, 180, true, Densities.Dense, 1200), (1200, 220, true, Densities.VeryDense, 1200) };

        public static void Bind(ConfigFile cfg, ModInfo mod)
        {
            _preset = cfg.Bind("Graphics", "Preset", Presets.Medium,
                "Sets the tree settings for your PC: Low for weak processors, Ultra for strong ones. Changing one of them makes this Custom.");
            _draw = cfg.Bind("Trees", "DrawDistance", 800, new ConfigDescription(
                "How far away trees are drawn, in metres. Far trees are cheap pictures, so this costs little.", new AcceptableValueRange<int>(150, 1500)));
            _full = cfg.Bind("Trees", "FullModelDistance", 150, new ConfigDescription(
                "Up to how far trees are full 3D models, in metres; beyond, pictures. With GPU trees the models end at about a third of it, and the pictures show each tree from the side you are on.",
                new AcceptableValueRange<int>(50, 400)));
            _cards = cfg.Bind("Trees", "FarPictures", true,
                "Far trees as pictures (much faster). Off: every tree a full model, as far as they are drawn (slow in forests).");
            _fade = cfg.Bind("Trees", "Fade", 0.6f, new ConfigDescription(
                "Seconds over which trees fade between picture and full model. 0: they switch at once.", new AcceptableValueRange<float>(0f, 1.5f)));
            _shadows = cfg.Bind("Trees", "Shadows", true, "Trees cast shadows. Off helps weaker graphics cards.");
            // (on by default since the version after 0.1.0. There it was off and called experimental, under [Trees]: its own
            // section now, so a config file written by 0.1.0 with the old default doesn't keep it off)
            _gpu = cfg.Bind("Graphics", "GpuTrees", true,
                "Near trees drawn by the graphics card in batches instead of one game object each. Much less work for the processor, and a forest appears at once. Same trees, same look. Turn it off only if trees look wrong on your PC.");
            _gpu.SettingChanged += (s, e) => ApplyGraphics();
            _treeShadowM = cfg.Bind("Trees", "ShadowDistance", 0, new ConfigDescription(
                "GPU trees: trees farther than this (m) cast no shadow; shadows are the biggest cost of a forest for the graphics card. 0: as far as the game draws shadows.",
                new AcceptableValueRange<int>(0, 300)));
            _treeShadowM.SettingChanged += (s, e) => ApplyGraphics();
            // Measured 2026-12-19 (bench, 4K, the ModPlay tree settings): +2 to +4 % standing in a forest, nothing
            // measurable while driving; the ground under far trees a little lighter. Off by default (not worth
            // it as a default, but a good option for players).
            _pictureShadows = cfg.Bind("Trees", "PictureShadows", false,
                "GPU trees: trees past 30 m cast their shadow from a flat picture instead of their full model. A few % faster on slow graphics cards; shadows under far trees look slightly lighter. Off: every tree casts its own shadow.");
            _pictureShadows.SettingChanged += (s, e) => ApplyGraphics();
            _boards = cfg.Bind("Trees", "FarBillboards", true,
                "Far trees as one picture each that turns to face you, instead of two crossed pictures: looks the same, less work for the graphics card. Off: crossed pictures. Needs Biomes' shaders.");
            _boards.SettingChanged += (s, e) => ApplyGraphics();
            _ownShaders = cfg.Bind("Trees", "BiomesShaders", true,
                "Leaves and far trees drawn with Biomes' own shader: both sides of each leaf from one copy, half the work for the graphics card (most of all for shadows). Same look. Off: the game's shader. Applies after a restart.");
            _forestGrass = cfg.Bind("Trees", "ForestGrass", true,
                "The game's own grass under the leafy forests (as on the prairie). Off: a bare forest floor. Applies to the ground made after the change.");
            Landscape.ForestGrass = _forestGrass.Value;
            _forestGrass.SettingChanged += (s, e) => Landscape.ForestGrass = _forestGrass.Value;
            _density = cfg.Bind("Trees", "Density", Densities.Normal,
                "How many trees forests have. Fewer trees run faster; a sparser forest keeps a part of the same trees, so in multiplayer everyone's trees still stand in the same places. Changing it rebuilds the forest around you.");

            _water = cfg.Bind("Water", "DrawDistance", 1200, new ConfigDescription(
                "How far away rivers and lakes are drawn, in metres. Lower it on weak PCs: far water is built in the background and drawn every frame.",
                new AcceptableValueRange<int>(300, 1200)));
            _farWater = cfg.Bind("Water", "FarRiverDistance", 11500, new ConfigDescription(
                "How far away rivers and lakes are still shown beyond the draw distance (coarser, seen from a height), in metres. 0: off.",
                new AcceptableValueRange<int>(0, 14000)));
            _farWater.SettingChanged += (s, e) => ApplyWater();
            _waves = cfg.Bind("Water", "Waves", true, "Small waves moving on rivers and lakes. Off: still water.");
            _waves.SettingChanged += (s, e) => ApplyWater();
            _mist = cfg.Bind("Weather", "SwampMist", true, "A pale mist in swamps, thickest at dawn and at night.");
            Mist.On = _mist.Value;
            _mist.SettingChanged += (s, e) => Mist.On = _mist.Value;

            if (_preset.Value != Presets.Custom) UsePreset(_preset.Value);
            _preset.SettingChanged += (s, e) => { if (_preset.Value != Presets.Custom) UsePreset(_preset.Value); };
            EventHandler custom = (s, a) => { if (!_presetting && _preset.Value != Presets.Custom) _preset.Value = Presets.Custom; ApplyGraphics(); };
            _draw.SettingChanged += custom; _full.SettingChanged += custom; _shadows.SettingChanged += custom; _water.SettingChanged += custom;
            _cards.SettingChanged += (s, e) => ApplyGraphics();
            _fade.SettingChanged += (s, e) => ApplyGraphics();
            _density.SettingChanged += (s, e) => { if (!_presetting && _preset.Value != Presets.Custom) _preset.Value = Presets.Custom; SetWorldDensity(_density.Value); };

            WorldDensity = _density.Value;
            ApplyGraphics();
            ApplyDensityValues();
        }

        static void UsePreset(Presets p)
        {
            var (draw, full, shadows, density, water) = PresetValues[(int)p];
            _presetting = true;
            try { _draw.Value = draw; _full.Value = full; _shadows.Value = shadows; _density.Value = density; _water.Value = water; }
            finally { _presetting = false; }
            ApplyGraphics();
        }

        /// The graphics settings into the running game (also mid-world).
        static void ApplyGraphics()
        {
            Plugin.ForestDrawDistance = _draw.Value;
            FarForest.NearM = Math.Min(_full.Value, _draw.Value - 30);
            FarForest.FadeS = _fade.Value;
            if (_gpu != null) { Shaders.Load(); FarForest.Gpu = _gpu.Value && Shaders.TreeBatch != null; }   // (batches without that shader stand without the sun)
            if (_boards != null) FarForest.SetBillboards(_boards.Value);
            if (_treeShadowM != null) FarForest.TreeShadowM = _treeShadowM.Value;
            if (_pictureShadows != null) FarForest.ShadowProxyM = _pictureShadows.Value ? FarForest.PictureShadowsM : 0f;
            if (FarForest.On != _cards.Value) { FarForest.On = _cards.Value; if (!FarForest.On) FarForest.Reset(); }
            Scenery.ApplyGraphics(_draw.Value, _shadows.Value);
            ApplyWater();
        }

        /// Water: how far it is drawn (tiles beyond go at the next update) and its waves.
        static void ApplyWater()
        {
            if (_water != null) WaterSurfaces.DrawM = _water.Value;
            if (_farWater != null) FarWater.FarM = _farWater.Value;
            if (_waves != null) WaterSurfaces.SetWaves(_waves.Value);
        }

        /// One grid of tree spots for every density (7.5 m), only the chance differs: trees per area as the earlier
        /// Sparse 13 m / Normal 9.5 m / Dense 8.5 m / Very dense 7.5 m grids had.
        public const float Spacing = 7.5f;

        static void ApplyDensityValues()
        {
            Plugin.ForestSpacing = Spacing;
            switch (WorldDensity)
            {
                case Densities.Sparse: Plugin.ForestDensity = 0.15f; break;
                case Densities.Dense: Plugin.ForestDensity = 0.505f; break;
                case Densities.VeryDense: Plugin.ForestDensity = 0.7f; break;
                default: Plugin.ForestDensity = 0.374f; break;
            }
        }

        public static void SetWorldDensity(Densities d)
        {
            if (d == WorldDensity) return;
            WorldDensity = d;
            ApplyDensityValues();
            Scenery.Rebuild();
        }

        public static bool Shadows => _shadows == null || _shadows.Value;
        public static bool OwnShaders => _ownShaders == null || _ownShaders.Value;
    }
}
