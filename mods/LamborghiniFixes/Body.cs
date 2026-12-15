using System.Collections.Generic;
using UnityEngine;

namespace LamborghiniFixes
{
    // Car11's collision and storage, from Car11Finisher (merged here). The game built Car11 from a copy of Car10 and
    // kept Car10's colliders and storage boxes: the body's colliders missed most of the nose and stood out where the two
    // shapes differ, the windscreen's collider was Car10's (half as wide, with Car10's frame and sun visors standing up
    // through the glass), the rear windows and the centre tunnel had none, the storage boxes caught items on the roof
    // and the rear deck but not on the dashboard, and the frunk had no floor. The body's collision is made from the
    // car's own meshes (Panels); the boxes measured in game against them (Data) are the fallback when the meshes
    // can't be read. Applied to the copies of the shell and Full car, and to the doors (Panels.Part / DoorGlass).
    internal static class Body
    {
        internal const string Marker = "Car11Colliders";

        internal static void Apply(Transform car)
        {
            var colliders = car.Find("Colliders");
            if (!colliders) { Plugin.Log.LogWarning(car.name + ": no Colliders object, collision left as it is"); return; }
            if (colliders.Find(Marker)) return;
            List<string> notes;
            if (Panels.Body(car, out var st))
            {
                // the body's own shape: the game's colliders (Car10's) off, the seats' kept
                var holder = new GameObject(Marker).transform;
                holder.SetParent(colliders, false);
                holder.gameObject.layer = colliders.gameObject.layer;
                Boxes(holder, ToColliders(colliders, car), new[] { Data.FloorBehindSeats }, null);
                notes = new List<string> { st.ToString(), GameCollidersOff(colliders), Frunk(colliders, car, true), MoveMounts(car), FootRests(car), RearHandbrake(car) };
            }
            else
            {
                Plugin.Log.LogWarning(car.name + ": the body's meshes could not be read (" + st.FirstFail + "): measured boxes instead");
                notes = new List<string>
                {
                    TrimTail(colliders, car), Shell(colliders, car), Windscreen(colliders, car), RearGlassAndTunnel(colliders, car),
                    Frunk(colliders, car, false), MoveMounts(car), FootRests(car), RearHandbrake(car),
                };
            }
            Plugin.Log.LogInfo(car.name + ": " + string.Join("; ", notes));
        }

        // Every body collider the game gave the car (Car10's) goes off; the seats' stay (the player sits by aiming at
        // them).
        private static string GameCollidersOff(Transform colliders)
        {
            int off = 0, kept = 0;
            foreach (var c in colliders.GetComponentsInChildren<Collider>(true))
            {
                if (c.isTrigger || !c.enabled) continue;
                if (c.GetComponentInParent<seatscript>(true)) { kept++; continue; }
                c.enabled = false; off++;
            }
            return $"{off} game body colliders off, {kept} seat colliders kept";
        }

        // A matrix from the car's own space to the Colliders object's (the same in both prefabs, kept general anyway).
        private static Matrix4x4 ToColliders(Transform colliders, Transform car) => colliders.worldToLocalMatrix * car.localToWorldMatrix;

        internal static Vector3 Mirror(Vector3 v, float side) => new Vector3(side * v.x, v.y, v.z);

        private static BoxCollider Like(Transform colliders)
        {
            foreach (var bc in colliders.GetComponentsInChildren<BoxCollider>(true))
                if (!bc.isTrigger && bc.transform.parent == colliders) return bc;
            return null;
        }

        // ---- body ------------------------------------------------------------------------------------------------
        // Box colliders shaped to Car11's body (the nose, fenders, sills, roof, tail), on the body colliders' layer and
        // with their physics material. The rear wing's and the wide body's flares hang under their own objects, which
        // the game shows or hides by its random choices for each car, so their colliders come and go with them.
        private static string Shell(Transform colliders, Transform car)
        {
            var holder = new GameObject(Marker).transform;
            holder.SetParent(colliders, false);
            var like = Like(colliders);
            holder.gameObject.layer = like ? like.gameObject.layer : colliders.gameObject.layer;
            int n = Boxes(holder, ToColliders(colliders, car), Data.BodyBoxes, like);
            n += Variant(car, "car11/spoiler", "Car11WingColliders", Data.WingBoxes, holder.gameObject.layer, like);
            n += Variant(car, "car11/wide body", "Car11WideBodyColliders", Data.WideBodyBoxes, holder.gameObject.layer, like);
            return n + " body colliders";
        }

