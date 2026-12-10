using System;
using HarmonyLib;
using UnityEngine;

namespace CrazyTerrain
{
    /// Landforms the game's noise layers can't make: ridged mountain ranges, stepped mesas with cliff walls, canyons
    /// with flat floors and steep walls, and the roughness bumps. Each is one more entry of terrainNoises (so every
    /// reader of the ground has it: the game's Height on the main thread, TLD Revamp's worker copies of Height, which
    /// call the game's Noises.Noise on a copy of the entry), and this prefix on Noises.Noise computes it instead of the
    /// game's code. An entry is ours when its first layer's function is past the game's (Mark + kind): that layer is
    /// only the marker (freq 0); the real layers follow it.
    ///
    /// Roads: a road point takes the ground's height (roadGenScript.UpdDotChunk for its dots, PointOnRoad along it, and
    /// TLD Revamp's worker copy of PointOnRoad). For those the cliffs, canyons and bumps count as nothing and the
    /// mountains as broad humps, so a road cuts through a mesa and crosses a canyon on a causeway, and the ground beside
    /// it is pulled to it as the game pulls ground to any road (Height with the road list). Everything else (terrain,
    /// buildings, scenery, the start) stands on the whole ground.
    [HarmonyPatch]
    internal static class Landforms
    {
        public enum Kind { Bumps = 1, Mountains = 2, Cliffs = 3, Canyons = 4 }
        const int Mark = 100;

        [ThreadStatic] static int _roadPass;
        /// The prefix is in place: without it the game's code would read our entries as plain layers, so none are added.
        public static bool Patched;

        public static void CheckPatched(string owner)
        {
            var info = Harmony.GetPatchInfo(AccessTools.Method(typeof(terrainGenSettings.Noises), nameof(terrainGenSettings.Noises.Noise)));
            Patched = false;
            if (info != null) foreach (var pr in info.Prefixes) if (pr.owner == owner) Patched = true;
            if (!Patched) Plugin.Log.LogWarning("the landforms' noise hook isn't in place: no mountains, cliffs, canyons or roughness");
        }

        // ------------------------------------------------------------------ evaluation

        [HarmonyPatch(typeof(terrainGenSettings.Noises), nameof(terrainGenSettings.Noises.Noise))]
        [HarmonyPrefix]
        static bool NoisePrefix(ref terrainGenSettings.Noises __instance, Vector3d _gpos, ref double __result)
        {
            var ns = __instance.noises;
            if (ns == null || ns.Length == 0 || (int)ns[0].nf < Mark) return true;   // the game's own entry
            __result = Evaluate((Kind)((int)ns[0].nf - Mark), ref __instance, _gpos);
            return false;
        }

        static double Evaluate(Kind kind, ref terrainGenSettings.Noises g, Vector3d p)
        {
            bool road = _roadPass > 0;
            if (road && kind != Kind.Mountains) return 0.0;
            double m = 1.0;
            if (g.maskNoise.freq != 0f)
            {
                m = g.maskNoise.Noise(p);
                if (m <= 0.0) return 0.0;
            }
            if (g.deformNoiseDir.freq != 0f)
            {
                double dir = g.deformNoiseDir.Noise(p) * Math.PI * 2.0, str = g.deformNoiseStr.Noise(p);
                p.x += Math.Cos(dir) * str;
                p.z += Math.Sin(dir) * str;
            }
            var ns = g.noises;
            float ampl = ns[0].ampl;
            switch (kind)
            {
                case Kind.Bumps:
                {
                    double h = 0.0;
                    for (int i = 1; i < ns.Length; i++) h += ns[i].Noise(p);
                    return h * m;
                }
                case Kind.Mountains:
                {
                    // ridged: 1 - |n| squared, three octaves, peaks sharpened; for roads one broad unsquared octave
                    if (road) return ampl * 0.6 * Ridge(ns[1], p, 1.0, false) * m;
                    double h = Ridge(ns[1], p, 1.0, true) + 0.45 * Ridge(ns[1], p, 0.5, true) + 0.2 * Ridge(ns[1], p, 0.25, true);
                    return ampl * Math.Pow(h / 1.65, 1.4) * m;
                }
                case Kind.Cliffs:
                {
                    // terraces: the noise spread over 0..1 and cut into steps; each step a flat top and a steep riser
                    double v = 0.75 * V(ns[1], p, 1.0) + 0.25 * V(ns[1], p, 0.4);
                    double s = Clamp01((v - 0.32) / 0.36) * ns[0].octaves, step = Math.Floor(s), f = s - step;
                    double k = ns[0].persistence;   // the riser's half width, as a part of a step
                    double t = (step + Smooth(0.5 - k, 0.5 + k, f)) / ns[0].octaves;
                    return ampl * t * m;
                }
                case Kind.Canyons:
                {
                    // the line where the noise crosses its middle, cut down: a flat floor out to w0, walls out to w1;
                    // a second, finer field gives side canyons half as deep
                    double w0 = ns[0].coverage, w1 = ns[0].transition;
                    double a = Math.Abs(2.0 * V(ns[1], p, 1.0) - 1.0), b = Math.Abs(2.0 * V(ns[2], p, 1.0) - 1.0);
                    double d = Math.Max(1.0 - Smooth(w0, w1, a), 0.5 * (1.0 - Smooth(w0, w1, b)));
                    return -ampl * d * m;
                }
            }
            return 0.0;
        }

