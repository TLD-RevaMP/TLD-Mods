using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace CarUpgrades
{
    /// Brake kits (plan §3.7, decision 16: plainly stronger, and they must stop shorter). One kit per axle. M0 measured
    /// that the game's stock brakes already lock the wheels, so more torque alone stops LONGER; a kit is more torque
    /// (it bites harder) and more grip at its wheels while the pedal is down (the bigger discs and better pads, in game
    /// terms). Sport ×1.3 torque, ×1.15 braking grip; Race ×1.6, ×1.3. No balance, no anti-lock, no fade (decisions 16–18).
    /// Looks: a disc that turns with the wheel and a caliper that steers with it, at both wheels of the kit's axle.
    /// Nothing the game saves changes: torque is added after the game's Throttle, grip after its WheelSize.
    [HarmonyPatch]
    public sealed class CupBrakes : MonoBehaviour
    {
        internal carscript Car;
        sealed class Axle { public bool Front; public partslotscript Slot; public List<Corner> Corners = new List<Corner>(); public Kind? Kit; }
        sealed class Corner { public WheelCollider W; public wheelgraphicsscript G; public GameObject Look; public Transform Disc, Caliper; public float Side; public Kind? Shown; public string Name; }
        readonly List<Axle> _axles = new List<Axle>();
        static readonly Dictionary<carscript, CupBrakes> Of = new Dictionary<carscript, CupBrakes>();
        internal static long TorqueAdds;

        internal static void Attach(carscript car)
        {
            if (car == null || Of.ContainsKey(car)) return;
            var slots = car.GetComponentsInChildren<partslotscript>(true).Where(s => s.name.StartsWith(Items.SlotBrake)).ToList();
            if (slots.Count == 0) return;
            var b = car.gameObject.AddComponent<CupBrakes>(); b.Car = car; Of[car] = b;
            var graphics = car.GetComponentsInChildren<wheelgraphicsscript>(true);
            foreach (var slot in slots)
            {
                var ax = new Axle { Front = slot.name.EndsWith("F"), Slot = slot };
                foreach (var w in car.GetComponentsInChildren<WheelCollider>(true))
                {
                    if (w.radius < 0.15f || graphics.Any(gr => gr.W2 == w) || !CupLinkGeo.Own(car, w)) continue;   // a wheel's second collider: same wheel
                    var p = car.transform.InverseTransformPoint(w.transform.position);
                    if ((p.z > 0f) != ax.Front) continue;
                    ax.Corners.Add(new Corner { W = w, G = graphics.FirstOrDefault(gr => gr.W == w), Side = Mathf.Sign(p.x), Name = "CupBrakeCorner_" + w.name });
                }
                b._axles.Add(ax);
            }
        }

        void OnDestroy() { if (Car != null) Of.Remove(Car); }

        internal static Kind? KitOn(carscript car, bool front)
        {
            if (car == null || !Of.TryGetValue(car, out var b)) return null;
            foreach (var a in b._axles) if (a.Front == front) return a.Kit;
            return null;
        }

        static void Factors(Kind k, out float torque, out float grip)
        {
            if (k == Kind.BrakeRace) { torque = 1.6f; grip = 1.3f; } else { torque = 1.3f; grip = 1.15f; }
        }

        void Update()
        {
            if (Car == null) { Destroy(this); return; }
            foreach (var a in _axles)
            {
                var part = a.Slot != null && a.Slot.hasPart() ? a.Slot.part() : null;
                var d = part != null ? part.GetComponent<CupPart>()?.D : null;
                a.Kit = d != null && d.IsBrake ? d.Kind : (Kind?)null;
                // each wheel's look checked every frame against its axle's kit (12-20: a rear wheel kept the previous kit's
                // caliper beside the new one)
                foreach (var c in a.Corners) if (c.Shown != a.Kit || (a.Kit != null && c.Look == null)) Look(c, a.Kit);
            }
        }

        internal string Status()
        {
            int looks = 0; foreach (Transform t in Car.transform) if (t.name.StartsWith("CupBrakeCorner")) looks++;
            return "{\"axles\":[" + string.Join(",", _axles.Select(a => "[" + (a.Front ? "\"F\"" : "\"R\"") + "," + (a.Kit != null ? "\"" + a.Kit + "\"" : "null") + "," + a.Corners.Count + "]")) + "],\"looks\":" + looks + "}";
        }
        internal static string StatusOf(carscript car) => car != null && Of.TryGetValue(car, out var b) ? b.Status() : "{\"axles\":null}";

        void LateUpdate()
        {
            // the caliper follows the wheel's hub (travel and steering) but doesn't spin; the disc rides the turning wheel
            foreach (var a in _axles)
            {
                if (a.Kit == null) continue;
                foreach (var c in a.Corners)
                {
                    if (c.Look == null || c.W == null) continue;
                    c.W.GetWorldPose(out var pos, out var rot);
                    var steer = Car.transform.rotation * Quaternion.Euler(0f, c.W.steerAngle, 0f);
                    var inward = steer * Vector3.right * -c.Side;
                    c.Look.transform.SetPositionAndRotation(pos + inward * 0.075f, steer * Quaternion.FromToRotation(Vector3.up, Vector3.right * c.Side));
                    if (c.Disc != null) c.Disc.rotation = rot * Quaternion.FromToRotation(Vector3.up, Vector3.right * c.Side);
                    if (c.Disc != null) c.Disc.position = pos + inward * 0.075f;
                }
            }
        }

        void Look(Corner c, Kind? kit)
        {
            // every look of this wheel goes, not only the one we hold
            foreach (Transform t in Car.transform.Cast<Transform>().ToList()) if (t.name == c.Name) Destroy(t.gameObject);
            c.Look = null; c.Disc = c.Caliper = null; c.Shown = kit;
            if (kit == null) return;
            c.Look = new GameObject(c.Name);
            c.Look.transform.SetParent(Car.transform, true);
            var (disc, cal) = Models.BrakeCorner(c.Look.transform, kit == Kind.BrakeRace);
            c.Disc = disc; c.Caliper = cal;
            // the caliper sits over the disc's front-top edge on either side of the car (local +x maps to world down on
            // the right side, so the yaw mirrors)
            cal.localRotation = Quaternion.Euler(0, c.Side > 0f ? -40f : 40f, 0);
        }

        /// After the game's Throttle: the game put brakePower × pedal on each braked wheel; a kit adds its share.
        [HarmonyPatch(typeof(carscript), nameof(carscript.Throttle))]
        [HarmonyPostfix]
        static void AfterThrottle(carscript __instance)
        {
            if (__instance.brake <= 0f || !Of.TryGetValue(__instance, out var b)) return;
            try
            {
                foreach (var a in b._axles)
                {
                    if (a.Kit == null) continue;
                    Factors(a.Kit.Value, out float torque, out _);
                    foreach (var c in a.Corners)
                        if (c.W != null && __instance.WHBrakeOnly != null && __instance.WHBrakeOnly.Contains(c.W))
                        { c.W.brakeTorque += __instance.brakePower * __instance.brake * (torque - 1f); TorqueAdds++; }
                }
            }
            catch (Exception e) { Plugin.Fault("brake torque", e); }
        }

        /// After the game's WheelSize: more grip at a kit's wheels while the pedal is down.
        [HarmonyPatch(typeof(wheelgraphicsscript), nameof(wheelgraphicsscript.WheelSize))]
        [HarmonyPostfix]
        static void AfterWheelSize(wheelgraphicsscript __instance)
        {
            var car = __instance.car; if (car == null || car.brake <= 0f || __instance.W == null || !Of.TryGetValue(car, out var b)) return;
            foreach (var a in b._axles)
            {
                if (a.Kit == null) continue;
                foreach (var c in a.Corners)
                {
                    if (c.W != __instance.W) continue;
                    Factors(a.Kit.Value, out _, out float grip);
                    var f = c.W.forwardFriction; f.stiffness *= grip; c.W.forwardFriction = f;
                    var s = c.W.sidewaysFriction; s.stiffness *= grip; c.W.sidewaysFriction = s;
                    return;
                }
            }
        }
    }
}
