using System.Collections.Generic;
using UnityEngine;

namespace CarTrailer
{
    /// Test hooks for TLD Revamp's debug bridge (`call CarTrailer.Probe.Wheels`): what the car trailers in the world
    /// carry, as text (tools/cartrailersave.py).
    public static class Probe
    {
        /// Each car trailer: its wheel slots and how many parts sit in each, and its save id.
        public static string Wheels()
        {
            var rows = new List<string>();
            foreach (var save in Object.FindObjectsOfType<tosaveitemscript>())
            {
                if (save.id != Plugin.ItemId) continue;
                int slots = 0, parts = 0, most = 0;
                foreach (var ps in save.GetComponentsInChildren<partslotscript>(true))
                {
                    if (!ps.name.Contains("Wheel")) continue;
                    slots++; int n = 0;
                    foreach (var p in ps.parts) if (p != null) n++;
                    parts += n; most = Mathf.Max(most, n);
                }
                int tyres = 0;
                foreach (var a in save.GetComponentsInChildren<attachablescript>(true)) if (a.GetComponent<tosaveitemscript>() != null && a.gameObject != save.gameObject) tyres++;
                rows.Add($"{save.name} at {save.transform.position}: wheel slots {slots}, parts in them {parts}, most in one {most}, attached items {tyres}");
            }
            return rows.Count == 0 ? "none" : string.Join(" | ", rows);
        }

        /// Each car trailer's items on it, by the slot (or object) each hangs on (a spawned trailer's built-in parts
        /// and loaded ones have different names).
        public static string Parts()
        {
            var rows = new List<string>();
            foreach (var save in Object.FindObjectsOfType<tosaveitemscript>())
            {
                if (save.id != Plugin.ItemId) continue;
                var names = new List<string>();
                foreach (var a in save.GetComponentsInChildren<attachablescript>(true))
                {
                    if (a.gameObject == save.gameObject || a.GetComponent<tosaveitemscript>() == null) continue;
                    names.Add(a.slot != null ? a.slot.name : a.transform.parent != null ? a.transform.parent.name : "-");
                }
                names.Sort();
                rows.Add(save.name + ": " + string.Join(", ", names));
            }
            return rows.Count == 0 ? "none" : string.Join(" | ", rows);
        }

        /// The nearest trailer's physics: mass, centre of mass, inertia, the hitch joint, each wheel's suspension and grip.
        public static string Physics()
        {
            var pl = mainscript.s.player.transform.position;
            utanfutoscript best = null; float bd = float.MaxValue;
            foreach (var t in Object.FindObjectsOfType<utanfutoscript>())
            {
                float d = (t.transform.position - pl).sqrMagnitude;
                if (d < bd) { bd = d; best = t; }
            }
            if (best == null) return "no trailer";
            var rb = best.GetComponent<Rigidbody>(); var c = System.Globalization.CultureInfo.InvariantCulture;
            var s = new System.Text.StringBuilder();
            s.AppendFormat(c, "{0} id {1} mass {2:F0} com {3} inertia {4} rot {5} drag {6:F2} angdrag {7:F2} solver {8}/{9} interp {10} cols {11}",
                best.name, best.GetComponent<tosaveitemscript>()?.id ?? -1, rb.mass, rb.centerOfMass.ToString("F2"), rb.inertiaTensor.ToString("F0"), rb.inertiaTensorRotation.eulerAngles.ToString("F0"),
                rb.drag, rb.angularDrag, rb.solverIterations, rb.solverVelocityIterations, rb.interpolation, best.GetComponentsInChildren<Collider>().Length);
            var grip = best.GetComponent<attachgripscript>();
            if (grip != null && grip.J != null)
            {
                var j = grip.J; s.AppendFormat(c, "; joint {0} anchor {1} connected {2} massScale {3:F2}/{4:F2} grip at {5}", j.GetType().Name, j.anchor.ToString("F2"),
                    j.connectedBody != null ? j.connectedBody.name + " m " + j.connectedBody.mass.ToString("F1", c) : "none", j.massScale, j.connectedMassScale, best.transform.InverseTransformPoint(grip.GripPos.position).ToString("F2"));
                if (j is ConfigurableJoint cj) s.AppendFormat(c, " motion {0}{1}{2} ang {3}{4}{5} proj {6}", cj.xMotion, cj.yMotion, cj.zMotion, cj.angularXMotion, cj.angularYMotion, cj.angularZMotion, cj.projectionMode);
                if (j is CharacterJoint ch) s.AppendFormat(c, " swing1 {0:F0} swing2 {1:F0} twist {2:F0}..{3:F0}", ch.swing1Limit.limit, ch.swing2Limit.limit, ch.lowTwistLimit.limit, ch.highTwistLimit.limit);
                if (j is HingeJoint hj) s.AppendFormat(c, " axis {0} limits {1}", hj.axis, hj.useLimits);
                if (grip.Grip != null) { var g = grip.Grip.GetComponent<Rigidbody>(); s.AppendFormat(c, " ball rb {0} parent {1}", g != null ? g.mass.ToString("F1", c) + (g.isKinematic ? " kinematic" : "") : "none", grip.Grip.transform.parent != null ? grip.Grip.transform.parent.name : "-"); }
            }
            foreach (var w in best.wheels)
            {
                if (w == null) continue;
                var sp = w.suspensionSpring; var fw = w.forwardFriction; var sw = w.sidewaysFriction;
                w.GetGroundHit(out var hit);
                s.AppendFormat(c, "; wheel {0} at {1} r {2:F2} m {3:F0} susp {4:F2} spring {5:F0} damper {6:F0} target {7:F2} fwd {8:F2}/{9:F2} side ex {10:F2} {11:F2} as {12:F2} {13:F2} stiff {14:F2} load {15:F0} grounded {16} fapd {17:F2}",
                    w.name, best.transform.InverseTransformPoint(w.transform.position).ToString("F2"), w.radius, w.mass, w.suspensionDistance, sp.spring, sp.damper, sp.targetPosition,
                    fw.stiffness, fw.extremumValue, sw.extremumSlip, sw.extremumValue, sw.asymptoteSlip, sw.asymptoteValue, sw.stiffness, hit.force, w.isGrounded, w.forceAppPointDistance);
            }
            return s.ToString();
        }

