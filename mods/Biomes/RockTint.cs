using System;
using System.Collections.Generic;
using UnityEngine;

namespace Biomes
{
    /// The colour of bare rock, and from how steep the ground is rock. The game's terrain shader draws every steep slope with one rock texture, tinted with
    /// its cliff colour (_CliffColor1, an orange-brown). Right for canyons, mesas and badlands, but in the Extreme Peaks
    /// and Mountains it made the rock walls a sandy pink (2026-12-13; grey granite looked right in the game). The tint
    /// is one setting for the whole world, so it follows the player: warm grey among the mountains, the game's own
    /// elsewhere, fading over seconds as the mountains' share of the land around changes. Each player's own view.
    public static class RockTint
    {
        public static bool On = true;
        public static Color Mountain = new Color(0.70f, 0.62f, 0.55f, 1f);
        public static float Amount;
        static float _target, _next;
        static readonly Dictionary<Material, (Color tint, float min, float max)> _game = new Dictionary<Material, (Color, float, float)>();
        /// Among the mountains the rock texture starts at ~30-37 degrees (the slope's normal.y 0.86-0.80), not the
        /// game's ~19 (0.945): gentler high ground shows its snow, scree and meadow; the faces stay rock.
        public static float MountainSlopeMin = 0.86f, MountainSlopeMax = 0.80f;
        /// In the dunes a steep face is sand too: the rock texture there in a darker sand, coming in slowly from ~10 to ~23 degrees
        /// (playtest 2026-12-24: red cuts along every dune; with one colour for all of it the dunes could not be seen).
        public static float Sand, SandSlopeMin = 0.985f, SandSlopeMax = 0.92f; public static Color SandFace = new Color(0.74f, 0.54f, 0.37f, 1f); static float _sand;
        static float _applied = -1, _appliedSand = -1;
        static bool _appliedBiomes;
        /// In Biomes worlds rock starts on slopes from GentleSlopeMin (normal.y 0.99, ~8 degrees) rather than the game's
        /// 1 (any slope at all, full at ~19): a road's bank of 14-18 degrees over flat land stood out as two pale rock
        /// bands along the road (2026-12-14, measured in the game). Steeper faces are rock as before.
        public static float GentleSlopeMin = 0.99f;

        public static void Again() => _applied = -1;
        public static string GameTint() { foreach (var kv in _game) return kv.Value.ToString(); return "none"; }

        /// Every frame, from the plugin's runner.
        public static void Tick()
        {
            var w = Landscape.World;
            bool active = On && w != null && WorldChoice.Active && mainscript.s != null && mainscript.s.player != null;
            if (active && Time.time >= _next)
            {
                _next = Time.time + 0.5f;
                var g = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
                var bw = w.Regions.Weights(g.x, g.z);
                _target = Mathf.Clamp01((float)(bw.Of(Core.Biome.ExtremePeaks) + bw.Of(Core.Biome.Mountains)));
                _sand = Mathf.Clamp01((float)bw.Of(Core.Biome.Dunes) * 1.5f);
            }
            if (!active) _target = _sand = 0;
            Sand = Mathf.MoveTowards(Sand, _sand, Time.deltaTime / 6f);
            Amount = Mathf.MoveTowards(Amount, _target, Time.deltaTime / 6f);
            bool biomes = On && WorldChoice.Active;
            if (Mathf.Abs(Amount - _applied) < 0.004f && Mathf.Abs(Sand - _appliedSand) < 0.004f && biomes == _appliedBiomes) return;
            _applied = Amount; _appliedSand = Sand; _appliedBiomes = biomes;
            if (_game.Count == 0 || Time.frameCount % 600 == 0) Find();
            foreach (var kv in _game)
            {
                if (kv.Key == null) continue;
                kv.Key.SetColor("_CliffColor1", Color.Lerp(Color.Lerp(kv.Value.tint, Mountain, Amount), SandFace, Sand));
                float min = biomes ? Mathf.Min(kv.Value.min, GentleSlopeMin) : kv.Value.min;
                kv.Key.SetFloat("_CliffSlopeMin", Mathf.Lerp(Mathf.Lerp(min, MountainSlopeMin, Amount), SandSlopeMin, Sand));
                kv.Key.SetFloat("_CliffSlopeMax", Mathf.Lerp(Mathf.Lerp(kv.Value.max, MountainSlopeMax, Amount), SandSlopeMax, Sand));
            }
        }

        /// The terrain materials (the near tiles' and the two distant layers') and their own tint.
        static void Find()
        {
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                if (m != null && m.shader != null && m.shader.name == "TerrainBiome" && !_game.ContainsKey(m) && m.HasProperty("_CliffColor1"))
                    _game[m] = (m.GetColor("_CliffColor1"), m.GetFloat("_CliffSlopeMin"), m.GetFloat("_CliffSlopeMax"));
        }
    }
}
