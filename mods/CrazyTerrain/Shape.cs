using System;
using System.Globalization;

namespace CrazyTerrain
{
    /// How far a world's terrain goes from the game's. Intensity is the master: 0 is the game's terrain, 1 the others
    /// as they are set, 2 twice as far from the game's (height, roughness and landforms grow in step, the width as a power).
    public struct Shape
    {
        public const float MaxIntensity = 3f, MaxHeight = 10f, MaxRoughness = 3f, MinWidth = 0.25f, MaxWidth = 4f, MaxLandform = 3f;

        public float Intensity, Height, Roughness, Width;
        /// Landforms (Landforms): 0 none, 1 few, 2 some, 3 many.
        public float Mountains, Cliffs, Canyons;

        public static readonly Shape Off = new Shape { Intensity = 0f, Height = 1f, Roughness = 0f, Width = 1f };

        /// The game's height differences times this.
        public float HeightScale => Math.Max(0.1f, 1f + (Height - 1f) * Intensity);
        /// The hills' width (the noise layers' wavelength) times this.
        public float WidthScale => Clamp((float)Math.Pow(Width, Intensity), 0.05f, 20f);
        /// The bump layer's strength (0: no bump layer).
        public float Bumps => Roughness * Intensity;

        public bool On => Intensity > 0f && (Math.Abs(HeightScale - 1f) > 1e-4f || Bumps > 1e-4f || Math.Abs(WidthScale - 1f) > 1e-4f
                                             || Mountains > 0f || Cliffs > 0f || Canyons > 0f);

        public Shape Clamped() => new Shape
        {
            Intensity = Clamp(Intensity, 0f, MaxIntensity),
            Height = Clamp(Height, 1f, MaxHeight),
            Roughness = Clamp(Roughness, 0f, MaxRoughness),
            Width = Clamp(Width, MinWidth, MaxWidth),
            Mountains = Clamp(Mountains, 0f, MaxLandform),
            Cliffs = Clamp(Cliffs, 0f, MaxLandform),
            Canyons = Clamp(Canyons, 0f, MaxLandform),
        };

        /// What the config (and the new-game screen) says for the next new game.
        public static Shape ForNewGame() => new Shape
        {
            Intensity = Choices.Intensity.ValueOf(Plugin.Intensity.Value, 1f),
            Height = Choices.Height.ValueOf(Plugin.Height.Value, 1.5f),
            Roughness = Choices.Roughness.ValueOf(Plugin.Roughness.Value, 0.5f),
            Width = Choices.Width.ValueOf(Plugin.Width.Value, 1f),
            Mountains = Choices.Landform.ValueOf(Plugin.Mountains.Value, 2f),
            Cliffs = Choices.Landform.ValueOf(Plugin.Cliffs.Value, 2f),
            Canyons = Choices.Landform.ValueOf(Plugin.Canyons.Value, 2f),
        }.Clamped();

        /// "off", or "intensity height roughness width mountains cliffs canyons": a save's .crazyterrain file and the host's Welcome.
        public string Describe() => On ? $"{F(Intensity)} {F(Height)} {F(Roughness)} {F(Width)} {F(Mountains)} {F(Cliffs)} {F(Canyons)}" : "off";

        public override string ToString() => On
            ? $"intensity {F(Intensity)} (height x{F(HeightScale)}, width x{F(WidthScale)}, bumps {F(Bumps)}, mountains {F(Mountains)}, cliffs {F(Cliffs)}, canyons {F(Canyons)})"
            : "off (the game's terrain)";

        public static bool TryParse(string s, out Shape shape)
        {
            shape = Off;
            if (string.IsNullOrEmpty(s)) return false;
            s = s.Trim();
            if (s == "off") return true;
            var f = s.Split(' ');
            if (f.Length != 7) return false;
            var v = new float[7];
            for (int i = 0; i < 7; i++)
                if (!float.TryParse(f[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) || float.IsNaN(v[i]) || float.IsInfinity(v[i])) return false;
            shape = new Shape { Intensity = v[0], Height = v[1], Roughness = v[2], Width = v[3], Mountains = v[4], Cliffs = v[5], Canyons = v[6] }.Clamped();
            return true;
        }

        static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
