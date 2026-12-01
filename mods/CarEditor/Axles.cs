using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CarEditor
{
    /// Axles added to a car, with real hub slots: rims and tyres go on them as on the stock ones, wear, come off, are saved.
    ///
    /// A wheel of the game is two siblings under the car: the WheelCollider (with its wheelgraphicsscript: W, T, slot) and
    /// the graphic T that holds the hub slot (partslotscript, where the rim is bolted). An added wheel copies a stock
    /// wheel's two (built inactive, the copy's mounted rim and tyre taken out, its random part spawning off), placed as the
    /// LAST children of the car, so nothing the game or RevaMP counts by index moves: the car's part slots
    /// (tosaveitemscript.partslotscripts) get the new slots appended, its colliders (carscript.cols, glued items' index)
    /// and wheels (RevaMP's tuning and copies' wheels) get them at the end.
    ///
    /// Built while the game builds the car (RevaMP's object data, before the game numbers the slots and puts saved parts
    /// in them): the game then does the rest (slot ids, colliders, wheel lists in carscript.Start). Added at runtime (the
    /// panel, or another player's change arriving): the same steps by hand.
    internal static class Axles
    {
        /// 30 added axles: 60 wheels and the stock ones within RevaMP's 64 per car (its copies' wheels, its car tuning).
        public const int MaxAdded = 30;
        internal const string Prefix = "CarEd_";

        internal sealed class BuiltWheel
        {
            public WheelCollider W; public wheelgraphicsscript G; public GameObject Col, Gfx; public BoxCollider Box;
            public readonly List<partslotscript> Slots = new List<partslotscript>(); public partslotscript Hub; public int Side;
        }

        internal sealed class BuiltAxle { public readonly List<BuiltWheel> Wheels = new List<BuiltWheel>(); public AxleSpec Spec; public bool Removed; }

        private static readonly Dictionary<carscript, List<BuiltAxle>> Built = new Dictionary<carscript, List<BuiltAxle>>();

        internal static List<BuiltAxle> Of(carscript car)
        {
            if (car == null) return new List<BuiltAxle>();
            if (!Built.TryGetValue(car, out var l)) Built[car] = l = new List<BuiltAxle>();
            return l;
        }

        /// The car's save script. carscript.tosave is only set in the car's Start, after the game numbers the slots.
        internal static tosaveitemscript Ts(carscript car) => car.tosave != null ? car.tosave : car.GetComponent<tosaveitemscript>();

        internal static bool IsAdded(WheelCollider w) => w != null && w.name.StartsWith(Prefix);

        /// The car's added axles made to match the spec: extra ones off the end, the rest updated, missing ones added.
        internal static void Apply(carscript car, CarSpec spec, bool building)
        {
            var have = Of(car);
            have.RemoveAll(a => a.Wheels.Any(w => w.Col == null));
            while (have.Count > spec.Axles.Count) RemoveLast(car);
            for (int i = 0; i < have.Count; i++) Update(car, have[i], spec.Axles[i]);
            for (int i = have.Count; i < spec.Axles.Count; i++)
            {
                if (!Add(car, spec.Axles[i], building)) break;
                if ((spec.Axles[i].Roles & Roles.Removed) != 0) Hide(car, have[have.Count - 1]);
            }
            SyncDrivenSlots(car);
        }

        /// A new axle's spec copied from a stock axle, placed behind `behind` (or the rearmost axle).
        internal static AxleSpec NewSpec(carscript car, byte roles, int template)
        {
            var cw = CarWheels.Of(car);
            int axles = cw.AxleNames.Length;
            template = Mathf.Clamp(template, 0, axles - 1);
            var ws = cw.OnAxle(template).ToList();
            var r = ws.FirstOrDefault(w => w.Side > 0) ?? ws[0];
            var p = car.transform.InverseTransformPoint(r.W.transform.position);
            float radius = Mathf.Max(0.25f, r.W.radius);
            // behind every axle there is (stock and added): one wheel's width of space between tyres
            float rearmost = cw.Wheels.Min(w => car.transform.InverseTransformPoint(w.W.transform.position).z);
            foreach (var a in Of(car)) if (!a.Removed) rearmost = Mathf.Min(rearmost, a.Spec.Z);
            return new AxleSpec { Roles = roles, Template = (sbyte)template, Z = rearmost - (2f * radius + 0.15f), Y = p.y, Half = Mathf.Abs(p.x), Sus = r.W.suspensionDistance };
        }

        // ------------------------------------------------------------------ add

        private static bool Add(carscript car, AxleSpec spec, bool building)
        {
            var have = Of(car);
            int index = have.Count;
            var cw = CarWheels.Of(car);
            int t = Mathf.Clamp(spec.Template, 0, Mathf.Max(0, cw.AxleNames.Length - 1));
            var stock = cw.OnAxle(t).ToList();
            if (stock.Count == 0) { Plugin.Log.LogWarning($"{car.name}: no stock axle {t} to copy for added axle {index}"); return false; }
            var axle = new BuiltAxle { Spec = spec.Clone() };
            var sides = stock.Any(w => w.Side != 0) ? new[] { -1, 1 } : new[] { 0 };
            foreach (int side in sides)
            {
                var tmpl = stock.FirstOrDefault(w => w.Side == side) ?? stock.FirstOrDefault(w => w.Side == -side) ?? stock[0];
                var bw = BuildWheel(car, tmpl.W, Prefix + "A" + index + (side < 0 ? "L" : side > 0 ? "R" : "C"), side);
                if (bw == null) { foreach (var w in axle.Wheels) Destroy(w); return false; }
                axle.Wheels.Add(bw);
            }
            have.Add(axle);
            Place(car, axle, spec);
            Register(car, axle, building);
            Plugin.Log.LogInfo($"{car.name}: added axle {index} ({RolesText(spec.Roles)}) from stock axle {t}, {axle.Wheels.Count} wheels, {axle.Wheels.Sum(w => w.Slots.Count)} slots{(building ? " (built with the car)" : "")}");
            return true;
        }

        private static BuiltWheel BuildWheel(carscript car, WheelCollider tmplW, string name, int side)
        {
            var tg = tmplW.GetComponent<wheelgraphicsscript>();
            if (tg == null || tg.T == null) { Plugin.Log.LogWarning($"{car.name}: wheel {tmplW.name} has no wheel graphics to copy"); return null; }
            // built inside an inactive holder: nothing in the copies wakes up (Awake) before it is cleaned
            var holder = new GameObject("CarEd_holder"); holder.SetActive(false);
            try
            {
                var col = Object.Instantiate(tmplW.gameObject, holder.transform, false);
                var gfx = Object.Instantiate(tg.T.gameObject, holder.transform, false);
                col.name = name; gfx.name = name + "ROT";
                // a copy of a mounted rim and tyre (items of their own) must not come along: only the hub
                foreach (var it in gfx.GetComponentsInChildren<tosaveitemscript>(true)) if (it != null && it.gameObject != gfx) Object.DestroyImmediate(it.gameObject);
                foreach (var it in col.GetComponentsInChildren<tosaveitemscript>(true)) if (it != null && it.gameObject != col) Object.DestroyImmediate(it.gameObject);
                foreach (Transform ch in col.transform.Cast<Transform>().ToList()) Object.DestroyImmediate(ch.gameObject);   // a collider has nothing of its own under it
                var bw = new BuiltWheel { Col = col, Gfx = gfx, W = col.GetComponent<WheelCollider>(), G = col.GetComponent<wheelgraphicsscript>(), Side = side };
                // the stock hub slot's place in the copy
                string path = tg.slot != null ? PathFrom(tg.T, tg.slot.transform) : null;
                int k = 0;
                foreach (var s in gfx.GetComponentsInChildren<partslotscript>(true))
                {
                    s.parts.Clear();
                    s.randomParts = new List<partslotscript.randomPart>(); s.enableSpawnProperPart = false;
                    s.properPart = null; s.randomTypeToStart = null; s.tempStartPart = null; s.setid = false; s.id = 0;
                    s.tosaveitem = Ts(car);
                    s.name = name + "Slot" + (k++ == 0 ? "" : k.ToString());
                    bw.Slots.Add(s);
                }
                bw.Hub = path != null ? gfx.transform.Find(path)?.GetComponent<partslotscript>() : bw.Slots.FirstOrDefault();
                if (bw.Hub == null) bw.Hub = bw.Slots.FirstOrDefault();
                bw.G.W = bw.W; bw.G.T = gfx.transform; bw.G.slot = bw.Hub; bw.G.car = car; bw.G.W2 = null;
                // under the car, after everything it had: the collider, then its graphic
                col.transform.SetParent(car.transform, false);
                gfx.transform.SetParent(car.transform, false);
                col.transform.localRotation = Quaternion.Inverse(car.transform.rotation) * tmplW.transform.rotation;
                gfx.transform.localRotation = Quaternion.Inverse(car.transform.rotation) * tg.T.rotation;
                return bw;
            }
            finally { Object.Destroy(holder); }
        }

        private static string PathFrom(Transform root, Transform t)
        {
            var parts = new List<string>();
            for (var x = t; x != null && x != root; x = x.parent) parts.Insert(0, x.name);
            return parts.Count > 0 ? string.Join("/", parts) : null;
        }

        /// The game's lists. Built with the car: the slots and roles only (the game numbers the slots, lists the
        /// colliders and builds its wheel lists from the roles in carscript.Start). Added to a running car: everything.
        private static void Register(carscript car, BuiltAxle axle, bool building)
        {
            var ts = Ts(car);
            bool running = !building && car.whColliders != null && car.whColliders.Count > 0;
            foreach (var bw in axle.Wheels)
            {
                foreach (var s in bw.Slots)
                {
                    ts.partslotscripts.Add(s);
                    if (!building) s.SetID(ts, ts.partslotscripts.Count - 1);   // numbered as the game numbers it (and its FStart)
                }
                SetRoles(car, bw, axle.Spec.Roles);
                if (!running) continue;
                // carscript.WheelColliderLockInit's steps for one wheel: allWH, its lock box, allWG — three parallel lists
                if (!car.allWH.Contains(bw.W)) car.allWH.Add(bw.W);
                var box = new GameObject().AddComponent<BoxCollider>();
                box.transform.parent = bw.W.transform.parent;
                car.whColliders.Add(box); car.allWG.Add(bw.G); bw.Box = box;
                box.gameObject.SetActive(car.whlocked);
                bw.Col.SetActive(!car.whlocked);
                // the car's colliders, in the order a rebuild would list them (this wheel's two are the last children)
                foreach (var c in bw.Col.GetComponentsInChildren<Collider>(true)) if (!car.cols.Contains(c)) car.cols.Add(c);
                foreach (var c in bw.Gfx.GetComponentsInChildren<Collider>(true)) if (!car.cols.Contains(c)) car.cols.Add(c);
            }
            if (running) car.UpdWheelLockSize();
            if (car.RB != null) car.RB.WakeUp();
        }

        private static void Place(carscript car, BuiltAxle axle, AxleSpec spec)
        {
            foreach (var bw in axle.Wheels)
            {
                bw.Col.transform.localPosition = new Vector3(bw.Side * Mathf.Max(0f, spec.Half), spec.Y, spec.Z);
                bw.W.suspensionDistance = Mathf.Clamp(spec.Sus, 0f, 3f);
            }
            axle.Spec = spec.Clone();
            if (car.RB != null) car.RB.WakeUp();
        }

        private static void Update(carscript car, BuiltAxle axle, AxleSpec spec)
        {
            bool removed = (spec.Roles & Roles.Removed) != 0;
            if (removed) { if (!axle.Removed) Hide(car, axle); axle.Spec = spec.Clone(); return; }
            if (axle.Removed) Show(car, axle);
            Place(car, axle, spec);
            foreach (var bw in axle.Wheels) SetRoles(car, bw, spec.Roles);
        }

        /// A removed axle that isn't the last: what is on its hubs falls off, it leaves the game's wheel lists and is hidden,
        /// but its slots stay in the car's list (empty), so every later slot keeps its number for saves and other players.
        private static void Hide(carscript car, BuiltAxle axle)
        {
            foreach (var bw in axle.Wheels)
            {
                foreach (var s in bw.Slots) while (s != null && s.hasPart()) { if (!s.UnCraft(true)) break; }
                SetRoles(car, bw.W, 0);
                if (car.DrivenWheelSlots != null) car.DrivenWheelSlots.Remove(bw.Hub);
                int i = car.allWH.IndexOf(bw.W);
                if (i >= 0)
                {
                    car.allWH.RemoveAt(i);
                    if (i < car.allWG.Count) car.allWG.RemoveAt(i);
                    if (i < car.whColliders.Count) { var box = car.whColliders[i]; car.whColliders.RemoveAt(i); if (box != null) Object.Destroy(box.gameObject); }
                }
                bw.Box = null;
                bw.Col.SetActive(false); bw.Gfx.SetActive(false);   // its colliders stay in car.cols: a rebuild lists inactive ones too
            }
            axle.Removed = true;
            if (car.RB != null) car.RB.WakeUp();
        }

        /// A removed axle put back (an axle of the same kind added again): shown, and in the game's wheel lists again.
        private static void Show(carscript car, BuiltAxle axle)
        {
            bool running = car.whColliders != null && car.whColliders.Count > 0;
            foreach (var bw in axle.Wheels)
            {
                bw.Col.SetActive(true); bw.Gfx.SetActive(true);
                if (!running || car.allWH.Contains(bw.W)) continue;
                car.allWH.Add(bw.W);
                var box = new GameObject().AddComponent<BoxCollider>();
                box.transform.parent = bw.W.transform.parent;
                car.whColliders.Add(box); car.allWG.Add(bw.G); bw.Box = box;
                box.gameObject.SetActive(car.whlocked);
                bw.Col.SetActive(!car.whlocked);
            }
            if (running) car.UpdWheelLockSize();
            axle.Removed = false;
        }

        // ------------------------------------------------------------------ roles

        private static void Role(ref List<WheelCollider> list, WheelCollider w, bool on)
        {
            if (on) { if (list == null) list = new List<WheelCollider>(); if (!list.Contains(w)) list.Add(w); }
            else if (list != null) list.Remove(w);
        }

        private static void SetRoles(carscript car, BuiltWheel bw, byte roles) => SetRoles(car, bw.W, roles);

        /// A wheel's roles in the car's lists (the same lists RevaMP's car tuning syncs). A wheel no longer driven gets no
        /// more torque (the game only writes driven wheels' torque).
        internal static void SetRoles(carscript car, WheelCollider w, byte roles)
        {
            roles &= Roles.All;
            bool wasDriven = car.WHDriven != null && car.WHDriven.Contains(w);
            Role(ref car.WHDriven, w, (roles & Roles.Driven) != 0);
            Role(ref car.WHSteer, w, (roles & Roles.Steer) != 0);
            Role(ref car.WHInvSteer, w, (roles & Roles.InvSteer) != 0);
            Role(ref car.WHBrakeOnly, w, (roles & Roles.Brake) != 0);
            Role(ref car.WHHandBrake, w, (roles & Roles.HandBrake) != 0);
            if (wasDriven && (roles & Roles.Driven) == 0) w.motorTorque = 0f;
            if ((roles & Roles.Steer) == 0 && (roles & Roles.InvSteer) == 0) w.steerAngle = 0f;
        }

        internal static byte RolesOf(carscript car, WheelCollider w)
        {
            bool In(List<WheelCollider> l) => l != null && l.Contains(w);
            return (byte)((In(car.WHDriven) ? Roles.Driven : 0) | (In(car.WHSteer) ? Roles.Steer : 0) | (In(car.WHInvSteer) ? Roles.InvSteer : 0) |
                          (In(car.WHBrakeOnly) ? Roles.Brake : 0) | (In(car.WHHandBrake) ? Roles.HandBrake : 0));
        }

        internal static string RolesText(byte r)
        {
            var l = new List<string>();
            if ((r & Roles.Steer) != 0) l.Add("steers"); if ((r & Roles.InvSteer) != 0) l.Add("steers opposite");
            if ((r & Roles.Driven) != 0) l.Add("powered"); if ((r & Roles.Brake) != 0) l.Add("brakes"); if ((r & Roles.HandBrake) != 0) l.Add("handbrake");
            return l.Count == 0 ? "free rolling" : string.Join(", ", l);
        }

        /// The game splits the engine's torque between the driven wheels whose slot holds a wheel (DrivenWheelSlots): the
        /// list follows which wheels are driven now (a stock axle made powered, an added powered axle).
        internal static void SyncDrivenSlots(carscript car)
        {
            if (car == null || car.WHDriven == null) return;
            var want = new List<partslotscript>();
            foreach (var g in car.GetComponentsInChildren<wheelgraphicsscript>(true))
                if (g != null && g.W != null && g.slot != null && g.car == car && car.WHDriven.Contains(g.W) && !want.Contains(g.slot)) want.Add(g.slot);
            if (want.Count == 0) return;   // a car whose driven wheels have no slots of their own (a bike): the game's list stays
            if (car.DrivenWheelSlots != null && car.DrivenWheelSlots.Count == want.Count && want.All(car.DrivenWheelSlots.Contains)) return;
            car.DrivenWheelSlots = want;
        }

        // ------------------------------------------------------------------ remove

        /// The last added axle's hub slots hold nothing: it can come off.
        internal static bool LastIsEmpty(carscript car, out string why)
        {
            var have = Of(car); why = null;
            if (have.Count == 0) { why = "no added axle"; return false; }
            var parts = have[have.Count - 1].Wheels.SelectMany(w => w.Slots).Where(s => s != null && s.hasPart()).Select(s => s.part().name.Replace("(Clone)", "")).ToList();
            if (parts.Count > 0) { why = "take off " + string.Join(", ", parts) + " first"; return false; }
            return true;
        }

        private static void RemoveLast(carscript car)
        {
            var have = Of(car);
            var axle = have[have.Count - 1];
            have.RemoveAt(have.Count - 1);
            var ts = Ts(car);
            foreach (var bw in axle.Wheels)
            {
                foreach (var s in bw.Slots)
                {
                    if (s == null) continue;
                    while (s.hasPart()) { if (!s.UnCraft(true)) break; }   // a copy behind its owner: what is still on falls off
                    ts.partslotscripts.Remove(s);
                }
                SetRoles(car, bw.W, 0);
                if (car.DrivenWheelSlots != null) car.DrivenWheelSlots.Remove(bw.Hub);
                int i = car.allWH.IndexOf(bw.W);
                if (i >= 0)
                {
                    car.allWH.RemoveAt(i);
                    if (i < car.allWG.Count) car.allWG.RemoveAt(i);
                    if (i < car.whColliders.Count) { var box = car.whColliders[i]; car.whColliders.RemoveAt(i); if (box != null) Object.Destroy(box.gameObject); }
                }
                if (car.cols != null) car.cols.RemoveAll(c => c == null || c.transform.IsChildOf(bw.Col.transform) || c.transform.IsChildOf(bw.Gfx.transform));
                Destroy(bw);
            }
            Plugin.Log.LogInfo($"{car.name}: added axle {have.Count} taken off");
        }

        private static void Destroy(BuiltWheel bw)
        {
            if (bw.Col != null) Object.Destroy(bw.Col);
            if (bw.Gfx != null) Object.Destroy(bw.Gfx);
        }
    }
}
