using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace CarTrailer
{
    /// A car parked on the bed becomes a rigid block of the trailer instead of a separate body that can phase into
    /// the deck and throw the rig (the 2026-12-21 playtest of 0.2.0). The game's storage area lists the car
    /// (mountStuff.storedcars) and its wheel lock is only a wheel swap with a 2 s timeout; here, after the car has sat
    /// in the bed area for ~1 s (two scans), is slower than 0.3 m/s relative to the trailer and nobody is driving it:
    ///  - the car's Rigidbody is made kinematic (interpolation off) and placed on its recorded pose on the trailer
    ///    every physics step (Rigidbody pose) and every LateUpdate (the drawn pose, so it stays glued to the bed even
    ///    when RevaMP's ball hitch snaps the trailer back);
    ///  - its wheel colliders (and the game lock's wheel boxes) are disabled, its own game wheel lock let go;
    ///  - collisions between every car collider and every trailer collider are ignored (pairs remembered);
    ///  - the car's mass joins the trailer through the mass script and the trailer's centre of mass moves to the
    ///    combined one (restored on release).
    /// It releases when someone gets in a driver seat (seatscript.GetIn, and a poll as fallback), the car leaves the
    /// bed, is picked up or destroyed, the trailer is destroyed/unloaded/frozen far away, and before a save (the
    /// loaded car is then saved as itself, and freezes again after the save). On release the collision pairs, wheel
    /// colliders, mass and centre of mass are put back; the car is lifted 2 cm (or the computed penetration depth) if
    /// it is still on the bed, and given the trailer's point velocity at its centre of mass.
    ///
    /// Multiplayer: only the machine simulating the trailer and the car (neither is a RevaMP proxy) freezes it. A
    /// Harmony prefix on RevaMP's Entities.SetProxy lets a car go before it becomes a copy, so RevaMP sees a dynamic
    /// body it can make kinematic and hand back later; if the session check cannot find RevaMP's state the car is
    /// left alone. Two-player behaviour has NOT been tested (see README).
    public class CarTieDown : MonoBehaviour
    {
        public static bool Enabled = true;
        public static float ScanInterval = 0.5f, FreezeDelay = TieDownMath.DefaultFreezeDelay, MaxRelSpeed = TieDownMath.DefaultMaxRelSpeed;
        public static float LiftOnRelease = 0.02f, AreaMargin = 0.25f, AreaYMargin = 0.45f, FrozenLeaveDrift = 1.5f;
        public static long FrozenEver, ReleasedEver, ProxyReleases, SaveRefroze;
        public static int FrozenNow, IgnoredPairsNow;
        internal static readonly List<CarTieDown> Active = new List<CarTieDown>();

        internal mountStuff Mount;
        private utanfutoscript _trailer;
        private Rigidbody _trailerRb;
        private massScript _mass;
        private bool _init;
        private float _lastScan;
        internal int LastOverlap, LastFound;
        internal string LastScanWhy = "";

        private sealed class WheelState { public Collider C; public bool Enabled; }
        private sealed class BodyState { public Rigidbody B; public bool WasKinematic; public RigidbodyInterpolation Interp; }
        private struct PairState { public Collider A, B; public bool WasIgnored; }

        private sealed class FrozenCar
        {
            public carscript Car;
            public Rigidbody Rb;
            public Vector3 LocalPos;
            public Quaternion LocalRot;
            public RigidbodyInterpolation Interp;
            public float Mass;
            public Vector3 LocalCom;
            public readonly List<WheelState> Wheels = new List<WheelState>();
            public readonly List<WheelState> Boxes = new List<WheelState>();
            public readonly List<BodyState> Bodies = new List<BodyState>();
            public readonly List<PairState> Pairs = new List<PairState>();
            public float MaxDrift, MaxRenderError, LastRenderError, MaxAngleError;
        }

        private readonly List<FrozenCar> _frozen = new List<FrozenCar>();
        private readonly Dictionary<carscript, float> _candidateSince = new Dictionary<carscript, float>();
        private readonly List<carscript> _saveCars = new List<carscript>();
        private readonly List<carscript> _ignored = new List<carscript>();
        private bool _saveReleased;

        // trailer mass/COM bases while one or more cars are frozen
        private float _baseOwnMass, _baseTrailerMass, _addedMass;
        private Vector3 _baseCom, _combinedCom;
        private bool _hasMassBase;

        // a car we left kinematic when RevaMP turned it into a proxy before our prefix saw it: make it dynamic again
        // when it becomes ours (single-player doesn't use this)
        private static readonly Dictionary<carscript, RigidbodyInterpolation> PendingDynamic = new Dictionary<carscript, RigidbodyInterpolation>();

        private void OnEnable()
        {
            if (!Active.Contains(this)) Active.Add(this);
        }

        private void Start() { Init(); }

        private void Init()
        {
            if (_init) return;
            _init = true;
            _trailer = GetComponent<utanfutoscript>();
            _trailerRb = GetComponent<Rigidbody>();
            _mass = GetComponent<massScript>();
            if (Mount == null)
            {
                foreach (var m in GetComponentsInChildren<mountStuff>(true))
                    if (Mount == null || (m.name == "CarMount" && Mount.name != "CarMount")) Mount = m;
            }
            StartCoroutine(AfterPhysics());
        }

        private void OnDisable()
        {
            Active.Remove(this);
            if (_frozen.Count > 0) ReleaseAll(restoreDynamic: true, lift: false, velocity: false, clearStored: true);
            for (int i = 0; i < _ignored.Count; i++) RemoveIgnore(Mount, _ignored[i]);
            _ignored.Clear();
            _candidateSince.Clear();
        }

        private void OnDestroy()
        {
            Active.Remove(this);
            if (_frozen.Count > 0) ReleaseAll(restoreDynamic: true, lift: false, velocity: false, clearStored: true);
            for (int i = 0; i < _ignored.Count; i++) RemoveIgnore(Mount, _ignored[i]);
            _ignored.Clear();
        }

        private bool InSession => RevampLink.InSession;

        private bool CanSimulate(Component c)
        {
            if (!InSession) return true;
            if (!RevampLink.SetProxyPatched) return false;   // never risk fighting a copy we cannot release cleanly
            return !RevampLink.IsProxy(transform) && (c == null || !RevampLink.IsProxy(c));
        }

        private void Update()
        {
            Init();
            RevampLink.TryPatch(Plugin.Harmony);
            if (!Enabled)
            {
                if (_frozen.Count > 0) ReleaseAll(true, false, true, true);
                if (_ignored.Count > 0)
                {
                    for (int i = 0; i < _ignored.Count; i++) RemoveIgnore(Mount, _ignored[i]);
                    _ignored.Clear();
                }
                return;
            }
            if (RevampLink.InSession) RevampLink.TryPatch(Plugin.Harmony);
            FlushPendingDynamic();

            if (_frozen.Count > 0)
            {
                // release what must go (driver in, proxy/trailer lost, gone)
                for (int i = _frozen.Count - 1; i >= 0; i--)
                {
                    var f = _frozen[i];
                    if (f.Car == null || f.Rb == null) { ForgetCar(f); continue; }
                    if (Driven(f.Car)) { ReleaseCar(f, true, true, true, true); continue; }
                    if (AnchorDrift(f) > FrozenLeaveDrift || Picked(f.Car)) { ReleaseCar(f, true, false, true, true); continue; }
                    if (InSession && (!CanSimulate(f.Car) || RevampLink.IsProxy(f.Car)))
                    {
                        bool proxyCar = RevampLink.IsProxy(f.Car);
                        if (proxyCar) ProxyReleases++;
                        ReleaseCar(f, restoreDynamic: !proxyCar, lift: false, velocity: !proxyCar, clearStored: true);
                        if (proxyCar && f.Car != null) PendingDynamic[f.Car] = f.Interp;
                        continue;
                    }
                    if (_trailer == null || _trailerRb == null || _trailerRb.isKinematic)
                    {
                        bool proxyTrailer = InSession && RevampLink.IsProxy(transform);
                        ReleaseCar(f, restoreDynamic: !proxyTrailer, lift: false, velocity: !proxyTrailer, clearStored: true);
                        if (proxyTrailer && f.Car != null) PendingDynamic[f.Car] = f.Interp;
                        continue;
                    }
                }
            }

            if (Time.time - _lastScan < ScanInterval) return;
            _lastScan = Time.time;
            Scan();
        }

        private void FixedUpdate()
        {
            if (!Enabled || _frozen.Count == 0 || _trailerRb == null) return;
            for (int i = 0; i < _frozen.Count; i++) if (_frozen[i] != null && _frozen[i].Rb != null) EnsureFrozen(_frozen[i]);
            UpdateMassCom();
        }

        // after each physics step: the physics pose of every frozen car follows the trailer's physics pose
        private IEnumerator AfterPhysics()
        {
            var wait = new WaitForFixedUpdate();
            while (true)
            {
                yield return wait;
                if (!Enabled || _frozen.Count == 0 || _trailerRb == null) continue;
                if (!_trailerRb.isKinematic)
                {
                    UpdateMassCom();
                    for (int i = _frozen.Count - 1; i >= 0; i--)
                    {
                        if (i >= _frozen.Count) continue;
                        var f = _frozen[i];
                        if (f.Car == null || f.Rb == null) { ForgetCar(f); continue; }
                        EnsureFrozen(f);
                        SyncCar(f, _trailerRb.position, _trailerRb.rotation, true);
                    }
                }
            }
        }

        // the drawn frame: the car sits at the trailer's drawn pose + its recorded offset
        private void LateUpdate()
        {
            if (!Enabled || _frozen.Count == 0 || _trailerRb == null) return;
            for (int i = _frozen.Count - 1; i >= 0; i--)
            {
                if (i >= _frozen.Count) continue;
                var f = _frozen[i];
                if (f.Car == null || f.Rb == null) continue;
                SyncCar(f, _trailerRb.transform.position, _trailerRb.transform.rotation, false);
            }
        }

        private void EnsureFrozen(FrozenCar f)
        {
            if (f == null || f.Rb == null) return;
            // the game's item streaming unfreezes every item near a player once a second (tosaveitemscript.DistUnFreezeRB);
            // a prefix blocks that, and this puts it back if anything else did
            if (!f.Rb.isKinematic)
            {
                f.Rb.velocity = Vector3.zero; f.Rb.angularVelocity = Vector3.zero;
                f.Rb.isKinematic = true;
            }
            if (f.Rb.interpolation != RigidbodyInterpolation.None) f.Rb.interpolation = RigidbodyInterpolation.None;
        }

        private void SyncCar(FrozenCar f, Vector3 trPos, Quaternion trRot, bool physics)
        {
            Vector3 p = trPos + trRot * f.LocalPos;
            Quaternion r = trRot * f.LocalRot;
            if (physics)
            {
                EnsureFrozen(f);
                float drift = Vector3.Distance(f.Rb.position, p);
                if (drift > f.MaxDrift) f.MaxDrift = drift;
                f.Rb.position = p; f.Rb.rotation = r;
                f.Rb.MovePosition(p); f.Rb.MoveRotation(r);
            }
            else
            {
                f.Rb.position = p; f.Rb.rotation = r;   // next physics step starts where it was drawn
            }
            f.Rb.transform.SetPositionAndRotation(p, r);
            if (!physics)
            {
                // what the frame draws: the car's transform after this LateUpdate is at the trailer's drawn pose + offset
                float err = Vector3.Distance(f.Rb.transform.position, transform.TransformPoint(f.LocalPos));
                float aerr = Quaternion.Angle(f.Rb.transform.rotation, transform.rotation * f.LocalRot);
                f.LastRenderError = err;
                if (err > f.MaxRenderError) f.MaxRenderError = err;
                if (aerr > f.MaxAngleError) f.MaxAngleError = aerr;
            }
        }

        private void Scan()
        {
            LastOverlap = 0; LastFound = 0; LastScanWhy = "";
            if (Mount == null || _trailer == null || _trailerRb == null) { LastScanWhy = "no mount/trailer"; return; }
            if (RevampLink.InSession && !RevampLink.SetProxyPatched) { LastScanWhy = "no proxy hook"; return; }
            if (!CanSimulate(transform)) { LastScanWhy = "proxy"; return; }
            if (_trailerRb.isKinematic) { LastScanWhy = "trailer kinematic"; return; }   // far-frozen / a RevaMP copy: the game or RevaMP moves it

            var found = new List<carscript>();
            var seen = new HashSet<carscript>();

            // the game's own overlap test over the storage box (mountStuff.Scan)
            var col = Mount.col;
            if (col != null && mainscript.s != null)
            {
                var parent = col.transform.parent != null ? col.transform.parent : col.transform;
                Vector3 center = parent.position + parent.TransformDirection(col.transform.localPosition + col.center);
                Vector3 half = Vector3.Scale(col.size, col.transform.localScale) * 0.5f;
                var hits = Physics.OverlapBox(center, half, col.transform.rotation, mainscript.s.mountLayerMask);
                LastOverlap = hits.Length;
                foreach (var h in hits)
                {
                    if (h == null) continue;
                    var car = h.GetComponentInParent<carscript>();
                    AddFound(car, found, seen);
                }
            }
            // keep the game's storedcars list as a source too (a sleeping car, a lock that has already listed it)
            if (Mount.storedcars != null)
                foreach (var c in Mount.storedcars) AddFound(c, found, seen);

            // remove stale storedcars: gone or out of the bed area (the game only clears destroyed ones)
            if (Mount.storedcars != null)
                for (int i = Mount.storedcars.Count - 1; i >= 0; i--)
                {
                    var c = Mount.storedcars[i];
                    if (c == null || !IsFrozen(c) && !InArea(c)) Mount.storedcars.RemoveAt(i);
                }

            LastFound = found.Count;
            // drop our lock-ignore once an unlocked car has left the bed area (a frozen one is removed on release)
            for (int i = _ignored.Count - 1; i >= 0; i--)
            {
                var ic = _ignored[i];
                if (ic == null || !IsFrozen(ic) && !InArea(ic)) { RemoveIgnore(Mount, ic); _ignored.RemoveAt(i); }
            }
            float now = Time.time;
            foreach (var car in found)
            {
                if (IsFrozen(car)) continue;
                if (car == null || car.transform.root == transform.root || car.transform.IsChildOf(transform)) continue;
                if (!InArea(car)) { _candidateSince.Remove(car); continue; }
                if (Driven(car)) { _candidateSince.Remove(car); continue; }
                var rb = car.GetComponent<Rigidbody>();
                if (rb == null || rb.isKinematic) { _candidateSince.Remove(car); continue; }
                if (InSession && (RevampLink.IsProxy(car) || !CanSimulate(car))) { _candidateSince.Remove(car); continue; }
                if (PendingDynamic.ContainsKey(car)) { _candidateSince.Remove(car); continue; }

                float relSpeed = RelativeSpeed(car, rb);
                if (!TieDownMath.CanFreeze(relSpeed, false, 0f, 0f, MaxRelSpeed)) { _candidateSince.Remove(car); continue; }
                if (!_candidateSince.TryGetValue(car, out float since)) { _candidateSince[car] = now; since = now; }
                // it qualifies for the first scan: list it in the area now (RevaMP and the game read this)
                if (Mount.storedcars != null && !Mount.storedcars.Contains(car)) Mount.storedcars.Add(car);
                if (!TieDownMath.CanFreeze(relSpeed, false, now - since, FreezeDelay, MaxRelSpeed)) continue;
                _candidateSince.Remove(car);
                Freeze(car, rb);
            }
            // drop candidates that disappeared
            if (_candidateSince.Count > 0)
            {
                var gone = new List<carscript>();
                foreach (var kv in _candidateSince)
                    if (kv.Key == null || !found.Contains(kv.Key) || IsFrozen(kv.Key)) gone.Add(kv.Key);
                foreach (var c in gone) _candidateSince.Remove(c);
            }
        }

        private void AddFound(carscript car, List<carscript> found, HashSet<carscript> seen)
        {
            if (car == null || !seen.Add(car)) return;
            if (car.transform.root == transform.root || car.transform.IsChildOf(transform)) return;
            found.Add(car);
        }

        private bool IsFrozen(carscript car)
        {
            if (car == null) return false;
            for (int i = 0; i < _frozen.Count; i++) if (_frozen[i].Car == car) return true;
            return false;
        }

        private bool InArea(carscript car)
        {
            if (car == null || Mount == null || Mount.col == null) return false;
            var col = Mount.col;
            var parent = col.transform.parent != null ? col.transform.parent : col.transform;
            Vector3 center = parent.position + parent.TransformDirection(col.transform.localPosition + col.center);
            Vector3 half = Vector3.Scale(col.size, col.transform.localScale) * 0.5f;
            var rb = car.GetComponent<Rigidbody>();
            Vector3 pos = rb != null ? rb.position : car.transform.position;
            Vector3 local = Quaternion.Inverse(col.transform.rotation) * (pos - center);
            return TieDownMath.InBox(local.x, local.y, local.z, half.x, half.y, half.z, 0f)
                   || (Mathf.Abs(local.x) <= half.x + AreaMargin && Mathf.Abs(local.y) <= half.y + AreaYMargin && Mathf.Abs(local.z) <= half.z + AreaMargin);
        }

        // how far the car's body has been moved from the trailer pose it was frozen at (someone picked/teleported it
        // out; a car still on the bed keeps its recorded local pose, within the frame's interpolation)
        private float AnchorDrift(FrozenCar f)
        {
            if (f == null || f.Rb == null) return float.MaxValue;
            return Vector3.Distance(transform.InverseTransformPoint(f.Rb.position), f.LocalPos);
        }

        private bool Picked(carscript car)
        {
            if (car == null) return false;
            try
            {
                var p = car.GetComponentInChildren<pickupable>();
                if (p != null && p.pickedUp) return true;
                var pl = mainscript.s != null ? mainscript.s.player : null;
                if (pl != null && pl.pickedUp != null && pl.pickedUp.tosave != null && pl.pickedUp.tosave.car == car) return true;
            }
            catch { }
            return false;
        }

        private bool Driven(carscript car)
        {
            if (car == null) return false;
            if (car.driving || car.isPlayerDriving || car.driving2 || car.isPlayerDriving2) return true;
            foreach (var s in car.GetComponentsInChildren<seatscript>(true))
                if (s != null && s.inUse && (s.driverSeat0 || s.driverSeat1)) return true;
            var pl = mainscript.s != null ? mainscript.s.player : null;
            if (pl != null && pl.Bsitting && pl.seat != null && (pl.seat.driverSeat0 || pl.seat.driverSeat1))
            {
                var pc = pl.seat.Car != null ? pl.seat.Car : pl.seat.GetComponentInParent<carscript>();
                if (pc == car) return true;
            }
            return false;
        }

        private float RelativeSpeed(carscript car, Rigidbody rb)
        {
            if (_trailerRb == null || rb == null) return 0f;
            Vector3 com = rb.worldCenterOfMass;
            Vector3 a = rb.GetPointVelocity(com);
            Vector3 b = _trailerRb.GetPointVelocity(com);
            return (a - b).magnitude;
        }

        private void Freeze(carscript car, Rigidbody rb)
        {
            if (car == null || rb == null || _trailerRb == null) return;
            if (IsFrozen(car)) return;

            var f = new FrozenCar { Car = car, Rb = rb };
            f.LocalPos = Quaternion.Inverse(_trailerRb.rotation) * (rb.position - _trailerRb.position);
            f.LocalRot = Quaternion.Inverse(_trailerRb.rotation) * rb.rotation;
            f.Interp = rb.interpolation;
            f.Mass = Mathf.Max(0f, rb.mass);
            f.LocalCom = _trailerRb.transform.InverseTransformPoint(rb.worldCenterOfMass);

            if (!_hasMassBase)
            {
                _baseCom = _trailerRb.centerOfMass;
                _baseTrailerMass = _mass != null ? _mass.Mass() : _trailerRb.mass;
                _baseOwnMass = _mass != null ? _mass.OwnMass() : 0f;
                _addedMass = 0f;
                _combinedCom = _baseCom;
                _hasMassBase = true;
            }

            // let the game's wheel lock go (it needs the handbrake and times out), then switch all wheel colliders off
            try { car.Lock(false); } catch { }
            foreach (var w in car.GetComponentsInChildren<WheelCollider>(true))
            {
                if (w == null) continue;
                f.Wheels.Add(new WheelState { C = w, Enabled = w.enabled });
                w.enabled = false;
            }
            if (car.whColliders != null)
                foreach (var bc in car.whColliders)
                {
                    if (bc == null) continue;
                    f.Boxes.Add(new WheelState { C = bc, Enabled = bc.enabled });
                    bc.enabled = false;
                }
            // any child body of the car (a separately jointed part) goes kinematic with it
            foreach (var b in car.GetComponentsInChildren<Rigidbody>(true))
            {
                if (b == null || b == rb) continue;
                f.Bodies.Add(new BodyState { B = b, WasKinematic = b.isKinematic, Interp = b.interpolation });
                b.velocity = Vector3.zero; b.angularVelocity = Vector3.zero;
                b.isKinematic = true; b.interpolation = RigidbodyInterpolation.None;
            }
            // a RevaMP FixedJoint tie-down on the car to the trailer is replaced by this freeze
            foreach (var j in car.GetComponentsInChildren<FixedJoint>(true))
                if (j != null && (j.connectedBody == _trailerRb || (j.connectedBody != null && j.connectedBody.transform.IsChildOf(transform))))
                    Destroy(j);

            // ignore every pair of car collider x trailer collider, remembering which were ignored already
            var carCols = car.GetComponentsInChildren<Collider>(true);
            var trCols = transform.GetComponentsInChildren<Collider>(true);
            foreach (var cc in carCols)
            {
                if (cc == null || cc.isTrigger || cc is WheelCollider) continue;
                foreach (var tc in trCols)
                {
                    if (tc == null || tc.isTrigger || tc is WheelCollider || tc == cc) continue;
                    bool was = false;
                    try { was = Physics.GetIgnoreCollision(cc, tc); } catch { }
                    if (!was) { try { Physics.IgnoreCollision(cc, tc, true); } catch { } }
                    f.Pairs.Add(new PairState { A = cc, B = tc, WasIgnored = was });
                }
            }

            rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero;
            rb.isKinematic = true;
            rb.interpolation = RigidbodyInterpolation.None;

            if (Mount != null)
            {
                if (Mount.storedcars != null && !Mount.storedcars.Contains(car)) Mount.storedcars.Add(car);
                AddIgnore(Mount, car);
                if (!_ignored.Contains(car)) _ignored.Add(car);
            }

            _frozen.Add(f);
            _addedMass += f.Mass;
            ApplyMassCom();
            FrozenEver++;
            FrozenNow = TotalFrozen();
            Plugin.Log.LogInfo($"car trailer: froze {car.name} on {name}: {f.Mass:F0} kg at offset ({f.LocalPos.x:F2} {f.LocalPos.y:F2} {f.LocalPos.z:F2})");
        }

        private void ForgetCar(FrozenCar f)
        {
            RestorePairs(f);
            if (Mount != null && f.Car != null)
            {
                RemoveIgnore(Mount, f.Car);
                _ignored.Remove(f.Car);
                if (Mount.storedcars != null) Mount.storedcars.Remove(f.Car);
            }
            _frozen.Remove(f);
            _addedMass = Mathf.Max(0f, _addedMass - f.Mass);
            RestoreMassComIfDone();
            FrozenNow = TotalFrozen();
        }

        private void ReleaseCar(FrozenCar f, bool restoreDynamic, bool lift, bool velocity, bool clearStored)
        {
            if (f == null) return;
            bool stillInArea = f.Car != null && InArea(f.Car);
            Vector3 pointVel = Vector3.zero, angVel = Vector3.zero;
            if (_trailerRb != null && f.Rb != null)
            {
                pointVel = _trailerRb.GetPointVelocity(f.Rb.worldCenterOfMass);
                angVel = _trailerRb.angularVelocity;
            }
            if (restoreDynamic && lift && f.Rb != null && stillInArea)
            {
                float liftBy = LiftOnRelease;
                foreach (var p in f.Pairs)
                {
                    if (p.A == null || p.B == null) continue;
                    bool aConvex = p.A is BoxCollider || p.A is SphereCollider || p.A is CapsuleCollider || (p.A is MeshCollider ma && ma.convex);
                    bool bConvex = p.B is BoxCollider || p.B is SphereCollider || p.B is CapsuleCollider || (p.B is MeshCollider mb && mb.convex);
                    if (!aConvex || !bConvex) continue;
                    try
                    {
                        if (Physics.ComputePenetration(p.A, p.A.transform.position, p.A.transform.rotation, p.B, p.B.transform.position, p.B.transform.rotation, out _, out float dist) && dist > liftBy)
                            liftBy = Mathf.Min(dist + 0.005f, 0.25f);
                    }
                    catch { }
                }
                if (liftBy > 0f)
                {
                    Vector3 p1 = f.Rb.position + transform.up * liftBy;
                    f.Rb.position = p1; f.Rb.transform.position = p1;
                }
            }
            RestorePairs(f);
            if (Mount != null && f.Car != null)
            {
                // keep the car in mount.ignoreCars while it is still on the bed (Scan removes it once it leaves), so
                // the game's area does not immediately re-lock the wheels of an unlocked car being driven off
                if (clearStored && Mount.storedcars != null) Mount.storedcars.Remove(f.Car);
            }
            if (f.Car != null) { try { f.Car.Lock(false); } catch { } }
            foreach (var w in f.Wheels) if (w.C != null) w.C.enabled = w.Enabled;
            foreach (var b in f.Boxes) if (b.C != null) b.C.enabled = b.Enabled;
            // restore child bodies
            foreach (var b in f.Bodies)
            {
                if (b.B == null) continue;
                b.B.isKinematic = b.WasKinematic;
                b.B.interpolation = b.Interp;
                if (!b.WasKinematic && restoreDynamic) { b.B.velocity = pointVel; b.B.angularVelocity = angVel; }
            }
            if (f.Rb != null)
            {
                f.Rb.interpolation = f.Interp;
                if (restoreDynamic)
                {
                    f.Rb.isKinematic = false;
                    f.Rb.velocity = velocity ? pointVel : Vector3.zero;
                    f.Rb.angularVelocity = velocity ? angVel : Vector3.zero;
                }
            }
            _frozen.Remove(f);
            _addedMass = Mathf.Max(0f, _addedMass - f.Mass);
            RestoreMassComIfDone();
            ReleasedEver++;
            FrozenNow = TotalFrozen();
            if (f.Car != null) Plugin.Log.LogInfo($"car trailer: released {f.Car.name} from {name} (dynamic {restoreDynamic}, lift {lift})");
        }

        private static int TotalFrozen()
        {
            int n = 0;
            foreach (var td in Active) if (td != null) n += td._frozen.Count;
            return n;
        }

        private void ReleaseAll(bool restoreDynamic, bool lift, bool velocity, bool clearStored)
        {
            for (int i = _frozen.Count - 1; i >= 0; i--)
                if (i < _frozen.Count) ReleaseCar(_frozen[i], restoreDynamic, lift, velocity, clearStored);
            _frozen.Clear();
            _candidateSince.Clear();
            _addedMass = 0f;
            _hasMassBase = false;
        }

        private void RestorePairs(FrozenCar f)
        {
            foreach (var p in f.Pairs)
            {
                if (p.A == null || p.B == null) continue;
                try { Physics.IgnoreCollision(p.A, p.B, p.WasIgnored); } catch { }
            }
            f.Pairs.Clear();
        }

        private static void AddIgnore(mountStuff m, carscript car)
        {
            if (m == null || car == null) return;
            var cur = m.ignoreCars ?? new carscript[0];
            if (Array.IndexOf(cur, car) >= 0) return;
            var arr = new carscript[cur.Length + 1];
            Array.Copy(cur, arr, cur.Length);
            arr[cur.Length] = car;
            m.ignoreCars = arr;
        }

        private static void RemoveIgnore(mountStuff m, carscript car)
        {
            if (m == null || car == null || m.ignoreCars == null) return;
            int idx = Array.IndexOf(m.ignoreCars, car);
            if (idx < 0) return;
            if (m.ignoreCars.Length == 1) { m.ignoreCars = new carscript[0]; return; }
            var arr = new carscript[m.ignoreCars.Length - 1];
            int k = 0;
            for (int i = 0; i < m.ignoreCars.Length; i++) if (i != idx) arr[k++] = m.ignoreCars[i];
            m.ignoreCars = arr;
        }

        private void UpdateMassCom()
        {
            if (!_hasMassBase || _trailerRb == null) return;
            // external changes while frozen (a part added, the game refreshing the COM): keep the base in step
            if (_mass != null)
            {
                float own = _mass.OwnMass();
                if (Mathf.Abs(own - (_baseOwnMass + _addedMass)) > 0.5f)
                {
                    _baseOwnMass = Mathf.Max(0f, own - _addedMass);
                    _baseTrailerMass = Mathf.Max(0f, _trailerRb.mass - _addedMass);
                }
            }
            else if (Mathf.Abs(_trailerRb.mass - (_baseTrailerMass + _addedMass)) > 0.5f)
                _baseTrailerMass = Mathf.Max(0f, _trailerRb.mass - _addedMass);
            if ((_trailerRb.centerOfMass - _combinedCom).sqrMagnitude > 1e-6f) _baseCom = _trailerRb.centerOfMass;
            ApplyMassCom();
        }

        private void ApplyMassCom()
        {
            if (!_hasMassBase || _trailerRb == null) return;
            float totalOwn = _baseOwnMass + _addedMass;
            if (_mass != null)
            {
                if (Mathf.Abs(_mass.OwnMass() - totalOwn) > 0.05f) _mass.SetMass(totalOwn);
            }
            else
            {
                float total = _baseTrailerMass + _addedMass;
                if (Mathf.Abs(_trailerRb.mass - total) > 0.05f) _trailerRb.mass = total;
            }
            float totalMass = _baseTrailerMass + _addedMass;
            if (totalMass <= 0f) return;
            Vector3 sum = _baseCom * _baseTrailerMass;
            for (int i = 0; i < _frozen.Count; i++)
            {
                var f = _frozen[i];
                if (f.Rb != null) sum += f.LocalCom * f.Mass;
            }
            _combinedCom = sum / totalMass;
            _trailerRb.centerOfMass = _combinedCom;
        }

        private void RestoreMassComIfDone()
        {
            if (_frozen.Count > 0) { ApplyMassCom(); return; }
            if (!_hasMassBase || _trailerRb == null) { _hasMassBase = false; _addedMass = 0f; return; }
            if (_mass != null) _mass.SetMass(_baseOwnMass);
            else _trailerRb.mass = _baseTrailerMass;
            _trailerRb.centerOfMass = _baseCom;
            _addedMass = 0f;
            _hasMassBase = false;
        }

        // ---- static hooks / events

        internal static void OnSeat(seatscript seat)
        {
            if (!Enabled || seat == null) return;
            var car = seat.Car != null ? seat.Car : seat.GetComponentInParent<carscript>();
            if (car == null) return;
            bool driver = seat.driverSeat0 || seat.driverSeat1 || car.driving || car.isPlayerDriving || car.driving2 || car.isPlayerDriving2;
            if (!driver) return;
            foreach (var td in Active.ToArray())
                if (td != null) td.ReleaseForCar(car);
        }

        private void ReleaseForCar(carscript car)
        {
            for (int i = _frozen.Count - 1; i >= 0; i--)
                if (i < _frozen.Count && _frozen[i].Car == car)
                    ReleaseCar(_frozen[i], restoreDynamic: true, lift: true, velocity: true, clearStored: true);
        }

        internal static void BeginSave()
        {
            foreach (var td in Active.ToArray()) if (td != null) td.ReleaseForSaveStart();
        }

        internal static void EndSave()
        {
            foreach (var td in Active.ToArray()) if (td != null) td.ReleaseForSaveEnd();
        }

        private void ReleaseForSaveStart()
        {
            if (_frozen.Count == 0) return;
            _saveCars.Clear();
            for (int i = 0; i < _frozen.Count; i++) if (_frozen[i].Car != null) _saveCars.Add(_frozen[i].Car);
            ReleaseAll(restoreDynamic: true, lift: false, velocity: false, clearStored: true);
            _saveReleased = true;
        }

        private void ReleaseForSaveEnd()
        {
            if (!_saveReleased) return;
            _saveReleased = false;
            foreach (var car in _saveCars)
            {
                if (car == null || IsFrozen(car) || Driven(car)) continue;
                var rb = car.GetComponent<Rigidbody>();
                if (rb == null || rb.isKinematic || !InArea(car) || !CanSimulate(car)) continue;
                if (InSession && RevampLink.IsProxy(car)) continue;
                Freeze(car, rb);
                SaveRefroze++;
            }
            _saveCars.Clear();
        }

        internal static void BeforeSetProxyPrefix(object[] __args)
        {
            if (__args == null || __args.Length < 2) return;
            if (!(__args[1] is bool proxy) || !proxy) return;
            BeforeSetProxy(__args[0], proxy);
        }

        internal static void BeforeSetProxy(object ent, bool proxy)
        {
            if (!proxy || ent == null) return;
            try
            {
                var root = RevampLink.EntRoot(ent);
                if (root == null) return;
                var rootT = root.transform;
                foreach (var td in Active.ToArray())
                {
                    if (td == null) continue;
                    td.ReleaseForProxyRoot(rootT);
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("car trailer: releasing before proxy failed: " + e.Message); }
        }

        private void ReleaseForProxyRoot(Transform root)
        {
            if (root == null) return;
            for (int i = _frozen.Count - 1; i >= 0; i--)
            {
                if (i >= _frozen.Count) continue;
                var f = _frozen[i];
                if (f.Car == null) continue;
                var carT = f.Car.transform;
                bool match = root == transform || root == carT.root || root.IsChildOf(carT) || root.IsChildOf(transform);
                if (!match) continue;
                ReleaseCar(f, restoreDynamic: true, lift: false, velocity: true, clearStored: true);
                ProxyReleases++;
            }
        }

        private static void FlushPendingDynamic()
        {
            if (PendingDynamic.Count == 0) return;
            List<carscript> done = null;
            foreach (var kv in PendingDynamic)
            {
                var car = kv.Key;
                if (car == null) { (done ?? (done = new List<carscript>())).Add(car); continue; }
                if (RevampLink.InSession && RevampLink.IsProxy(car)) continue;
                bool frozenHere = false;
                foreach (var td in Active) if (td != null && td.IsFrozen(car)) { frozenHere = true; break; }
                if (frozenHere) { (done ?? (done = new List<carscript>())).Add(car); continue; }
                var rb = car.GetComponent<Rigidbody>();
                if (rb != null && rb.isKinematic)
                {
                    rb.isKinematic = false;
                    rb.interpolation = kv.Value;
                }
                (done ?? (done = new List<carscript>())).Add(car);
            }
            if (done != null) foreach (var c in done) PendingDynamic.Remove(c);
        }

        internal static bool IsCarFrozen(carscript car)
        {
            if (car == null) return false;
            foreach (var td in Active) if (td != null && td.IsFrozen(car)) return true;
            return false;
        }

        internal static bool FrozenItem(tosaveitemscript item)
        {
            if (item == null) return false;
            var car = item.car != null ? item.car : item.GetComponent<carscript>();
            return IsCarFrozen(car);
        }

        public carscript FirstFrozenCar => _frozen.Count > 0 && _frozen[0] != null ? _frozen[0].Car : null;
        public bool InAreaForTest(carscript car) => InArea(car);

        /// for Probe: status of the nearest car trailer's tie-down
        public string Status()
        {
            if (_frozen.Count == 0) return "frozen none";
            var s = new System.Text.StringBuilder("frozen " + _frozen.Count);
            for (int i = 0; i < _frozen.Count; i++)
            {
                var f = _frozen[i];
                if (f.Car == null) { s.Append("; gone"); continue; }
                var t = transform;
                Vector3 targetPos = t.TransformPoint(f.LocalPos);
                float drift = f.Rb != null ? Vector3.Distance(f.Rb.position, targetPos) : -1f;
                s.Append("; ").Append(f.Car.name).Append(" kin ").Append(f.Rb != null && f.Rb.isKinematic).Append(" interp ").Append(f.Rb != null ? f.Rb.interpolation.ToString() : "-")
                 .Append(" mass ").Append(f.Mass.ToString("F0", System.Globalization.CultureInfo.InvariantCulture))
                 .Append(" offset ").Append(f.MaxRenderError.ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                 .Append(" angleErr ").Append(f.MaxAngleError.ToString("F3", System.Globalization.CultureInfo.InvariantCulture))
                 .Append(" updateLag ").Append(drift.ToString("F3", System.Globalization.CultureInfo.InvariantCulture))
                 .Append(" maxDrift ").Append(f.MaxDrift.ToString("F3", System.Globalization.CultureInfo.InvariantCulture))
                 .Append(" local ").Append(f.LocalPos.ToString("F2")).Append(" pairs ").Append(f.Pairs.Count);
            }
            return s.ToString();
        }

        public string DebugInfo()
        {
            if (Mount == null || Mount.col == null) return "diag no mount";
            var col = Mount.col; var parent = col.transform.parent != null ? col.transform.parent : col.transform;
            Vector3 center = parent.position + parent.TransformDirection(col.transform.localPosition + col.center);
            return "diag mount " + Mount.name + " center " + center.ToString("F2") + " half " + (Vector3.Scale(col.size, col.transform.localScale) * 0.5f).ToString("F2")
                 + " mask " + mainscript.s.mountLayerMask.value + " overlap " + LastOverlap + " found " + LastFound + " candidates " + _candidateSince.Count
                 + (LastScanWhy.Length > 0 ? " why " + LastScanWhy : "");
        }

        public string MassStatus()
        {
            if (_trailerRb == null) return "no body";
            var c = System.Globalization.CultureInfo.InvariantCulture;
            return string.Format(c, "mass {0:F1} base {1:F1} added {2:F1} com {3} baseCom {4}", _trailerRb.mass, _baseTrailerMass, _addedMass, _trailerRb.centerOfMass.ToString("F3"), _baseCom.ToString("F3"));
        }

        private bool HasBase => _hasMassBase;
    }

    /// RevaMP's multiplayer state, read without depending on it: is this machine in a session, is a component a copy
    /// of another player's object, and (once) a prefix on its proxy switch so a frozen car is released before RevaMP
    /// turns it into a kinematic copy.
    internal static class RevampLink
    {
        private static bool _looked;
        private static float _nextLook;
        private static Type _entities;
        private static PropertyInfo _inSession;
        private static MethodInfo _isProxy;
        private static FieldInfo _entRoot;
        private static bool _patched, _patchTried;
        private static string _lastError;

        public static bool SetProxyPatched => _patched;

        private static void Look()
        {
            if (_looked && Time.realtimeSinceStartup < _nextLook) return;
            _looked = true; _nextLook = Time.realtimeSinceStartup + 1f;
            if (_entities == null)
            {
                _entities = Type.GetType("TLDRevamp.Net.Entities, TLDRevamp");
                if (_entities == null)
                    foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        var t = asm.GetType("TLDRevamp.Net.Entities", false);
                        if (t != null) { _entities = t; break; }
                    }
            }
            if (_entities != null)
            {
                if (_inSession == null)
                    _inSession = _entities.GetProperty("InSession", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (_isProxy == null)
                    _isProxy = _entities.GetMethod("IsProxy", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(Component) }, null);
                if (_entRoot == null)
                {
                    var ent = _entities.GetNestedType("Ent", BindingFlags.Public | BindingFlags.NonPublic);
                    if (ent != null) _entRoot = ent.GetField("Root", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                }
            }
            if (_inSession == null)
            {
                var api = Type.GetType("TLDRevamp.Multiplayer.MpApi, TLDRevamp.Multiplayer");
                if (api != null) _inSession = api.GetProperty("InSession", BindingFlags.Static | BindingFlags.Public);
            }
        }

        public static bool InSession
        {
            get
            {
                Look();
                try { return _inSession != null && (bool)_inSession.GetValue(null); }
                catch { return false; }
            }
        }

        public static bool IsProxy(Component c)
        {
            if (c == null) return false;
            Look();
            if (_isProxy == null) return false;
            try { return (bool)_isProxy.Invoke(null, new object[] { c }); }
            catch { return false; }
        }

        public static Component EntRoot(object ent)
        {
            Look();
            try { return _entRoot != null ? _entRoot.GetValue(ent) as Component : null; }
            catch { return null; }
        }

        public static void TryPatch(Harmony harmony)
        {
            if (_patched || _patchTried || harmony == null) return;
            Look();
            if (_entities == null) return;
            _patchTried = true;
            try
            {
                var m = _entities.GetMethod("SetProxy", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (m == null) { _lastError = "no Entities.SetProxy"; return; }
                var prefix = typeof(CarTieDown).GetMethod(nameof(CarTieDown.BeforeSetProxyPrefix), BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                harmony.Patch(m, prefix: new HarmonyMethod(prefix));
                _patched = true;
                Plugin.Log.LogInfo("car trailer: hooked RevaMP's proxy switch for the loaded car");
            }
            catch (Exception e)
            {
                _lastError = e.Message;
                Plugin.Log.LogWarning("car trailer: could not hook RevaMP's proxy switch (a car is not frozen while joined): " + e.Message);
            }
        }

        public static string Status()
        {
            Look();
            return "session " + InSession + " proxyMethod " + (_isProxy != null) + " patched " + _patched + (_lastError != null ? " error " + _lastError : "");
        }
    }

    [HarmonyPatch(typeof(seatscript), nameof(seatscript.GetIn))]
    internal static class CarTieDownSeatPatch
    {
        private static void Postfix(seatscript __instance) { try { CarTieDown.OnSeat(__instance); } catch { } }
    }

    [HarmonyPatch(typeof(tosaveitemscript), nameof(tosaveitemscript.DistUnFreezeRB))]
    internal static class CarTieDownUnfreezePatch
    {
        private static bool Prefix(tosaveitemscript __instance)
        {
            try { return !CarTieDown.FrozenItem(__instance); }
            catch { return true; }
        }
    }

    [HarmonyPatch(typeof(savedatascript), nameof(savedatascript.SaveToData))]
    internal static class CarTieDownSavePatch
    {
        private static void Prefix() { try { CarTieDown.BeginSave(); } catch { } }
        private static void Postfix() { try { CarTieDown.EndSave(); } catch { } }
    }
}
