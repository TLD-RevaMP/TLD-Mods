using HarmonyLib;
using UnityEngine;

namespace CarTrailer
{
    /// Ends the player's pull on the ramp at the ground: just before the use script turns the ramp, its maxY is set to
    /// the last angle whose tip and body stay above the terrain (flat ground about 105.5 deg; a rear-high trailer or
    /// downhill behind the tail lets it go farther, up to MaxOpenDegrees).
    ///
    /// It only limits a pull. A ramp that was let go stays where it was put, as the game's own ramps do: up to 0.2.0
    /// the limit was worked out again ten times a second and a ramp lower than it was lifted, but never lowered again,
    /// so each dip of the trailer's tail (a car driving up, someone stepping on, the springs settling) left the ramp
    /// higher than the player had put it, and the save kept that.
    public class RampGroundStop : MonoBehaviour
    {
        public const float SurfaceMargin = 0.025f;   // the collider is 3 cm thick: keep its top on/above the ground
        public const float RayAbove = 1f;            // ground is looked for from this far above the hinge: not a roof's top
        static readonly float[] LengthSamples = { 0.45f, 0.72f, 1.0f };
        static readonly float[] WidthOffsets = { -0.75f, 0f, 0.75f };

        public usablescript UseScript;
        public Transform RotT;
        public Transform HingeFrame;   // RotRot: its local Y is the hinge axis, its forward at yRot=0 is straight up
        public Transform TrailerRoot;
        public float Length = RampBuilder.TargetLength;
        public float LimitDegrees = 90f;
        public float Applied;
        public float LimitDrop;

        float _lastCheck = -999f;
        bool _sawGround;
        static readonly RaycastHit[] Hits = new RaycastHit[32];

        /// Once after a load: a save from before the longer ramp (0.1.x, open to 120 deg) has it half a metre under the
        /// ground, which would throw the trailer. Only such a ramp is lifted to the ground; then this is switched off.
        void FixedUpdate()
        {
            if (UseScript == null || RotT == null || UseScript.yRot <= 90f) { enabled = false; return; }
            if (Time.unscaledTime - _lastCheck < 0.1f) return;
            _sawGround = false;
            Compute();
            if (!_sawGround) return;   // the terrain isn't there yet
            enabled = false;
            if (!RampMath.IsBuried(Length, UseScript.yRot, LimitDegrees)) return;
            UseScript.yRot = LimitDegrees;
            UseScript.Rot(0f, 0f, false);
        }

        /// The limit for the trailer as it stands now; the ramp itself isn't moved.
        public void RefreshNow()
        {
            Compute();
            if (UseScript != null) SetMax();
        }

        internal void BeforeRot(usablescript u, bool pull)
        {
            if (u != UseScript || RotT == null) return;
            if (pull) { enabled = false; if (Time.unscaledTime - _lastCheck > 0.1f) Compute(); }
            SetMax();
        }

        // never under the angle it is at: the use script clamps to maxY, which would lift the ramp
        void SetMax() => UseScript.maxY = RampMath.MaxOpen(LimitDegrees, UseScript.yRot, RampBuilder.MaxOpenDegrees);

        void Compute()
        {
            _lastCheck = Time.unscaledTime;
            if (UseScript == null || RotT == null) return;
            if (HingeFrame == null) HingeFrame = RotT.parent != null ? RotT.parent : RotT;
            float globalMax = RampBuilder.MaxOpenDegrees;
            float best = 90f;
            const float step = 2.5f;
            bool hitGround = false;
            for (float y = 90f; y <= globalMax + 0.001f; y += step)
            {
                if (ClearAt(Mathf.Min(y, globalMax)))
                {
                    best = y;
                }
                else
                {
                    hitGround = true;
                    float lo = best, hi = Mathf.Min(y, globalMax);
                    for (int k = 0; k < 4; k++)
                    {
                        float mid = (lo + hi) * 0.5f;
                        if (ClearAt(mid)) lo = mid; else hi = mid;
                    }
                    best = lo;
                    break;
                }
            }
            LimitDegrees = Mathf.Clamp(best, 90f, globalMax);
            LimitDrop = Length * Mathf.Sin(Mathf.Max(0f, LimitDegrees - 90f) * Mathf.Deg2Rad);
            Applied = LimitDegrees;
            // If no ground was found anywhere behind the ramp (over a cliff or at sea), keep the full travel.
            if (!hitGround && best >= globalMax - 0.01f) LimitDrop = Length * Mathf.Sin(Mathf.Max(0f, globalMax - 90f) * Mathf.Deg2Rad);
        }

        bool ClearAt(float yRot)
        {
            if (RotT == null) return true;
            var frame = HingeFrame != null ? HingeFrame : RotT.parent;
            Vector3 hinge = RotT.position;
            Quaternion baseRot = frame != null ? frame.rotation : RotT.rotation;
            Vector3 dir = baseRot * (Quaternion.Euler(0f, yRot, 0f) * Vector3.forward);
            Vector3 width = baseRot * Vector3.up;
            foreach (float f in LengthSamples)
            {
                if (f < 0.6f)
                {
                    Vector3 p = hinge + dir * (Length * f);
                    if (GroundBelow(p, out float gy0) && p.y - gy0 < SurfaceMargin) return false;
                    continue;
                }
                foreach (float w in WidthOffsets)
                {
                    Vector3 p = hinge + dir * (Length * f) + width * w;
                    if (!GroundBelow(p, out float gy)) continue;
                    if (p.y - gy < SurfaceMargin) return false;
                }
            }
            return true;
        }

        bool GroundBelow(Vector3 p, out float groundY)
        {
            groundY = float.NegativeInfinity;
            Vector3 origin = new Vector3(p.x, Mathf.Max(p.y, RotT.position.y) + RayAbove, p.z);
            float bestDist = float.MaxValue;
            int n = Physics.RaycastNonAlloc(origin, Vector3.down, Hits, 40f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var h = Hits[i];
                if (h.collider == null || h.collider.isTrigger) continue;
                if (TrailerRoot != null && h.collider.transform.IsChildOf(TrailerRoot)) continue;
                if (h.collider is CharacterController) continue;
                // vehicles, items and players are not terrain, held still (kinematic: a car tied on a bed, another
                // player's car in a session) or not
                if (h.collider.attachedRigidbody != null) continue;
                if (h.distance < bestDist) { bestDist = h.distance; groundY = h.point.y; }
            }
            bool found = bestDist < float.MaxValue;
            if (found) _sawGround = true;
            return found;
        }
    }

    [HarmonyPatch]
    internal static class RampGroundStopPatch
    {
        [HarmonyPrepare]
        static bool Prepare() => true;

        static System.Reflection.MethodBase TargetMethod() =>
            AccessTools.Method(typeof(usablescript), "Rot", new[] { typeof(float), typeof(float), typeof(bool), typeof(bool) });

        private static void Prefix(usablescript __instance, float X, float Y)
        {
            if (__instance == null) return;
            var gs = __instance.GetComponentInParent<RampGroundStop>();
            if (gs != null) gs.BeforeRot(__instance, X != 0f || Y != 0f);   // 0, 0: a load or another player's change shown here
        }
    }
}
