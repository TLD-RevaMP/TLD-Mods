using System.Collections.Generic;
using UnityEngine;

namespace CarTrailer
{
    /// Makes the Brakas tailgate ramp longer and gentler for normal cars (the 2026-12-21 playtest: too short and
    /// steep) and fills its width: the Brakas tailgate is hinged at the bottom of the bed's 18 degree rear wheel-track
    /// slope, 0.96 m long, with the hinge about 0.6 m over the ground, and its two wheel-strip colliders left an 0.8 m
    /// gap down the middle. The copied ramp (hinge and its rotatable use script kept, saving and player opening
    /// unchanged):
    ///  - the solid ramp colliders are lengthened and normalised: the main driving collider is exactly 3.0 m long
    ///    from the hinge, full bed width (1.70 m), 3 cm thick and centred on the hinge plane; the side rails match its
    ///    length; the duplicate narrow wheel strip is switched off;
    ///  - the visual door meshes are re-baked in the ramp's own (Rot) frame: the original Brakas door mesh sits at a
    ///    22 degree tilt and its own pivot/rotation made the old localScale stretch point the wrong way and stretch
    ///    only part of the diagonal, so in open state the visible door rose up while the collider went down. Now every
    ///    door mesh vertex is mapped from its own mesh axes directly onto the collider's box (hinge..free end, full
    ///    width, 3 cm thickness), so the visible surface is exactly the driven surface in closed and open states;
    ///  - the tail lamps/housings are kept as children of Rot (they turn with the door) and snapped flush against the
    ///    visible door's rear/tail face; the Brakas has them near its lower (hinge/tail) edge, not at the far tip;
    ///  - the open limit is 160 degrees (down 70), with a ground stop (RampGroundStop) that clamps it to the terrain:
    ///    flat ground still stops at ~101.5 degrees, a tilted trailer / slope lets it go farther down to the ground.
    internal static class RampBuilder
    {
        public const float CurrentLength = 0.96f;     // the Brakas tailgate collider's length (prefab dump, 270,0,0 box)
        public static float TargetLength = 3.0f;      // the hinge sits ~0.60 m over the ground, so ~11.5 degrees: low cars (Car 11, floor ~17 cm up) clear the crest
        public static float MaxOpenDegrees = 160f;    // ground stop normally ends near 101.5 (flat); slopes/tilt need more travel
        public static float FullWidth = 1.70f;
        public static float Thickness = 0.03f;
        public static bool Enabled = true;

        struct RotBox
        {
            public Vector3 Min, Max;
            public float Length => Max.z - Min.z;
            public float Width => Max.y - Min.y;
            public float Thick => Max.x - Min.x;
        }

