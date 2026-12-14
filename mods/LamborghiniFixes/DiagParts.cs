using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace LamborghiniFixes
{
    internal static partial class Diag
    {
        // a mesh's positions, also when it can't be read on the CPU (the car's meshes can't): off its vertex buffer
        private static Vector3[] Positions(Mesh m)
        {
            if (m.isReadable) return m.vertices;
            if (!m.HasVertexAttribute(VertexAttribute.Position) || m.GetVertexAttributeFormat(VertexAttribute.Position) != VertexAttributeFormat.Float32) return new Vector3[0];
            int stream = m.GetVertexAttributeStream(VertexAttribute.Position), offset = m.GetVertexAttributeOffset(VertexAttribute.Position), stride = m.GetVertexBufferStride(stream);
            using (var vb = m.GetVertexBuffer(stream))
            {
                var data = new byte[vb.count * vb.stride];
                vb.GetData(data);
                var v = new Vector3[m.vertexCount];
                for (int i = 0; i < v.Length; i++)
                    v[i] = new Vector3(BitConverter.ToSingle(data, i * stride + offset), BitConverter.ToSingle(data, i * stride + offset + 4), BitConverter.ToSingle(data, i * stride + offset + 8));
                return v;
            }
        }

        // the direction the points spread least in (a disc's axis): power iteration on (trace - covariance)
        private static Vector3 ThinAxis(Vector3[] p, out Vector3 mean, out Vector3 spread)
        {
            var c = Vector3.zero; foreach (var v in p) c += v; c /= p.Length; mean = c;
            float xx = 0, yy = 0, zz = 0, xy = 0, xz = 0, yz = 0;
            foreach (var v in p) { var d = v - c; xx += d.x * d.x; yy += d.y * d.y; zz += d.z * d.z; xy += d.x * d.y; xz += d.x * d.z; yz += d.y * d.z; }
            float t = xx + yy + zz; var n = new Vector3(0.6f, 0.5f, 0.62f);
            for (int i = 0; i < 400; i++)
                n = new Vector3((t - xx) * n.x - xy * n.y - xz * n.z, -xy * n.x + (t - yy) * n.y - yz * n.z, -xz * n.x - yz * n.y + (t - zz) * n.z).normalized;
            float lo = 1e9f, hi = -1e9f, r = 0;
            foreach (var v in p) { float a = Vector3.Dot(v - c, n); lo = Mathf.Min(lo, a); hi = Mathf.Max(hi, a); r = Mathf.Max(r, (v - c - n * a).magnitude); }
            spread = new Vector3(lo, hi, r);
            return n;
        }

        // the dashboard of a car standing by the player, and where each gauge in it is and whether it is drawn
        private static IEnumerator Dash(GameObject go, string tag)
        {
            var car = go.transform;
            foreach (var m in go.GetComponentsInChildren<meterscript>(true))
            {
                var rs = m.GetComponentsInChildren<MeshRenderer>(true);
                W("  " + tag + " " + m.name + " at " + V(car.InverseTransformPoint(m.transform.position)) + " turned " + V((Quaternion.Inverse(car.rotation) * m.transform.rotation).eulerAngles) + " active " + m.gameObject.activeInHierarchy +
                  ", drawn parts " + rs.Count(r => r.enabled && r.gameObject.activeInHierarchy && !r.forceRenderingOff) + "/" + rs.Length + ": " + string.Join(", ", rs.Where(r => r.enabled && r.gameObject.activeInHierarchy).Select(r => r.name + (r.forceRenderingOff ? "(forced off)" : "") + " L" + r.gameObject.layer)));
            }
            var radio = car.Find("Slots/RadioSlot"); var rr = radio ? radio.GetComponentsInChildren<MeshRenderer>(true) : new MeshRenderer[0];
            W("  " + tag + " radio: drawn parts " + rr.Count(r => r.enabled && r.gameObject.activeInHierarchy && !r.forceRenderingOff) + "/" + rr.Length + "; player " + Vector3.Distance(mainscript.s.player.transform.position, car.position).ToString("F0", Ic) + " m away");
            var cam = new GameObject("c11 dash camera").AddComponent<Camera>();
            cam.fieldOfView = 40; cam.nearClipPlane = 0.02f; cam.cullingMask = ~(1 << 18);
            cam.transform.SetParent(car, false);
            cam.transform.localPosition = new Vector3(-0.33f, 0.16f, 0.5f);
            cam.transform.LookAt(car.TransformPoint(new Vector3(-0.3f, 0.08f, 1.05f)), car.up);
            yield return Shot("dash-" + tag, cam);
            Object.Destroy(cam.gameObject);
        }
        private static GameObject HeldCar(string name, Vector3 at)
        {
            var go = mainscript.s.Spawn(Prefab(name), false, 0);
            go.transform.SetPositionAndRotation(at, Quaternion.identity);
            var rb = go.GetComponent<Rigidbody>(); rb.position = at; rb.rotation = Quaternion.identity; rb.isKinematic = true;
            return go;
        }

        // parts: the filler's own geometry; every gauge of Car11 loose, from the front and from behind; the fuel cap
        // closed and open from where a player stands; then the gauges mounted in other cars' slots the game's way
        // (Craft), with the engine running, and what their needles show
        private static IEnumerator PartsRun()
        {
            var pl = mainscript.s.player;
            var at = pl.transform.position + Vector3.up * 60f;
            var go = HeldCar("Car11full", at);
            yield return new WaitForSecondsRealtime(4);
            void Hold(GameObject g, Vector3 p) { g.transform.SetPositionAndRotation(p, Quaternion.identity); var b = g.GetComponent<Rigidbody>(); if (b) { b.isKinematic = true; b.position = p; b.rotation = Quaternion.identity; } Physics.SyncTransforms(); }
            Hold(go, at);
            var car = go.transform;
            foreach (var n in new[] { "car11/tank hole object", "car11/tank cylinder", "CarStuff/FuelCap" })
            {
                var t = car.Find(n); var m = t ? t.GetComponent<MeshFilter>().sharedMesh : null;
                if (!m) { W("geo " + n + ": missing"); continue; }
                var p = Positions(m).Select(v => car.InverseTransformPoint(t.TransformPoint(v))).ToArray();
                if (p.Length == 0) { W("geo " + n + ": unreadable"); continue; }
                var axis = ThinAxis(p, out var mean, out var sp);
                W("geo " + n + ": " + p.Length + " verts, mean " + V(mean) + ", thin axis " + V(axis) + ", along it " + sp.x.ToString("F4", Ic) + ".." + sp.y.ToString("F4", Ic) + ", radius " + sp.z.ToString("F4", Ic));
                if (p.Length < 30) W("  verts " + string.Join(" ", p.Select(V)));
                else if (n.EndsWith("cylinder"))
                {
                    // the neck's open end is a circle: its normals' mean plane shows in the extreme points along candidate axes
                    var nr = t.GetComponent<MeshFilter>().sharedMesh;
                    W("  mesh bounds " + V(nr.bounds.min) + ".." + V(nr.bounds.max) + " node " + V(t.localPosition));
                }
            }
            var cam = new GameObject("c11 parts camera").AddComponent<Camera>();
            cam.fieldOfView = 35; cam.nearClipPlane = 0.02f; cam.cullingMask = ~(1 << 18);
            IEnumerator Look(string name, Vector3 eye, Vector3 target) { cam.transform.position = eye; cam.transform.LookAt(target, Vector3.up); yield return Shot(name, cam); }
            var u = car.Find("CarStuff/TankCap/TankCap").GetComponent<usablescript>();
            foreach (var state in new[] { 0, 1 })
            {
                u.UpdTurnState(state, false);
                yield return new WaitForSecondsRealtime(2);
                Hold(go, at);
                var h = car.TransformPoint(new Vector3(-0.91f, -0.035f, -0.16f));
                string s = state == 0 ? "closed" : "open";
                yield return Look("cap-" + s + "-standing", car.TransformPoint(new Vector3(-1.5f, 0.9f, 0.1f)), h);
                yield return Look("cap-" + s + "-side", car.TransformPoint(new Vector3(-1.5f, 0.05f, -0.2f)), h);
                yield return Look("cap-" + s + "-front", car.TransformPoint(new Vector3(-1.3f, 0.25f, 0.35f)), h);
                yield return Look("cap-" + s + "-rear", car.TransformPoint(new Vector3(-1.35f, 0.15f, -0.65f)), h);
            }
            // loose gauges in a row: from the front, from behind, from the side
            var row = new List<GameObject>();
            var sun = new GameObject("c11 parts light").AddComponent<Light>(); sun.type = LightType.Directional; sun.intensity = 0.8f; sun.transform.rotation = Quaternion.Euler(20, 10, 0);
            var sun2 = new GameObject("c11 parts light 2").AddComponent<Light>(); sun2.type = LightType.Directional; sun2.intensity = 0.8f; sun2.transform.rotation = Quaternion.Euler(20, 190, 0);
            int i = 0;
            foreach (int id in Catalogue.GaugeIds.Concat(new[] { 355 }))
            {
                var g = Object.Instantiate(itemdatabase.s.Item(id), at + new Vector3(i++ * 0.16f - 0.56f, 0, 6f), Quaternion.identity);
                foreach (var b in g.GetComponentsInChildren<Rigidbody>()) b.isKinematic = true;
                row.Add(g);
            }
            yield return new WaitForSecondsRealtime(1);
            for (int k = 0; k < row.Count; k++) { row[k].transform.SetPositionAndRotation(at + new Vector3(k * 0.16f - 0.56f, 0, 6f), Quaternion.identity); var b = row[k].GetComponent<Rigidbody>(); if (b) b.isKinematic = true; }
            var mid = at + new Vector3(0, 0, 6f);
            yield return Look("loose-front", mid + new Vector3(0, 0.1f, -2.0f), mid);
            yield return Look("loose-behind", mid + new Vector3(0, 0.1f, 2.0f), mid);
            yield return Look("loose-angle", mid + new Vector3(-1.2f, 0.6f, 1.5f), mid);
            foreach (var g in row) Object.Destroy(g);
            Object.Destroy(go);
            yield return null;
            if (Mode.StartsWith("partsgeo")) yield break;

            // other cars: every Car11 gauge in turn in the car's own gauge slot
            foreach (var name in new[] { "Car01Full", "Car04Full", "Car06Full", "Car10Full", "Car09full", "Car11full" })
            {
                var c = HeldCar(name, at);
                yield return new WaitForSecondsRealtime(3);
                Hold(c, at);
                var cs = c.GetComponent<carscript>();
                var slots = cs.kmhmeters.SelectMany(x => x.slots).Where(s => s && s.tipus.Contains("kmh") && s.T.name.ToLowerInvariant().Contains("kmh")).ToArray();
                if (slots.Length == 0) { W("gauges in " + name + ": no gauge slot"); Object.Destroy(c); continue; }
                var slot = slots[0];
                cs.ignition = true;
                foreach (int id in Catalogue.GaugeIds.Concat(new[] { Catalogue.SpeedoId }))
                {
                    if (slot.hasPart()) { var old = slot.part(); if (slot.UnCraft()) { yield return new WaitForSecondsRealtime(1.5f); if (old) Object.Destroy(old.gameObject); } yield return null; }
                    var g = mainscript.s.Spawn(itemdatabase.s.Item(id), false, 0);   // the F1 menu way: the part starts up
                    yield return new WaitForSecondsRealtime(0.3f);
                    yield return null;
                    var a = g.GetComponent<attachablescript>();
                    bool fits = slot.CanCraft(a);
                    if (!fits) { W("gauges in " + name + ": " + g.name + " does NOT fit " + slot.T.name); Object.Destroy(g); continue; }
                    slot.Craft(a);
                    yield return new WaitForSecondsRealtime(1.2f);
                    Hold(c, at);
                    // which way the dial looks: toward the driver (the car's back) is 1
                    float facing = Vector3.Dot(-g.transform.forward, -c.transform.forward);
                    // engine, oil, tank at known values for the needle check; the car's own code feeds the gauge
                    var e = cs.Engine; string shows = "";
                    float until = Time.realtimeSinceStartup + 2f;
                    while (Time.realtimeSinceStartup < until)
                    {
                        cs.ignition = true;
                        if (e) { e.temp = 90; e.rpm = 3000; }
                        yield return null;
                    }
                    var m = g.GetComponent<meterscript>();
                    foreach (var x in m.mutatok) shows += x.tipus + "=" + x.value.ToString("F2", Ic) + " needle " + x.mutato.currentLerp.ToString("F2", Ic) + " ";
                    W("gauges in " + name + " (" + slot.T.name + "): " + g.name.Replace("(Clone)", "") + " fits, faces driver " + facing.ToString("F2", Ic) + ", " + (shows == "" ? "NO needle" : shows) + "| ignition " + cs.localIgnition + " engine " + (e ? "yes" : "none") + " fuel " + (cs.Tank != null ? cs.Tank.F.GetAmount().ToString("F0", Ic) + "/" + cs.Tank.F.maxC.ToString("F0", Ic) : "-"));
                    if (id == Catalogue.SpeedoId || id == Catalogue.OilId)
                    {
                        // the camera rides on the car: the game lets a held car go again
                        Hold(c, at);
                        cam.transform.SetParent(c.transform, true);
                        yield return Look("in-" + name + "-" + id, g.transform.position - g.transform.forward * 0.28f, g.transform.position);
                        cam.transform.SetParent(null, true);
                    }
                    if (id == Catalogue.SpeedoId)
                    {
                        // moving: the needle against the car's own speed
                        var rb = c.GetComponent<Rigidbody>(); rb.isKinematic = false;
                        float stop = Time.realtimeSinceStartup + 1.5f;
                        while (Time.realtimeSinceStartup < stop) { rb.velocity = c.transform.forward * (100f / 3.6f); cs.ignition = true; yield return null; }
                        W("  moving in " + name + ": the car does " + cs.speed.ToString("F0", Ic) + " km/h, the speedometer is told " + m.mutatok[0].value.ToString("F0", Ic) + ", its needle is at " + (m.mutatok[0].mutato.currentLerp * 320).ToString("F0", Ic) + " | slot holds " + slot.parts.Count + ", first is it " + (slot.part() == a) + ", part knows its gauge " + (a.tosave.P.meter == m) + ", car script on " + cs.enabled + ", in a feed list " + cs.kmhmeters.Any(k => k.slots.Contains(slot)));
                        Hold(c, at);
                    }
                }
                if (name == "Car11full")
                {
                    // the other way round: a stock gauge (Car10's speedometer) in Car11
                    if (slot.hasPart()) { var old = slot.part(); if (slot.UnCraft()) { yield return new WaitForSecondsRealtime(1.5f); if (old) Object.Destroy(old.gameObject); } yield return null; }
                    var g = mainscript.s.Spawn(itemdatabase.s.Item(355), false, 0);
                    yield return new WaitForSecondsRealtime(0.3f);
                    bool fits = slot.CanCraft(g.GetComponent<attachablescript>());
                    if (fits) slot.Craft(g.GetComponent<attachablescript>());
                    yield return new WaitForSecondsRealtime(1.2f);
                    Hold(c, at);
                    W("stock " + g.name + " in Car11: " + (fits ? "fits, faces driver " + Vector3.Dot(g.transform.forward, c.transform.forward).ToString("F2", Ic) : "does NOT fit"));
                    cam.transform.SetParent(c.transform, true);
                    yield return Look("stock-in-car11", c.transform.TransformPoint(new Vector3(-0.33f, 0.2f, 0.62f)), c.transform.TransformPoint(new Vector3(-0.33f, 0.09f, 1.05f)));
                    cam.transform.SetParent(null, true);
                }
                Object.Destroy(c);
                yield return new WaitForSecondsRealtime(0.5f);
            }
        }
    }
}
