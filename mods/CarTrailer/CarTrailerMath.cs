using System;

namespace CarTrailer
{
    /// The car trailer's pure sums (tests/CarTrailerSuspensionTest), apart from the game: when a loaded car may be
    /// frozen onto the bed, how its mass and centre of mass join the trailer's, the yaw sway damper's roll cut-off,
    /// and the ramp's length/angle sums.
    public static class TieDownMath
    {
        public const float DefaultMaxRelSpeed = 0.3f;   // m/s relative to the trailer
        public const float DefaultFreezeDelay = 1.0f;   // s in the area, not driven, below the speed: ~2 scans

        /// A car in the bed may be frozen once it has been there (not driven, slower than maxSpeed relative to the
        /// trailer) for at least delay seconds.
        public static bool CanFreeze(float relSpeed, bool driven, float inAreaFor, float delay = DefaultFreezeDelay, float maxSpeed = DefaultMaxRelSpeed)
            => !driven && inAreaFor >= delay && relSpeed <= maxSpeed;

        /// A point in a box (box-local axes) with a margin on every side.
        public static bool InBox(float x, float y, float z, float halfX, float halfY, float halfZ, float margin = 0f)
            => Math.Abs(x) <= halfX + margin && Math.Abs(y) <= halfY + margin && Math.Abs(z) <= halfZ + margin;

        /// The trailer plus a frozen load: the load's mass adds to the trailer's (its weight is no longer a contact
        /// on the bed, so the body carries it as its own).
        public static float CombinedMass(float baseMass, float addedMass) => baseMass + addedMass;

        /// One axis of the combined centre of mass: base (mass baseMass at baseCom) plus loads (mass loadMass at
        /// loadCom). With no mass it is the base's.
        public static float CombinedCenter(float baseMass, float baseCom, float loadMass, float loadCom)
        {
            float total = baseMass + loadMass;
            if (total <= 0f) return baseCom;
            return (baseMass * baseCom + loadMass * loadCom) / total;
        }
    }

    /// The sway damper works on yaw around the tow car's up axis, and fades out when the trailer leans far over
    /// relative to the car (roll), so a tilted bed does not get a roll torque from it.
    public static class SwayMath
    {
        public const float DefaultRollFadeStart = 12f;   // degrees: full damping below this
        public const float DefaultRollOff = 20f;         // degrees: no damping above this

        public static float RollScale(float rollDegrees, float fadeStart = DefaultRollFadeStart, float off = DefaultRollOff)
        {
            float a = Math.Abs(rollDegrees);
            if (a <= fadeStart) return 1f;
            if (a >= off || off <= fadeStart) return 0f;
            return 1f - (a - fadeStart) / (off - fadeStart);
        }
    }

    /// Ramp geometry: a ramp of length L raised at angle A from the ground reaches height L*sin(A); to keep a rise at
    /// a gentler angle it must be longer.
    public static class RampMath
    {
        public static float Rise(float length, float angleDegrees) => length * (float)Math.Sin(angleDegrees * Math.PI / 180.0);
        public static float LengthForRise(float rise, float angleDegrees)
        {
            float s = (float)Math.Sin(angleDegrees * Math.PI / 180.0);
            return s <= 1e-5f ? 0f : rise / s;
        }
        public static float AngleDegrees(float rise, float run) => (float)(Math.Atan2(rise, run) * 180.0 / Math.PI);
        public static float AngleForLength(float rise, float length) => length <= 1e-5f ? 0f : (float)(Math.Asin(Math.Max(-1.0, Math.Min(1.0, rise / length))) * 180.0 / Math.PI);

        /// The down angle below horizontal at which a ramp of `length` hinged `hingeHeight` above the ground reaches
        /// ground that falls away behind it at `groundSlopeDownDeg` (positive = downhill behind the ramp).
        /// Flat ground is asin(hingeHeight / length); on a downhill slope the ramp has to rotate farther down.
        public static float DownAngleForGround(float hingeHeight, float length, float groundSlopeDownDeg)
        {
            if (length <= 1e-5f) return 0f;
            double beta = groundSlopeDownDeg * Math.PI / 180.0;
            double h = Math.Max(-1.0, Math.Min(1.0, (hingeHeight / length) * Math.Cos(beta)));
            double a = beta + Math.Asin(h);
            return (float)(a * 180.0 / Math.PI);
        }

        /// The use script's yRot (0 = tailgate closed straight up, 90 = horizontal) at that down angle.
        public static float OpenAngleForGround(float hingeHeight, float length, float groundSlopeDownDeg)
            => 90f + DownAngleForGround(hingeHeight, length, groundSlopeDownDeg);

        /// How far down the use script may turn the ramp: to the ground, but never less than it is open already (the
        /// use script clamps to this, so a lower limit would lift a ramp the player has let go).
        public static float MaxOpen(float groundLimit, float current, float travel)
            => Math.Min(travel, Math.Max(groundLimit, current));

        /// A ramp whose tip is this far under the ground it should rest on: no settling of the trailer does that.
        public const float BuriedM = 0.15f;
        public static bool IsBuried(float length, float openDegrees, float groundLimit)
            => Rise(length, openDegrees - 90f) - Rise(length, groundLimit - 90f) > BuriedM;
    }
}
