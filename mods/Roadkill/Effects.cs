using UnityEngine;

namespace Roadkill
{
    /// What a roadkill does, decided once on the machine that saw it (Hits):
    ///  - a burst of the game's own blood particles where they touched and the car's own crash-blood sound, here and on
    ///    every other player's machine (an event: Net);
    ///  - splats on the car (Splats), made where the car is run - here, or on the car owner's machine (an event);
    ///  - blood on the body (Bodies) and a stain on the road under the hit, and a smear where the body comes to rest
    ///    (Stains).
    internal static class Effects
    {
        internal const float FullKmh = 110f;   // hits this fast or faster get the most blood
        private static AudioClip _clip;

        internal static float Strength(float speedMs) => Mathf.Clamp01(Mathf.InverseLerp(Plugin.MinKmh.Value, FullKmh, speedMs * 3.6f));

        internal static void Roadkill(Hits.Kill k)
        {
            var t = k.T; var car = t.Car;
            float strength = Strength(t.Speed);
            bool reduced = Plugin.Reduced;
            if (car.SBlood01 != null) _clip = car.SBlood01;
            Vector3 travel = car.RB != null && car.RB.velocity.sqrMagnitude > 1f ? car.RB.velocity.normalized : -t.Into;

            int drops = Burst(t.Point, travel, strength, k.Size, k.Human);
            Net.SendBurst(t.Point, travel, strength, k.Size, k.Human);

            int splats = 0;
            if (Revamp.Simulated(car.transform.root.gameObject)) splats = Splats.OnHit(t, strength, k.Size, reduced, k.Human);
            else Net.SendCarHit(k, strength);   // another player's car: its owner puts the blood on it

            int marks = Bodies.Bleed(k, strength);
            Stains.FromHit(k, strength, travel);
            Plugin.Log.LogInfo($"roadkill: {car.transform.root.name} ran over a {k.Kind.ToString().ToLowerInvariant()} (size {k.Size:F2}) at {t.Speed * 3.6f:F0} km/h: " +
                               $"{drops} drops, {splats} splats, {marks} marks on the body");
        }

        /// The burst alone: on every machine (here, and from Net for the others). Returns the drops.
        internal static int Burst(Vector3 point, Vector3 travel, float strength, float size, bool human)
        {
            if (human) size = 1.6f;   // a person holds a lot more blood than a rabbit
            int count = (int)(Mathf.Lerp(15f, 60f, strength) * Mathf.Lerp(0.7f, 1.3f, size) * (Plugin.Reduced ? 0.5f : 1f));
            try { mainscript.s.Particle(mainscript.particle.blood, point, (travel + Vector3.up * 0.6f).normalized, count); }
            catch (System.Exception e) { Plugin.Fault("blood burst", e); }
            try
            {
                var clip = Clip();
                if (clip != null) mainscript.PlayClipAtPoint(clip, point, Mathf.Lerp(0.6f, 1f, strength), true, mainscript.AudioPriorities[6]);
            }
            catch (System.Exception e) { Plugin.Fault("blood sound", e); }
            return count;
        }

        /// The car's crash-blood sound (every car carries the same clip).
        private static AudioClip Clip()
        {
            if (_clip != null || mainscript.s == null || mainscript.s.Cars == null) return _clip;
            foreach (var c in mainscript.s.Cars) if (c != null && c.SBlood01 != null) { _clip = c.SBlood01; break; }
            return _clip;
        }
    }
}
