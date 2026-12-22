using System;

namespace CarTrailer
{
    /// The car trailer's suspension sums (LoadSprings), apart from the game so the unit tests can check them
    /// (tests/CarTrailerSuspensionTest).
    public static class SuspensionMath
    {
        /// The spring (N/m a wheel) that lets the averaged load (N on all wheels) sag `sagM` past the springs' rest point,
        /// never below `min` (the trailer's own spring: an empty trailer as before) nor above `max`.
        public static float SpringFor(float loadN, int wheels, float sagM, float min, float max)
        {
            if (wheels <= 0 || sagM <= 0f) return min;
            return Math.Max(min, Math.Min(max, loadN / wheels / sagM));
        }

        /// The damper for a spring: scaled with it from the base pair (a heavier body, the same damping).
        public static float DamperFor(float spring, float baseSpring, float baseDamper) => baseSpring <= 0f ? baseDamper : baseDamper * spring / baseSpring;

        /// A wheel's mount (the suspension's top, in the trailer's frame) so its top at full compression (mount + radius)
        /// stays `under` below the floor: PhysX starts the wheel's ground ray there, and a start inside what stands on
        /// the bed blinds the wheel.
        public static float MountY(float floorY, float under, float radius) => floorY - under - radius;

        /// The travel that keeps the wheel's lowest point (mount minus travel) where it was; at least `minTravel`.
        public static float Travel(float mountY, float lowestY, float minTravel) => Math.Max(minTravel, mountY - lowestY);
    }
}
