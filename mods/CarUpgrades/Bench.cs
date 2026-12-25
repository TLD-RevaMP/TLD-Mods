using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace CarUpgrades
{
    /// M0 bench through the game's own drive code (test copies only, `cup` bridge commands): the player seated in the
    /// staged car, the game's inputs driven by a postfix on inputscript.Update (as Car Editor's dyno does), and the hooks
    /// the mod itself would use: per-axle brake torque and braking grip after carscript.Throttle, diff torque moves after
    /// Throttle plus the engine's wheel rpm after Stuff, extra engine heat after enginescript.Update, an "ice" wheel.
    ///   cup findroad               a straight, level piece of road near the player: the bench course
    ///   cup place                  the staged car to the course start, at rest
    ///   cup seat                   the player into its driver seat (call until it says seated)
    ///   cup brakeset f r grip      brake torque × f on the front axle, × r on the rear; tyre grip × grip while braking
    ///   cup diffset open|lsd|locked [iceWheelName|none]
    ///   cup heatset k              engine heat gain × k (the extra on top of the game's)
    ///   cup bench brake kmh | diff secs | heat secs      then `cup result`
    [HarmonyPatch]
    public static class Bench
    {
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;
        internal static carscript Car;
        internal static bool Control; internal static float Thr, Brk, Hand; internal static bool Crank, HoldHeading = true;
        internal static Vector3 CourseStart, CourseDir; internal static bool HasCourse;
        internal static float BrakeF = 1f, BrakeR = 1f, BrakeGrip = 1f, HeatK = 1f;
        internal static string Diff = "open", Ice = "none";
        internal static string Last = "{\"state\":\"none\"}";

        private static string N(float f) => float.IsNaN(f) ? "null" : f.ToString("0.###", Ic);
        private static string Js(string s) => "\"" + (s ?? "").Replace("\"", "'") + "\"";
        private static fpscontroller Pl => mainscript.s.player;

        // ------------------------------------------------------------------ hooks

        [HarmonyPatch(typeof(inputscript), "Update")]
        [HarmonyPostfix]
        private static void Inputs(inputscript __instance)
        {
            if (!Control || Car == null) return;
            __instance.throttle = Thr; __instance.brake = Brk; __instance.handbrake = Hand;
            if (Crank) __instance.ignition = true;
            __instance.steer = HoldHeading && HasCourse ? Mathf.Clamp(Vector3.SignedAngle(Car.transform.forward, CourseDir, Vector3.up) / 20f, -1f, 1f) : 0f;
            if (Car.BhandBrake && Time.frameCount % 30 == 0) __instance.handbrakeBDown = true;
        }

        private static bool Front(carscript c, WheelCollider w) => c.transform.InverseTransformPoint(w.transform.position).z > 0f;
        private static List<WheelCollider> Real(IEnumerable<WheelCollider> l) => (l ?? new List<WheelCollider>()).Where(w => w && w.radius > 0.15f).ToList();

        [HarmonyPatch(typeof(carscript), nameof(carscript.Throttle))]
        [HarmonyPostfix]
        private static void AfterThrottle(carscript __instance)
        {
            if (__instance != Car) return;
            // brakes: the game put brakePower × pedal on each brake wheel; scale that share per axle
            if (__instance.brake > 0f && (BrakeF != 1f || BrakeR != 1f))
                foreach (var w in Real(__instance.WHBrakeOnly))
                    w.brakeTorque += __instance.brakePower * __instance.brake * ((Front(__instance, w) ? BrakeF : BrakeR) - 1f);
            if (Diff == "open") return;
            // diff: move torque from the faster to the slower wheel of each driven axle pair
            var driven = Real(__instance.WHDriven);
            foreach (var grp in driven.GroupBy(w => Front(__instance, w)))
            {
                var pair = grp.ToList(); if (pair.Count != 2) continue;
                var fast = Mathf.Abs(pair[0].rpm) >= Mathf.Abs(pair[1].rpm) ? pair[0] : pair[1]; var slow = fast == pair[0] ? pair[1] : pair[0];
                float axle = fast.motorTorque + slow.motorTorque;
                if (Mathf.Abs(axle) < 1f) continue;
                float d = Mathf.Abs(fast.rpm) - Mathf.Abs(slow.rpm);
                float maxShift = Diff == "locked" ? Mathf.Abs(axle) * 0.5f : Mathf.Abs(axle) * 0.5f * (2.5f - 1f) / (2.5f + 1f);
                float shift = Mathf.Clamp(d * (Diff == "locked" ? 20f : 5f), 0f, maxShift) * Mathf.Sign(axle);
                fast.motorTorque -= shift; slow.motorTorque += shift;
            }
        }

        [HarmonyPatch(typeof(carscript), nameof(carscript.Stuff))]
        [HarmonyPostfix]
        private static void AfterStuff(carscript __instance)
        {
            if (__instance != Car || Diff == "open") return;
            var driven = Real(__instance.WHDriven); if (driven.Count < 2) return;
            // the engine follows the slower wheel (locked) or mostly it (lsd), not a free-spinning one
            float slow = driven.OrderBy(w => Mathf.Abs(w.rpm)).First().rpm, avg = __instance.avgRpm;
            __instance.avgRpm = Diff == "locked" ? slow : slow + (avg - slow) * 0.4f;
        }

        [HarmonyPatch(typeof(wheelgraphicsscript), nameof(wheelgraphicsscript.WheelSize))]
        [HarmonyPostfix]
        private static void AfterWheelSize(wheelgraphicsscript __instance)
        {
            if (Car == null || __instance.car != Car || __instance.W == null) return;
            float k = 1f;
            if (__instance.W.name == Ice) k = 0.05f / Mathf.Max(0.05f, __instance.W.forwardFriction.stiffness);
            else if (BrakeGrip != 1f && Car.brake > 0f) k = BrakeGrip;
            if (k == 1f) return;
            var f = __instance.W.forwardFriction; f.stiffness *= k; __instance.W.forwardFriction = f;
            var s = __instance.W.sidewaysFriction; s.stiffness *= k; __instance.W.sidewaysFriction = s;
        }

        [HarmonyPatch(typeof(enginescript), "Update")]
        [HarmonyPostfix]
        private static void AfterEngine(enginescript __instance)
        {
            if (HeatK == 1f || Car == null || Car.Engine != __instance || !__instance.running || Time.timeScale == 0f) return;
            float load = Mathf.InverseLerp(__instance.maxRpm * __instance.minSuppliedFuel, __instance.maxRpm, __instance.rpm);
            __instance.temp += Time.deltaTime * (Mathf.Lerp(__instance.engineHeatGainMin, __instance.engineHeatGainMax, load) * (HeatK - 1f)) / 60f;
        }

        // ------------------------------------------------------------------ course, seat

        private static bool Ground(Vector3 at, out RaycastHit hit)
        {
            foreach (var h in Physics.RaycastAll(at + Vector3.up * 80f, Vector3.down, 200f, ~0, QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
            {
                if (h.collider.attachedRigidbody != null || h.collider.transform.IsChildOf(Pl.transform)) continue;
                if (h.collider.GetComponentInParent<tosaveitemscript>() != null) continue;
                hit = h; return true;
            }
            hit = default; return false;
        }

        private static bool IsRoad(RaycastHit h) => h.collider.gameObject.layer != mainscript.sandLayer && h.collider.gameObject.layer != mainscript.sandLayer2;

        public static string FindRoad(int steps = 16, float maxRise = 4f, int radius = 400)
        {
            var p = Pl.transform.position; float best = float.MaxValue; Vector3 bs = Vector3.zero, bd = Vector3.zero; string bname = "";
            for (int r = 0; r <= radius; r += 10)
                for (int a = 0; a < (r == 0 ? 1 : 36); a++)
                {
                    var at = p + Quaternion.Euler(0, a * 10f, 0) * Vector3.forward * r;
                    if (!Ground(at, out var g) || !IsRoad(g)) continue;
                    for (int h = 0; h < 36; h++)
                    {
                        var dir = Quaternion.Euler(0, h * 10f, 0) * Vector3.forward;
                        float lo = g.point.y, hi = g.point.y; bool ok = true;
                        for (int k = 1; k <= steps && ok; k++)
                        {
                            if (!Ground(g.point + dir * (k * 10f), out var gk) || !IsRoad(gk)) { ok = false; break; }
                            lo = Mathf.Min(lo, gk.point.y); hi = Mathf.Max(hi, gk.point.y);
                        }
                        if (!ok || hi - lo > maxRise) continue;
                        float score = (hi - lo) + r * 0.01f;
                        if (score < best) { best = score; bs = g.point; bd = dir; bname = g.collider.name; }
                    }
                    if (best < float.MaxValue && r > 50) goto done;
                }
            done:
            if (best == float.MaxValue) return "{\"error\":\"no straight road\"}";
            CourseStart = bs; CourseDir = bd; HasCourse = true;
            return "{\"start\":[" + N(bs.x) + "," + N(bs.y) + "," + N(bs.z) + "],\"dir\":[" + N(bd.x) + "," + N(bd.z) + "],\"collider\":" + Js(bname) + ",\"rise\":" + N(best) + "}";
        }

        public static string Place(carscript c)
        {
            Car = c; if (!HasCourse) return "{\"error\":\"no course\"}";
            foreach (var rb in c.GetComponentsInChildren<Rigidbody>()) rb.isKinematic = false;
            var rot = Quaternion.LookRotation(CourseDir, Vector3.up);
            var pos = CourseStart + Vector3.up * 1.0f;
            c.RB.velocity = Vector3.zero; c.RB.angularVelocity = Vector3.zero; c.RB.position = pos; c.RB.rotation = rot;
            c.transform.SetPositionAndRotation(pos, rot);
            foreach (var w in c.GetComponentsInChildren<WheelCollider>()) { w.motorTorque = 0f; w.brakeTorque = 0f; }
            return "{\"ok\":true}";
        }

        private static int _steps;
        public static string Seat(carscript car)
        {
            Car = car;
            var pl = Pl;
            if (pl.seat != null && pl.seat.Car == car && pl.seat.driverSeat0) return "{\"seated\":true}";
            var seat = car.GetComponentsInChildren<seatscript>(true).FirstOrDefault(x => x.driverSeat0);
            if (seat == null) return "{\"error\":\"no driver seat\"}";
            var flat = pl.transform.position - seat.transform.position; flat.y = 0f;
            if (flat.magnitude > 3f && _steps++ < 3)
            {
                var away = seat.transform.position - car.transform.position; away.y = 0f;
                if (away.sqrMagnitude < 0.01f) away = car.transform.right;
                pl.Teleport(seat.transform.position + away.normalized * 2.2f + Vector3.up * 0.5f);
                return "{\"seated\":false,\"step\":\"beside\"}";
            }
            pl.GetIn(seat); _steps = 0;
            return "{\"seated\":" + (pl.seat == seat ? "true" : "false") + "}";
        }

        public static string Start(carscript car, string[] a)
        {
            Car = car;
            var r = car.GetComponent<BenchRun>(); if (r) UnityEngine.Object.Destroy(r);
            r = car.gameObject.AddComponent<BenchRun>();
            r.Mode = a[0]; r.Arg = a.Length > 1 ? float.Parse(a[1], Ic) : 0f; r.Gear = a.Length > 2 ? int.Parse(a[2]) : 2;
            Last = "{\"state\":\"running\",\"mode\":" + Js(r.Mode) + "}";
            return Last;
        }

        public static string Surface(carscript car)
        {
            return "[" + string.Join(",", car.GetComponentsInChildren<talajnezo>().Select(t => "[" + Js(t.W ? t.W.name : t.name) + "," + (t.road ? "\"road\"" : "\"terrain\"") + "," + (t.ground ? "true" : "false") + "]")) + "]";
        }
    }

    public sealed class BenchRun : MonoBehaviour
    {
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;
        public string Mode; public float Arg; public int Gear = 2; private float _slip; private int _slipN;
        private float _t, _phaseT; private int _phase; private Vector3 _p0; private float _yaw0, _v0, _maxRpm, _maxIce, _maxOther; private int _maxLocked; private string _onRoad = "[]";
        private readonly List<string> _series = new List<string>();
        private carscript C => Bench.Car;
        private static string N(float f) => f.ToString("0.##", Ic);

        private void Update()
        {
            if (C == null) { Bench.Last = "{\"state\":\"done\",\"error\":\"no car\"}"; Destroy(this); return; }
            _t += Time.deltaTime; var e = C.Engine; float v = C.RB.velocity.magnitude * 3.6f;
            switch (Mode)
            {
                case "brake":
                    // driven up to Arg km/h along the course by the game's own engine and automatic gearbox, then full brake
                    if (_phase == 0)
                    {
                        Bench.Control = true; Bench.Brk = 0f; Bench.Thr = 0f; Bench.Hand = 1f; Bench.HoldHeading = true;
                        try { settingsscript.s.S.BAutoClutch = true; settingsscript.s.S.BAutoShift = true; } catch { }
                        if (e != null && !e.running && _t < 12f) { Bench.Crank = true; return; }
                        Bench.Crank = false;
                        if (_t < 2f) return;
                        _phase = 1; _phaseT = _t; _p0 = C.RB.position; Bench.Hand = 0f; Bench.Thr = 1f; return;
                    }
                    if (_phase == 1)
                    {
                        float run = Vector3.Dot(C.RB.position - _p0, Bench.CourseDir);
                        if (v >= Arg) { _phase = 2; _p0 = C.RB.position; _yaw0 = C.transform.eulerAngles.y; _v0 = v; _phaseT = _t; Bench.Thr = 0f; Bench.Brk = 1f; _onRoad = Bench.Surface(C); return; }
                        if (run > 190f || _t - _phaseT > 40f)
                        {
                            Bench.Last = "{\"state\":\"done\",\"mode\":\"brake\",\"error\":\"not up to speed\",\"v\":" + N(v) + ",\"run\":" + N(run) + "}";
                            Bench.Thr = 0f; Bench.Brk = 1f; Destroy(this);
                        }
                        return;
                    }
                    int locked = C.GetComponentsInChildren<WheelCollider>().Count(w => w.radius > 0.15f && w.isGrounded && Mathf.Abs(w.rpm) < 5f);
                    if (v > 5f) _maxLocked = Mathf.Max(_maxLocked, locked);
                    if (v < 0.5f || _t - _phaseT > 20f)
                    {
                        var d = C.RB.position - _p0;
                        Bench.Last = "{\"state\":\"done\",\"mode\":\"brake\",\"v0\":" + N(_v0) + ",\"distance\":" + N(new Vector2(d.x, d.z).magnitude) + ",\"time\":" + N(_t - _phaseT) +
                                     ",\"yawChange\":" + N(Mathf.Abs(Mathf.DeltaAngle(_yaw0, C.transform.eulerAngles.y))) + ",\"maxLocked\":" + _maxLocked +
                                     ",\"mass\":" + N(C.RB.mass) + ",\"f\":" + N(Bench.BrakeF) + ",\"r\":" + N(Bench.BrakeR) + ",\"grip\":" + N(Bench.BrakeGrip) +
                                     ",\"surfaceAtBrake\":" + _onRoad + ",\"surfaceAtStop\":" + Bench.Surface(C) + "}";
                        Bench.Brk = 1f; Destroy(this);
                    }
                    return;
                case "diff":
                    // phase 0: engine started (crank), automatic gearbox; phase 1: full throttle for Arg s from standstill
                    if (_phase == 0)
                    {
                        Bench.Control = true; Bench.Brk = 0f; Bench.Thr = 0f; Bench.Hand = 1f;
                        try { settingsscript.s.S.BAutoClutch = true; settingsscript.s.S.BAutoShift = true; } catch { }
                        if (e != null && !e.running && _t < 12f) { Bench.Crank = true; return; }
                        Bench.Crank = false;
                        if (_t < 2f) return;
                        _phase = 1; _phaseT = _t; _p0 = C.RB.position; Bench.Hand = 0f; Bench.Thr = 1f; return;
                    }
                    if (e != null) _maxRpm = Mathf.Max(_maxRpm, e.rpm);
                    foreach (var w in C.WHDriven.Where(w => w && w.radius > 0.15f))
                        if (w.name == Bench.Ice) _maxIce = Mathf.Max(_maxIce, Mathf.Abs(w.rpm)); else _maxOther = Mathf.Max(_maxOther, Mathf.Abs(w.rpm));
                    if (_t - _phaseT > Arg)
                    {
                        var d = C.RB.position - _p0;
                        Bench.Last = "{\"state\":\"done\",\"mode\":\"diff\",\"diff\":\"" + Bench.Diff + "\",\"ice\":\"" + Bench.Ice + "\",\"secs\":" + N(Arg) + ",\"distance\":" + N(d.magnitude) +
                                     ",\"speed\":" + N(v) + ",\"engineRunning\":" + (e != null && e.running ? "true" : "false") + ",\"maxEngineRpm\":" + N(_maxRpm) + ",\"maxIceRpm\":" + N(_maxIce) +
                                     ",\"maxOtherRpm\":" + N(_maxOther) + ",\"gear\":" + C.gear + ",\"surface\":" + Bench.Surface(C) + "}";
                        Bench.Thr = 0f; Bench.Brk = 1f; Destroy(this);
                    }
                    return;
                case "sprint":
                    // from standstill with the automatic, full throttle over Arg metres: time, end speed, time to 50 and 80 km/h
                    if (_phase == 0)
                    {
                        Bench.Control = true; Bench.Brk = 0f; Bench.Thr = 0f; Bench.Hand = 1f; Bench.HoldHeading = true;
                        try { settingsscript.s.S.BAutoClutch = true; settingsscript.s.S.BAutoShift = true; } catch { }
                        if (e != null && !e.running && _t < 12f) { Bench.Crank = true; return; }
                        Bench.Crank = false; if (_t < 2.5f) return;
                        _phase = 1; _phaseT = _t; _p0 = C.RB.position; _v0 = _yaw0 = -1f; Bench.Hand = 0f; Bench.Thr = 1f; return;
                    }
                    if (_v0 < 0f && v >= 50f) _v0 = _t - _phaseT; if (_yaw0 < 0f && v >= 80f) _yaw0 = _t - _phaseT;
                    if (e != null) _maxRpm = Mathf.Max(_maxRpm, e.rpm);
                    foreach (var w in C.WHDriven.Where(w => w && w.radius > 0.15f)) { _slip += Mathf.Max(0f, Mathf.Abs(w.rpm) * w.radius * 0.377f - v); _slipN++; }
                    if (Vector3.Dot(C.RB.position - _p0, Bench.CourseDir) >= Arg || _t - _phaseT > 40f)
                    {
                        Bench.Last = "{\"state\":\"done\",\"mode\":\"sprint\",\"metres\":" + N((C.RB.position - _p0).magnitude) + ",\"time\":" + N(_t - _phaseT) + ",\"speed\":" + N(v) + ",\"to50\":" + N(_v0) + ",\"to80\":" + N(_yaw0) + ",\"maxRpm\":" + N(_maxRpm) + ",\"spinKmh\":" + N(_slip / Mathf.Max(1, _slipN)) + ",\"temp\":" + N(e != null ? e.temp : 0f) + "}";
                        Bench.Thr = 0f; Bench.Brk = 1f; Destroy(this);
                    }
                    return;
                case "pull":
                    // driven up to 25 km/h by the automatic, then held in 2nd (manual) at full throttle for Arg s: speed gained
                    if (_phase == 0)
                    {
                        Bench.Control = true; Bench.Brk = 0f; Bench.Thr = 0f; Bench.Hand = 1f; Bench.HoldHeading = true;
                        try { settingsscript.s.S.BAutoClutch = true; settingsscript.s.S.BAutoShift = true; } catch { }
                        if (e != null && !e.running && _t < 12f) { Bench.Crank = true; return; }
                        Bench.Crank = false; if (_t < 2f) return;
                        _phase = 1; _phaseT = _t; Bench.Hand = 0f; Bench.Thr = 1f; return;
                    }
                    if (_phase == 1)
                    {
                        if (v >= 25f || _t - _phaseT > 15f) { _phase = 2; _phaseT = _t; _v0 = v; _p0 = C.RB.position; try { settingsscript.s.S.BAutoShift = false; } catch { } C.gear = Gear; }
                        return;
                    }
                    C.gear = Gear;
                    foreach (var w in C.WHDriven.Where(w => w && w.radius > 0.15f)) { _slip += Mathf.Max(0f, Mathf.Abs(w.rpm) * w.radius * 0.377f - v); _slipN++; }
                    if (e != null) _maxRpm = Mathf.Max(_maxRpm, e.rpm);
                    var ce = e != null ? CupEngine.Get(e) : null;
                    if (ce != null) _maxIce = Mathf.Max(_maxIce, ce.LastFactor);
                    if (_t - _phaseT > Arg)
                    {
                        Bench.Last = "{\"state\":\"done\",\"mode\":\"pull\",\"v0\":" + N(_v0) + ",\"v1\":" + N(v) + ",\"gain\":" + N(v - _v0) + ",\"distance\":" + N((C.RB.position - _p0).magnitude) +
                                     ",\"spinKmh\":" + N(_slip / Mathf.Max(1, _slipN)) + ",\"maxRpm\":" + N(_maxRpm) + ",\"maxFactor\":" + N(_maxIce) + ",\"boost\":" + N(ce != null ? ce.Boost : 0f) + "}";
                        Bench.Thr = 0f; Bench.Brk = 1f; try { settingsscript.s.S.BAutoShift = true; } catch { } Destroy(this);
                    }
                    return;
                case "drop":
                    // the car lifted Arg m and let fall on its wheels: deepest compression per wheel and frames bottomed out
                    if (_phase == 0)
                    {
                        Bench.Control = true; Bench.Hand = 1f; Bench.Thr = 0f;
                        C.RB.position += Vector3.up * Arg; C.transform.position = C.RB.position; C.RB.velocity = Vector3.zero; C.RB.angularVelocity = Vector3.zero;
                        _phase = 1; _phaseT = _t; return;
                    }
                    foreach (var w in C.GetComponentsInChildren<WheelCollider>())
                    {
                        if (w.radius < 0.15f || !w.GetGroundHit(out var h)) continue;
                        float ext = -w.transform.InverseTransformPoint(h.point).y - w.radius;
                        float comp = 1f - Mathf.Clamp01(ext / Mathf.Max(0.05f, w.suspensionDistance));
                        if (comp > _maxIce) _maxIce = comp;
                        if (comp > 0.98f) _maxLocked++;
                    }
                    if (_t - _phaseT > 3f)
                    {
                        Bench.Last = "{\"state\":\"done\",\"mode\":\"drop\",\"height\":" + N(Arg) + ",\"maxCompression\":" + N(_maxIce) + ",\"bottomedWheelFrames\":" + _maxLocked + ",\"bumpPushes\":" + CupSuspension.BumpPushes + "}";
                        Destroy(this);
                    }
                    return;
                case "heat":
                    // standing, neutral (manual), handbrake on, engine started, full throttle for Arg s; temperature each second
                    if (_phase == 0)
                    {
                        Bench.Control = true; Bench.Thr = 0f; Bench.Brk = 0f; Bench.Hand = 1f; Bench.HoldHeading = false;
                        try { settingsscript.s.S.BAutoShift = false; } catch { }
                        C.gear = 0;
                        if (e != null && !e.running && _t < 12f) { Bench.Crank = true; return; }
                        Bench.Crank = false;
                        if (_t < 2f) return;
                        e.temp = 70f; _phase = 1; _phaseT = _t; Bench.Thr = 1f; return;
                    }
                    C.gear = 0;
                    if (_t - _phaseT >= _series.Count)
                        _series.Add("[" + N(_t - _phaseT) + "," + N(e.temp) + "," + N(e.rpm) + "]");
                    if (_t - _phaseT > Arg)
                    {
                        var cool = C.coolantSlot && C.coolantSlot.hasPart() ? C.coolantSlot.part().GetComponent<coolantTankscript>() : null;
                        Bench.Last = "{\"state\":\"done\",\"mode\":\"heat\",\"heatK\":" + N(Bench.HeatK) + ",\"ambient\":" + N(mainscript.s.GetTemp()) + ",\"currentTempM\":" + N(mainscript.s.currentTempM) +
                                     ",\"radiator\":" + (cool ? "{\"name\":\"" + cool.name + "\",\"maxValue\":" + N(cool.maxValue) + ",\"state\":" + cool.condition.state + ",\"coolant\":" + N(cool.coolant.F.GetAmount()) + "}" : "null") +
                                     ",\"series\":[" + string.Join(",", _series) + "]}";
                        Bench.Thr = 0f; Bench.HoldHeading = true; Destroy(this);
                    }
                    return;
            }
        }
    }
}
