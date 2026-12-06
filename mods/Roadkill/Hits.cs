using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Roadkill
{
    /// Which deaths are roadkill. A creature's breakablescript hears every touch on its body (OnCollisionEnter, and
    /// OnTriggerEnter for its trigger colliders); a touch by a car is kept for a moment. A creature that dies within
    /// WindowS of such a touch, hit at MinKmh or faster, was run over. The game kills it either way - in the same touch
    /// (breakablescript.TryBreak → Break → aiscript.Die) or a frame later from the jolt (aiscript.accelerationDeath) -
    /// and both reach aiscript.Die, which is where it counts.
    /// Rabbits only for now (aiscript); the mansion's workers (newAiScript) and players come later.
    internal static class Hits
    {
        internal const float WindowS = 0.3f;

        internal struct Touch
        {
            public carscript Car;
            public Collider CarCollider;
            public Vector3 Point;      // world, where they touched
            public Vector3 Into;       // world, the way the creature went into the car (unit)
            public float Speed;        // m/s, how fast they met
            public float Time;
        }

        private static readonly Dictionary<Transform, Touch> Last = new Dictionary<Transform, Touch>();
        private static float _pruneAt;
        internal static long Touches, Kills, Roadkills, TooSlow;

        private static void Record(breakablescript b, Collider carCol, Vector3 point, Vector3 thisCenter, float speed)
        {
            if (!Plugin.Enabled.Value || b == null || b.AI == null || carCol == null) return;
            var car = carCol.GetComponentInParent<carscript>();
            if (car == null) return;
            Touches++;
            var root = b.transform.root;
            if (Last.TryGetValue(root, out var old) && Time.time - old.Time <= WindowS && old.Speed >= speed) return;   // keep the harder touch
            // Into the car: from the creature to the contact, and the way the car came at it when it was moving.
            Vector3 into = point - thisCenter;
            into = into.sqrMagnitude > 1e-6f ? into.normalized : Vector3.zero;
            if (car.RB != null && car.RB.velocity.sqrMagnitude > 9f) into = (into - 2f * car.RB.velocity.normalized).normalized;
            if (into.sqrMagnitude < 0.5f) into = -car.transform.forward;
            Last[root] = new Touch { Car = car, CarCollider = carCol, Point = point, Into = into, Speed = speed, Time = Time.time };
            if (Time.time > _pruneAt) Prune();
        }

        private static void Prune()
        {
            _pruneAt = Time.time + 5f;
            var gone = new List<Transform>();
            foreach (var kv in Last) if (kv.Key == null || Time.time - kv.Value.Time > 2f) gone.Add(kv.Key);
            foreach (var k in gone) Last.Remove(k);
        }

        [HarmonyPatch(typeof(breakablescript), "OnCollisionEnter")]
        private static class Collided
        {
            private static void Prefix(breakablescript __instance, Collision c)
            {
                try
                {
                    if (c == null || c.collider == null || __instance.AI == null) return;
                    Vector3 point; Collider carCol = c.collider; Vector3 center = __instance.transform.position;
                    if (c.contactCount > 0)
                    {
                        var cp = c.GetContact(0);
                        point = cp.point;
                        if (cp.otherCollider != null) carCol = cp.otherCollider;
                        if (cp.thisCollider != null) center = cp.thisCollider.bounds.center;
                    }
                    else point = c.collider.ClosestPoint(center);
                    Record(__instance, carCol, point, center, c.relativeVelocity.magnitude);
                }
                catch (System.Exception e) { Plugin.Fault("roadkill touch", e); }
            }
        }

        [HarmonyPatch(typeof(breakablescript), "OnTriggerEnter")]
        private static class Triggered
        {
            private static void Prefix(breakablescript __instance, Collider c)
            {
                try
                {
                    if (c == null || c.attachedRigidbody == null || __instance.AI == null || __instance.noTrigger) return;
                    var center = __instance.transform.position;
                    var rb = __instance.AI.move != null ? __instance.AI.move.RB : null;
                    float speed = (c.attachedRigidbody.velocity - (rb != null ? rb.velocity : Vector3.zero)).magnitude;
                    Record(__instance, c, c.ClosestPoint(center), center, speed);
                }
                catch (System.Exception e) { Plugin.Fault("roadkill touch", e); }
            }
        }

        [HarmonyPatch(typeof(aiscript), nameof(aiscript.Die))]
        private static class Died
        {
            private static void Prefix(aiscript __instance, out bool __state) => __state = __instance.alive;

            private static void Postfix(aiscript __instance, bool __state)
            {
                if (!__state) return;   // already dead: the game calls Die again for a body
                try
                {
                    Kills++;
                    var root = __instance.transform.root;
                    if (!Plugin.Enabled.Value || !Last.TryGetValue(root, out var t) || t.Car == null || Time.time - t.Time > WindowS) return;
                    Last.Remove(root);
                    if (t.Speed * 3.6f < Plugin.MinKmh.Value) { TooSlow++; return; }
                    // In a session only the machine that runs the car decides (RevaMP gives it the rabbit before the touch).
                    if (!Revamp.Simulated(t.Car.transform.root.gameObject)) return;
                    Roadkills++;
                    float size = __instance.nyul != null ? __instance.nyul.size : 0.5f;
                    Effects.Roadkill(t, size);
                }
                catch (System.Exception e) { Plugin.Fault("roadkill", e); }
            }
        }
    }
}
