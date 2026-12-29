using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CarUpgrades
{
    /// On the car's prefab (measured once from its body, copied to every car): where the pieces of CupLinks meet the body,
    /// in car space. A height of +inf means the body is open there.
    public sealed class CupLinkGeo : MonoBehaviour
    {
        public string[] Wheel = new string[0]; public Vector3[] Pivot = new Vector3[0]; public float[] PivotFloor = new float[0];   // per wheel: the arm's end, the floor above it
        public Vector3 PropMid; public float PropFloor; public bool HasProp;                                                           // the long shaft's middle bearing (engine at the other end of the car)
        public float DiffFloorL = float.PositiveInfinity, DiffFloorR = float.PositiveInfinity;                                          // the floor over the two ends of the differential

        /// Is this one of the wheels the car was made with (not one on an axle Car Editor added)?
        internal static bool Own(carscript car, WheelCollider w) { var g = car.GetComponent<CupLinkGeo>(); return g == null || g.Wheel.Length == 0 || Array.IndexOf(g.Wheel, w.name) >= 0; }

        internal static void Measure(GameObject car, List<WheelCollider> wheels, Vector3 diff, Vector3? engine)
        {
            var g = car.GetComponent<CupLinkGeo>() ?? car.AddComponent<CupLinkGeo>();
            int n = wheels.Count; g.Wheel = new string[n]; g.Pivot = new Vector3[n]; g.PivotFloor = new float[n];
            float[] ins = { 0.40f, 0.34f, 0.46f, 0.28f }, back = { 0.46f, 0.40f, 0.54f, 0.62f, 0.72f, 0.34f };
            for (int i = 0; i < n; i++)
            {
                var w = wheels[i]; var p = car.transform.InverseTransformPoint(w.transform.position); float hub = Geometry.HubY(p, w);
                // the arm runs from the hub toward the car's middle, where every car has a floor to bolt it to
                var at = new List<Vector2>(); foreach (float a in ins) foreach (float b in back) at.Add(new Vector2(p.x - Mathf.Sign(p.x) * a, p.z - Mathf.Sign(p.z) * b));
                var floor = Geometry.BodyAbove(car, at.ToArray(), hub - 0.2f, 0.7f); float best = float.PositiveInfinity;
                g.Wheel[i] = w.name; g.PivotFloor[i] = float.PositiveInfinity;
                for (int k = 0; k < at.Count; k++)
                {
                    if (float.IsInfinity(floor[k])) continue;
                    float y = Mathf.Min(hub - CupLinks.ArmDrop, floor[k] - 0.045f), cost = Mathf.Abs(floor[k] - 0.045f - y) + Mathf.Abs(hub - CupLinks.ArmDrop - y) + 0.004f * k;
                    if (cost >= best) continue;
                    best = cost; g.Pivot[i] = new Vector3(at[k].x, y, at[k].y); g.PivotFloor[i] = floor[k];
                }
            }
            var f = Geometry.BodyAbove(car, new[] { new Vector2(diff.x - 0.17f, diff.z), new Vector2(diff.x + 0.17f, diff.z) }, diff.y, 0.25f);
            g.DiffFloorL = f[0]; g.DiffFloorR = f[1];
            // the engine far from the differential: a long shaft under the floor to where the floor ends, then up to the engine
            if (engine == null || Mathf.Abs(engine.Value.z - diff.z) < CupLinks.Near) return;
            float dir = Mathf.Sign(engine.Value.z - diff.z), len = Mathf.Abs(engine.Value.z - diff.z); var line = new List<Vector2>();
            for (float d = 0.2f; d < len; d += 0.05f) foreach (float dx in new[] { -0.03f, 0.03f }) line.Add(new Vector2(diff.x + dx, diff.z + dir * d));
            var up = Geometry.BodyAbove(car, line.ToArray(), diff.y - 0.15f, 0.5f); int last = -1; float low = float.PositiveInfinity;
            for (int k = 0; k + 1 < up.Length; k += 2) if (!float.IsInfinity(up[k]) && !float.IsInfinity(up[k + 1])) { last = k; low = Mathf.Min(low, Mathf.Min(up[k], up[k + 1])); }
            if (last < 0) return;
            g.HasProp = true; g.PropFloor = Mathf.Min(up[last], up[last + 1]); g.PropMid = new Vector3(diff.x, Mathf.Min(low - 0.04f, g.PropFloor - 0.05f), line[last].y - dir * 0.04f);
        }
    }

    /// What joins the fitted parts to each other and to the car, so nothing hangs in the air (the game's own cars have no
    /// axles at all). Looks only: no colliders, nothing saved or shared; every machine draws it from what is fitted.
    ///  - a differential: drive shafts with rubber boots to both wheels of its axle, a mount to the floor, and its shaft to
    ///    the engine (a short casing when the engine is next to it, else a shaft under the floor with a bearing);
    ///  - a coilover: the arm that carries hub and spring, bolted under the floor; on a driven wheel a fork lets the drive
    ///    shaft through.
    public sealed class CupLinks : MonoBehaviour
    {
        internal const float ArmDrop = 0.05f, ForkRise = 0.06f, Near = 0.75f, HubIn = 0.06f;
        internal carscript Car; CupLinkGeo _g; Transform _diffAt; partslotscript _diff;
        sealed class Corner { public WheelCollider W; public partslotscript Coil; public Vector3 Pivot; public float Floor, Side; public bool Driven; public GameObject Arm, Shaft; public Transform[] A, S; public float Turn; }
        readonly List<Corner> _c = new List<Corner>();
        GameObject _mount, _prop; Transform _p1, _p2, _case; enginescript _eng; Vector3 _engAt; float _turn;

        internal static void Attach(carscript car)
        {
            var g = car != null ? car.GetComponent<CupLinkGeo>() : null; if (g == null || car.GetComponent<CupLinks>() != null) return;
            var l = car.gameObject.AddComponent<CupLinks>(); l.Car = car; l._g = g; l._diffAt = car.transform.Find(Items.SlotDiff); l._diff = l._diffAt != null ? l._diffAt.GetComponent<partslotscript>() : null;
            foreach (var w in car.GetComponentsInChildren<WheelCollider>(true))
            {
                int i = Array.IndexOf(g.Wheel, w.name); if (i < 0) continue;
                var p = car.transform.InverseTransformPoint(w.transform.position); var s = car.transform.Find(Items.SlotCoil + w.name);
                l._c.Add(new Corner { W = w, Coil = s != null ? s.GetComponent<partslotscript>() : null, Pivot = g.Pivot[i], Floor = g.PivotFloor[i], Side = Mathf.Sign(p.x), Driven = DrivenAxle(car.transform, p.z) });
            }
        }

        /// Is this wheel (its z in car space) on the differential's axle?
        internal static bool DrivenAxle(Transform car, float z) { var d = car.Find(Items.SlotDiff); return d != null && d.localPosition.z > 0f == z > 0f; }

        void OnDestroy() { foreach (var c in _c) { if (c.Arm != null) Destroy(c.Arm); if (c.Shaft != null) Destroy(c.Shaft); } if (_mount != null) Destroy(_mount); if (_prop != null) Destroy(_prop); }

        /// A part stretched from a to b (car space); its model is 1 m long along +y.
        static void Span(Transform t, Vector3 a, Vector3 b, float turn = 0f)
        {
            var d = b - a; t.localPosition = a; t.localRotation = Quaternion.FromToRotation(Vector3.up, d) * Quaternion.Euler(0f, turn, 0f); t.localScale = new Vector3(1f, Mathf.Max(0.001f, d.magnitude), 1f);
        }
        static void Joint(Transform t, Vector3 at, Vector3 along, float turn = 0f) { t.localPosition = at; t.localRotation = Quaternion.FromToRotation(Vector3.up, along) * Quaternion.Euler(0f, turn, 0f); }

        void LateUpdate()
        {
            if (Car == null) { Destroy(this); return; }
            try
            {
                bool diff = _diff != null && _diff.hasPart(); float wheels = 0f; int driven = 0;
                foreach (var c in _c)
                {
                    if (c.W == null) continue;
                    bool coil = c.Coil != null && c.Coil.hasPart() && !float.IsInfinity(c.Floor), shaft = diff && c.Driven;
                    if (!coil && c.Arm != null) { Destroy(c.Arm); c.Arm = null; }
                    if (!shaft && c.Shaft != null) { Destroy(c.Shaft); c.Shaft = null; }
                    if (!coil && !shaft) continue;
                    c.W.GetWorldPose(out var pos, out _); var hub = Car.transform.InverseTransformPoint(pos);
                    if (coil)
                    {
                        if (c.Arm == null) c.Arm = Models.Arm(Car.gameObject, c.Pivot, c.Floor, c.Driven, out c.A);
                        float eyeX = c.Coil.transform.localPosition.x, eyeZ = c.Coil.transform.localPosition.z;
                        var knee = new Vector3(eyeX, hub.y - ArmDrop, eyeZ); var root = new Vector3(hub.x - c.Side * HubIn, hub.y - ArmDrop, hub.z);
                        Joint(c.A[0], new Vector3(hub.x - c.Side * HubIn, hub.y, hub.z), Vector3.up);   // the knuckle, down from the hub
                        Span(c.A[1], root, knee); Span(c.A[2], knee, c.Pivot);
                        Joint(c.A[3], knee, Vector3.up);                                                 // the spring's fork, up from the arm
                    }
                    if (shaft)
                    {
                        if (c.Shaft == null) c.Shaft = Models.DriveShaft(Car.gameObject, out c.S);
                        c.Turn = Mathf.Repeat(c.Turn + c.W.rpm * 6f * Time.deltaTime, 360f); wheels += c.W.rpm; driven++;
                        var a = _diffAt.localPosition + new Vector3(c.Side * Geometry.DiffEnd, 0f, 0f); var b = new Vector3(hub.x - c.Side * HubIn, hub.y, hub.z); var d = b - a;
                        Span(c.S[0], a, b, c.Turn); Joint(c.S[1], a, d, c.Turn); Joint(c.S[2], b, -d, -c.Turn);
                    }
                }
                Middle(diff, driven > 0 ? wheels / driven : 0f);
            }
            catch (Exception e) { Plugin.Fault("links", e); enabled = false; }
        }

        /// The differential's mount and its way to the engine.
        void Middle(bool diff, float rpm)
        {
            if (!diff) { if (_mount != null) { Destroy(_mount); _mount = null; } if (_prop != null) { Destroy(_prop); _prop = null; } _eng = null; return; }
            var at = _diffAt.localPosition; var fwd = _diffAt.localRotation * Vector3.forward;
            if (_mount == null) _mount = Models.DiffMount(Car.gameObject, at, _g.DiffFloorL, _g.DiffFloorR);
            var e = Car.Engine;
            if (_prop == null || e != _eng)
            {
                if (_prop != null) Destroy(_prop);
                _eng = e; if (e != null) _engAt = EngineAt(e, at);
                bool near = !_g.HasProp;
                _prop = Models.Prop(Car.gameObject, near && e != null, _g.HasProp, _g.HasProp && e != null, _g.PropMid, _g.PropFloor, out _case, out _p1, out _p2);
                if (_case != null) Span(_case, at + fwd * 0.03f, _engAt);
            }
            if (!_g.HasProp) return;
            _turn = Mathf.Repeat(_turn + rpm * 6f * 3.9f * Time.deltaTime, 360f);
            if (_p1 != null) Span(_p1, at + fwd * Geometry.PinionEnd, _g.PropMid, _turn);
            if (_p2 != null) Span(_p2, _g.PropMid, _engAt, _turn);
        }

        /// A point well inside the engine's lower half (car space), where a shaft ends out of sight.
        Vector3 EngineAt(enginescript e, Vector3 from)
        {
            var own = e.GetComponent<tosaveitemscript>(); var b = new Bounds(); bool any = false; var m = Car.transform.worldToLocalMatrix;
            foreach (var mf in e.GetComponentsInChildren<MeshFilter>())
            {
                if (mf.sharedMesh == null || mf.GetComponentInParent<tosaveitemscript>() != own || mf.GetComponentInParent<CupPart>() != null || mf.name == "none") continue;
                var x = m * mf.transform.localToWorldMatrix; var mb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var p = x.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1)));
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
                }
            }
            if (!any) return Car.transform.InverseTransformPoint(e.transform.position);
            return new Vector3(b.center.x, b.min.y + b.size.y * 0.35f, b.center.z);
        }

        internal string Status() => "{\"arms\":" + _c.Count(c => c.Arm != null) + ",\"shafts\":" + _c.Count(c => c.Shaft != null) + ",\"mount\":" + (_mount != null ? "true" : "false") + ",\"casing\":" + (_case != null ? "true" : "false") +
            ",\"prop\":" + (_p1 != null ? "true" : "false") + ",\"propToEngine\":" + (_p2 != null ? "true" : "false") + ",\"geo\":[" + string.Join(",", _c.Select(c => "\"" + c.W.name + " pivot " + c.Pivot.ToString("0.000") + " floor " + c.Floor.ToString("0.000") + " hub " + Car.transform.InverseTransformPoint(Pose(c.W)).ToString("0.000") + "\"")) +
            "],\"diffAt\":\"" + (_diffAt != null ? _diffAt.localPosition.ToString("0.000") : "") + " floor " + _g.DiffFloorL.ToString("0.000") + " " + _g.DiffFloorR.ToString("0.000") + "\",\"mid\":\"" + _g.HasProp + " " + _g.PropMid.ToString("0.000") + " floor " + _g.PropFloor.ToString("0.000") + "\",\"engine\":\"" + _engAt.ToString("0.000") + "\"}";
        static Vector3 Pose(WheelCollider w) { w.GetWorldPose(out var p, out _); return p; }
    }
}
