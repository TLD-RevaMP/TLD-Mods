using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CarEditor
{
    /// One wheel of a car: its collider and where the car's prefab has it (the stock values every offset is from).
    internal sealed class Wheel
    {
        public WheelCollider W;
        public Vector3 StockLocal;   // the collider's localPosition on the prefab
        public float StockSus;       // its suspensionDistance on the prefab
        public int Axle;             // 0 = the front axle
        public int Side;             // -1 left, 1 right, 0 on the middle (a bike)
        public string Label;         // "front left"
    }

    /// A car's wheels as the panel edits them. Values are offsets from stock in the car's own frame, in metres:
    ///  Out: away from the car's middle (x times the wheel's side), Up: the car up (the wheel down), Forward: towards
    ///  the car's front. Suspension travel is the collider's suspensionDistance itself.
    /// Everything is read back from the colliders each time, so what RevaMP applies from another player shows as is.
    internal sealed class CarWheels
    {
        public carscript Car;
        public readonly List<Wheel> Wheels = new List<Wheel>();
        public string[] AxleNames = new string[0];
        /// false: the prefab could not be read (a modded car not in the item database, or other wheels): stock is the car
        /// as this machine first saw it.
        public bool FromPrefab;

        private static readonly Dictionary<int, CarWheels> Cache = new Dictionary<int, CarWheels>();

        /// The car's own wheel colliders in hierarchy order, as RevaMP's tuning sync lists them: a collider under another
        /// car's script (a trailer's, a car in a bed) is not this car's.
        internal static List<WheelCollider> CollidersOf(carscript c)
        {
            var list = new List<WheelCollider>();
            foreach (var w in c.GetComponentsInChildren<WheelCollider>(true))
                if (w != null && w.GetComponentInParent<carscript>(true) == c) list.Add(w);
            return list;
        }

        /// The wheels a player sees: Car04's "PlusWheelToKeepAwake" is a hidden collider the game adds to keep the body
        /// awake (no role, no tyre); a real wheel drives, steers, brakes or has its wheel graphics.
        internal static List<WheelCollider> RealWheels(carscript c) => CollidersOf(c).Where(w => IsReal(c, w)).ToList();

        private static bool IsReal(carscript c, WheelCollider w)
        {
            if (w.name.IndexOf("KeepAwake", System.StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (Axles.IsAdded(w)) return false;   // the editor's added axles have their own tab
            bool In(List<WheelCollider> l) => l != null && l.Contains(w);
            return In(c.WHDriven) || In(c.WHSteer) || In(c.WHInvSteer) || In(c.WHBrakeOnly) || In(c.WHHandBrake) || w.GetComponent<wheelgraphicsscript>() != null;
        }

        internal static CarWheels Of(carscript car)
        {
            if (car == null) return null;
            int key = car.GetInstanceID();
            if (Cache.TryGetValue(key, out var cw) && cw.Car != null && cw.Wheels.All(w => w.W != null)) return cw;
            if (Cache.Count > 64) foreach (var k in Cache.Where(kv => kv.Value.Car == null).Select(kv => kv.Key).ToList()) Cache.Remove(k);
            cw = Build(car);
            Cache[key] = cw;
            return cw;
        }

        private static CarWheels Build(carscript car)
        {
            var cw = new CarWheels { Car = car };
            var ws = RealWheels(car);
            // stock: the prefab's colliders, matched by index and name (RevaMP's own rule)
            List<WheelCollider> stock = null; carscript prefabCar = null;
            var ts = car.GetComponent<tosaveitemscript>();
            var prefab = ts != null && itemdatabase.s != null ? itemdatabase.s.Item(ts.id) : null;
            prefabCar = prefab != null ? prefab.GetComponent<carscript>() : null;
            if (prefabCar != null)
            {
                stock = RealWheels(prefabCar);
                if (stock.Count != ws.Count || stock.Where((s, i) => s.name != ws[i].name).Any()) stock = null;
            }
            cw.FromPrefab = stock != null;
            var carFrame = new Vector3[ws.Count];
            for (int i = 0; i < ws.Count; i++)
            {
                var w = new Wheel { W = ws[i] };
                if (stock != null)
                {
                    w.StockLocal = stock[i].transform.localPosition; w.StockSus = stock[i].suspensionDistance;
                    carFrame[i] = prefabCar.transform.InverseTransformPoint(stock[i].transform.position);
                }
                else
                {
                    w.StockLocal = ws[i].transform.localPosition; w.StockSus = ws[i].suspensionDistance;
                    carFrame[i] = car.transform.InverseTransformPoint(ws[i].transform.position);
                }
                w.Side = carFrame[i].x > 0.05f ? 1 : carFrame[i].x < -0.05f ? -1 : 0;
                cw.Wheels.Add(w);
            }
            // axles: wheels within 30 cm of each other front to back, numbered from the front
            var order = Enumerable.Range(0, ws.Count).OrderByDescending(i => carFrame[i].z).ToList();
            int axle = -1; float lastZ = float.MaxValue;
            foreach (int i in order)
            {
                if (lastZ - carFrame[i].z > 0.3f) axle++;
                lastZ = carFrame[i].z;
                cw.Wheels[i].Axle = axle;
            }
            int n = axle + 1;
            cw.AxleNames = n == 1 ? new[] { "Wheels" } : n == 2 ? new[] { "Front", "Rear" }
                         : Enumerable.Range(0, n).Select(a => a == 0 ? "Front" : a == n - 1 ? "Rear" : "Middle " + a).ToArray();
            foreach (var w in cw.Wheels)
                w.Label = (cw.AxleNames[w.Axle] == "Wheels" ? "" : cw.AxleNames[w.Axle].ToLowerInvariant() + " ") + (w.Side < 0 ? "left" : w.Side > 0 ? "right" : "wheel");
            return cw;
        }

        // ------------------------------------------------------------------ reading and writing one wheel

        /// The wheel's offset from stock in the car's frame (x right, y up, z forward), metres.
        internal Vector3 Offset(Wheel w)
        {
            var parent = w.W.transform.parent;
            var local = w.W.transform.localPosition - w.StockLocal;
            return parent != null ? Car.transform.InverseTransformVector(parent.TransformVector(local)) : local;
        }

        internal void SetOffset(Wheel w, Vector3 off)
        {
            var parent = w.W.transform.parent;
            var local = parent != null ? parent.InverseTransformVector(Car.transform.TransformVector(off)) : off;
            var to = w.StockLocal + local;
            if ((w.W.transform.localPosition - to).sqrMagnitude < 1e-8f) return;
            w.W.transform.localPosition = to;
            Changed();
        }

        internal void SetTravel(Wheel w, float sus)
        {
            sus = Mathf.Clamp(sus, 0f, 3f);
            if (Mathf.Abs(w.W.suspensionDistance - sus) < 1e-4f) return;
            w.W.suspensionDistance = sus;
            Changed();
        }

        private void Changed()
        {
            if (Car.RB != null) Car.RB.WakeUp();
            Edits++;
        }

        internal static long Edits;

        // ------------------------------------------------------------------ the panel's values

        internal enum Value { Width, Height, Forward, Travel }

        /// Out (half the track change) for one wheel; Width for an axle is the whole track change (both sides).
        internal float Get(Wheel w, Value v)
        {
            var o = Offset(w);
            switch (v)
            {
                case Value.Width: return w.Side * o.x;
                case Value.Height: return -o.y;
                case Value.Forward: return o.z;
                default: return w.W.suspensionDistance;
            }
        }

        internal void Set(Wheel w, Value v, float value)
        {
            if (v == Value.Travel) { SetTravel(w, value); return; }
            var o = Offset(w);
            if (v == Value.Width) { if (w.Side == 0) return; o.x = w.Side * value; }
            else if (v == Value.Height) o.y = -value;
            else o.z = value;
            SetOffset(w, o);
        }

        internal IEnumerable<Wheel> OnAxle(int axle) => Wheels.Where(w => w.Axle == axle);

        /// The axle's value: the track change (both sides together) for Width, else the average of its wheels.
        internal float GetAxle(int axle, Value v)
        {
            var ws = OnAxle(axle).Where(w => v != Value.Width || w.Side != 0).ToList();
            if (ws.Count == 0) return 0f;
            float avg = ws.Average(w => Get(w, v));
            return v == Value.Width ? avg * 2f : avg;
        }

        internal void SetAxle(int axle, Value v, float value)
        {
            foreach (var w in OnAxle(axle)) Set(w, v, v == Value.Width ? value / 2f : value);
        }

        internal bool HasWidth(int axle) => OnAxle(axle).Any(w => w.Side != 0);

        internal void Reset(int axle = -1)
        {
            foreach (var w in Wheels)
            {
                if (axle >= 0 && w.Axle != axle) continue;
                SetOffset(w, Vector3.zero);
                SetTravel(w, w.StockSus);
            }
        }

        internal bool IsStock(int axle = -1) => Wheels.Where(w => axle < 0 || w.Axle == axle)
                                                      .All(w => Offset(w).sqrMagnitude < 1e-6f && Mathf.Abs(w.W.suspensionDistance - w.StockSus) < 1e-3f);
    }
}
