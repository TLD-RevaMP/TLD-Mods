using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace CarTrailer
{
    /// Test hooks (bridge `call CarTrailer.HitchProbe.X`): how the game's trailer coupling is built and what it does under
    /// load. The coupling is a chain: trailer --(attachgripscript.J, on the trailer)--> drawbar "Grip" (its own body)
    /// --(attachablescript.J, a ConfigurableJoint on the drawbar)--> the tow car at its ball slot.
    public static class HitchProbe
    {
        static readonly CultureInfo C = CultureInfo.InvariantCulture;
        static string F(float v) => v.ToString("F2", C);
        static string V(Vector3 v) => "(" + F(v.x) + " " + F(v.y) + " " + F(v.z) + ")";

        /// The trailer nearest the player (any trailer: the game's own too).
        internal static utanfutoscript Trailer()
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

        static string Joint(Joint j)
        {
            if (j == null) return "none";
            var s = new StringBuilder(j.GetType().Name);
            s.Append(" on ").Append(j.name).Append(" break ").Append(float.IsInfinity(j.breakForce) ? "inf" : F(j.breakForce)).Append("/").Append(float.IsInfinity(j.breakTorque) ? "inf" : F(j.breakTorque))
             .Append(" massScale ").Append(F(j.massScale)).Append("/").Append(F(j.connectedMassScale)).Append(" anchor ").Append(V(j.anchor)).Append(" connAnchor ").Append(V(j.connectedAnchor))
             .Append(" auto ").Append(j.autoConfigureConnectedAnchor).Append(" collide ").Append(j.enableCollision).Append(" preproc ").Append(j.enablePreprocessing)
             .Append(" connected ").Append(j.connectedBody != null ? j.connectedBody.name + " m " + F(j.connectedBody.mass) : "none")
             .Append(" force ").Append(F(j.currentForce.magnitude)).Append(" torque ").Append(F(j.currentTorque.magnitude));
            if (j is ConfigurableJoint cj)
                s.Append(" lin ").Append(cj.xMotion).Append("/").Append(cj.yMotion).Append("/").Append(cj.zMotion).Append(" ang ").Append(cj.angularXMotion).Append("/").Append(cj.angularYMotion).Append("/").Append(cj.angularZMotion)
                 .Append(" proj ").Append(cj.projectionMode).Append(" ").Append(F(cj.projectionDistance)).Append("/").Append(F(cj.projectionAngle))
                 .Append(" linLimit ").Append(F(cj.linearLimit.limit)).Append(" drive ").Append(F(cj.xDrive.positionSpring)).Append("/").Append(F(cj.xDrive.maximumForce))
                 .Append(" lowX ").Append(F(cj.lowAngularXLimit.limit)).Append(" highX ").Append(F(cj.highAngularXLimit.limit)).Append(" Y ").Append(F(cj.angularYLimit.limit)).Append(" Z ").Append(F(cj.angularZLimit.limit));
            else if (j is CharacterJoint ch)
                s.Append(" swing ").Append(F(ch.swing1Limit.limit)).Append("/").Append(F(ch.swing2Limit.limit)).Append(" twist ").Append(F(ch.lowTwistLimit.limit)).Append("..").Append(F(ch.highTwistLimit.limit)).Append(" proj ").Append(ch.enableProjection).Append(" ").Append(F(ch.projectionDistance));
            else if (j is HingeJoint hj)
                s.Append(" axis ").Append(V(hj.axis)).Append(" limits ").Append(hj.useLimits).Append(" ").Append(F(hj.limits.min)).Append("..").Append(F(hj.limits.max));
            else if (j is SpringJoint sj)
                s.Append(" spring ").Append(F(sj.spring)).Append(" damper ").Append(F(sj.damper)).Append(" min/max ").Append(F(sj.minDistance)).Append("/").Append(F(sj.maxDistance));
            return s.ToString();
        }

        static string Body(Rigidbody rb)
        {
            if (rb == null) return "none";
            return rb.name + " m " + F(rb.mass) + " inertia " + V(rb.inertiaTensor) + " com " + V(rb.centerOfMass) + " solver " + rb.solverIterations + "/" + rb.solverVelocityIterations
                   + " kin " + rb.isKinematic + " interp " + rb.interpolation + " drag " + F(rb.drag) + "/" + F(rb.angularDrag) + " maxDepen " + F(rb.maxDepenetrationVelocity) + " cd " + rb.collisionDetectionMode;
        }

        /// The coupling of the nearest trailer: both joints, the three bodies, the physics settings.
        public static string Info()
        {
            var t = Trailer(); if (t == null) return "no trailer";
            var grip = t.GetComponent<attachgripscript>();
            var s = new StringBuilder();
            s.Append(t.name).Append(" trailer body: ").Append(Body(t.GetComponent<Rigidbody>()));
            s.Append(" | trailer joint (attachgripscript.J): ").Append(Joint(grip != null ? grip.J : null));
            var g = grip != null ? grip.Grip : null;
            s.Append(" | drawbar: ").Append(g != null ? Body(g.GetComponent<Rigidbody>()) : "none");
            var at = g != null ? g.GetComponent<attachablescript>() : null;
            if (at != null)
            {
                s.Append(" attached ").Append(at.attached).Append(" slot ").Append(at.slot != null ? at.slot.name : "-").Append(" parentAtAttach ").Append(at.parentAtAttach);
                s.Append(" | ball joint (attachablescript.J): ").Append(Joint(at.J));
                if (at.point != null) s.Append(" point on ").Append(at.point.root.name);
                if (grip != null && grip.GripPos != null) s.Append(" | gaps: trailer GripPos-drawbar ").Append((grip.GripPos.position - g.transform.position).magnitude.ToString("F3", C))
                    .Append(at.point != null ? " drawbar-ball " + (g.transform.position - at.point.position).magnitude.ToString("F3", C) : "");
                if (at.J != null && at.J.connectedBody != null) s.Append(" | tow car: ").Append(Body(at.J.connectedBody));
            }
            int cols = 0; foreach (var c in (g != null ? g.GetComponentsInChildren<Collider>() : new Collider[0])) cols++;
            s.Append(" | drawbar colliders ").Append(cols);
            s.Append(" | physics: step ").Append(Time.fixedDeltaTime.ToString("F4", C)).Append(" solver ").Append(Physics.defaultSolverIterations).Append("/").Append(Physics.defaultSolverVelocityIterations)
             .Append(" maxAngVel ").Append(F(Physics.defaultMaxAngularSpeed)).Append(" sleep ").Append(F(Physics.sleepThreshold)).Append(" contactOffset ").Append(F(Physics.defaultContactOffset)).Append(" improvedPatch ").Append(Physics.improvedPatchFriction);
            return s.ToString();
        }

        /// The car nearest the trailer that isn't towing it, onto the bed (above the car area's floor, facing as the trailer),
        /// handbrake on (the area locks a car's wheels only with its handbrake on).
        public static string PlaceCar(string dy)
        {
            var t = Trailer(); if (t == null) return "no trailer";
            var grip = t.GetComponent<attachgripscript>();
            var at = grip != null && grip.Grip != null ? grip.Grip.GetComponent<attachablescript>() : null;
            var tow = at != null && at.point != null ? at.point.root : null;
            carscript best = null; float bd = float.MaxValue;
            foreach (var c in Object.FindObjectsOfType<carscript>())
            {
                if (c.transform.root == tow || c.GetComponentInParent<utanfutoscript>() != null) continue;
                float d = (c.transform.position - t.transform.position).sqrMagnitude;
                if (d < bd) { bd = d; best = c; }
            }
            if (best == null) return "no car to load";
            var area = t.transform.Find("CarMount"); var bc = area != null ? area.GetComponent<BoxCollider>() : null;
            Vector3 top = bc != null ? area.TransformPoint(bc.center - new Vector3(0f, bc.size.y * 0.5f, 0f)) : t.transform.TransformPoint(new Vector3(0f, 0.8f, -0.5f));
            top += t.transform.up * float.Parse(string.IsNullOrEmpty(dy) ? "0.6" : dy, C);
            var rb = best.GetComponent<Rigidbody>();
            best.transform.SetPositionAndRotation(top, Quaternion.LookRotation(Vector3.ProjectOnPlane(t.transform.forward, Vector3.up), Vector3.up));
            if (rb != null) { rb.position = best.transform.position; rb.rotation = best.transform.rotation; rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            best.handbrake = 1f;
            Physics.SyncTransforms();
            return "loaded " + best.name + " m " + (rb != null ? F(rb.mass) : "?") + " at " + V(t.transform.InverseTransformPoint(best.transform.position));
        }

        /// The loaded car: where it sits on the trailer, wheels locked or not, its mass, and the new tie-down state
        /// (frozen kinematic, ignore pairs, max physics drift, trailer mass/COM).
        public static string Load()
        {
            var t = Trailer(); if (t == null) return "no trailer";
            var m = t.GetComponentInChildren<mountStuff>(true);
            var rows = new List<string>();
            if (m != null) foreach (var c in m.storedcars) if (c != null)
            {
                var rb = c.GetComponent<Rigidbody>();
                rows.Add(c.name + " locked " + c.whlocked + " hb " + F(c.handbrake) + " kin " + (rb != null && rb.isKinematic) + " interp " + (rb != null ? rb.interpolation.ToString() : "-")
                    + " at " + V(t.transform.InverseTransformPoint(c.transform.position)) + " m " + F(rb != null ? rb.mass : 0f));
            }
            var td = t.GetComponent<CarTieDown>();
            return "stored cars: " + (rows.Count == 0 ? "none" : string.Join("; ", rows)) + (td != null ? " | " + td.Status() + " | " + td.MassStatus() : "");
        }


        /// The player beside the nearest trailer's tow car (its left, 2.5 m out), for sitting in it.
        public static string NearTow()
        {
            var t = Trailer(); if (t == null) return "no trailer";
            var grip = t.GetComponent<attachgripscript>();
            var at = grip != null && grip.Grip != null ? grip.Grip.GetComponent<attachablescript>() : null;
            var car = at != null && at.point != null ? at.point.root : null;
            if (car == null) return "not hitched";
            var pl = mainscript.s.player;
            var at2 = car.position - car.right * 2.5f + Vector3.up * 1.0f;
            if (UnityEngine.Physics.Raycast(at2 + Vector3.up * 3f, Vector3.down, out var hit, 10f, ~0, QueryTriggerInteraction.Ignore)) at2 = hit.point + Vector3.up * 0.1f;
            pl.Teleport(at2);
            return "beside " + car.name;
        }

        /// A bump: an upward speed change (m/s) on the nearest trailer's tow car ("car") or on the trailer ("trailer"), as a
        /// wheel hitting a ridge at speed; "both" does the car now and the trailer a moment later is up to the caller.
        public static string Bump(string spec)
        {
            var t = Trailer(); if (t == null) return "no trailer";
            var a = spec.Split(';'); float dv = float.Parse(a.Length > 1 ? a[1] : "1", C);
            Rigidbody rb;
            if (a[0] == "car")
            {
                var grip = t.GetComponent<attachgripscript>();
                var at = grip != null && grip.Grip != null ? grip.Grip.GetComponent<attachablescript>() : null;
                rb = at != null && at.point != null ? at.point.root.GetComponent<Rigidbody>() : null;
            }
            else rb = t.GetComponent<Rigidbody>();
            if (rb == null) return "no body";
            rb.AddForce(Vector3.up * dv, ForceMode.VelocityChange);
            return "bumped " + rb.name + " " + F(dv);
        }

        /// The nearest trailer's tow car: speed (m/s) and where it is (world), for braking distances.
        public static string Tow()
        {
            var t = Trailer(); if (t == null) return "no trailer";
            var grip = t.GetComponent<attachgripscript>();
            var at = grip != null && grip.Grip != null ? grip.Grip.GetComponent<attachablescript>() : null;
            var rb = at != null && at.point != null ? at.point.root.GetComponent<Rigidbody>() : null;
            if (rb == null) return "not hitched";
            var p = rb.position;
            return F(rb.velocity.magnitude) + " " + F(p.x) + " " + F(p.y) + " " + F(p.z) + " " + F(rb.mass);
        }

        /// The whole rig (tow car, trailer, a car on the trailer) set moving along the tow car's heading at v m/s, as if
        /// driven there: for tests at speeds the tow car can't reach with this load on a short stretch.
        public static string Launch(string v)
        {
            var t = Trailer(); if (t == null) return "no trailer";
            var grip = t.GetComponent<attachgripscript>();
            var at = grip != null && grip.Grip != null ? grip.Grip.GetComponent<attachablescript>() : null;
            var car = at != null && at.point != null ? at.point.root.GetComponent<Rigidbody>() : null;
            if (car == null) return "not hitched";
            var vel = Vector3.ProjectOnPlane(car.transform.forward, Vector3.up).normalized * float.Parse(v, C);
            var bodies = new List<Rigidbody> { car, t.GetComponent<Rigidbody>() };
            var m = t.GetComponentInChildren<mountStuff>(true);
            if (m != null) foreach (var c in m.storedcars) if (c != null && c.GetComponent<Rigidbody>() != null) bodies.Add(c.GetComponent<Rigidbody>());
            if (grip.Grip.GetComponent<Rigidbody>() != null) bodies.Add(grip.Grip.GetComponent<Rigidbody>());
            foreach (var b in bodies) if (!b.isKinematic) { b.velocity = vel; b.angularVelocity = Vector3.zero; }
            foreach (var w in car.GetComponentsInChildren<WheelCollider>()) { }
            return "launched " + bodies.Count + " bodies at " + F(vel.magnitude);
        }

        static attachablescript Drawbar(utanfutoscript t)
        {
            var grip = t != null ? t.GetComponent<attachgripscript>() : null;
            return grip != null && grip.Grip != null ? grip.Grip.GetComponent<attachablescript>() : null;
        }

        /// Unhitching the player's way (fpscontroller's dismount: the ball's slot UnCraft, then the player holds the drawbar).
        public static string PlayerUnhitch()
        {
            var t = Trailer(); var at = Drawbar(t); if (at == null) return "no drawbar";
            if (!at.attached || at.slot == null) return "not hitched to a slot";
            var slot = at.slot; var pl = mainscript.s.player;
            if (!slot.UnCraft()) return "UnCraft refused";
            var p = at.tosave != null ? at.tosave.P : at.GetComponent<pickupable>();
            if (p != null) pl.Pickup(p, at.transform.position);
            return "unhitched from " + slot.name + ", holding " + (pl.pickedUp != null ? pl.pickedUp.name : "nothing") + ", attached " + at.attached + ", J " + (at.J != null);
        }

        /// Hitching the player's way (fpscontroller.MountFunc: drop what is held, the slot crafts it), onto the nearest slot
        /// of the nearest car that takes the drawbar, the drawbar first picked up if the player doesn't hold it.
        public static string PlayerHitch()
        {
            var t = Trailer(); var at = Drawbar(t); if (at == null) return "no drawbar";
            if (at.attached) return "already hitched";
            var pl = mainscript.s.player;
            var p = at.tosave != null ? at.tosave.P : at.GetComponent<pickupable>();
            if (pl.pickedUp != p && p != null) pl.Pickup(p, at.transform.position);
            partslotscript best = null; float bd = 3f;
            foreach (var s in Object.FindObjectsOfType<partslotscript>())
            {
                if (s == null || s.T == null || s.GetComponentInParent<utanfutoscript>() == t) continue;
                bool can = false; try { can = s.CanCraft(at); } catch { }
                float d = (s.T.position - at.transform.position).magnitude;
                if (can && d < bd) { bd = d; best = s; }
            }
            if (best == null) return "no slot within 3 m takes the drawbar";
            pl.Drop();
            best.Craft(at);
            return "hitched to " + best.name + " (" + F(bd) + " m), attached " + at.attached + ", J on " + (at.J != null ? at.J.gameObject.name : "none");
        }

        /// Every car prefab with a slot that takes the nearest trailer's drawbar: "id name slot".
        public static string Receivers()
        {
            var t = Trailer(); var at = Drawbar(t); if (at == null) return "spawn a trailer first";
            var db = itemdatabase.s; var rows = new List<string>();
            for (int i = 0; i < db.items.Length; i++)
            {
                var go = db.items[i]; if (go == null || go.GetComponent<carscript>() == null) continue;
                foreach (var s in go.GetComponentsInChildren<partslotscript>(true))
                {
                    bool can = false; try { can = s.tipus != null && System.Array.Exists(s.tipus, x => at.tipus != null && System.Array.IndexOf(at.tipus, x) >= 0); } catch { }
                    if (can) { rows.Add(i + " " + go.name + " " + s.name); break; }
                }
            }
            return string.Join(" | ", rows);
        }

        /// Removes the nearest trailer, its drawbar and the car it is hitched to (between test rigs).
        public static string Remove()
        {
            var t = Trailer(); if (t == null) return "no trailer";
            var at = Drawbar(t); var car = at != null && at.point != null ? at.point.root.gameObject : null;
            var m = t.GetComponentInChildren<mountStuff>(true); var names = new List<string> { t.name };
            if (m != null) foreach (var c in m.storedcars) if (c != null) { names.Add(c.name); Object.Destroy(c.gameObject); }
            if (car != null) { names.Add(car.name); Object.Destroy(car); }
            Object.Destroy(t.gameObject);
            return "removed " + string.Join(", ", names);
        }

        /// The player stands beside the nearest trailer's coupler (its left, `dist` m out) looking at it: for pictures.
        public static string LookCoupling(string dist)
        {
            var t = Trailer(); if (t == null) return "no trailer";
            var grip = t.GetComponent<attachgripscript>(); if (grip == null || grip.GripPos == null) return "no coupler";
            var pl = mainscript.s.player; var c = grip.GripPos.position;
            var side = Vector3.ProjectOnPlane(-t.transform.right, Vector3.up).normalized; var back = Vector3.ProjectOnPlane(-t.transform.forward, Vector3.up).normalized;
            var at = c + side * float.Parse(string.IsNullOrEmpty(dist) ? "1.6" : dist, C) + back * 0.6f + Vector3.up * 3f;
            if (UnityEngine.Physics.Raycast(at, Vector3.down, out var hit, 10f, ~0, QueryTriggerInteraction.Ignore)) at = hit.point + Vector3.up * 0.05f;
            pl.Teleport(at);
            var d = c - pl.Cam.transform.position; var flat = new Vector3(d.x, 0f, d.z);
            if (flat.sqrMagnitude > 1e-4f) pl.BodyRot.rotation = Quaternion.LookRotation(flat);
            pl.FyRot = -Mathf.Atan2(d.y - 0.3f, flat.magnitude) * Mathf.Rad2Deg;
            if (!mainscript.IsVR()) pl.Th.localEulerAngles = new Vector3(pl.FyRot, 0f, 0f);
            return "looking at the coupler of " + t.name;
        }

        /// Hitches the nearest trailer (any, the game's too) to the nearest car, as RevaMP's `mount hitch` does outside a
        /// session: the trailer moved so its drawbar meets the car's ball, the drawbar's part script attached to that slot.
        public static string HitchAny()
        {
            var t = Trailer(); if (t == null) return "no trailer";
            var tr = t.GetComponent<tosaveitemscript>(); var grip = tr != null ? tr.attachable : null;
            if (grip == null) return "the trailer has no grip";
            if (grip.attached) return "already hitched";
            carscript car = null; float bd = float.MaxValue;
            foreach (var c in Object.FindObjectsOfType<carscript>())
            {
                float d = (c.transform.position - t.transform.position).sqrMagnitude;
                if (d < bd && c.GetComponentInParent<utanfutoscript>() == null && c.transform.root != t.transform.root) { bd = d; car = c; }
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
                return "hitched " + t.name + " to " + car.name + " at " + s.name;
            }
            return "no slot of " + car.name + " takes the drawbar";
        }

        /// Sets the solver iterations (position and velocity) of the nearest trailer, its tow car and a car on its bed: for
        /// measuring what more iterations cost.
        public static string Iter(string n)
        {
            var t = Trailer(); if (t == null) return "no trailer";
            int k = int.Parse(n, C);
            var at = Drawbar(t); var car = at != null && at.point != null ? at.point.root.GetComponent<Rigidbody>() : null;
            var bodies = new List<Rigidbody> { t.GetComponent<Rigidbody>() };
            if (car != null) bodies.Add(car);
            var m = t.GetComponentInChildren<mountStuff>(true);
            if (m != null) foreach (var c in m.storedcars) if (c != null && c.GetComponent<Rigidbody>() != null) bodies.Add(c.GetComponent<Rigidbody>());
            foreach (var b in bodies) { b.solverIterations = k; b.solverVelocityIterations = k; }
            return "iterations " + k + " on " + bodies.Count + " bodies";
        }
        // ---- the log: every physics step on the nearest trailer
        public static string Start() { var t = Trailer(); if (t == null) return "no trailer"; var l = t.GetComponent<HitchLog>() ?? t.gameObject.AddComponent<HitchLog>(); l.Reset(); return "logging " + t.name; }
        public static string Stats() { var t = Trailer(); var l = t != null ? t.GetComponent<HitchLog>() : null; return l != null ? l.Report() : "not logging"; }
    }

    /// Per physics step: both joints' force and torque, how far the drawbar is from where the trailer holds it and from the
    /// ball, the bodies' speeds; the steps just before the coupling let go (a joint broke or vanished, or the drawbar
    /// detached), and the maxima.
    internal class HitchLog : MonoBehaviour
    {
        struct Row { public float t, fT, tT, fB, tB, gapT, gapB, v, ang; public string ev; }
        readonly Queue<Row> _recent = new Queue<Row>();
        readonly List<string> _events = new List<string>();
        Row _max; int _steps; bool _wasAttached, _hadT, _hadB;
        attachgripscript _grip;

        public void Reset() { _recent.Clear(); _events.Clear(); _max = default; _steps = 0; _grip = GetComponent<attachgripscript>(); _wasAttached = Attached(out _, out _); _hadT = _grip != null && _grip.J != null; _hadB = Ball() != null; }

        attachablescript Att() => _grip != null && _grip.Grip != null ? _grip.Grip.GetComponent<attachablescript>() : null;
        Joint Ball() { var a = Att(); return a != null ? a.J : null; }
        bool Attached(out float gapT, out float gapB)
        {
            gapT = gapB = 0f; var a = Att();
            // physics poses (a driven car's transform is interpolated and lags its body): gapT = the trailer's coupler to the
            // car's ball, gapB = the drawbar body to the ball
            if (a != null && a.point != null && _grip != null && _grip.GripPos != null)
            {
                var trb = GetComponent<Rigidbody>(); var crb = a.point.root.GetComponent<Rigidbody>();
                if (trb != null && crb != null)
                {
                    Vector3 ball = crb.position + crb.rotation * crb.transform.InverseTransformPoint(a.point.position);
                    Vector3 coupler = trb.position + trb.rotation * transform.InverseTransformPoint(_grip.GripPos.position);
                    gapT = (coupler - ball).magnitude;
                    var grb = _grip.Grip != null ? _grip.Grip.GetComponent<Rigidbody>() : null;
                    if (grb != null) gapB = (grb.position - ball).magnitude;
                }
            }
            return a != null && a.attached;
        }

        void FixedUpdate()
        {
            if (_grip == null) _grip = GetComponent<attachgripscript>();
            var jt = _grip != null ? _grip.J : null; var jb = Ball();
            bool att = Attached(out float gT, out float gB);
            var rb = GetComponent<Rigidbody>();
            var r = new Row { t = Time.time, fT = jt != null ? jt.currentForce.magnitude : -1f, tT = jt != null ? jt.currentTorque.magnitude : -1f,
                              fB = jb != null ? jb.currentForce.magnitude : -1f, tB = jb != null ? jb.currentTorque.magnitude : -1f, gapT = gT, gapB = gB,
                              v = rb != null ? rb.velocity.magnitude : 0f, ang = rb != null ? rb.angularVelocity.magnitude : 0f };
            string ev = null;
            if (_hadT && jt == null) ev = "trailer joint gone";
            else if (_hadB && jb == null) ev = "ball joint gone";
            else if (_wasAttached && !att) ev = "drawbar detached";
            if (ev != null) { r.ev = ev; Event(ev, r); }
            _hadT = jt != null; _hadB = jb != null; _wasAttached = att;
            _recent.Enqueue(r); while (_recent.Count > 25) _recent.Dequeue();
            _steps++;
            if (r.fT > _max.fT) _max.fT = r.fT; if (r.tT > _max.tT) _max.tT = r.tT; if (r.fB > _max.fB) _max.fB = r.fB; if (r.tB > _max.tB) _max.tB = r.tB;
            if (_steps > 50 && gT > _max.gapT) _max.gapT = gT; if (_steps > 50 && gB > _max.gapB) _max.gapB = gB; if (r.v > _max.v) _max.v = r.v;
        }

        void OnJointBreak(float force) => Event("joint on the trailer broke at " + force.ToString("F0", CultureInfo.InvariantCulture), default);

        void Event(string what, Row now)
        {
            var s = new StringBuilder(what + " at t " + Time.time.ToString("F2", CultureInfo.InvariantCulture) + "; last steps (t fTrailerJ tTrailerJ fBallJ tBallJ gapCouplerBall gapDrawbarBall v):");
            foreach (var r in _recent) s.Append(" [").Append(R(r)).Append("]");
            _events.Add(s.ToString());
        }

        static string R(Row r) => string.Format(CultureInfo.InvariantCulture, "{0:F2} {1:F0} {2:F0} {3:F0} {4:F0} {5:F3} {6:F3} {7:F1}", r.t, r.fT, r.tT, r.fB, r.tB, r.gapT, r.gapB, r.v);

        public string Report()
        {
            bool att = Attached(out float gT, out float gB);
            return "steps " + _steps + " attached " + att + " gaps now " + gT.ToString("F3", CultureInfo.InvariantCulture) + "/" + gB.ToString("F3", CultureInfo.InvariantCulture)
                   + " | max: trailerJ force " + _max.fT.ToString("F0", CultureInfo.InvariantCulture) + " torque " + _max.tT.ToString("F0", CultureInfo.InvariantCulture)
                   + ", ballJ force " + _max.fB.ToString("F0", CultureInfo.InvariantCulture) + " torque " + _max.tB.ToString("F0", CultureInfo.InvariantCulture)
                   + ", gap coupler-ball " + _max.gapT.ToString("F3", CultureInfo.InvariantCulture) + " drawbar-ball " + _max.gapB.ToString("F3", CultureInfo.InvariantCulture) + ", speed " + _max.v.ToString("F1", CultureInfo.InvariantCulture)
                   + " | events " + _events.Count + (_events.Count > 0 ? ": " + string.Join(" || ", _events) : "");
        }
    }
}
