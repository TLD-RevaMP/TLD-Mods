using UnityEngine;

namespace CarTrailer
{
    /// Springs that follow the load. The trailer's springs (Plugin.Spring, 40 kN/m a wheel) are sized for the trailer
    /// itself; a car tied on the bed (CarTieDown holds it with a joint, so its 1.5 t is in no wheel's sprung mass) or
    /// any heavy load bottomed them out. a test save (2026-12-20): Car 11 on the trailer, the left wheels on a
    /// shoulder 19 cm above the road; the front-left wheel sat on its stop carrying 8.7 kN, the trailer sagged on that
    /// side until the rear-left wheel's mount was 0.28 m over the ground, under the wheel's 0.3 m radius, and that wheel
    /// lost the ground: it hung at full droop with its middle 7-10 cm under the ground, the trailer's frame on the
    /// terrain. The save kept it that way, so every reload showed it again.
    ///
    /// Here the wheels' total load is averaged (AverageS) and every wheel's spring is set so that the static sag past
    /// the springs' rest point stays near SagM, never below the trailer's own spring (an empty trailer rides as before);
    /// the dampers scale with the springs (the same damping for the heavier body).
    ///
    /// The wheels' tops: PhysX starts a wheel's ground ray at the top of the wheel at full compression (its mount plus its
    /// radius). The game trailer's wheels put that point 2 cm above the car trailer's floor (0.809 against 0.79), inside
    /// whatever stands on the bed: in a test save the rear-left wheel's ray started inside Car 11's collider, the
    /// wheel took that for the ground above it and never saw the road (still with 0.6 m of travel), so it hung at full
    /// droop under the ground and the front-left carried the corner alone, on its stop. Each wheel's mount now sits so
    /// that its top stays TopUnderFloor under the floor, for the tyre fitted now (a tyre's radius changes it), and its
    /// lowest point where it was plus DroopExtra.
    /// A/B: Enabled false = the fixed springs of 0.1.3 (the mounts stay low).
    internal class LoadSprings : MonoBehaviour
    {
        public static bool Enabled = true;
        public static float SagM = 0.06f, AverageS = 1.5f, SpringMax = 250000f;
        // The spring follows the load only when the trailer is near rest: read while driving, bumps, braking and
        // turns moved the wheel loads for the 1.5 s average, so the stiffness kept changing under the rig and the
        // trailer leaned slowly (the 2026-12-21 playtest). Above this speed (m/s) the springs stay as they are.
        public static float MaxAdaptSpeed = 1.0f;
        internal float Load;      // the averaged load on the wheels, N
        internal float SpringNow;
        public float FloorY;      // the bed's floor in the trailer's frame
        public float Lowest = float.NaN;   // the wheels' lowest point (mount minus travel, plus DroopExtra), set on the prefab
        private readonly System.Collections.Generic.Dictionary<WheelCollider, float> _radius = new System.Collections.Generic.Dictionary<WheelCollider, float>();

        /// Every wheel's mount so its top (mount + radius) stays under the floor; its lowest point kept.
        internal void KeepUnderFloor(Transform root)
        {
            var t = root.GetComponent<utanfutoscript>();
            if (t == null || t.wheels == null) return;
            foreach (var w in t.wheels)
            {
                if (w == null) continue;
                if (_radius.TryGetValue(w, out var r) && Mathf.Abs(r - w.radius) < 0.005f) continue;
                _radius[w] = w.radius;
                var local = root.InverseTransformPoint(w.transform.position);
                if (float.IsNaN(Lowest)) Lowest = local.y - w.suspensionDistance - Plugin.DroopExtra;
                float mount = SuspensionMath.MountY(FloorY, Plugin.TopUnderFloor, w.radius);
                w.transform.position = root.TransformPoint(new Vector3(local.x, mount, local.z));
                w.suspensionDistance = SuspensionMath.Travel(mount, Lowest, 0.1f);
            }
        }

        private utanfutoscript _trailer;
        private Rigidbody _rb;
        private bool _seeded;

        private void FixedUpdate()
        {
            if (_trailer == null) { _trailer = GetComponent<utanfutoscript>(); _rb = GetComponent<Rigidbody>(); }
            if (_trailer == null || _trailer.wheels == null || _trailer.wheels.Count == 0 || _rb == null) return;
            KeepUnderFloor(transform);   // a tyre of another size put on
            if (_rb.isKinematic) return;   // frozen (a load hold, far away): no forces to read, keep the springs as they are
            if (Enabled && _rb.velocity.magnitude > MaxAdaptSpeed) return;   // driving: keep the stiffness it had
            float sum = 0f; int n = 0;
            foreach (var w in _trailer.wheels)
            {
                if (w == null || !w.enabled) continue;
                n++;
                if (w.GetGroundHit(out var hit) && hit.force > 0f) sum += hit.force;
            }
            if (n == 0 || sum <= 0f) return;   // airborne / lifted: don't soften the springs toward zero load
            if (!_seeded) { if (sum <= 0f) return; Load = sum; _seeded = true; }   // the first reading as it is (a load's release)
            else Load += (sum - Load) * Mathf.Clamp01(Time.fixedDeltaTime / AverageS);
            float k = Enabled ? SuspensionMath.SpringFor(Load, n, SagM, Plugin.Spring, SpringMax) : Plugin.Spring;
            if (Mathf.Abs(k - SpringNow) < SpringNow * 0.03f) return;   // small changes left alone
            SpringNow = k;
            float c = SuspensionMath.DamperFor(k, Plugin.Spring, Plugin.Damper);
            foreach (var w in _trailer.wheels)
            {
                if (w == null) continue;
                var sp = w.suspensionSpring; sp.spring = k; sp.damper = c; w.suspensionSpring = sp;
            }
        }
    }
}
