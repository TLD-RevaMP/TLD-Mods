using System.Collections.Generic;
using UnityEngine;

namespace CarUpgrades
{
    /// Simple procedural meshes for the mod's own parts: solids of revolution, pipes along paths with real bends, boxes.
    /// Every surface is closed and wound outward (Unity culls back faces): a pipe has its wall's outside and inside
    /// and an annular lip at each open end, so it looks solid from every side. Every mesh gets UVs in metres scaled to
    /// the game textures' real-world repeat (UvTile) and tangents, so the game's albedo/normal/metallic maps tile and
    /// shade properly on the parts.
    public static class Meshes
    {
        /// The winding convention, checked in the game (M1 probe `cup meshtest`): true flips every triangle.
        public static bool Flip;
        /// One texture repeat per 35 cm of surface: the same density the game's own car parts use at their size.
        public const float UvTile = 0.35f;
        static Vector2 Uv(float u, float v) => new Vector2(u, v);

        sealed class B
        {
            public readonly List<Vector3> V = new List<Vector3>(); public readonly List<Vector3> Nn = new List<Vector3>();
            public readonly List<Vector2> Uvs = new List<Vector2>(); public readonly List<int> T = new List<int>();
            public int Add(Vector3 v, Vector3 n, Vector2 uv) { V.Add(v); Nn.Add(n); Uvs.Add(uv); return V.Count - 1; }
            public void Tri(int a, int b, int c) { T.Add(a); if (Flip) { T.Add(c); T.Add(b); } else { T.Add(b); T.Add(c); } }
            public Mesh Mesh()
            {
                var m = new Mesh { indexFormat = V.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
                m.SetVertices(V); m.SetNormals(Nn); m.SetUVs(0, Uvs); m.SetTriangles(T, 0);
                m.RecalculateTangents(); m.RecalculateBounds(); return m;
            }
        }

        /// A ring of `seg` points round `c` in the plane of (u, w), radius r.
        static Vector3 Ring(Vector3 c, Vector3 u, Vector3 w, float r, int i, int seg, out Vector3 dir)
        {
            float a = i * Mathf.PI * 2f / seg; dir = u * Mathf.Cos(a) + w * Mathf.Sin(a); return c + dir * r;
        }

        /// A solid of revolution about +Y from a profile of (radius, height) points, closed with flat caps where the
        /// profile starts or ends off the axis. UVs: around the circumference and along the profile, in metres.
        public static Mesh Lathe(IList<Vector2> prof, int seg = 24, bool caps = true)
        {
            var b = new B();
            float dist = 0f;
            for (int i = 0; i < prof.Count - 1; i++)
            {
                Vector2 p0 = prof[i], p1 = prof[i + 1];
                var e = p1 - p0; var n2 = new Vector2(e.y, -e.x).normalized;   // outward in (r, y) for a profile going up
                float len = e.magnitude;
                float avgR = (p0.x + p1.x) * 0.5f;
                float reps = Mathf.Max(1f, Mathf.Round(2f * Mathf.PI * avgR / UvTile));
                int baseIdx = b.V.Count;
                for (int s = 0; s <= seg; s++)
                {
                    float a = s * Mathf.PI * 2f / seg; var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                    var n = (d * n2.x + Vector3.up * n2.y).normalized;
                    float u = (float)s / seg * reps;
                    b.Add(d * p0.x + Vector3.up * p0.y, n, Uv(u, dist / UvTile));
                    b.Add(d * p1.x + Vector3.up * p1.y, n, Uv(u, (dist + len) / UvTile));
                }
                for (int s = 0; s < seg; s++) { int a0 = baseIdx + s * 2; b.Tri(a0, a0 + 1, a0 + 2); b.Tri(a0 + 1, a0 + 3, a0 + 2); }
                dist += len;
            }
            if (caps) { Cap(b, prof[0], false, seg); Cap(b, prof[prof.Count - 1], true, seg); }
            return b.Mesh();
        }

