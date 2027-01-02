using System.Collections.Generic;
using UnityEngine;
using HarmonyLib;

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
                    case "mount": foreach (var w in t.wheels) { w.transform.position += t.transform.up * v; w.suspensionDistance += v; } break;   // the suspension's top up by v, its lowest point kept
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

        /// Cars near the nearest car trailer: local position, velocity, whether the bed area says it is inside, frozen or not.
        public static string CarsNear()
        {
            var t = CarTrailerNearest(); if (t == null) return "no car trailer";
            var td = t.GetComponent<CarTieDown>();
            var rows = new List<string>();
            foreach (var c in Object.FindObjectsOfType<carscript>())
            {
                if (c == null) continue;
                var rb = c.GetComponent<Rigidbody>();
                Vector3 p = rb != null ? rb.position : c.transform.position;
                var lp = t.transform.InverseTransformPoint(p);
                if (lp.magnitude > 15f) continue;
                rows.Add(c.name + " local " + V(lp) + " v " + F((rb != null ? rb.velocity : Vector3.zero).magnitude)
                    + " kin " + (rb != null && rb.isKinematic) + " area " + (td != null && td.InAreaForTest(c)) + " hb " + F(c.handbrake)
                    + " lock " + c.whlocked);
            }
            return (td != null ? td.DebugInfo() : "no tie-down") + " | " + (rows.Count == 0 ? "no cars" : string.Join("; ", rows));
        }

        /// Moves the nearest car trailer's body by "x,y,z" (world axes, m) or a single upward distance: a test hook to
        /// stretch the ball joint past RevaMP's CorrectGap without crashing the rig.
        public static string Snap(string spec)
        {
            var t = CarTrailerNearest(); if (t == null) return "no car trailer";
            var rb = t.GetComponent<Rigidbody>(); if (rb == null) return "no body";
            Vector3 shift;
            if (spec.Contains(","))
            {
                var a = spec.Split(',');
                shift = new Vector3(P(a[0]), P(a[1]), P(a[2]));
            }
            else shift = t.transform.up * P(spec);
            rb.position += shift;
            rb.transform.position = rb.position;
            UnityEngine.Physics.SyncTransforms();
            return "snapped trailer by " + V(shift);
        }

        /// The nearest car trailer's global position and yaw, for spawning a test car behind its ramp.
        public static string TrailerPos()
        {
            var t = CarTrailerNearest(); if (t == null) return "no car trailer";
            var g = mainscript.GlobalFromUnityPos(t.transform.position);
            var c = System.Globalization.CultureInfo.InvariantCulture;
            return string.Format(c, "gx {0:F2} gz {1:F2} yaw {2:F2} y {3:F2}", g.x, g.z, t.transform.eulerAngles.y, t.transform.position.y);
        }

        /// The player's car in the nearest car trailer's space: position, speed, grounded wheels, on the bed or ramp.
        public static string CarHere()
        {
            var t = CarTrailerNearest(); if (t == null) return "no car trailer";
            var pl = mainscript.s != null ? mainscript.s.player : null;
            var car = pl != null ? pl.Car : null; if (car == null) return "not in a car";
            var lp = t.transform.InverseTransformPoint(car.transform.position);
            int grounded = 0; var ws = car.GetComponentsInChildren<WheelCollider>(true);
            foreach (var w in ws) if (w != null && w.enabled && w.isGrounded) grounded++;
            int joints = 0; var trb = t.GetComponent<Rigidbody>();
            foreach (var j in car.GetComponentsInChildren<Joint>(true)) if (j != null && j.connectedBody == trb) joints++;
            int stored = 0; var m = t.GetComponentInChildren<mountStuff>(true);
            if (m != null) foreach (var c in m.storedcars) if (c == car) stored++;
            var eng = car.Engine; var inp = inputscript.i;
            var trRb = t.GetComponent<Rigidbody>(); var crb = car.GetComponent<Rigidbody>();
            float relv = crb != null && trRb != null ? (crb.velocity - trRb.GetPointVelocity(crb.worldCenterOfMass)).magnitude : 0f;
            float ang = Quaternion.Angle(t.transform.rotation, car.transform.rotation);
            return "car " + car.name + " local " + V(lp) + " speed " + F(car.speed) + " grounded " + grounded + "/" + ws.Length
                 + " trav " + F(trRb != null ? trRb.velocity.magnitude : 0f) + " relv " + F(relv) + " angRel " + F(ang)
                 + " wheelLocked " + car.whlocked + " hb " + F(car.handbrake) + " bhb " + car.BhandBrake + " jointsToTrailer " + joints + " stored " + stored
                 + " eng " + (eng != null && eng.running) + " gear " + car.gear + " thr " + F(car.throttle) + " brk " + F(car.brake) + " rpm " + F(eng != null ? eng.rpm : 0f)
                 + " in " + (inp != null ? F(inp.throttle) + "/" + F(inp.brake) + "/" + F(inp.handbrake) : "-")
                 + " inArea " + (t.GetComponent<CarTieDown>() != null && t.GetComponent<CarTieDown>().InAreaForTest(car))
                 + " onRamp " + (t.GetComponent<RampTraction>() != null ? t.GetComponent<RampTraction>().BoostedCount : -1);
        }

        /// Sets/reads the nearest car trailer's handbrake lever (utanfutoscript.Update brakes the wheels at state 1).
        public static string TrailerBrake(string state)
        {
            var t = CarTrailerNearest(); if (t == null) return "no car trailer";
            if (t.brake == null) return "no handbrake lever";
            if (!string.IsNullOrEmpty(state)) t.brake.currentTurnState = int.Parse(state, System.Globalization.CultureInfo.InvariantCulture);
            return "brake state " + t.brake.currentTurnState;
        }

        /// Puts the player beside a car on/at the trailer (the frozen loaded car first, else a stored car), for sitting
        /// in it or looking at it. `side` 1 = right, -1 = left, 0 = behind.
        public static string NearLoaded(string side)
        {
            var t = CarTrailerNearest(); if (t == null) return "no car trailer";
            carscript car = null;
            var td = t.GetComponent<CarTieDown>();
            if (td != null) car = td.FirstFrozenCar;
            if (car == null)
            {
                var m = t.GetComponentInChildren<mountStuff>(true);
                if (m != null) foreach (var c in m.storedcars) if (c != null) { car = c; break; }
            }
            if (car == null)
            {
                float bd = float.MaxValue;
                foreach (var c in Object.FindObjectsOfType<carscript>())
                {
                    if (c == null || c.transform.IsChildOf(t.transform)) continue;
                    float d = (c.transform.position - t.transform.position).sqrMagnitude;
                    if (d < bd) { bd = d; car = c; }
                }
            }
            if (car == null) return "no car";
            float s = P(string.IsNullOrEmpty(side) ? "1" : side);
            Vector3 at = car.transform.position + car.transform.right * (2.2f * s) + Vector3.up * 1.0f;
            if (UnityEngine.Physics.Raycast(at + Vector3.up * 3f, Vector3.down, out var hit, 10f, ~0, QueryTriggerInteraction.Ignore)) at = hit.point + Vector3.up * 0.1f;
            mainscript.s.player.Teleport(at);
            return "beside " + car.name;
        }

        /// Test driver: sets the game's input after inputscript.Update (a Harmony postfix): "throttle,steer,brake,
        /// handbrake" (steer -1..1). Stops when the player leaves the car or StopDrive. `drive` alone reports.
        public static string Drive(string spec)
        {
            var pl = mainscript.s != null ? mainscript.s.player : null;
            if (pl == null || pl.Car == null || !pl.Car.isPlayerDriving) return "not driving a car";
            if (string.IsNullOrEmpty(spec)) return ProbeDriver.Status();
            var p = spec.Split(',');
            ProbeDriver.On = true;
            ProbeDriver.Throttle = p.Length > 0 ? P(p[0]) : 0f;
            ProbeDriver.Steer = p.Length > 1 ? P(p[1]) : 0f;
            ProbeDriver.Brake = p.Length > 2 ? P(p[2]) : 0f;
            ProbeDriver.Handbrake = p.Length > 3 ? P(p[3]) : 0f;
            return ProbeDriver.Status();
        }

        public static string StopDrive() { ProbeDriver.On = false; return "driver stopped"; }

        /// The nearest car trailer's loaded-car tie-down state: frozen/kinematic, offset drift, ignore pairs, trailer
        /// mass/COM, RevaMP proxy link and ramp traction count.
        public static string TieDown()
        {
            var t = CarTrailerNearest(); if (t == null) return "no car trailer";
            var td = t.GetComponent<CarTieDown>();
            var rt = t.GetComponent<RampTraction>();
            var c = System.Globalization.CultureInfo.InvariantCulture;
            return (td != null ? td.Status() + " | " + td.MassStatus() : "no tie-down") + " | traction " + (rt != null ? rt.BoostedCount.ToString(c) : "-")
                 + string.Format(c, " | ever frozen {0} released {1} proxy {2} saveRefroze {3} frozenNow {4} | revamp {5}",
                     CarTieDown.FrozenEver, CarTieDown.ReleasedEver, CarTieDown.ProxyReleases, CarTieDown.SaveRefroze, CarTieDown.FrozenNow, RevampLink.Status());
        }

        static string PathOf(Transform root, Transform t)
        {
            if (t == null) return "null";
            var parts = new List<string>();
            for (var p = t; p != null && p != root; p = p.parent) parts.Add(p.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        static string BoxInTrailer(Transform tr, Bounds b, Transform src)
        {
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (int i = 0; i < 8; i++)
            {
                var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var lp = tr.InverseTransformPoint(src.TransformPoint(corner));
                min = Vector3.Min(min, lp); max = Vector3.Max(max, lp);
            }
            return "min " + V(min) + " max " + V(max) + " size " + V(max - min);
        }

        static void SetRampState(Transform ramp, string spec)
        {
            if (string.IsNullOrEmpty(spec) || spec == "-") return;
            var nums = spec.Split(',');
            if (nums.Length >= 2)
            {
                float rx = P(nums[0]), ry = P(nums[1]);
                foreach (var u in ramp.GetComponentsInChildren<usablescript>(true))
                {
                    u.FStart();
                    // turned as the player's pull turns it (the ground stop works on a pull, not on a loaded state)
                    float sens = mainscript.s.rotSens;
                    if (!u.rotateAble || sens == 0f) continue;
                    float dx = rx - u.xRot, dy = ry - u.yRot;
                    u.Rot((u.invX ? dx : -dx) / sens, (u.invY ? -dy : dy) / sens, false);
                }
            }
            else
            {
                int state = int.Parse(spec, System.Globalization.CultureInfo.InvariantCulture);
                foreach (var u in ramp.GetComponentsInChildren<usablescript>(true))
                {
                    u.FStart();
                    u.UpdTurnState(state, syncinmulti: false);
                    u.UpdTurnButtons();
                    if (u.turnButtons != null) foreach (var tb in u.turnButtons) { tb.SetTo(0f); if (tb.T != null) tb.T.position = tb.states[tb.state] != null ? tb.states[tb.state].position : tb.T.position; if (tb.T != null && tb.states[tb.state] != null) tb.T.rotation = tb.states[tb.state].rotation; }
                }
            }
            UnityEngine.Physics.SyncTransforms();
        }

        /// The Brakas tailgate ramp of the nearest car trailer: its transforms, use script states, meshes and colliders in
        /// the trailer's space; "ramp [state]" first puts every use script on it in that turn state (0 closed, 1 open).
        public static string Ramp(string spec)
        {
            var t = CarTrailerNearest(); if (t == null) return "no car trailer";
            var ramp = t.transform.Find("BrakasBed/RotRot");
            if (ramp == null) return "no BrakasBed/RotRot";
            var tr = t.transform; var s = new System.Text.StringBuilder();
            SetRampState(ramp, spec);
            s.Append("ramp ").Append(PathOf(tr, ramp)).Append(" at ").Append(V(tr.InverseTransformPoint(ramp.position))).Append(" rot ").Append(tr.InverseTransformDirection(ramp.rotation * Vector3.up).ToString("F2")).Append(" axes: up ").Append(V(tr.InverseTransformDirection(ramp.up))).Append(" fwd ").Append(V(tr.InverseTransformDirection(ramp.forward))).Append(" right ").Append(V(tr.InverseTransformDirection(ramp.right)));
            var rotT = ramp.Find("Rot"); if (rotT == null) rotT = ramp;
            Vector3 rampDir = rotT.forward.normalized;
            float elev = Mathf.Asin(Mathf.Clamp(Vector3.Dot(rampDir, tr.up), -1f, 1f)) * Mathf.Rad2Deg;
            float tipLen = 0f;
            foreach (var bc in ramp.GetComponentsInChildren<BoxCollider>(true))
            {
                if (!bc.enabled || bc.size.z < 0.5f) continue;
                for (int i = 0; i < 8; i++)
                {
                    var corner = bc.center + Vector3.Scale(bc.size * 0.5f, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    float p = Vector3.Dot(bc.transform.TransformPoint(corner) - rotT.position, rampDir);
                    if (p > tipLen) tipLen = p;
                }
            }
            float GroundAt(Vector3 world)
            {
                Vector3 top = world + Vector3.up * 2f;
                float best = float.MaxValue, y = float.NaN;
                foreach (var h in UnityEngine.Physics.RaycastAll(top, Vector3.down, 10f, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (h.collider == null) continue;
                    if (h.collider.transform == tr || h.collider.transform.IsChildOf(tr)) continue;
                    if (h.distance < best) { best = h.distance; y = h.point.y; }
                }
                return y;
            }
            Vector3 hingeW = rotT.position;
            Vector3 tipW = hingeW + rampDir * tipLen;
            float gyH = GroundAt(hingeW), gyT = GroundAt(tipW);
            s.Append(" | rampDir ").Append(V(tr.InverseTransformDirection(rampDir))).Append(" elevation ").Append(F(elev)).Append(" deg, length ").Append(F(tipLen))
             .Append(" m, hinge above ground ").Append(float.IsNaN(gyH) ? "?" : F(hingeW.y - gyH)).Append(" m, tip ").Append(V(tr.InverseTransformPoint(tipW)))
             .Append(" tip above ground ").Append(float.IsNaN(gyT) ? "?" : F(tipW.y - gyT)).Append(" m");
            foreach (var u in ramp.GetComponentsInChildren<usablescript>(true))
            {
                s.Append(" | usable ").Append(PathOf(tr, u.transform)).Append(" turnable ").Append(u.turnable).Append(" rotatable ").Append(u.rotateAble).Append(" slideable ").Append(u.slideAble).Append(" tune ").Append(u.tuneAble)
                 .Append(" state ").Append(u.currentTurnState).Append("/").Append(u.maxTurnState).Append(" clamp ").Append(u.turnClampUpDown).Append(" anim ").Append(u.anim != null ? "yes" : "no")
                 .Append(" TDoor ").Append(u.TDoor != null ? PathOf(tr, u.TDoor) : "null").Append(" start ").Append(u.TstartPos != null ? V(tr.InverseTransformPoint(u.TstartPos.position)) + " rot " + tr.InverseTransformDirection(u.TstartPos.rotation * Vector3.forward).ToString("F2") : "null")
                 .Append(" end ").Append(u.TendPos != null ? V(tr.InverseTransformPoint(u.TendPos.position)) + " rot " + tr.InverseTransformDirection(u.TendPos.rotation * Vector3.forward).ToString("F2") : "null")
                 .Append(" RT1 ").Append(u.RT1 != null ? PathOf(tr, u.RT1) : "null").Append(" RT2 ").Append(u.RT2 != null ? PathOf(tr, u.RT2) : "null").Append(" turnButtons ").Append(u.turnButtons != null ? u.turnButtons.Count : 0).Append(" turnInput ").Append(u.turnInput != null ? u.turnInput.Count : 0)
                 .Append(" xRot ").Append(F(u.xRot)).Append(" yRot ").Append(F(u.yRot)).Append(" x ").Append(F(u.minX)).Append("..").Append(F(u.maxX)).Append(" y ").Append(F(u.minY)).Append("..").Append(F(u.maxY))
                 .Append(" inv ").Append(u.invX).Append("/").Append(u.invY).Append(" R1 ").Append(F(u.R1X)).Append("/").Append(F(u.R1Y)).Append("/").Append(F(u.R1Z))
                 .Append(" R2 ").Append(F(u.R2X)).Append("/").Append(F(u.R2Y)).Append("/").Append(F(u.R2Z))
                 .Append(" map1 ").Append(u.Xto1X ? "X" : "").Append(u.Xto1Y ? "Y" : "").Append(u.Xto1Z ? "Z" : "").Append("/").Append(u.Yto1X ? "X" : "").Append(u.Yto1Y ? "Y" : "").Append(u.Yto1Z ? "Z" : "");
                if (u.turnButtons != null)
                    for (int i = 0; i < u.turnButtons.Count; i++)
                    {
                        var tb = u.turnButtons[i];
                        s.Append(" [tb").Append(i).Append(" T ").Append(tb.T != null ? PathOf(tr, tb.T) + "@" + V(tr.InverseTransformPoint(tb.T.position)) + " rot " + tr.InverseTransformDirection(tb.T.rotation * Vector3.forward).ToString("F2") : "null")
                         .Append(" state ").Append(tb.state).Append(" value ").Append(F(tb.value)).Append(" speed ").Append(F(tb.speed)).Append(" states ");
                        if (tb.states != null) for (int k = 0; k < tb.states.Length; k++)
                        {
                            var st = tb.states[k];
                            s.Append(k).Append(":").Append(st != null ? PathOf(tr, st) + "@" + V(tr.InverseTransformPoint(st.position)) + " rot " + tr.InverseTransformDirection(st.rotation * Vector3.forward).ToString("F2") : "null").Append(";");
                        }
                        s.Append("]");
                    }
            }
            foreach (var mf in ramp.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                s.Append(" | mesh ").Append(mf.name).Append(" mat ").Append(mf.GetComponent<MeshRenderer>() != null && mf.GetComponent<MeshRenderer>().sharedMaterial != null ? mf.GetComponent<MeshRenderer>().sharedMaterial.name : "-")
                 .Append(" bounds ").Append(BoxInTrailer(tr, mf.sharedMesh.bounds, mf.transform));
            }
            foreach (var c in ramp.GetComponentsInChildren<Collider>(true))
            {
                if (c.isTrigger) { s.Append(" | trigger ").Append(c.name); continue; }
                Bounds b;
                if (c is BoxCollider bc) b = new Bounds(bc.center, bc.size);
                else if (c is MeshCollider mc && mc.sharedMesh != null) b = mc.sharedMesh.bounds;
                else if (c is CapsuleCollider cc) b = new Bounds(cc.center, new Vector3(cc.radius * 2f, cc.height, cc.radius * 2f));
                else if (c is SphereCollider sc) b = new Bounds(sc.center, Vector3.one * sc.radius * 2f);
                else continue;
                s.Append(" | col ").Append(c.name).Append(" ").Append(c.GetType().Name).Append(" mat ").Append(c.sharedMaterial != null ? c.sharedMaterial.name : "-")
                 .Append(" ").Append(BoxInTrailer(tr, b, c.transform));
            }
            return s.ToString();
        }

        struct LocalBox { public string Path; public float MinZ, MaxZ, MinY, MaxY, MinX, MaxX; public bool Active; }

        static LocalBox ExtentsIn(Transform frame, Bounds b, Transform owner, bool active)
        {
            var lb = new LocalBox { Path = "", Active = active, MinX = float.MaxValue, MaxX = float.MinValue, MinY = float.MaxValue, MaxY = float.MinValue, MinZ = float.MaxValue, MaxZ = float.MinValue };
            for (int i = 0; i < 8; i++)
            {
                var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var p = frame.InverseTransformPoint(owner.TransformPoint(corner));
                if (p.x < lb.MinX) lb.MinX = p.x; if (p.x > lb.MaxX) lb.MaxX = p.x;
                if (p.y < lb.MinY) lb.MinY = p.y; if (p.y > lb.MaxY) lb.MaxY = p.y;
                if (p.z < lb.MinZ) lb.MinZ = p.z; if (p.z > lb.MaxZ) lb.MaxZ = p.z;
            }
            return lb;
        }

        static Bounds ColliderBounds(Collider c)
        {
            if (c is BoxCollider bc) return new Bounds(bc.center, bc.size);
            if (c is MeshCollider mc && mc.sharedMesh != null) return mc.sharedMesh.bounds;
            if (c is CapsuleCollider cc) return new Bounds(cc.center, new Vector3(cc.radius * 2f, cc.height, cc.radius * 2f));
            if (c is SphereCollider sc) return new Bounds(sc.center, Vector3.one * sc.radius * 2f);
            return new Bounds(c.bounds.center, c.bounds.size);
        }

        /// What is driven on, from the bed to behind the ramp: height over the ground every 10 cm, at "x" across the trailer.
        public static string Profile(string spec)
        {
            var t = CarTrailerNearest(); if (t == null) return "no car trailer";
            float x = P(spec); var tr = t.transform; var s = new System.Text.StringBuilder();
            for (float z = 0.5f; z > -6.5f; z -= 0.1f)
            {
                float best = float.NaN;
                foreach (var h in UnityEngine.Physics.RaycastAll(tr.TransformPoint(new Vector3(x, 1.2f, z)), -tr.up, 4f, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (!h.collider.transform.IsChildOf(tr)) continue;
                    float y = tr.InverseTransformPoint(h.point).y; if (float.IsNaN(best) || y > best) best = y;
                }
                s.Append(F(z)).Append(':').Append(float.IsNaN(best) ? "-" : F(best)).Append(' ');
            }
            return s.ToString();
        }

        /// Full geometry audit of the ramp in the Rot frame: x = thickness/normal, y = width, z = length from hinge.
        /// Prints every mesh and collider under Rot with local transform, mesh bounds and Rot-frame extents.
        public static string RampGeom(string spec)
        {
            var t = CarTrailerNearest(); if (t == null) return "no car trailer";
            var ramp = t.transform.Find("BrakasBed/RotRot");
            if (ramp == null) return "no BrakasBed/RotRot";
            SetRampState(ramp, spec);
            var tr = t.transform; var rotT = ramp.Find("Rot"); if (rotT == null) rotT = ramp;
            var s = new System.Text.StringBuilder();
            s.Append("hingeT ").Append(V(tr.InverseTransformPoint(rotT.position)))
             .Append(" rotLocal ").Append(rotT.localPosition.ToString("F3") + "/" + rotT.localEulerAngles.ToString("F1") + "/" + rotT.localScale.ToString("F2"))
             .Append(" rotAxesT right ").Append(V(tr.InverseTransformDirection(rotT.right))).Append(" up ").Append(V(tr.InverseTransformDirection(rotT.up))).Append(" fwd ").Append(V(tr.InverseTransformDirection(rotT.forward)));
            foreach (var u in ramp.GetComponentsInChildren<usablescript>(true))
                s.Append(" | usable ").Append(PathOf(tr, u.transform)).Append(" y ").Append(F(u.minY)).Append("..").Append(F(u.maxY)).Append(" yRot ").Append(F(u.yRot));
            var gs = ramp.GetComponentInChildren<RampGroundStop>(true);
            if (gs != null) s.Append(" | groundStop maxY ").Append(F(gs.LimitDegrees)).Append(" used ").Append(gs.Applied).Append(" floor ").Append(F(gs.LimitDrop));
            foreach (var mf in ramp.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf == null || mf.sharedMesh == null) continue;
                var mr = mf.GetComponent<MeshRenderer>();
                Bounds b = mf.sharedMesh.bounds;
                var lb = ExtentsIn(rotT, b, mf.transform, mr != null && mr.enabled);
                lb.Path = PathOf(ramp, mf.transform);
                s.Append(" | mesh ").Append(lb.Path).Append(" meshName=").Append(mf.sharedMesh.name)
                 .Append(" active=").Append(mf.gameObject.activeInHierarchy).Append("/").Append(lb.Active)
                 .Append(" lpos=").Append(mf.transform.localPosition.ToString("F3")).Append(" lrot=").Append(mf.transform.localEulerAngles.ToString("F1")).Append(" lscale=").Append(mf.transform.localScale.ToString("F2"))
                 .Append(" mb=").Append(b.center.ToString("F3")).Append("+").Append(b.size.ToString("F3"))
                 .Append(" rotBox x[").Append(F(lb.MinX)).Append(",").Append(F(lb.MaxX)).Append("] y[").Append(F(lb.MinY)).Append(",").Append(F(lb.MaxY)).Append("] z[").Append(F(lb.MinZ)).Append(",").Append(F(lb.MaxZ)).Append("]");
                if (mf.name.IndexOf("trailer door", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var vs = mf.sharedMesh.vertices; int center = 0; float midY = (lb.MinY + lb.MaxY) * 0.5f; float halfW = (lb.MaxY - lb.MinY) * 0.5f;
                    foreach (var v in vs) { var p = rotT.InverseTransformPoint(mf.transform.TransformPoint(v)); if (Mathf.Abs(p.y) < halfW * 0.35f) center++; }
                    s.Append(" verts=").Append(vs.Length).Append(" centerFrac=").Append(F(halfW > 0.001f ? (float)center / vs.Length : 0f));
                }
            }
            foreach (var c in ramp.GetComponentsInChildren<Collider>(true))
            {
                if (c.isTrigger) { s.Append(" | trigger ").Append(PathOf(ramp, c.transform)); continue; }
                var lb = ExtentsIn(rotT, ColliderBounds(c), c.transform, c.enabled);
                lb.Path = PathOf(ramp, c.transform);
                s.Append(" | col ").Append(lb.Path).Append(" ").Append(c.GetType().Name).Append(" enabled=").Append(lb.Active).Append("/").Append(c.gameObject.activeInHierarchy)
                 .Append(" lpos=").Append(c.transform.localPosition.ToString("F3")).Append(" lrot=").Append(c.transform.localEulerAngles.ToString("F1")).Append(" lscale=").Append(c.transform.localScale.ToString("F2"));
                if (c is BoxCollider bc) s.Append(" bc=").Append(bc.center.ToString("F3")).Append("+").Append(bc.size.ToString("F3"));
                s.Append(" rotBox x[").Append(F(lb.MinX)).Append(",").Append(F(lb.MaxX)).Append("] y[").Append(F(lb.MinY)).Append(",").Append(F(lb.MaxY)).Append("] z[").Append(F(lb.MinZ)).Append(",").Append(F(lb.MaxZ)).Append("]");
            }
            foreach (var r in new[] { "tail light frame", "tail light trailer", "index trailer rear" })
            {
                var mf = FindDeep(ramp, r);
                if (mf == null) continue;
                var p = rotT.InverseTransformPoint(mf.position);
                string box = "";
                var lmf = mf.GetComponent<MeshFilter>();
                if (lmf != null && lmf.sharedMesh != null) { var lb = ExtentsIn(rotT, lmf.sharedMesh.bounds, lmf.transform, true); box = " box x[" + F(lb.MinX) + "," + F(lb.MaxX) + "] y[" + F(lb.MinY) + "," + F(lb.MaxY) + "] z[" + F(lb.MinZ) + "," + F(lb.MaxZ) + "]"; }
                s.Append(" | lamp ").Append(r).Append(" rotLocal=").Append(V(p)).Append(" lpos=").Append(mf.localPosition.ToString("F3")).Append(" lrot=").Append(mf.localEulerAngles.ToString("F1")).Append(box);
            }
            return s.ToString();
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t) { var f = FindDeep(c, name); if (f != null) return f; }
            return null;
        }

        /// Checks the ramp's visible door bounds against the driving collider in the Rot frame, and that the tail
        /// lamps sit on the visible door. "RampCheck" (current state) or "RampCheck 0"/"RampCheck 1".
        public static string RampCheck(string spec)
        {
            var t = CarTrailerNearest(); if (t == null) return "no car trailer";
            var ramp = t.transform.Find("BrakasBed/RotRot");
            if (ramp == null) return "no BrakasBed/RotRot";
            SetRampState(ramp, spec);
            var rotT = ramp.Find("Rot"); if (rotT == null) rotT = ramp;
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            int meshes = 0;
            foreach (var mf in ramp.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf == null || mf.sharedMesh == null) continue;
                var mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || !mr.enabled || !mf.gameObject.activeInHierarchy) continue;
                string n = mf.sharedMesh.name + " " + mf.name;
                if (n.IndexOf("tail light", System.StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("index trailer", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
                Bounds b = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = rotT.InverseTransformPoint(mf.transform.TransformPoint(corner));
                    if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x;
                    if (p.y < minY) minY = p.y; if (p.y > maxY) maxY = p.y;
                    if (p.z < minZ) minZ = p.z; if (p.z > maxZ) maxZ = p.z;
                }
                meshes++;
            }
            float cMinX = float.MaxValue, cMaxX = float.MinValue, cMinY = float.MaxValue, cMaxY = float.MinValue, cMinZ = float.MaxValue, cMaxZ = float.MinValue;
            Collider main = null;
            foreach (var c in ramp.GetComponentsInChildren<Collider>(true))
            {
                if (!c.enabled || c.isTrigger || !c.gameObject.activeInHierarchy) continue;
                if (!(c is BoxCollider bc) || bc.size.z < 0.5f) continue;
                if (c.GetComponent<usablescript>() != null) main = c;
                if (c.GetComponent<usablescript>() == null) continue;   // side rails / latches: check the driving collider
                for (int i = 0; i < 8; i++)
                {
                    var cc = bc.center + Vector3.Scale(bc.size * 0.5f, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = rotT.InverseTransformPoint(c.transform.TransformPoint(cc));
                    if (p.x < cMinX) cMinX = p.x; if (p.x > cMaxX) cMaxX = p.x;
                    if (p.y < cMinY) cMinY = p.y; if (p.y > cMaxY) cMaxY = p.y;
                    if (p.z < cMinZ) cMinZ = p.z; if (p.z > cMaxZ) cMaxZ = p.z;
                }
            }
            if (main == null || meshes == 0) return "FAIL no ramp collider or visual";
            float tol = 0.05f;
            bool lenOk = Mathf.Abs(minZ - cMinZ) <= tol && Mathf.Abs(maxZ - cMaxZ) <= tol;
            bool widOk = Mathf.Abs(minY - cMinY) <= tol && Mathf.Abs(maxY - cMaxY) <= tol;
            bool thkOk = Mathf.Abs(minX - cMinX) <= tol && Mathf.Abs(maxX - cMaxX) <= tol;
            // lamps: their mesh must sit flush on the visible door's rear/tail face (+x side in closed Rot frame)
            bool lampOk = true; var lampRows = new List<string>();
            foreach (var n in new[] { "tail light frame", "tail light trailer", "index trailer rear" })
            {
                var l = FindDeep(ramp, n); if (l == null) continue;
                var lmf = l.GetComponent<MeshFilter>(); if (lmf == null || lmf.sharedMesh == null) continue;
                Bounds lb = lmf.sharedMesh.bounds;
                float lMinX = float.MaxValue, lMaxX = float.MinValue, lMinY = float.MaxValue, lMaxY = float.MinValue, lMinZ = float.MaxValue, lMaxZ = float.MinValue;
                for (int i = 0; i < 8; i++)
                {
                    var corner = lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = rotT.InverseTransformPoint(lmf.transform.TransformPoint(corner));
                    if (p.x < lMinX) lMinX = p.x; if (p.x > lMaxX) lMaxX = p.x;
                    if (p.y < lMinY) lMinY = p.y; if (p.y > lMaxY) lMaxY = p.y;
                    if (p.z < lMinZ) lMinZ = p.z; if (p.z > lMaxZ) lMaxZ = p.z;
                }
                bool on = lMinX >= maxX - 0.06f && lMinX <= maxX + 0.05f
                       && lMinY >= minY - 0.05f && lMaxY <= maxY + 0.05f
                       && lMinZ >= minZ - 0.05f && lMaxZ <= maxZ + 0.05f;
                if (!on) lampOk = false;
                lampRows.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}(x[{1:F3},{2:F3}] y[{3:F3},{4:F3}] z[{5:F3},{6:F3}])", n, lMinX, lMaxX, lMinY, lMaxY, lMinZ, lMaxZ));
            }
            bool ok = lenOk && widOk && thkOk && lampOk;
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            return string.Format(ci, "{0} visual x[{1:F3},{2:F3}] y[{3:F3},{4:F3}] z[{5:F3},{6:F3}] col x[{7:F3},{8:F3}] y[{9:F3},{10:F3}] z[{11:F3},{12:F3}] len {13:F3}/{14:F3} wid {15:F3}/{16:F3} thk {17:F3}/{18:F3} meshes {19} lamps {20}{21}",
                ok ? "PASS" : "FAIL", minX, maxX, minY, maxY, minZ, maxZ, cMinX, cMaxX, cMinY, cMaxY, cMinZ, cMaxZ,
                maxZ - minZ, cMaxZ - cMinZ, maxY - minY, cMaxY - cMinY, maxX - minX, cMaxX - cMinX, meshes,
                string.Join(",", lampRows), ok ? "" : " [" + (lenOk ? "" : "length ") + (widOk ? "" : "width ") + (thkOk ? "" : "thickness ") + (lampOk ? "" : "lamps") + "]");
        }

        /// Places the player camera at a trailer-local point looking at a trailer-local target (for screenshots):
        /// "x,y,z,tx,ty,tz" (or 3 numbers: stand on the ground under that x,z, look at the trailer origin).
        public static string View(string spec)
        {
            var t = CarTrailerNearest(); if (t == null) return "no car trailer";
            var a = spec.Split(',');
            if (a.Length < 3) return "bad view";
            var tr = t.transform; var pl = mainscript.s.player;
            Vector3 feetLocal = new Vector3(P(a[0]), P(a[1]), P(a[2]));
            Vector3 targetLocal = a.Length >= 6 ? new Vector3(P(a[3]), P(a[4]), P(a[5])) : new Vector3(0f, 0.4f, -2.0f);
            Vector3 feetW = tr.TransformPoint(feetLocal);
            if (feetLocal.y <= 0.01f || a.Length < 6)
            {
                var top = feetW + Vector3.up * 3f;
                foreach (var h in UnityEngine.Physics.RaycastAll(top, Vector3.down, 12f, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (h.collider == null) continue;
                    if (h.collider.transform == tr || h.collider.transform.IsChildOf(tr)) continue;
                    feetW = h.point + Vector3.up * 0.05f; break;
                }
            }
            pl.Teleport(feetW);
            LookAt(pl, tr.TransformPoint(targetLocal));
            return "view from " + V(feetLocal) + " at " + V(targetLocal);
        }

        /// Test hook: tilts/lifts the nearest car trailer to test the ramp ground stop on a pitched trailer / uneven
        /// ground. "pitchDeg,rollDeg,liftM" (pitch + = nose down, rear/hinge up), "off" restores physics.
        public static string Pose(string spec)
        {
            var t = CarTrailerNearest(); if (t == null) return "no car trailer";
            var rb = t.GetComponent<Rigidbody>(); if (rb == null) return "no body";
            if (spec == "off")
            {
                rb.isKinematic = false; rb.WakeUp();
                return "pose physics on";
            }
            var a = spec.Split(',');
            float pitch = a.Length > 0 ? P(a[0]) : 0f;
            float roll = a.Length > 1 ? P(a[1]) : 0f;
            float lift = a.Length > 2 ? P(a[2]) : 0f;
            var tr = t.transform;
            rb.isKinematic = true;
            Quaternion q = Quaternion.AngleAxis(pitch, tr.right) * Quaternion.AngleAxis(roll, tr.forward) * tr.rotation;
            Vector3 pos = tr.position + Vector3.up * lift;
            rb.position = pos; rb.rotation = q;
            tr.position = pos; tr.rotation = q;
            rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero;
            UnityEngine.Physics.SyncTransforms();
            foreach (var gs in t.GetComponentsInChildren<RampGroundStop>(true)) gs.RefreshNow();
            return "pose pitch " + F(pitch) + " roll " + F(roll) + " lift " + F(lift) + " at " + V(tr.position);
        }
    }

    internal static class ProbeDriver
    {
        public static bool On;
        public static float Throttle, Steer, Brake, Handbrake;
        public static string Status() => "driver " + (On ? "on" : "off") + " throttle " + Throttle.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " steer " + Steer.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " brake " + Brake.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
        internal static void Apply(inputscript input)
        {
            if (!On) return;
            var pl = mainscript.s != null ? mainscript.s.player : null;
            var car = pl != null ? pl.Car : null;
            if (pl == null || car == null || !car.isPlayerDriving || !pl.Bsitting || input == null) { On = false; return; }
            // a loaded car is placed with its handbrake set; let the test driver release it like a player
            if (Handbrake > 0.5f) { car.BhandBrake = true; car.handbrake = 1f; }
            else { car.BhandBrake = false; car.handbrake = 0f; }
            input.throttle = Throttle; input.steer = Steer; input.brake = Brake; input.handbrake = Handbrake; input.clutch = 0f;
            input.recenter = true;
        }
    }

    [HarmonyPatch(typeof(inputscript), "Update")]
    internal static class ProbeDrivePatch
    {
        private static void Postfix(inputscript __instance) { try { ProbeDriver.Apply(__instance); } catch { } }
    }
}
