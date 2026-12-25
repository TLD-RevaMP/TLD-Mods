using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace CarUpgrades
{
    internal enum Kind { RaceCarb, Turbo, Blower, Coilover, Lsd, Locker, SwitchLocker, DiffSwitch, BrakeSport, BrakeRace }

    internal sealed class PartDef
    {
        public int Id; public string Key, Name; public Kind Kind; public float Mass;
        public string Fits;                          // for the hover line
        public string Tag => "cup." + Key;
        public bool IsDiff => Kind == Kind.Lsd || Kind == Kind.Locker || Kind == Kind.SwitchLocker;
        public bool IsIntake => Kind == Kind.RaceCarb || Kind == Kind.Turbo || Kind == Kind.Blower;
        public bool IsBrake => Kind == Kind.BrakeSport || Kind == Kind.BrakeRace;
    }

    /// The mod's own items and the slots they go into (M1: the Lada 2105 off-road set).
    ///  - Items are registered as game items (ids 9500+, never renumbered): the game saves, spawns and fits them, and
    ///    TLD Revamp shares them. Each is a copy of the game's dashboard ornament (Attachable06: pickup, save, attach,
    ///    mass, one box collider) with its looks replaced by our model (Models.cs).
    ///  - Slots are added to the prefabs that take the parts (the engine, the car), appended last to the prefab's slot list
    ///    so the game's own slot numbers never move. The prefab is cloned whole into an inactive holder first (a runtime
    ///    child of a prefab asset would die with the scene) and the database points at the clone; the database fills
    ///    itself again on every scene load, so built clones are reused.
    [HarmonyPatch]
    internal static class Items
    {
        internal const int FirstId = 9500, LastId = 9599;
        internal static bool IsOurs(int prefabId) => prefabId >= FirstId && prefabId <= LastId;

        internal const int LadaEngine = 155;        // Car05Engine (Lada 2105)
        internal static readonly int[] LadaCars = { 153, 154 };   // Car05, Car05Full

        static readonly PartDef[] Base =
        {
            new PartDef { Id = 9502, Key = "coilover.lada", Name = "Adjustable coilover", Kind = Kind.Coilover, Mass = 5f, Fits = "any supported car, any wheel" },
            new PartDef { Id = 9506, Key = "difflockswitch", Name = "Diff lock switch", Kind = Kind.DiffSwitch, Mass = 0.3f, Fits = "any car's dashboard (glue it on)" },
            new PartDef { Id = 9507, Key = "brakes.sport.lada", Name = "Sport brake kit", Kind = Kind.BrakeSport, Mass = 9f, Fits = "any supported car, one axle (front or rear)" },
            new PartDef { Id = 9508, Key = "brakes.race.lada", Name = "Race brake kit", Kind = Kind.BrakeRace, Mass = 11f, Fits = "any supported car, one axle (front or rear)" },
        };
        internal static readonly PartDef[] Defs = Base.Concat(Intakes.All.Select(Intakes.Part)).Concat(Families.DiffDefs()).OrderBy(d => d.Id).ToArray();
        internal static PartDef Def(int id) { foreach (var d in Defs) if (d.Id == id) return d; return null; }

        // slot names (the effects find their slots by these)
        internal const string SlotCarb = "CupSlot_carb", SlotTurbo = "CupSlot_turbo", SlotDiff = "CupSlot_diff", SlotCoil = "CupSlot_coil_";
        internal const string TagBrake = "cup.brake.lada", SlotBrake = "CupSlot_brake_";

        private const int BaseId = 59;               // Attachable06, a dashboard ornament
        private const string SlotSourceName = "RadioSlotCollider";
        private static GameObject _holder;
        private static readonly Dictionary<GameObject, GameObject> Built = new Dictionary<GameObject, GameObject>();
        private static readonly Dictionary<int, GameObject> Parts = new Dictionary<int, GameObject>();
        internal static bool Registered;

        [HarmonyPatch(typeof(itemdatabase), "Awake")]
        [HarmonyPostfix]
        private static void AfterDatabase(itemdatabase __instance)
        {
            try { Register(__instance); }
            catch (Exception e) { Plugin.Log.LogError("Car Upgrades: registering failed: " + e); }
        }

        /// Car 11 Fix drives with its own copy of the complete Countach and always puts that copy back in the database: the
        /// engine in it gets its places here. It makes the copy as the database fills or as the world starts, so both are covered.
        [HarmonyPatch(typeof(mainscript), "Awake")]
        [HarmonyPostfix, HarmonyPriority(Priority.Last), HarmonyAfter("anonymoustld.lamborghinifixes")]
        private static void AfterOtherMods()
        {
            try
            {
                var db = itemdatabase.s; if (!Registered || db == null || db.items == null) return;
                var src = SlotSource(db); if (src == null) return;
                foreach (var g in db.items.Where(g => g != null && g.scene.IsValid() && !Built.ContainsValue(g) && g.GetComponent<carscript>() != null).Distinct().ToList()) AddEngineSlots(g, src);
            }
            catch (Exception e) { Plugin.Log.LogError("Car Upgrades: other mods' cars: " + e); }
        }

        private static partslotscript SlotSource(itemdatabase db) =>
            db.items[154] != null ? db.items[154].GetComponentsInChildren<partslotscript>(true).FirstOrDefault(s => s.name == SlotSourceName) : null;

        private static GameObject Holder()
        {
            if (_holder == null) { _holder = new GameObject("CarUpgradesPrefabs"); _holder.SetActive(false); UnityEngine.Object.DontDestroyOnLoad(_holder); }
            return _holder;
        }

        private static void Register(itemdatabase db)
        {
            if (db.items == null || db.items.Length <= 160) return;
            if (db.items.Length <= LastId) Array.Resize(ref db.items, LastId + 1);
            var basePrefab = db.items[BaseId];
            var look = db.items[LadaEngine];
            foreach (var d in Defs)
            {
                if (!Parts.TryGetValue(d.Id, out var p) || p == null) Parts[d.Id] = p = MakePart(basePrefab, d, look, db);
                db.items[d.Id] = p;
            }
            var src = SlotSource(db);
            if (src == null) { Plugin.Log.LogError("Car Upgrades: no slot to copy (" + SlotSourceName + " on item 154): the parts can't be fitted"); return; }
            foreach (var id in Intakes.EngineIds) if (id < db.items.Length) Swap(db, id, g => AddEngineSlots(g, src));
            foreach (var c in Families.AllCars) if (c < db.items.Length && db.items[c] != null && db.items[c].GetComponent<carscript>() != null) { var fam = Families.Of(c); Swap(db, c, g => AddCarSlots(g, src, fam)); }
            Registered = true; AfterOtherMods();
        }

        /// The database's prefab for `id`, cloned once with `build` applied; every alias of the original points at the clone.
        private static void Swap(itemdatabase db, int id, Action<GameObject> build)
        {
            var original = db.items[id]; if (original == null || Built.ContainsValue(original)) return;
            if (!Built.TryGetValue(original, out var clone) || clone == null)
            {
                clone = UnityEngine.Object.Instantiate(original, Holder().transform, false);
                clone.name = original.name;
                build(clone);
                Built[original] = clone;
            }
            for (int i = 0; i < db.items.Length; i++) if (db.items[i] == original) db.items[i] = clone;
        }

        // ------------------------------------------------------------------ parts

        private static GameObject MakePart(GameObject basePrefab, PartDef d, GameObject look, itemdatabase db)
        {
            var g = UnityEngine.Object.Instantiate(basePrefab, Holder().transform, false);
            g.name = "carupgrades_" + d.Key;
            var save = g.GetComponent<tosaveitemscript>();
            save.id = d.Id;
            save.searchtags = new List<string>(save.searchtags ?? new List<string>()) { "car upgrades", d.Name.ToLowerInvariant() };
            // the ornament's looks go; its collider is resized to our model
            foreach (var r in g.GetComponentsInChildren<MeshRenderer>(true).ToList())
            {
                var mf = r.GetComponent<MeshFilter>(); if (mf != null) UnityEngine.Object.DestroyImmediate(mf);
                UnityEngine.Object.DestroyImmediate(r);
            }
            var model = Models.Loose(d, look);
            model.transform.SetParent(g.transform, false);
            var box = g.GetComponentInChildren<BoxCollider>(true);
            if (box != null)
            {
                var b = Bounds(model, g.transform);
                box.transform.localPosition = Vector3.zero; box.transform.localRotation = Quaternion.identity; box.transform.localScale = Vector3.one;
                box.center = b.center; box.size = Vector3.Max(b.size, Vector3.one * 0.04f);
            }
            var att = g.GetComponent<attachablescript>();
            att.tipus = new[] { d.IsDiff ? Families.DiffTag : d.IsBrake ? TagBrake : d.Tag };
            att.maintipus = new string[0];
            bool glue = d.Kind == Kind.DiffSwitch;
            att.onlyToSlot = !glue; att.ignoreSlots = glue; att.parentAtAttach = true;
            var rb = g.GetComponent<Rigidbody>(); if (rb != null) rb.mass = d.Mass;
            // the game's own knobs and switches (cloned from the radio): scroll to tune, click to switch, saved and shared as
            // the game's usables
            var radio = db.items.Length > 39 ? db.items[39] : null;
            var vol = radio != null ? radio.GetComponentsInChildren<usablescript>(true).FirstOrDefault(u => u.name == "RadioColVolume") : null;
            var amfm = radio != null ? radio.GetComponentsInChildren<usablescript>(true).FirstOrDefault(u => u.name == "RadioAMFMChange") : null;
            if (d.Kind == Kind.Coilover && vol != null)
            {
                Knob(g, vol, Knobs.Height, model.transform.Find("adjuster ring"), new Vector3(0, -0.077f, 0), new Vector3(0.105f, 0.022f, 0.105f), 0f, 12f, 4f);
                Knob(g, vol, Knobs.Stiffness, model.transform.Find("top mount"), new Vector3(0, 0.158f, 0), new Vector3(0.11f, 0.02f, 0.11f), 1f, 10f, 5f);
            }
            if (d.Kind == Kind.DiffSwitch && amfm != null)
            {
                var u = Usable(g, amfm, Knobs.Switch, new Vector3(-0.012f, 0, 0.02f), new Vector3(0.03f, 0.035f, 0.03f));
                u.turnable = true; u.maxTurnState = 1; u.currentTurnState = 0;
            }
            g.AddComponent<CupPart>().Def = d;
            g.AddComponent<CupPartLive>();
            Plugin.Log.LogInfo($"Car Upgrades: {d.Name}: item {d.Id}");
            return g;
        }

        private static usablescript Usable(GameObject g, usablescript src, string name, Vector3 at, Vector3 size)
        {
            var go = UnityEngine.Object.Instantiate(src.gameObject, g.transform, false);
            go.name = name;
            foreach (var ch in go.transform.Cast<Transform>().ToList()) UnityEngine.Object.DestroyImmediate(ch.gameObject);
            go.transform.localPosition = at; go.transform.localRotation = Quaternion.identity; go.transform.localScale = Vector3.one;
            var box = go.GetComponent<BoxCollider>(); if (box != null) { box.center = Vector3.zero; box.size = size; }
            var u = go.GetComponent<usablescript>();
            var save = g.GetComponent<tosaveitemscript>();
            if (save.usables == null) save.usables = new List<usablescript>();
            save.usables.Add(u);
            return u;
        }

        private static void Knob(GameObject g, usablescript src, string name, Transform turn, Vector3 at, Vector3 size, float min, float max, float start)
        {
            var u = Usable(g, src, name, at, size);
            u.tuneAble = true; u.tunedFloatMin = min; u.tunedFloatMax = max; u.tuneStep = 1f; u.tuneSpeed = 3f;
            u.tunedFloat = start; u.tempTunedFloat = start;
            u.tuneRot = turn; u.closedRot = Vector3.zero; u.openRot = new Vector3(0f, 330f, 0f);
        }

        internal static Bounds Bounds(GameObject g, Transform space)
        {
            var inv = space.worldToLocalMatrix; bool any = false; var b = new Bounds();
            foreach (var mf in g.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var m = inv * mf.transform.localToWorldMatrix; var lb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var p = m.MultiplyPoint3x4(lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
                }
            }
            return b;
        }

        // ------------------------------------------------------------------ slots

        private static partslotscript AddSlot(GameObject owner, Transform parent, partslotscript src, string name, Vector3 local, Vector3 size, string tag)
        {
            var save = owner.GetComponent<tosaveitemscript>();
            var go = UnityEngine.Object.Instantiate(src.gameObject, parent, false);
            go.name = name;
            foreach (var ch in go.transform.Cast<Transform>().ToList()) UnityEngine.Object.DestroyImmediate(ch.gameObject);
            go.transform.localPosition = local; go.transform.localRotation = Quaternion.identity; go.transform.localScale = Vector3.one;
            foreach (var c in go.GetComponents<Collider>().ToList()) if (!(c is BoxCollider)) UnityEngine.Object.DestroyImmediate(c);
            var box = go.GetComponent<BoxCollider>() ?? go.AddComponent<BoxCollider>();
            box.center = Vector3.zero; box.size = size;
            box.enabled = false; go.AddComponent<CupPlace>();   // the box never stands in the way of the game's own aim (Mounting.cs finds the place)
            var slot = go.GetComponent<partslotscript>();
            var t = new GameObject(name + "_T").transform; t.SetParent(go.transform, false);
            var dt = new GameObject(name + "_DT").transform; dt.SetParent(go.transform, false);
            slot.T = t; slot.DT = dt;
            slot.tosaveitem = save; slot.pick = save != null ? save.GetComponent<pickupable>() : null;
            slot.tipus = new[] { tag }; slot.maintipus = new string[0];
            slot.parts = new List<attachablescript>(); slot.usables = new List<usablescript>(); slot.S = new List<mainscript.partstuff>();
            slot.randomParts = new List<partslotscript.randomPart>(); slot.enableSpawnProperPart = false; slot.properPart = null; slot.InstalledG = null;
            slot.attachTarget = false; slot.cantCraft = false; slot.cantUnCraft = false; slot.tempStartPart = null; slot.randomTypeToStart = null;
            if (save.partslotscripts == null) save.partslotscripts = new List<partslotscript>();
            slot.id = save.partslotscripts.Count;
            save.partslotscripts.Add(slot);
            return slot;
        }

        private static void AddEngineSlots(GameObject g, partslotscript src)
        {
            foreach (var e in g.GetComponentsInChildren<enginescript>(true))
            {
                var es = e.GetComponent<tosaveitemscript>(); if (es == null) continue;
                foreach (var i in Intakes.For(es.id))   // the table's order: a race carburettor's slot first, always the same on every machine
                    if (e.transform.Find(i.SlotName) == null) AddSlot(e.gameObject, e.transform, src, i.SlotName, i.Slot, i.SlotSize, i.Tag);
            }
        }

        private static void AddCarSlots(GameObject g, partslotscript src, Family fam)
        {
            AddEngineSlots(g, src);   // the engine inside a full car
            if (g.GetComponent<carscript>() == null || g.transform.Find(SlotDiff) != null) return;
            g.AddComponent<CupCar>();
            var wheels = g.GetComponentsInChildren<WheelCollider>(true).Where(w => w.radius >= 0.15f).ToList();
            foreach (var w in wheels)
            {
                var wl = g.transform.InverseTransformPoint(w.transform.position); var at = Geometry.CoilSlot(wl, w);
                // the Lada 2105's front: full length, up to the tower's crown, where its mount sits. Everywhere else the
                // coilover is as long as the car's inner wing allows, its lower eye at the hub
                float hub = at.y - Geometry.CoilBelowSlot, s = 1f;
                if (!(Geometry.FullCoils(g.GetComponent<tosaveitemscript>()?.id ?? -1) && wl.z > 0f))
                { s = Geometry.FitCoil(g, wl, hub, out float inboard); at.x = wl.x - Mathf.Sign(wl.x) * inboard; }
                var slot = AddSlot(g, g.transform, src, SlotCoil + w.name, at, new Vector3(0.11f, 0.34f, 0.11f), "cup.coilover.lada");
                if (slot != null) (slot.gameObject.GetComponent<CupCoilSlot>() ?? slot.gameObject.AddComponent<CupCoilSlot>()).Length = s;   // CupSuspension shortens what is fitted here
            }
            // the diff at the family's driven axle (front-wheel-drive cars: its place in the gearbox, reached from below)
            var driven = wheels.Select(w => (P: g.transform.InverseTransformPoint(w.transform.position), W: w)).Where(w => (w.P.z > 0f) == fam.FrontDriven).ToList();
            if (driven.Count > 0)
            {
                var at = Geometry.DiffSlot(g, driven, fam.FrontDriven); var eng = g.GetComponent<carscript>().EngineSlot; var ep = eng != null ? g.transform.InverseTransformPoint(eng.transform.position) : (Vector3?)null;
                CupLinkGeo.Measure(g, wheels, at, ep);
                var ds = AddSlot(g, g.transform, src, SlotDiff, at, new Vector3(0.3f, 0.22f, 0.24f), Families.DiffTag);
                if (ds != null && !fam.FrontDriven && ep != null && ep.Value.z < at.z) ds.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);   // the engine behind the axle: the pinion points to it
            }
            // brake kits: one per axle, its slot behind the left hub of that axle (reached with that wheel off)
            foreach (var front in new[] { true, false })
            {
                var left = wheels.Where(w => (g.transform.InverseTransformPoint(w.transform.position).z > 0f) == front && g.transform.InverseTransformPoint(w.transform.position).x < 0f).FirstOrDefault();
                if (left == null) continue;
                AddSlot(g, g.transform, src, SlotBrake + (front ? "F" : "R"), Geometry.BrakeSlot(g.transform.InverseTransformPoint(left.transform.position), left), new Vector3(0.12f, 0.2f, 0.2f), TagBrake);
            }
        }

        /// Tests only: the table was read again from a file. New models on the item prefabs, slots moved, on what is loaded too.
        internal static int Reread(List<Intake> all)
        {
            Intakes.All = all; var db = itemdatabase.s; int n = 0;
            foreach (var i in all)
            {
                if (!Parts.TryGetValue(i.Id, out var p) || p == null) continue;
                foreach (var ch in p.transform.Cast<Transform>().Where(c => c.name.StartsWith("CupModel_")).ToList()) UnityEngine.Object.DestroyImmediate(ch.gameObject);
                Models.Loose(Intakes.Part(i), db.items[LadaEngine]).transform.SetParent(p.transform, false); n++;
            }
            foreach (var e in Resources.FindObjectsOfTypeAll<enginescript>())
            {
                var es = e.GetComponent<tosaveitemscript>(); if (es == null) continue;
                foreach (var i in Intakes.For(es.id)) { var s = e.transform.Find(i.SlotName); if (s != null) s.localPosition = i.Slot; }
            }
            return n;
        }

        /// One intake per engine: the carb slot refuses while the turbo slot holds a part, and the other way round.
        [HarmonyPatch(typeof(partslotscript), nameof(partslotscript.CanCraft))]
        [HarmonyPostfix]
        private static void OneIntake(partslotscript __instance, ref bool __result)
        {
            if (!__result || __instance == null) return;
            string other = __instance.name == SlotCarb ? SlotTurbo : __instance.name == SlotTurbo ? SlotCarb : null;
            if (other == null) return;
            var o = __instance.transform.parent != null ? __instance.transform.parent.Find(other) : null;
            var os = o != null ? o.GetComponent<partslotscript>() : null;
            if (os != null && os.hasPart()) __result = false;
        }
    }

    internal static class Knobs { internal const string Height = "CupKnobHeight", Stiffness = "CupKnobStiffness", Switch = "CupSwitchToggle"; }

    /// On a coilover's place on a car: how long a coilover is here (1 = full length). Public: it is copied with the car.
    public sealed class CupCoilSlot : MonoBehaviour { public float Length = 1f; }

    /// Marks one of our parts (on the prefab, so every copy has it).
    public sealed class CupPart : MonoBehaviour
    {
        internal PartDef Def;
        internal PartDef D { get { if (Def == null) { var t = GetComponent<tosaveitemscript>(); Def = t != null ? Items.Def(t.id) : null; } return Def; } }
        internal attachablescript Att => _att != null ? _att : (_att = GetComponent<attachablescript>());
        private attachablescript _att;
        internal bool Fitted => Att != null && Att.attached && Att.slot != null;
    }
}
