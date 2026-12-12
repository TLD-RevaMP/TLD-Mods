using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MountAnything
{
    /// Loose gauges in a two-game RevaMP session on one PC (test copies only; files in mp-shared, see DiagMp):
    ///  -madiag gaugehost: new game, hosts on 27070. Once the joiner is in: physlocks a speed/fuel gauge (A) and
    ///      Bus01KmhRpm (R) in its car, glues a third gauge (G) on the car's side, then drives the car (ignition on, revs
    ///      held at 2500, 8 m/s) and checks its own needles; takes G off; puts a fourth gauge (J) on the ground for the
    ///      joiner, which glues it on: J must run on the host's car too.
    ///  -madiag gaugejoin: joins; its copies of A, R and G must be in its copy of the car's gauge list and, while the host
    ///      drives, read what its copy of the car reads (its own slotted speedometer, its speed and revs); G taken off must
    ///      go dead; then it glues J on the car's other side.
    internal static partial class Diag
    {
        private static string _gaName, _grName, _ggName, _gjName;
        private static tosaveitemscript _gG, _gJ;
        private static int _sN, _sBad, _sMoving, _sGone;
        private static float _sMax;
        private static string _sFirstBad;

        private static readonly string[] GaugeTypes = { "speed", "fuel", "temp", "rpm" };

        /// A loose item of this name in a car (physlocked or glued, not in a slot), or on the ground when car is false.
        private static tosaveitemscript FindGauge(string name, bool inCar)
        {
            return savedatascript.s.items.Values.FirstOrDefault(t => t != null && t.P != null && t.P.meter != null && Norm(t.name) == name &&
                                                                     (t.attachable == null || t.attachable.slot == null) &&
                                                                     (t.GetComponentInParent<carscript>() != null) == inCar);
        }

        private static string Readings(carscript car) =>
            "speed " + car.speed.ToString("F2", Ic) + ", ignition " + car.localIgnition + ", rpm " + (car.Engine != null ? car.Engine.rpm.ToString("F0", Ic) : "-");

        /// The joiner's copies can be rebuilt by RevaMP (a car copy lost and fetched again): look them up again by name.
        private static bool RefindJoiner()
        {
            _gA = FindGauge(_gaName, true); _gR = FindGauge(_grName, true); _gG = FindGauge(_ggName, true);
            _gCar = _gA != null ? _gA.GetComponentInParent<carscript>() : null;
            _car = _gCar != null ? _gCar.GetComponent<tosaveitemscript>() : null;
            return _gA != null && _gR != null && _gG != null && _gCar != null;
        }

        private static bool InCarList(carscript car, tosaveitemscript g) => g != null && car != null && car.meters != null && Array.IndexOf(car.meters, g.P.meter) >= 0;

        private static float SpeedTol(float v) => Mathf.Max(0.1f, Mathf.Abs(v) * 0.02f);

        // ------------------------------------------------------------------ host

        private static float GaugeHostStep()
        {
            var pl = Pl;
            switch (_step++)
            {
                case 0:
                    if (System.IO.Directory.Exists(Shared)) foreach (var f in System.IO.Directory.GetFiles(Shared)) System.IO.File.Delete(f);
                    System.IO.Directory.CreateDirectory(Shared);
                    settingsscript.s.S.IPhysicsLock = 2;   // the glovebox physlocks (the joiner reads the host's setting)
                    Write("hosting: " + Mp("Host", 27070, ""));
                    Event("host", "hosting");
                    _wait = 0;
                    return 1f;
                case 1:
                {
                    var s = MpStatus();
                    if (!s.Contains("\"remotePlayers\":0") && s.Contains("\"remotePlayers\":")) { Write("a player joined"); return 40f; }
                    if (++_wait > 300) { Write("nobody joined in 5 minutes"); return -1f; }
                    _step--; return 1f;
                }
                case 2:
                {
                    _car = savedatascript.s.items.Values.Where(t => t != null && t.car != null && !t.name.Contains("Bike") && (t.transform.position - pl.transform.position).magnitude < 150f)
                                .OrderBy(t => (t.transform.position - pl.transform.position).sqrMagnitude).FirstOrDefault();
                    if (_car == null) { Write("no car"); return -1f; }
                    _gCar = _car.car;
                    var gauges = itemdatabase.s.items.Where(g => g != null && g.GetComponent<pickupable>() != null && g.GetComponent<pickupable>().meter != null && g.GetComponent<attachablescript>() != null).ToList();
                    bool Has(GameObject g, string t) => g.GetComponent<pickupable>().meter.mutatok.Any(n => n.tipus == t);
                    var speedOnes = gauges.Where(g => Has(g, "speed")).ToList();
                    var a = speedOnes.FirstOrDefault(g => Has(g, "fuel")) ?? speedOnes.FirstOrDefault();
                    var others = speedOnes.Where(g => g != a).ToList();
                    if (a == null || others.Count < 2) { Write("not enough gauges with a speed needle"); return -1f; }
                    _gA = Spawn(a.name); _gR = Spawn("Bus01KmhRpm"); _gG = Spawn(others[0].name); _gJ = Spawn(others[1].name);
                    if (_gA == null || _gR == null || _gG == null || _gJ == null) return -1f;
                    _gaName = Norm(_gA.name); _grName = Norm(_gR.name); _ggName = Norm(_gG.name); _gjName = Norm(_gJ.name);
                    Write("car " + _car.name + "; A " + _gaName + ", R " + _grName + ", G " + _ggName + ", J " + _gjName);
                    return 2f;
                }
                case 3:
                {
                    var ms = GaugeStore();
                    if (ms == null) { Write("the car has no mount space that stores"); return -1f; }
                    foreach (var g in new[] { _gA, _gR })
                    {
                        g.transform.position = ms.col.transform.position + Vector3.up * 0.05f;
                        ms.Store(g.P, false);
                        Write("physlocked " + g.name + " in " + ms.name + ": " + (g.P.physlock != null));
                    }
                    if (!GlueOn(_gG, 1f)) return -1f;
                    // J waits on the ground beside the car's other side, for the joiner
                    var gr = Ground(_car.transform.position - _car.transform.right * 4f) ?? _car.transform.position - _car.transform.right * 4f;
                    var rb = _gJ.GetComponent<Rigidbody>();
                    if (rb != null) { rb.velocity = Vector3.zero; rb.position = gr + Vector3.up * 0.3f; }
                    _gJ.transform.position = gr + Vector3.up * 0.3f;
                    return 2f;
                }
                case 4:
                    Check(InCarList(_gCar, _gA) && InCarList(_gCar, _gR) && InCarList(_gCar, _gG), "host: A, R and G run on the car (" + _gCar.meters.Length + " in its gauge list)");
                    Event("host", "gauges " + _gaName + " " + _grName + " " + _ggName + " " + _gjName);
                    return 25f;   // the joiner walks over to the car and its copies settle
                case 5:
                    _gPushUntil = Time.realtimeSinceStartup + 14f;
                    _gForceRpm = 2500f;
                    Event("host", "driving");
                    return 5f;
                case 6:
                {
                    float sp = _gCar.speed;
                    Write("host driving: " + Readings(_gCar) + "; A " + Needles(_gA.P.meter) + "; R " + Needles(_gR.P.meter) + "; G " + Needles(_gG.P.meter));
                    Check(Mathf.Abs(Needle(_gA.P.meter, "speed") - sp) <= SpeedTol(sp) && sp > 0.5f, "host: A reads the car's speed (" + Needle(_gA.P.meter, "speed").ToString("F2", Ic) + " vs " + sp.ToString("F2", Ic) + ")");
                    Check(Mathf.Abs(Needle(_gR.P.meter, "rpm") - 2500f) < 1f, "host: R reads the revs (" + Needle(_gR.P.meter, "rpm").ToString("F0", Ic) + ")");
                    Check(Mathf.Abs(Needle(_gG.P.meter, "speed") - sp) <= SpeedTol(sp), "host: glued G reads the car's speed (" + Needle(_gG.P.meter, "speed").ToString("F2", Ic) + ")");
                    _wait = 0;
                    return 1f;
                }
                case 7:   // the joiner has looked
                    if (FindEvent("joiner", "sampled") == null && ++_wait < 60) { _step--; return 1f; }
                    return 1f;
                case 8:   // G off the car, put on the ground
                {
                    Hold(_gG);
                    return 1f;
                }
                case 9:
                {
                    if (pl.pickedUp != null) pl.Drop();
                    var gr = Ground(_car.transform.position + _car.transform.right * 6f) ?? _car.transform.position + _car.transform.right * 6f;
                    var rb = _gG.GetComponent<Rigidbody>();
                    if (rb != null) { rb.velocity = Vector3.zero; rb.position = gr + Vector3.up * 0.3f; }
                    _gG.transform.position = gr + Vector3.up * 0.3f;
                    return 1.5f;
                }
                case 10:
                    Check(!InCarList(_gCar, _gG) && _gG.GetComponentInParent<carscript>() == null, "host: G taken off, out of the car's gauge list");
                    Event("host", "gtaken");
                    _wait = 0;
                    return 1f;
                case 11:   // the joiner glues J on
                    if (FindEvent("joiner", "jglued") == null && ++_wait < 120) { _step--; return 1f; }
                    return 4f;
                case 12:
                {
                    var j = FindGauge(_gjName, true);
                    Check(j != null && InCarList(_gCar, j), "host: J, glued on by the joiner, runs on the host's car (" + (j != null ? "on " + (j.GetComponentInParent<carscript>() != null ? j.GetComponentInParent<carscript>().name : "?") : "not in a car here") + ")");
                    _gJ = j;
                    _gPushUntil = Time.realtimeSinceStartup + 4f;
                    return 3f;
                }
                case 13:
                {
                    float sp = _gCar.speed;
                    if (_gJ != null) Check(Mathf.Abs(Needle(_gJ.P.meter, "speed") - sp) <= SpeedTol(sp) && sp > 0.5f, "host: J reads the car's speed (" + Needle(_gJ.P.meter, "speed").ToString("F2", Ic) + " vs " + sp.ToString("F2", Ic) + ")");
                    Event("host", "jchecked");
                    _wait = 0;
                    return 1f;
                }
                case 14:
                    if (FindEvent("joiner", "done") == null && ++_wait < 60) { _step--; return 1f; }
                    Mp("Stop");
                    return -1f;
            }
            return -1f;
        }

        // ------------------------------------------------------------------ joiner

        private static float GaugeJoinStep()
        {
            switch (_step++)
            {
                case 0:
                {
                    var e = FindEvent("host", "gauges ");
                    if (e == null) { if (++_wait > 400) { Write("the host never set its gauges up"); return -1f; } _step--; return 1f; }
                    var f = e.Split(' ');
                    _gaName = f[1]; _grName = f[2]; _ggName = f[3]; _gjName = f[4];
                    settingsscript.s.S.IPhysicsLock = 2;
                    return 6f;
                }
                case 1:
                {
                    _gA = FindGauge(_gaName, true); _gR = FindGauge(_grName, true); _gG = FindGauge(_ggName, true);
                    Write("joiner sees A " + (_gA != null) + ", R " + (_gR != null) + ", G " + (_gG != null) + " in a car");
                    _gCar = _gA != null ? _gA.GetComponentInParent<carscript>() : null;
                    if (_gCar == null) { Check(false, "joiner: the host's physlocked gauge A is in a car here"); Event("joiner", "sampled"); Event("joiner", "jglued"); Event("joiner", "done"); return -1f; }
                    _car = _gCar.GetComponent<tosaveitemscript>();
                    Check(_gA.P.physlock != null, "joiner: A is physlocked here too (" + (_gA.P.physlock != null ? _gA.P.physlock.name : "no") + ")");
                    Check(InCarList(_gCar, _gA) && InCarList(_gCar, _gR) && InCarList(_gCar, _gG), "joiner: A, R and G run on its copy of " + _gCar.name + " (" + _gCar.meters.Length + " in its gauge list)");
                    // players drive together: stand beside the car (spawned far away, RevaMP keeps no full copy of a car driven off)
                    StandAndLook(_car.transform.position, 6f);
                    Write("joiner stands beside " + _gCar.name);
                    _wait = 0;
                    return 1f;
                }
                case 2:
                    if (FindEvent("host", "driving") == null && ++_wait < 60) { _step--; return 1f; }
                    _sN = _sBad = _sMoving = _sGone = 0; _sMax = 0f; _sFirstBad = null;
                    return 2f;
                case 3:   // 24 samples over 6 s of the host driving
                {
                    bool have = RefindJoiner();
                    if (have) StandAndLook(_car.transform.position, 6f);   // keep up with the car
                    if (!have) { _sN++; _sGone++; }
                    if (!have && _sN < 24) { _step--; return 0.25f; }
                    if (have) {
                    var car = _gCar;
                    float sp = car.speed, rpm = car.localIgnition && car.Engine != null ? car.Engine.rpm : 0f;
                    // the joiner's own slotted speedometer, where the car has one with a speed needle
                    meterscript stock = null;
                    foreach (var k in car.kmhmeters ?? new carscript.kmhslottype[0])
                        foreach (var sl in k.slots ?? new partslotscript[0])
                            if (stock == null && sl != null && sl.hasPart() && sl.part().tosave != null && sl.part().tosave.P != null && sl.part().tosave.P.meter != null &&
                                sl.part().tosave.P.meter.mutatok.Any(n => n.tipus == "speed")) stock = sl.part().tosave.P.meter;
                    // on the joiner the car's speed moves within a frame (RevaMP catches the copy up to the host's), so the
                    // standard is what its own slotted speedometer was given in the same car Update
                    float refSp = stock != null ? Needle(stock, "speed") : sp;
                    float a = Needle(_gA.P.meter, "speed"), g = Needle(_gG.P.meter, "speed"), r = Needle(_gR.P.meter, "rpm");
                    bool ok = Mathf.Abs(a - refSp) <= SpeedTol(refSp) && Mathf.Abs(g - refSp) <= SpeedTol(refSp) && Mathf.Abs(r - rpm) <= Mathf.Max(30f, rpm * 0.05f);
                    string line = "ref " + refSp.ToString("F2", Ic) + " (" + (stock != null ? "slotted speedometer" : "car speed") + "), A " + a.ToString("F2", Ic) + ", G " + g.ToString("F2", Ic) + ", R " + r.ToString("F0", Ic) + " vs rpm " + rpm.ToString("F0", Ic) + "; " + Readings(car);
                    _sN++;
                    if (!ok) { _sBad++; _sFirstBad = _sFirstBad ?? line; }
                    if (Mathf.Abs(refSp) > 0.5f) _sMoving++;
                    _sMax = Mathf.Max(_sMax, Mathf.Abs(refSp));
                    if (_sN % 6 == 1) Write("joiner sample " + _sN + ": " + line);
                    }
                    if (_sN < 24) { _step--; return 0.25f; }
                    Check(_sMoving > 0, "joiner: its copy of the car moves while the host drives (" + _sMoving + " of " + _sN + " samples above 0.5, top " + _sMax.ToString("F2", Ic) + ")");
                    Check(_sBad == 0 && _sN - _sGone >= 6, "joiner: A, glued G and R read as its car's own gauges in every sample (" + _sBad + " off of " + (_sN - _sGone) + " compared; " + _sGone + " taken while RevaMP rebuilt its copy" + (_sFirstBad != null ? "; first off: " + _sFirstBad : "") + ")");
                    Event("joiner", "sampled");
                    _wait = 0;
                    return 1f;
                }
                case 4:
                    if (FindEvent("host", "gtaken") == null && ++_wait < 60) { _step--; return 1f; }
                    return 4f;
                case 5:
                {
                    RefindJoiner();
                    var g = savedatascript.s.items.Values.FirstOrDefault(t => t != null && t.P != null && t.P.meter != null && Norm(t.name) == _ggName);
                    bool down = g != null && g.P.meter.mutatok.All(n => Mathf.Abs(n.value - n.mutato.minValue) < 0.01f);
                    Check(g != null && !InCarList(_gCar, g) && g.GetComponentInParent<carscript>() == null && down, "joiner: G taken off by the host is out of the car and dead (" + (g != null ? Needles(g.P.meter) : "gone") + ")");
                    return 1f;
                }
                case 6:   // J from the ground onto the car's other side
                {
                    if (_car == null) { Check(false, "joiner: the car with A in it, to glue J on"); Event("joiner", "jglued"); return 1f; }
                    _gJ = FindGauge(_gjName, false);
                    if (_gJ == null) { Check(false, "joiner: J on the ground"); Event("joiner", "jglued"); return 1f; }
                    if (!GlueOn(_gJ, -1f)) { Check(false, "joiner: glued J on the car"); Event("joiner", "jglued"); return 1f; }
                    return 2f;
                }
                case 7:
                    RefindJoiner();
                    if (_gJ != null) Check(_gJ.attachable != null && _gJ.attachable.attached && InCarList(_gCar, _gJ), "joiner: J glued on, runs on its car");
                    Event("joiner", "jglued");
                    _wait = 0;
                    return 1f;
                case 8:
                    if (FindEvent("host", "jchecked") == null && ++_wait < 60) { _step--; return 1f; }
                    if (_gJ != null) Check(_gJ.attachable != null && _gJ.attachable.attached, "joiner: J still on after the host saw it (not undone by the owner)");
                    Event("joiner", "done");
                    return -1f;
            }
            return -1f;
        }
    }
}
