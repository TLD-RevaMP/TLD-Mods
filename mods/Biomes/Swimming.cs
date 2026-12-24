using System;
using HarmonyLib;
using UnityEngine;

namespace Biomes
{
    /// Swimming (milestone 3). The game has no water, so its player never swims: after the game's own movement each
    /// frame (fpscontroller.Update), a player whose chest is under a Biomes water surface (Core.Water) swims instead:
    /// no gravity, moving where the camera looks (jump: up, crouch: down, run: faster), floating back up to the surface
    /// when not diving. Waist-deep water slows walking. Under water the breath runs down (a bar at the bottom of the
    /// screen); out of breath the player takes damage, as hunger and thirst do. Under the surface the view is fogged
    /// blue-green (the surface mesh is one-sided, so from below it would look like air).
    ///
    /// Each player's own: their own game moves their own body; RevaMP's pose sync shows them to the others as it does
    /// on land.
    public static class Swimming
    {
        public static bool On = true;
        public const float MaxBreath = 30f, SwimSpeed = 2.2f, SwimRunSpeed = 3.4f, ChestBelowHead = 0.5f, KneesBelowHead = 1.2f;
        public static float Breath = MaxBreath, DrownRate = 0.045f;
        public static bool InWater, Under, Wading;
        public static double LevelHere = double.NaN, HeadDepth;
        static bool _fogSaved, _fogWas; static Color _fogColour; static float _fogDensity; static FogMode _fogMode;
        public static Color UnderColour = new Color(0.05f, 0.13f, 0.14f);
        public static float UnderDensity = 0.12f;

        [HarmonyPatch(typeof(fpscontroller), "Update")]
        static class AfterMove
        {
            static void Postfix(fpscontroller __instance)
            {
                try { Step(__instance); }
                catch (Exception e) { Plugin.Once("swimming", e); }
            }
        }

        static void Step(fpscontroller p)
        {
            var w = Landscape.World;
            if (!On || w == null || !WorldChoice.Active || p == null || p.RB == null || p.Cam == null || mainscript.s == null || p != mainscript.s.player)
            {
                Leave(p); return;
            }
            if (p.Bsitting || p.ladder || kaposztaleves.s.settings.fly) { Leave(p); return; }
            var head = mainscript.GlobalFromUnityPos(p.Cam.transform.position);
            double level = w.WaterLevel(head.x, head.z);
            // under ice there is water too: it reaches up to the ice's underside, which holds a swimmer down
            if (!double.IsNaN(level) && w.Waters.Frozen(head.x, head.z)) level = head.y < level ? level - WaterSurfaces.IceThick : double.NaN;   // (on it: walked on)
            LevelHere = level;
            HeadDepth = double.IsNaN(level) ? 0 : level - head.y;
            if (double.IsNaN(level)) { Leave(p); return; }
            Hook();
            float dt = Time.deltaTime;
            bool chest = head.y - ChestBelowHead < level;
            Wading = !chest && head.y - KneesBelowHead < level;
            Under = HeadDepth > 0.05;
            Fog(Under);
            Breathe(p, dt);
            if (Wading)
            {
                // waist-deep: the water holds the legs back
                var v = p.RB.velocity;
                float k = Mathf.Exp(-dt * 2.2f);
                p.RB.velocity = new Vector3(v.x * k, v.y, v.z * k);
            }
            if (!chest) { if (InWater) { InWater = false; p.RB.useGravity = true; } return; }
            InWater = true;
            p.RB.useGravity = false;
            var input = p.input;
            Transform cam = p.Cam.transform;
            Vector3 wish = cam.forward * (input.forward - input.backward) + cam.right * (input.right - input.left);
            if (input.jump) wish += Vector3.up;
            if (input.duck) wish += Vector3.down;
            if (wish.sqrMagnitude > 1) wish.Normalize();
            Vector3 target = wish * (input.run ? SwimRunSpeed : SwimSpeed);
            // afloat: the head is drawn back to just above the surface unless the player swims down
            bool diving = input.duck || (input.forward > 0 && cam.forward.y < -0.35f);
            if (!diving)
            {
                float rise = Mathf.Clamp((float)(level - 0.15 - (head.y - 1.45)) * 1.2f, -1f, 1.5f);   // the body floats with the head out
                if (head.y - 1.45 < level - 0.15) target.y = Mathf.Max(target.y, rise);
                else if (!input.jump) target.y = Mathf.Min(target.y, rise);
            }
            p.RB.velocity = Vector3.Lerp(p.RB.velocity, target, 1 - Mathf.Exp(-dt * 3f));
        }

