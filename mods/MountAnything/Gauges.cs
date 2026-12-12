using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace MountAnything
{
    /// A gauge (speedometer, rev counter, fuel or temperature gauge: an item with a meterscript) works in a car only in
    /// one of the car's gauge slots. Physlocked in the car (on the dash, in the glovebox - mountStuff.Store) or mounted
    /// on it, it stayed dead.
    /// Every car also has a list of built-in gauges (carscript.meters) that its Update runs every frame: each needle
    /// gets its own reading (speed, fuel, temperature, revs), plus the LEDs, the odometers and the backlight. A loose
    /// gauge in a car is added to that list, and taken out again when it leaves, so the car runs it like its own.
    /// Nothing but carscript.Update reads that list (the game, RevaMP) and it isn't saved.
    /// A car's gauge slot can multiply what it feeds (carscript.kmhslottype.modifier, e.g. an mph slot). No car in the
    /// game uses one; for a car that does, the loose gauge's dial ends are divided by it, which puts the needle where
    /// the slot would.
    /// Display only: every machine works it out from its own copy of the car, nothing is sent.
    internal static class Gauges
    {
        private sealed class Entry
        {
            public pickupable P;
            public meterscript Meter;
            public carscript Car;
            public float Factor = 1f;
        }

        /// Loose gauges seen being physlocked or mounted; checked twice a second (Refresh).
        private static readonly List<Entry> Known = new List<Entry>();
        internal static long Driving;   // gauges in a car's list right now (the test reads it)
        internal static long GoneLeaves;   // gauges taken out of a car's list because they were destroyed (the test reads it)

        /// Noticed whatever LooseGauges says, so turning it back on mid-game picks up the gauges put in a car while it was
        /// off; Resolve decides whether a gauge runs.
        internal static void Track(pickupable p)
        {
            if (p == null || p.meter == null) return;
            var e = Known.FirstOrDefault(x => x.P == p);
            if (e == null) Known.Add(e = new Entry { P = p, Meter = p.meter });
            Resolve(e);
        }

        /// Called twice a second: finds each known gauge's car again (picked up, moved to another car, slotted...).
        internal static void Refresh()
        {
            Driving = 0;
            for (int i = Known.Count - 1; i >= 0; i--)
            {
                var e = Known[i];
                if (e.P == null || e.Meter == null) { Leave(e); Known.RemoveAt(i); continue; }
                Resolve(e);
                if (e.Car != null) Driving++;
                // not in a car and not on anything: forget it until it is physlocked or mounted again
                else if (e.P.physlock == null && (e.P.tosave == null || e.P.tosave.attachable == null || !e.P.tosave.attachable.attached))
                    Known.RemoveAt(i);
            }
        }

        private static void Resolve(Entry e)
        {
            var car = Plugin.LooseGauges.Value ? FindCar(e) : null;
            if (car == e.Car) return;
            if (e.Car != null)
            {
                Leave(e);
                // out of the car: needles down and the light off, as when a gauge comes out of its slot
                try { e.Meter.nullaz(); } catch { }
            }
            if (car == null) return;
            e.Car = car;
            car.meters = (car.meters ?? new meterscript[0]).Concat(new[] { e.Meter }).ToArray();
            e.Factor = SlotFactor(car);
            if (e.Factor != 1f) Scale(e.Meter, 1f / e.Factor);
            var gone = e.P.gameObject.GetComponent<GaugeGone>() ?? e.P.gameObject.AddComponent<GaugeGone>();
            gone.E = e;
            Plugin.Log.LogInfo("Gauge " + e.P.name + " now runs on " + car.name + (e.Factor != 1f ? " (slot factor x" + e.Factor + ")" : ""));
        }

        /// Out of its car's list, the dial as it was.
        private static void Leave(Entry e)
        {
            var car = e.Car;
            e.Car = null;
            if (car != null && car.meters != null) car.meters = car.meters.Where(m => m != e.Meter).ToArray();
            if (e.Factor != 1f && e.Meter != null) Scale(e.Meter, e.Factor);
            e.Factor = 1f;
            // GaugeGone stays on the gauge: Unity removes a component only at the end of the frame, so a gauge moved
            // straight to another car would get the dying one back, and its OnDestroy would take it out of the new car
        }

        /// The car a loose gauge is in: the nearest carscript above it. None while it is carried, in one of the car's
        /// slots (the car runs it already), one of the car's own built-in gauges, or when it shows nothing a car feeds
        /// (a clock, a compass).
        private static carscript FindCar(Entry e)
        {
            var p = e.P;
            if (p.pickedUp || !HasCarReadout(e.Meter)) return null;
            var ts = p.tosave;
            if (ts != null && ts.attachable != null && ts.attachable.slot != null) return null;
            var car = p.GetComponentInParent<carscript>();
            if (car == null || car.gameObject == p.gameObject) return null;
            if (car != e.Car && car.meters != null && System.Array.IndexOf(car.meters, e.Meter) >= 0) return null;   // built in
            return car;
        }

        /// The factor of the car's speedometer slot (the first gauge slot that feeds the speed, else the first one).
        private static float SlotFactor(carscript car)
        {
            var k = car.kmhmeters?.FirstOrDefault(x => x != null && x.types != null && x.types.Contains("speed")) ?? car.kmhmeters?.FirstOrDefault(x => x != null);
            return k != null && k.modifier > 0f ? k.modifier : 1f;
        }

        /// Multiplies every needle's dial ends (and offset) by f. Fed v instead of v x factor, a dial scaled by 1/factor
        /// shows the needle where the slot puts it: InverseLerp(min/k, max/k, v + off/k) = InverseLerp(min, max, k v + off).
        private static void Scale(meterscript m, float f)
        {
            if (m.mutatok == null) return;
            foreach (var n in m.mutatok)
            {
                var d = n?.mutato;
                if (d == null) continue;
                d.minValue *= f; d.maxValue *= f; d.inputValueOffset *= f;
            }
        }

        /// Shows something the car feeds: a speed, fuel, temperature or rev needle, an odometer or an LED display.
        private static bool HasCarReadout(meterscript m)
        {
            if (m.mutatok != null && m.mutatok.Any(n => n != null && (n.tipus == "speed" || n.tipus == "fuel" || n.tipus == "temp" || n.tipus == "rpm"))) return true;
            if (m.szamlapok != null && m.szamlapok.Any(c => c != null && (c.tipus == "kilometerszamlalo" || c.tipus == "napiszamlalo"))) return true;
            return m.leds != null && m.leds.Length > 0;
        }

        /// A gauge destroyed while in a car leaves its list at once (the car's Update would throw on it every frame).
        /// Added the first time the gauge goes in a car and kept: out of a car it does nothing.
        private class GaugeGone : MonoBehaviour
        {
            public Entry E;
            private void OnDestroy()
            {
                if (E != null && E.Car != null) { Leave(E); GoneLeaves++; }
            }
        }

        // physlocked: by the car's mount spaces, on a save load, or by RevaMP replaying a physlock - all through Store
        // (pickupable.PhysLock itself is a one-line setter the JIT inlines into Store, so a patch on it never runs)
        [HarmonyPatch(typeof(mountStuff), nameof(mountStuff.Store))]
        private static class StorePatch
        {
            private static void Postfix(pickupable _p)
            {
                try { if (_p != null && _p.physlock != null) Track(_p); }
                catch (System.Exception e) { Plugin.Log.LogWarning("gauge physlock: " + e.Message); }
            }
        }

        // glued or mounted (this mod, the game's glue, a save load, RevaMP's attach replay); slotted ones are skipped
        [HarmonyPatch(typeof(attachablescript), nameof(attachablescript.Attach), new[] { typeof(Transform) })]
        private static class AttachPatch
        {
            private static void Postfix(attachablescript __instance)
            {
                try { if (__instance.tosave != null) Track(__instance.tosave.P); }
                catch (System.Exception e) { Plugin.Log.LogWarning("gauge attach: " + e.Message); }
            }
        }
    }
}
