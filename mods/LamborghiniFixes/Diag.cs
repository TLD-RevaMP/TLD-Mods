using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using BepInEx;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LamborghiniFixes
{
    /// Unattended check (test copies only): TheLongDrive.exe -c11diag <tag> [-c11nofix]
    /// New game; Car11full spawned high above the player and held still; then: where its parts are (car frame), what
    /// a player's aim takes first at the wheels and through the closed door windows, the gauges and the fuel flap
    /// used, and pictures of every problem spot. -c11nofix leaves the game's Car11 as it is (the "before").
    /// Results: BepInEx/LamborghiniFixes-<tag>.txt and BepInEx/LamborghiniFixes-<tag>-*.png.
    internal static partial class Diag
    {
        internal static readonly string Mode;
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;
        private static string Out => System.IO.Path.Combine(Paths.BepInExRootPath, "LamborghiniFixes-" + Mode + ".txt");

        static Diag()
        {
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == "-c11diag") Mode = a[i + 1];
        }

        private static void W(string s)
        {
            Plugin.Log.LogInfo("[diag] " + s);
            File.AppendAllText(Out, s + Environment.NewLine);
        }

        private static string V(Vector3 v) => "(" + v.x.ToString("F3", Ic) + ", " + v.y.ToString("F3", Ic) + ", " + v.z.ToString("F3", Ic) + ")";

        internal static IEnumerator Run(MonoBehaviour host)
        {
            if (File.Exists(Out)) File.Delete(Out);
            W("---- Lamborghini fixes " + Plugin.Version + " diag " + Mode + (Catalogue.Off ? " (fixes OFF)" : ""));
            while (DataFromMenuScript.s == null || !DataFromMenuScript.s.mainmenu || !menuhandler.isStarted()) yield return null;
            if (Screen.fullScreenMode != FullScreenMode.Windowed || Screen.width > 1280) Screen.SetResolution(1280, 720, FullScreenMode.Windowed);
            yield return new WaitForSecondsRealtime(6);
            if (Mode.StartsWith("load")) menuhandler.s.AutoContinue();
            else { DataFromMenuScript.s.seed = 12345; menuhandler.s.PressedStart(); }
            float until = Time.realtimeSinceStartup + 600;
            while (DataFromMenuScript.s.mainmenu || mainscript.s == null || mainscript.s.player == null || menuhandler.s.currentMainMap == null)
            {
                if (Time.realtimeSinceStartup > until) { W("the world never loaded"); Application.Quit(); yield break; }
                yield return null;
            }
            yield return new WaitForSecondsRealtime(25);
            try { Body(); } catch (Exception e) { W("ERROR " + e); }
            yield return host.StartCoroutine(Safe(Mode.StartsWith("save") ? SaveRun() : Mode.StartsWith("load") ? LoadRun() : Mode.StartsWith("wheel") ? WheelRun() : Mode.StartsWith("parts") ? PartsRun() : Live()));
            W("done");
            Application.Quit();
        }

        private static IEnumerator Safe(IEnumerator e)
        {
            while (true)
            {
                object cur;
                try { if (!e.MoveNext()) yield break; cur = e.Current; }
                catch (Exception ex) { W("ERROR " + ex); yield break; }
                yield return cur;
            }
        }

        private static GameObject Prefab(string name) => itemdatabase.s.items.FirstOrDefault(g => g && g.name == name);

        // what the catalogue holds for Car11 (prefab level)
        private static void Body()
        {
            var db = itemdatabase.s;
            foreach (int id in new[] { 402, 403, 408, 409, 410, 411, 412, 413, 414, 415, 416, Catalogue.HoodId }.Concat(Catalogue.GaugeIds).ToArray())
            {
                var p = db.Item(id);
                W("item " + id + ": " + (p ? p.name + " (tosave id " + (p.GetComponent<tosaveitemscript>() ? p.GetComponent<tosaveitemscript>().id : -1) + ", F1 index " + Array.IndexOf(db.items, p) + ")" : "none"));
            }
            foreach (int k in new[] { 1, 2, 3, 4, 9, 19, 20, 26, 30, 37, 44 })
            {
                var c = db.categories[k];
                W("category " + (itemdatabase.k)k + ": " + (c.items != null ? string.Join(",", c.items.Select(x => x.ToString(Ic))) : "-"));
            }
        }

        private static IEnumerator Live()
        {
            var pl = mainscript.s.player;
            var prefab = Prefab("Car11full");
            var go = mainscript.s.Spawn(prefab, false, 0);
            var at = pl.transform.position + Vector3.up * 60f;
            var rot = Quaternion.identity;
            go.transform.SetPositionAndRotation(at, rot);
            var rb = go.GetComponent<Rigidbody>(); rb.position = at; rb.rotation = rot; rb.isKinematic = true;
            yield return new WaitForSecondsRealtime(4);
            go.transform.SetPositionAndRotation(at, rot); rb.position = at; rb.rotation = rot; rb.isKinematic = true;
            Physics.SyncTransforms();
            var car = go.transform;
            W("spawned " + go.name + " at " + V(at));

            Report(go);
            yield return null;
            AimWheels(go, pl);
            Reach(go, pl);
            Textures(go);

            var cam = new GameObject("c11 diag camera").AddComponent<Camera>();
            cam.fieldOfView = 40; cam.nearClipPlane = 0.02f; cam.cullingMask = ~(1 << 18);
            // car frame: x right, y up, z forward; the car's origin is ~0.6 m above its wheels' contact
            var spots = new (string n, Vector3 eye, Vector3 at)[] {
                ("overview-front", new Vector3(-3.2f, 1.6f, 4.2f), new Vector3(0, 0, 0.2f)),
                ("overview-rear", new Vector3(3.0f, 1.8f, -4.4f), new Vector3(0, 0, -0.4f)),
                ("engine-top", new Vector3(0.01f, 2.6f, -0.95f), new Vector3(0, 0.2f, -0.95f)),
                ("engine-side", new Vector3(-2.4f, 0.9f, -1.6f), new Vector3(0, 0.3f, -0.9f)),
                ("engine-low", new Vector3(-1.6f, 0.45f, -2.8f), new Vector3(0, 0.3f, -0.9f)),
                ("fuel", new Vector3(-2.0f, 0.5f, 0.3f), new Vector3(-0.95f, 0.0f, -0.2f)),
                ("fuel-near", new Vector3(-1.45f, 0.2f, -0.05f), new Vector3(-0.95f, 0.0f, -0.2f)),
                ("mirror-left", new Vector3(-2.1f, 0.7f, 2.2f), new Vector3(-0.85f, 0.2f, 0.95f)),
                ("mirror-right", new Vector3(2.1f, 0.7f, 2.2f), new Vector3(0.85f, 0.2f, 0.95f)),
                ("mirror-left-top", new Vector3(-0.9f, 1.4f, 1.0f), new Vector3(-0.85f, 0.2f, 0.95f)),
                ("mirror-driver", new Vector3(-0.33f, 0.2f, 0.45f), new Vector3(-0.97f, 0.27f, 1.13f)),
                ("mirror-right-driver", new Vector3(-0.33f, 0.2f, 0.45f), new Vector3(0.97f, 0.27f, 1.13f)),
                ("dash", new Vector3(-0.33f, 0.16f, 0.5f), new Vector3(-0.3f, 0.08f, 1.05f)),
                ("dash-close", new Vector3(-0.33f, 0.1f, 0.78f), new Vector3(-0.33f, 0.09f, 1.05f)),
                ("radiator-top", new Vector3(0.01f, 2.2f, -0.25f), new Vector3(0, 0.1f, -0.25f)),
                ("radiator-side", new Vector3(-1.8f, 0.6f, -0.3f), new Vector3(0, 0.1f, -0.25f)),
                ("radiator-in", new Vector3(-0.3f, 0.3f, 0.3f), new Vector3(0, 0.05f, -0.3f)),
                ("frunk", new Vector3(-0.8f, 1.3f, 3.4f), new Vector3(0, 0.0f, 1.6f)),
                ("window-left-out", new Vector3(-2.2f, 0.55f, 0.6f), new Vector3(-0.85f, 0.25f, 0.55f)),
                ("window-left-in", new Vector3(0.1f, 0.3f, 0.45f), new Vector3(-0.85f, 0.25f, 0.6f)),
                ("wheel-rear-inside", new Vector3(0.2f, -0.35f, -0.4f), new Vector3(-0.75f, -0.3f, -1.0f)),
            };
            void Hold() { go.transform.SetPositionAndRotation(at, rot); rb.isKinematic = true; rb.position = at; rb.rotation = rot; Physics.SyncTransforms(); }
            IEnumerator ShootAll(string tag)
            {
                foreach (var sp in spots)
                {
                    Hold();
                    cam.transform.position = car.TransformPoint(sp.eye);
                    cam.transform.LookAt(car.TransformPoint(sp.at), car.up);
                    foreach (var ms in go.GetComponentsInChildren<mirrorscript>()) if (ms.M.C && ms.M.rt) ms.M.C.Render();
                    yield return Shot(sp.n + tag, cam);
                }
            }
            yield return ShootAll("");

            // used: fuel flap opened, front lid and engine bay opened, left door opened, the gauges at 120 km/h / 4500 rpm
            var cap = car.Find("CarStuff/TankCap/TankCap"); var cu = cap ? cap.GetComponent<usablescript>() : null;
            if (cu) cu.UpdTurnState(1, false);
            foreach (var u in go.GetComponentsInChildren<usablescript>().Where(u => u.rotateAble && u.RT1))
            {
                string p = Path(car, u.transform);
                if (p.Contains("Hood") || p.Contains("FLDoor") || p.Contains("Trunk"))
                {
                    float ang = u.maxY != 0 ? u.maxY : u.minY != 0 ? u.minY : u.maxX != 0 ? u.maxX : u.minX;
                    u.RT1.localEulerAngles = new Vector3(u.RT1.localEulerAngles.x, ang * 0.9f, u.RT1.localEulerAngles.z);
                    W("opened " + p + " by " + (ang * 0.9f).ToString("F0", Ic));
                }
            }
            var cs = go.GetComponent<carscript>(); if (cs) cs.enabled = false;
            float tankMax = go.GetComponent<tankscript>() ? go.GetComponent<tankscript>().F.maxC : 120;
            foreach (var m in go.GetComponentsInChildren<meterscript>())
            {
                foreach (var ms in m.mutatok)
                    ms.value = ms.tipus == "speed" ? 120 : ms.tipus == "rpm" ? 4500 : ms.tipus == "fuel" ? tankMax : ms.tipus == "temp" ? 110 : ms.value;
                m.TurnOn();
                W("meter " + Path(car, m.transform) + ": " + string.Join(", ", m.mutatok.Select(x => x.tipus + "=" + x.value.ToString("F0", Ic) + " needle " + (x.mutato && x.mutato.mutato ? Path(car, x.mutato.mutato) : "none"))));
            }
            yield return new WaitForSecondsRealtime(2.5f);
            foreach (var m in go.GetComponentsInChildren<meterscript>())
                foreach (var ms in m.mutatok) if (ms.mutato) W("needle " + ms.tipus + " lerp " + ms.mutato.currentLerp.ToString("F2", Ic) + " angles " + V(ms.mutato.mutato.localEulerAngles));
            var flap = car.Find("CarStuff/FuelCap") ?? car.Find("CarStuff/tank cap");
            W("fuel cap after opening: " + (flap ? "active " + flap.gameObject.activeInHierarchy + " at " + V(car.InverseTransformPoint(flap.position)) + " rot " + V((Quaternion.Inverse(car.rotation) * flap.rotation).eulerAngles) : "none"));
            yield return ShootAll("-used");
            foreach (var ms in go.GetComponentsInChildren<mirrorscript>(true))
                W("mirror " + Path(car, ms.transform) + ": texture " + (ms.M.rt ? ms.M.rt.width + "x" + ms.M.rt.height : "none") + ", glass material " + (ms.M.R && ms.M.R.sharedMaterial ? ms.M.R.sharedMaterial.name : "none") + ", mirrors setting " + settingsscript.s.S.BMirrors + ", in the game's list " + mainscript.s.Mirrors.Contains(ms.M));
            Object.Destroy(cam.gameObject);
        }

        // wheel: the player's way - a wheel taken off the car (its slot's UnCraft, picked up, dropped), laid flat with
        // its BACK up on the ground, aimed at from standing eyes at the rim's middle and around it; Car11's front and
        // rear wheels and Car10's (stock) the same way. Reports what each aim takes and the rim colliders' state.
        private static IEnumerator WheelRun()
        {
            var pl = mainscript.s.player;
            var ground = pl.transform.position;
            foreach (var (carName, slots) in new[] { ("Car11full", new[] { "CarStuff/TFLROT/TFL/FLWheelSlotScript", "CarStuff/TRLROT/TRL/RLWheelSlotScript" }),
                                                     ("Car10Full", new[] { "CarStuff/TFLROT/TFL/FLWheelSlotScript", "CarStuff/TRLROT/TRL/RLWheelSlotScript" }) })
            {
                var go = mainscript.s.Spawn(Prefab(carName), false, 0);
                var at = ground + pl.transform.forward * 8f + Vector3.up * 1.5f;
                go.transform.position = at; go.GetComponent<Rigidbody>().position = at;
                yield return new WaitForSecondsRealtime(5);
                foreach (var sp in slots)
                {
                    var slot = go.transform.Find(sp).GetComponent<partslotscript>();
                    var part = slot.part(); if (!part) { W(carName + " " + sp + ": no wheel"); continue; }
                    var p = part.tosave.P;
                    // as a player does: aim at the wheel, take it off (UnCraft + pick up), carry it, drop it
                    if (!slot.UnCraft()) { W(carName + " " + sp + ": UnCraft refused"); continue; }
                    pl.Pickup(p, p.transform.position);
                    yield return new WaitForSecondsRealtime(1);
                    pl.Drop();
                    yield return null;
                    // laid flat, back face up (the hubcap side, local -X, down), 3 m beside the player
                    var spot = ground + pl.transform.right * 3f + Vector3.up * 0.6f;
                    var rb = p.GetComponent<Rigidbody>();
                    p.transform.SetPositionAndRotation(spot, Quaternion.FromToRotation(Vector3.right, Vector3.up));
                    if (rb) { rb.position = spot; rb.rotation = p.transform.rotation; rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
                    yield return new WaitForSecondsRealtime(3);
                    var wt = p.transform;
                    W(carName + " " + part.name.Replace("(Clone)", "") + " off the car, lying with " + (Vector3.Dot(wt.right, Vector3.up) > 0 ? "its back" : "its FRONT") + " up; colliders: " +
                      string.Join(", ", p.GetComponentsInChildren<Collider>(true).Where(c => c.GetComponentInParent<gumiscript>() == null)
                          .Select(c => c.name + (c.enabled && c.gameObject.activeInHierarchy ? "" : "[off]") + " L" + c.gameObject.layer)));
                    // standing eyes (1.65 m) 0.9 m away on four sides, aiming at the rim's middle and 6 / 12 cm out
                    var hits = new Dictionary<string, int>();
                    for (int side = 0; side < 4; side++)
                        foreach (float r in new[] { 0f, 0.06f, 0.12f })
                            for (int k = 0; k < (r == 0 ? 1 : 4); k++)
                            {
                                var target = wt.position + Quaternion.AngleAxis(k * 90 + 45, Vector3.up) * Vector3.forward * r;
                                var eye = wt.position + Quaternion.AngleAxis(side * 90, Vector3.up) * Vector3.forward * 0.9f + Vector3.up * 1.6f;
                                string first = Physics.Raycast(eye, (target - eye).normalized, out var h, pl.FrayRange, pl.useLayer, QueryTriggerInteraction.Collide) ? Kind(h.collider) + "(" + h.collider.name + ")" : "nothing";
                                hits[first] = hits.TryGetValue(first, out var c) ? c + 1 : 1;
                            }
                    W("  aims at the rim: " + string.Join(", ", hits.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + " " + kv.Value)));
                    // one aim at the middle, everything along it: where (height over the wheel's middle) each collider is met
                    var e0 = wt.position + Vector3.forward * 0.9f + Vector3.up * 1.6f;
                    W("  middle aim meets: " + string.Join(" > ", Physics.RaycastAll(e0, (wt.position - e0).normalized, 3f, pl.useLayer, QueryTriggerInteraction.Collide).OrderBy(x => x.distance)
                        .Select(x => Kind(x.collider) + ":" + x.collider.name + " at height " + (x.point.y - wt.position.y).ToString("F3", Ic))));
                    foreach (var c in p.GetComponentsInChildren<CapsuleCollider>(true))
                        W("    capsule " + c.name + (c.GetComponentInParent<gumiscript>() ? " (tyre)" : " (rim)") + " radius " + c.radius.ToString("F3", Ic) + " height " + c.height.ToString("F3", Ic) +
                          " centre " + V(c.center) + " local " + V(wt.InverseTransformPoint(c.transform.position)) + " lossy " + V(c.transform.lossyScale) + (c.enabled ? "" : " [off]"));
                    Object.Destroy(p.gameObject);
                    yield return null;
                }
                Object.Destroy(go);
                yield return new WaitForSecondsRealtime(1);
            }
        }

        private static string StateFile => System.IO.Path.Combine(Paths.BepInExRootPath, "LamborghiniFixes-diag-state.txt");

        // what a saved Car11full has to bring back: the new parts in their slots, the door glass, cap and mirrors
        private static string Inventory(GameObject go)
        {
            var car = go.transform;
            string Part(string slot) { var s = car.Find(slot); var a = s ? s.GetComponentsInChildren<attachablescript>(true).FirstOrDefault() : null; return a ? a.name.Replace("(Clone)", "") + "#" + a.GetComponent<tosaveitemscript>().id : "EMPTY"; }
            return "hood " + Part("Slots/HoodSlot") + ", gauges " + string.Join(" ", new[] { "Kmh", "Indicators", "Fuel", "Temp", "OilTemp", "Oil", "Battery" }.Select(x => Part("Slots/KMHSlot" + x))) +
                   ", door glass " + go.GetComponentsInChildren<Collider>(true).Count(c => c.enabled && c.gameObject.activeInHierarchy && (c.transform.parent && c.transform.parent.name == "Car11DoorGlass"
                       || c.name == Panels.Marker && c.gameObject.layer == LayerMask.NameToLayer("Glass") && c.GetComponentInParent<attachablescript>() && c.GetComponentInParent<attachablescript>().name.Contains("Door"))) +
                   ", door mirrors " + go.GetComponentsInChildren<SkinnedMeshRenderer>(true).Count(s => s.name.EndsWith("door mirror") && s.gameObject.activeInHierarchy) +
                   ", mirror glass " + go.GetComponentsInChildren<mirrorscript>(true).Count() +
                   ", fuel cap " + (car.Find("CarStuff/FuelCap") ? "yes" : "no") + ", engine slot y " + car.Find("Slots/EngineSlot").localPosition.y.ToString("F3", Ic);
        }

        // save: a Car11full on the ground beside the player, the game's autosave, its save id to the state file
        private static IEnumerator SaveRun()
        {
            var pl = mainscript.s.player;
            var go = mainscript.s.Spawn(Prefab("Car11full"), false, 0);
            var at = pl.transform.position + pl.transform.forward * 7f + Vector3.up * 1.5f;
            go.transform.position = at; go.GetComponent<Rigidbody>().position = at;
            yield return new WaitForSecondsRealtime(6);
            var ts = go.GetComponent<tosaveitemscript>();
            W("saved car: id in save " + ts.idInSave + "; " + Inventory(go));
            yield return Dash(go, "parked");
            File.WriteAllText(StateFile, ts.idInSave.ToString(Ic));
            savedatascript.s.saveScreen.AutoSave();
            W("autosaved");
            yield return new WaitForSecondsRealtime(6);
        }

        // load: the last save continued; the car from the state file has everything back
        private static IEnumerator LoadRun()
        {
            yield return new WaitForSecondsRealtime(5);
            uint id = File.Exists(StateFile) ? uint.Parse(File.ReadAllText(StateFile).Trim(), Ic) : 0;
            if (!savedatascript.s.items.TryGetValue(id, out var ts) || !ts) { W("the saved car " + id + " is not here"); yield break; }
            W("loaded car: " + ts.name + "; " + Inventory(ts.gameObject));
            yield return Dash(ts.gameObject, "loaded");
            int wrong = 0;
            foreach (var other in savedatascript.s.items.Values.Where(x => x && x.id >= Catalogue.IdMin && x.id < Catalogue.IdMax))
                if (!other.GetComponentInParent<carscript>()) wrong++;
            W("new parts loose in the world (should be 0): " + wrong);
        }

        private static string Path(Transform root, Transform t)
        {
            string p = t.name;
            for (var x = t.parent; x && x != root; x = x.parent) p = x.name + "/" + p;
            return p;
        }

        internal static IEnumerable<Vector3> Verts(Renderer r, Transform frame)
        {
            var mf = r.GetComponent<MeshFilter>();
            var m = mf ? mf.sharedMesh : r is SkinnedMeshRenderer sk ? sk.sharedMesh : null;
            if (m && m.isReadable && !(r is SkinnedMeshRenderer)) return m.vertices.Select(v => frame.InverseTransformPoint(r.transform.TransformPoint(v)));
            // not readable: the mesh's own box, in its own frame (tight for unrotated parts)
            var b = m ? m.bounds : r.localBounds;
            var list = new List<Vector3>();
            for (int i = 0; i < 8; i++) list.Add(frame.InverseTransformPoint(r.transform.TransformPoint(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)))));
            return list;
        }

        private static string Box(IEnumerable<Vector3> pts)
        {
            var a = pts.ToList(); if (a.Count == 0) return "empty";
            var lo = a.Aggregate(Vector3.Min); var hi = a.Aggregate(Vector3.Max);
            return V(lo) + ".." + V(hi);
        }

        private static void Report(GameObject go)
        {
            var car = go.transform;
            // every renderer of the car, grouped by what it belongs to: its own path, on/off, bounds in the car's frame
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer) continue;
                string p = Path(car, r.transform);
                if (p.StartsWith("Colliders/col/Cube") || p.Contains("SubEmitter")) continue;
                var mf = r.GetComponent<MeshFilter>();
                var m = mf ? mf.sharedMesh : r is SkinnedMeshRenderer sk ? sk.sharedMesh : null;
                W("R " + p + (r.gameObject.activeInHierarchy ? "" : " [off]") + (r.enabled ? "" : " [disabled]") + " " + Box(Verts(r, car)) +
                  " mesh " + (m ? m.name + " v" + m.vertexCount + (m.isReadable ? "" : " NOTREADABLE") : "none") + " mat " + string.Join("|", r.sharedMaterials.Select(x => x ? x.name : "null")));
            }
            foreach (var c in go.GetComponentsInChildren<Collider>(true))
            {
                string p = Path(car, c.transform);
                if (p.StartsWith("Colliders/col/Cube")) continue;
                W("C " + p + " " + c.GetType().Name + (c.isTrigger ? " trigger" : "") + " L" + c.gameObject.layer + (c.enabled && c.gameObject.activeInHierarchy ? "" : " [off]") + " " + Box(Corners(c.bounds).Select(car.InverseTransformPoint)));
            }
            foreach (var t in new[] { "Slots/EngineSlot", "Slots/CoolantSlot", "Slots/HoodSlot", "Slots/TrunkSlot", "Slots/KMHSlotKmh", "Slots/KMHSlotIndicators", "CarStuff/TankCap", "CarStuff/ClosedPos", "CarStuff/OpenPos", "car11", "TrunkMount", "EngineMount", "GloveStoreMount" })
            {
                var x = car.Find(t);
                W("T " + t + ": " + (x ? V(car.InverseTransformPoint(x.position)) + " rot " + V((Quaternion.Inverse(car.rotation) * x.rotation).eulerAngles) : "missing"));
            }
            foreach (var ms in go.GetComponentsInChildren<mountStuff>(true))
                W("mount " + Path(car, ms.transform) + " type " + ms.sType + (ms.col ? " box " + Box(Corners(ms.col.bounds).Select(car.InverseTransformPoint)) : ""));
            // the body's deck over the engine: its highest surface around the engine, sampled by rays straight down
            var engine = go.GetComponentsInChildren<enginescript>().FirstOrDefault();
            if (engine)
            {
                var ev = engine.GetComponentsInChildren<MeshRenderer>().SelectMany(r => Verts(r, car)).ToList();
                W("engine " + engine.name + " box " + Box(ev));
                foreach (var r in engine.GetComponentsInChildren<MeshRenderer>()) W("  engine part " + r.name + " " + Box(Verts(r, car)));
            }
        }

        private static IEnumerable<Vector3> Corners(Bounds b)
        {
            for (int i = 0; i < 8; i++) yield return b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
        }

        private static string Hit(Transform car, RaycastHit h)
        {
            var a = h.collider.GetComponentInParent<attachablescript>();
            return (a ? a.name.Replace("(Clone)", "") + ":" : "") + Path(car, h.collider.transform) + (h.collider.isTrigger ? " (trigger)" : "") + " L" + h.collider.gameObject.layer + " " + h.distance.ToString("F2", Ic);
        }

        // A player's aim at a wheel, as the game takes it: the first collider on useLayer. A grid over each wheel face
        // (out to the tyre's edge), from both faces, straight on and 35 degrees off, for wheels on the car and loose
        // wheels standing and lying flat; Car10's wheels the same way, for what stock does. Counted by what it takes:
        // TYRE = the tyre item's own collider, TYRESLOT = the rim's tyre slot (taking from it takes the tyre),
        // WHEEL = the rim's own colliders / the wheel slot on the car / the hubcap slot (all take the wheel).
        private static void AimWheels(GameObject go, fpscontroller pl)
        {
            var car = go.transform;
            AimSet("Car11", go, pl);
            var ref10 = mainscript.s.Spawn(Prefab("Car10Full"), false, 0);
            ref10.transform.SetPositionAndRotation(car.position + car.right * 8f, car.rotation);
            foreach (var rb in ref10.GetComponentsInChildren<Rigidbody>()) rb.isKinematic = true;
            Physics.SyncTransforms();
            AimSet("Car10 (stock)", ref10, pl);
            Object.Destroy(ref10);
            foreach (var (id, flat) in new[] { (408, false), (410, false), (408, true), (410, true), (43, false), (43, true) })
            {
                var w = Object.Instantiate(itemdatabase.s.Item(id), car.TransformPoint(new Vector3(-6, 3 + id % 10, 0)), car.rotation * (flat ? Quaternion.Euler(0, 0, 90) : Quaternion.identity));
                foreach (var r in w.GetComponentsInChildren<Rigidbody>()) r.isKinematic = true;
                Physics.SyncTransforms();
                W("aim loose " + w.name.Replace("(Clone)", "") + (flat ? " lying flat" : " standing") + ": " + AimWheel(w.transform, pl, null));
                Object.Destroy(w);
            }
        }

        private static void AimSet(string label, GameObject car, fpscontroller pl)
        {
            foreach (var ws in car.GetComponentsInChildren<wheelscript>())
                W("aim " + label + " " + ws.name.Replace("(Clone)", "") + " on the car at " + V(car.transform.InverseTransformPoint(ws.transform.position)) + ": " + AimWheel(ws.transform, pl, car.transform));
        }

        private static string AimWheel(Transform wt, fpscontroller pl, Transform car)
        {
            var parts = new List<string>();
            foreach (float side in new[] { -1f, 1f })
            {
                // which face: on a car, outside = away from the car's middle
                string face = car ? (Vector3.Dot(wt.right * side, wt.position - car.position) > 0 ? "outside" : "inside") : side < 0 ? "face -X" : "face +X";
                var hits = new Dictionary<string, int>(); int n = 0;
                foreach (float tilt in new[] { 0f, 35f, -35f })
                    for (int ring = 0; ring <= 3; ring++)
                        for (int k = 0; k < (ring == 0 ? 1 : 8); k++)
                        {
                            var off = Quaternion.AngleAxis(k * 45, Vector3.right) * new Vector3(0, ring * 0.085f, 0);
                            var target = wt.TransformPoint(off);
                            var dir = Quaternion.AngleAxis(tilt, wt.up) * (wt.right * -side);
                            var from = target - dir * 0.9f;
                            n++;
                            var hs = Physics.RaycastAll(from, dir, 1.3f, pl.useLayer, QueryTriggerInteraction.Collide).OrderBy(h => h.distance).ToArray();
                            string first = hs.Length > 0 ? Kind(hs[0].collider) : "nothing";
                            hits[first] = hits.TryGetValue(first, out var c) ? c + 1 : 1;
                        }
                parts.Add(face + " [" + string.Join(", ", hits.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + " " + kv.Value)) + "]/" + n);
            }
            return string.Join("; ", parts);
        }

        private static string Kind(Collider c)
        {
            if (c.GetComponentInParent<gumiscript>()) return "TYRE";
            if (c.name.StartsWith("GumiSLot")) return "TYRESLOT";
            if (c.name.StartsWith("Disztarcsa")) return "WHEEL(hubcap slot)";
            if (c.name.Contains("WheelSlot")) return "WHEEL(slot)";
            if (c.GetComponentInParent<wheelscript>()) return "WHEEL(rim)";
            return "other:" + c.name;
        }

        private static string Who(Collider c)
        {
            var g = c.GetComponentInParent<gumiscript>(); if (g) return "TYRE(" + g.name.Replace("(Clone)", "") + ")";
            var w = c.GetComponentInParent<wheelscript>(); if (w) return "WHEEL(" + w.name.Replace("(Clone)", "") + ")/" + c.name;
            var ps = c.GetComponent<partslotscript>(); if (ps) return "slot " + c.name;
            return c.name + " L" + c.gameObject.layer;
        }

        // standing outside a CLOSED front door: what the player's aim through the door's window reaches first. The
        // game sits you in the seat whose own collider the camera's ray hits first (FrayRange, useLayer).
        private static void Reach(GameObject go, fpscontroller pl)
        {
            var car = go.transform;
            W("player FrayRange " + pl.FrayRange.ToString("F2", Ic) + " useLayer " + pl.useLayer.value);
            foreach (var st in go.GetComponentsInChildren<seatscript>(false).Where(s => s.GetComponent<Collider>()))
            {
                var col = st.GetComponent<Collider>();
                var c = car.InverseTransformPoint(col.bounds.center);
                float side = c.x < 0 ? -1 : 1;
                int seat = 0, n = 0; var other = new Dictionary<string, int>();
                for (int iy = 0; iy < 3; iy++) for (int iz = -2; iz <= 2; iz++)
                {
                    // eyes 0.5 m outside the door at window height, aiming across at the seat
                    var eye = car.TransformPoint(new Vector3(side * 1.35f, 0.28f + iy * 0.08f, c.z + iz * 0.12f));
                    var target = col.bounds.center + car.up * 0.05f * (iy - 1);
                    n++;
                    if (Physics.Raycast(eye, (target - eye).normalized, out var h, pl.FrayRange + 0.5f, pl.useLayer, QueryTriggerInteraction.Collide))
                    {
                        if (h.collider.GetComponent<seatscript>() && h.distance <= pl.FrayRange) seat++;
                        else { string k = Hit(car, h); other[k] = other.TryGetValue(k, out var x) ? x + 1 : 1; }
                    }
                    else other["nothing"] = other.TryGetValue("nothing", out var y) ? y + 1 : 1;
                }
                W("through the closed " + (side < 0 ? "left" : "right") + " window at " + Path(car, st.transform) + ": " + seat + "/" + n + " aims take a SEAT; others: " +
                  string.Join("; ", other.OrderByDescending(kv => kv.Value).Take(6).Select(kv => kv.Key + " x" + kv.Value)));
            }
        }

        // the gauge faces' own pictures (for where their scales start and end)
        private static void Textures(GameObject go)
        {
            var done = new HashSet<Texture>();
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                string n = r.name.ToLowerInvariant();
                if (!(n.Contains("plate") || n.Contains("gauges") || n.Contains("muszer") || n.Contains("kmh") || n.Contains("tacho") || n.Contains("rpm"))) continue;
                foreach (var m in r.sharedMaterials)
                {
                    if (!m) continue;
                    foreach (string prop in new[] { "_MainTex", "_EmissionMap" })
                    {
                        if (!m.HasProperty(prop)) continue;
                        var t = m.GetTexture(prop);
                        if (!t || !done.Add(t)) continue;
                        var rt = RenderTexture.GetTemporary(t.width, t.height, 0);
                        Graphics.Blit(t, rt);
                        var prev = RenderTexture.active; RenderTexture.active = rt;
                        var tex = new Texture2D(t.width, t.height, TextureFormat.RGB24, false);
                        tex.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0); tex.Apply();
                        RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
                        File.WriteAllBytes(System.IO.Path.Combine(Paths.BepInExRootPath, "LamborghiniFixes-" + Mode + "-tex-" + t.name + ".png"), tex.EncodeToPNG());
                        Object.Destroy(tex);
                        W("texture " + t.name + " " + t.width + "x" + t.height + " on " + r.name + " (" + m.name + "." + prop + ")");
                    }
                }
            }
        }

        private static IEnumerator Shot(string name, Camera cam)
        {
            yield return null;
            var rt = new RenderTexture(1280, 720, 24);
            cam.targetTexture = rt; cam.Render(); cam.targetTexture = null;
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(System.IO.Path.Combine(Paths.BepInExRootPath, "LamborghiniFixes-" + Mode + "-" + name + ".png"), tex.EncodeToPNG());
            Object.Destroy(tex); rt.Release(); Object.Destroy(rt);
        }
    }
}