        /// A layer's plain 0..1 value at freq times f (coverage 0, transition 1: the game's own mapping of its noise).
        static double V(terrainGenSettings.noiseSetting n, Vector3d p, double f) => n.NoOctaveNoise(p, f, 1.0) / n.ampl;

        static double Ridge(terrainGenSettings.noiseSetting n, Vector3d p, double f, bool squared)
        {
            double r = 1.0 - Math.Abs(2.0 * V(n, p, f) - 1.0);
            return squared ? r * r : r;
        }

        static double Smooth(double a, double b, double x)
        {
            double t = Clamp01((x - a) / (b - a));
            return t * t * (3.0 - 2.0 * t);
        }

        static double Clamp01(double v) => v < 0.0 ? 0.0 : v > 1.0 ? 1.0 : v;

        /// The ground's height as a road point takes it (the diagnostics).
        public static double RoadHeight(terrainGenSettings s, Vector3d p)
        {
            _roadPass++;
            try { return s.Height(p); }
            finally { _roadPass--; }
        }

        /// Which of our kinds an entry is, or 0 for the game's own.
        public static int KindOf(terrainGenSettings.Noises g) =>
            g.noises != null && g.noises.Length > 0 && (int)g.noises[0].nf >= Mark ? (int)g.noises[0].nf - Mark : 0;

        // ------------------------------------------------------------------ road heights

        [HarmonyPatch(typeof(roadGenScript), nameof(roadGenScript.UpdDotChunk))]
        [HarmonyPrefix]
        static void DotsIn() => _roadPass++;

        [HarmonyPatch(typeof(roadGenScript), nameof(roadGenScript.UpdDotChunk))]
        [HarmonyFinalizer]
        static void DotsOut() => _roadPass--;

        [HarmonyPatch(typeof(roadGenScript), nameof(roadGenScript.PointOnRoad))]
        [HarmonyPrefix]
        static void PointIn() => _roadPass++;

        [HarmonyPatch(typeof(roadGenScript), nameof(roadGenScript.PointOnRoad))]
        [HarmonyFinalizer]
        static void PointOut() => _roadPass--;

        /// TLD Revamp's ParallelRoadGen runs a copy of PointOnRoad on worker threads, whose height call is its own
        /// ParallelRoadGen.Height(settings, point): the road pass there too.
        public static void PatchRevamp(Harmony harmony)
        {
            var t = AccessTools.TypeByName("TLDRevamp.Fixes.ParallelRoadGen");
            if (t == null) return;
            var h = AccessTools.Method(t, "Height", new[] { typeof(terrainGenSettings), typeof(Vector3d) });
            if (h == null)
            {
                Plugin.Log.LogWarning("TLD Revamp's ParallelRoadGen changed: roads it builds on worker threads may climb cliffs and drop into canyons.");
                return;
            }
            harmony.Patch(h, prefix: new HarmonyMethod(typeof(Landforms), nameof(PointIn)), finalizer: new HarmonyMethod(typeof(Landforms), nameof(PointOut)));
        }

