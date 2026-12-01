using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace CarEditor
{
    /// An engine's numbers the editor changes, kept on the engine part: an engine taken out and put into another car keeps
    /// its tune. What each does in the game (enginescript.Update; measured in a driving test, Diag dyno):
    ///  - Max torque: the engine's torque is its torque curve at the current RPM, times `modifier` (1 on stock engines;
    ///    maxNm only caps the starter and scales engine braking). The row scales the whole curve (`modifier`) and shows the
    ///    curve's peak in Nm.
    ///  - Max RPM: the RPM the engine revs to at full throttle. The torque curve is stretched with it (a copy of the stock
    ///    curve, keys moved by new/stock), so the engine pulls to the new limit instead of running out of curve.
    ///  - Fuel use: the game burns fuel by RPM and throttle, not by `consumptionM` (that one only enters a fuel check); the
    ///    row is a multiplier on what the game burnt each frame (EngineFuelUse).
    ///  - Idle RPM, rev speed, engine braking, oil use, heat gain, cooling, start chance, never overheats: the game's own
    ///    values, read every frame.
    internal static class EngineTune
    {
        internal enum Kind { Plain, Bool, Torque, MaxRpm, FuelUse }

        internal sealed class Field
        {
            public string Name, Label; public Kind Kind; public bool Rpm; public FieldInfo FI;
            public bool Bool => Kind == Kind.Bool;
        }

        internal static readonly Field[] Fields =
        {
            F("modifier", "Max torque", Kind.Torque),
            F("maxRpm", "Max RPM", Kind.MaxRpm, rpm: true),
            F("alapRpm", "Idle RPM", Kind.Plain, rpm: true),
            F("rpmChangeModifier", "Rev speed", Kind.Plain),
            F("motorBrakeModifier", "Engine braking", Kind.Plain),
            F("fuelUse", "Fuel use", Kind.FuelUse),
            F("OilConsumptionModifier", "Oil use", Kind.Plain),
            F("engineHeatGainMin", "Heat gain (light load)", Kind.Plain),
            F("engineHeatGainMax", "Heat gain (full load)", Kind.Plain),
            F("engineHeatLoss", "Cooling", Kind.Plain),
            F("startChance", "Start chance", Kind.Plain),
            F("noOverHeat", "Never overheats", Kind.Bool),
        };

        private static Field F(string name, string label, Kind kind, bool rpm = false)
        {
            var fi = kind == Kind.FuelUse ? null : typeof(enginescript).GetField(name, BindingFlags.Public | BindingFlags.Instance);
            return new Field { Name = name, Label = label, Kind = kind, Rpm = rpm, FI = fi };
        }

        internal static Field Of(Kind k) { foreach (var f in Fields) if (f.Kind == k) return f; return null; }

        internal static bool Usable(Field f) => f.Kind == Kind.FuelUse || f.FI != null;

        private static readonly Dictionary<enginescript, float> FuelUses = new Dictionary<enginescript, float>();
        /// The fuel use multiplier of an engine (1 = stock).
        internal static float FuelUse(enginescript e) => e != null && FuelUses.TryGetValue(e, out var m) ? m : 1f;

        internal static float Get(enginescript e, Field f)
        {
            if (f.Kind == Kind.FuelUse) return FuelUse(e);
            if (f.FI == null) return 0f;
            return f.Bool ? ((bool)f.FI.GetValue(e) ? 1f : 0f) : (float)f.FI.GetValue(e);
        }

        private static void SetRaw(enginescript e, Field f, float v)
        {
            if (f.Kind == Kind.FuelUse) { if (Math.Abs(v - 1f) < 1e-5f) FuelUses.Remove(e); else FuelUses[e] = v; return; }
            if (f.FI == null) return;
            if (f.Bool) f.FI.SetValue(e, v >= 0.5f); else f.FI.SetValue(e, v);
            if (f.Kind == Kind.MaxRpm) StretchCurve(e, v);
        }

        // ------------------------------------------------------------------ the torque curve

        private static readonly Dictionary<enginescript, Keyframe[]> StockCurves = new Dictionary<enginescript, Keyframe[]>();

        private static Keyframe[] StockCurve(enginescript e)
        {
            if (StockCurves.TryGetValue(e, out var k)) return k;
            k = e.torqueCurve != null ? e.torqueCurve.keys : new Keyframe[0];
            StockCurves[e] = k;
            return k;
        }

        /// The stock curve stretched to a max RPM: every key's RPM times new/stock (its torque kept).
        private static void StretchCurve(enginescript e, float maxRpm)
        {
            var keys = StockCurve(e);
            if (keys.Length == 0 || e.torqueCurve == null) return;
            float stock = Stock(e, Of(Kind.MaxRpm));
            float k = stock > 1f ? maxRpm / stock : 1f;
            var moved = new Keyframe[keys.Length];
            for (int i = 0; i < keys.Length; i++)
                moved[i] = new Keyframe(keys[i].time * k, keys[i].value, keys[i].inTangent / k, keys[i].outTangent / k);
            e.torqueCurve = new AnimationCurve(moved) { preWrapMode = e.torqueCurve.preWrapMode, postWrapMode = e.torqueCurve.postWrapMode };
        }

        /// The torque curve's peak on the stock engine, in Nm: Max torque shows `modifier` times this.
        internal static float PeakNm(enginescript e)
        {
            float m = 0f;
            foreach (var k in StockCurve(e)) m = Mathf.Max(m, k.value);
            return m > 0f ? m : 1f;
        }

        // ------------------------------------------------------------------ stock

        private static readonly Dictionary<int, Dictionary<string, float>> StockById = new Dictionary<int, Dictionary<string, float>>();
        private static readonly Dictionary<enginescript, Dictionary<string, float>> StockSeen = new Dictionary<enginescript, Dictionary<string, float>>();

        /// The engine's stock numbers: its prefab's, else what this engine had when first seen here.
        internal static float Stock(enginescript e, Field f)
        {
            if (f.Kind == Kind.FuelUse) return 1f;
            var ts = e.GetComponentInParent<tosaveitemscript>();
            Dictionary<string, float> d = null;
            if (ts != null && !StockById.TryGetValue(ts.id, out d))
            {
                var prefab = itemdatabase.s != null ? itemdatabase.s.Item(ts.id) : null;
                var pe = prefab != null ? prefab.GetComponentInChildren<enginescript>(true) : null;
                d = pe != null ? Snapshot(pe) : null;
                StockById[ts.id] = d;
            }
            if (d == null && !StockSeen.TryGetValue(e, out d)) StockSeen[e] = d = Snapshot(e);
            return d.TryGetValue(f.Name, out var v) ? v : Get(e, f);
        }

        private static Dictionary<string, float> Snapshot(enginescript e)
        {
            var d = new Dictionary<string, float>();
            foreach (var f in Fields) if (f.FI != null) d[f.Name] = f.Bool ? ((bool)f.FI.GetValue(e) ? 1f : 0f) : (float)f.FI.GetValue(e);
            return d;
        }

        /// The spec onto the engine: its values, stock for the rest.
        internal static void Apply(enginescript e, EngineSpec spec)
        {
            StockCurve(e);   // the curve as built, before any stretch
            foreach (var f in Fields)
            {
                if (!Usable(f)) continue;
                float stock = Stock(e, f);   // read before the first change
                SetRaw(e, f, spec.Values.TryGetValue(f.Name, out var v) ? v : stock);
            }
        }

        /// The panel: one value (null = back to stock).
        internal static void Set(enginescript e, Field f, float? v)
        {
            StockCurve(e);
            var spec = Data.Engine(e);
            float stock = Stock(e, f);
            if (v == null || Math.Abs(v.Value - stock) < 1e-5f) spec.Values.Remove(f.Name); else spec.Values[f.Name] = v.Value;
            SetRaw(e, f, v ?? stock);
            Data.EngineChanged(e);
        }
    }

    /// Fuel use: the game burns `consumedFuel` from the tank each frame (enginescript.Update, on the machine that runs the
    /// car); a tuned engine burns that times its multiplier: the rest taken (or given back) here, the same way.
    [HarmonyLib.HarmonyPatch(typeof(enginescript), "Update")]
    internal static class EngineFuelUse
    {
        private static void Postfix(enginescript __instance)
        {
            float m = EngineTune.FuelUse(__instance);
            if (Math.Abs(m - 1f) < 1e-5f || !__instance.running || __instance.Fuel == null || Time.timeScale == 0f) return;
            if (!syncScript.IsHostOrSingle() || !Revamp.Simulated(__instance.gameObject)) return;
            __instance.Fuel.F.ChangeWithoutMix(-__instance.consumedFuel * (m - 1f));
            __instance.Fuel.Upd();
        }
    }

    /// The car's own numbers the editor changes besides its tuning: steering angle, brake power, handbrake (NaN = stock).
    internal static class CarStats
    {
        internal enum Stat { Steer, Brake, HandBrake }

        private static readonly Dictionary<int, carscript> Prefabs = new Dictionary<int, carscript>();
        private static readonly Dictionary<carscript, float[]> Seen = new Dictionary<carscript, float[]>();

        internal static carscript Prefab(carscript car)
        {
            var ts = Axles.Ts(car);
            if (ts == null) return null;
            if (!Prefabs.TryGetValue(ts.id, out var p))
            {
                var go = itemdatabase.s != null ? itemdatabase.s.Item(ts.id) : null;
                p = go != null ? go.GetComponent<carscript>() : null;
                Prefabs[ts.id] = p;
            }
            return p;
        }

        internal static float Get(carscript c, Stat s) => s == Stat.Steer ? c.steerAngle : s == Stat.Brake ? c.brakePower : c.maxHandBrake;
        private static void SetRaw(carscript c, Stat s, float v) { if (s == Stat.Steer) c.steerAngle = v; else if (s == Stat.Brake) c.brakePower = v; else c.maxHandBrake = v; }

        internal static float Stock(carscript c, Stat s)
        {
            var p = Prefab(c);
            if (p != null) return Get(p, s);
            if (!Seen.TryGetValue(c, out var v)) Seen[c] = v = new[] { c.steerAngle, c.brakePower, c.maxHandBrake };
            return v[(int)s];
        }

        private static float SpecOf(CarSpec spec, Stat s) => s == Stat.Steer ? spec.Steer : s == Stat.Brake ? spec.Brake : spec.HandBrake;

        internal static void Apply(carscript c, CarSpec spec)
        {
            foreach (Stat s in Enum.GetValues(typeof(Stat)))
            {
                float stock = Stock(c, s);
                float v = SpecOf(spec, s);
                SetRaw(c, s, float.IsNaN(v) ? stock : v);
            }
        }

        internal static void Set(carscript c, Stat s, float? v)
        {
            var spec = Data.Car(c);
            float stock = Stock(c, s);
            float nv = v == null || Math.Abs(v.Value - stock) < 1e-5f ? float.NaN : v.Value;
            if (s == Stat.Steer) spec.Steer = nv; else if (s == Stat.Brake) spec.Brake = nv; else spec.HandBrake = nv;
            SetRaw(c, s, v ?? stock);
            Data.CarChanged(c);
        }
    }
}
