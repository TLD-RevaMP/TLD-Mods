using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CarUpgrades
{
    /// Coilovers (plan §3.4). Each fitted coilover sets its own wheel's spring, damper and ride height from its settings,
    /// and adds a progressive bump stop in the last 15 % of travel. Settings (stiffness 1–10, height −4…+8 cm) are the
    /// coilover's two knobs (the game's own tunable usables: scroll while looking at the ring or the top mount), saved
    /// and shared with the part like any of the game's knobs.
    /// Nothing is written that the game or RevaMP saves: spring and target are not in the game's records, and the wheel's
    /// position and travel (RevaMP's car tuning) are left alone. Without coilovers a wheel gets its stock values back.
    public sealed class CupSuspension : MonoBehaviour
    {
        internal carscript Car; Rigidbody _rb;
        sealed class Corner { public bool Rise; public float Rest = 1f, Bottom, KnobsAt; public WheelCollider W; public partslotscript Slot; public JointSpring Stock; public bool Applied; public GameObject Mount; public usablescript MountKnob; public float MountLast = -1f; public attachablescript Part; }
        readonly List<Corner> _corners = new List<Corner>();
        internal static long BumpPushes;

        internal static void Attach(carscript car)
        {
            if (car == null || car.GetComponent<CupSuspension>() != null) return;
            var slots = car.GetComponentsInChildren<partslotscript>(true).Where(s => s.name.StartsWith(Items.SlotCoil)).ToList();
            if (slots.Count == 0) return;
            var made = itemdatabase.s != null ? itemdatabase.s.items[car.GetComponent<tosaveitemscript>()?.id ?? 0] : null;
            var s = car.gameObject.AddComponent<CupSuspension>(); s.Car = car;
            foreach (var w in car.GetComponentsInChildren<WheelCollider>(true))
            {
                var slot = slots.FirstOrDefault(x => x.name == Items.SlotCoil + w.name);
                if (slot != null) s._corners.Add(new Corner { W = w, Slot = slot, Rise = CupLinks.DrivenAxle(car.transform, car.transform.InverseTransformPoint(w.transform.position).z), Stock = w.suspensionSpring });
                // where the wheel and the places near it are on the car as made: Car Editor (or RevaMP's car tuning) moves wheels
                var mw = made != null ? made.GetComponentsInChildren<WheelCollider>(true).FirstOrDefault(x => x.name == w.name) : null; if (mw == null || slot == null) continue;
                var home = made.transform.InverseTransformPoint(mw.transform.position); var ms = made.transform.Find(slot.name); if (ms != null) s._moved.Add((slot.transform, ms.localPosition, w, home));
                string axle = Items.SlotBrake + (home.z > 0f ? "F" : "R"); var bs = home.x < 0f ? car.transform.Find(axle) : null; if (bs != null) s._moved.Add((bs, made.transform.Find(axle).localPosition, w, home));
                var ds = car.transform.Find(Items.SlotDiff); var md = made.transform.Find(Items.SlotDiff);
                if (ds != null && md != null && home.x < 0f && (md.localPosition.z > 0f) == (home.z > 0f)) s._moved.Add((ds, md.localPosition, w, home));
            }
        }

        readonly List<(Transform At, Vector3 Home, WheelCollider W, Vector3 WHome)> _moved = new List<(Transform, Vector3, WheelCollider, Vector3)>();
        float _followAt;
        /// The places beside a wheel go where the wheel went (forward and sideways; the differential only forward).
        void Follow()
        {
            if (Time.time < _followAt) return; _followAt = Time.time + 0.5f;
            foreach (var m in _moved)
            {
                if (m.At == null || m.W == null) continue;
                var d = Car.transform.InverseTransformPoint(m.W.transform.position) - m.WHome; d.y = 0f; if (m.At.name == Items.SlotDiff) d.x = 0f;
                var to = m.Home + d; if ((m.At.localPosition - to).sqrMagnitude > 1e-5f) m.At.localPosition = to;
            }
        }

        /// A coilover's settings: its two knobs (the game's tunable usables, saved and shared as the game's own).
        internal static (int Stiff, int Height) Settings(GameObject coil)
        {
            var h = coil.transform.Find(Knobs.Height); var s = coil.transform.Find(Knobs.Stiffness);
            var hu = h != null ? h.GetComponent<usablescript>() : null; var su = s != null ? s.GetComponent<usablescript>() : null;
            int height = hu != null ? Mathf.RoundToInt(hu.tunedFloat) - 4 : 0;
            int stiff = su != null ? Mathf.RoundToInt(su.tunedFloat) : 5;
            return (Mathf.Clamp(stiff, 1, 10), Mathf.Clamp(height, -4, 8));
        }

        /// The coilover as it stands between the hub and its place under the body. The game sets a fitted part's own scale
        /// back to 1, so the model inside it is stretched: its lower eye at `bottom` (the part's own space), `s` times its length.
        static void SetLength(Transform part, float s, float bottom = -Geometry.CoilBelowSlot, bool knobs = true)
        {
            if (part.GetComponent<CupPart>() == null) return;
            foreach (Transform ch in part)
            {
                if (ch.name.StartsWith("CupModel_")) { ch.localScale = new Vector3(1f, s, 1f); ch.localPosition = new Vector3(0f, bottom + Geometry.CoilBelowSlot * s, 0f); }
                else if (knobs && (ch.name == Knobs.Height || ch.name == Knobs.Stiffness))
                { float y = ch.name == Knobs.Height ? -0.077f : 0.158f; ch.localPosition = new Vector3(0f, bottom + (y + Geometry.CoilBelowSlot) * s, 0f); }
            }
        }

        /// The lower eye follows the hub as the wheel travels, the top stays under the body: the spring is seen working, and
        /// reaches the hub too when that hangs down with the wheel off. Only what is drawn moves; the two knobs' places
        /// (colliders on the car's body) follow while the car stands.
        void LateUpdate()
        {
            if (Car == null) return;
            bool still = _rb == null || _rb.isKinematic || _rb.velocity.sqrMagnitude < 0.1f;
            foreach (var c in _corners)
            {
                if (c.Part == null || c.W == null) continue;
                c.W.GetWorldPose(out var hub, out _);
                float bottom = Mathf.Clamp(c.Slot.transform.InverseTransformPoint(hub).y, -Geometry.CoilBelowSlot - 0.3f, -Geometry.CoilBelowSlot + 0.3f);
                if (c.Rise) bottom += CupLinks.ForkRise;   // the drive shaft passes under the lower eye, through the fork
                float top = c.Rest * Geometry.CoilLength - Geometry.CoilBelowSlot, s = Mathf.Clamp((top - bottom) / Geometry.CoilLength, 0.3f, 1.9f);
                bool knobs = still && Mathf.Abs(bottom - c.KnobsAt) > 0.01f;
                if (Mathf.Abs(bottom - c.Bottom) < 0.001f && !knobs) continue;
                c.Bottom = bottom; if (knobs) c.KnobsAt = bottom;
                SetLength(c.Part.transform, s, bottom, knobs);
            }
        }

        /// A front coilover also shows at the strut top in the engine bay (decision 1c), with its height knob there too
        /// (decision 2): a copy of the game's knob that mirrors the coilover's own (only the coilover's knob is saved and
        /// shared; this one has no save id, so the game never sends it).
        void TopMount(Corner c, GameObject coil)
        {
            var wl = Car.transform.InverseTransformPoint(c.W.transform.position);
            if (wl.z <= 0f) return;   // rear: no strut top in reach
            var hk = coil.transform.Find(Knobs.Height)?.GetComponent<usablescript>(); if (hk == null) return;
            if (c.Mount == null)
            {
                c.Mount = Models.TopMount(Car.gameObject);
                c.Mount.transform.SetParent(Car.transform, false);
                var carId = Car.GetComponent<tosaveitemscript>()?.id ?? -1;
                if (Geometry.StrutTop(carId, wl.x > 0f, out var at, out var normal))
                { c.Mount.transform.localPosition = at; c.Mount.transform.localRotation = Quaternion.FromToRotation(Vector3.up, normal.normalized); }
                else { Destroy(c.Mount); c.Mount = null; return; }   // a car whose strut tops aren't measured yet: no mount rather than a guessed one
                var radio = itemdatabase.s != null && itemdatabase.s.items.Length > 39 ? itemdatabase.s.items[39] : null;
                var src = radio != null ? radio.GetComponentsInChildren<usablescript>(true).FirstOrDefault(u => u.name == "RadioColVolume") : null;
                if (src != null)
                {
                    var k = Instantiate(src.gameObject, c.Mount.transform, false); k.name = "CupMountKnob";
                    foreach (Transform ch in k.transform) Destroy(ch.gameObject);
                    k.transform.localPosition = new Vector3(0, 0.03f, 0); k.transform.localRotation = Quaternion.identity;
                    var box = k.GetComponent<BoxCollider>(); if (box != null) { box.center = Vector3.zero; box.size = new Vector3(0.09f, 0.05f, 0.09f); }
                    c.MountKnob = k.GetComponent<usablescript>();
                    c.MountKnob.tuneAble = true; c.MountKnob.tunedFloatMin = 0f; c.MountKnob.tunedFloatMax = 12f; c.MountKnob.tuneStep = 1f; c.MountKnob.tuneSpeed = 3f;
                    c.MountKnob.tuneRot = c.Mount.transform.Find("adjuster"); c.MountKnob.closedRot = Vector3.zero; c.MountKnob.openRot = new Vector3(0f, 330f, 0f);
                }
                c.MountLast = -1f;
            }
            if (c.MountKnob == null) return;
            if (c.MountLast >= 0f && Mathf.Abs(c.MountKnob.tunedFloat - c.MountLast) > 0.01f)
                hk.Tuned(c.MountKnob.tunedFloat - hk.tunedFloat, syncinmulti: true);   // turned here: the coilover's own knob follows
            else if (Mathf.Abs(c.MountKnob.tunedFloat - hk.tunedFloat) > 0.01f)
            { c.MountKnob.tunedFloat = hk.tunedFloat; c.MountKnob.tempTunedFloat = hk.tunedFloat; }
            c.MountLast = c.MountKnob.tunedFloat;
            c.MountKnob.tuneValue = "Ride height " + (Mathf.RoundToInt(hk.tunedFloat) - 4).ToString("+0;-0;0") + " cm";
        }

        void FixedUpdate()
        {
            if (Car == null) { Destroy(this); return; }
            if (_rb == null) _rb = Car.GetComponent<Rigidbody>();
            Follow();
            float cornerMass = _rb != null ? _rb.mass / Mathf.Max(1, _corners.Count) : 250f;
            bool sim = Revamp.Simulated(Car.gameObject);
            foreach (var c in _corners)
            {
                if (c.W == null) continue;
                var part = c.Slot.hasPart() ? c.Slot.part() : null;
                if (part != c.Part) { if (c.Part != null) SetLength(c.Part.transform, 1f); c.Part = part; c.Rest = c.Slot.GetComponent<CupCoilSlot>()?.Length ?? 1f; c.Bottom = c.KnobsAt = float.NaN; if (part != null) { SetLength(part.transform, c.Rest); c.Bottom = c.KnobsAt = -Geometry.CoilBelowSlot; } }
                if (part == null || part.GetComponent<CupPart>() == null)
                {
                    if (c.Applied) { c.W.suspensionSpring = c.Stock; c.Applied = false; }
                    if (c.Mount != null) { Destroy(c.Mount); c.Mount = null; c.MountKnob = null; c.MountLast = -1f; }
                    continue;
                }
                TopMount(c, part.gameObject);
                var (stiff, height) = Settings(part.gameObject);
                var sp = c.Stock;
                sp.spring = c.Stock.spring * Mathf.Lerp(0.9f, 2.2f, (stiff - 1) / 9f);
                float zeta = Mathf.Lerp(0.5f, 0.75f, (stiff - 1) / 9f);
                sp.damper = 2f * zeta * Mathf.Sqrt(sp.spring * cornerMass);
                // ride height: a lower rest target holds the wheel further out of the body (the body stands higher)
                float d = Mathf.Max(0.05f, c.W.suspensionDistance);
                sp.targetPosition = Mathf.Clamp(c.Stock.targetPosition - (height * 0.01f) / d, 0.05f, 0.95f);
                c.W.suspensionSpring = sp; c.Applied = true;
                // progressive bump stop near full compression (the simulating machine only: it applies the physics)
                if (!sim || _rb == null || !c.W.GetGroundHit(out var hit)) continue;
                float ext = -c.W.transform.InverseTransformPoint(hit.point).y - c.W.radius;
                float comp = 1f - Mathf.Clamp01(ext / d);
                if (comp > 0.85f)
                {
                    float x = (comp - 0.85f) / 0.15f;   // 0..1 over the last 15 %
                    _rb.AddForceAtPosition(c.W.transform.up * sp.spring * d * 0.6f * x * x, c.W.transform.position);
                    BumpPushes++;
                }
            }
        }
    }
}
