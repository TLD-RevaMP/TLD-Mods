using HarmonyLib;
using UnityEngine;

namespace CarTrailer
{
    /// Keeps the ramp's downward travel open to 160 deg (so it can reach the ground on a tilted trailer or a slope),
    /// but stops it at the terrain: samples the ground behind the trailer under the ramp line and sets the use
    /// script's maxY to the last angle whose tip and body stay above the ground. Flat ground therefore still stops at
    /// about 105.5 deg; a rear-high trailer / downhill behind the tail lets it go farther, up to MaxOpenDegrees.
    public class RampGroundStop : MonoBehaviour
    {
        public const float GlobalMaxDegrees = 160f;
        public const float SurfaceMargin = 0.025f;   // the collider is 3 cm thick: keep its top on/above the ground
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
        bool _inClamp;
        static readonly RaycastHit[] Hits = new RaycastHit[32];

        void Update()
        {
            if (UseScript == null || RotT == null || !gameObject.activeInHierarchy) return;
            if (Time.unscaledTime - _lastCheck < 0.1f) return;
            Compute();
            Enforce();
        }

        public void RefreshNow()
        {
            Compute();
            Enforce();
        }

        void Enforce()
        {
            if (UseScript == null || _inClamp) return;
            float max = Mathf.Clamp(LimitDegrees, 90f, GlobalMaxDegrees);
            if (Mathf.Abs(UseScript.maxY - max) > 0.01f) UseScript.maxY = max;
            if (UseScript.yRot > max + 0.005f)
            {
                _inClamp = true;
                try
                {
                    UseScript.yRot = max;
                    UseScript.Rot(0f, 0f, false);
                }
                finally { _inClamp = false; }
            }
        }

        internal void AfterRot(usablescript u)
        {
            if (_inClamp) return;
            if (UseScript == null) UseScript = u;
            if (u != UseScript) return;
            if (Time.unscaledTime - _lastCheck > 0.1f) Compute();
            Enforce();
        }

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
            // Start just above the ramp: a roof, a car or a player higher up is not ground.
            Vector3 origin = p + Vector3.up * 0.5f;
            float bestDist = float.MaxValue;
            int n = Physics.RaycastNonAlloc(origin, Vector3.down, Hits, 40f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var h = Hits[i];
                if (h.collider == null || h.collider.isTrigger) continue;
                if (TrailerRoot != null && h.collider.transform.IsChildOf(TrailerRoot)) continue;
                if (h.collider is CharacterController || h.collider.GetComponentInParent<fpscontroller>() != null) continue;
                // vehicles, wheels, items and anything else with a body (a held or frozen car is kinematic) are not terrain
                if (h.collider.attachedRigidbody != null) continue;
                if (h.distance < bestDist) { bestDist = h.distance; groundY = h.point.y; }
            }
            return bestDist < float.MaxValue && groundY > float.NegativeInfinity;
        }
    }

    [HarmonyPatch]
    internal static class RampGroundStopPatch
    {
        [HarmonyPrepare]
        static bool Prepare() => true;

        static System.Reflection.MethodBase TargetMethod() =>
            AccessTools.Method(typeof(usablescript), "Rot", new[] { typeof(float), typeof(float), typeof(bool), typeof(bool) });

        private static void Postfix(usablescript __instance)
        {
            if (__instance == null) return;
            var gs = __instance.GetComponentInParent<RampGroundStop>();
            if (gs != null) gs.AfterRot(__instance);
        }
    }
}