        public static string Extend(GameObject ramp, Transform root)
        {
            if (ramp == null) return "no ramp";
            var rot = ramp.transform.Find("Rot");
            if (rot == null) rot = ramp.transform;
            float extra = Mathf.Max(0f, TargetLength - CurrentLength);
            if (!Enabled || extra <= 0f) return "ramp unchanged";
            Vector3 forward = rot.forward.normalized;
            Vector3 hinge = rot.position;

            BoxCollider main = null;
            var cols = rot.GetComponentsInChildren<BoxCollider>(true);
            foreach (var bc in cols) if (bc != null && bc.GetComponent<usablescript>() != null) { main = bc; break; }
            int extended = 0, disabled = 0;
            foreach (var bc in cols)
            {
                if (bc == null) continue;
                var size = bc.size;
                int longAxis = DominantAxis(size);
                float len = size[longAxis];
                if (len < 0.5f) continue;   // the two little latch boxes
                int second = SecondAxis(size, longAxis);
                bool isMain = bc == main;
                if (!isMain && size[second] > 0.25f) { bc.enabled = false; disabled++; continue; }   // the duplicate wheel strip
                // extend the free (top) end away from the hinge
                Vector3 axisWorld = bc.transform.TransformDirection(Axis(longAxis));
                Vector3 centerWorld = bc.transform.TransformPoint(bc.center);
                float dotAxis = Vector3.Dot(axisWorld, forward);
                float side = Vector3.Dot(centerWorld - hinge, forward);
                float sign = (dotAxis >= 0f ? 1f : -1f) * (side >= 0f ? 1f : -1f);
                size[longAxis] = len + extra;
                var c = bc.center; c[longAxis] += sign * extra * 0.5f; bc.center = c;
                // thickness: the thin axis
                int small = SmallestAxis(size);
                if (small != longAxis && size[small] < Thickness) size[small] = Thickness;
                bc.size = size;
                if (isMain)
                {
                    // widen the main driving collider to the full bed width, centred on the trailer's centre line
                    int wAxis = -1;
                    for (int k = 0; k < 3; k++) if (k != longAxis && k != small) wAxis = k;
                    if (wAxis < 0) wAxis = second;
                    Vector3 centerNow = bc.transform.TransformPoint(bc.center);
                    Vector3 localNow = root.InverseTransformPoint(centerNow);
                    Vector3 shiftWorld = root.right * (-localNow.x);
                    Vector3 shiftLocal = bc.transform.InverseTransformVector(shiftWorld);
                    var cc = bc.center; cc += shiftLocal; bc.center = cc;
                    bc.size = SetAxis(bc.size, wAxis, FullWidth);
                }
                extended++;
            }

            // Normalise the main collider exactly on the Rot frame, then keep the side rails the same length.
            if (main != null)
            {
                SetColliderRotBox(main, rot, new RotBox
                {
                    Min = new Vector3(-Thickness * 0.5f, -FullWidth * 0.5f, 0f),
                    Max = new Vector3(Thickness * 0.5f, FullWidth * 0.5f, TargetLength)
                });
            }
            foreach (var bc in cols)
            {
                if (bc == null || bc == main || !bc.enabled) continue;
                int la = DominantAxis(bc.size);
                if (bc.size[la] < 0.5f) continue;   // latch boxes stay
                Vector3 axisWorld = bc.transform.TransformDirection(Axis(la));
                if (Mathf.Abs(Vector3.Dot(axisWorld, rot.forward)) < 0.8f) continue;
                float len = Mathf.Max(0.01f, Mathf.Abs(Vector3.Dot(axisWorld, rot.forward)) * bc.size[la] * Mathf.Abs(bc.transform.lossyScale[la]));
                float k = TargetLength / len;
                bc.size = SetAxis(bc.size, la, bc.size[la] * k);
                Vector3 centerRot = rot.InverseTransformPoint(bc.transform.TransformPoint(bc.center));
                Vector3 desiredRot = new Vector3(centerRot.x, centerRot.y, TargetLength * 0.5f);
                Vector3 deltaWorld = rot.TransformDirection(desiredRot - centerRot);
                var c = bc.center; c += bc.transform.InverseTransformVector(deltaWorld); bc.center = c;
            }

            RotBox target = main != null ? RotBoundsOfBox(rot, main)
                : new RotBox { Min = new Vector3(-Thickness * 0.5f, -FullWidth * 0.5f, 0f), Max = new Vector3(Thickness * 0.5f, FullWidth * 0.5f, TargetLength) };

            int meshes = BakeDoorMeshes(rot, root, ramp, target, out int skipped);
            int deck = AddDeck(rot, ramp, target);
            int lamps = FlushLamps(rot, ramp, target);

            foreach (var u in ramp.GetComponentsInChildren<usablescript>(true))
                if (u != null && u.rotateAble) u.maxY = MaxOpenDegrees;

            usablescript use = null;
            foreach (var u in ramp.GetComponentsInChildren<usablescript>(true))
                if (u != null && u.rotateAble) { use = u; break; }
            var stop = rot.GetComponent<RampGroundStop>();
            if (stop == null) stop = rot.gameObject.AddComponent<RampGroundStop>();
            stop.UseScript = use;
            stop.RotT = rot;
            stop.HingeFrame = ramp.transform;
            stop.TrailerRoot = root;
            stop.Length = TargetLength;
            stop.LimitDegrees = 90f;

            return $"ramp {CurrentLength:F2}->{TargetLength:F2} m (+{extra:F2}), {extended} colliders ({disabled} duplicate off), "
                 + $"collider x[{target.Min.x:F3},{target.Max.x:F3}] y[{target.Min.y:F3},{target.Max.y:F3}] z[{target.Min.z:F3},{target.Max.z:F3}], "
                 + $"{meshes} door meshes baked ({skipped} skipped), deck {deck}, {lamps} lamp meshes flush, open limit {MaxOpenDegrees:F0} deg (ground stop)";
        }