        static void Cap(B b, Vector2 p, bool top, int seg)
        {
            if (p.x < 1e-4f) return;
            var n = top ? Vector3.up : Vector3.down; int c = b.Add(Vector3.up * p.y, n, Vector2.zero); int s0 = b.V.Count;
            for (int s = 0; s <= seg; s++)
            {
                float a = s * Mathf.PI * 2f / seg;
                var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                b.Add(new Vector3(d.x * p.x, p.y, d.z * p.x), n, Uv(d.x * p.x / UvTile, d.z * p.x / UvTile));
            }
            for (int s = 0; s < seg; s++) { if (top) b.Tri(c, s0 + s, s0 + s + 1); else b.Tri(c, s0 + s + 1, s0 + s); }
        }

        public static Mesh Cylinder(float r, float h, int seg = 20) => Lathe(new[] { new Vector2(0, 0), new Vector2(r, 0), new Vector2(r, h), new Vector2(0, h) }, seg);

        /// A pipe of outer radius r and wall `wall` along a path (local frames carried along without twisting); both ends
        /// open with a lip. Set `closed` to cap the ends instead (a solid rod or hose). UVs follow length and circumference.
        public static Mesh Pipe(IList<Vector3> path, float r, float wall = 0.004f, int seg = 14, bool closed = false)
        {
            var b = new B(); int n = path.Count;
            var us = new Vector3[n]; var ws = new Vector3[n]; var fs = new Vector3[n]; var dist = new float[n];
            for (int i = 0; i < n; i++) fs[i] = (path[Mathf.Min(i + 1, n - 1)] - path[Mathf.Max(i - 1, 0)]).normalized;
            for (int i = 1; i < n; i++) dist[i] = dist[i - 1] + (path[i] - path[i - 1]).magnitude;
            var u0 = Vector3.Cross(fs[0], Mathf.Abs(fs[0].y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            for (int i = 0; i < n; i++)
            {
                if (i > 0) u0 = Vector3.ProjectOnPlane(us[i - 1], fs[i]).normalized;   // parallel transport: no twist
                us[i] = u0; ws[i] = Vector3.Cross(fs[i], u0).normalized;
            }
            float ri = Mathf.Max(0.001f, r - wall);
            for (int layer = 0; layer < (closed ? 1 : 2); layer++)
            {
                float rr = layer == 0 ? r : ri; bool inside = layer == 1;
                float reps = Mathf.Max(1f, Mathf.Round(2f * Mathf.PI * rr / UvTile));
                int start = b.V.Count;
                for (int i = 0; i < n; i++)
                    for (int s = 0; s <= seg; s++)
                    {
                        var p = Ring(path[i], us[i], ws[i], rr, s, seg, out var d);
                        b.Add(p, inside ? -d : d, Uv((float)s / seg * reps, dist[i] / UvTile));
                    }
                for (int i = 0; i < n - 1; i++)
                    for (int s = 0; s < seg; s++)
                    {
                        int a = start + i * (seg + 1) + s, c = a + seg + 1;
                        if (!inside) { b.Tri(a, a + 1, c); b.Tri(a + 1, c + 1, c); } else { b.Tri(a, c, a + 1); b.Tri(a + 1, c, c + 1); }
                    }
            }
            for (int end = 0; end < 2; end++)
            {
                int i = end == 0 ? 0 : n - 1; var nn = end == 0 ? -fs[0] : fs[n - 1];
                if (closed)
                {
                    int c = b.Add(path[i], nn, Vector2.zero), s0 = b.V.Count;
                    for (int s = 0; s <= seg; s++) { var p = Ring(path[i], us[i], ws[i], r, s, seg, out var d); b.Add(p, nn, Uv(d.magnitude > 0 ? Vector3.Dot(d, us[i]) * r / UvTile : 0f, d.magnitude > 0 ? Vector3.Dot(d, ws[i]) * r / UvTile : 0f)); }
                    // facing out of the pipe (12-20: these were inside-out, so a capped end looked open from outside)
                    for (int s = 0; s < seg; s++) { if (end == 0) b.Tri(c, s0 + s + 1, s0 + s); else b.Tri(c, s0 + s, s0 + s + 1); }
                }
                else
                {
                    int s0 = b.V.Count;
                    for (int s = 0; s <= seg; s++)
                    {
                        Ring(path[i], us[i], ws[i], r, s, seg, out var d);
                        float dx = Vector3.Dot(d, us[i]), dz = Vector3.Dot(d, ws[i]);
                        b.Add(Ring(path[i], us[i], ws[i], r, s, seg, out _), nn, Uv(dx * r / UvTile, dz * r / UvTile));
                        b.Add(Ring(path[i], us[i], ws[i], ri, s, seg, out _), nn, Uv(dx * ri / UvTile, dz * ri / UvTile));
                    }
                    for (int s = 0; s < seg; s++)
                    {
                        int a = s0 + s * 2;
                        if (end == 0) { b.Tri(a, a + 1, a + 2); b.Tri(a + 1, a + 3, a + 2); } else { b.Tri(a, a + 2, a + 1); b.Tri(a + 1, a + 2, a + 3); }
                    }
                }
            }
            return b.Mesh();
        }

        /// A path through the given points with each corner rounded to `bend` radius (straight runs and circular arcs).
        public static List<Vector3> Route(IList<Vector3> pts, float bend, float step = 0.012f)
        {
            var o = new List<Vector3> { pts[0] };
            for (int i = 1; i < pts.Count - 1; i++)
            {
                Vector3 a = pts[i - 1], p = pts[i], c = pts[i + 1];
                var d0 = (p - a).normalized; var d1 = (c - p).normalized;
                float ang = Vector3.Angle(d0, d1) * Mathf.Deg2Rad;
                if (ang < 1e-3f) { o.Add(p); continue; }
                float t = Mathf.Min(bend * Mathf.Tan(ang * 0.5f), Mathf.Min((p - a).magnitude, (c - p).magnitude) * 0.5f);
                Vector3 s = p - d0 * t, e = p + d1 * t;
                Line(o, o[o.Count - 1], s, step);
                int k = Mathf.Max(4, Mathf.CeilToInt(ang * bend / step));
                for (int j = 1; j <= k; j++) { float u = j / (float)k; var q0 = Vector3.Lerp(s, p, u); var q1 = Vector3.Lerp(p, e, u); o.Add(Vector3.Lerp(q0, q1, u)); }
            }
            Line(o, o[o.Count - 1], pts[pts.Count - 1], step);
            return o;
        }

        static void Line(List<Vector3> o, Vector3 a, Vector3 b, float step)
        {
            int k = Mathf.Max(1, Mathf.CeilToInt((b - a).magnitude / (step * 4f)));
            for (int j = 1; j <= k; j++) o.Add(Vector3.Lerp(a, b, j / (float)k));
        }

        /// A block that tapers: `bx` × `bz` at the bottom (y 0) and `tx` × `tz` at the top (y h). Manifolds, scoops.
        public static Mesh Wedge(float bx, float bz, float tx, float tz, float h)
        {
            var b = new B(); Vector3 P(int sx, int sz, bool top) => new Vector3(sx * (top ? tx : bx) * 0.5f, top ? h : 0f, sz * (top ? tz : bz) * 0.5f);
            void Side(Vector3 a, Vector3 c, Vector3 d, Vector3 e, Vector3 toward) { var n = Vector3.Cross(c - a, d - a).normalized; if (Vector3.Dot(n, toward) < 0f) n = -n; Quad(b, a, c, d, e, n); }
            Side(P(1, -1, false), P(1, 1, false), P(1, 1, true), P(1, -1, true), Vector3.right); Side(P(-1, -1, false), P(-1, 1, false), P(-1, 1, true), P(-1, -1, true), Vector3.left);
            Side(P(-1, 1, false), P(1, 1, false), P(1, 1, true), P(-1, 1, true), Vector3.forward); Side(P(-1, -1, false), P(1, -1, false), P(1, -1, true), P(-1, -1, true), Vector3.back);
            Side(P(-1, -1, true), P(1, -1, true), P(1, 1, true), P(-1, 1, true), Vector3.up); Side(P(-1, -1, false), P(1, -1, false), P(1, 1, false), P(-1, 1, false), Vector3.down);
            return b.Mesh();
        }

        /// A toothed-belt loop round two pulleys in the xy plane, `width` along z.
        public static Mesh Belt(float x1, float y1, float r1, float x2, float y2, float r2, float width)
        {
            var o = new List<Vector3>(); var nn = new List<Vector3>(); Vector2 a = new Vector2(x1, y1), c = new Vector2(x2, y2), d = (c - a).normalized;
            float dist = (c - a).magnitude, lean = Mathf.Acos(Mathf.Clamp((r1 - r2) / dist, -1f, 1f)), dir = Mathf.Atan2(d.y, d.x); const int k = 14;
            for (int i = 0; i <= k; i++) { float g = Mathf.Lerp(dir + lean, dir + 2f * Mathf.PI - lean, i / (float)k); var u = new Vector3(Mathf.Cos(g), Mathf.Sin(g)); o.Add(new Vector3(a.x, a.y) + u * r1); nn.Add(u); }
            for (int i = 0; i <= k; i++) { float g = Mathf.Lerp(dir - lean, dir + lean, i / (float)k); var u = new Vector3(Mathf.Cos(g), Mathf.Sin(g)); o.Add(new Vector3(c.x, c.y) + u * r2); nn.Add(u); }
            var b = new B(); const float thick = 0.005f; var w = Vector3.forward * width * 0.5f;
            for (int i = 0; i < o.Count; i++)
            {
                int j = (i + 1) % o.Count; Vector3 p = o[i], q = o[j], pn = nn[i], qn = nn[j], m = (pn + qn).normalized;
                Quad(b, p + pn * thick - w, q + qn * thick - w, q + qn * thick + w, p + pn * thick + w, m); Quad(b, p - w, q - w, q + w, p + w, -m);
                Quad(b, p + w, q + w, q + qn * thick + w, p + pn * thick + w, Vector3.forward); Quad(b, p - w, q - w, q + qn * thick - w, p + pn * thick - w, Vector3.back);
            }
            return b.Mesh();
        }

        public static Mesh Box(Vector3 size)
        {
            var b = new B(); var h = size * 0.5f;
            foreach (var n in new[] { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back })
            {
                var u = Vector3.Cross(n, Mathf.Abs(n.y) > 0.5f ? Vector3.forward : Vector3.up); var w = Vector3.Cross(n, u);
                Vector3 c = Vector3.Scale(n, h), du = Vector3.Scale(u, h), dw = Vector3.Scale(w, h);
                float hu = du.magnitude / UvTile, hw = dw.magnitude / UvTile;
                int a = b.Add(c - du - dw, n, Uv(-hu, -hw)), b1 = b.Add(c + du - dw, n, Uv(hu, -hw)), c1 = b.Add(c + du + dw, n, Uv(hu, hw)), d = b.Add(c - du + dw, n, Uv(-hu, hw));
                b.Tri(a, b1, c1); b.Tri(a, c1, d);
            }
            return b.Mesh();
        }

        /// A solid annular sector about +Y: radius rIn..rOut, height y0..y1, angles a0..a1 in degrees measured from
        /// +Z toward +X. Used for brake calipers that wrap an arc of the disc.
        public static Mesh Arc(float rIn, float rOut, float y0, float y1, float a0, float a1, int seg = 16)
        {
            var b = new B(); int steps = Mathf.Max(1, seg);
            Vector3 D(float deg) { float a = deg * Mathf.Deg2Rad; return new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)); }
            Vector3 T(float deg) { float a = deg * Mathf.Deg2Rad; return new Vector3(Mathf.Cos(a), 0f, -Mathf.Sin(a)); }
            for (int s = 0; s < steps; s++)
            {
                float da0 = Mathf.Lerp(a0, a1, (float)s / steps), da1 = Mathf.Lerp(a0, a1, (float)(s + 1) / steps);
                Vector3 d0 = D(da0), d1 = D(da1);
                Quad(b, d0 * rOut + Vector3.up * y0, d0 * rOut + Vector3.up * y1, d1 * rOut + Vector3.up * y1, d1 * rOut + Vector3.up * y0, (d0 + d1).normalized);
                Quad(b, d0 * rIn + Vector3.up * y0, d1 * rIn + Vector3.up * y0, d1 * rIn + Vector3.up * y1, d0 * rIn + Vector3.up * y1, -(d0 + d1).normalized);
                Quad(b, d0 * rIn + Vector3.up * y1, d0 * rOut + Vector3.up * y1, d1 * rOut + Vector3.up * y1, d1 * rIn + Vector3.up * y1, Vector3.up);
                Quad(b, d0 * rIn + Vector3.up * y0, d1 * rIn + Vector3.up * y0, d1 * rOut + Vector3.up * y0, d0 * rOut + Vector3.up * y0, Vector3.down);
            }
            Vector3 e0 = D(a0), e1 = D(a1);
            Quad(b, e0 * rIn + Vector3.up * y0, e0 * rOut + Vector3.up * y0, e0 * rOut + Vector3.up * y1, e0 * rIn + Vector3.up * y1, -T(a0));
            Quad(b, e1 * rIn + Vector3.up * y0, e1 * rOut + Vector3.up * y0, e1 * rOut + Vector3.up * y1, e1 * rIn + Vector3.up * y1, T(a1));
            return b.Mesh();
        }

