using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CarEditor
{
    /// An axle the editor added: what it does, where it sits (car frame, metres), how far its suspension travels, and the
    /// stock axle whose hubs it copies.
    internal sealed class AxleSpec
    {
        public byte Roles;        // Roles.Driven | Steer | InvSteer | Brake | HandBrake
        public sbyte Template;    // the stock axle copied (0 = the front one)
        public float Z, Y, Half, Sus;
        public AxleSpec Clone() => (AxleSpec)MemberwiseClone();
    }

    internal static class Roles
    {
        public const byte Driven = 1, Steer = 2, InvSteer = 4, Brake = 8, HandBrake = 16;
        /// The axle was removed: its hub slots stay (empty, hidden) so no later slot's number changes.
        public const byte Removed = 0x80;
        public const byte All = 31;
    }

    /// The editor's data on a car: added axles and the car's own numbers it changed (NaN = stock).
    internal sealed class CarSpec
    {
        public float Steer = float.NaN, Brake = float.NaN, HandBrake = float.NaN;
        public readonly List<AxleSpec> Axles = new List<AxleSpec>();
        public bool IsEmpty => float.IsNaN(Steer) && float.IsNaN(Brake) && float.IsNaN(HandBrake) && Axles.Count == 0;
    }

    /// The editor's data on an engine: the engine's numbers it changed, by field name.
    internal sealed class EngineSpec
    {
        public readonly Dictionary<string, float> Values = new Dictionary<string, float>();
    }

    /// The data on cars and engines: read from RevaMP's object data, applied, changed by the panel, written back.
    internal static class Data
    {
        private const byte KindCar = 1, KindEngine = 2, Version = 1;
        private static readonly Dictionary<carscript, CarSpec> Cars = new Dictionary<carscript, CarSpec>();
        private static readonly Dictionary<enginescript, EngineSpec> Engines = new Dictionary<enginescript, EngineSpec>();
        /// Changed here, to be written (at most every FlushS: a slider drag is many changes).
        private static readonly Dictionary<GameObject, Func<byte[]>> Dirty = new Dictionary<GameObject, Func<byte[]>>();
        private static float _flushAt, _slotsAt;
        public static float FlushS = 0.4f;
        public static long Written, ReceivedCount;

        internal static GameObject ItemOf(Component c)
        {
            var ts = c != null ? c.GetComponentInParent<tosaveitemscript>() : null;
            return ts != null ? ts.gameObject : null;
        }

        /// The car's engine: carscript.Engine once the car has run, else the engine in its parts.
        internal static enginescript EngineOf(carscript car)
        {
            if (car == null) return null;
            if (car.Engine != null) return car.Engine;
            foreach (var e in car.GetComponentsInChildren<enginescript>(true)) if (e.GetComponentInParent<carscript>() == car) return e;
            return null;
        }

        internal static CarSpec Car(carscript car)
        {
            if (Cars.TryGetValue(car, out var s)) return s;
            s = ParseCar(Revamp.GetData(ItemOf(car))) ?? new CarSpec();
            Cars[car] = s;
            return s;
        }

        internal static EngineSpec Engine(enginescript eng)
        {
            if (Engines.TryGetValue(eng, out var s)) return s;
            s = ParseEngine(Revamp.GetData(ItemOf(eng))) ?? new EngineSpec();
            Engines[eng] = s;
            return s;
        }

        /// The panel changed the car's data (and applied it): written soon.
        internal static void CarChanged(carscript car) { var go = ItemOf(car); if (go != null) Dirty[go] = () => WriteCar(Car(car)); }
        internal static void EngineChanged(enginescript eng) { var go = ItemOf(eng); if (go != null) Dirty[go] = () => WriteEngine(Engine(eng)); }

        internal static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (Dirty.Count > 0 && now >= _flushAt) Flush();
            if (now >= _slotsAt)
            {
                _slotsAt = now + 2f;
                foreach (var c in UnityEngine.Object.FindObjectsOfType<carscript>()) Axles.SyncDrivenSlots(c);
                PruneDead();
            }
        }

        internal static void Flush()
        {
            _flushAt = Time.realtimeSinceStartup + FlushS;
            foreach (var kv in Dirty)
            {
                if (kv.Key == null) continue;
                var bytes = kv.Value();
                if (Revamp.SetData(kv.Key, bytes)) Written++;
            }
            Dirty.Clear();
        }

        private static void PruneDead()
        {
            var deadCars = new List<carscript>(); foreach (var k in Cars.Keys) if (k == null) deadCars.Add(k);
            foreach (var k in deadCars) Cars.Remove(k);
            var deadEngines = new List<enginescript>(); foreach (var k in Engines.Keys) if (k == null) deadEngines.Add(k);
            foreach (var k in deadEngines) Engines.Remove(k);
        }

        /// RevaMP: the data on an object, while the game builds it (building) or as its owner changed it.
        internal static void Received(GameObject go, byte[] data, bool building)
        {
            if (go == null) return;
            ReceivedCount++;
            byte kind = data != null && data.Length >= 2 ? data[1] : (byte)0;
            var car = go.GetComponent<carscript>();
            if (car != null && (kind == KindCar || data == null))
            {
                var spec = ParseCar(data) ?? new CarSpec();
                Cars[car] = spec;
                Axles.Apply(car, spec, building);
                CarStats.Apply(car, spec);
                return;
            }
            var eng = go.GetComponentInChildren<enginescript>(true);
            if (eng != null && (kind == KindEngine || data == null))
            {
                var spec = ParseEngine(data) ?? new EngineSpec();
                Engines[eng] = spec;
                EngineTune.Apply(eng, spec);
            }
        }

        // ------------------------------------------------------------------ bytes: u8 version, u8 kind, ...

        internal static byte[] WriteCar(CarSpec s)
        {
            if (s.IsEmpty) return null;
            var ms = new MemoryStream(); var w = new BinaryWriter(ms);
            w.Write(Version); w.Write(KindCar);
            w.Write(s.Steer); w.Write(s.Brake); w.Write(s.HandBrake);
            w.Write((byte)s.Axles.Count);
            foreach (var a in s.Axles) { w.Write(a.Roles); w.Write(a.Template); w.Write(a.Z); w.Write(a.Y); w.Write(a.Half); w.Write(a.Sus); }
            return ms.ToArray();
        }

        internal static CarSpec ParseCar(byte[] b)
        {
            if (b == null || b.Length < 2 || b[0] != Version || b[1] != KindCar) return null;
            try
            {
                var r = new BinaryReader(new MemoryStream(b, 2, b.Length - 2));
                var s = new CarSpec { Steer = r.ReadSingle(), Brake = r.ReadSingle(), HandBrake = r.ReadSingle() };
                int n = r.ReadByte();
                for (int i = 0; i < n && i < Axles.MaxAdded; i++)
                {
                    var a = new AxleSpec { Roles = r.ReadByte(), Template = r.ReadSByte(), Z = r.ReadSingle(), Y = r.ReadSingle(), Half = r.ReadSingle(), Sus = r.ReadSingle() };
                    if (!Finite(a.Z) || !Finite(a.Y) || !Finite(a.Half) || !Finite(a.Sus)) return null;
                    s.Axles.Add(a);
                }
                return s;
            }
            catch (Exception) { return null; }
        }

        internal static byte[] WriteEngine(EngineSpec s)
        {
            if (s.Values.Count == 0) return null;
            var ms = new MemoryStream(); var w = new BinaryWriter(ms);
            w.Write(Version); w.Write(KindEngine);
            w.Write((byte)s.Values.Count);
            foreach (var kv in s.Values) { w.Write(kv.Key); w.Write(kv.Value); }
            return ms.ToArray();
        }

        internal static EngineSpec ParseEngine(byte[] b)
        {
            if (b == null || b.Length < 2 || b[0] != Version || b[1] != KindEngine) return null;
            try
            {
                var r = new BinaryReader(new MemoryStream(b, 2, b.Length - 2));
                var s = new EngineSpec();
                int n = r.ReadByte();
                for (int i = 0; i < n; i++) { string k = r.ReadString(); float v = r.ReadSingle(); if (Finite(v)) s.Values[k] = v; }
                return s;
            }
            catch (Exception) { return null; }
        }

        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v) && Math.Abs(v) < 1e6f;
    }
}
