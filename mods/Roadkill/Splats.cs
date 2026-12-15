using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Roadkill
{
    /// Blood on the outside of a car. A splat is the game's own crash blood (the cockpit's Projector: material
    /// "carbloodsplattercrash", Projector/Multiply) aimed at the panel the creature hit, from just outside it, with a
    /// short depth so it stays on that panel. It hangs under the item it landed on - the car's body or a part with its
    /// own save (a door, the hood, a bumper) - so it moves with it and goes with the part when the part comes off.
    ///
    /// Washing: the splat carries a trigger box with a washtriggerscript set to blood, like the game's windscreen
    /// trigger, so the sponge and the cleaning spray scrub it off (the game's own Wash; RevaMP's Hardcore rules apply).
    /// The game's own carscript.blood is never touched: that one kills the driver on the next crash.
    internal static class Splats
    {
        internal struct Spec
        {
            public Vector3 Pos;     // in the item's space: where the projector sits (outside the surface)
            public Vector3 Dir;     // in the item's space: the way it projects (into the surface), unit
            public float Size;      // m, the projector's orthographic size (half the splat's width)
            public byte Roll;       // turn about Dir, 256ths of a circle
            public byte Variant;    // spare: more splatter textures later
        }

        internal const float Standoff = 0.18f, Depth = 0.4f;
        private static Material _mat;
        internal static int Ignore => _ignore;
        private static int _ignore = -1;
        private static bool _matMissingLogged;
        internal static readonly Dictionary<GameObject, List<Splat>> ByItem = new Dictionary<GameObject, List<Splat>>();
        internal static long Made, Washed, Dropped;

        /// The game's crash-blood material, taken from any car's cockpit projector (they all share it).
        internal static Material Mat
        {
            get
            {
                if (_mat != null) return _mat;
                foreach (var p in Resources.FindObjectsOfTypeAll<Projector>())
                    if (p != null && p.material != null && p.material.name.StartsWith("carbloodsplattercrash")) { _mat = p.material; _ignore = p.ignoreLayers; break; }
                if (_mat == null && !_matMissingLogged) { _matMissingLogged = true; Plugin.Log.LogWarning("the game's crash-blood material was not found: no splats"); }
                return _mat;
            }
        }

        /// Splats for one hit: a main one where they touched, and more around it the harder it was. Returns how many.
        internal static int OnHit(Hits.Touch t, float strength, float size, bool reduced, bool human)
        {
            if (Mat == null) return 0;
            var car = t.Car; var root = car.transform.root;
            float scale = human ? 1.45f : Mathf.Lerp(0.7f, 1.2f, size);   // a person: wider, and one more
            float main = Mathf.Lerp(0.16f, 0.3f, strength) * scale;
            int made = Place(root, t.Point, t.Into, main) ? 1 : 0;
            int extra = strength < 0.25f ? 0 : strength < 0.6f ? 1 + Random.Range(0, 2) : 2 + Random.Range(0, 2);
            if (human) extra++;
            if (reduced) extra /= 2;
            var up = root.up;
            var side = Vector3.Cross(up, t.Into); side = side.sqrMagnitude > 1e-4f ? side.normalized : root.right;
            for (int i = 0; i < extra; i++)
            {
                // the rest: around the contact on the face it hit, and thrown back onto the hood (found from above)
                bool hood = i % 2 == 1;
                var p = hood ? t.Point + t.Into * Random.Range(0.25f, 0.8f) + side * Random.Range(-0.4f, 0.4f) + up * 1.2f
                             : t.Point + side * Random.Range(-0.35f, 0.35f) + up * Random.Range(-0.1f, 0.25f);
                var d = hood ? -up : t.Into;
                if (Place(root, p, d, main * Random.Range(0.45f, 0.85f))) made++;
            }
            return made;
        }

        /// Finds the car's surface near `point` along `into`, and puts a splat on the item that surface belongs to.
        private static bool Place(Transform carRoot, Vector3 point, Vector3 into, float size)
        {
            // a low creature under a tall car's bumper touches the tyre (kept clean) or nothing: then the bumper or
            // grille just above it gets the blood
            var up = carRoot.up;
            return PlaceAt(carRoot, point, into, size) || PlaceAt(carRoot, point + up * 0.25f, into, size) || PlaceAt(carRoot, point + up * 0.5f, into, size);
        }

        private static bool PlaceAt(Transform carRoot, Vector3 point, Vector3 into, float size)
        {
            var from = point - into * 0.6f;
            RaycastHit best = default; bool found = false;
            foreach (var h in Physics.RaycastAll(from, into, 1.4f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (h.collider == null || !h.collider.transform.IsChildOf(carRoot)) continue;
                // the engine bay's parts (radiator, engine) sit behind the grille: the blood shows on what is in front
                if (h.collider.GetComponentInParent<coolantTankscript>() != null || h.collider.GetComponentInParent<enginescript>() != null) continue;
                if (!found || h.distance < best.distance) { best = h; found = true; }
            }
            if (!found) { Dropped++; if (Plugin.Verbose.Value) Plugin.Log.LogInfo("roadkill: a splat found no car surface"); return false; }
            if (best.collider.GetComponentInParent<gumiscript>() != null || best.collider.GetComponentInParent<wheelscript>() != null) { Dropped++; return false; }   // tyres stay clean
            var save = best.collider.GetComponentInParent<tosaveitemscript>();
            var item = save != null && save.transform.IsChildOf(carRoot) ? save.gameObject : carRoot.gameObject;
            // aim at the surface: mostly along its normal, a little along the hit
            var dir = (-best.normal * 0.7f + into * 0.3f).normalized;
            var spec = new Spec
            {
                Pos = item.transform.InverseTransformPoint(best.point - dir * Standoff),
                Dir = item.transform.InverseTransformDirection(dir).normalized,
                Size = size,
                Roll = (byte)Random.Range(0, 256),
                Variant = 0,
            };
            Add(item, spec, true);
            return true;
        }

        /// Makes the splat's objects under `item`. `fresh`: a new one (counts toward the cap and is saved).
        internal static Splat Add(GameObject item, Spec spec, bool fresh)
        {
            if (Mat == null || item == null) return null;
            if (!ByItem.TryGetValue(item, out var list)) ByItem[item] = list = new List<Splat>();
            list.RemoveAll(s => s == null);
            while (list.Count >= Plugin.MaxSplats.Value) { var old = list[0]; list.RemoveAt(0); if (old != null) Object.Destroy(old.gameObject); }

            var go = new GameObject("RoadkillSplat") { layer = 26 };   // the game's wash-trigger layer
            go.transform.SetParent(item.transform, false);
            go.transform.localPosition = spec.Pos;
            var dirW = item.transform.TransformDirection(spec.Dir);
            var upRef = Mathf.Abs(Vector3.Dot(dirW, item.transform.up)) > 0.9f ? item.transform.forward : item.transform.up;
            go.transform.rotation = Quaternion.LookRotation(dirW, upRef) * Quaternion.Euler(0f, 0f, spec.Roll * (360f / 256f));

            // what the sponge and the spray find (drotkefescript: OverlapSphere around the stroke, triggers included)
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = new Vector3(0f, 0f, Standoff);
            box.size = new Vector3(spec.Size * 2f, spec.Size * 2f, Standoff * 2f);
            var wash = go.AddComponent<washtriggerscript>();
            wash.CleanProperty = itemdatabase.cleanProperty.blood;
            wash.destroyOnRepair = true;
            wash.ON = true;
            wash.objects = new GameObject[0];

            int layers = Mathf.Clamp(Plugin.Layers.Value, 1, 3);   // Multiply twice is darker: outdoors one is pale
            var baked = Shade.For(layers, 0.8f, (Standoff - 0.02f) / (Standoff + Depth - 0.02f));   // all of them in one draw
            if (baked != null) layers = 1;
            for (int i = 0; i < layers; i++)
            {
                var pgo = new GameObject("Projector") { layer = 0 };
                pgo.transform.SetParent(go.transform, false);
                var p = pgo.AddComponent<Projector>();
                p.material = baked ?? Mat;
                p.orthographic = true;
                p.orthographicSize = spec.Size * (i == 0 ? 1f : 0.8f);
                p.aspectRatio = 1f;
                p.nearClipPlane = 0.02f;
                p.farClipPlane = Standoff + Depth;
                p.ignoreLayers = _ignore >= 0 ? _ignore : 0;
            }

            var splat = go.AddComponent<Splat>();
            splat.Item = item; splat.Spec = spec;
            list.Add(splat);
            if (fresh) { Made++; Data.MarkDirty(item); }
            if (Plugin.Verbose.Value) Plugin.Log.LogInfo($"roadkill: splat {spec.Size:F2} m on {item.name} ({list.Count} there)");
            return splat;
        }

        /// The owner: a player washed this splat off their copy of our car.
        internal static bool WashedElsewhere(GameObject item, Vector3 pos)
        {
            if (!ByItem.TryGetValue(item, out var list)) return false;
            Splat best = null; float bestD = 0.03f * 0.03f;
            foreach (var s in list) if (s != null && !s.Cleaned && (s.Spec.Pos - pos).sqrMagnitude <= bestD) { best = s; bestD = (s.Spec.Pos - pos).sqrMagnitude; }
            if (best == null) return false;
            best.Cleaned = true; Washed++; list.Remove(best);
            best.Item = null; Object.Destroy(best.gameObject);
            Data.MarkDirty(item);
            return true;
        }

        internal static int Count { get { int n = 0; foreach (var kv in ByItem) foreach (var s in kv.Value) if (s != null) n++; return n; } }

        /// Every splat on `item` away (before rebuilding it from saved data).
        internal static void Clear(GameObject item)
        {
            if (!ByItem.TryGetValue(item, out var list)) return;
            foreach (var s in list) if (s != null) { s.Item = null; Object.Destroy(s.gameObject); }
            ByItem.Remove(item);
        }

        internal static List<Spec> SpecsOf(GameObject item)
        {
            var specs = new List<Spec>();
            if (ByItem.TryGetValue(item, out var list))
                foreach (var s in list) if (s != null && s.Item == item && !s.Cleaned) specs.Add(s.Spec);
            return specs;
        }

        /// A wash finished one off (washtriggerscript.GotClean, before it destroys the trigger's object).
        [HarmonyPatch(typeof(washtriggerscript), nameof(washtriggerscript.GotClean))]
        private static class WashedOff
        {
            private static void Prefix(washtriggerscript __instance)
            {
                var s = __instance != null ? __instance.GetComponent<Splat>() : null;
                if (s == null || s.Cleaned) return;
                s.Cleaned = true; Washed++;
                if (s.Item != null)
                {
                    if (ByItem.TryGetValue(s.Item, out var list)) list.Remove(s);
                    // another player's car: only its owner can write it, so it hears of the wash (or the next change would
                    // bring the splat back here)
                    if (Revamp.Simulated(s.Item)) Data.MarkDirty(s.Item); else Net.SendWash(s.Item, s.Spec);
                }
                if (Plugin.Verbose.Value) Plugin.Log.LogInfo("roadkill: a splat was washed off " + (s.Item != null ? s.Item.name : "?"));
            }
        }
    }

    /// Marks a splat's object and keeps what it was made from.
    public sealed class Splat : MonoBehaviour
    {
        internal GameObject Item;
        internal Splats.Spec Spec;
        internal bool Cleaned;

        private void OnDestroy()
        {
            // unloaded with its car, or replaced: not washed, so the saved data stays as it is
            if (Item != null && Splats.ByItem.TryGetValue(Item, out var list)) list.Remove(this);
        }
    }
}
