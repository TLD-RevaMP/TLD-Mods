using HarmonyLib;
using UnityEngine;

namespace HeadUnit
{
    /// While the map is held (a drag), the player's look stands still and the mouse moves the map only: the game's own
    /// look for this frame (fpscontroller.GetLook: LOOKX, LOOKY, degrees, the player's sensitivity in) is taken and
    /// zeroed. Without it a drag turned the head, the crosshair left the map and the drag ended at its edge
    /// (2026-12-20). Release gives the look back. Frozen only while a unit keeps asking for it, frame by frame.
    [HarmonyPatch]
    public static class MapLook
    {
        private static int _frozenFrame = -10;
        private static float _x, _y;

        /// A unit's drag holds the look this frame.
        public static void Freeze() => _frozenFrame = Time.frameCount;
        public static bool Frozen => Time.frameCount - _frozenFrame <= 1;

        /// The look the mouse would have made since the last call (degrees: x right, y up).
        public static Vector2 Take() { var v = new Vector2(_x, _y); _x = _y = 0; return v; }

        [HarmonyPatch(typeof(fpscontroller), nameof(fpscontroller.GetLook))]
        [HarmonyPostfix]
        private static void AfterGetLook(fpscontroller __instance)
        {
            if (!Frozen) { _x = _y = 0; return; }
            _x += __instance.LOOKX; _y += __instance.LOOKY;
            __instance.LOOKX = 0f; __instance.LOOKY = 0f;
        }
    }
}
