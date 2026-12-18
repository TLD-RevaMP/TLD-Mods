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
        /// Loose gauges seen being physlocked or mounted. Each carries a GaugeWatch for good; a gauge is looked at again only
        /// when something happens to it (Dirty), never on a timer.
        private static readonly HashSet<GaugeWatch> All = new HashSet<GaugeWatch>();
        /// Gauges to look at again at the end of the frame (Flush), once the game has finished whatever it was doing to them.
        private static readonly HashSet<GaugeWatch> Dirty = new HashSet<GaugeWatch>();
        internal static long Driving => All.Count(w => w != null && w.Car != null);   // gauges in a car's list right now (the test reads it)
        internal static long GoneLeaves;   // gauges taken out of a car's list because they were destroyed (the test reads it)

        /// Physlocked or mounted. Noticed whatever LooseGauges says, so turning it back on mid-game picks up the gauges put
        /// in a car while it was off; Resolve decides whether a gauge runs.
        internal static void Track(pickupable p)
        {
            if (p == null || p.meter == null) return;
            var w = p.gameObject.GetComponent<GaugeWatch>();
            if (w == null) w = p.gameObject.AddComponent<GaugeWatch>();
            if (w.P == null) { w.P = p; w.Meter = p.meter; }
            All.Add(w);
            Dirty.Add(w);
        }

        /// LooseGauges changed (the mod settings card can do it mid-game): every gauge is looked at again.
        internal static void SettingChanged()
        {
            All.RemoveWhere(w => w == null);
            Dirty.UnionWith(All);
        }

        /// Runner.LateUpdate: the gauges something happened to this frame find their car again. Waiting for the end of
        /// the frame means the order the game does things in never matters (slotted before or after the new parent,
        /// picked up before or after the physlock lets go): by then it has done all of it. Anything later in the frame is
        /// looked at in the next one.
        internal static void Flush()
        {
            if (Dirty.Count == 0) return;
            var now = Dirty.ToArray();
            Dirty.Clear();
            // one gauge going wrong does not cost the others their turn: they are off Dirty already
            foreach (var w in now)
            {
                if (w == null) continue;
                try { Resolve(w); }
                catch (System.Exception ex) { Plugin.Log.LogWarning("gauge " + w.name + ": " + ex.Message); }
            }
        }

        private static void Resolve(GaugeWatch e)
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
            Plugin.Log.LogInfo("Gauge " + e.P.name + " now runs on " + car.name + (e.Factor != 1f ? " (slot factor x" + e.Factor + ")" : ""));
        }

        /// Out of its car's list, the dial as it was.
        private static void Leave(GaugeWatch e)
        {
            var car = e.Car;
            e.Car = null;
            if (car != null && car.meters != null) car.meters = car.meters.Where(m => m != e.Meter).ToArray();
            if (e.Factor != 1f && e.Meter != null) Scale(e.Meter, e.Factor);
            e.Factor = 1f;
        }

        /// The car a loose gauge is in: the nearest carscript above it, while it is physlocked or mounted. None while it is
        /// carried or just lying about, in one of the car's slots (the car runs it already), one of the car's own built-in
        /// gauges, or when it shows nothing a car feeds (a clock, a compass).
        private static carscript FindCar(GaugeWatch e)
        {
            var p = e.P;
            if (p.pickedUp || !HasCarReadout(e.Meter)) return null;
            var ts = p.tosave;
            bool glued = ts != null && ts.attachable != null && ts.attachable.attached;
            if (p.physlock == null && !glued) return null;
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

        /// On every gauge once it has been physlocked or mounted, and kept. Unity calls it when the gauge gets a new
        /// parent or anything above it does (picked up, slotted, glued elsewhere, moved to another car, the part it is
        /// glued on taken off the car), and when it is switched back on; it does nothing else, so a gauge left alone costs
        /// nothing.
        private sealed class GaugeWatch : MonoBehaviour
        {
            public pickupable P;
            public meterscript Meter;
            public carscript Car;
            public float Factor = 1f;

            private void OnTransformParentChanged() => Dirty.Add(this);
            private void OnEnable() => Dirty.Add(this);

            /// Destroyed in a car: out of its list at once (the car's Update would throw on it every frame).
            private void OnDestroy()
            {
                All.Remove(this);
                Dirty.Remove(this);
                if (Car != null) { Leave(this); GoneLeaves++; }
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