        static int BakeDoorMeshes(Transform rot, Transform root, GameObject ramp, RotBox target, out int skipped)
        {
            int meshes = 0; skipped = 0;
            Vector3 rampDir = rot.forward.normalized;
            Vector3 widthDir = rot.up.normalized;
            Vector3 thickDir = rot.right.normalized;
            foreach (var mf in rot.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf == null || mf.sharedMesh == null) continue;
                string name = mf.name + " " + mf.sharedMesh.name;
                if (name.IndexOf("trailer door", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                var mesh = mf.sharedMesh;
                Bounds b = mesh.bounds;
                if (!mesh.isReadable) { skipped++; continue; }
                // which mesh-local axis is width, length (hinge->free) and thickness
                float[] wScore = new float[3], lScore = new float[3];
                for (int k = 0; k < 3; k++)
                {
                    Vector3 dir = mf.transform.TransformDirection(Axis(k));
                    wScore[k] = Mathf.Abs(Vector3.Dot(dir, widthDir)) * b.size[k];
                    lScore[k] = Mathf.Abs(Vector3.Dot(dir, rampDir)) * b.size[k];
                }
                int widthAxis = ArgMax(wScore, -1);
                int lengthAxis = ArgMax(lScore, widthAxis);
                int thickAxis = 3 - widthAxis - lengthAxis;
                if (widthAxis == lengthAxis || thickAxis == widthAxis || thickAxis == lengthAxis) { skipped++; continue; }
                float sw = Vector3.Dot(mf.transform.TransformDirection(Axis(widthAxis)), widthDir) >= 0f ? 1f : -1f;
                float sl = Vector3.Dot(mf.transform.TransformDirection(Axis(lengthAxis)), rampDir) >= 0f ? 1f : -1f;
                float st = Vector3.Dot(mf.transform.TransformDirection(Axis(thickAxis)), thickDir) >= 0f ? 1f : -1f;

                float wMin = sw > 0f ? b.min[widthAxis] : -b.max[widthAxis];
                float wMax = sw > 0f ? b.max[widthAxis] : -b.min[widthAxis];
                float lMin = sl > 0f ? b.min[lengthAxis] : -b.max[lengthAxis];
                float lMax = sl > 0f ? b.max[lengthAxis] : -b.min[lengthAxis];
                float tMin = st > 0f ? b.min[thickAxis] : -b.max[thickAxis];
                float tMax = st > 0f ? b.max[thickAxis] : -b.min[thickAxis];
                if (wMax - wMin < 1e-4f || lMax - lMin < 1e-4f || tMax - tMin < 1e-4f) { skipped++; continue; }
                if (lMax - lMin < 0.2f) { skipped++; continue; }

                float scaleW = (target.Max.y - target.Min.y) / (wMax - wMin);
                float scaleL = (target.Max.z - target.Min.z) / (lMax - lMin);
                float scaleT = (target.Max.x - target.Min.x) / (tMax - tMin);
                float offW = target.Min.y - scaleW * wMin;
                float offL = target.Min.z - scaleL * lMin;
                float offT = target.Min.x - scaleT * tMin;

                var srcV = mesh.vertices;
                var srcN = mesh.normals;
                var dstV = new Vector3[srcV.Length];
                for (int i = 0; i < srcV.Length; i++)
                {
                    Vector3 v = srcV[i];
                    float y = scaleW * (sw * v[widthAxis]) + offW;
                    float z = scaleL * (sl * v[lengthAxis]) + offL;
                    float x = scaleT * (st * v[thickAxis]) + offT;
                    dstV[i] = new Vector3(x, y, z);
                }
                Matrix4x4 linear = Matrix4x4.zero;
                linear[3, 3] = 1f;
                linear.SetColumn(widthAxis, new Vector4(0f, sw * scaleW, 0f, 0f));
                linear.SetColumn(lengthAxis, new Vector4(0f, 0f, sl * scaleL, 0f));
                linear.SetColumn(thickAxis, new Vector4(st * scaleT, 0f, 0f, 0f));
                Matrix4x4 normalMat = linear.inverse.transpose;
                bool flip = linear.determinant < 0f;

                var baked = Object.Instantiate(mesh);
                baked.name = mesh.name + "_ramp";
                baked.vertices = dstV;
                if (srcN != null && srcN.Length == srcV.Length)
                {
                    var dstN = new Vector3[srcN.Length];
                    for (int i = 0; i < srcN.Length; i++)
                    {
                        var n = normalMat.MultiplyVector(srcN[i]);
                        dstN[i] = n.sqrMagnitude > 1e-10f ? n.normalized : Vector3.up;
                    }
                    baked.normals = dstN;
                }
                if (flip)
                {
                    for (int s = 0; s < baked.subMeshCount; s++)
                    {
                        var tris = baked.GetTriangles(s);
                        for (int t = 0; t + 2 < tris.Length; t += 3) { int tmp = tris[t + 1]; tris[t + 1] = tris[t + 2]; tris[t + 2] = tmp; }
                        baked.SetTriangles(tris, s);
                    }
                }
                try { baked.RecalculateTangents(); } catch { }
                baked.RecalculateBounds();
                mf.transform.localPosition = Vector3.zero;
                mf.transform.localRotation = Quaternion.identity;
                mf.transform.localScale = Vector3.one;
                mf.sharedMesh = baked;
                meshes++;
            }
            return meshes;
        }

        /// A full-width deck plate filling the Brakas's centre gap (its original door mesh is two wheel rails with an
        /// 0.8 m opening; the driven collider is full width). 5 mm below the rail tops, same box length/width as the
        /// collider, so the visible ramp is a continuous surface in closed and open states.
        static int AddDeck(Transform rot, GameObject ramp, RotBox box)
        {
            var old = rot.Find("RampDeck");
            if (old != null) Object.DestroyImmediate(old.gameObject);
            Material mat = null;
            foreach (var mf in rot.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf == null || mf.name.IndexOf("trailer door", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                var r = mf.GetComponent<MeshRenderer>();
                if (r != null && r.sharedMaterial != null) { mat = r.sharedMaterial; break; }
            }
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "RampDeck";
            var col = go.GetComponent<Collider>();
            if (col != null) Object.DestroyImmediate(col);
            go.transform.SetParent(rot, false);
            go.layer = ramp.layer;
            float minX = box.Min.x + Mathf.Min(0.005f, box.Thick * 0.4f);
            go.transform.localPosition = new Vector3((minX + box.Max.x) * 0.5f, (box.Min.y + box.Max.y) * 0.5f, (box.Min.z + box.Max.z) * 0.5f);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = new Vector3(box.Max.x - minX, box.Max.y - box.Min.y, box.Max.z - box.Min.z);
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null && mat != null) mr.sharedMaterial = mat;
            return 1;
        }

        static int FlushLamps(Transform rot, GameObject ramp, RotBox door)
        {
            var frame = FindDeep(ramp.transform, "tail light frame");
            if (frame == null) return 0;
            var mf = frame.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return 0;
            Bounds b = mf.sharedMesh.bounds;
            float minX = float.MaxValue;
            for (int i = 0; i < 8; i++)
            {
                var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                float x = rot.InverseTransformPoint(frame.TransformPoint(corner)).x;
                if (x < minX) minX = x;
            }
            float deltaX = (door.Max.x - 0.002f) - minX;
            int moved = 0;
            foreach (var n in new[] { "tail light frame", "tail light trailer", "index trailer rear" })
            {
                var l = FindDeep(ramp.transform, n);
                if (l == null) continue;
                l.position += rot.right * deltaX;
                moved++;
            }
            return moved;
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t) { var f = FindDeep(c, name); if (f != null) return f; }
            return null;
        }