        static utanfutoscript Nearest()
        {
            var pl = mainscript.s.player.transform.position;
            utanfutoscript best = null; float bd = float.MaxValue;
            foreach (var t in Object.FindObjectsOfType<utanfutoscript>())
            {
                float d = (t.transform.position - pl).sqrMagnitude;
                if (d < bd) { bd = d; best = t; }
            }
            return best;
        }

        /// Tries values on the nearest trailer (tools/cartrailersway.py): "mass=500,spring=40000,damper=3500,ball=20,comz=0.5".
        public static string Tune(string spec)
        {
            var t = Nearest(); if (t == null) return "no trailer";
            var c = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var kv in spec.Split(','))
            {
                var p = kv.Split('='); if (p.Length != 2) continue;
                float v = float.Parse(p[1], c);
                switch (p[0])
                {
                    case "mass": var ms = t.GetComponent<massScript>(); if (ms != null) ms.SetMass(v + ms.OwnMass() - ms.Mass()); break;   // the total
                    case "spring": foreach (var w in t.wheels) { var s = w.suspensionSpring; s.spring = v; w.suspensionSpring = s; } break;
                    case "damper": foreach (var w in t.wheels) { var s = w.suspensionSpring; s.damper = v; w.suspensionSpring = s; } break;
                    case "side": foreach (var w in t.wheels) { var f = w.sidewaysFriction; f.stiffness = v; w.sidewaysFriction = f; } break;
                    case "ball":
                        var grip = t.GetComponent<attachgripscript>();
                        if (grip != null && grip.J != null) grip.J.connectedMassScale = v;
                        var att = grip != null && grip.Grip != null ? grip.Grip.GetComponent<attachablescript>() : null;
                        if (att != null && att.J != null) att.J.massScale = v;
                        break;
                    case "comz":
                        if (t.CenterOfMassAttached != null) { var lp = t.transform.InverseTransformPoint(t.CenterOfMassAttached.position); t.CenterOfMassAttached.position = t.transform.TransformPoint(new Vector3(lp.x, lp.y, v)); }
                        t.RefreshCenterOffMass(t.attached, t.rear);
                        break;
                    case "angdrag": t.GetComponent<Rigidbody>().angularDrag = v; break;
                    case "contacts": if (t.GetComponent<ContactLog>() == null) t.gameObject.AddComponent<ContactLog>(); ContactLog.Log.Clear(); break;
                    case "target": foreach (var w in t.wheels) { var s = w.suspensionSpring; s.targetPosition = v; w.suspensionSpring = s; } break;
                    case "travel": foreach (var w in t.wheels) w.suspensionDistance = v; break;
                    case "slick":
                        var pm = new PhysicMaterial("CarTrailerUnderbody") { dynamicFriction = v, staticFriction = v, frictionCombine = PhysicMaterialCombine.Minimum };
                        foreach (var col in t.GetComponentsInChildren<Collider>()) if (!col.isTrigger && !(col is WheelCollider) && t.transform.InverseTransformPoint(col.bounds.center).y < 0.75f) col.sharedMaterial = pm;
                        break;
                    case "fapd": foreach (var w in t.wheels) w.forceAppPointDistance = v; break;
                    case "sway": var sd = t.GetComponent<SwayDamper>() ?? t.gameObject.AddComponent<SwayDamper>(); sd.Strength = v; break;
                }
            }
            return Physics();
        }

