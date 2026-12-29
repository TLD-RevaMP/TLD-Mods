using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CarUpgrades
{
    /// What a fitted intake does to its engine.
    ///  - Torque: after the game's engine update its final output (`actualOutput`: curve × heat × oil × modifier × clutch)
    ///    is multiplied by our factor. (The game's `EnginePostOutput` mod event never reached us in testing.) No engine
    ///    field is written, so the engine keeps its sound and rev range (decision 5), and Car Editor tunes and other
    ///    mods' `modifier` changes stack with ours.
    ///    How much each one adds stands in intakes.txt (Torque, Heat, Fuel).
    ///  - Race carb: nothing below 25 % of max rpm, all of it from 50 % (the automatic shifts up at about 60 %); its heat and fuel always.
    ///  - Turbo: boost builds with throttle above 30 % of max rpm (full at 50 %; the diesel's from 20 %, full at 35 %, as
    ///    the automatic shifts it up at 2750 rpm), about 1.2 s to spool, 0.3 s to drop;
    ///    torque, heat and fuel follow the boost.
    ///  - Supercharger: driven by the crank, so its torque, heat and fuel are there at any rpm.
    ///  - Looks: the engine loses the stock parts the intake replaces (a cut in its meshes) and gets the intake's pipes,
    ///    manifold and belt (Models.Kit). Taking the part off puts the stock look back.
    [HarmonyPatch]
    public sealed class CupEngine : MonoBehaviour
    {
        internal enginescript E; internal partslotscript Carb, Turbo; internal float Boost;
        internal Intake Fitted => On(Carb) ?? On(Turbo);
        private static Intake On(partslotscript s) { if (s == null || !s.hasPart()) return null; var p = s.part(); var c = p != null ? p.GetComponent<CupPart>() : null; return c != null && c.D != null ? Intakes.Of(c.D.Id) : null; }
        private readonly Dictionary<MeshFilter, Mesh> _stock = new Dictionary<MeshFilter, Mesh>();
        private GameObject _kit; private Intake _look; private static Mesh _none;
        private static readonly Dictionary<(Mesh, int), Mesh> CutCache = new Dictionary<(Mesh, int), Mesh>();
        /// Tests only: the table changed. Every engine's look is made again.
        internal static void Reread() { CutCache.Clear(); Of.Clear(); foreach (var e in FindObjectsOfType<enginescript>()) { var c = Get(e); if (c != null) { c.Restore(); c.ApplyLook(); } } }
        private static readonly Dictionary<enginescript, CupEngine> Of = new Dictionary<enginescript, CupEngine>();
        internal static bool Hooked; internal static long Events, Scaled; internal float LastFactor = 1f;

        internal static CupEngine Get(enginescript e)
        {
            if (e == null) return null;
            if (Of.TryGetValue(e, out var c)) return c;
            var carb = e.transform.Find(Items.SlotCarb); var tu = e.transform.Find(Items.SlotTurbo);
            if (carb == null && tu == null) { Of[e] = null; return null; }
            c = e.gameObject.GetComponent<CupEngine>() ?? e.gameObject.AddComponent<CupEngine>();
            c.E = e; c.Carb = carb != null ? carb.GetComponent<partslotscript>() : null;
            c.Turbo = tu != null ? tu.GetComponent<partslotscript>() : null;
            Of[e] = c; return c;
        }

        private void OnDestroy() { if (E != null) Of.Remove(E); _look = null; CutCar(); }

        internal static void Hook()
        {
            if (Hooked) return;
            mainscript.ModEvents.Add(OnModEvent);
            Hooked = true;
        }

        private static void OnModEvent(object sender, string type)
        {
            if (type != "EnginePostOutput" || !(sender is enginescript e)) return;
            Events++;
            try
            {
                var c = Get(e); if (c == null) return;
                // (the game's EnginePostOutput event never reached us in M1 testing: the torque is scaled after Update instead)
            }
            catch (Exception ex) { Plugin.Fault("engine output", ex); }
        }

        internal float TorqueFactor(Intake k)
        {
            float rpm = E.rpm, max = Mathf.Max(1f, E.maxRpm);
            if (k.Kind == Kind.RaceCarb) return 1f + k.Torque * Mathf.InverseLerp(0.25f * max, 0.50f * max, rpm);
            return 1f + k.Torque * (k.Kind == Kind.Turbo ? Boost : 1f);
        }

        internal float HeatFactor(Intake k) => 1f + k.Heat * (k.Kind == Kind.Turbo ? Boost : 1f);
        internal float FuelFactor(Intake k) => 1f + k.Fuel * (k.Kind == Kind.Turbo ? Boost : 1f);

        /// After the game's engine update: boost, extra heat and fuel (heat and fuel the same way the game adds its own).
        [HarmonyPatch(typeof(enginescript), "Update")]
        [HarmonyPostfix]
        private static void AfterEngine(enginescript __instance)
        {
            if (Time.timeScale == 0f) return;
            var c = Get(__instance); if (c == null) return;
            try
            {
                var k = c.Fitted;
                float dt = Time.deltaTime, max = Mathf.Max(1f, __instance.maxRpm);
                float target = k != null && k.Kind == Kind.Turbo && __instance.running ? Mathf.Clamp01(__instance.gas) * Mathf.InverseLerp(k.BoostFrom * max, k.BoostFull * max, __instance.rpm) : 0f;
                c.Boost = Mathf.MoveTowards(c.Boost, target, dt / (target > c.Boost ? 1.2f : 0.3f));
                if (k == null || !__instance.running) { c.LastFactor = 1f; return; }
                // torque: the game's final output (curve × heat × oil × modifier × clutch) times our factor
                c.LastFactor = c.TorqueFactor(k); __instance.actualOutput *= c.LastFactor; Scaled++;
                float load = Mathf.InverseLerp(max * __instance.minSuppliedFuel, max, __instance.rpm);
                __instance.temp += dt * (Mathf.Lerp(__instance.engineHeatGainMin, __instance.engineHeatGainMax, load) * (c.HeatFactor(k) - 1f)) / 60f;
                if (syncScript.IsHostOrSingle() && __instance.Fuel != null && __instance.consumedFuel > 0f)
                {
                    __instance.Fuel.F.ChangeWithoutMix(-__instance.consumedFuel * (c.FuelFactor(k) - 1f));
                }
            }
            catch (Exception e) { Plugin.Fault("engine heat/fuel", e); }
        }

        // The intakes make no sound of their own: the made-up turbo whistle, blow-off and blower whine sounded bad.

        private void Update()
        {
            if (E != null && transform.parent != _in) { _in = transform.parent; if (_look != null) CutCar(); }   // fitted to a car, or taken out of it
        }

        // ------------------------------------------------------------------ looks

        [HarmonyPatch(typeof(attachablescript), nameof(attachablescript.Attach), new[] { typeof(Transform) })]
        [HarmonyPostfix]
        private static void AfterAttach(attachablescript __instance) => Refresh(__instance, __instance != null ? __instance.slot : null);

        [HarmonyPatch(typeof(attachablescript), nameof(attachablescript.Detach))]
        [HarmonyPrefix]
        private static void BeforeDetach(attachablescript __instance, out partslotscript __state) => __state = __instance != null ? __instance.slot : null;

        [HarmonyPatch(typeof(attachablescript), nameof(attachablescript.Detach))]
        [HarmonyPostfix]
        private static void AfterDetach(attachablescript __instance, partslotscript __state) => Refresh(__instance, __state);

        private static void Refresh(attachablescript a, partslotscript slot)
        {
            try
            {
                if (a == null || slot == null || a.GetComponent<CupPart>() == null) return;
                if (slot.name != Items.SlotCarb && slot.name != Items.SlotTurbo) return;
                var e = slot.GetComponentInParent<enginescript>();
                var c = Get(e); if (c != null) c.ApplyLook();
            }
            catch (Exception e) { Plugin.Fault("intake look", e); }
        }

        internal void ApplyLook()
        {
            var k = Fitted;
            if (k == _look) return;
            Restore(); _look = k;
            if (k == null) return;
            var boxes = k.Cuts.ToArray(); int key = k.Id;
            var inv = transform.worldToLocalMatrix;
            foreach (var mf in GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || !mf.sharedMesh.isReadable || mf.GetComponentInParent<CupPart>() != null || mf.transform.IsChildOf(transform) == false) continue;
                if (mf.transform.parent != null && mf.transform.parent.name.StartsWith("CupTurboKit")) continue;
                var stock = mf.sharedMesh;
                if (k.Hide.Contains(mf.name)) { if (_none == null) _none = new Mesh { name = "none" }; _stock[mf] = stock; mf.sharedMesh = _none; continue; }
                if (boxes.Length == 0) continue;
                if (!CutCache.TryGetValue((stock, key), out var cut)) CutCache[(stock, key)] = cut = Cut(stock, inv * mf.transform.localToWorldMatrix, boxes);
                if (cut == null) continue;
                _stock[mf] = stock; mf.sharedMesh = cut;
            }
            if (k.Kit.Count > 0) _kit = Models.Kit(gameObject, k);
            CutCar();
        }

        /// The car's own pieces of the stock intake (the Dacia's air cleaner and its pipe belong to its body), while this
        /// engine with this intake sits in it.
        private Transform _in; private readonly Dictionary<MeshFilter, Mesh> _stockCar = new Dictionary<MeshFilter, Mesh>();
        private void CutCar()
        {
            foreach (var kv in _stockCar) if (kv.Key != null) kv.Key.sharedMesh = kv.Value;
            _stockCar.Clear(); _in = transform.parent;
            var car = _look != null && _look.CarCuts.Count > 0 ? GetComponentInParent<carscript>() : null; if (car == null) return;
            var boxes = _look.CarCuts.ToArray(); var inv = transform.worldToLocalMatrix; var me = car.GetComponent<tosaveitemscript>();
            foreach (var mf in car.GetComponentsInChildren<MeshFilter>(true))
            {
                var stock = mf.sharedMesh; if (stock == null || !stock.isReadable || mf.name.StartsWith("CupLink") || mf.GetComponentInParent<tosaveitemscript>() != me) continue;
                if (!CutCache.TryGetValue((stock, -_look.Id), out var cut)) CutCache[(stock, -_look.Id)] = cut = Cut(stock, inv * mf.transform.localToWorldMatrix, boxes);
                if (cut != null) { _stockCar[mf] = stock; mf.sharedMesh = cut; }
            }
        }

        /// Back to the stock look.
        private void Restore()
        {
            foreach (var kv in _stock) if (kv.Key != null) kv.Key.sharedMesh = kv.Value;
            _stock.Clear(); _look = null; CutCar();
            if (_kit != null) { DestroyImmediate(_kit); _kit = null; }
        }

        /// The mesh without the stock parts that sit in the boxes (engine space), or null when none does. The game's engine
        /// is one mesh made of separate pieces (islands: the air cleaner with its snout, the carb body, the rocker cover,
        /// the block...). A piece goes whole when at least `Share` of its corners lie in a box; cutting single triangles
        /// left holes and long slivers in the rocker cover next to the carb (M1 shots, 12-20).
        internal const float Share = 0.6f;
        private static Mesh Cut(Mesh m, Matrix4x4 toEngine, Bounds[] boxes)
        {
            var v = m.vertices; var copy = Instantiate(m); bool any = false;
            // weld equal positions (split normals/uvs make seams), then join the corners of every triangle
            var weld = new int[v.Length]; var at = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < v.Length; i++)
            {
                var k = new Vector3Int(Mathf.RoundToInt(v[i].x * 1e4f), Mathf.RoundToInt(v[i].y * 1e4f), Mathf.RoundToInt(v[i].z * 1e4f));
                if (!at.TryGetValue(k, out var w)) at[k] = w = at.Count;
                weld[i] = w;
            }
            var root = new int[at.Count]; for (int i = 0; i < root.Length; i++) root[i] = i;
            int Find(int x) { while (root[x] != x) { root[x] = root[root[x]]; x = root[x]; } return x; }
            var subs = new int[m.subMeshCount][];
            for (int sub = 0; sub < subs.Length; sub++)
            {
                var tri = subs[sub] = m.GetTriangles(sub);
                for (int i = 0; i < tri.Length; i += 3)
                {
                    int r0 = Find(weld[tri[i]]);
                    root[Find(weld[tri[i + 1]])] = r0; root[Find(weld[tri[i + 2]])] = r0;
                }
            }
            // each piece's share of corners inside a box
            var corners = new Dictionary<int, int>(); var inside = new Dictionary<int, int>(); var seen = new bool[root.Length];
            for (int i = 0; i < v.Length; i++)
            {
                int w = weld[i]; if (seen[w]) continue; seen[w] = true;
                int r = Find(w); corners.TryGetValue(r, out var c); corners[r] = c + 1;
                var p = toEngine.MultiplyPoint3x4(v[i]);
                foreach (var b in boxes) if (b.Contains(p)) { inside.TryGetValue(r, out var n); inside[r] = n + 1; break; }
            }
            var drop = new HashSet<int>();
            foreach (var kv in inside) if (kv.Value >= Share * corners[kv.Key]) drop.Add(kv.Key);
            for (int sub = 0; sub < subs.Length; sub++)
            {
                var tri = subs[sub]; var keep = new List<int>(tri.Length);
                for (int i = 0; i < tri.Length; i += 3)
                {
                    if (drop.Contains(Find(weld[tri[i]]))) { any = true; continue; }
                    keep.Add(tri[i]); keep.Add(tri[i + 1]); keep.Add(tri[i + 2]);
                }
                copy.SetTriangles(keep, sub);
            }
            if (!any) { Destroy(copy); return null; }
            return copy;
        }
    }
}