        // ------------------------------------------------------------------ the entries

        static terrainGenSettings.noiseSetting Layer(System.Random rnd, float freq, float ampl = 1f)
        {
            var n = new terrainGenSettings.noiseSetting { nf = terrainGenSettings.NoiseFunction.def, freq = freq, ampl = ampl, coverage = 0f, transition = 1f, octaves = 0, lacunarity = 0.5f, persistence = 0.5f };
            n.FStart(rnd.Next(int.MinValue, int.MaxValue));
            return n;
        }

        /// Regions: the game's sin mask, on where its noise is in the top `share` (about), with a soft edge.
        static terrainGenSettings.noiseSetting Mask(System.Random rnd, float freq, float share)
        {
            var n = new terrainGenSettings.noiseSetting { nf = terrainGenSettings.NoiseFunction.sin, freq = freq, ampl = 1f, coverage = share, transition = 0.12f, octaves = 0, lacunarity = 0.5f, persistence = 0.5f };
            n.FStart(rnd.Next(int.MinValue, int.MaxValue));
            return n;
        }

        static terrainGenSettings.noiseSetting Marker(Kind kind, float ampl) =>
            new terrainGenSettings.noiseSetting { nf = (terrainGenSettings.NoiseFunction)(Mark + (int)kind), freq = 0f, ampl = ampl };

        /// How much of the world each choice covers: Off, Few, Some, Many (about).
        static readonly float[] Shares = { 0f, 0.12f, 0.22f, 0.36f };

        static float Share(float level) => Shares[Math.Max(0, Math.Min(Shares.Length - 1, (int)Math.Round(level)))];

        public static terrainGenSettings.Noises Mountains(float level, float intensity, int seed)
        {
            var rnd = new System.Random(unchecked(seed * 31 + 0x4D6F756E));   // "Moun"
            return new terrainGenSettings.Noises
            {
                maskNoise = Mask(rnd, 18000f, Share(level)),
                noises = new[] { Marker(Kind.Mountains, 350f * intensity), Layer(rnd, 2600f) },
            };
        }

        public static terrainGenSettings.Noises Cliffs(float level, float intensity, int seed)
        {
            var rnd = new System.Random(unchecked(seed * 31 + 0x436C6966));   // "Clif"
            var marker = Marker(Kind.Cliffs, 150f * intensity);
            marker.octaves = 3;           // steps
            marker.persistence = 0.07f;   // the riser's half width, as a part of a step
            var dir = Layer(rnd, 700f);
            var str = Layer(rnd, 500f, 70f);
            return new terrainGenSettings.Noises
            {
                maskNoise = Mask(rnd, 11000f, Share(level)),
                deformNoiseDir = dir, deformNoiseStr = str,
                noises = new[] { marker, Layer(rnd, 1500f) },
            };
        }

        public static terrainGenSettings.Noises Canyons(float level, float intensity, int seed)
        {
            var rnd = new System.Random(unchecked(seed * 31 + 0x43616E79));   // "Cany"
            var marker = Marker(Kind.Canyons, 85f * intensity);
            marker.coverage = 0.022f;     // the floor's half width in noise units
            marker.transition = 0.045f;   // where the walls end
            var dir = Layer(rnd, 1100f);
            var str = Layer(rnd, 900f, 140f);
            return new terrainGenSettings.Noises
            {
                maskNoise = Mask(rnd, 13000f, Share(level)),
                deformNoiseDir = dir, deformNoiseStr = str,
                noises = new[] { marker, Layer(rnd, 3400f), Layer(rnd, 1300f) },
            };
        }

        /// The roughness bumps (Terrain.BumpLayer) as our entry, so roads leave them out.
        public static terrainGenSettings.Noises MarkBumps(terrainGenSettings.Noises bumps)
        {
            var layers = new terrainGenSettings.noiseSetting[bumps.noises.Length + 1];
            layers[0] = Marker(Kind.Bumps, 0f);
            Array.Copy(bumps.noises, 0, layers, 1, bumps.noises.Length);
            bumps.noises = layers;
            return bumps;
        }
    }
}
