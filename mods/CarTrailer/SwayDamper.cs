using UnityEngine;

namespace CarTrailer
{
    /// A friction sway control, as real car trailers have on the drawbar: a turning force against the trailer swinging
    /// relative to the car that tows it, on both (what the trailer is held back by, the car gets). It does nothing
    /// while the two turn together, so it doesn't stiffen bends; it only damps the swing.
    internal class SwayDamper : MonoBehaviour
    {
        public float Strength;   // N·m per rad/s of swing
        public static float FadeStartRoll = SwayMath.DefaultRollFadeStart, OffRoll = SwayMath.DefaultRollOff;

        private Rigidbody _rb;
        private attachgripscript _grip;

        /// The roll of the trailer relative to the tow car, in degrees, around the car's forward axis.
        static float RollDegrees(Quaternion carRot, Quaternion trailerRot)
        {
            var fwd = carRot * Vector3.forward;
            var pC = Vector3.ProjectOnPlane(carRot * Vector3.up, fwd).normalized;
            var pT = Vector3.ProjectOnPlane(trailerRot * Vector3.up, fwd).normalized;
            return Vector3.SignedAngle(pC, pT, fwd);
        }

        private void FixedUpdate()
        {
            if (Strength <= 0f) return;
            if (_rb == null) { _rb = GetComponent<Rigidbody>(); _grip = GetComponent<attachgripscript>(); }
            if (_rb == null || _grip == null || _grip.Grip == null || _rb.isKinematic) return;
            var ball = _grip.Grip.GetComponent<attachablescript>();
            if (ball == null || !ball.attached || ball.J == null) return;
            var car = ball.J.connectedBody;
            if (car == null || car.isKinematic) return;
            // yaw around the tow car's up axis only (the trailer's own up tilts with roll and pitch and fed roll
            // torque back); and fade out when the trailer leans far over relative to the car
            var up = car.transform.up;
            if (up.sqrMagnitude < 1e-6f) return;
            up.Normalize();
            float roll = RollDegrees(car.rotation, transform.rotation);
            float scale = SwayMath.RollScale(roll, FadeStartRoll, OffRoll);
            if (scale <= 0f) return;
            float swing = Vector3.Dot(_rb.angularVelocity - car.angularVelocity, up);
            var torque = -Strength * scale * swing * up;
            _rb.AddTorque(torque);
            car.AddTorque(-torque);
        }
    }
}