        private static int Boxes(Transform holder, Matrix4x4 toCol, Data.Box[] boxes, BoxCollider like)
        {
            foreach (var box in boxes)
            {
                var bc = holder.gameObject.AddComponent<BoxCollider>();
                bc.center = toCol.MultiplyPoint3x4(box.Center);
                bc.size = box.Size;
                if (like) bc.sharedMaterial = like.sharedMaterial;
            }
            return boxes.Length;
        }

        private static int Variant(Transform car, string path, string name, Data.Box[] boxes, int layer, BoxCollider like)
        {
            var obj = car.Find(path);
            if (!obj) { Plugin.Log.LogWarning("no " + path + ": its colliders left off"); return 0; }
            var h = new GameObject(name).transform;
            h.SetParent(obj, false);
            h.gameObject.layer = layer;
            h.SetPositionAndRotation(car.position, car.rotation);
            var ls = obj.lossyScale;
            h.localScale = new Vector3(car.lossyScale.x / ls.x, car.lossyScale.y / ls.y, car.lossyScale.z / ls.z);
            foreach (var box in boxes)
            {
                var bc = h.gameObject.AddComponent<BoxCollider>();
                bc.center = box.Center; bc.size = box.Size;
                if (like) bc.sharedMaterial = like.sharedMaterial;
            }
            return boxes.Length;
        }

