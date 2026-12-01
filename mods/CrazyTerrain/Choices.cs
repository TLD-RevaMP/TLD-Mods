using System;
using BepInEx.Configuration;

namespace CrazyTerrain
{
    /// The settings' values as players pick them: on the new-game screen's row and on TLD Revamp's mods list, whose
    /// Settings card shows a config with a list of values as one button that steps through them.
    internal sealed class Choices
    {
        public readonly string[] Names;
        public readonly float[] Values;

        Choices(string[] names, float[] values) { Names = names; Values = values; }

        public static readonly Choices Intensity = new Choices(
            new[] { "Off", "25%", "50%", "100%", "150%", "200%", "300%" },
            new[] { 0f, 0.25f, 0.5f, 1f, 1.5f, 2f, 3f });
        public static readonly Choices Height = new Choices(
            new[] { "x1", "x1.5", "x2", "x3", "x4", "x6", "x8", "x10" },
            new[] { 1f, 1.5f, 2f, 3f, 4f, 6f, 8f, 10f });
        public static readonly Choices Roughness = new Choices(
            new[] { "Off", "Low", "Medium", "High", "Extreme" },
            new[] { 0f, 0.5f, 1f, 2f, 3f });
        public static readonly Choices Width = new Choices(
            new[] { "x0.25", "x0.4", "x0.55", "x0.7", "x0.85", "x1", "x1.25", "x1.5", "x2", "x3" },
            new[] { 0.25f, 0.4f, 0.55f, 0.7f, 0.85f, 1f, 1.25f, 1.5f, 2f, 3f });

        public static readonly Choices Landform = new Choices(
            new[] { "Off", "Few", "Some", "Many" },
            new[] { 0f, 1f, 2f, 3f });

        public AcceptableValueList<string> Acceptable => new AcceptableValueList<string>(Names);

        public int IndexOf(string name)
        {
            int i = Array.IndexOf(Names, name);
            return i;
        }

        /// A name's value; an unknown name (a hand-edited file) is the fallback.
        public float ValueOf(string name, float fallback)
        {
            int i = IndexOf(name);
            return i >= 0 ? Values[i] : fallback;
        }

        /// The choice nearest a value (a world's shape as the list shows it).
        public string NameOf(float v)
        {
            int best = 0;
            for (int i = 1; i < Values.Length; i++) if (Math.Abs(Values[i] - v) < Math.Abs(Values[best] - v)) best = i;
            return Names[best];
        }
    }
}