        static RotBox RotBoundsOfBox(Transform rot, BoxCollider bc)
        {
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (int i = 0; i < 8; i++)
            {
                var corner = bc.center + Vector3.Scale(bc.size * 0.5f, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var p = rot.InverseTransformPoint(bc.transform.TransformPoint(corner));
                min = Vector3.Min(min, p); max = Vector3.Max(max, p);
            }
            return new RotBox { Min = min, Max = max };
        }

        /// Sets a box collider's world box (in the Rot frame) to exactly `target` (axis-aligned in Rot local: x
        /// thickness, y width, z length); the collider transform itself is not moved (its children stay put).
        static void SetColliderRotBox(BoxCollider bc, Transform rot, RotBox target)
        {
            Vector3 currentCenter = rot.InverseTransformPoint(bc.transform.TransformPoint(bc.center));
            Vector3 desiredCenter = (target.Min + target.Max) * 0.5f;
            Vector3 deltaLocal = bc.transform.InverseTransformVector(rot.TransformDirection(desiredCenter - currentCenter));
            var center = bc.center + deltaLocal;
            // map each Rot axis to the collider's local axis with the largest projection
            float len = target.Length, wid = target.Width, thk = target.Thick;
            Vector3[] rotAxes = { Vector3.right, Vector3.up, Vector3.forward };
            float[] dims = { thk, wid, len };
            var size = bc.size;
            for (int r = 0; r < 3; r++)
            {
                Vector3 worldAxis = rot.TransformDirection(rotAxes[r]);
                int bestK = 0; float bestDot = -1f;
                for (int k = 0; k < 3; k++)
                {
                    float d = Mathf.Abs(Vector3.Dot(bc.transform.TransformDirection(Axis(k)), worldAxis));
                    if (d > bestDot) { bestDot = d; bestK = k; }
                }
                float localScale = bc.transform.lossyScale[bestK];
                if (Mathf.Abs(localScale) < 1e-5f) localScale = 1f;
                size[bestK] = dims[r] / Mathf.Abs(localScale);
            }
            bc.center = center;
            bc.size = size;
        }

        static int ArgMax(float[] v, int except)
        {
            int best = -1;
            for (int i = 0; i < v.Length; i++)
            {
                if (i == except) continue;
                if (best < 0 || v[i] > v[best]) best = i;
            }
            return best;
        }
        private static int DominantAxis(Vector3 v)
        {
            if (v.x >= v.y && v.x >= v.z) return 0;
            return v.y >= v.z ? 1 : 2;
        }
        private static int SecondAxis(Vector3 v, int not)
        {
            int a = -1, b = -1;
            for (int i = 0; i < 3; i++)
                if (i != not)
                {
                    if (a < 0 || v[i] > v[a]) { b = a; a = i; } else if (b < 0 || v[i] > v[b]) b = i;
                }
            return a;
        }
        private static int SmallestAxis(Vector3 v)
        {
            if (v.x <= v.y && v.x <= v.z) return 0;
            return v.y <= v.z ? 1 : 2;
        }
        private static Vector3 Axis(int i) => i == 0 ? Vector3.right : (i == 1 ? Vector3.up : Vector3.forward);
        private static Vector3 SetAxis(Vector3 v, int i, float val) { v[i] = val; return v; }
    }
}
