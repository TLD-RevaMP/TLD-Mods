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
        static float _applied = -1;
        static bool _appliedBiomes;
        /// In Biomes worlds rock starts on slopes from GentleSlopeMin (normal.y 0.99, ~8 degrees) rather than the game's
        /// 1 (any slope at all, full at ~19): a road's bank of 14-18 degrees over flat land stood out as two pale rock
        /// bands along the road (2026-12-14, measured in the game). Steeper faces are rock as before.
        public static float GentleSlopeMin = 0.99f;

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
            }
            if (!active) _target = 0;
            Amount = Mathf.MoveTowards(Amount, _target, Time.deltaTime / 6f);
            bool biomes = On && WorldChoice.Active;
            if (Mathf.Abs(Amount - _applied) < 0.004f && biomes == _appliedBiomes) return;
            _applied = Amount; _appliedBiomes = biomes;
            if (_game.Count == 0 || Time.frameCount % 600 == 0) Find();
            foreach (var kv in _game)
            {
                if (kv.Key == null) continue;
                kv.Key.SetColor("_CliffColor1", Color.Lerp(kv.Value.tint, Mountain, Amount));
                float min = biomes ? Mathf.Min(kv.Value.min, GentleSlopeMin) : kv.Value.min;
                kv.Key.SetFloat("_CliffSlopeMin", Mathf.Lerp(min, MountainSlopeMin, Amount));
                kv.Key.SetFloat("_CliffSlopeMax", Mathf.Lerp(kv.Value.max, MountainSlopeMax, Amount));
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
