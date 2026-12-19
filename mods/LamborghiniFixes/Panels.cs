using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace LamborghiniFixes
{
    // Car11's collision made from its own drawn shape. The game shipped Car11 with Car10's colliders; boxes laid over it
    // by hand still stood out where the wedge body slopes and left the sills, wheel arches and tail open. Here every
    // body mesh is read back at load (the game's meshes are not kept in memory, so they are read from the graphics
    // card), cut into patches of triangles that face the same way and lie in one plane within 4 cm, and neighbouring
    // patches are joined while their joint surface stays convex (Merge). Each group becomes one convex collider whose
    // outer face is the drawn surface: a top 3 cm deep, glass 2 cm, an outside that faces sideways, forward, back or
    // down solid back to the next surface behind it (at most 8 cm, never into the cabin, frunk or engine bay), the
    // inner sheet of a double skin none (the outer one covers it). The colliders hang under the mesh they were made
    // from, so the random body variants (wide body, rear wing) and the moving parts (pop-up headlights, doors, the front
    // lid) carry their own. Measured against the drawn car from six sides: about 80 % of it within 3 cm (Car10's own
    // boxes: 76 %), about 205-235 pieces on a Full car (Car10's body: about 115 boxes). Nothing of the game's is shipped: the shape is the game's own, read when
    // the game runs. If the meshes cannot be read, Body falls back to its measured boxes.
    internal static class Panels
    {
        internal const string Marker = "Car11Panel";

        // patch limits, settable for measuring
        internal static float MaxAngle = 40f, MaxSize = 1.6f, Flat = 0.04f, Keep = 0.02f, MaxAngle2 = 80f, MaxSize2 = 0.4f, Flat2 = 0.03f,
            Thick = 0.03f, GlassThick = 0.02f, MinArea = 0.01f, MaxDepth = 0.08f, Partner = 0.015f;

        // The drawn floor of Car 11 is only about 17.6 cm above the wheels' bottoms (other cars: 27-34 cm), so its body hits the road on
        // bumps. Body panels are clipped to MinClear above the wheels' bottoms (WheelBottom is the car-local height of those at rest,
        // measured) so that the car's underside doesn't catch like a splitter; what is lower than that isn't collision.
        internal static float MinClear = 0.24f;
        internal const float WheelBottom = -0.61f;

        // meshes that get no collision of their own: small fittings, gauges, controls, the inner glass sheet
        private static readonly string[] Skip =
        {
            "gauge", "gombok", "ledek", "plexi", "index kar", "steering", "pedal", "handbrake", "transmission", "ashtray",
            "tank cylinder", "tank hole", "windows inner", "windshield left inner", "button", "door hole", "tekero",
            "air inlet 3", "lamp", "hood.001", "mirror", "kijelzo", "inner win", "rubber", "sealing", "air inlet", "exhaust", "keret.001", "tail light", "reverse light", "index",
        };
        private static bool IsGlass(string name) => name.Contains("windows outer") || name.Contains("windshield") && !name.Contains("keret");

        // the engine lid's slatted middle stays open (the engine stays reachable and items fall into the engine bay
        // storage); the lid's frame and sides collide
        private static bool EngineOpening(Vector3 c) => Mathf.Abs(c.x) <= 0.52f && c.z >= -0.95f && c.z <= -0.35f && c.y > 0.15f;

        internal sealed class Stats { public int Meshes, Pieces, Failed, Inner, Patches, Small; public string FirstFail; public override string ToString() => $"{Pieces} panel colliders ({Patches} patches merged) from {Meshes} meshes ({Inner} inner sheets left to the outer ones, {Small} small bits dropped)" + (Failed > 0 ? $", {Failed} meshes unreadable ({FirstFail})" : ""); }

        // ---- the body ----------------------------------------------------------------------------------------------
        // Every body mesh of the car (not its slots' parts: they get theirs with the part) gets its panels. Returns false
        // (and makes nothing) when the meshes cannot be read.
        internal static bool Body(Transform car, out Stats st)
        {
            st = new Stats();
            var rs = new List<MeshFilter>();
            foreach (var mf in car.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf.sharedMesh || !mf.GetComponent<MeshRenderer>()) continue;
                string path = Fixes.PathIn(car, mf.transform);
                if (!(path.StartsWith("car11/") || path.StartsWith("HeadLightRot/headlight movable") || path.StartsWith("Slots/EngineSlot/Muffler/"))) continue;
                if (Skipped(mf) || !Shown(mf, car)) continue;
                rs.Add(mf);
            }
            // a test read first: nothing is touched if the graphics card can't give the meshes back
            string why = "no body meshes";
            if (rs.Count == 0 || !Read(rs[0].sharedMesh, out _, out _, out why))
            { st.FirstFail = why; st.Failed = rs.Count; return false; }
            int glass = LayerMask.NameToLayer("Glass"), solid = car.Find("Colliders") ? car.Find("Colliders").gameObject.layer : 0;
            using (var shape = new Shape(car))
                foreach (var mf in rs)
                {
                    bool isGlass = IsGlass(mf.name);
                    int n = Make(mf, mf.transform, car, isGlass ? glass : solid, isGlass ? GlassThick : Thick, null, isGlass ? null : (Func<Vector3, bool>)EngineOpening, st, shape, MinClear > 0f ? WheelBottom + MinClear : float.NegativeInfinity);
                    if (n >= 0) st.Meshes++;
                }
            return true;
        }

        // ---- a part (door, front lid) -----------------------------------------------------------------------------------
        // The part's meshes get panels hung under its control (the object the player aims at to open it), so aiming at
        // any of them still finds the control; each is one of the part's own colliders (its pickupable's list), so it
        // goes on and off, and changes layer, with the part like the part's other colliders. carFrame: the part's pose
        // on the car, for the panels' depth (a panel goes in from the side that faces out of the car).
        internal static bool Part(Transform part, Transform host, Transform car, out Stats st)
        {
            st = new Stats();
            var p = part.GetComponent<pickupable>();
            int glass = LayerMask.NameToLayer("Glass");
            int solid = host.gameObject.layer;
            using (var shape = new Shape(car))   // the whole car: a part's panel faces open air only if the car leaves it so
                foreach (var mf in part.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (!mf.sharedMesh || Skipped(mf) || !Shown(mf, part)) continue;
                    if (mf.GetComponentInParent<mirrorscript>(true)) continue;
                    bool isGlass = IsGlass(mf.name);
                    int n = Make(mf, host, part, isGlass ? glass : solid, isGlass ? GlassThick : Thick, p, null, st, shape);
                    if (n < 0 && st.Meshes == 0 && st.Failed == 1) return false;
                    if (n >= 0) st.Meshes++;
                }
            return st.Pieces > 0;
        }

        // a mesh the game shows: its renderer on, and every switched-off object above it (below root) one of the
        // random variants' (those come and go per car, and carry their panels with them)
        private static bool Shown(MeshFilter mf, Transform root)
        {
            var mr = mf.GetComponent<MeshRenderer>();
            if (!mr || !mr.enabled) return false;
            HashSet<Transform> variants = null;
            for (var t = mf.transform; t && t != root; t = t.parent)
            {
                if (t.gameObject.activeSelf) continue;
                if (variants == null)
                {
                    variants = new HashSet<Transform>();
                    foreach (var rts in root.GetComponentsInChildren<randomTypeSelector>(true))
                        foreach (var tp in rts.tipusok ?? new randomTypeSelector.tipus[0])
                            foreach (var o in tp.objects ?? new GameObject[0]) if (o) variants.Add(o.transform);
                }
                if (!variants.Contains(t)) return false;
            }
            return true;
        }

        // A loose part (the item on its own) gets the panels its twin on the car got: same control, same places.
        internal static int CopyPart(Transform fromHost, Transform toHost, pickupable toPart)
        {
            int n = 0;
            foreach (Transform h in fromHost)
            {
                if (!h.name.StartsWith(Marker + "s:")) continue;
                var copy = Object.Instantiate(h.gameObject, toHost, false);
                copy.name = h.name;
                foreach (var ls in copy.GetComponentsInChildren<layerScript>(true)) { if (toPart && toPart.cols != null) toPart.cols.Add(ls); n++; }
            }
            return n;
        }

        private static bool Skipped(MeshFilter mf)
        {
            string n = mf.name.ToLowerInvariant();
            foreach (var s in Skip) if (n.Contains(s)) return true;
            if (n.StartsWith("headlight movable") && !n.Contains("body")) return true;   // the lamp works inside the pop-up cover
            var mr = mf.GetComponent<MeshRenderer>();
            foreach (var m in mr.sharedMaterials) if (m && (m.name.Contains("GrassDisplacement") || m.name.Contains("TestMat"))) return true;
            return false;
        }

        // one mesh -> its panels, under host; returns the number made, -1 if the mesh could not be read
        private static int Make(MeshFilter mf, Transform host, Transform frame, int layer, float thick, pickupable part, Func<Vector3, bool> leaveOpen, Stats st, Shape shape, float floor = float.NegativeInfinity)
        {
            if (!Read(mf.sharedMesh, out var verts, out var tris, out string why))
            { st.Failed++; if (st.FirstFail == null) st.FirstFail = mf.name + ": " + why; return -1; }
            shape.For(mf.transform);
            var toWorld = mf.transform.localToWorldMatrix;
            var w = new Vector3[verts.Length];
            for (int i = 0; i < w.Length; i++) w[i] = toWorld.MultiplyPoint3x4(verts[i]);
            int made = 0;
            var holder = host.Find(Marker + "s:" + mf.name);
            var patches = Patches(w, tris, out var nbr);
            var kept = new List<Patch>();
            foreach (var patch in patches)
            {
                if (leaveOpen != null && leaveOpen(frame.InverseTransformPoint(patch.Centre))) continue;
                patch.Depth = shape.Depth(patch, thick);
                if (patch.Depth <= 0f) { st.Inner++; continue; }
                kept.Add(patch);
            }
            var cls = Class(mf.name);
            // a piece may not close an opening that is left open on purpose (the engine lid's middle): a merged group
            // around it whose outline would span its middle is refused
            Func<List<Vector3>, bool> veto = null;
            if (leaveOpen != null)
                veto = pts =>
                {
                    float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue, y1 = float.MinValue;
                    foreach (var q in pts) { var c = frame.InverseTransformPoint(q); x0 = Mathf.Min(x0, c.x); x1 = Mathf.Max(x1, c.x); z0 = Mathf.Min(z0, c.z); z1 = Mathf.Max(z1, c.z); y1 = Mathf.Max(y1, c.y); }
                    return y1 > 0.15f && x0 < -0.15f && x1 > 0.15f && z0 < -0.75f && z1 > -0.55f;
                };
            foreach (var g in Merge(kept, nbr, tris.Length / 3, w, cls, veto))
            {
                if (g.Area < (cls == Kind.Outside || cls == Kind.Glass ? MinArea : MinAreaTrim)) { st.Small++; continue; }
                if (!holder)
                {
                    holder = new GameObject(Marker + "s:" + mf.name).transform;
                    holder.gameObject.layer = layer;
                    holder.SetParent(host, false);
                }
                var mesh = Hull(g, w, holder, frame, floor);
                if (!mesh) continue;
                var go = new GameObject(Marker);
                go.layer = layer;
                go.transform.SetParent(holder, false);
                var mc = go.AddComponent<MeshCollider>();
                mc.convex = true;
                mc.sharedMesh = mesh;
                if (part)
                {
                    var ls = go.AddComponent<layerScript>();
                    if (part.cols != null) part.cols.Add(ls);
                }
                made++;
            }
            st.Patches += kept.Count;
            st.Pieces += made;
            return made;
        }

        // ---- how deep a panel may go ----------------------------------------------------------------------------------
        // The meshes are skins: many panels are drawn twice (the outside, and the inside facing the cavity behind it).
        // A panel goes `thick` deep under a surface that faces open air; one that faces into the body (an inner skin)
        // goes only as deep as the next surface behind it, so it never pokes out through the outer skin. The test runs
        // on temporary copies of the whole object's meshes (on a layer nothing else uses), removed right after.
        internal sealed class Shape : IDisposable
        {
            private readonly List<GameObject> gos = new List<GameObject>();
            private readonly List<(Transform src, Collider col)> map = new List<(Transform, Collider)>();
            private readonly List<GameObject[][]> selectors = new List<GameObject[][]>();
            private readonly List<Mesh> meshes = new List<Mesh>();
            private readonly int mask;
            private readonly bool backfaces;
            // the spaces that stay open (car space): the cabin, the frunk and the engine bay, as their storage boxes measure
            private readonly Transform frame;
            private static readonly Data.MountBox[] open = Data.Mounts.Where(m => m.Mount.StartsWith("PassengerMount") || m.Mount == "TrunkMount" || m.Mount == "EngineMount").ToArray();

            // how far a ray (world) runs before it enters one of the open spaces
            private float ToOpenSpace(Vector3 o, Vector3 d)
            {
                if (!frame) return float.MaxValue;
                float best = float.MaxValue;
                var oc = frame.InverseTransformPoint(o); var dc = frame.InverseTransformDirection(d);
                foreach (var m in open)
                {
                    var inv = Quaternion.Inverse(Quaternion.Euler(m.Euler));
                    var lo = inv * (oc - m.Center); var ld = inv * dc;
                    float t0 = 0f, t1 = float.MaxValue; bool hit = true;
                    for (int k = 0; k < 3 && hit; k++)
                    {
                        float h = m.Size[k] * 0.5f;
                        if (Mathf.Abs(ld[k]) < 1e-6f) { if (Mathf.Abs(lo[k]) > h) hit = false; continue; }
                        float a = (-h - lo[k]) / ld[k], b = (h - lo[k]) / ld[k];
                        if (a > b) { var x = a; a = b; b = x; }
                        t0 = Mathf.Max(t0, a); t1 = Mathf.Min(t1, b);
                        if (t0 > t1) hit = false;
                    }
                    if (hit && t0 < best) best = t0;
                }
                return best;
            }

            internal Shape(Transform root)
            {
                frame = root;
                int layer = -1;
                for (int l = 31; l >= 8; l--) if (string.IsNullOrEmpty(LayerMask.LayerToName(l))) { layer = l; break; }
                mask = layer >= 0 ? 1 << layer : 0;
                backfaces = Physics.queriesHitBackfaces;
                if (layer < 0) return;
                foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mr = mf.GetComponent<MeshRenderer>();
                    if (!mf.sharedMesh || !mr) continue;
                    if (!Read(mf.sharedMesh, out var v, out var t, out _)) continue;
                    var m = new Mesh { indexFormat = v.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                    m.vertices = v; m.triangles = t; meshes.Add(m);
                    var go = new GameObject("Car11PanelShape") { layer = layer };
                    go.transform.SetPositionAndRotation(mf.transform.position, mf.transform.rotation);
                    go.transform.localScale = mf.transform.lossyScale;
                    var mc = go.AddComponent<MeshCollider>(); mc.sharedMesh = m;
                    gos.Add(go); map.Add((mf.transform, mc));
                }
                foreach (var rts in root.GetComponentsInChildren<randomTypeSelector>(true))
                    if (rts.tipusok != null) selectors.Add(rts.tipusok.Select(x => x.objects ?? new GameObject[0]).ToArray());
                Physics.SyncTransforms();
                Physics.queriesHitBackfaces = true;
            }

            // before a mesh's panels: the meshes of the random variants that can't show beside it are left out (a
            // mesh shared by all variants is tested against all of them: it may only go shallower, never stick out)
            internal void For(Transform mesh)
            {
                var hide = new List<Transform>();
                foreach (var sel in selectors)
                {
                    int mine = -1;
                    for (int i = 0; i < sel.Length && mine < 0; i++) foreach (var o in sel[i]) if (o && mesh.IsChildOf(o.transform)) { mine = i; break; }
                    if (mine < 0) continue;
                    for (int i = 0; i < sel.Length; i++) if (i != mine) foreach (var o in sel[i]) if (o) hide.Add(o.transform);
                }
                foreach (var (src, col) in map) col.enabled = !hide.Any(h => src.IsChildOf(h));
            }

            // An outside surface that faces sideways, forward, back or down (the nose, tail, flanks, sills, doors) is
            // filled back to the next surface behind it (a double skin's other sheet, within 1.5 cm, doesn't count),
            // at most MaxDepth: the body is solid there like the game's own boxes, so another car's corner can't push
            // through a thin sheet into the hollow behind it. Upward-facing outsides (roof, lids, rear deck) stay
            // Thick: what lies under them (the cabin, the frunk, the engine) stays open.
            internal float Depth(Patch p, float thick)
            {
                if (mask == 0) return thick;
                var n = p.Normal; var c = p.Centre;
                bool open = !Physics.Raycast(c + n * 0.003f, n, 0.5f, mask, QueryTriggerInteraction.Ignore);
                if (open)
                {
                    if (n.y > 0.5f || thick < Thick) return thick;   // tops and glass
                    float behind = MaxDepth + 0.01f;
                    foreach (var h in Physics.RaycastAll(c - n * 0.003f, -n, MaxDepth + 0.01f, mask, QueryTriggerInteraction.Ignore))
                        if (h.distance > Partner && h.distance < behind) behind = h.distance;
                    // never into the cabin, the frunk or the engine bay
                    float space = ToOpenSpace(c, -n);
                    float floor = Mathf.Min(thick, Mathf.Max(0.004f, space - 0.005f));
                    return Mathf.Clamp(Mathf.Min(behind, space) - 0.01f, floor, MaxDepth);
                }
                if (Physics.Raycast(c - n * 0.003f, -n, out var hit, thick + 0.01f, mask, QueryTriggerInteraction.Ignore))
                {
                    // the inner sheet of a double skin whose outer sheet faces open air: the outer sheet's solid panel
                    // already fills this place (0 = no panel)
                    if (hit.distance <= Partner && !Physics.Raycast(hit.point - n * 0.003f, -n, 0.5f, mask, QueryTriggerInteraction.Ignore))
                        return 0f;
                    return Mathf.Clamp(hit.distance - 0.002f, 0.004f, thick);
                }
                return thick;
            }

            public void Dispose()
            {
                Physics.queriesHitBackfaces = backfaces;
                foreach (var g in gos) Object.DestroyImmediate(g);
                foreach (var m in meshes) Object.DestroyImmediate(m);
                Physics.SyncTransforms();
            }
        }

        // a group's triangles and their copies as deep as each member patch goes (against its own facing), in holder space
        private static Mesh Hull(Group g, Vector3[] w, Transform holder, Transform frame, float floor)
        {
            var inv = holder.worldToLocalMatrix;
            var verts = new List<Vector3>(); var tri = new List<int>();
            foreach (var p in g.Members)
            {
                var idx = new Dictionary<int, int>();
                int start = verts.Count;
                var pts = new List<Vector3>();
                foreach (int t in p.Tris) foreach (int v in p.Corners(t)) if (!idx.ContainsKey(v)) { idx[v] = pts.Count; pts.Add(w[v]); }
                int n = pts.Count;
                var depth = -p.Normal * p.Depth;
                // clip to the floor height (car frame): a piece wholly under it isn't made, the rest is flattened onto it
                Vector3 Clip(Vector3 q)
                {
                    if (floor == float.NegativeInfinity) return q;
                    var l = frame.InverseTransformPoint(q);
                    if (l.y >= floor) return q;
                    l.y = floor; return frame.TransformPoint(l);
                }
                if (floor != float.NegativeInfinity)
                {
                    float top = float.MinValue;
                    foreach (var q in pts) top = Mathf.Max(top, Mathf.Max(frame.InverseTransformPoint(q).y, frame.InverseTransformPoint(q + depth).y));
                    if (top < floor + 0.01f) { verts.RemoveRange(start, verts.Count - start); continue; }
                }
                for (int i = 0; i < n; i++) verts.Add(inv.MultiplyPoint3x4(Clip(pts[i])));
                for (int i = 0; i < n; i++) verts.Add(inv.MultiplyPoint3x4(Clip(pts[i] + depth)));
                foreach (int t in p.Tris)
                {
                    var c = p.Corners(t).Select(v => start + idx[v]).ToArray();
                    tri.Add(c[0]); tri.Add(c[1]); tri.Add(c[2]);
                    tri.Add(n + c[2]); tri.Add(n + c[1]); tri.Add(n + c[0]);
                }
            }
            if (verts.Count < 4) return null;
            var m = new Mesh { name = Marker, indexFormat = verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            m.SetVertices(verts); m.SetTriangles(tri, 0);
            m.RecalculateBounds();
            try { Physics.BakeMesh(m.GetInstanceID(), true); } catch (Exception e) { Plugin.Log.LogWarning("panel bake: " + e.Message); return null; }
            return m;
        }

        // ---- merging: fewer, larger pieces ------------------------------------------------------------------------------
        // Every collider of a moving car costs physics time each step, so neighbouring patches are joined into one piece
        // while their joint surface stays convex within a tolerance (no point of the group more than Tol outside any
        // member's plane: a convex piece over it then departs from the drawn surface by at most Tol), the members face
        // within 80 degrees of each other, the group is at most MergeDepth deep and every point of it lies inside every
        // member's slab (Ok), it fills 80 % of its own outline and it doesn't span an opening left open on purpose.
        // Tolerances by kind of surface (chosen by measuring fit against physics cost): the outside 5 cm (its underside
        // 12 cm), glass 1 cm, trim and frames 8 cm, cabin furnishings 15 cm.
        internal enum Kind { Outside, Glass, Trim, Interior }
        internal static float MergeDepth = 0.25f, MinAreaTrim = 0.12f;
        internal static Kind Class(string name)
        {
            string n = name.ToLowerInvariant();
            if (IsGlass(n)) return Kind.Glass;
            if (n.Contains("seat") || n.Contains("carpet") || n.Contains("console") || n.Contains("dashboard")) return Kind.Interior;
            if (n.Contains("black") || n.Contains("gap") || n.Contains("inner") || n.Contains("keret") || n.Contains("frame")) return Kind.Trim;
            return Kind.Outside;
        }
        internal static float TolOutside = 0.05f, TolDown = 0.12f, TolGlass = 0.01f, TolTrim = 0.08f, TolInterior = 0.15f, MergeAngle = 85f;
        private static float Tol(Kind k, Vector3 facing) => k == Kind.Interior ? TolInterior : k == Kind.Trim ? TolTrim : k == Kind.Glass ? TolGlass : facing.y < -0.6f ? TolDown : TolOutside;

        internal static float Coverage = 0.8f;

        // the area of the 2D convex hull of points (monotone chain)
        private static float HullArea(List<Vector2> pts)
        {
            var p = pts.Distinct().OrderBy(q => q.x).ThenBy(q => q.y).ToList();
            if (p.Count < 3) return 0f;
            float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
            var h = new List<Vector2>();
            foreach (var q in p) { while (h.Count >= 2 && Cross(h[h.Count - 2], h[h.Count - 1], q) <= 0) h.RemoveAt(h.Count - 1); h.Add(q); }
            int lower = h.Count + 1;
            for (int i = p.Count - 2; i >= 0; i--) { var q = p[i]; while (h.Count >= lower && Cross(h[h.Count - 2], h[h.Count - 1], q) <= 0) h.RemoveAt(h.Count - 1); h.Add(q); }
            h.RemoveAt(h.Count - 1);
            float area = 0f;
            for (int i = 0; i < h.Count; i++) { var a = h[i]; var b = h[(i + 1) % h.Count]; area += a.x * b.y - b.x * a.y; }
            return Mathf.Abs(area) * 0.5f;
        }

        internal sealed class Group
        {
            public readonly List<Patch> Members = new List<Patch>();
            public readonly List<Vector3> Points = new List<Vector3>(), Deep = new List<Vector3>();
            public Vector3 NSum; public float Area; public bool Alive = true; public int Root;
        }

        private static List<Group> Merge(List<Patch> ps, List<int>[] nbr, int nt, Vector3[] w, Kind kind, Func<List<Vector3>, bool> veto)
        {
            var owner = new int[nt]; for (int i = 0; i < nt; i++) owner[i] = -1;
            var gs = new List<Group>();
            for (int i = 0; i < ps.Count; i++)
            {
                var g = new Group { NSum = ps[i].Normal * ps[i].Area, Area = ps[i].Area, Root = i };
                g.Members.Add(ps[i]);
                var seen = new HashSet<int>();
                foreach (int t in ps[i].Tris) { owner[t] = i; foreach (int v in ps[i].Corners(t)) if (seen.Add(v)) { g.Points.Add(w[v]); g.Deep.Add(w[v] - ps[i].Normal * ps[i].Depth); } }
                gs.Add(g);
            }
            var adj = new List<HashSet<int>>();
            for (int i = 0; i < ps.Count; i++)
            {
                var a = new HashSet<int>();
                foreach (int t in ps[i].Tris) foreach (int u in nbr[t]) if (owner[u] >= 0 && owner[u] != i) a.Add(owner[u]);
                adj.Add(a);
            }
            var find = Enumerable.Range(0, gs.Count).ToArray();
            int Root(int i) { while (find[i] != i) { find[i] = find[find[i]]; i = find[i]; } return i; }
            float cosMax = Mathf.Cos(MergeAngle * Mathf.Deg2Rad);
            bool Ok(Group A, Group B)
            {
                var mean = (A.NSum + B.NSum).normalized;
                if (mean == Vector3.zero) return false;
                float tol = Mathf.Min(Tol(kind, A.NSum.normalized), Tol(kind, B.NSum.normalized));
                foreach (var p in A.Members.Concat(B.Members)) if (Vector3.Dot(p.Normal, mean) < cosMax) return false;
                float lo = float.MaxValue, hi = float.MinValue;
                foreach (var pt in A.Points.Concat(B.Points)) { float h = Vector3.Dot(pt, mean); lo = Mathf.Min(lo, h); hi = Mathf.Max(hi, h); }
                if (hi - lo > MergeDepth) return false;
                if (veto != null && veto(A.Points.Concat(B.Points).ToList())) return false;
                // every point of the group, the deep ones included, inside every member's slab (from Tol outside its
                // surface to its own depth + Tol inside): the piece neither stands out of a member's surface nor reaches
                // deeper behind it than that member may go (a sill filled 8 cm deep beside a floor 2 cm deep would
                // otherwise join their deep faces straight across the footwells)
                foreach (var p in A.Members.Concat(B.Members))
                {
                    float back = -(p.Depth + tol);
                    foreach (var pt in A.Points.Concat(A.Deep).Concat(B.Points).Concat(B.Deep))
                    {
                        float h = Vector3.Dot(pt - p.Centre, p.Normal);
                        if (h > tol || h < back) return false;
                    }
                }
                // the joint surface must fill its own outline (seen along its facing): two flat panels on either side of an
                // opening (a wheel arch, a vent) are convex together, but one piece over both would close the opening
                var u = Vector3.Cross(mean, Mathf.Abs(mean.y) < 0.9f ? Vector3.up : Vector3.right).normalized; var v2 = Vector3.Cross(mean, u);
                var flat = A.Points.Concat(B.Points).Select(pt => new Vector2(Vector3.Dot(pt, u), Vector3.Dot(pt, v2))).ToList();
                float outline = HullArea(flat), covered = 0f;
                foreach (var p in A.Members.Concat(B.Members))
                    foreach (int t in p.Tris)
                    {
                        Vector3 a = w[p.Index[3 * t]], b = w[p.Index[3 * t + 1]], c = w[p.Index[3 * t + 2]];
                        covered += Mathf.Abs(Vector3.Dot(Vector3.Cross(b - a, c - a), mean)) * 0.5f;
                    }
                return outline <= 1e-6f || covered >= Coverage * outline;
            }
            var order = Enumerable.Range(0, gs.Count).OrderByDescending(i => gs[i].Area).ToList();
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (int i0 in order)
                {
                    int i = Root(i0); var A = gs[i];
                    if (!A.Alive) continue;
                    foreach (int j0 in adj[i].Select(Root).Distinct().Where(j => j != i).OrderByDescending(j => gs[j].Area).ToList())
                    {
                        int j = Root(j0); if (j == i) continue;
                        var B = gs[j];
                        if (!B.Alive || !Ok(A, B)) continue;
                        A.Members.AddRange(B.Members); A.Points.AddRange(B.Points); A.Deep.AddRange(B.Deep); A.NSum += B.NSum; A.Area += B.Area;
                        B.Alive = false; find[j] = i; adj[i].UnionWith(adj[j]); changed = true;
                    }
                }
            }
            return gs.Where(g => g.Alive).ToList();
        }

        // ---- patches: neighbouring triangles facing the same way, within Flat of one plane, at most MaxSize across ----
        internal sealed class Patch
        {
            public readonly List<int> Tris = new List<int>();
            public Vector3 Normal, Centre;
            public float Area, Depth;
            public int[] Index;
            public IEnumerable<int> Corners(int t) { yield return Index[3 * t]; yield return Index[3 * t + 1]; yield return Index[3 * t + 2]; }
        }

        private static List<Patch> Grow(Vector3[] w, int[] index, Vector3[] normal, float[] area, Vector3[] centre, List<int>[] nbr, bool[] done, List<int> order, float maxAngle, float maxSize, float flatTol)
        {
            float cosMax = Mathf.Cos(maxAngle * Mathf.Deg2Rad);
            var outl = new List<Patch>();
            var q = new Queue<int>();
            foreach (int seed in order)
            {
                if (done[seed]) continue;
                var p = new Patch { Index = index };
                Vector3 nsum = normal[seed] * area[seed], origin = centre[seed];
                var b = new Bounds(w[index[3 * seed]], Vector3.zero);
                foreach (int v in p.Corners(seed)) b.Encapsulate(w[v]);
                done[seed] = true; p.Tris.Add(seed);
                float asum = area[seed]; Vector3 csum = centre[seed] * area[seed];
                q.Clear(); foreach (int x in nbr[seed]) q.Enqueue(x);
                while (q.Count > 0)
                {
                    int t = q.Dequeue();
                    if (done[t] || area[t] <= 1e-9f) continue;
                    var nAvg = nsum.normalized;
                    if (Vector3.Dot(normal[t], nAvg) < cosMax) continue;
                    bool flat = true;
                    var nb = b;
                    foreach (int v in p.Corners(t))
                    {
                        if (Mathf.Abs(Vector3.Dot(w[v] - origin, nAvg)) > flatTol) { flat = false; break; }
                        nb.Encapsulate(w[v]);
                    }
                    if (!flat) continue;
                    var sz = nb.size;
                    if (Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z)) > maxSize) continue;
                    done[t] = true; p.Tris.Add(t); b = nb;
                    nsum += normal[t] * area[t]; asum += area[t]; csum += centre[t] * area[t];
                    foreach (int x in nbr[t]) if (!done[x]) q.Enqueue(x);
                }
                p.Normal = nsum.normalized; p.Centre = csum / asum; p.Area = asum;
                outl.Add(p);
            }
            return outl;
        }

        internal static List<Patch> Patches(Vector3[] w, int[] index) => Patches(w, index, out _);

        internal static List<Patch> Patches(Vector3[] w, int[] index, out List<int>[] neighbours)
        {
            int nt = index.Length / 3;
            var normal = new Vector3[nt]; var area = new float[nt]; var centre = new Vector3[nt];
            for (int t = 0; t < nt; t++)
            {
                Vector3 a = w[index[3 * t]], b = w[index[3 * t + 1]], c = w[index[3 * t + 2]];
                var cr = Vector3.Cross(b - a, c - a);
                area[t] = cr.magnitude * 0.5f;
                normal[t] = area[t] > 1e-9f ? cr.normalized : Vector3.zero;
                centre[t] = (a + b + c) / 3f;
            }
            // welded corners (vertices split at seams share a position) -> triangles sharing an edge
            var weld = new Dictionary<long, int>();
            var wid = new int[w.Length];
            for (int i = 0; i < w.Length; i++)
            {
                long k = ((long)Mathf.RoundToInt(w[i].x * 2000f) * 73856093L) ^ ((long)Mathf.RoundToInt(w[i].y * 2000f) * 19349663L) ^ ((long)Mathf.RoundToInt(w[i].z * 2000f) * 83492791L);
                if (!weld.TryGetValue(k, out int id)) { id = weld.Count; weld[k] = id; }
                wid[i] = id;
            }
            var edges = new Dictionary<long, List<int>>();
            for (int t = 0; t < nt; t++)
                for (int e = 0; e < 3; e++)
                {
                    int u = wid[index[3 * t + e]], v = wid[index[3 * t + (e + 1) % 3]];
                    if (u == v) continue;
                    long key = u < v ? ((long)u << 32) | (uint)v : ((long)v << 32) | (uint)u;
                    if (!edges.TryGetValue(key, out var l)) edges[key] = l = new List<int>(2);
                    l.Add(t);
                }
            var nbr = new List<int>[nt];
            for (int t = 0; t < nt; t++) nbr[t] = new List<int>(3);
            foreach (var l in edges.Values) for (int i = 0; i < l.Count; i++) for (int j = 0; j < l.Count; j++) if (i != j) nbr[l[i]].Add(l[j]);
            neighbours = nbr;

            var done = new bool[nt];
            var order = Enumerable.Range(0, nt).Where(t => area[t] > 1e-9f).OrderByDescending(t => area[t]).ToList();
            // flat panels first; what stays small (rounded edges, fillets) is grouped again with looser limits: a small
            // curved strip makes one convex piece that departs little from it
            var first = Grow(w, index, normal, area, centre, nbr, done, order, MaxAngle, MaxSize, Flat);
            var outl = new List<Patch>();
            foreach (var p in first)
                if (p.Area >= Keep) outl.Add(p);
                else foreach (int t in p.Tris) done[t] = false;
            foreach (var p in Grow(w, index, normal, area, centre, nbr, done, order, MaxAngle2, MaxSize2, Flat2)) outl.Add(p);
            outl.RemoveAll(p => p.Area < 1e-6f);   // the size floor comes after merging
            return outl;
        }

        // ---- reading a mesh the game doesn't keep in memory ----------------------------------------------------------
        private static readonly Dictionary<Mesh, (Vector3[], int[])> cache = new Dictionary<Mesh, (Vector3[], int[])>();

        internal static bool Read(Mesh m, out Vector3[] verts, out int[] tris, out string why)
        {
            why = "";
            if (cache.TryGetValue(m, out var c)) { verts = c.Item1; tris = c.Item2; return true; }
            verts = null; tris = null;
            try
            {
                if (m.isReadable) { verts = m.vertices; tris = m.triangles; }
                else
                {
                    verts = GpuVerts(m, out why);
                    if (verts != null) tris = GpuTris(m, out why);
                }
            }
            catch (Exception e) { why = e.GetType().Name + ": " + e.Message; verts = null; tris = null; }
            if (verts == null || tris == null || tris.Length < 3) { if (why == "") why = "empty"; return false; }
            cache[m] = (verts, tris);
            return true;
        }

        private static Vector3[] GpuVerts(Mesh m, out string why)
        {
            why = "";
            if (!m.HasVertexAttribute(VertexAttribute.Position)) { why = "no positions"; return null; }
            int stream = m.GetVertexAttributeStream(VertexAttribute.Position);
            int off = m.GetVertexAttributeOffset(VertexAttribute.Position);
            if (m.GetVertexAttributeFormat(VertexAttribute.Position) != VertexAttributeFormat.Float32 || m.GetVertexAttributeDimension(VertexAttribute.Position) < 3)
            { why = "positions not float3"; return null; }
            using (var gb = m.GetVertexBuffer(stream))
            {
                if (gb == null) { why = "no vertex buffer"; return null; }
                int stride = gb.stride, count = Math.Min(gb.count, m.vertexCount);
                var data = new float[gb.count * stride / 4];
                gb.GetData(data);
                int s4 = stride / 4, o4 = off / 4;
                var vs = new Vector3[count];
                bool any = false;
                for (int i = 0; i < count; i++) { vs[i] = new Vector3(data[i * s4 + o4], data[i * s4 + o4 + 1], data[i * s4 + o4 + 2]); any |= vs[i] != Vector3.zero; }
                if (!any) { why = "vertex buffer read back empty"; return null; }
                return vs;
            }
        }

        private static int[] GpuTris(Mesh m, out string why)
        {
            why = "";
            using (var gb = m.GetIndexBuffer())
            {
                if (gb == null) { why = "no index buffer"; return null; }
                int count = gb.count; bool u16 = m.indexFormat == IndexFormat.UInt16;
                var all = new int[count];
                if (u16) { var sh = new ushort[count]; gb.GetData(sh); for (int i = 0; i < count; i++) all[i] = sh[i]; }
                else { var ui = new uint[count]; gb.GetData(ui); for (int i = 0; i < count; i++) all[i] = (int)ui[i]; }
                var outl = new List<int>(count);
                for (int s = 0; s < m.subMeshCount; s++)
                {
                    var sd = m.GetSubMesh(s);
                    if (sd.topology != MeshTopology.Triangles) continue;
                    for (int i = 0; i < sd.indexCount; i++)
                    {
                        outl.Add(all[sd.indexStart + i] + sd.baseVertex);
                    }
                }
                return outl.ToArray();
            }
        }
    }
}
