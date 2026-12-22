using System.Collections.Generic;
using UnityEngine;

namespace CarTrailer
{
    /// A controlled grip boost for car wheels touching the trailer's own bed or ramp (the 2026-12-21 playtest:
    /// cars could not drive up the short, steep tailgate). The driving surfaces also get a high-friction PhysicMaterial
    /// in Plugin.Build; here a wheel whose ground contact is a collider of this trailer gets its forward/sideways
    /// friction stiffness raised while it is on the ramp or bed, and put back as soon as it leaves or the car stops
    /// touching the trailer. Nothing outside this trailer's surfaces is changed (its own wheels are not carscript
    /// wheels and the tow car never touches the bed).
    internal class RampTraction : MonoBehaviour
    {
        public static bool Enabled = true;
        public static float BoostStiffness = 2.5f;
        public static float ScanInterval = 0.25f, Radius = 14f;

        private struct Saved { public WheelFrictionCurve Fwd, Side; }
        private readonly Dictionary<WheelCollider, Saved> _boosted = new Dictionary<WheelCollider, Saved>();
        private readonly List<carscript> _cars = new List<carscript>();
        private readonly List<WheelCollider> _wheels = new List<WheelCollider>();
        private readonly HashSet<WheelCollider> _onNow = new HashSet<WheelCollider>();
        private readonly List<WheelCollider> _remove = new List<WheelCollider>();
        private float _lastScan;

        private void OnDisable() { RestoreAll(); }
        private void OnDestroy() { RestoreAll(); }

        private void Update()
        {
            if (!Enabled) { RestoreAll(); _cars.Clear(); _wheels.Clear(); return; }
            if (Time.time - _lastScan < ScanInterval) return;
            _lastScan = Time.time;
            _cars.Clear(); _wheels.Clear();
            float r2 = Radius * Radius;
            foreach (var c in Object.FindObjectsOfType<carscript>())
            {
                if (c == null) continue;
                if ((c.transform.position - transform.position).sqrMagnitude <= r2 && !_cars.Contains(c)) _cars.Add(c);
            }
            var pl = mainscript.s != null ? mainscript.s.player : null;
            if (pl != null && pl.Car != null && !_cars.Contains(pl.Car)) _cars.Add(pl.Car);
            for (int i = 0; i < _cars.Count; i++)
            {
                var car = _cars[i];
                if (car == null) continue;
                foreach (var w in car.GetComponentsInChildren<WheelCollider>(true)) if (w != null) _wheels.Add(w);
            }
        }

        private void FixedUpdate()
        {
            if (!Enabled) { RestoreAll(); return; }
            _onNow.Clear();
            for (int i = 0; i < _wheels.Count; i++)
            {
                var w = _wheels[i];
                if (w == null || !w.enabled || !w.gameObject.activeInHierarchy) continue;
                if (!w.GetGroundHit(out var hit) || hit.collider == null || !hit.collider.transform.IsChildOf(transform)) continue;
                _onNow.Add(w);
                if (!_boosted.ContainsKey(w))
                {
                    var s = new Saved { Fwd = w.forwardFriction, Side = w.sidewaysFriction };
                    _boosted[w] = s;
                    var f = s.Fwd; f.stiffness = Mathf.Max(f.stiffness, BoostStiffness); w.forwardFriction = f;
                    var sd = s.Side; sd.stiffness = Mathf.Max(sd.stiffness, BoostStiffness); w.sidewaysFriction = sd;
                }
            }
            if (_boosted.Count > 0)
            {
                _remove.Clear();
                foreach (var kv in _boosted)
                {
                    var w = kv.Key;
                    if (w == null || !_onNow.Contains(w))
                    {
                        if (w != null) { w.forwardFriction = kv.Value.Fwd; w.sidewaysFriction = kv.Value.Side; }
                        _remove.Add(w);
                    }
                }
                foreach (var w in _remove) _boosted.Remove(w);
            }
        }

        private void RestoreAll()
        {
            if (_boosted.Count == 0) return;
            foreach (var kv in _boosted)
            {
                if (kv.Key != null) { kv.Key.forwardFriction = kv.Value.Fwd; kv.Key.sidewaysFriction = kv.Value.Side; }
            }
            _boosted.Clear();
        }

        public int BoostedCount => _boosted.Count;
    }
}