        static void Quad(B b, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 n)
        {
            if (Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), n) < 0f) { var p = p1; p1 = p3; p3 = p; }
            bool flat = Mathf.Abs(n.y) > 0.6f;   // seen from above: x and z, or the texture smears into stripes
            Vector2 U(Vector3 p) => flat ? Uv(p.x / UvTile, p.z / UvTile) : Uv((p.x + p.z) / UvTile, p.y / UvTile);
            int i0 = b.Add(p0, n, U(p0)), i1 = b.Add(p1, n, U(p1)), i2 = b.Add(p2, n, U(p2)), i3 = b.Add(p3, n, U(p3));
            b.Tri(i0, i1, i2); b.Tri(i0, i2, i3);
        }

        /// A coil spring (closed wire) of `turns` turns round +Y from y0 to y1.
        public static Mesh Helix(float coilR, float wireR, float y0, float y1, int turns)
        {
            var p = new List<Vector3>(); int k = turns * 20;
            for (int i = 0; i <= k; i++) { float a = i / 20f * Mathf.PI * 2f; p.Add(new Vector3(Mathf.Cos(a) * coilR, Mathf.Lerp(y0, y1, i / (float)k), Mathf.Sin(a) * coilR)); }
            return Pipe(p, wireR, 0f, 8, closed: true);
        }

        /// A hose clamp / coupler ring round a pipe at `at`, facing `dir`.
        public static Mesh Ring(float r, float width) => Lathe(new[] { new Vector2(r * 0.88f, -width * 0.5f), new Vector2(r, -width * 0.5f), new Vector2(r, width * 0.5f), new Vector2(r * 0.88f, width * 0.5f) }, 18);

        /// A material for the mod's parts from one of the game's own Standard materials (so lighting and fog match): its
        /// textures and maps stay on, only the colour/metallic/gloss are modulated.
        public static Material Mat(GameObject like, Color c, float metal, float gloss)
        {
            Material src = GameMaterials.FirstStandard(like);
            var m = src != null ? new Material(src) : new Material(Shader.Find("Standard"));
            if (m.HasProperty("_Color")) m.color = c;
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metal);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss);
            return m;
        }

        public static GameObject Part(Transform parent, Mesh mesh, Material m, Vector3 lp, Quaternion lr, string name = "part")
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false); go.transform.localPosition = lp; go.transform.localRotation = lr;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = m;
            return go;
        }
    }
}