        static void Breathe(fpscontroller p, float dt)
        {
            if (Under) Breath = Mathf.Max(0, Breath - dt);
            else Breath = Mathf.Min(MaxBreath, Breath + dt * 6f);
            // out of breath: about a tenth of full health a second, dead after ~10 s (the game's health is small, 5 in a
            // new game, and it applies queued damage ~2.2 times over: measured 1.1/s for 0.5/s queued, 2026-12-09)
            if (Breath <= 0 && p.survival != null) p.survival.Damage(dt * DrownRate * Mathf.Max(1f, p.survival.maxHp), Vector3.zero);
        }

        static void Leave(fpscontroller p)
        {
            if (InWater && p != null && p.RB != null) p.RB.useGravity = !kaposztaleves.s.settings.fly;
            InWater = Wading = false;
            if (Under) { Under = false; }
            Fog(false);
            Breath = Mathf.Min(MaxBreath, Breath + Time.deltaTime * 6f);
        }

        /// Under the surface: the scene fogged blue-green (restored on surfacing). Set again each frame while under, in
        /// case the game's weather sets its fog.
        static void Fog(bool under)
        {
            if (under)
            {
                if (!_fogSaved)
                {
                    _fogSaved = true; _fogWas = RenderSettings.fog; _fogColour = RenderSettings.fogColor; _fogDensity = RenderSettings.fogDensity; _fogMode = RenderSettings.fogMode;
                }
                RenderSettings.fog = true; RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogColor = UnderColour; RenderSettings.fogDensity = UnderDensity;
            }
            else if (_fogSaved)
            {
                _fogSaved = false;
                RenderSettings.fog = _fogWas; RenderSettings.fogColor = _fogColour; RenderSettings.fogDensity = _fogDensity; RenderSettings.fogMode = _fogMode;
            }
        }

        static Texture2D _bar;
        public static Color UnderTint = new Color(0.04f, 0.16f, 0.18f, 0.55f);

        /// Under the surface: the game sets its fog just before each camera renders (camscript.OnPreRender), so the
        /// water's fog is set again then, after it (Camera.onPreRender), and the screen gets a blue-green tint.
        static bool _hooked;
        public static void Hook()
        {
            if (_hooked) return;
            _hooked = true;
            Camera.onPreRender += c =>
            {
                if (!Under || c == null) return;
                RenderSettings.fog = true; RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogColor = UnderColour; RenderSettings.fogDensity = UnderDensity;
            };
        }

        /// The breath bar, while the breath is not full (from the plugin's runner).
        public static void OnGUI()
        {
            if (!On || !WorldChoice.Active) return;
            if (_bar == null) { _bar = new Texture2D(1, 1); _bar.SetPixel(0, 0, Color.white); _bar.Apply(); }
            if (Under && Event.current.type == EventType.Repaint)
            {
                var was = GUI.color; GUI.color = UnderTint;
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), _bar);
                GUI.color = was;
            }
            if (Breath >= MaxBreath - 0.01f) return;
            float w = 240, h = 8, x = (Screen.width - w) / 2, y = Screen.height - 60;
            var old = GUI.color;
            GUI.color = new Color(0, 0, 0, 0.5f); GUI.DrawTexture(new Rect(x - 2, y - 2, w + 4, h + 4), _bar);
            GUI.color = Breath > MaxBreath * 0.25f ? new Color(0.75f, 0.9f, 1f, 0.9f) : new Color(1f, 0.45f, 0.35f, 0.9f);
            GUI.DrawTexture(new Rect(x, y, w * Breath / MaxBreath, h), _bar);
            GUI.color = old;
        }
    }
}
