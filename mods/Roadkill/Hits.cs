using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Roadkill
{
    internal enum Kind : byte { Rabbit = 0, Worker = 1, Player = 2 }

    /// Which deaths are roadkill.
    ///  - Rabbits (aiscript) and the mansion's workers (newAiScript): their breakablescript hears every touch on their
    ///    body (OnCollisionEnter, and OnTriggerEnter for trigger colliders); a touch by a car is kept for a moment. One that
    ///    dies within WindowS of such a touch, hit at MinKmh or faster, was run over. The game kills it either way - in the
    ///    same touch (breakablescript.TryBreak → Break → Die) or a frame later from the jolt (aiscript.accelerationDeath) -
    ///    and both reach Die, which is where it counts. Only the machine that runs the car decides (RevaMP hands it the
    ///    creature before the touch).
    ///  - The player: the game kills a player on foot whose speed changes too fast (fpscontroller.FallDamage → Death). A
    ///    car moving at MinKmh or faster with its body within reach of the player at that moment ran them over. The
    ///    victim's own machine decides (the car may be another player's).
    internal static class Hits
    {
        internal const float WindowS = 0.3f;
        internal const float PlayerReachM = 1.6f;   // a car's surface this near the player's chest when they died

        internal struct Touch
        {
            public carscript Car;
            public Collider CarCollider;
            public Vector3 Point;      // world, where they touched
            public Vector3 Into;       // world, the way the creature went into the car (unit)
            public float Speed;        // m/s, how fast they met
            public float Time;
        }

        /// One roadkill: the touch, what was killed, how big, and its body (the saved item with the corpse; may be null).
        internal struct Kill
        {
            public Touch T;
            public Kind Kind;
            public float Size;         // rabbits 0..1 (the game's size); people 1
            public GameObject Body;
            public bool Human => Kind != Kind.Rabbit;
        }

        private static readonly Dictionary<Object, Touch> Last = new Dictionary<Object, Touch>();
        private static float _pruneAt;
        internal static long Touches, Kills, Roadkills, TooSlow, Workers, Players;

        private static Object Creature(breakablescript b) => b == null ? null : b.AI != null ? (Object)b.AI : b.newAI;

        private static void Record(breakablescript b, Collider carCol, Vector3 point, Vector3 thisCenter, float speed)
        {
            var who = Creature(b);
            if (!Plugin.Enabled.Value || who == null || carCol == null) return;
            var car = carCol.GetComponentInParent<carscript>();
            if (car == null) return;
            Touches++;
            if (Last.TryGetValue(who, out var old) && Time.time - old.Time <= WindowS && old.Speed >= speed) return;   // keep the harder touch
            Last[who] = new Touch { Car = car, CarCollider = carCol, Point = point, Into = IntoCar(car, point, thisCenter), Speed = speed, Time = Time.time };
            if (Time.time > _pruneAt) Prune();
        }

        /// Into the car: from the creature to the contact, and the way the car came at it when it was moving.
        private static Vector3 IntoCar(carscript car, Vector3 point, Vector3 center)
        {
            Vector3 into = point - center;
            into = into.sqrMagnitude > 1e-6f ? into.normalized : Vector3.zero;
            if (car.RB != null && car.RB.velocity.sqrMagnitude > 9f) into = (into - 2f * car.RB.velocity.normalized).normalized;
            if (into.sqrMagnitude < 0.5f) into = -car.transform.forward;
            return into;
        }

        private static void Prune()
        {
            _pruneAt = Time.time + 5f;
            var gone = new List<Object>();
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
                    if (c == null || c.collider == null || Creature(__instance) == null) return;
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
                    if (c == null || c.attachedRigidbody == null || Creature(__instance) == null || __instance.noTrigger) return;
                    var center = __instance.transform.position;
                    var rb = __instance.AI != null ? (__instance.AI.move != null ? __instance.AI.move.RB : null) : __instance.newAI.rb;
                    float speed = (c.attachedRigidbody.velocity - (rb != null ? rb.velocity : Vector3.zero)).magnitude;
                    Record(__instance, c, c.ClosestPoint(center), center, speed);
                }
                catch (System.Exception e) { Plugin.Fault("roadkill touch", e); }
            }
        }

        /// A creature died: was it run over?
        private static void CreatureDied(Object who, Kind kind, float size, Component at)
        {
            Kills++;
            if (!Plugin.Enabled.Value || !Last.TryGetValue(who, out var t) || t.Car == null || Time.time - t.Time > WindowS) return;
            Last.Remove(who);
            // a fleeing rabbit meets the car slower than the car goes: the car's own speed counts too
            float carSpeed = SpeedOf(t.Car);
            t.Speed = Mathf.Max(t.Speed, carSpeed * 0.8f);
            if (t.Speed * 3.6f < Plugin.MinKmh.Value) { TooSlow++; return; }
            // In a session one machine decides. A rabbit: the one that runs the car (RevaMP gives it the rabbit before the
            // touch, and its death reaches the others as a copy's). A worker stays with the machine that runs it, which
            // sees the hit first-hand (another machine's car is a copy there, and Effects sends the splats to its owner);
            // the car's machine only gets the worker's death later, as a copy's.
            var save = at.GetComponentInParent<tosaveitemscript>();
            var decides = kind == Kind.Worker ? (save != null ? save.gameObject : at.gameObject) : t.Car.transform.root.gameObject;
            if (!Revamp.Simulated(decides)) return;
            Roadkills++;
            if (kind == Kind.Worker) Workers++;
            Effects.Roadkill(new Kill { T = t, Kind = kind, Size = size, Body = save != null ? save.gameObject : null });
        }

        [HarmonyPatch(typeof(aiscript), nameof(aiscript.Die))]
        private static class RabbitDied
        {
            private static void Prefix(aiscript __instance, out bool __state) => __state = __instance.alive;

            private static void Postfix(aiscript __instance, bool __state)
            {
                if (!__state) return;   // already dead: the game calls Die again for a body
                try { CreatureDied(__instance, Kind.Rabbit, __instance.nyul != null ? __instance.nyul.size : 0.5f, __instance); }
                catch (System.Exception e) { Plugin.Fault("roadkill", e); }
            }
        }

        [HarmonyPatch(typeof(newAiScript), nameof(newAiScript.Die))]
        private static class WorkerDied
        {
            private static void Prefix(newAiScript __instance, out bool __state) => __state = __instance.died;

            private static void Postfix(newAiScript __instance, bool __state)
            {
                if (__state || !__instance.died) return;
                try { CreatureDied(__instance, Kind.Worker, 1f, __instance); }
                catch (System.Exception e) { Plugin.Fault("roadkill (worker)", e); }
            }
        }

        /// The player's own death (fpscontroller.Death2: the body is the corpse it has just let go, spawnedRagdol).
        [HarmonyPatch(typeof(fpscontroller), "Death2")]
        private static class PlayerDied
        {
            private static void Prefix(fpscontroller __instance, out bool __state) => __state = __instance.died;

            private static void Postfix(fpscontroller __instance, bool __state)
            {
                if (__state || !__instance.died) return;
                try { RunOver(__instance); }
                catch (System.Exception e) { Plugin.Fault("roadkill (player)", e); }
            }
        }

        /// Cars near the player and how fast they move, from where they were the frame before: another player's car is a
        /// kinematic copy here, whose rigidbody says 0 (global positions: a floating-origin shift is no movement).
        private static readonly Dictionary<carscript, (Vector3d At, float Time, float Speed)> Moving = new Dictionary<carscript, (Vector3d, float, float)>();
        private static readonly List<carscript> _gone = new List<carscript>();

        internal static void Tick()
        {
            if (mainscript.s == null || mainscript.s.Cars == null || mainscript.s.player == null) { Moving.Clear(); return; }
            var me = mainscript.s.player.transform.position;
            float now = Time.time;
            foreach (var car in mainscript.s.Cars)
            {
                if (car == null) continue;
                if ((car.transform.position - me).sqrMagnitude > 60f * 60f) { Moving.Remove(car); continue; }
                var at = mainscript.GlobalFromUnityPos(car.transform.position);
                float speed = 0f;
                if (Moving.TryGetValue(car, out var was) && now - was.Time > 1e-4f)
                {
                    var d = at - was.At;
                    speed = Mathf.Lerp(was.Speed, (float)System.Math.Sqrt(d.x * d.x + d.y * d.y + d.z * d.z) / (now - was.Time), 0.5f);
                }
                Moving[car] = (at, now, speed);
            }
            _gone.Clear();
            foreach (var k in Moving.Keys) if (k == null) _gone.Add(k);
            foreach (var k in _gone) Moving.Remove(k);
        }

        internal static float SpeedOf(carscript car)
        {
            float v = car.RB != null ? car.RB.velocity.magnitude : 0f;
            return Moving.TryGetValue(car, out var m) ? Mathf.Max(v, m.Speed) : v;
        }

        internal static void RunOver(fpscontroller p)
        {
            if (!Plugin.Enabled.Value || p == null || p.Bsitting || p.Bdriving || mainscript.s == null || mainscript.s.Cars == null) return;
            var chest = p.transform.position + Vector3.up * 0.8f;
            carscript best = null; Collider bestCol = null; Vector3 bestPoint = default; float bestD = PlayerReachM;
            foreach (var car in mainscript.s.Cars)
            {
                if (car == null || car.RB == null || SpeedOf(car) * 3.6f < Plugin.MinKmh.Value) continue;
                if ((car.transform.position - chest).sqrMagnitude > 15f * 15f) continue;
                foreach (var col in car.transform.root.GetComponentsInChildren<Collider>(false))
                {
                    if (col == null || col.isTrigger || !col.enabled || col is WheelCollider) continue;
                    if (col.GetComponentInParent<gumiscript>() != null || col.GetComponentInParent<wheelscript>() != null) continue;   // the blood goes on the body, not a tyre
                    if (col is MeshCollider mc && !mc.convex) continue;   // ClosestPoint needs a convex shape
                    var q = col.ClosestPoint(chest);
                    float d = (q - chest).magnitude;
                    if (d < bestD) { bestD = d; best = car; bestCol = col; bestPoint = q; }
                }
            }
            if (best == null) return;
            Roadkills++; Players++;
            var t = new Touch { Car = best, CarCollider = bestCol, Point = bestPoint, Into = IntoCar(best, bestPoint, chest), Speed = SpeedOf(best), Time = Time.time };
            Effects.Roadkill(new Kill { T = t, Kind = Kind.Player, Size = 1f, Body = p.spawnedRagdol });
        }
    }
}
