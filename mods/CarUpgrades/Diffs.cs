using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace CarUpgrades
{
    /// Differentials on the driven axle (plan §3.6). The game splits the engine's torque evenly over the driven wheels and
    /// runs the engine (and the automatic gearbox) from their average speed, so one spinning wheel pins the engine at its
    /// limiter. A fitted diff, after the game's own `carscript.Throttle` and `Stuff`:
    ///  - limited-slip: moves torque from the faster wheel of the axle to the slower one, up to a 2.5:1 bias; the engine
    ///    reads mostly the slower wheel;
    ///  - locked (the locker, or the switchable one with a diff lock switch on in that car): the slower wheel can take all
    ///    of it; the engine reads the slower wheel.
    /// Only on the machine that simulates the car (the game's SetWheel runs there for physics; elsewhere it is harmless).
    [HarmonyPatch]
    internal static class Diffs
    {
        internal enum Mode { Open, Lsd, Locked }
        internal static long Couplings;

        internal static Mode ModeOf(carscript car)
        {
            var slotT = car.transform.Find(Items.SlotDiff);
            var slot = slotT != null ? slotT.GetComponent<partslotscript>() : null;
            if (slot == null || !slot.hasPart()) return Mode.Open;
            var p = slot.part().GetComponent<CupPart>(); var d = p != null ? p.D : null;
            if (d == null) return Mode.Open;
            if (d.Kind == Kind.Lsd) return Mode.Lsd;
            if (d.Kind == Kind.Locker) return Mode.Locked;
            if (d.Kind == Kind.SwitchLocker) return SwitchOn(car) ? Mode.Locked : Mode.Open;
            return Mode.Open;
        }

        /// A diff lock switch glued anywhere in this car, switched on.
        internal static bool SwitchOn(carscript car)
        {
            foreach (var p in car.GetComponentsInChildren<CupPart>())
            {
                if (p.D == null || p.D.Kind != Kind.DiffSwitch) continue;
                var u = p.transform.Find(Knobs.Switch); var us = u != null ? u.GetComponent<usablescript>() : null;
                if (us != null && us.currentTurnState == 1) return true;
            }
            return false;
        }

        /// The wheels of the diff's axle (its slot sits at that axle: the rear on rear-drive cars, the front on front-drive).
        static bool SameAxle(carscript c, Transform slot, WheelCollider w) => (c.transform.InverseTransformPoint(w.transform.position).z > 0f) == (c.transform.InverseTransformPoint(slot.position).z > 0f);

        [HarmonyPatch(typeof(carscript), nameof(carscript.Throttle))]
        [HarmonyPostfix]
        static void AfterThrottle(carscript __instance)
        {
            try
            {
                var slotT = __instance.transform.Find(Items.SlotDiff); if (slotT == null) return;
                var mode = ModeOf(__instance); if (mode == Mode.Open) return;
                var pair = __instance.WHDriven.Where(w => w != null && w.radius > 0.15f && CupLinkGeo.Own(__instance, w) && SameAxle(__instance, slotT, w)).ToList();
                if (pair.Count != 2) return;
                var fast = Mathf.Abs(pair[0].rpm) >= Mathf.Abs(pair[1].rpm) ? pair[0] : pair[1]; var slow = fast == pair[0] ? pair[1] : pair[0];
                float axle = fast.motorTorque + slow.motorTorque; if (Mathf.Abs(axle) < 1f) return;
                float d = Mathf.Abs(fast.rpm) - Mathf.Abs(slow.rpm);
                float maxShift = mode == Mode.Locked ? Mathf.Abs(axle) * 0.5f : Mathf.Abs(axle) * 0.5f * (2.5f - 1f) / (2.5f + 1f);
                float shift = Mathf.Clamp(d * (mode == Mode.Locked ? 20f : 5f), 0f, maxShift) * Mathf.Sign(axle);
                fast.motorTorque -= shift; slow.motorTorque += shift;
                // locked: the two wheels turn together, as on a spool. Moving torque alone left the ice wheel spinning free
                // (12-20, Fury: 8000-10000 rpm against the other wheel's 4000) and put the locker behind the LSD; the faster
                // wheel is now held toward the slower one's speed, the way the locked gears would hold it
                if (mode == Mode.Locked && d > 30f) { fast.brakeTorque += Mathf.Min(d * 1.5f, 3000f); Couplings++; }
            }
            catch (Exception e) { Plugin.Fault("diff torque", e); }
        }

        [HarmonyPatch(typeof(carscript), nameof(carscript.Stuff))]
        [HarmonyPostfix]
        static void AfterStuff(carscript __instance)
        {
            try
            {
                if (__instance.transform.Find(Items.SlotDiff) == null) return;
                var mode = ModeOf(__instance); if (mode == Mode.Open) return;
                var slotT = __instance.transform.Find(Items.SlotDiff); var driven = __instance.WHDriven.Where(w => w != null && w.radius > 0.15f && CupLinkGeo.Own(__instance, w) && SameAxle(__instance, slotT, w)).ToList(); if (driven.Count < 2) return;
                float slow = driven.OrderBy(w => Mathf.Abs(w.rpm)).First().rpm, avg = __instance.avgRpm;
                __instance.avgRpm = mode == Mode.Locked ? slow : slow + (avg - slow) * 0.4f;
            }
            catch (Exception e) { Plugin.Fault("diff rpm", e); }
        }
    }

    /// The diff lock switch, stuck on with the game's glue key, turns its face (toggle and lamp, +z) to the player who
    /// sticks it, upright (as HeadUnit's screen does).
    [HarmonyPatch]
    internal static class SwitchGlue
    {
        [HarmonyPatch(typeof(attachablescript), nameof(attachablescript.Attach), new[] { typeof(RaycastHit) })]
        [HarmonyPrefix]
        static void BeforeStick(attachablescript __instance, RaycastHit _hit)
        {
            var p = __instance != null ? __instance.GetComponent<CupPart>() : null;
            var cam = mainscript.s != null && mainscript.s.player != null ? mainscript.s.player.Cam : null;
            if (p == null || p.D == null || p.D.Kind != Kind.DiffSwitch || cam == null) return;
            var toPlayer = cam.transform.position - _hit.point;
            var up = Vector3.ProjectOnPlane(Vector3.up, toPlayer);
            if (toPlayer.sqrMagnitude < 1e-4f || up.sqrMagnitude < 1e-4f) return;
            __instance.transform.rotation = Quaternion.LookRotation(toPlayer.normalized, up.normalized);
        }
    }

    /// Per-frame touches on our parts: the coilover knobs' readouts (the game shows a knob's tuneValue), the switch's lamp
    /// and lever.
    public sealed class CupPartLive : MonoBehaviour
    {
        CupPart _p; usablescript _h, _s, _sw; Renderer _lamp; Transform _lever; int _lastState = -1; Material _lampOn, _lampOff; int _shown = -1;

        void Start()
        {
            _p = GetComponent<CupPart>();
            _h = transform.Find(Knobs.Height)?.GetComponent<usablescript>();
            _s = transform.Find(Knobs.Stiffness)?.GetComponent<usablescript>();
            _sw = transform.Find(Knobs.Switch)?.GetComponent<usablescript>();
            foreach (var r in GetComponentsInChildren<Renderer>(true)) if (r.name == "sw lens") _lamp = r;
            foreach (var l in GetComponentsInChildren<CupToggleLever>(true)) _lever = l.transform;
            if (_lamp != null) { _lampOff = _lamp.sharedMaterial; _lampOn = new Material(_lampOff); _lampOn.color = new Color(1f, 0.6f, 0.1f); _lampOn.EnableKeyword("_EMISSION"); if (_lampOn.HasProperty("_EmissionColor")) _lampOn.SetColor("_EmissionColor", new Color(1f, 0.55f, 0.1f) * 1.5f); }
        }

        void Update()
        {
            if (_h != null) _h.tuneValue = "Ride height " + (Mathf.RoundToInt(_h.tunedFloat) - 4).ToString("+0;-0;0") + " cm";
            if (_s != null) _s.tuneValue = "Stiffness " + Mathf.RoundToInt(_s.tunedFloat) + "/10";
            // a fitted brake kit shows at the wheels of its axle (CupBrakes), not as the kit in its slot
            if (_p != null && _p.D != null && _p.D.IsBrake)
            {
                int show = _p.Fitted ? 0 : 1;
                if (show != _shown) { _shown = show; foreach (var r in GetComponentsInChildren<Renderer>(true)) r.enabled = show == 1; }
            }
            if (_sw != null && _sw.currentTurnState != _lastState)
            {
                _lastState = _sw.currentTurnState; bool on = _lastState == 1;
                if (_lamp != null) _lamp.sharedMaterial = on ? _lampOn : _lampOff;
                if (_lever != null) _lever.localRotation = Models.Lever(on);
            }
        }
    }
}
