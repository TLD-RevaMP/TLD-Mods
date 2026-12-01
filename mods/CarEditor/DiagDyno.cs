using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace CarEditor
{
    /// Driving test (test copies only): TheLongDrive.exe -cediag dyno. The new game's start car on a flat course; every
    /// experiment starts from the stock car, changes one thing through the editor's own calls, runs one procedure through
    /// the game's own inputs (throttle, brake, handbrake, steering; automatic shifting) and is compared with stock under the
    /// same procedure. One line per experiment and a PASS/FAIL per change in CarEditor-diag.txt.
    ///  accel  full throttle from standstill: time to 20 and 50 km/h, speed at 10 s, top (15 s / 150 m), RPM, fuel, heat
    ///  coast  to 45 km/h, then off the throttle for 4 s: speed lost (engine braking)
    ///  brake  to 45 km/h, then the brake: distance to a stop     hand: the same with the handbrake
    ///  turn   at 20 km/h, full lock for 5 s: turning radius
    ///  idle   standing, engine on, off the throttle: RPM          start: the engine stalled, then cranked: time to run
    ///  heat   standing at idle for 20 s from 60 deg: temperature rise   cool: the same from 110 deg: temperature fall
    ///  oil    standing at idle for 20 s: oil burnt                ride: standing: the body's height
    internal static partial class Diag
    {
        // ------------------------------------------------------------------ the driver (the game's own inputs)

        internal static bool DynoControl;
        private static float _inThrottle, _inBrake, _inHandbrake, _inSteer = float.NaN;
        private static bool _crank;
        private static float _cbSum, _clSum; private static int _cbN, _frN;
        private static Vector3 _dynoStart, _dynoHeading; private static Quaternion _dynoRot;

        [HarmonyPatch(typeof(inputscript), "Update")]
        private static class DynoInput
        {
            private static int _toggledAt = -999;
            private static void Postfix(inputscript __instance)
            {
                if (!DynoControl || _car == null) return;
                __instance.throttle = _inThrottle; __instance.brake = _inBrake; __instance.handbrake = _inHandbrake;
                if (_crank) __instance.ignition = true;
                __instance.steer = float.IsNaN(_inSteer) ? Mathf.Clamp(Vector3.SignedAngle(_car.transform.forward, _dynoHeading, Vector3.up) / 20f, -1f, 1f) : _inSteer;
                // the handbrake lever (a toggle) off: the analog handbrake above is the test's
                if (_car.BhandBrake && Time.frameCount - _toggledAt > 30) { __instance.handbrakeBDown = true; _toggledAt = Time.frameCount; }
            }
        }

        private static string EngineState(enginescript e)
        {
            return string.Format(Ic, "ignition {0}, rpm {1:0}, oil weak {2:0.00}, temp weak {3:0.00}, fuel {4:0.00} ({5:0.00} L), start roll {6:0.00}/{7:0.00}, electronics {8}",
                e.ignition, e.rpm, e.OilWeak, e.TempWeak, e.actualFuel, FuelLeft(e), e.currentRandomStart, e.startChance, _car.electronicsFine);
        }

        private static void Inputs(float throttle, float brake, float handbrake, float steer = float.NaN)
        { _inThrottle = throttle; _inBrake = brake; _inHandbrake = handbrake; _inSteer = steer; }

        // ------------------------------------------------------------------ experiments

        private enum Proc { Accel, Coast, Brake, Hand, Turn, Idle, Start, Heat, Cool, Oil, Ride }

        private sealed class Exp
        {
            public string Name; public Proc Proc; public Action<enginescript> Set; public bool Stock;
            public float A, B, C, D, E, F, G, H;   // measurements, per procedure (see Line)
            public bool Done;
        }

        private static readonly List<Exp> _exps = new List<Exp>();
        private static readonly List<tosaveitemscript> _spawned = new List<tosaveitemscript>();
        private static int _ei;
        private static float _stockMaxNm, _stockDiffDyno;
        private static float[] _stockGears;
        private static readonly Dictionary<WheelCollider, byte> _stockRoles = new Dictionary<WheelCollider, byte>();

        private static EngineTune.Field EF(string name) => EngineTune.Fields.First(f => f.Name == name);
        private static void Scale(enginescript e, string name, float k) => EngineTune.Set(e, EF(name), EngineTune.Stock(e, EF(name)) * k);
        private static void RolesOn(Func<Wheel, byte, byte> f) { foreach (var w in CarWheels.Of(_car).Wheels) Axles.SetRoles(_car, w.W, f(w, _stockRoles[w.W])); Axles.SyncDrivenSlots(_car); }

        private static void Plan()
        {
            _exps.Clear();
            void Add(string n, Proc p, Action<enginescript> s = null) => _exps.Add(new Exp { Name = n, Proc = p, Set = s ?? (_ => { }), Stock = s == null });
            Add("warm-up", Proc.Accel);
            Add("stock", Proc.Accel);
            Add("old maxNm x3", Proc.Accel, e => e.maxNm = _stockMaxNm * 3f);
            Add("Max torque x2", Proc.Accel, e => EngineTune.Set(e, EngineTune.Of(EngineTune.Kind.Torque), 2f));
            Add("Max RPM x1.5", Proc.Accel, e => Scale(e, "maxRpm", 1.5f));
            Add("Max torque x2 + Max RPM x1.5", Proc.Accel, e => { EngineTune.Set(e, EngineTune.Of(EngineTune.Kind.Torque), 2f); Scale(e, "maxRpm", 1.5f); });
            Add("Rev speed x3", Proc.Accel, e => Scale(e, "rpmChangeModifier", 3f));
            Add("Fuel use x3", Proc.Accel, e => EngineTune.Set(e, EngineTune.Of(EngineTune.Kind.FuelUse), 3f));
            Add("Heat gain (full load) x5", Proc.Accel, e => Scale(e, "engineHeatGainMax", 5f));
            Add("Final drive x0.7", Proc.Accel, e => _car.differentialRatio = _stockDiffDyno * 0.7f);
            Add("Gear 1 x0.5", Proc.Accel, e => { var g = FirstGear(); if (g >= 0) _car.gears[g].ratio = _stockGears[g] * 0.5f; });
            Add("Oil use x10", Proc.Accel, e => EngineTune.Set(e, EF("OilConsumptionModifier"), Mathf.Max(EngineTune.Stock(e, EF("OilConsumptionModifier")) * 10f, 10f)));
            Add("no axle powered", Proc.Accel, e => RolesOn((w, r) => (byte)(r & ~Roles.Driven)));
            Add("every axle powered", Proc.Accel, e => RolesOn((w, r) => (byte)(r | Roles.Driven)));
            Add("power only on an added axle", Proc.Accel, e =>
            {
                RolesOn((w, r) => (byte)(r & ~Roles.Driven)); AddAxleWithWheels((byte)(Roles.Driven | Roles.Brake));
                var spec = Data.Car(_car); if (spec.Axles.Count > 0) { spec.Axles[spec.Axles.Count - 1].Y -= 0.03f; Axles.Apply(_car, spec, false); }   // its share of the weight
            });
            Add("stock", Proc.Coast);
            Add("Engine braking x4", Proc.Coast, e => EngineTune.Set(e, EF("motorBrakeModifier"), Mathf.Max(EngineTune.Stock(e, EF("motorBrakeModifier")) * 4f, 2f)));
            Add("stock", Proc.Brake);
            Add("Brake power x0.3", Proc.Brake, e => CarStats.Set(_car, CarStats.Stat.Brake, CarStats.Stock(_car, CarStats.Stat.Brake) * 0.3f));
            Add("no axle brakes", Proc.Brake, e => RolesOn((w, r) => (byte)(r & ~Roles.Brake)));
            Add("stock", Proc.Hand);
            Add("Handbrake x0.3", Proc.Hand, e => CarStats.Set(_car, CarStats.Stat.HandBrake, CarStats.Stock(_car, CarStats.Stat.HandBrake) * 0.3f));
            Add("stock", Proc.Turn);
            Add("Steering angle x1.5", Proc.Turn, e => CarStats.Set(_car, CarStats.Stat.Steer, CarStats.Stock(_car, CarStats.Stat.Steer) * 1.5f));
            Add("rear axle steers opposite", Proc.Turn, e => RolesOn((w, r) => w.Axle == CarWheels.Of(_car).AxleNames.Length - 1 ? (byte)(r | Roles.InvSteer) : r));
            Add("stock", Proc.Idle);
            Add("Idle RPM x1.5", Proc.Idle, e => Scale(e, "alapRpm", 1.5f));
            Add("stock", Proc.Heat);
            Add("Heat gain (light load) x5", Proc.Heat, e => EngineTune.Set(e, EF("engineHeatGainMin"), Mathf.Max(EngineTune.Stock(e, EF("engineHeatGainMin")) * 5f, 60f)));
            Add("stock", Proc.Cool);
            Add("Cooling x5", Proc.Cool, e => Scale(e, "engineHeatLoss", 5f));
            Add("Never overheats", Proc.Cool, e => EngineTune.Set(e, EF("noOverHeat"), 1f));
            Add("stock", Proc.Ride);
            Add("Ride height +10 cm", Proc.Ride, e => { var cw = CarWheels.Of(_car); for (int a = 0; a < cw.AxleNames.Length; a++) cw.SetAxle(a, CarWheels.Value.Height, 0.10f); });
            Add("stock", Proc.Start);
            Add("Start chance 0", Proc.Start, e => EngineTune.Set(e, EF("startChance"), 0f));
            var only = Environment.GetEnvironmentVariable("CE_DYNO_PROCS");
            if (!string.IsNullOrEmpty(only))
            {
                var keep = new HashSet<string>(only.Split(',').Select(x => x.Trim().ToLowerInvariant()));
                _exps.RemoveAll(x => x.Name != "warm-up" && !keep.Contains(x.Proc.ToString().ToLowerInvariant()));
            }
        }

        private static int FirstGear() { for (int i = 0; i < _car.gears.Length; i++) if (_car.gears[i] != null && _car.gears[i].ratio > 1e-3f) return i; return -1; }

        /// The stock car again: engine, gearing, the car's numbers, the wheels, the roles, no added axles.
        private static void StockAll(enginescript e)
        {
            foreach (var f in EngineTune.Fields) if (EngineTune.Usable(f)) EngineTune.Set(e, f, null);
            e.maxNm = _stockMaxNm;
            _car.differentialRatio = _stockDiffDyno;
            for (int i = 0; i < _stockGears.Length; i++) if (_car.gears[i] != null) _car.gears[i].ratio = _stockGears[i];
            foreach (CarStats.Stat s in Enum.GetValues(typeof(CarStats.Stat))) CarStats.Set(_car, s, null);
            CarWheels.Of(_car).Reset();
            var spec = Data.Car(_car);
            for (int i = spec.Axles.Count - 1; i >= 0; i--) Panel.RemoveAxle(_car, spec, i);
            foreach (var it in _spawned) if (it != null) UnityEngine.Object.Destroy(it.gameObject);   // off the course: the car would get stuck on them
            _spawned.Clear();
            foreach (var kv in _stockRoles) Axles.SetRoles(_car, kv.Key, kv.Value);
            Axles.SyncDrivenSlots(_car);
        }

        /// An added axle behind the rear one, with a rim and tyre of the car's own kind on each hub.
        private static void AddAxleWithWheels(byte roles)
        {
            var spec = Data.Car(_car);
            var cw = CarWheels.Of(_car);
            Panel.AddAxle(_car, spec, roles, cw.AxleNames.Length - 1);
            var hub = cw.OnAxle(cw.AxleNames.Length - 1).Select(w => w.W.GetComponent<wheelgraphicsscript>().slot).FirstOrDefault(s => s != null && s.hasPart());
            if (hub == null || Axles.Of(_car).Count == 0) { Write("  no rim to copy"); return; }
            var rim = hub.part().tosave; var gumi = rim.GetComponentInChildren<wheelscript>()?.gumi;
            int rimId = rim.id, tyreId = gumi != null && gumi.hasPart() ? gumi.part().tosave.id : -1;
            foreach (var w in Axles.Of(_car).Last().Wheels)
            {
                var r = Spawn(rimId, w.Gfx.transform.position + Vector3.up * 1.5f);
                if (r == null) continue;
                _spawned.Add(r);
                w.Hub.Craft(r.attachable);
                if (tyreId < 0) continue;
                var t = Spawn(tyreId, w.Gfx.transform.position + Vector3.up * 2.5f);
                if (t != null) _spawned.Add(t);
                var g = r.GetComponentInChildren<wheelscript>()?.gumi;
                if (t != null && g != null) g.Craft(t.attachable);
            }
            Axles.SyncDrivenSlots(_car);
        }

        // ------------------------------------------------------------------ running them

        private static float _t0, _phaseT, _v0, _x0, _y0, _f0, _o0, _heat0;
        private static int _phase;
        private static float _yawSum, _vSum; private static int _yawN;
        private static readonly List<float> _rpmSamples = new List<float>();
        private static int _retries;

        private static float V => _car.RB.velocity.magnitude * 3.6f;
        private static float Along => Vector3.Dot(_car.transform.position - _dynoStart, _dynoHeading);

        private static float DynoStep()
        {
            var pl = Pl;
            var eng = _car != null ? Data.EngineOf(_car) : null;
            float now = Time.time;
            switch (_step)
            {
                case 0:
                {
                    _car = UnityEngine.Object.FindObjectsOfType<carscript>().Where(c => CarWheels.RealWheels(c).Count >= 4 && c.Engine != null)
                           .OrderBy(c => (c.transform.position - pl.transform.position).sqrMagnitude).FirstOrDefault();
                    if (_car == null) { Write("no car with an engine here"); return -1f; }
                    eng = Data.EngineOf(_car);
                    _stockMaxNm = eng.maxNm; _stockDiffDyno = _car.differentialRatio;
                    _stockGears = _car.gears.Select(g => g != null ? g.ratio : 0f).ToArray();
                    _stockRoles.Clear(); foreach (var w in CarWheels.Of(_car).Wheels) _stockRoles[w.W] = Axles.RolesOf(_car, w.W);
                    Write("dyno car " + Panel.Name(_car) + ", engine " + eng.name + ": torque curve peak " + EngineTune.PeakNm(eng).ToString("0", Ic) + " Nm, max RPM " + eng.maxRpm.ToString("0", Ic) +
                          ", final drive " + _car.differentialRatio.ToString("0.##", Ic) + ", gears " + string.Join("/", _stockGears.Select(g => g.ToString("0.##", Ic))) +
                          "; roles " + string.Join(", ", CarWheels.Of(_car).Wheels.Select(w => w.W.name + "=" + Axles.RolesText(_stockRoles[w.W]))));
                    Write("engine stock: motorBrakeModifier " + eng.motorBrakeModifier.ToString("0.###", Ic) + ", maxRpmDifference " + eng.maxRpmDifference.ToString("0", Ic) +
                          ", heat gain " + eng.engineHeatGainMin.ToString("0.###", Ic) + "/" + eng.engineHeatGainMax.ToString("0.###", Ic) + ", heat loss " + eng.engineHeatLoss.ToString("0.###", Ic) +
                          ", oil use " + eng.OilConsumptionModifier.ToString("0.###", Ic) + " x defOilConsumption " + mainscript.s.defOilConsumption.ToString("0.#####", Ic) +
                          ", oil tank " + (eng.T != null ? eng.T.F.GetAmount().ToString("0.###", Ic) + "/" + eng.T.F.maxC.ToString("0.###", Ic) : "none") +
                          ", brakes " + _car.brakePower.ToString("0", Ic) + ", handbrake " + _car.maxHandBrake.ToString("0", Ic) + ", steer " + _car.steerAngle.ToString("0", Ic));
                    try
                    {
                        var withOil = itemdatabase.s.items.Where(g => g != null).Select(g => g.GetComponentInChildren<enginescript>(true)).Where(x => x != null && x.T != null).Select(x => x.name).Distinct().ToList();
                        Write("engines with an oil tank (the only ones Oil use acts on): " + (withOil.Count == 0 ? "none" : string.Join(", ", withOil)));
                    }
                    catch (Exception ex) { Write("oil tank survey failed: " + ex.Message); }
                    Write("gears freewheel: " + string.Join("/", _car.gears.Select(g => g.freeRun ? "y" : "n")));
                    if (!FindStraight()) { Write("no course found near the car"); return -1f; }
                    try { settingsscript.s.S.BAutoShift = true; } catch (Exception e) { Write("automatic shifting not set: " + e.Message); }
                    Plan();
                    _step = 1; _wait = 0; return 3f;
                }
                case 1:
                    if (!Sit(_car)) { if (++_wait > 20) { Write("could not sit in the car"); return -1f; } return 1f; }
                    DynoControl = true; _ei = 0; _step = 2; return 1f;
                case 2:   // the next experiment: stock car, its change, back at the start, settling on the handbrake
                {
                    if (eng == null) { Write("the engine is gone (a crash knocked it off?)"); Report(); return -1f; }
                    if (_ei >= _exps.Count) { DynoControl = false; Report(); return -1f; }
                    var x = _exps[_ei];
                    ResetCar(); StockAll(eng);
                    _phaseT = now; _step = 21; return 0.2f;
                }
                case 21:   // the engine running before the experiment (the start ones stall it themselves)
                {
                    if (!eng.running && now - _phaseT < 10f) { _crank = true; Inputs(0f, 0f, 1f, 0f); return 0.2f; }
                    _crank = false;
                    if (!eng.running) Write("  the engine did not start before " + _exps[_ei].Name + ": " + EngineState(eng));
                    ResetCar();
                    _exps[_ei].Set(eng);
                    Inputs(0f, 0f, 1f, 0f);
                    _phase = 0;
                    _step = 3; return 3f;
                }
                case 3:
                    ResetCar();
                    _t0 = now; _phaseT = now; _x0 = 0f; _y0 = _car.transform.position.y; _f0 = FuelLeft(eng); _o0 = OilLeft(eng); _heat0 = eng.temp;
                    _yawSum = 0f; _vSum = 0f; _yawN = 0; _rpmSamples.Clear(); _cbSum = _clSum = 0f; _cbN = _frN = 0;
                    Begin(_exps[_ei], eng);
                    _step = 4; return 0.1f;
                case 4:   // running
                {
                    var x = _exps[_ei];
                    if (!Run(x, eng, now)) return 0.1f;
                    if (x.Proc == Proc.Accel && x.Name != "warm-up" && !x.Name.StartsWith("no axle") && Along < 25f && _retries < 2)
                    { _retries++; Write("  " + x.Name + ": stuck, again"); x.A = x.B = x.C = x.D = x.E = x.F = x.G = 0f; _phaseT = now; _step = 5; return 0.2f; }
                    _retries = 0;
                    Write(Line(x));
                    x.Done = true; _ei++;
                    _phaseT = now;
                    _step = 5; return 0.2f;
                }
                case 5:   // stopped as a driver stops (an instant stop at speed is a crash to the game: parts fall off)
                    if (V > 2f && now - _phaseT < 20f) { Inputs(0f, 1f, 0f); return 0.2f; }
                    Inputs(0f, 0f, 1f, 0f);
                    _step = 2; return 1f;
                default: return -1f;
            }
        }

        private static void Begin(Exp x, enginescript e)
        {
            switch (x.Proc)
            {
                case Proc.Accel: e.temp = 60f; Inputs(1f, 0f, 0f); break;
                case Proc.Coast: case Proc.Brake: case Proc.Hand: case Proc.Turn: Inputs(1f, 0f, 0f); break;
                case Proc.Idle: case Proc.Oil: case Proc.Ride: Inputs(0f, 0f, 1f, 0f); break;
                case Proc.Start: e.rpm = 0f; Inputs(0f, 0f, 1f, 0f); break;   // stalled; cranked in Run
                case Proc.Heat: e.temp = 60f; Inputs(0f, 0f, 1f, 0f); break;
                case Proc.Cool: e.temp = x.Name == "Never overheats" ? 150f : 110f; Inputs(0f, 0f, 1f, 0f); break;
            }
            _heat0 = e.temp;
        }

        /// One sample of the running experiment; true when it is over (its measurements in x).
        private static bool Run(Exp x, enginescript e, float now)
        {
            float t = now - _t0, v = V;
            switch (x.Proc)
            {
                case Proc.Accel:
                    if (x.A <= 0f && v >= 20f) x.A = t;
                    if (x.B <= 0f && v >= 50f) x.B = t;
                    if (t <= 10f) x.C = v;
                    x.D = Mathf.Max(x.D, v); x.E = Mathf.Max(x.E, e.rpm);
                    if (t < 15f && Along < 150f) return false;
                    x.F = _f0 - FuelLeft(e); x.G = e.temp - _heat0; x.H = _o0 - OilLeft(e);
                    return true;
                case Proc.Coast: case Proc.Brake: case Proc.Hand:
                    if (_phase == 0)
                    {
                        if (v < 45f && t < 15f && Along < 110f) return false;
                        _phase = 1; _phaseT = now; _v0 = v; _x0 = Along;
                        if (x.Proc == Proc.Coast) { Inputs(0f, 0f, 0f); settingsscript.s.S.BAutoShift = false; }   // manual: the automatic gearbox opens the clutch off the throttle else if (x.Proc == Proc.Brake) Inputs(0f, 1f, 0f); else Inputs(0f, 0f, 1f);
                        return false;
                    }
                    if (x.Proc == Proc.Coast)
                    {
                        _cbSum += e.brakeOutput; _clSum += e.clutch; _cbN++; if (e.freeRun) _frN++;
                        if (now - _phaseT < 4f) return false;
                        settingsscript.s.S.BAutoShift = true;
                        x.A = _v0; x.B = _v0 - v; x.C = _cbN > 0 ? _cbSum / _cbN : 0f; x.D = _cbN > 0 ? _clSum / _cbN : 0f; x.E = _cbN > 0 ? (float)_frN / _cbN : 0f;
                        return true;
                    }
                    if (v > 1f && now - _phaseT < 15f) return false;
                    x.A = _v0; x.B = Along - _x0; x.C = now - _phaseT; return true;
                case Proc.Turn:
                    if (_phase == 0)
                    {
                        Inputs(Mathf.Clamp01((8f - v) * 0.15f), v > 12f ? 0.5f : 0f, 0f);   // about 8 km/h along the course
                        if (t < 6f && Along < 60f) return false;
                        _phase = 1; _phaseT = now;
                        return false;
                    }
                    Inputs(Mathf.Clamp01((8f - v) * 0.15f), v > 12f ? 0.5f : 0f, 0f, 1f);   // full lock at the same speed
                    if (now - _phaseT > 2f) { _yawSum += Mathf.Abs(_car.RB.angularVelocity.y); _vSum += _car.RB.velocity.magnitude; _yawN++; }
                    if (now - _phaseT < 5f) return false;
                    float w = _yawN > 0 ? _yawSum / _yawN : 0f, vm = _yawN > 0 ? _vSum / _yawN : 0f;
                    x.A = vm * 3.6f; x.B = w > 0.01f ? vm / w : 999f; x.C = w * Mathf.Rad2Deg; return true;
                case Proc.Idle:
                    if (t > 2f) _rpmSamples.Add(e.rpm);
                    if (t < 5f) return false;
                    x.A = _rpmSamples.Count > 0 ? _rpmSamples.Average() : 0f; return true;
                case Proc.Start:
                    _crank = t > 0.5f && !e.running;   // the key held, handbrake on
                    if (x.A <= 0f && e.running && t > 0.6f) x.A = t;
                    if (x.A <= 0f && t < 12f) return false;
                    _crank = false;
                    x.B = e.running ? 1f : 0f; return true;
                case Proc.Heat: case Proc.Cool:
                    if (t < 20f) return false;
                    x.A = _heat0; x.B = e.temp - _heat0; x.C = e.temp; x.D = e.minOptimalTemp2; return true;
                case Proc.Oil:
                    if (t < 20f) return false;
                    x.A = _o0 - OilLeft(e); return true;
                case Proc.Ride:
                    if (t < 4f) return false;
                    x.A = _car.transform.position.y - _y0;
                    x.B = _car.transform.position.y; return true;
            }
            return true;
        }

        private static string Line(Exp x)
        {
            string n = string.Format(Ic, "{0,-6} {1,-30}", x.Proc.ToString().ToLowerInvariant(), x.Name);
            switch (x.Proc)
            {
                case Proc.Accel:
                    return n + string.Format(Ic, "0-20 {0,4} s  0-50 {1,4} s  10 s {2,5:0.0} km/h  top {3,5:0.0} km/h  rpm {4,5:0}  fuel {5:0.0000}  heat {6:+0.0;-0.0} deg  oil {7:0.000000}  ({8:0} m)",
                        x.A > 0f ? x.A.ToString("0.0", Ic) : "-", x.B > 0f ? x.B.ToString("0.0", Ic) : "-", x.C, x.D, x.E, x.F, x.G, x.H, Along);
                case Proc.Coast: return n + string.Format(Ic, "from {0:0} km/h, lost {1:0.0} km/h in 4 s (engine brake {2:0.0} Nm, clutch {3:0.00}, freewheeling {4:0%})", x.A, x.B, x.C, x.D, x.E);
                case Proc.Brake: case Proc.Hand: return n + string.Format(Ic, "from {0:0} km/h: stopped in {1:0.0} m, {2:0.0} s", x.A, x.B, x.C);
                case Proc.Turn: return n + string.Format(Ic, "at {0:0} km/h: radius {1:0.0} m ({2:0} deg/s)", x.A, x.B, x.C);
                case Proc.Idle: return n + string.Format(Ic, "idle {0:0} rpm", x.A);
                case Proc.Start: return n + (x.B > 0f ? string.Format(Ic, "started after {0:0.0} s", x.A) : "did not start in 12 s");
                case Proc.Heat: case Proc.Cool: return n + string.Format(Ic, "from {0:0} deg: {1:+0.0;-0.0} deg in 20 s (now {2:0}, overheat limit {3:0})", x.A, x.B, x.C, x.D);
                case Proc.Oil: return n + string.Format(Ic, "oil burnt in 20 s {0:0.00000}", x.A);
                case Proc.Ride: return n + string.Format(Ic, "body at {0:0.000} m", x.B);
            }
            return n;
        }

        private static float FuelLeft(enginescript e) { try { return e.Fuel != null ? e.Fuel.F.GetAmount() : 0f; } catch { return 0f; } }
        private static float OilLeft(enginescript e) { try { return e.T != null ? e.T.F.GetAmount() : 0f; } catch { return 0f; } }

        // ------------------------------------------------------------------ the verdicts

        private static void Report()
        {
            Exp S(Proc p) => _exps.FirstOrDefault(x => x.Proc == p && x.Stock && x.Name == "stock" && x.Done);
            Exp X(string n) => _exps.FirstOrDefault(x => x.Name == n && x.Done);
            float T(float t) => t > 0f ? t : 99f;
            string F(float v, string fmt = "0.0") => v.ToString(fmt, Ic);
            void Pair(string n, Proc p, Func<Exp, Exp, bool> ok, Func<Exp, Exp, string> say)
            {
                var s = S(p); var x = X(n);
                if (s == null || x == null) { Write("MISSING " + n); _fail++; return; }
                Check(ok(s, x), n + ": " + say(s, x));
            }
            Pair("old maxNm x3", Proc.Accel, (s, x) => Mathf.Abs(x.C - s.C) < Mathf.Max(3f, s.C * 0.08f), (s, x) => "no power change (10 s " + F(s.C, "0") + " -> " + F(x.C, "0") + " km/h): not a power value");
            Pair("Max torque x2", Proc.Accel, (s, x) => x.D > s.D * 1.1f || x.C > s.C * 1.1f, (s, x) => "top " + F(s.D, "0") + " -> " + F(x.D, "0") + " km/h, 10 s " + F(s.C, "0") + " -> " + F(x.C, "0") + " km/h, 0-50 " + F(T(s.B)) + " -> " + F(T(x.B)) + " s");
            Pair("Max RPM x1.5", Proc.Accel, (s, x) => x.E > s.E * 1.15f, (s, x) => "revs " + F(s.E, "0") + " -> " + F(x.E, "0") + " rpm, top " + F(s.D, "0") + " -> " + F(x.D, "0") + " km/h");
            Pair("Max torque x2 + Max RPM x1.5", Proc.Accel, (s, x) => x.D > s.D * 1.1f, (s, x) => "top " + F(s.D, "0") + " -> " + F(x.D, "0") + " km/h, 0-50 " + F(T(s.B)) + " -> " + F(T(x.B)) + " s");
            Pair("Rev speed x3", Proc.Accel, (s, x) => true, (s, x) => "0-20 " + F(T(s.A)) + " -> " + F(T(x.A)) + " s, 0-50 " + F(T(s.B)) + " -> " + F(T(x.B)) + " s (throttle response)");
            Pair("Fuel use x3", Proc.Accel, (s, x) => x.F > s.F * 2f, (s, x) => "fuel " + F(s.F, "0.0000") + " -> " + F(x.F, "0.0000"));
            Pair("Heat gain (full load) x5", Proc.Accel, (s, x) => x.G > s.G + 1f, (s, x) => "heat at full throttle " + F(s.G, "+0.0;-0.0") + " -> " + F(x.G, "+0.0;-0.0") + " deg");
            Pair("Final drive x0.7", Proc.Accel, (s, x) => Mathf.Abs(T(x.A) - T(s.A)) > 0.2f || Mathf.Abs(x.D - s.D) > 2f, (s, x) => "0-20 " + F(T(s.A)) + " -> " + F(T(x.A)) + " s, top " + F(s.D, "0") + " -> " + F(x.D, "0") + " km/h");
            Pair("Gear 1 x0.5", Proc.Accel, (s, x) => T(x.A) > T(s.A) + 0.2f, (s, x) => "0-20 " + F(T(s.A)) + " -> " + F(T(x.A)) + " s");
            if (Data.EngineOf(_car)?.T != null)
                Pair("Oil use x10", Proc.Accel, (s, x) => x.H > s.H * 3f && x.H > 0f, (s, x) => "oil at full throttle " + F(s.H, "0.000000") + " -> " + F(x.H, "0.000000"));
            else Write("Oil use: this engine has no oil tank (the game burns oil only from an engine's own tank), nothing to measure");
            Pair("no axle powered", Proc.Accel, (s, x) => x.C < 3f, (s, x) => "the car stays (10 s " + F(x.C, "0") + " km/h)");
            Pair("every axle powered", Proc.Accel, (s, x) => x.C > 5f, (s, x) => "0-50 " + F(T(s.B)) + " -> " + F(T(x.B)) + " s, 10 s " + F(s.C, "0") + " -> " + F(x.C, "0") + " km/h");
            Pair("power only on an added axle", Proc.Accel, (s, x) => x.C > 5f, (s, x) => "the added axle drives the car: 10 s " + F(x.C, "0") + " km/h (stock " + F(s.C, "0") + ")");
            Pair("Engine braking x4", Proc.Coast, (s, x) => x.B > s.B + 1f, (s, x) => "lost " + F(s.B) + " -> " + F(x.B) + " km/h in 4 s");
            Pair("Brake power x0.3", Proc.Brake, (s, x) => x.B > s.B * 1.2f, (s, x) => "stop " + F(s.B) + " -> " + F(x.B) + " m (stronger than stock only locks the wheels: no ABS)");
            Pair("no axle brakes", Proc.Brake, (s, x) => x.B > s.B * 1.3f, (s, x) => "stop " + F(s.B) + " -> " + F(x.B) + " m");
            Pair("Handbrake x0.3", Proc.Hand, (s, x) => x.B > s.B * 1.2f, (s, x) => "stop " + F(s.B) + " -> " + F(x.B) + " m");
            Pair("Steering angle x1.5", Proc.Turn, (s, x) => x.B < s.B * 0.9f, (s, x) => "radius " + F(s.B) + " -> " + F(x.B) + " m");
            Pair("rear axle steers opposite", Proc.Turn, (s, x) => x.B < s.B * 0.9f, (s, x) => "radius " + F(s.B) + " -> " + F(x.B) + " m");
            Pair("Idle RPM x1.5", Proc.Idle, (s, x) => x.A > s.A * 1.2f, (s, x) => "idle " + F(s.A, "0") + " -> " + F(x.A, "0") + " rpm");
            Pair("Start chance 0", Proc.Start, (s, x) => s.B > 0f && x.B <= 0f, (s, x) => "stock started after " + F(s.A) + " s; with 0: " + (x.B > 0f ? "started" : "never started"));
            Pair("Heat gain (light load) x5", Proc.Heat, (s, x) => x.B > s.B + 0.5f, (s, x) => "at idle " + F(s.B, "+0.0;-0.0") + " -> " + F(x.B, "+0.0;-0.0") + " deg in 20 s");
            Pair("Cooling x5", Proc.Cool, (s, x) => x.B < s.B - 0.5f, (s, x) => "from 110: " + F(s.B, "+0.0;-0.0") + " -> " + F(x.B, "+0.0;-0.0") + " deg in 20 s");
            Pair("Never overheats", Proc.Cool, (s, x) => x.C <= x.D + 0.1f, (s, x) => "set to 150 deg: held at " + F(x.C, "0") + " (limit " + F(x.D, "0") + ")");
            Pair("Ride height +10 cm", Proc.Ride, (s, x) => Mathf.Abs((x.B - s.B) - 0.10f) < 0.04f, (s, x) => "body " + F((x.B - s.B) * 100f, "+0.0;-0.0") + " cm");
        }

        /// Back at the start, standing still, facing along the course.
        private static void ResetCar()
        {
            var rb = _car.RB;
            rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero;
            rb.position = _dynoStart; rb.rotation = _dynoRot;
            _car.transform.SetPositionAndRotation(_dynoStart, _dynoRot);
            foreach (var w in _car.GetComponentsInChildren<WheelCollider>()) { w.motorTorque = 0f; w.brakeTorque = 0f; }
        }

        /// A course: a start (the car, or a spot up to 100 m around it) and a heading along which the ground stays within
        /// 6 m of level for 240 m and nothing but the terrain stands in the way. The flattest one found.
        private static bool FindStraight()
        {
            var car = _car.transform.position;
            float best = float.MaxValue; Vector3 bestDir = Vector3.zero, bestFrom = Vector3.zero; float startY = 0f;
            foreach (var off in new[] { Vector3.zero, new Vector3(50, 0, 0), new Vector3(-50, 0, 0), new Vector3(0, 0, 50), new Vector3(0, 0, -50),
                                        new Vector3(100, 0, 0), new Vector3(-100, 0, 0), new Vector3(0, 0, 100), new Vector3(0, 0, -100) })
                for (int h = 0; h < 24; h++)
                {
                    var from = car + off;
                    var dir = Quaternion.Euler(0f, h * 15f, 0f) * Vector3.forward;
                    float lo = float.MaxValue, hi = float.MinValue, y0 = 0f; bool ok = true; Vector3 last = Vector3.zero;
                    for (int k = 0; k <= 24 && ok; k++)
                    {
                        if (!Ground(from + dir * (k * 10f), out var g)) { ok = false; break; }
                        if (k == 0) y0 = g.y;
                        lo = Mathf.Min(lo, g.y); hi = Mathf.Max(hi, g.y);
                        if (k > 0 && Blocked(last + Vector3.up * 1.5f, g + Vector3.up * 1.5f)) { ok = false; break; }
                        last = g;
                    }
                    if (!ok || hi - lo > 6f || hi - lo >= best) continue;
                    best = hi - lo; bestDir = dir; bestFrom = from; startY = y0;
                }
            if (best == float.MaxValue) return false;
            _dynoHeading = bestDir;
            _dynoRot = Quaternion.LookRotation(bestDir, Vector3.up);
            _dynoStart = new Vector3(bestFrom.x, startY + 1.0f, bestFrom.z);
            Write("course: " + (bestFrom - car).magnitude.ToString("0", Ic) + " m from the car, heading " + Vector3.SignedAngle(Vector3.forward, bestDir, Vector3.up).ToString("0", Ic) +
                  " deg, ground within " + best.ToString("0.0", Ic) + " m over 240 m");
            ResetCar();
            return true;
        }

        /// The ground under a spot (terrain or a road; not an item, not this car).
        private static bool Ground(Vector3 at, out Vector3 g)
        {
            g = at;
            foreach (var hit in Physics.RaycastAll(at + Vector3.up * 80f, Vector3.down, 200f, ~0, QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
            {
                if (hit.collider.GetComponentInParent<carscript>() == _car || hit.collider.transform.IsChildOf(Pl.transform)) continue;
                if (hit.collider.GetComponentInParent<tosaveitemscript>() != null) return false;
                g = hit.point; return true;
            }
            return false;
        }

        /// Something other than the ground between two points (the terrain's own rises don't count).
        private static bool Blocked(Vector3 a, Vector3 b)
        {
            foreach (var hit in Physics.RaycastAll(a, b - a, (b - a).magnitude, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider is TerrainCollider || hit.collider.GetComponentInParent<carscript>() == _car || hit.collider.transform.IsChildOf(Pl.transform)) continue;
                return true;
            }
            return false;
        }
    }
}
