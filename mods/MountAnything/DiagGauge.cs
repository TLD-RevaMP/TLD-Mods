using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MountAnything
{
    /// Loose gauges (Gauges.cs). Test copies only.
    ///  -madiag gauge: new game, the start car. Spawns
    ///   A: a gauge with speed and fuel needles, physlocked in the car (mountStuff.Store, the game's own physlock),
    ///   C: a gauge of another kind (another car's speedometer), physlocked too,
    ///   R: Bus01KmhRpm (rev needle only), physlocked too, later destroyed in the car,
    ///   B: the same gauge as A, lying on the ground (must stay dead).
    ///   Ignition on, revs held at 2500, the car pushed forward: A's and C's needles must read the car's speed, fuel and
    ///   revs, R's the revs, B nothing. R is destroyed: it must leave the car's gauge list. A is glued on the car's side
    ///   (the game's Attach(hit)) and checked again, then carried away: its needles drop to their minimum and it leaves
    ///   the car's list. Then the car's speedometer slot gets a factor of 0.62 (as an mph slot would) and A is glued on
    ///   again: its needle must sit where that slot would put it; taken off, its dial must be as before.
    internal static partial class Diag
    {
        private static tosaveitemscript _gA, _gB, _gC, _gR;
        private static float _gForceRpm, _gOldFactor, _gMin, _gMax, _gOff;
        private static carscript.kmhslottype _gSpeedSlot;

        // the test holds the engine's revs at a known value for the whole car Update (its slotted gauges and ours read it)
        [HarmonyLib.HarmonyPatch(typeof(carscript), "Update")]
        private static class ForceRpmPatch
        {
            private static void Prefix(carscript __instance)
            {
                if (_gForceRpm > 0f && __instance == _gCar && __instance.Engine != null) __instance.Engine.rpm = _gForceRpm;
            }
        }

        private static meterscript _gStock;
        private static carscript _gCar, _gCar2;
        private static long _gGone;
        private static float _gPushUntil;

        private static string Needles(meterscript m) =>
            m == null ? "-" : string.Join(" ", m.mutatok.Select(n => n.tipus + "=" + n.value.ToString("F2", Ic)).ToArray());

        private static float Needle(meterscript m, string tipus)
        {
            var n = m != null ? m.mutatok.FirstOrDefault(x => x.tipus == tipus) : null;
            return n != null ? n.value : float.NaN;
        }

        /// Every frame of the push: ignition on, the car rolling forward at 8 m/s.
        private static void GaugeDrive()
        {
            if (_gCar == null || Time.realtimeSinceStartup > _gPushUntil) return;
            _gCar.ignition = true;
            var rb = _gCar.GetComponent<Rigidbody>();
            if (rb != null)
            {
                var v = _gCar.transform.forward * 8f;
                rb.velocity = new Vector3(v.x, rb.velocity.y, v.z);
            }
        }

        private static mountStuff GaugeStore()
        {
            var all = _gCar.GetComponentsInChildren<mountStuff>(true);
            Write("car mount spaces: " + string.Join(", ", all.Select(m => m.name + "[" + m.sType + (m.CanStore() ? ", stores" : "") + "]").ToArray()) +
                  "; physics lock setting " + settingsscript.s.S.IPhysicsLock);
            return all.FirstOrDefault(m => m.CanStore() && (m.sType == mountStuff.storageType.glovestore || m.sType == mountStuff.storageType.insideRack))
                   ?? all.FirstOrDefault(m => m.CanStore());
        }

        private static float GaugeStep()
        {
            var pl = Pl;
            switch (_step++)
            {
                case 0:
                {
                    _car = savedatascript.s.items.Values.Where(t => t != null && t.car != null && !t.name.Contains("Bike") && (t.transform.position - pl.transform.position).magnitude < 150f)
                                .OrderBy(t => (t.transform.position - pl.transform.position).sqrMagnitude).FirstOrDefault();
                    if (_car == null) { Write("no car"); return -1f; }
                    _gCar = _car.car;
                    Write("car: " + _car.name + "; LooseGauges " + Plugin.LooseGauges.Value);
                    // the stock gauge: a part in one of the car's gauge slots
                    tosaveitemscript stock = null;
                    foreach (var k in _gCar.kmhmeters ?? new carscript.kmhslottype[0])
                    {
                        foreach (var s in k.slots ?? new partslotscript[0])
                            if (s != null && s.hasPart() && s.part().tosave != null && s.part().tosave.P != null && s.part().tosave.P.meter != null)
                            { stock = s.part().tosave; break; }
                        if (stock != null) { Write("stock gauge " + stock.name + " in slot types " + string.Join("/", k.types ?? new string[0]) + ", force " + k.force + ", x" + k.modifier); break; }
                    }
                    var gauges = itemdatabase.s.items.Where(g => g != null && g.GetComponent<pickupable>() != null && g.GetComponent<pickupable>().meter != null && g.GetComponent<attachablescript>() != null).ToList();
                    Write("gauge items in the database: " + gauges.Count + " (" + string.Join(", ", gauges.Select(g => g.name).ToArray()) + ")");
                    if (stock == null) { Write("the car has no gauge in a gauge slot"); return -1f; }
                    _gStock = stock.P.meter;
                    bool Has(GameObject g, string t) => g.GetComponent<pickupable>().meter.mutatok.Any(n => n.tipus == t);
                    var a = gauges.FirstOrDefault(g => Has(g, "speed") && Has(g, "fuel")) ?? gauges.FirstOrDefault(g => Has(g, "speed"));
                    var other = gauges.FirstOrDefault(g => g != a && Has(g, "speed") && !g.name.StartsWith(_car.name.Substring(0, Math.Min(5, _car.name.Length))));
                    if (a == null) { Write("no gauge with a speed needle"); return -1f; }
                    _gA = Spawn(a.name);
                    _gB = Spawn(a.name);
                    _gC = other != null ? Spawn(other.name) : null;
                    _gR = Spawn("Bus01KmhRpm");
                    if (_gA == null || _gB == null) return -1f;
                    return 1f;
                }
                case 1:
                {
                    var ms = GaugeStore();
                    if (ms == null) { settingsscript.s.S.IPhysicsLock = 2; Write("no mount space stores at this setting: physics lock set to 2"); ms = GaugeStore(); }
                    if (ms == null) { Write("the car has no mount space"); return -1f; }
                    foreach (var g in new[] { _gA, _gC, _gR })
                    {
                        if (g == null) continue;
                        g.transform.position = ms.col.transform.position + Vector3.up * 0.05f;
                        ms.Store(g.P, false);
                        Write("physlocked " + g.name + " in " + ms.name + ": physlock " + (g.P.physlock != null));
                    }
                    var gr = Ground(_car.transform.position + _car.transform.right * 6f) ?? _car.transform.position + _car.transform.right * 6f;
                    var rb = _gB.GetComponent<Rigidbody>();
                    if (rb != null) { rb.velocity = Vector3.zero; rb.position = gr + Vector3.up * 0.3f; }
                    _gB.transform.position = gr + Vector3.up * 0.3f;
                    return 1.5f;
                }
                case 2:
                    Check(_gA.P.physlock != null && _gA.GetComponentInParent<carscript>() == _gCar, "A still physlocked in the car (parent car " + (_gA.GetComponentInParent<carscript>() != null ? _gA.GetComponentInParent<carscript>().name : "none") + ")");
                    Check(Gauges.Driving >= (_gC != null ? 3 : 2), "the car runs the loose gauges (" + Gauges.Driving + ")");
                    Check(InList(_gA) && InList(_gR) && !InList(_gB), "A and R are in the car's gauge list, B isn't (" + _gCar.meters.Length + " in it)");
                    _gPushUntil = Time.realtimeSinceStartup + 3f;
                    _gForceRpm = 2500f;
                    return 2.5f;   // ignition on, rolling, revs held at 2500
                case 3:
                    GaugeCompare("physlocked");
                    UnityEngine.Object.Destroy(_gR.gameObject);   // a gauge destroyed in the car
                    return 1.5f;
                case 4:
                    Check(_gCar.meters.All(m => m != null), "R destroyed: out of the car's gauge list (" + _gCar.meters.Length + " in it)");
                    return GlueA() ? 1.5f : -1f;
                case 5:
                    Check(_gA.attachable != null && _gA.attachable.attached && _gA.GetComponentInParent<carscript>() == _gCar && InList(_gA), "A glued on the car, in its gauge list");
                    _gPushUntil = Time.realtimeSinceStartup + 3f;
                    return 2.5f;
                case 6:
                    GaugeCompare("glued");
                    Hold(_gA);   // the game's pickup takes it off the car
                    return 0.1f;
                case 7:
                {
                    Check(!InList(_gA), "A picked up: out of the car's gauge list 0.1 s later (no waiting for a timer)");
                    if (pl.pickedUp != null) pl.Drop();
                    var gr = Ground(_car.transform.position - _car.transform.right * 6f) ?? _car.transform.position - _car.transform.right * 6f;
                    var rb = _gA.GetComponent<Rigidbody>();
                    if (rb != null) { rb.velocity = Vector3.zero; rb.position = gr + Vector3.up * 0.3f; }
                    _gA.transform.position = gr + Vector3.up * 0.3f;
                    return 1.5f;
                }
                case 8:
                {
                    bool down = _gA.P.meter.mutatok.All(n => Mathf.Abs(n.value - n.mutato.minValue) < 0.01f);
                    Check(_gA.GetComponentInParent<carscript>() == null && down, "A out of the car: needles at their minimum (" + Needles(_gA.P.meter) + ")");
                    Check(!InList(_gA), "A out of the car's gauge list");
                    _gPushUntil = Time.realtimeSinceStartup + 2f;
                    return 2.5f;
                }
                case 9:
                {
                    bool down = _gA.P.meter.mutatok.All(n => Mathf.Abs(n.value - n.mutato.minValue) < 0.01f);
                    Check(down, "A stays dead out of the car while the car rolls (" + Needles(_gA.P.meter) + ")");
                    // an mph-style slot: the speedometer slot multiplies by 0.62
                    _gSpeedSlot = _gCar.kmhmeters.FirstOrDefault(k => k != null && k.types != null && k.types.Contains("speed")) ?? _gCar.kmhmeters.FirstOrDefault();
                    if (_gSpeedSlot == null) { Write("the car has no gauge slot: no factor check"); return -1f; }
                    _gOldFactor = _gSpeedSlot.modifier; _gSpeedSlot.modifier = 0.62f;
                    var d = SpeedDial(_gA);
                    _gMin = d.minValue; _gMax = d.maxValue; _gOff = d.inputValueOffset;
                    Write("factor 0.62 on the car's speedometer slot; A's dial " + _gMin + ".." + _gMax + " offset " + _gOff);
                    return GlueA() ? 1.5f : -1f;
                }
                case 10:
                {
                    var d = SpeedDial(_gA);
                    Check(InList(_gA) && Mathf.Abs(d.maxValue - _gMax / 0.62f) < 0.01f, "factor: A in the car, its dial scaled (" + d.minValue + ".." + d.maxValue + ")");
                    _gPushUntil = Time.realtimeSinceStartup + 3f;
                    return 2.5f;
                }
                case 11:
                {
                    var d = SpeedDial(_gA);
                    float speed = _gCar.speed;
                    float want = Mathf.InverseLerp(_gMin, _gMax, speed * 0.62f + _gOff);   // where a slot with x0.62 puts the needle
                    if (d.inv) want = 1f - want;   // a dial turning the other way
                    Check(Mathf.Abs(d.currentLerp - want) < 0.01f && speed > 0.5f, "factor: A's needle where the x0.62 slot puts it (" + d.currentLerp.ToString("F3", Ic) + " vs " + want.ToString("F3", Ic) + " at " + speed.ToString("F1", Ic) + ")");
                    Hold(_gA);
                    return 1.5f;
                }
                case 12:
                {
                    if (pl.pickedUp != null) pl.Drop();
                    return 1.5f;
                }
                case 13:
                {
                    var d = SpeedDial(_gA);
                    Check(!InList(_gA) && d.minValue == _gMin && d.maxValue == _gMax && d.inputValueOffset == _gOff, "factor: A off the car, its dial as before (" + d.minValue + ".." + d.maxValue + " offset " + d.inputValueOffset + ")");
                    _gSpeedSlot.modifier = _gOldFactor;
                    return 1f;
                }
                case 14:   // a second car beside the first, for a gauge moved straight from one car to the other
                {
                    var name = Norm(_car.name);
                    var prefab = itemdatabase.s.items.FirstOrDefault(x => x != null && x.name == name && x.GetComponent<carscript>() != null)
                                 ?? itemdatabase.s.items.FirstOrDefault(x => x != null && x.name == "Car02Full");
                    var go = prefab != null ? mainscript.s.Spawn(prefab) : null;
                    _gCar2 = go != null ? go.GetComponent<carscript>() : null;
                    if (_gCar2 == null) { Write("could not spawn a second car"); return -1f; }
                    var at = _car.transform.position + _car.transform.right * 7f + Vector3.up * 1.5f;
                    var rb = go.GetComponent<Rigidbody>();
                    if (rb != null) { rb.velocity = Vector3.zero; rb.position = at; rb.rotation = _car.transform.rotation; }
                    go.transform.SetPositionAndRotation(at, _car.transform.rotation);
                    Write("second car " + go.name + " spawned 7 m to the right");
                    return 4f;
                }
                case 15:
                {
                    if (pl.pickedUp != null) pl.Drop();
                    var ms = GaugeStore();
                    _gA.transform.position = ms.col.transform.position + Vector3.up * 0.05f;
                    ms.Store(_gA.P, false);
                    return 1.5f;
                }
                case 16:
                {
                    Check(InCarList(_gCar, _gA), "car to car: A physlocked in the first car runs on it");
                    _gGone = Gauges.GoneLeaves;
                    // off the first car's glovebox and glued on the second car in one frame: looked at once, at the end of it
                    var first = _car;
                    _car = _gCar2.GetComponent<tosaveitemscript>();
                    bool ok = GlueOn(_gA, 1f);
                    _car = first;
                    if (!ok) return -1f;
                    return 0.02f;   // a frame or two: the end of the frame, where Unity removes destroyed components
                }
                case 17:
                    Check(InCarList(_gCar2, _gA) && !InCarList(_gCar, _gA) && Gauges.GoneLeaves == _gGone,
                          "car to car: right after the move A runs on the second car only, not taken out again (" + (InCarList(_gCar2, _gA) ? "in" : "NOT in") + " the second car's list, " + (InCarList(_gCar, _gA) ? "still in" : "out of") + " the first's, removals by destroy " + (Gauges.GoneLeaves - _gGone) + ")");
                    return 1.5f;
                case 18:
                    Check(InCarList(_gCar2, _gA), "car to car: A still runs on the second car a second later");
                    Plugin.LooseGauges.Value = false;
                    Write("LooseGauges off");
                    return 1.5f;
                case 19:
                {
                    bool down = _gA.P.meter.mutatok.All(n => Mathf.Abs(n.value - n.mutato.minValue) < 0.01f);
                    Check(!InCarList(_gCar2, _gA) && down, "setting off: A out of the car's list, dead (" + Needles(_gA.P.meter) + ")");
                    // B glued on the first car while the setting is off
                    if (!GlueOn(_gB, -1f)) return -1f;
                    return 1.5f;
                }
                case 20:
                    Check(_gB.attachable != null && _gB.attachable.attached && _gB.GetComponentInParent<carscript>() == _gCar && !InCarList(_gCar, _gB), "setting off: B glued on the first car does not run");
                    Plugin.LooseGauges.Value = true;
                    Write("LooseGauges on");
                    return 1.5f;
                case 21:
                    Check(InCarList(_gCar2, _gA) && InCarList(_gCar, _gB), "setting on again: A runs on the second car and B, glued on while it was off, on the first");
                    // what B is glued on moves to the second car, B itself keeps its parent: Unity tells B too
                    _gB.transform.parent.SetParent(_gCar2.transform, true);
                    Write("B's glue point moved under the second car");
                    return 0.1f;
                case 22:
                    Check(InCarList(_gCar2, _gB) && !InCarList(_gCar, _gB), "something above B moved to the second car: B runs there 0.1 s later, not on the first (" +
                          (InCarList(_gCar2, _gB) ? "in" : "NOT in") + " the second's list, " + (InCarList(_gCar, _gB) ? "still in" : "out of") + " the first's)");
                    return -1f;
            }
            return -1f;
        }

        private static bool InList(tosaveitemscript g) => g != null && _gCar.meters != null && Array.IndexOf(_gCar.meters, g.P.meter) >= 0;

        private static mutatoscript SpeedDial(tosaveitemscript g) => g.P.meter.mutatok.First(n => n.tipus == "speed").mutato;

        /// A glued on the car's side: the game's own G (fpscontroller.RayStuff: Drop, BAttach, Attach(hit)).
        private static bool GlueA() => GlueOn(_gA, 1f);

        private static bool GlueOn(tosaveitemscript item, float sign)
        {
            var pl = Pl;
            var side = SideOfCar(sign, 0f);
            if (side == null) { Write("no car side to glue on"); return false; }
            Hold(item);
            var tr = _car.transform;
            var from = side.Value + tr.right * sign * 1.5f;
            foreach (var h in Physics.RaycastAll(from, (side.Value - from).normalized, 3f, pl.attachLayer).OrderBy(h => h.distance))
            {
                if (h.collider.isTrigger || !h.collider.transform.IsChildOf(tr)) continue;
                if (pl.pickedUp != null) pl.Drop();
                var at = Mounting.Ensure(item);
                pl.BAttach = true;
                at.Attach(h);
                Write("glued " + item.name + " on " + h.collider.name + ": attached " + at.attached + ", physlock " + (item.P.physlock != null));
                return true;
            }
            Write("no hit on the car's side");
            return false;
        }

        private static void GaugeCompare(string how)
        {
            float speed = _gCar.speed;
            var sm = _gStock;
            Write(how + ": car speed " + speed.ToString("F2", Ic) + ", localIgnition " + _gCar.localIgnition + ", rpm " + (_gCar.Engine != null ? _gCar.Engine.rpm.ToString("F0", Ic) : "no engine") +
                  "; stock " + Needles(sm) + "; A " + Needles(_gA.P.meter) + "; B " + Needles(_gB.P.meter) + "; C " + (_gC != null ? Needles(_gC.P.meter) : "-"));
            Check(Mathf.Abs(speed) > 0.5f, how + ": the car is rolling");
            // what the car's METERUPD gives a gauge in its slot (types speed/fuel/temp/rpm, x1 here)
            float rpm = _gCar.localIgnition && _gCar.Engine != null ? (_gForceRpm > 0f ? _gForceRpm : _gCar.Engine.rpm) : 0f;   // held during the car's Update
            float aSpeed = Needle(_gA.P.meter, "speed"), aRpm = Needle(_gA.P.meter, "rpm");
            if (!float.IsNaN(aSpeed)) Check(Mathf.Abs(aSpeed - speed) <= Mathf.Max(0.05f, Mathf.Abs(speed) * 0.01f), how + ": A's speed needle reads the car's speed (" + aSpeed.ToString("F2", Ic) + " vs " + speed.ToString("F2", Ic) + ")");
            if (!float.IsNaN(aRpm)) Check(Mathf.Abs(aRpm - rpm) <= Mathf.Max(1f, rpm * 0.01f), how + ": A's rev needle reads the engine (" + aRpm.ToString("F0", Ic) + " vs " + rpm.ToString("F0", Ic) + ")");
            float aFuel = Needle(_gA.P.meter, "fuel");
            if (!float.IsNaN(aFuel) && _gCar.Tank != null) Check(aFuel > 0.01f, how + ": A's fuel needle rises toward the tank (" + aFuel.ToString("F2", Ic) + " of " + _gCar.Tank.F.GetAmount().ToString("F1", Ic) + ")");
            // the car's own slotted gauge, where it has needles: the same readings
            foreach (var n in sm.mutatok)
            {
                if (n.tipus != "speed" && n.tipus != "rpm") continue;
                float a = Needle(_gA.P.meter, n.tipus);
                if (!float.IsNaN(a)) Check(Mathf.Abs(a - n.value) <= Mathf.Max(0.05f, Mathf.Abs(n.value) * 0.01f), how + ": A's " + n.tipus + " needle reads as the slotted one (" + a.ToString("F2", Ic) + " vs " + n.value.ToString("F2", Ic) + ")");
            }
            Check(_gB.P.meter.mutatok.All(n => Mathf.Abs(n.value - n.mutato.minValue) < 0.01f || Mathf.Abs(n.value) < 0.01f), how + ": B on the ground stays dead (" + Needles(_gB.P.meter) + ")");
            if (_gR != null && how == "physlocked")
            {
                float r = Needle(_gR.P.meter, "rpm");
                Check(Mathf.Abs(r - rpm) <= Mathf.Max(1f, rpm * 0.01f) && rpm > 100f, how + ": Bus01KmhRpm's rev needle reads the engine (" + r.ToString("F0", Ic) + " vs " + rpm.ToString("F0", Ic) + "; " + Needles(_gR.P.meter) + ")");
            }
            if (_gC != null && how == "physlocked")
            {
                float c = Needle(_gC.P.meter, "speed");
                Check(Mathf.Abs(c - speed) <= Mathf.Max(0.05f, Mathf.Abs(speed) * 0.01f) && Mathf.Abs(speed) > 0.5f, how + ": C (" + _gC.name + ", another car's gauge) reads the car's speed (" + c.ToString("F2", Ic) + " vs " + speed.ToString("F2", Ic) + ")");
            }
        }
    }
}
