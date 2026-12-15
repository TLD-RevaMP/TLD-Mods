using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LamborghiniFixes
{
    // The fixes, made on copies of the game's prefabs. Positions come from the car's own meshes wherever they can (in
    // the car's frame: x right, y up, z forward), so a change of the model in a game update moves the fixes with it.
    internal static class Fixes
    {
        // the game's ids
        private const int Shell = 402, Full = 403, RimF = 408, TireF = 409, RimR = 410, TireR = 411, Headlight = 412,
            FLDoorId = 413, FRDoorId = 414, EngineId = 415, CoolantId = 416, Car10Hood = 344, Car10Indicators = 350;

        private static Transform lib;

        internal static void Build(itemdatabase db, Transform library, Dictionary<int, GameObject> replaced, Dictionary<int, GameObject> added)
        {
            lib = library;
            stockMirror = new[] { 42, 266, 304, 41 }.Select(i => db.items[i]).FirstOrDefault(p => p && p.GetComponentsInChildren<Camera>(true).Any(c => c.GetComponent<camscript>()));   // a stock side mirror (its reflection camera is copied)
            var shell = Copy(db.items[Shell]);
            var full = Copy(db.items[Full]);
            var rimF = Copy(db.items[RimF]); var rimR = Copy(db.items[RimR]);
            var flDoor = Copy(db.items[FLDoorId]); var frDoor = Copy(db.items[FRDoorId]);
            var coolant = Copy(db.items[CoolantId]);

            // the wheels: the rim's grab capsules thicker than the tyre's on both faces, as on every stock wheel
            foreach (var w in new[] { rimF, rimR }.Concat(full.GetComponentsInChildren<wheelscript>(true).Select(x => x.gameObject))) Wheel(w.transform);
            // the radiator centred on its slot
            foreach (var c in new[] { coolant }.Concat(full.GetComponentsInChildren<coolantTankscript>(true).Select(x => x.gameObject))) Radiator(c.transform);
            // the doors: their own window glass stops a player's reach like any car's glass; their mirrors on them
            // (the doors on the Full car first: a loose door gets the collision its twin on the car got)
            foreach (var a in full.GetComponentsInChildren<attachablescript>(true).Where(a => a.name == "Car11FLDoor" || a.name == "Car11FRDoor").ToArray()) Door(a.transform, full.transform);
            foreach (var d in new[] { flDoor, frDoor }) Door(d.transform, full.transform);

            foreach (var car in new[] { shell, full })
            {
                Engine(car.transform);
                FuelCap.Make(car.transform, db.items[CoolantId]);
                BodyMirrorsOff(car.transform);
                Body.Apply(car.transform);
            }

            // the new parts are made in place in the Full car, then copied out as items of their own
            var hood = FrontLid(full.transform, db.items[Car10Hood]);
            var gauges = Gauges.Make(full.transform, db.items[Car10Indicators]);
            LidSlot(shell.transform); Gauges.Slots(shell.transform); Gauges.BodyOff(shell.transform); BodyLidOff(shell.transform);

            replaced[Shell] = shell; replaced[Full] = full;
            replaced[RimF] = rimF; replaced[RimR] = rimR;
            replaced[FLDoorId] = flDoor; replaced[FRDoorId] = frDoor;
            replaced[CoolantId] = coolant;
            added[Catalogue.HoodId] = Standalone(hood, "Car11Hood", Catalogue.HoodId);
            foreach (var g in gauges) { int id = g.GetComponent<tosaveitemscript>().id; added[id] = Standalone(g, g.name, id); }
            Plugin.Log.LogInfo("Car11 fixed: shell, Full, rims, doors, radiator; new front lid and " + gauges.Count + " gauges");
        }

        private static GameObject Copy(GameObject prefab)
        {
            var c = Object.Instantiate(prefab, lib, false);
            c.name = prefab.name;
            return c;
        }

        private static GameObject Standalone(GameObject installed, string name, int id)
        {
            var c = Object.Instantiate(installed, lib, false);
            c.name = name;
            c.transform.localPosition = Vector3.zero; c.transform.localRotation = Quaternion.identity;
            c.GetComponent<tosaveitemscript>().id = id;
            return c;
        }

        internal static Transform Need(Transform root, string path)
        {
            var t = root.Find(path);
            if (!t) throw new Exception("no " + path + " under " + root.name);
            return t;
        }

        // the corners of a renderer's own mesh box, in a frame
        private static IEnumerable<Vector3> Corners(Renderer r, Transform frame)
        {
            var mf = r.GetComponent<MeshFilter>();
            var b = mf && mf.sharedMesh ? mf.sharedMesh.bounds : r.localBounds;
            for (int i = 0; i < 8; i++)
                yield return frame.InverseTransformPoint(r.transform.TransformPoint(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
        }

        internal static Bounds BoxIn(IEnumerable<Renderer> rs, Transform frame)
        {
            var pts = rs.SelectMany(r => Corners(r, frame)).ToList();
            var b = new Bounds(pts[0], Vector3.zero);
            foreach (var p in pts) b.Encapsulate(p);
            return b;
        }

        internal static Renderer R(Transform root, string path) => Need(root, path).GetComponent<Renderer>();

        internal static string PathIn(Transform root, Transform t)
        {
            string rel = t.name;
            for (var p = t.parent; p != null && p != root; p = p.parent) rel = p.name + "/" + rel;
            return rel;
        }

        // a part's open/close control: the object the player aims at to open it
        internal static Transform Control(Transform part)
        {
            var u = part.GetComponentsInChildren<usablescript>(true).FirstOrDefault(x => x.rotateAble && x.GetComponent<Collider>());
            return u ? u.transform : null;
        }

        // a static copy of one of the car's meshes, at the same place, under another object
        internal static Transform MeshCopy(Renderer src, Transform parent, string name = null)
        {
            var go = new GameObject(name ?? src.name);
            go.layer = src.gameObject.layer;
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(src.transform.position, src.transform.rotation);
            go.transform.localScale = Div(src.transform.lossyScale, parent.lossyScale);
            go.AddComponent<MeshFilter>().sharedMesh = src.GetComponent<MeshFilter>().sharedMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = src.sharedMaterials;
            mr.shadowCastingMode = ((MeshRenderer)src).shadowCastingMode;
            return go.transform;
        }

        private static Vector3 Div(Vector3 a, Vector3 b) => new Vector3(a.x / b.x, a.y / b.y, a.z / b.z);

        // ---- wheels ---------------------------------------------------------------------------------------------
        // A player's aim takes whatever collider it meets first. On stock wheels the rim's capsules stand 1.5 cm proud
        // of the tyre's on both faces (rim 0.09 vs tyre 0.075), so the wheel is taken, not just its tyre. Car11's front
        // rim ties its tyre (0.135 / 0.135) and the rear rim sits a hair inside it on one face (0.1748 vs 0.175).
        // On the car, a mounted wheel's own colliders are switched off (pickupable.cols), so the player's aim meets the
        // wheel slot and takes the wheel. Every stock rim, and Car11's front rim, lists its tyre slot box there too;
        // Car11's REAR rim doesn't, so on the car that box stays on and aims at the rear wheels took just the tyre
        // (8 of 75 aims from outside, 6 from inside; 0 on Car10 and on Car11's front wheels).
        private static void Wheel(Transform w)
        {
            var pick = w.GetComponent<pickupable>();
            if (pick && pick.cols != null)
                foreach (var slot in w.GetComponentsInChildren<BoxCollider>(true).Where(c => c.name.StartsWith("GumiSLot")))
                {
                    var ls = slot.GetComponent<layerScript>();
                    if (ls && !pick.cols.Contains(ls)) pick.cols.Add(ls);
                }
            // Off the car the tyre's own capsules are on too. Rim and tyre capsules are the same 4-spoke star, but the
            // rim's are short (0.4 m with their round ends: full thickness only 5 cm out from the hub) and the tyre's
            // long (0.64 m: full thickness 18 cm out), so a wheel lying on its back gave the tyre to almost every aim
            // at the rim. The rim's capsules are now thicker than the tyre's AND as long as them less 1 cm (so the loose
            // wheel still rolls on its tyre).
            var tyre = w.GetComponentsInChildren<gumiscript>(true).FirstOrDefault();
            float tyreHalf = 0.135f, tyreLen = 0.64f;
            if (tyre)
            {
                var caps = tyre.GetComponentsInChildren<CapsuleCollider>(true);
                if (caps.Length > 0) { tyreHalf = caps.Max(c => c.radius); tyreLen = caps.Max(c => c.height); }
            }
            foreach (var c in w.GetComponentsInChildren<CapsuleCollider>(true))
            {
                if (c.GetComponentInParent<gumiscript>(true)) continue; // the tyre's own (the copies are inactive: include them)
                float centre = c.transform.localPosition.x;             // rings sit along the axle (local X)
                float need = tyreHalf + 0.025f - Mathf.Abs(centre);   // 2.5 cm proud (stock: 1.5; this rim is shallower)
                if (c.radius < need) c.radius = need;
                c.height = Mathf.Max(c.height, tyreLen - 0.02f, c.radius * 2f + 0.01f);
            }
        }

        // ---- radiator --------------------------------------------------------------------------------------------
        // The radiator's mesh (and its caps and box) sit 9 cm right of the item's origin, so on the car it hangs off to
        // one side of the engine bay. Everything under the item moves by the mesh's own offset.
        private static void Radiator(Transform item)
        {
            var mesh = item.Find("radiatorandcap"); if (!mesh) return;
            var b = BoxIn(new[] { mesh.GetComponent<Renderer>() }, item);
            float dx = -b.center.x;
            if (Mathf.Abs(dx) < 0.01f) return;
            foreach (Transform ch in item) ch.localPosition += new Vector3(dx, 0, 0);
        }

        // ---- engine ----------------------------------------------------------------------------------------------
        // The engine's air cleaners stand 6 cm out through the slatted engine lid (the lid falls to the back). The
        // engine sits 8 cm lower; the exhaust that hangs off the same slot stays where it is.
        private const float EngineDrop = 0.08f;
        private static void Engine(Transform car)
        {
            var slot = Need(car, "Slots/EngineSlot");
            slot.localPosition -= new Vector3(0, EngineDrop, 0);
            var muffler = slot.Find("Muffler");
            if (muffler) muffler.localPosition += new Vector3(0, EngineDrop, 0);
        }

        // ---- mirrors ---------------------------------------------------------------------------------------------
        // The body carries both door mirrors as skinned meshes on ONE bone chain (rigged at the left mirror), so they
        // sit on the body when the doors open and one of them is bent out of shape. Each door now carries its own
        // mirror, drawn in the shape it was modelled in (its bind pose), and the body's two are off.
        private static void BodyMirrorsOff(Transform car)
        {
            foreach (var p in new[] { "car11/left door mirror", "car11/right door mirror" }) { var t = car.Find(p); if (t) t.gameObject.SetActive(false); }
        }

        private static void DoorMirror(Transform doorItem, Transform hinge, Transform car, bool left)
        {
            var src = Need(car, left ? "car11/left door mirror" : "car11/right door mirror").GetComponent<SkinnedMeshRenderer>();
            // where the mirror is on the car, in the door's closed frame: the Full car's door is the reference
            var slot = Need(car, left ? "Slots/FLDoorSlot" : "Slots/FRDoorSlot");
            var fullDoor = slot.GetComponentsInChildren<attachablescript>(true).FirstOrDefault();
            var fullHinge = fullDoor ? fullDoor.transform.Find(left ? "FLDoor" : "FRDoor") : null;
            if (!fullHinge) return;
            var go = new GameObject(left ? "left door mirror" : "right door mirror");
            go.transform.SetParent(hinge, false);
            // the renderer's pose relative to the hinge, as on the closed Full car
            var rel = fullHinge.worldToLocalMatrix * src.transform.localToWorldMatrix;
            go.transform.localPosition = rel.GetColumn(3);
            go.transform.localRotation = Quaternion.LookRotation(rel.GetColumn(2), rel.GetColumn(1));
            var smr = go.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = src.sharedMesh; smr.sharedMaterials = src.sharedMaterials;
            smr.updateWhenOffscreen = true;
            Matrix4x4[] bind = null;
            try { bind = src.sharedMesh.bindposes; } catch (Exception e) { Plugin.Log.LogWarning("mirror bind poses unreadable: " + e.Message); }
            var bones = new Transform[src.bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                var b = new GameObject("bone" + i).transform; b.SetParent(go.transform, false);
                Matrix4x4 m;
                if (bind != null && i < bind.Length) m = bind[i].inverse;                                       // bind pose: as modelled
                else m = src.transform.worldToLocalMatrix * src.bones[i].localToWorldMatrix;                      // as the car has it now
                b.localPosition = m.GetColumn(3);
                b.localRotation = Quaternion.LookRotation(m.GetColumn(2), m.GetColumn(1));
                b.localScale = new Vector3(m.GetColumn(0).magnitude, m.GetColumn(1).magnitude, m.GetColumn(2).magnitude);
                bones[i] = b;
            }
            smr.bones = bones; smr.rootBone = go.transform;
            // its paint/wear with the door's other dark metal parts
            var pc = doorItem.GetComponentsInChildren<partconditionscript>(true).FirstOrDefault(p => p.name == "PartConDarkMetal");
            if (pc && pc.renderers != null) pc.renderers.Add(smr);
            MirrorGlass(doorItem, hinge, fullHinge, car, left);
        }

        // The mirror's glass (the door's "cam mirror" plane, drawn with the game's no-mirror material) reflects, the
        // way the game's side mirrors do: a mirrorscript with the plane as its glass, a reflection camera copied from a
        // stock side mirror, started with the door (tosaveitemscript.mirrorsStart).
        private static GameObject stockMirror;
        private static void MirrorGlass(Transform doorItem, Transform hinge, Transform fullHinge, Transform car, bool left)
        {
            var glass = hinge.GetComponentsInChildren<MeshRenderer>(true).FirstOrDefault(r => r.transform.parent == hinge && r.name.Contains("cam mirror"));
            var camSrc = stockMirror ? stockMirror.GetComponentsInChildren<Camera>(true).FirstOrDefault(c => c.GetComponent<camscript>()) : null;
            var ts = doorItem.GetComponent<tosaveitemscript>();
            if (!glass || !camSrc || !ts) { Plugin.Log.LogWarning("mirror glass: " + (!glass ? "no glass" : !camSrc ? "no stock mirror camera" : "no tosave")); return; }
            // the plane: at the glass's middle, its up the glass's face normal (toward the driver: the car's back)
            var gb = BoxIn(new[] { glass }, hinge);
            var holder = new GameObject("MirrorGlass").transform;
            holder.SetParent(hinge, false);
            holder.localPosition = gb.center;
            var back = hinge.InverseTransformDirection(car.TransformDirection(Vector3.back));
            var upCar = hinge.InverseTransformDirection(car.up);
            holder.localRotation = Quaternion.LookRotation(upCar, back);
            var cam = Object.Instantiate(camSrc.gameObject, holder, false);
            cam.name = "Camera"; cam.transform.localPosition = Vector3.zero; cam.transform.localRotation = Quaternion.identity;
            cam.GetComponent<Camera>().enabled = false;
            var ms = holder.gameObject.AddComponent<mirrorscript>();
            ms.M = new mainscript.mirror { R = glass, T = holder, C = cam.GetComponent<Camera>(), CT = cam.transform };
            if (ts.mirrorsStart == null) ts.mirrorsStart = new List<mirrorscript>();
            ts.mirrorsStart.Add(ms);
        }

        // ---- doors -----------------------------------------------------------------------------------------------
        // The door's movable window (Car10's glass, with the glass collider that stops a player's reach) is switched
        // off, and the door's own glass had no collider: aiming through a closed window reached the seat (5 of 15
        // aims), and Car10's window frame bar stood 20 cm outside the glass. Strips on the door's own sloped glass now
        // (Body.DoorGlass), placed by the door's pose on the Full car. The mirror goes on too.
        private static void Door(Transform item, Transform car)
        {
            bool left = item.name.Contains("FL");
            var hinge = item.Find(left ? "FLDoor" : "FRDoor"); if (!hinge) return;
            var slot = Need(car, left ? "Slots/FLDoorSlot" : "Slots/FRDoorSlot");
            var fullDoor = slot.GetComponentsInChildren<attachablescript>(true).FirstOrDefault();
            var fullHinge = fullDoor ? fullDoor.transform.Find(left ? "FLDoor" : "FRDoor") : null;
            var control = Control(item);
            bool onCar = item.IsChildOf(car);
            var twin = fullDoor ? Control(fullDoor.transform) : null;
            if (control && onCar && Panels.Part(item, control, car, out var st))
                Plugin.Log.LogInfo(item.name + " on the car: " + st + ", " + Body.Car10WindowOff(hinge) + " Car10 window colliders shrunk");
            else if (control && !onCar && twin && Panels.CopyPart(twin, control, item.GetComponent<pickupable>()) is int copied && copied > 0)
                Plugin.Log.LogInfo(item.name + ": " + copied + " panel colliders as on the car, " + Body.Car10WindowOff(hinge) + " Car10 window colliders shrunk");
            else if (fullHinge) Plugin.Log.LogInfo(item.name + " glass: " + Body.DoorGlass(item, hinge, left, car.worldToLocalMatrix * fullHinge.localToWorldMatrix));
            else Plugin.Log.LogWarning(item.name + ": no door on the Full car, its glass left as it is");
            DoorMirror(item, hinge, car, left);
        }

        // ---- front lid -------------------------------------------------------------------------------------------
        // The front lid was part of the body (car11/hood.001) and the lid slot was empty. It is now an item of its
        // own made the way Car10's hood is (hinge at the windscreen end, opened by dragging), drawn with Car11's lid.
        private static void LidSlot(Transform car)
        {
            var ps = Need(car, "Slots/HoodSlot/HoodSlotCollider").GetComponent<partslotscript>();
            ps.maintipus = new[] { "car11" };
            ps.tipus = new[] { "hood" };
        }

        private static void BodyLidOff(Transform car)
        {
            var t = Need(car, "car11/hood.001");
            t.gameObject.SetActive(false);
            var pc = car.GetComponent<partconditionscript>();
            if (pc && pc.renderers != null) pc.renderers.Remove(t.GetComponent<Renderer>());
        }

        private static GameObject FrontLid(Transform car, GameObject car10Hood)
        {
            LidSlot(car);
            var slot = Need(car, "Slots/HoodSlot");
            var body = R(car, "car11/hood.001");
            var lb = BoxIn(new[] { body }, car);
            var item = Object.Instantiate(car10Hood, slot, false); item.name = "Car11Hood"; item.GetComponent<tosaveitemscript>().id = Catalogue.HoodId;
            item.transform.localPosition = Vector3.zero; item.transform.localRotation = Quaternion.identity;
            var att = item.GetComponent<attachablescript>();
            att.maintipus = new[] { "car11" }; att.tipus = new[] { "hood" };
            var hinge = Need(item.transform, "HOOD");
            // hinge on the lid's back edge (the windscreen end), top of the lid there
            var hingeCar = new Vector3(0, lb.max.y, lb.min.z);
            hinge.position = car.TransformPoint(hingeCar);
            var mesh = Need(hinge, "hood");
            mesh.SetPositionAndRotation(body.transform.position, body.transform.rotation);
            mesh.localScale = Div(body.transform.lossyScale, hinge.lossyScale);
            mesh.GetComponent<MeshFilter>().sharedMesh = body.GetComponent<MeshFilter>().sharedMesh;
            mesh.GetComponent<MeshRenderer>().sharedMaterials = body.sharedMaterials;
            // the grab box along the lid's slope
            var front = new Vector3(0, lb.min.y, lb.max.z); var back = hingeCar;
            var along = car.TransformDirection((front - back).normalized);
            var col = Need(hinge, "Collider");
            col.position = car.TransformPoint((front + back) / 2);
            col.rotation = Quaternion.LookRotation(along, Vector3.Cross(along, car.right));
            var bc = col.GetComponent<BoxCollider>(); bc.center = Vector3.zero; bc.size = new Vector3(lb.size.x, 0.03f, (front - back).magnitude);
            foreach (var extra in col.GetComponentsInChildren<BoxCollider>(true).Where(x => x != bc))
            { extra.transform.localPosition = Vector3.zero; extra.transform.localRotation = Quaternion.identity; extra.center = Vector3.zero; extra.size = new Vector3(lb.size.x * 0.9f, 0.02f, (front - back).magnitude * 0.9f); }
            // its collision: the lid's own shape (Panels) under its control, the grab boxes shrunk to a millimetre
            if (Panels.Part(item.transform, col, car, out var st))
            {
                foreach (var b in col.GetComponentsInChildren<BoxCollider>(true)) { b.center = Vector3.zero; b.size = Vector3.one * 0.001f; }
                Plugin.Log.LogInfo("front lid: " + st);
            }
            // body: the lid's own mesh off; the car's paint reaches the new lid
            BodyLidOff(car);
            var root = car.GetComponent<partconditionscript>();
            var lpc = item.GetComponent<partconditionscript>();
            if (root && lpc && root.childs != null && !root.childs.Contains(lpc)) root.childs.Add(lpc);
            return item;
        }
    }
}
