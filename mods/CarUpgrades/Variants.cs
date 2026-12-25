using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CarUpgrades
{
    internal enum VKind : byte { Block = 1, Core = 2, Tyre = 3 }

    /// M2: variants of the game's own items (plan §3.1 blocks, §3.3 radiator cores, §3.5 tyres). No new item ids: the
    /// game's engine, radiator or tyre keeps its id and carries our bytes as TLD Revamp object data (API 7). RevaMP saves
    /// them beside the world (`<save>.moddata`) and shares them in a session, so a variant is the same on every machine
    /// and survives save and load. Without the mod the bytes are ignored and the item is the game's stock one
    /// (decision 6: nothing left behind).
    /// Bytes: 'V', version 1, kind, value (0 = stock).
    [HarmonyPatch]
    internal static class Variants
    {
        const byte Magic = 0x56, Ver = 1;
        internal static readonly Dictionary<enginescript, CupVariant> Engines = new Dictionary<enginescript, CupVariant>();
        internal static long Applied;

        internal static void Init() => Revamp.DataArrived += OnData;

        static void OnData(GameObject go, byte[] d, bool building)
        {
            if (go == null || d == null || d.Length < 4 || d[0] != Magic) return;
            Apply(go, (VKind)d[2], d[3]);
        }

        /// Make `go` (a game engine, radiator or tyre) this variant, here and (where the item is run here) for everyone.
        internal static void Set(GameObject go, VKind k, byte value)
        {
            if (go == null) return;
            Revamp.SetData(go, new[] { Magic, Ver, (byte)k, value });
            Apply(go, k, value);
        }

        internal static byte Get(GameObject go, VKind k)
        {
            var v = go != null ? go.GetComponent<CupVariant>() : null;
            if (v == null) return 0;
            return k == VKind.Block ? v.Block : k == VKind.Core ? v.Core : k == VKind.Tyre ? v.Tyre : (byte)0;
        }

        static void Apply(GameObject go, VKind k, byte value)
        {
            if (value > 2) value = 0;
            if (k == VKind.Block)
            {
                var e = go.GetComponent<enginescript>(); if (e == null) return;
                var v = go.GetComponent<CupVariant>() ?? go.AddComponent<CupVariant>();
                v.Block = value;
                v.FinishBlock();
                if (v.Block == 0) Engines.Remove(e); else Engines[e] = v;
            }
            else if (k == VKind.Core)
            {
                var r = go.GetComponent<coolantTankscript>(); if (r == null) return;
                var v = go.GetComponent<CupVariant>() ?? go.AddComponent<CupVariant>();
                v.Core = value;
                v.FinishCore();
                v.BigFan(r, value == 2);
            }
            else if (k == VKind.Tyre)
            {
                if (go.GetComponent<gumiscript>() == null) return;
                var v = go.GetComponent<CupVariant>() ?? go.AddComponent<CupVariant>();
                v.Tyre = value;
                v.FinishTyre();
                v.Lugs(value == 2);
            }
            else return;
            Applied++;
        }

        /// Plan §3.3: aluminium ×1.5 cooling, ×1.3 fan; race (one big fan) ×2.0, ×1.6. The game sets these from the
        /// radiator's condition right before each cooling step (`Cool` → `ConditionRefresh`), so they are scaled there
        /// and nothing the game saves changes; wear still lowers them the game's way.
        [HarmonyPatch(typeof(coolantTankscript), nameof(coolantTankscript.ConditionRefresh))]
        [HarmonyPostfix]
        static void AfterConditionRefresh(coolantTankscript __instance)
        {
            var v = __instance.GetComponent<CupVariant>(); if (v == null || v.Core == 0) return;
            __instance.selectedValue *= v.Core == 2 ? 2.0f : 1.5f;
            __instance.selectedFanValue *= v.Core == 2 ? 1.6f : 1.3f;
        }

        internal static readonly Color Alu = new Color(0.9f, 0.92f, 0.95f), AluRace = new Color(0.95f, 0.97f, 0.99f),
            SlickGrey = new Color(0.5f, 0.5f, 0.52f), RallyRubber = new Color(0.56f, 0.56f, 0.58f);
        internal static string TyreName(byte t) => t == 2 ? "Rally (all-terrain)" : t == 1 ? "Road (slick)" : "stock";

        /// Plan §3.5: grip per wheel from its tyre type and what the wheel stands on (the game's own ground sensor per
        /// wheel, talajnezo.road): road ×1.25 on road, ×0.75 off it; rally ×0.95 on road, ×1.3 off it. The game sets the
        /// wheel's friction from the tyre every frame in WheelSize, so it is scaled right after, and nothing saved changes.
        [HarmonyPatch(typeof(wheelgraphicsscript), nameof(wheelgraphicsscript.WheelSize))]
        [HarmonyPostfix]
        static void AfterWheelSize(wheelgraphicsscript __instance)
        {
            if (__instance.W == null || __instance.car == null || __instance.slot == null) return;
            var w = Wheels.TryGetValue(__instance, out var ww) ? ww : null;
            if (w == null || Time.time >= w.Next)
            {
                if (w == null) Wheels[__instance] = w = new WheelInfo();
                w.Next = Time.time + 1f;
                var rim = __instance.slot.hasPart() ? __instance.slot.part() : null;
                var gu = rim != null ? rim.GetComponentInChildren<gumiscript>() : null;
                w.Tyre = gu != null ? gu.GetComponent<CupVariant>() : null;
                if (w.Ground == null) foreach (var t in __instance.car.GetComponentsInChildren<talajnezo>()) if (t.W == __instance.W) { w.Ground = t; break; }
            }
            if (w.Tyre == null || w.Tyre.Tyre == 0) return;
            bool road = w.Ground != null && w.Ground.road;
            float k = w.Tyre.Tyre == 1 ? (road ? 1.25f : 0.75f) : (road ? 0.95f : 1.3f);
            var f = __instance.W.forwardFriction; f.stiffness *= k; __instance.W.forwardFriction = f;
            var sd = __instance.W.sidewaysFriction; sd.stiffness *= k; __instance.W.sidewaysFriction = sd;
            if (__instance.W2 != null) { __instance.W2.forwardFriction = f; __instance.W2.sidewaysFriction = sd; }
            w.LastK = k; w.LastRoad = road;
        }

        internal sealed class WheelInfo { public float Next, LastK = 1f; public bool LastRoad; public CupVariant Tyre; public talajnezo Ground; }
        internal static readonly Dictionary<wheelgraphicsscript, WheelInfo> Wheels = new Dictionary<wheelgraphicsscript, WheelInfo>();
        internal static string CoreName(byte c) => c == 2 ? "Race" : c == 1 ? "Aluminium" : "stock";

        // decision 3: Race = bright red, Sport = blue
        internal static readonly Color RaceRed = new Color(0.78f, 0.09f, 0.07f), SportBlue = new Color(0.14f, 0.26f, 0.68f);

        internal static string BlockName(byte b) => b == 2 ? "Race" : b == 1 ? "Sport" : "stock";

        /// Plan §3.1, raised on 12-23: these parts are rare, so a full build about doubles a small car's power (air-cooled
        /// engines gain the same as the others).
        internal static void Factors(enginescript e, byte block, out float torque, out float heat, out float oil, out float fuel)
        {
            if (block == 2) { torque = 1.35f; heat = 1.55f; oil = 1.3f; fuel = 1.10f; }
            else if (block == 1) { torque = 1.15f; heat = 1.25f; oil = 1.1f; fuel = 1.05f; }
            else { torque = heat = oil = fuel = 1f; }
        }

        /// After the game's engine update, like the intakes (Engine.cs): the final output times our factor, and the extra
        /// heat, fuel and oil the same way the game adds its own (fuel and oil only where the game does it: host or solo).
        [HarmonyPatch(typeof(enginescript), "Update")]
        [HarmonyPostfix]
        static void AfterEngine(enginescript __instance)
        {
            if (Engines.Count == 0 || Time.timeScale == 0f) return;
            if (!Engines.TryGetValue(__instance, out var v) || v == null || v.Block == 0 || !__instance.running) return;
            try
            {
                Factors(__instance, v.Block, out float torque, out float heat, out float oil, out float fuel);
                __instance.actualOutput *= torque;
                float dt = Time.deltaTime, max = Mathf.Max(1f, __instance.maxRpm);
                float load = Mathf.InverseLerp(max * __instance.minSuppliedFuel, max, __instance.rpm);
                __instance.temp += dt * (Mathf.Lerp(__instance.engineHeatGainMin, __instance.engineHeatGainMax, load) * (heat - 1f)) / 60f;
                if (!syncScript.IsHostOrSingle()) return;
                if (__instance.Fuel != null && __instance.consumedFuel > 0f) __instance.Fuel.F.ChangeWithoutMix(-__instance.consumedFuel * (fuel - 1f));
                var t = __instance.T;
                if (!__instance.twostroke && t != null && __instance.rpm > 10f && t.F.GetAmount() > 0f)
                    t.F.ChangeWithoutMix(-mainscript.s.defOilConsumption * __instance.OilConsumptionModifier * Mathf.InverseLerp(0f, __instance.maxRpm, __instance.rpm) * dt * (oil - 1f));
            }
            catch (Exception ex) { Plugin.Fault("engine block", ex); }
        }

        /// Spawning (plan §6, decision 9): an engine the game spawns is sometimes a Sport or (rarer) a Race block.
        internal static void Rolled(tosaveitemscript item)
        {
            if (item == null || !InScope(item)) return;
            float r = UnityEngine.Random.value / Mathf.Max(0.01f, Spawning.Rate);
            if (item.GetComponent<enginescript>() != null)
            {
                if (r < 0.02f) Set(item.gameObject, VKind.Block, 2);
                else if (r < 0.07f) Set(item.gameObject, VKind.Block, 1);
            }
            else if (item.GetComponent<coolantTankscript>() != null)
            {
                if (r < 0.03f) Set(item.gameObject, VKind.Core, 2);
                else if (r < 0.10f) Set(item.gameObject, VKind.Core, 1);
            }
            else if (item.GetComponent<gumiscript>() != null)
            {
                if (r < 0.04f) Set(item.gameObject, VKind.Tyre, 2);
                else if (r < 0.08f) Set(item.gameObject, VKind.Tyre, 1);
            }
        }

        /// Decision 11: no bikes and no buses for now (their engines and radiators are prefabs named Bike…/Bus…; the
        /// 12-20 census rolled a Sport block onto a bike engine and a race core onto a bus radiator).
        internal static bool InScope(tosaveitemscript item)
        {
            string n = item.name;
            return !(n.StartsWith("Bike", StringComparison.OrdinalIgnoreCase) || n.StartsWith("Bus", StringComparison.OrdinalIgnoreCase));
        }

        internal static string Hover(GameObject hit)
        {
            var t = hit != null ? hit.GetComponentInParent<tosaveitemscript>() : null;
            var v = t != null ? t.GetComponent<CupVariant>() : null;
            if (v == null) return null;
            if (v.Tyre != 0 && t.GetComponent<gumiscript>() != null)
                return TyreName(v.Tyre) + " tyre  ·  " + (v.Tyre == 2 ? "+30 % grip off-road, a little less on the road" : "+25 % grip on the road, much less off it");
            if (v.Core != 0 && t.GetComponent<coolantTankscript>() != null)
                return CoreName(v.Core) + " radiator  ·  " + (v.Core == 2 ? "about twice the cooling, one big electric fan" : "about 1.5× the cooling, stronger fan");
            if (v.Block == 0) return null;
            var e = t.GetComponent<enginescript>(); if (e == null) return null;
            Factors(e, v.Block, out float torque, out _, out _, out _);
            return BlockName(v.Block) + " engine block  ·  +" + Mathf.RoundToInt((torque - 1f) * 100f) + " % torque, runs hotter, uses more oil";
        }
    }

    /// Our variant on one of the game's items, and the finish it paints (instanced materials, restored for stock).
    public sealed class CupVariant : MonoBehaviour
    {
        internal byte Block, Core, Tyre;
        private GameObject _lugs;

        /// The rally tyre's look: two staggered rows of rubber lugs round the tread (the M0 picture), on the tyre's mesh.
        internal void Lugs(bool on)
        {
            if (!on) { if (_lugs != null) Destroy(_lugs); _lugs = null; return; }
            if (_lugs != null) return;
            var r0 = GetComponentInChildren<Renderer>(); var mf = r0 ? r0.GetComponent<MeshFilter>() : null;
            var lb = mf && mf.sharedMesh ? mf.sharedMesh.bounds : new Bounds(Vector3.zero, new Vector3(0.17f, 0.6f, 0.6f));
            var host = mf ? mf.transform : transform;
            _lugs = Models.Lugs(gameObject, lb);
            _lugs.transform.SetParent(host, false); _lugs.transform.localPosition = lb.center;
        }
        private readonly List<Renderer> _rends = new List<Renderer>();

        /// The item's own renderers: not the parts fitted to it (their own items) and not our intake kits.
        private void Collect()
        {
            _rends.Clear();
            var me = GetComponent<tosaveitemscript>();
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer) continue;
                if (r.GetComponentInParent<tosaveitemscript>() != me) continue;
                // not our kits, and not the engine's own things you use (the oil filler cap, a dipstick): they keep their colour
                bool ours = false;
                for (var p = r.transform; p != null && p != transform; p = p.parent)
                    if (p.name.StartsWith("Cup") || p.GetComponent<usablescript>() != null || p.GetComponent<tankscript>() != null) { ours = true; break; }
                if (!ours) _rends.Add(r);
            }
        }

        /// One big race-core fan centred on the core, sized to cover most of it. A radiator with a stock fan of its own
        /// has that fan hidden while the race core is on, so there is still only one fan visible; stock/aluminium
        /// restores it.
        private readonly List<GameObject> _fans = new List<GameObject>();
        private readonly List<KeyValuePair<Renderer, bool>> _hiddenFan = new List<KeyValuePair<Renderer, bool>>();
        private Transform _fan;
        private int _side; private Vector3 _centre, _normal, _long; private float _halfThick, _r;
        private enginescript _eng;

        internal void BigFan(coolantTankscript r, bool on)
        {
            if (!on)
            {
                foreach (var x in _fans) if (x != null) Destroy(x);
                _fans.Clear();
                foreach (var h in _hiddenFan) if (h.Key != null) h.Key.enabled = h.Value;
                _hiddenFan.Clear(); _fan = null; _side = 0; _eng = null;
                return;
            }
            if (_fans.Count > 0) return;
            var stockFan = r.Fan;
            // the core's shape in its own space: thinnest axis = the way air goes through, longest = across
            Collect();
            var b = new Bounds(); bool any = false;
            foreach (var rr in _rends)
            {
                if (rr == null || (stockFan != null && rr.transform.IsChildOf(stockFan))) continue;
                var mf = rr.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue;
                var mb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var p = transform.InverseTransformPoint(rr.transform.TransformPoint(mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1))));
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
                }
            }
            if (!any) return;
            var e = b.extents; int thin = e.x <= e.y && e.x <= e.z ? 0 : e.y <= e.z ? 1 : 2; int lng = e.x >= e.y && e.x >= e.z ? 0 : e.y >= e.z ? 1 : 2;
            if (lng == thin) lng = (thin + 1) % 3;
            int mid = 3 - thin - lng;
            _centre = b.center; _normal = Vector3.zero; _normal[thin] = 1f; _long = Vector3.zero; _long[lng] = 1f; _halfThick = e[thin];
            _r = Mathf.Max(0.04f, Mathf.Min(e[mid], e[lng]) * 0.9f);
            if (stockFan != null)
            {
                _fan = stockFan;
                foreach (var rr in _fan.GetComponentsInChildren<Renderer>(true))
                {
                    _hiddenFan.Add(new KeyValuePair<Renderer, bool>(rr, rr.enabled));
                    rr.enabled = false;
                }
            }
            var f = Models.ElectricFan(gameObject, _r); f.transform.SetParent(transform, false); _fans.Add(f);
            _side = 0; PlaceFans();
        }

        /// The engine side: toward the car's middle when the radiator sits in a car, else the stock fan's side if it has
        /// one, else +normal.
        private void PlaceFans()
        {
            int side = _side == 0 ? 1 : _side;
            var car = GetComponentInParent<carscript>();
            if (car != null)
            {
                var toMid = transform.InverseTransformPoint(car.transform.position) - _centre;
                side = Vector3.Dot(toMid, _normal) >= 0f ? 1 : -1;
                _eng = car.Engine;
            }
            else if (_fan != null)
            {
                var toFan = transform.InverseTransformPoint(_fan.position) - _centre;
                side = Vector3.Dot(toFan, _normal) >= 0f ? 1 : -1;
            }
            if (side == _side) return;
            _side = side;
            for (int i = 0; i < _fans.Count; i++)
            {
                var t = _fans[i].transform;
                t.localPosition = _centre + _normal * side * (_halfThick + 0.006f);
                t.localRotation = Quaternion.FromToRotation(Vector3.up, _normal * side);
            }
        }

        private float _placeAt;
        private void LateUpdate()
        {
            if (_fans.Count == 0) return;
            if (Time.time >= _placeAt) { _placeAt = Time.time + 1f; PlaceFans(); }
            if (_eng != null && _eng.running)
                foreach (var f in _fans) { var bl = f != null ? f.transform.Find("blades") : null; if (bl != null) bl.Rotate(0f, 1500f * Time.deltaTime, 0f, Space.Self); }
        }

        private struct Orig
        {
            public Color C; public Texture T, Bump, MetGloss, Occ;
            public float Metal, Gloss, BumpScale; public string[] Kw;
        }
        private readonly Dictionary<Material, Orig> _was = new Dictionary<Material, Orig>();
        private enum Finish { Stock, Paint, BareMetal, Slick, Rally }

        internal void FinishBlock() => FinishAll(Block == 0 ? Finish.Stock : Finish.Paint, Block == 2 ? Variants.RaceRed : Block == 1 ? Variants.SportBlue : (Color?)null);
        internal void FinishCore() => FinishAll(Core == 0 ? Finish.Stock : Finish.BareMetal, Core == 0 ? (Color?)null : Core == 2 ? Variants.AluRace : Variants.Alu);
        internal void FinishTyre() => FinishAll(Tyre == 0 ? Finish.Stock : Tyre == 1 ? Finish.Slick : Finish.Rally,
            Tyre == 0 ? (Color?)null : Tyre == 1 ? Variants.SlickGrey : Variants.RallyRubber);

        /// Tints the item's own materials, keeping the game's textures and maps on (the block's Sport blue / Race red,
        /// the radiator cores' bare silver, dark slick/rally rubber); stock restores every property exactly. A part with
        /// a colour of its own (the yellow oil filler cap, a radiator cap) is left alone.
        private void FinishAll(Finish f, Color? c)
        {
            if (f == Finish.Stock && _was.Count == 0) return;
            Collect();
            Texture smoothNormal = f == Finish.Slick ? GameMaterials.SmoothRubberNormal() : null;
            foreach (var r in _rends)
            {
                var mats = r.materials;
                foreach (var m in mats)
                {
                    if (m == null || !m.HasProperty("_Color")) continue;
                    if (!_was.ContainsKey(m))
                        _was[m] = new Orig
                        {
                            C = m.color,
                            T = m.HasProperty("_MainTex") ? m.mainTexture : null,
                            Bump = m.HasProperty("_BumpMap") ? m.GetTexture("_BumpMap") : null,
                            MetGloss = m.HasProperty("_MetallicGlossMap") ? m.GetTexture("_MetallicGlossMap") : null,
                            Occ = m.HasProperty("_OcclusionMap") ? m.GetTexture("_OcclusionMap") : null,
                            Metal = m.HasProperty("_Metallic") ? m.GetFloat("_Metallic") : 0f,
                            Gloss = m.HasProperty("_Glossiness") ? m.GetFloat("_Glossiness") : 0f,
                            BumpScale = m.HasProperty("_BumpScale") ? m.GetFloat("_BumpScale") : 1f,
                            Kw = m.shaderKeywords != null ? (string[])m.shaderKeywords.Clone() : new string[0]
                        };
                    var o = _was[m];
                    Color.RGBToHSV(o.C, out _, out float sat, out float val);
                    bool own = sat > 0.45f && val > 0.25f;
                    if (f == Finish.Stock || own)
                    {
                        m.color = o.C;
                        if (m.HasProperty("_MainTex")) m.mainTexture = o.T;
                        if (m.HasProperty("_BumpMap")) m.SetTexture("_BumpMap", o.Bump);
                        if (m.HasProperty("_MetallicGlossMap")) m.SetTexture("_MetallicGlossMap", o.MetGloss);
                        if (m.HasProperty("_OcclusionMap")) m.SetTexture("_OcclusionMap", o.Occ);
                        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", o.Metal);
                        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", o.Gloss);
                        if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", o.BumpScale);
                        m.shaderKeywords = (string[])o.Kw.Clone();
                        continue;
                    }
                    switch (f)
                    {
                        case Finish.Paint:
                            // the game's own paint over its material: change the colour, keep the maps and their response
                            m.color = c.Value;
                            break;
                        case Finish.BareMetal:
                            // bare-metal silver over the radiator's real texture and maps
                            m.color = c.Value;
                            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.85f);
                            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.6f);
                            break;
                        case Finish.Slick:
                            // dark rubber with the game's rubber albedo/AO kept; the tread normal goes, the game's smooth
                            // rubber normal takes its place
                            m.color = c.Value;
                            if (m.HasProperty("_BumpMap"))
                            {
                                if (smoothNormal != null) { m.SetTexture("_BumpMap", smoothNormal); m.EnableKeyword("_NORMALMAP"); }
                                else { m.SetTexture("_BumpMap", null); m.DisableKeyword("_NORMALMAP"); }
                            }
                            if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", 0.7f);
                            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
                            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.35f);
                            break;
                        case Finish.Rally:
                            // dark rubber with the tyre's own albedo, tread normal and AO kept (the lugs use the same rubber)
                            m.color = c.Value;
                            break;
                    }
                }
                r.materials = mats;
            }
        }
    }
}
