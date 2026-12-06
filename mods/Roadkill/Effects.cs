using UnityEngine;

namespace Roadkill
{
    /// What a roadkill does at the moment of the hit: a burst of the game's own blood particles where they touched, the
    /// car's own crash-blood sound, and splats on the car (Splats).
    internal static class Effects
    {
        internal const float FullKmh = 110f;   // hits this fast or faster get the most blood

        internal static void Roadkill(Hits.Touch t, float size)
        {
            float kmh = t.Speed * 3.6f;
            float strength = Mathf.Clamp01(Mathf.InverseLerp(Plugin.MinKmh.Value, FullKmh, kmh));
            bool reduced = Plugin.Reduced;
            var car = t.Car;
            Vector3 travel = car.RB != null && car.RB.velocity.sqrMagnitude > 1f ? car.RB.velocity.normalized : -t.Into;

            // Burst: the blood flies on with the car and up.
            int count = (int)(Mathf.Lerp(15f, 60f, strength) * Mathf.Lerp(0.7f, 1.3f, size) * (reduced ? 0.5f : 1f));
            try { mainscript.s.Particle(mainscript.particle.blood, t.Point, (travel + Vector3.up * 0.6f).normalized, count); }
            catch (System.Exception e) { Plugin.Fault("blood burst", e); }
            try
            {
                if (car.SBlood01 != null)
                    mainscript.PlayClipAtPoint(car.SBlood01, t.Point, Mathf.Lerp(0.6f, 1f, strength), true, mainscript.AudioPriorities[6]);
            }
            catch (System.Exception e) { Plugin.Fault("blood sound", e); }

            int splats = Splats.OnHit(t, strength, size, reduced);
            Plugin.Log.LogInfo($"roadkill: {car.transform.root.name} hit a rabbit (size {size:F2}) at {kmh:F0} km/h: {count} drops, {splats} splats");
        }
    }
}