        // The body colliders copied from Car10 reach 0.2 m past Car11's tail: an invisible wall behind it. A box wholly
        // past the tail goes off; one that crosses it is cut back along its axis that runs most along the car.
        private static string TrimTail(Transform colliders, Transform car)
        {
            int off = 0, cut = 0, left = 0;
            foreach (var bc in colliders.GetComponentsInChildren<BoxCollider>(true))
            {
                if (bc.isTrigger || !bc.enabled) continue;
                var t = bc.transform;
                float lo = float.MaxValue, hi = float.MinValue;
                for (int i = 0; i < 8; i++)
                {
                    var c = bc.center + Vector3.Scale(bc.size * 0.5f, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    float z = car.InverseTransformPoint(t.TransformPoint(c)).z;
                    lo = Mathf.Min(lo, z); hi = Mathf.Max(hi, z);
                }
                if (lo >= Data.TailZ) continue;
                if (hi <= Data.TailZ + 0.02f) { bc.enabled = false; off++; continue; }
                var rel = Quaternion.Inverse(car.rotation) * t.rotation;
                int axis = 0; float comp = 0f;
                for (int k = 0; k < 3; k++)
                {
                    var dir = Vector3.zero; dir[k] = 1f;
                    float zc = (rel * dir).z;
                    if (Mathf.Abs(zc) > Mathf.Abs(comp)) { comp = zc; axis = k; }
                }
                if (Mathf.Abs(comp) < 0.95f) { left++; continue; }
                float scale = t.lossyScale[axis] / car.lossyScale.z;
                float cutLocal = (Data.TailZ - lo) / (Mathf.Abs(comp) * scale);
                if (cutLocal >= bc.size[axis] - 0.01f) { bc.enabled = false; off++; continue; }
                var size = bc.size; var center = bc.center;
                size[axis] -= cutLocal;
                center[axis] += Mathf.Sign(comp) * cutLocal * 0.5f;   // the front face stays, the back one comes forward
                bc.size = size; bc.center = center; cut++;
            }
            return $"tail colliders: {off} off, {cut} cut back" + (left > 0 ? $", {left} steeply turned ones left" : "");
        }

        // ---- windscreen ------------------------------------------------------------------------------------------
        // Car10's windscreen collider goes off, and so does every game collider over the windscreen that stands more
        // than 3 cm out of Car11's glass (Car10's frame and sun visors, up to 16 cm out); a tilted slab on the glass
        // instead.
        private static string Windscreen(Transform colliders, Transform car)
        {
            string note = "";
            var holder = colliders.Find(Marker);
            var old = colliders.Find("col/GlassCollider");
            var oldBc = old ? old.GetComponent<BoxCollider>() : null;
            if (oldBc) oldBc.enabled = false; else note = " (no old windscreen collider)";
            int above = 0;
            foreach (var bc in colliders.GetComponentsInChildren<BoxCollider>(true))
            {
                if (!bc.enabled || bc.isTrigger || bc.transform.IsChildOf(holder)) continue;
                bool inZone = true; float poke = -1f;
                for (int i = 0; i < 8 && inZone; i++)
                {
                    var c = bc.center + Vector3.Scale(bc.size * 0.5f, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = car.InverseTransformPoint(bc.transform.TransformPoint(c));
                    inZone = p.z >= 0.6f && p.z <= 1.55f && Mathf.Abs(p.x) <= 0.8f;
                    poke = Mathf.Max(poke, p.y - Data.WindscreenY(p.z));
                }
                if (inZone && poke > 0.03f) { bc.enabled = false; above++; }
            }
            var slab = new GameObject("Windscreen").transform;
            slab.SetParent(holder, false);
            slab.gameObject.layer = oldBc ? old.gameObject.layer : holder.gameObject.layer;
            var toCol = ToColliders(colliders, car);
            slab.localRotation = toCol.rotation * Quaternion.Euler(Data.WindscreenTilt, 0f, 0f);
            slab.localPosition = toCol.MultiplyPoint3x4(Vector3.zero);
            var inv = Quaternion.Inverse(Quaternion.Euler(Data.WindscreenTilt, 0f, 0f));
            foreach (var box in Data.WindscreenBoxes)
            {
                var bc = slab.gameObject.AddComponent<BoxCollider>();
                bc.center = inv * box.Center;   // the slab's frame shares the car's origin
                bc.size = box.Size;
                if (oldBc) bc.sharedMaterial = oldBc.sharedMaterial;
            }
            return $"{Data.WindscreenBoxes.Length} windscreen colliders, {above} Car10 colliders standing out of the glass off" + note;
        }

        // ---- rear windows and tunnel -------------------------------------------------------------------------------
        // The rear window (between the cabin and the engine bay) and the centre tunnel had no colliders; the rear
        // quarter windows get one tilted slab each on the Glass layer.
        private static string RearGlassAndTunnel(Transform colliders, Transform car)
        {
            var holder = colliders.Find(Marker);
            var like = Like(colliders);
            var toCol = ToColliders(colliders, car);
            int n = Boxes(holder, toCol, Data.TunnelBoxes, like) + Boxes(holder, toCol, new[] { Data.RearWindow }, like);
            int glassLayer = LayerMask.NameToLayer("Glass");
            foreach (float side in new[] { 1f, -1f })
            {
                var q = Data.RearQuarter;
                var slab = new GameObject(side > 0 ? "RearQuarterRight" : "RearQuarterLeft").transform;
                slab.SetParent(holder, false);
                slab.gameObject.layer = glassLayer >= 0 ? glassLayer : holder.gameObject.layer;
                slab.localPosition = toCol.MultiplyPoint3x4(new Vector3(side * q.Center.x, q.Center.y, q.Center.z));
                slab.localRotation = toCol.rotation * Quaternion.LookRotation(Mirror(Data.QuarterForward, side), Mirror(Data.QuarterUp, side));
                var bc = slab.gameObject.AddComponent<BoxCollider>();
                bc.size = q.Size;
                if (like) bc.sharedMaterial = like.sharedMaterial;
                n++;
            }
            return n + " tunnel and rear window colliders";
        }

        // ---- frunk -----------------------------------------------------------------------------------------------
        // Under the front lid: a floor and walls, and the game's colliders inside the frunk off (Car10's fixed lid among
        // them, which stayed behind when the lid opened). The trunk storage box holds items only while a front lid is
        // fitted and shut: the game's own rule for a storage box under a part (mountStuff: the slot's part, its control
        // under 0.1).
        private static string Frunk(Transform colliders, Transform car, bool panelled)
        {
            var holder = colliders.Find(Marker);
            var like = Like(colliders);
            int off = 0;
            foreach (var bc in colliders.GetComponentsInChildren<BoxCollider>(true))
            {
                if (!bc.enabled || bc.isTrigger || bc.transform.IsChildOf(holder)) continue;
                var c = car.InverseTransformPoint(bc.transform.TransformPoint(bc.center));
                if (c.z > Data.LidHinge.z + 0.02f && c.z < 2.418f && Mathf.Abs(c.x) < Data.LidHalfWidth(c.z) && c.y > -0.37f && c.y < Data.LidY(c.z) + 0.04f)
                { bc.enabled = false; off++; }
            }
            var walls = new GameObject("Frunk").transform;
            walls.SetParent(holder, false);
            walls.gameObject.layer = holder.gameObject.layer;
            if (!panelled) Boxes(walls, ToColliders(colliders, car), Data.FrunkBoxes, like);   // with panels the frunk is lined by the body's own
            var ms = car.Find("TrunkMount") ? car.Find("TrunkMount").GetComponent<mountStuff>() : null;
            var lidSlot = car.Find("Slots/HoodSlot/HoodSlotCollider");
            var ps = lidSlot ? lidSlot.GetComponent<partslotscript>() : null;
            string store = "no trunk mount or lid slot: frunk storage left as it was";
            if (ms && ps)
            {
                ms.slot = new[] { ps };
                ms.susable = new usablescript[0];
                ms.invertsusable = new usablescript[0];
                ms.stillUseSlotAndUsable = true;
                store = "frunk storage while the front lid is fitted and shut";
            }
            return $"frunk: " + (panelled ? "lined by the body's panels" : Data.FrunkBoxes.Length + " floor and wall colliders") + $", {off} game colliders inside off, {store}";
        }

        // ---- storage ---------------------------------------------------------------------------------------------
        // The storage boxes (the mounts' "Cube" child) moved to Car11's cabin, dashboard, frunk and engine bay; the
        // glovebox mount (Car11 has no glovebox) gets the console between the seats. Names, order and storage types
        // stay.
        private static string MoveMounts(Transform car)
        {
            int moved = 0;
            foreach (var m in Data.Mounts)
            {
                var mount = car.Find(m.Mount);
                var cube = mount ? mount.Find("Cube") : null;
                if (!cube) { Plugin.Log.LogWarning("no storage box " + m.Mount + "/Cube"); continue; }
                cube.position = car.TransformPoint(m.Center);
                cube.rotation = car.rotation * Quaternion.Euler(m.Euler);
                cube.localScale = m.Size;
                moved++;
            }
            var glove = car.Find("GloveStoreMount");
            var ms = glove ? glove.GetComponent<mountStuff>() : null;
            if (ms)
            {
                var tray = glove.GetComponent<BoxCollider>();
                if (tray) tray.enabled = false;
                glove.localPosition = Data.GloveOrigin; glove.localRotation = Quaternion.identity; glove.localScale = Vector3.one;
                var zone = new GameObject("Car11StorageZone");
                zone.SetActive(false);
                zone.transform.SetParent(glove, false);
                zone.transform.position = car.TransformPoint(Data.GloveZone.Center);
                zone.transform.rotation = car.rotation;
                zone.transform.localScale = Data.GloveZone.Size;
                ms.col = zone.AddComponent<BoxCollider>();
                ms.col.enabled = false;
                moved++;
            }
            else Plugin.Log.LogWarning("no glovebox mount GloveStoreMount");
            return moved + " storage boxes moved";
        }

        // ---- driver ----------------------------------------------------------------------------------------------
        // The driver's feet rest where Car10's do relative to its pedals.
        private static string FootRests(Transform car)
        {
            var ll = car.Find("LLPos"); var rl = car.Find("RLPos");
            if (!ll || !rl) return "no foot rests";
            ll.localPosition = Data.LeftFoot; rl.localPosition = Data.RightFoot;
            return "foot rests at the pedals";
        }

        // The game put Car11's handbrake on the front wheels; every other car has it on the rear ones.
        private static string RearHandbrake(Transform car)
        {
            var cs = car.GetComponent<carscript>();
            if (!cs || cs.WHHandBrake == null) return "no carscript";
            var rear = new List<WheelCollider>();
            foreach (var wc in car.GetComponentsInChildren<WheelCollider>(true))
                if (wc.name == "RL" || wc.name == "RR") rear.Add(wc);
            if (rear.Count != 2) return "rear wheels not found: handbrake left as it is";
            cs.WHHandBrake = rear;
            return "handbrake on the rear wheels";
        }

        // ---- door glass ------------------------------------------------------------------------------------------
        // Car11's doors carry Car10's window colliders: a window frame bar ("Collider (1)", 20 cm outside Car11's glass
        // at the roof's height: an invisible rail) and Car10's window glass ("Window/ColliderGlass"). Both shrink to a
        // millimetre inside the door's body (the game switches a door's colliders on and off with it, so they are not
        // switched off), and six strips lie on Car11's own sloped glass. They are the door's own colliders (in its
        // pickupable's list), so they go with the door, are carried with it, and stop a player's reach like any car's
        // glass. innerToCar: the inner door object's pose in the car with the door shut.
        // Car10's window frame bar and window glass shrink to a millimetre inside the door's body (the game switches a
        // door's colliders on and off with it, so they are not switched off).
        internal static int Car10WindowOff(Transform inner)
        {
            var body = inner.Find("Collider") ? inner.Find("Collider").GetComponent<BoxCollider>() : null;
            int shrunk = 0;
            foreach (var path in new[] { "Collider/Collider (1)", "Collider/Window/ColliderGlass" })
            {
                var t = inner.Find(path);
                var bc = t ? t.GetComponent<BoxCollider>() : null;
                if (!bc) continue;
                bc.size = Vector3.one * 0.001f;
                bc.center = body ? t.InverseTransformPoint(body.transform.TransformPoint(body.center)) : Vector3.zero;
                shrunk++;
            }
            return shrunk;
        }

        internal static string DoorGlass(Transform door, Transform inner, bool left, Matrix4x4 innerToCar)
        {
            const string glassMarker = "Car11DoorGlass";
            if (inner.Find(glassMarker)) return "already done";
            var body = inner.Find("Collider") ? inner.Find("Collider").GetComponent<BoxCollider>() : null;
            int shrunk = Car10WindowOff(inner);
            var p = door.GetComponent<pickupable>();
            int glass = LayerMask.NameToLayer("Glass");
            var holder = new GameObject(glassMarker).transform;
            holder.SetParent(inner, false);
            holder.gameObject.layer = glass;
            float side = left ? 1f : -1f;
            var toInner = innerToCar.inverse;
            var rot = toInner.rotation * Quaternion.LookRotation(Mirror(Data.GlassForward, side), Mirror(Data.GlassUp, side));
            int n = 0;
            foreach (var strip in Data.DoorGlass)
            {
                var go = new GameObject("Strip" + n);
                go.layer = glass;
                go.transform.SetParent(holder, false);
                go.transform.localPosition = toInner.MultiplyPoint3x4(Mirror(strip.Center, side));
                go.transform.localRotation = rot;
                var bc = go.AddComponent<BoxCollider>();
                bc.size = strip.Size;
                if (body) bc.sharedMaterial = body.sharedMaterial;
                var ls = go.AddComponent<layerScript>();
                if (p && p.cols != null) p.cols.Add(ls);
                n++;
            }
            return $"{shrunk} Car10 window colliders shrunk, {n} glass strips" + (p ? "" : " (no pickupable)");
        }
    }
}
