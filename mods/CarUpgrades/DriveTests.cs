using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace CarUpgrades
{
    /// M0 drivetrain/brake measurements on the staged car (test copies only, through `cup test ...`):
    ///  - brake &lt;kmh&gt; &lt;factor&gt; [hand]: the car is given that speed, then every physics step the brake wheels get the car's own
    ///    brakePower × factor (as carscript.SetWheel does with the pedal full down); distance, time, locked wheels.
    ///  - diff &lt;open|lsd|locked&gt; [iceWheel]: one driven wheel on "ice" (grip 0.05); first gear, the engine's torque curve at
    ///    the rpm the driven wheels' average gives (as the game computes it), split evenly over the driven wheels (the
    ///    game's split = open) or with torque moved from the faster to the slower wheel of the pair (lsd: up to 2.5:1;
    ///    locked: up to all of it). 4 s at full throttle: distance, speeds, the iced wheel's rpm.
    public sealed class DriveTests : MonoBehaviour
    {
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;
        public static string Last = "{\"state\":\"none\"}";
        private carscript _car; private Rigidbody _rb; private string _mode, _diff; private float _v0, _factor, _t, _front = -1f; private bool _hand, _abs; private int _ice;
        private Vector3 _p0; private int _maxLocked; private float _maxIceRpm, _maxSlowRpm; private bool _done;

        public static string Start(carscript car, string[] a)
        {
            var t = car.gameObject.GetComponent<DriveTests>(); if (t) Destroy(t);
            t = car.gameObject.AddComponent<DriveTests>();
            t._car = car; t._rb = car.GetComponent<Rigidbody>(); t._mode = a[0];
            foreach (var rb in car.GetComponentsInChildren<Rigidbody>()) rb.isKinematic = false;
            if (t._mode == "brake") { t._v0 = float.Parse(a[1], Ic) / 3.6f; t._factor = a.Length > 2 ? float.Parse(a[2], Ic) : 1f; for (int i = 3; i < a.Length; i++) { if (a[i] == "hand") t._hand = true; else if (a[i] == "abs") t._abs = true; else if (a[i].StartsWith("front")) t._front = float.Parse(a[i].Substring(5), Ic); } }
            else { t._diff = a.Length > 1 ? a[1] : "open"; t._ice = a.Length > 2 ? int.Parse(a[2]) : 0; }
            Last = "{\"state\":\"running\"}";
            return "{\"started\":" + Js(t._mode) + "}";
        }

        private static string Js(string s) => "\"" + s + "\"";
        private static string N(float f) => f.ToString("0.###", Ic);
        private List<WheelCollider> Real(List<WheelCollider> l) => (l ?? new List<WheelCollider>()).Where(w => w && w.radius > 0.15f).ToList();

        private void FixedUpdate()
        {
            if (_done) return;
            _t += Time.fixedDeltaTime;
            var all = _car.GetComponentsInChildren<WheelCollider>().Where(w => w.radius > 0.15f).ToList();
            float v = Vector3.Dot(_rb.velocity, _car.transform.forward);
            if (_mode == "brake")
            {
                if (_t < 0.5f) { _rb.velocity = _car.transform.forward * _v0; foreach (var w in all) { w.brakeTorque = 0; w.motorTorque = 0.0001f; } _p0 = _rb.position; return; }
                foreach (var w in all) { w.brakeTorque = 0; w.motorTorque = 0; }
                float fwdSpeed = Mathf.Abs(v);
                foreach (var w in Real(_car.WHBrakeOnly))
                {
                    float tq = _car.brakePower * _factor;
                    if (_front >= 0f) { bool front = _car.transform.InverseTransformPoint(w.transform.position).z > 0f; tq *= (front ? _front : 1f - _front) * 2f; }   // share per axle (0.5 = even)
                    if (_abs && fwdSpeed > 1f)
                    {
                        float roll = fwdSpeed / (2f * Mathf.PI * w.radius) * 60f;   // rpm when rolling freely
                        if (Mathf.Abs(w.rpm) < roll * 0.85f) tq *= 0.3f;            // about to lock: let go
                    }
                    w.brakeTorque += tq;
                }
                if (_hand) foreach (var w in Real(_car.WHHandBrake)) w.brakeTorque += _car.maxHandBrake;
                int locked = all.Count(w => w.isGrounded && Mathf.Abs(w.rpm) < 5f);
                if (v > 3f) _maxLocked = Mathf.Max(_maxLocked, locked);
                if (v < 0.3f || _t > 20f)
                {
                    _done = true;
                    Last = "{\"state\":\"done\",\"test\":\"brake\",\"v0kmh\":" + N(_v0 * 3.6f) + ",\"factor\":" + N(_factor) + ",\"hand\":" + (_hand ? "true" : "false") + ",\"abs\":" + (_abs ? "true" : "false") + ",\"front\":" + N(_front) +
                           ",\"distance\":" + N(Vector3.Distance(_rb.position, _p0)) + ",\"time\":" + N(_t - 0.5f) + ",\"maxLockedWheels\":" + _maxLocked +
                           ",\"brakePower\":" + N(_car.brakePower) + ",\"mass\":" + N(_rb.mass) + "}";
                }
                return;
            }
            // diff
            var driven = Real(_car.WHDriven);
            if (driven.Count == 0) { _done = true; Last = "{\"state\":\"done\",\"error\":\"no driven wheels\"}"; return; }
            foreach (var w in all) w.brakeTorque = 0;
            var ice = driven[Mathf.Clamp(_ice, 0, driven.Count - 1)];
            var ff = ice.forwardFriction; ff.stiffness = 0.05f; ice.forwardFriction = ff;
            var sf = ice.sidewaysFriction; sf.stiffness = 0.05f; ice.sidewaysFriction = sf;
            if (_t < 1f) { foreach (var w in driven) w.motorTorque = 0.0001f; _p0 = _rb.position; return; }
            int g1 = 0; for (int i = 0; i < _car.gears.Length; i++) if (_car.gears[i] != null && _car.gears[i].ratio > 0.01f) { g1 = i; break; }
            float ratio = _car.gears[g1].ratio * _car.differentialRatio;
            float avg = driven.Average(w => w.rpm);
            var e = _car.Engine;
            float erpm = Mathf.Clamp(avg * ratio, e.alapRpm, e.maxRpm);
            float total = e.torqueCurve.Evaluate(erpm) * e.modifier * ratio;   // the game: actualOutput × gear × final drive
            var per = driven.ToDictionary(w => w, w => total / driven.Count);
            if (_diff != "open")
            {
                // pairs by axle: wheels at about the same local z
                foreach (var grp in driven.GroupBy(w => Mathf.Round(_car.transform.InverseTransformPoint(w.transform.position).z * 2f)))
                {
                    var pair = grp.ToList(); if (pair.Count != 2) continue;
                    var fast = pair[0].rpm >= pair[1].rpm ? pair[0] : pair[1]; var slow = fast == pair[0] ? pair[1] : pair[0];
                    float axle = per[fast] + per[slow];
                    float d = fast.rpm - slow.rpm;
                    float maxShift = _diff == "locked" ? axle * 0.5f : axle * 0.5f * (2.5f - 1f) / (2.5f + 1f);   // locked: everything to the slow wheel; LSD: bias 2.5:1
                    float shift = Mathf.Clamp(d * (_diff == "locked" ? 20f : 5f), 0f, maxShift);
                    per[fast] -= shift; per[slow] += shift;
                }
            }
            foreach (var w in driven) w.motorTorque = per[w];
            _maxIceRpm = Mathf.Max(_maxIceRpm, Mathf.Abs(ice.rpm));
            _maxSlowRpm = Mathf.Max(_maxSlowRpm, driven.Where(w => w != ice).Select(w => Mathf.Abs(w.rpm)).DefaultIfEmpty(0).Max());
            if (_t > 5f)
            {
                _done = true;
                Last = "{\"state\":\"done\",\"test\":\"diff\",\"diff\":" + Js(_diff) + ",\"driven\":" + driven.Count + ",\"iced\":" + Js(ice.name) +
                       ",\"distance4s\":" + N(Vector3.Distance(_rb.position, _p0)) + ",\"speedKmh\":" + N(v * 3.6f) + ",\"engineRpm\":" + N(erpm) +
                       ",\"iceWheelRpmMax\":" + N(_maxIceRpm) + ",\"otherWheelRpmMax\":" + N(_maxSlowRpm) + "}";
            }
        }
    }
}