        /// What the trailers' bodies touched since the last call (Tune "contacts=1" first).
        public static string Contacts() { var s = string.Join(" | ", ContactLog.Log); ContactLog.Log.Clear(); return s.Length == 0 ? "none" : s; }

        /// A sideways push on the nearest trailer: its turn rate changed by this many degrees a second.
        public static string Kick(string degPerS)
        {
            var t = Nearest(); if (t == null) return "no trailer";
            var rb = t.GetComponent<Rigidbody>();
            rb.angularVelocity += Vector3.up * float.Parse(degPerS, System.Globalization.CultureInfo.InvariantCulture) * Mathf.Deg2Rad;
            return "kicked " + t.name;
        }

        /// The trailer nearest the player's car, how it rides: its angle to the car (yaw, + = to the right), roll and
        /// pitch, its up/down speed, turn and roll rates, hitched or not, upright or not (tools/cartrailerride.py).
        public static string Ride()
        {
            var car = mainscript.s.player.Car;
            if (car == null) return "not in a car";
            utanfutoscript best = null; float bd = float.MaxValue;
            foreach (var t in Object.FindObjectsOfType<utanfutoscript>())
            {
                float d = (t.transform.position - car.transform.position).sqrMagnitude;
                if (d < bd) { bd = d; best = t; }
            }
            if (best == null) return "no trailer";
            var tr = best.transform; var rb = best.GetComponent<Rigidbody>();
            float yaw = Vector3.SignedAngle(Vector3.ProjectOnPlane(car.transform.forward, Vector3.up), Vector3.ProjectOnPlane(tr.forward, Vector3.up), Vector3.up);
            var e = tr.eulerAngles; float roll = Mathf.DeltaAngle(0f, e.z), pitch = Mathf.DeltaAngle(0f, e.x);
            var local = rb != null ? tr.InverseTransformDirection(rb.angularVelocity) : Vector3.zero;
            var grip = best.GetComponent<attachgripscript>();
            bool hitched = grip != null && grip.J != null && grip.J.connectedBody != null;
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "yaw {0:F2} roll {1:F2} pitch {2:F2} vy {3:F3} yawrate {4:F3} rollrate {5:F3} speed {6:F2} hitched {7} upright {8:F3} id {9} dist {10:F1} caryawrate {11:F3} carroll {12:F2} grounded {13}",
                yaw, roll, pitch, rb != null ? rb.velocity.y - car.RB.velocity.y : 0f, local.y, local.z, rb != null ? rb.velocity.magnitude : 0f, hitched,
                Vector3.Dot(tr.up, Vector3.up), best.GetComponent<tosaveitemscript>()?.id ?? -1, Mathf.Sqrt(bd),
                Vector3.Dot(car.RB.angularVelocity, Vector3.up), Mathf.DeltaAngle(0f, car.transform.eulerAngles.z), best.wheels.FindAll(w => w != null && w.isGrounded).Count);
        }

        /// Loading as before the empty trailer (the full one loads, extra wheels stay), for making an old save.
        public static string Legacy(string on) { Plugin.LegacyForTest = on == "1" || on == "true"; return "legacy " + Plugin.LegacyForTest; }

        /// The save ids of the game's trailer prefabs (a full variant saves its base id).
        public static string Ids()
        {
            var db = itemdatabase.s;
            string Id(int i) { var s = db.items[i] != null ? db.items[i].GetComponent<tosaveitemscript>() : null; return s != null ? s.id.ToString() : "none"; }
            return $"utanfuto {Id((int)itemdatabase.i.utanfuto)}, utanfutofull {Id((int)itemdatabase.i.utanfutofull)}, cartrailer {Id(Plugin.ItemId)}, full {Id(Plugin.FullItemId)} ({(db.items[Plugin.FullItemId] != null ? db.items[Plugin.FullItemId].name : "none")}); holder children {Plugin.HolderChildren}";
        }

        // ---- reach (tools: trailerreach.py on the bench): can a player standing beside the trailer grab what lies on its bed?
        // Items are spawned on the bed, the player is put beside the trailer (or on it) looking at one, and what the game's
        // own pickup decision says (fpscontroller.BcanPickup, set by its pickup ray each frame) and what its rays hit is read.

        static readonly List<pickupable> Loaded = new List<pickupable>();
        static pickupable _aimed;

        static utanfutoscript CarTrailerNearest()
        {
            var pl = mainscript.s.player.transform.position;
            utanfutoscript best = null; float bd = float.MaxValue;
            foreach (var t in Object.FindObjectsOfType<utanfutoscript>())
            {
                var s = t.GetComponent<tosaveitemscript>();
                if (s == null || s.id != Plugin.ItemId) continue;
                float d = (t.transform.position - pl).sqrMagnitude;
                if (d < bd) { bd = d; best = t; }
            }
            return best;
        }

        static string F(float v) => v.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
        static string V(Vector3 v) => "(" + F(v.x) + " " + F(v.y) + " " + F(v.z) + ")";
        static float P(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

        /// The bed's surface under a point in the trailer's space (solid colliders only).
        static Vector3 OnBed(Transform tr, float x, float z)
        {
            var top = tr.TransformPoint(new Vector3(x, 3f, z));
            if (UnityEngine.Physics.Raycast(top, -tr.up, out var hit, 6f, ~0, QueryTriggerInteraction.Ignore)) return hit.point;
            return tr.TransformPoint(new Vector3(x, 0.6f, z));
        }

        /// "id x1,z1 x2,z2 ...": an item of that id dropped onto the bed at each point (the trailer's space), 0.3 m above it.
        public static string Load(string spec)
        {
            var t = CarTrailerNearest(); if (t == null) return "no car trailer";
            var parts = spec.Split(new[] { ' ', ';' }, System.StringSplitOptions.RemoveEmptyEntries);
            int id = int.Parse(parts[0]);
            var db = itemdatabase.s;
            if (id <= 0 || id >= db.items.Length || db.items[id] == null) return "no item " + id;
            var names = new List<string>();
            for (int k = 1; k < parts.Length; k++)
            {
                var xz = parts[k].Split(',');
                var at = OnBed(t.transform, P(xz[0]), P(xz[1])) + t.transform.up * 0.3f;
                var go = Object.Instantiate(db.items[id], at, t.transform.rotation);
                var save = savedatascript.s.InitAfterSpawn(go, savedatascript.s.GetNewKey());
                if (save != null && save.P != null) { Loaded.Add(save.P); names.Add((Loaded.Count - 1) + ":" + go.name); }
            }
            return string.Join(", ", names);
        }

        /// The spawned items: where each is in the trailer's space, whether the trailer holds it (its storage area's lock:
        /// a child of the area, no rigidbody of its own) and whether the player holds it.
        public static string Items()
        {
            var t = CarTrailerNearest(); if (t == null) return "no car trailer";
            var rows = new List<string>();
            for (int i = 0; i < Loaded.Count; i++)
            {
                var p = Loaded[i];
                if (p == null) { rows.Add(i + ": gone"); continue; }
                var lp = t.transform.InverseTransformPoint(p.transform.position);
                rows.Add(i + ": at " + V(lp) + " lock " + (p.physlock != null ? p.physlock.name : "-") + " child " + (p.transform.IsChildOf(t.transform) ? "y" : "n")
                         + " rb " + (p.GetComponent<Rigidbody>() == null ? "n" : p.GetComponent<Rigidbody>().isKinematic ? "kin" : p.GetComponent<Rigidbody>().IsSleeping() ? "asleep" : "y") + " held " + (mainscript.s.player.pickedUp == p ? "y" : "n"));
            }
            return rows.Count == 0 ? "none" : string.Join(" | ", rows);
        }

        /// "i side dist": the player stands `dist` metres out from the bed's edge on a side (L, R, B behind, F ahead, or
        /// IN: on the bed 1 m behind the item, HERE: where the player is) and looks at item i (or "x,y,z": a point in the
        /// trailer's space).
        public static string Aim(string spec)
        {
            var t = CarTrailerNearest(); if (t == null) return "no car trailer";
            var a = spec.Split(new[] { ' ', ';' }, System.StringSplitOptions.RemoveEmptyEntries);
            var pl = mainscript.s.player; var tr = t.transform;
            Vector3 target;
            if (a[0].Contains(","))
            {
                var c = a[0].Split(',');
                target = tr.TransformPoint(new Vector3(P(c[0]), P(c[1]), P(c[2])));
                _aimed = null;
            }
            else
            {
                int i = int.Parse(a[0]);
                if (i < 0 || i >= Loaded.Count || Loaded[i] == null) return "no item " + i;
                _aimed = Loaded[i];
                target = Centre(_aimed);
            }
            var lt = tr.InverseTransformPoint(target);
            if (a.Length > 1 && a[1] == "HERE") { LookAt(pl, target); return "looking at " + V(lt) + " from " + V(tr.InverseTransformPoint(pl.Cam.transform.position)); }
            float dist = a.Length > 2 ? P(a[2]) : 0.8f;
            Vector3 stand;   // feet, trailer space
            switch (a.Length > 1 ? a[1] : "L")
            {
                case "R": stand = new Vector3(BedHalfX(t) + dist, 0f, lt.z); break;
                case "B": stand = new Vector3(lt.x, 0f, BedRearZ(t) - dist); break;
                case "F": stand = new Vector3(lt.x, 0f, BedFrontZ(t) + dist); break;
                case "IN": stand = new Vector3(lt.x, 0f, lt.z - 1f); break;
                default: stand = new Vector3(-BedHalfX(t) - dist, 0f, lt.z); break;
            }
            Vector3 feet;
            if (a.Length > 1 && a[1] == "IN") feet = OnBed(tr, stand.x, stand.z);
            else
            {
                // the ground there, under the trailer's own colliders
                var top = tr.TransformPoint(new Vector3(stand.x, 4f, stand.z));
                feet = top + Vector3.down * 2f;
                foreach (var h in UnityEngine.Physics.RaycastAll(top, Vector3.down, 12f, ~0, QueryTriggerInteraction.Ignore))
                    if (h.collider.transform.root != tr.root && h.collider.transform.root != pl.transform.root && (feet == top + Vector3.down * 2f || h.point.y > feet.y)) feet = h.point;
            }
            pl.Teleport(feet + Vector3.up * 0.05f);
            LookAt(pl, target);
            return "standing at " + V(tr.InverseTransformPoint(feet)) + ", looking at " + V(lt);
        }

        static void LookAt(fpscontroller pl, Vector3 target)
        {
            var d = target - pl.Cam.transform.position;
            var flat = new Vector3(d.x, 0f, d.z);
            if (flat.sqrMagnitude > 1e-4f) pl.BodyRot.rotation = Quaternion.LookRotation(flat);
            pl.FyRot = -Mathf.Atan2(d.y, flat.magnitude) * Mathf.Rad2Deg;
            if (!mainscript.IsVR()) pl.Th.localEulerAngles = new Vector3(pl.FyRot, 0f, 0f);
        }

        /// Looks again at the aimed item (the camera settles a frame after a teleport).
        public static string Reaim()
        {
            var pl = mainscript.s.player;
            if (_aimed == null) return "nothing aimed";
            LookAt(pl, Centre(_aimed));
            return "ok";
        }

        /// The middle of the item's biggest solid collider that the game's pickup ray can hit (not a cap or handle).
        static Vector3 Centre(pickupable p)
        {
            var pl = mainscript.s.player; Collider best = null; float bv = -1f;
            foreach (var c in p.GetComponentsInChildren<Collider>())
            {
                if (!c.enabled || c.isTrigger || (pl.pickupLayer.value & (1 << c.gameObject.layer)) == 0) continue;
                var e = c.bounds.size; float v = e.x * e.y * e.z;
                if (v > bv) { bv = v; best = c; }
            }
            return best != null ? best.bounds.center : p.transform.position;
        }

        static float BedHalfX(utanfutoscript t)
        {
            var area = t.transform.Find("CarMount");
            var bc = area != null ? area.GetComponent<BoxCollider>() : null;
            return Mathf.Max(Plugin.BedHalfWidth, bc != null ? bc.size.x * 0.5f : 0f);
        }

        /// After a load: the items of this id on or near the bed (within 1 m of the storage area's box) become the list.
        public static string Collect(string id)
        {
            var t = CarTrailerNearest(); if (t == null) return "no car trailer";
            int n = int.Parse(id);
            var area = t.transform.Find("CarMount"); var bc = area != null ? area.GetComponent<BoxCollider>() : null;
            if (bc == null) return "no storage area";
            Loaded.Clear(); _aimed = null;
            var found = new List<pickupable>();
            foreach (var s in Object.FindObjectsOfType<tosaveitemscript>())
            {
                if (s.id != n || s.P == null) continue;
                var lp = area.InverseTransformPoint(s.transform.position) - bc.center;
                var half = bc.size * 0.5f + Vector3.one;
                if (Mathf.Abs(lp.x) <= half.x && Mathf.Abs(lp.y) <= half.y && Mathf.Abs(lp.z) <= half.z) found.Add(s.P);
            }
            // in order along the bed, front first, as they were loaded
            found.Sort((a, b) => t.transform.InverseTransformPoint(b.transform.position).z.CompareTo(t.transform.InverseTransformPoint(a.transform.position).z));
            Loaded.AddRange(found);
            return Items();
        }

        static float BedRearZ(utanfutoscript t) => BedZ(t, true);
        static float BedFrontZ(utanfutoscript t) => BedZ(t, false);
        static float BedZ(utanfutoscript t, bool rear)
        {
            var area = t.transform.Find("CarMount");
            var bc = area != null ? area.GetComponent<BoxCollider>() : null;
            if (bc == null) return rear ? -3f : 2f;
            float z = area.localPosition.z + bc.center.z;
            return rear ? z - bc.size.z * 0.5f : z + bc.size.z * 0.5f;
        }

        /// What the player looking now sees: the game's own pickup decision (BcanPickup and its prompt), and the first thing
        /// the game's pickup, use and push rays (fpscontroller: the camera's forward, FrayRange, its masks) hit, with every
        /// hit of the pickup ray along the way.
        public static string Sees()
        {
            var pl = mainscript.s.player; var cam = pl.Cam.transform;
            var t = CarTrailerNearest();
            string Hit(LayerMask mask)
            {
                if (!UnityEngine.Physics.Raycast(cam.position, cam.forward, out var h, pl.FrayRange, mask)) return "nothing";
                return Desc(h, t);
            }
            var all = UnityEngine.Physics.RaycastAll(cam.position, cam.forward, pl.FrayRange, pl.pickupLayer);
            System.Array.Sort(all, (x, y) => x.distance.CompareTo(y.distance));
            var hits = new List<string>(); foreach (var h in all) hits.Add(Desc(h, t));
            var held = pl.pickedUp;
            return "canPickup " + pl.BcanPickup + (pl.BcanPickup ? " (" + pl.StringPickup + ")" : "") + " aimedItem " + (_aimed != null ? _aimed.name : "-")
                   + " | pickup ray: " + Hit(pl.pickupLayer) + " | use ray: " + Hit(pl.useLayer) + " | push ray: " + Hit(pl.pushLayer)
                   + " | pickup ray all: " + (hits.Count == 0 ? "none" : string.Join("; ", hits)) + " | holding " + (held != null ? held.name : "-")
                   + " | range " + F(pl.FrayRange) + " cam " + (t != null ? V(t.transform.InverseTransformPoint(cam.position)) : "");
        }

        static string Desc(RaycastHit h, utanfutoscript t)
        {
            var c = h.collider; var p = c.GetComponentInParent<pickupable>();
            string who = _aimed != null && p == _aimed ? "THE ITEM" : t != null && c.transform.IsChildOf(t.transform) && (p == null || !p.transform.IsChildOf(t.transform) || p.transform == t.transform) ? "trailer" : p != null ? "item " + p.name : c.transform.root.name;
            return c.name + " [" + who + ", layer " + LayerMask.LayerToName(c.gameObject.layer) + (c.isTrigger ? ", trigger" : "") + ", " + F(h.distance) + " m]";
        }

        /// The player grabs what the game offers to pick up, as its pickup button does (fpscontroller.Pickup with the ray's
        /// point), only when the game's own decision (BcanPickup) is to pick up and its pickup ray is on the aimed item.
        public static string Grab()
        {
            var pl = mainscript.s.player; var cam = pl.Cam.transform;
            if (pl.pickedUp != null) return "already holding " + pl.pickedUp.name;
            if (!UnityEngine.Physics.Raycast(cam.position, cam.forward, out var h, pl.FrayRange, pl.pickupLayer)) return "refused: the pickup ray hits nothing";
            var p = h.collider.GetComponentInParent<pickupable>();
            if (!pl.BcanPickup) return "refused: the game offers no pickup (ray on " + h.collider.name + ")";
            if (p == null || (_aimed != null && p != _aimed)) return "refused: the ray is on " + h.collider.name + ", not the item";
            pl.Pickup(p, h.point);
            return "picked " + p.name;
        }

        /// Lets go of what the player holds (fpscontroller.Drop, the game's drop).
        public static string Drop() { var pl = mainscript.s.player; if (pl.pickedUp == null) return "holding nothing"; var n = pl.pickedUp.name; pl.Drop(); return "dropped " + n; }

        /// The nearest car trailer's storage area: its box (layer, collider on/off, trigger), what it holds.
        public static string Area()
        {
            var t = CarTrailerNearest(); if (t == null) return "no car trailer";
            var m = t.GetComponentInChildren<mountStuff>(true); if (m == null) return "no storage area";
            var c = m.col;
            return m.name + ": " + m.sType + " noPhysicsLock " + m.noPhysicsLock + ", box " + (c != null ? "layer " + LayerMask.LayerToName(c.gameObject.layer) + " enabled " + c.enabled + " trigger " + c.isTrigger + " size " + V(c.size) + " at " + V(t.transform.InverseTransformPoint(c.transform.TransformPoint(c.center))) : "none")
                   + ", stored " + m.stored.Count + ", cars " + m.storedcars.Count + ", physics lock setting " + settingsscript.s.S.IPhysicsLock;
        }

        /// Removes the spawned items.
        public static string Clear() { int n = 0; foreach (var p in Loaded) if (p != null) { Object.Destroy(p.gameObject); n++; } Loaded.Clear(); _aimed = null; return "removed " + n; }

        /// Hitches the nearest car trailer to the nearest car (as RevaMP's `mount hitch` does outside a session: the trailer to
        /// where its drawbar meets the car's tow ball, the drawbar's part script attached to that slot), handbrake off.
        public static string Hitch()
        {
            var t = CarTrailerNearest(); if (t == null) return "no car trailer";
            var tr = t.GetComponent<tosaveitemscript>(); var grip = tr.attachable;
            if (grip == null) return "the trailer has no grip";
            if (grip.attached) return "already hitched";
            carscript car = null; float bd = float.MaxValue;
            foreach (var c in Object.FindObjectsOfType<carscript>())
            {
                float d = (c.transform.position - t.transform.position).sqrMagnitude;
                if (d < bd && c.GetComponentInParent<utanfutoscript>() == null) { bd = d; car = c; }
            }
            if (car == null) return "no car";
            foreach (var s in car.GetComponentsInChildren<partslotscript>(true))
            {
                bool can = false;
                try { can = s.tipus != null && s.CanCraft(grip); } catch { }
                if (!can || s.T == null) continue;
                var gp = grip.GetComponent<pickupable>();
                if (grip.tosave == null) grip.tosave = gp != null && gp.tosave != null ? gp.tosave : tr;
                var off = s.T.position - grip.transform.position;
                foreach (var body in new[] { tr.GetComponent<Rigidbody>(), grip.GetComponent<Rigidbody>() })
                    if (body != null) { body.transform.position += off; body.position = body.transform.position; body.velocity = Vector3.zero; body.angularVelocity = Vector3.zero; }
                grip.Attach(s);
                if (t.brake != null) t.brake.currentTurnState = 0;
                return "hitched to " + car.name + " at " + s.name;
            }
            return "no slot of " + car.name + " takes the drawbar";
        }
    }
}
