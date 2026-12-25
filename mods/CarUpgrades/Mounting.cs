using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace CarUpgrades
{
    /// Fitting and removing by hand. The game mounts what the player holds when the ray from the eye meets the mounting box
    /// first, or the part comes within 0.2 m of it. Measured on 12-23: springs, brakes and differentials sit behind wheels,
    /// wings and floors, where neither ever happens on many cars. So for our own parts, aiming near the place is enough: the
    /// game then shows its own mount or dismount prompt and does the rest. A wheel, bonnet or boot lid in the way still has
    /// to come off (or open) first. While one of our parts is held, a ring marks each place it goes, and a line says whether
    /// it fits what the player looks at. Only what this player sees and can press; nothing shared, nothing on the game's parts.
    [HarmonyPatch]
    internal static class Mounting
    {
        const float Near = 4f;
        /// From the eye (m): the game reaches 1.85; a differential is under the middle of the car.
        static float Reach(partslotscript s) => s.name == Items.SlotDiff ? 2.7f : 2.3f;
        internal static long Offered, Removed;

        internal static bool IsPlace(partslotscript s) => s != null && s.name.StartsWith("CupSlot_");
        /// How far off the place the player may aim (m).
        static float Wide(partslotscript s) => s.name == Items.SlotDiff ? 0.32f : s.name.StartsWith(Items.SlotCoil) ? 0.24f : 0.22f;

        internal static CupPart Held(fpscontroller pl) => pl != null && pl.pickedUp != null ? pl.pickedUp.GetComponent<CupPart>() : null;

        static readonly RaycastHit[] _hits = new RaycastHit[48];
        /// What has to come off or open before this place can be reached from here: "wheel", "lid" or null.
        internal static string InTheWay(Vector3 eye, partslotscript s)
        {
            var to = s.transform.position - eye; int n = Physics.RaycastNonAlloc(eye, to.normalized, _hits, to.magnitude, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var a = _hits[i].collider.GetComponentInParent<attachablescript>(); if (a == null || a.slot == null || a.GetComponent<CupPart>() != null) continue;
                if (a.GetComponentInChildren<gumiscript>() != null || a.GetComponentInChildren<wheelscript>() != null) return "wheel";
                string nm = a.name.ToLowerInvariant(); if (nm.Contains("hood") || nm.Contains("motorhaz") || nm.Contains("fedlap") || nm.Contains("trunk") || nm.Contains("csomagt")) return "lid";
            }
            return null;
        }

        /// How far the aim passes from a point, and how far along; infinity when behind or out of reach.
        static float Off(Transform cam, Vector3 at, float reach)
        {
            float d = Vector3.Dot(at - cam.position, cam.forward); if (d < 0.05f || (at - cam.position).sqrMagnitude > reach * reach) return float.PositiveInfinity;
            return Vector3.Cross(at - cam.position, cam.forward).magnitude;
        }

        static readonly List<partslotscript> _near = new List<partslotscript>(); static float _nearAt;
        /// The places around the player; the list is made anew five times a second.
        static IEnumerable<partslotscript> Places(Vector3 at, float r)
        {
            if (Time.unscaledTime >= _nearAt || Time.unscaledTime < _nearAt - 1f)
            {
                _nearAt = Time.unscaledTime + 0.2f; _near.Clear();
                foreach (var p in CupPlace.All) if (p != null && (p.transform.position - at).sqrMagnitude < 64f) { var s = p.GetComponent<partslotscript>(); if (IsPlace(s)) _near.Add(s); }
            }
            foreach (var s in _near) if (s != null && s.isActiveAndEnabled && (s.transform.position - at).sqrMagnitude <= r * r) yield return s;
        }

        [HarmonyPatch(typeof(attachablescript), nameof(attachablescript.Scan))]
        [HarmonyPostfix]
        static void AfterScan(attachablescript __instance, ref partslotscript __result)
        {
            try
            {
                if (__result != null || __instance.GetComponent<CupPart>() == null) return;
                var pl = mainscript.s.player; if (pl == null || pl.pickedUp == null || pl.pickedUp.gameObject != __instance.gameObject) return;
                var cam = pl.Cam.transform; partslotscript best = null; float least = float.PositiveInfinity;
                foreach (var s in Places(cam.position, 2.8f))
                {
                    float off = Off(cam, s.transform.position, Reach(s));
                    if ((__instance.transform.position - s.transform.position).sqrMagnitude < 0.0625f) off = 0f;   // held right at the place, as the game's own parts
                    if (off > Wide(s) || off >= least) continue;
                    if (!s.CanCraft(__instance) || InTheWay(cam.position, s) != null) continue;
                    best = s; least = off;
                }
                if (best != null) { __result = best; Offered++; }
            }
            catch (Exception e) { Plugin.Fault("mounting", e); }
        }

        /// The middle of a fitted part as it is seen (its own collider), not the point it is bolted to.
        internal static Vector3 Middle(attachablescript p) { var c = p.GetComponentInChildren<Collider>(); return c != null && c.enabled ? c.bounds.center : p.transform.position; }

        /// The middle of an engine as it is seen, without what sits on it.
        internal static Vector3 EngineMiddle(enginescript e)
        {
            bool any = false; var b = new Bounds(e.transform.position, Vector3.zero);
            foreach (var r in e.GetComponentsInChildren<MeshRenderer>())
            { if (!r.enabled || r.GetComponentInParent<CupPart>() != null) continue; if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
            return b.center;
        }

        static bool Touches(Transform cam, attachablescript p)
        {
            var c = p.GetComponentInChildren<Collider>(); if (c == null || !c.enabled) return false;
            return c.Raycast(new Ray(cam.position, cam.forward), out _, 2.5f);
        }

        /// Our fitted part the player aims at (on it, or within 0.16 m of its middle), nothing in the way; null when there is none.
        static partslotscript Aimed(fpscontroller pl)
        {
            if (pl != mainscript.s.player || pl.pickedUp != null || pl.pushgripping || pl.Bsitting || Time.timeScale == 0f) return null;
            var cam = pl.Cam.transform; partslotscript best = null; float least = 0.16f;
            foreach (var s in Places(cam.position, 2.8f))
            {
                if (!s.hasPart() || s.cantUnCraft) continue; var p = s.part(); if (p.GetComponent<CupPart>() == null) continue;
                float off = Off(cam, Middle(p), Reach(s)); var e = s.transform.parent != null ? s.transform.parent.GetComponent<enginescript>() : null;
                if (e != null && Off(cam, EngineMiddle(e), 9f) < off) continue;   // aimed at the engine rather than at what sits on it: the game pulls the engine
                if (Touches(cam, p)) off = Mathf.Min(off, 0.1f);
                if (off >= least || !p.tosave.P.CanPickup() || InTheWay(cam.position, s) != null) continue;
                best = s; least = off;
            }
            return best;
        }

        static void TakeOff(fpscontroller pl, partslotscript s)
        {
            var part = s.part(); if (s.UnCraft()) { pl.Pickup(part.tosave.P, part.transform.position); Removed++; }
        }

        /// An intake sits on the engine: the game's ray met the engine first and pulled that out with the intake on it (12-23,
        /// the Fury's carburettors: from every side). Aimed at the intake, the intake comes off; aimed at the engine, the engine.
        [HarmonyPatch(typeof(fpscontroller), nameof(fpscontroller.RayStuff))]
        [HarmonyPrefix]
        static void BeforeRay(fpscontroller __instance)
        {
            try
            {
                if (!__instance.input.mountDown) return;
                var s = Aimed(__instance); if (s == null || (s.name != Items.SlotCarb && s.name != Items.SlotTurbo)) return;
                __instance.input.mountDown = false; TakeOff(__instance, s);
            }
            catch (Exception e) { Plugin.Fault("dismounting an intake", e); }
        }

        /// The game's own dismount, for a part of ours the ray can't meet.
        [HarmonyPatch(typeof(fpscontroller), nameof(fpscontroller.RayStuff))]
        [HarmonyPostfix]
        static void AfterRay(fpscontroller __instance)
        {
            try
            {
                var pl = __instance; if (pl.BcanMount || pl.BcanDetach) return; var s = Aimed(pl); if (s == null) return;
                pl.StringMountDismount = ls.l.g(ls.w.dismount); pl.BcanMount = true;
                if (pl.input.mountDown) TakeOff(pl, s);
            }
            catch (Exception e) { Plugin.Fault("dismounting", e); }
        }

        // ------------------------------------------------------------------ what the player sees while holding a part

        static readonly List<(partslotscript S, string Why)> _marks = new List<(partslotscript, string)>();
        internal static string Line;
        static Texture2D _ring;

        /// Ten times a second while one of our parts is held: the places it goes near the player, and the line for what is looked at.
        internal static void Look(fpscontroller pl, CupPart held)
        {
            _marks.Clear(); Line = null; if (held == null || held.D == null || held.Att == null) return;
            var cam = pl.Cam.transform; bool free = false, taken = false;
            GameObject at = null; float d = Near; int n = Physics.RaycastNonAlloc(cam.position, cam.forward, _hits, Near, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (_hits[i].distance < d && !_hits[i].collider.transform.IsChildOf(held.transform) && !_hits[i].collider.transform.IsChildOf(pl.transform)) { d = _hits[i].distance; at = _hits[i].collider.gameObject; }
            Transform on = null; bool engineOnly = false;
            if (at != null)
            {
                var c = at.GetComponentInParent<carscript>(); var e = at.GetComponentInParent<enginescript>();
                if (c != null) on = c.transform; else if (e != null) { on = e.transform; engineOnly = true; }
            }
            var tags = held.Att.tipus;
            foreach (var s in Places(cam.position, Near))
            {
                if (!s.tipus.Any(t => Array.IndexOf(tags, t) >= 0)) continue;
                bool here = on != null && s.transform.IsChildOf(on);
                if (!s.CanCraft(held.Att)) { if (here) taken = true; continue; }
                if (here) free = true;
                if (_marks.Count < 8) _marks.Add((s, InTheWay(cam.position, s)));
            }
            if (on == null || held.D.Kind == Kind.DiffSwitch) return;
            if (free) Line = "Fits here" + (_marks.Count > 0 ? ": aim at the ring" : "");
            else if (taken) Line = "Something is already fitted there: take it off first";
            else if (!on.GetComponentsInChildren<partslotscript>().Any(s => IsPlace(s) && s.tipus.Any(t => Array.IndexOf(tags, t) >= 0)))
                Line = "Doesn't fit this " + (engineOnly ? "engine" : held.D.IsIntake ? "car's engine" : "car") + ". Made for: " + held.D.Fits;
        }

        internal static void Clear() { _marks.Clear(); Line = null; }

        internal static void Draw(Camera cam, Action<Rect, string> text)
        {
            if (_marks.Count == 0 || cam == null) return;
            if (_ring == null)
            {
                const int N = 64; _ring = new Texture2D(N, N, TextureFormat.RGBA32, false); var px = new Color32[N * N];
                for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
                { float r = Mathf.Sqrt((x - 31.5f) * (x - 31.5f) + (y - 31.5f) * (y - 31.5f)); byte a = (byte)(255f * Mathf.Clamp01(3.5f - Mathf.Abs(r - 25f))); px[y * N + x] = new Color32(255, 255, 255, a); }
                _ring.SetPixels32(px); _ring.Apply();
            }
            var keep = GUI.color; float size = Screen.height / 32f, sx = Screen.width / (float)cam.pixelWidth, sy = Screen.height / (float)cam.pixelHeight;
            foreach (var (s, why) in _marks)
            {
                if (s == null) continue; var p = cam.WorldToScreenPoint(s.transform.position); if (p.z < 0.1f) continue;
                float x = p.x * sx, y = Screen.height - p.y * sy;
                GUI.color = why != null ? new Color(1f, 0.62f, 0.2f, 0.9f) : new Color(1f, 0.95f, 0.85f, 0.95f);
                GUI.DrawTexture(new Rect(x - size / 2f, y - size / 2f, size, size), _ring); GUI.color = keep;
                if (why != null) text(new Rect(x - 200f, y + size * 0.55f, 400f, size), why == "wheel" ? "take the wheel off" : "open or take off the lid");
            }
        }

        internal static string Status() => "{\"line\":" + (Line == null ? "null" : "\"" + Line.Replace("\"", "'") + "\"") + ",\"marks\":[" + string.Join(",", _marks.Where(m => m.S != null).Select(m => "[\"" + m.S.name + "\",\"" + m.Why + "\"]")) + "],\"offered\":" + Offered + ",\"removed\":" + Removed + "}";
    }

    /// On every mounting place of ours, so the places near the player are found without a collider. Public: copied with the car.
    public sealed class CupPlace : MonoBehaviour
    {
        internal static readonly List<CupPlace> All = new List<CupPlace>();
        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);
    }
}
