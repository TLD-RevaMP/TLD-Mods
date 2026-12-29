using System.Collections.Generic;
using UnityEngine;

namespace RoadSigns
{
    /// A fingerpost: a grey pole and, near its top, an arrow-shaped plate pointing into the side road, with a picture on
    /// each face (SignArt; each face's own, the tip on the reader's side). The game's Standard shader, lit like the world.
    public static class SignPost
    {
        /// The plate: length, height, its tip's length (as SignArt's outline: height 1 there), thickness; the pole.
        public const float L = 2.8f, H = L / (SignArt.Aspect + SignArt.Tip), TipM = SignArt.Tip * H, T = 0.04f, PoleH = 3.2f, PoleR = 0.06f, PlateY = 2.55f;
        /// An intersection board's height (a full rectangle of SignArt's picture aspect, no tip).
        public const float BoardH = L / SignArt.Aspect;
        static Material _metal, _rim;
        /// How much of a plate's picture it shows by itself.
        public static float Emission = 0.27f;   // as Retro.DayGlow

        /// The post at `foot` (world position on the ground), the plate along `dir` (flat, the way into the side road).
        /// leftFace: the picture a reader left of dir sees (the tip on their left), rightFace the other's; often the same.
        static Shader _shader;
        static Mesh _cylinder, _cube;
        static readonly Dictionary<Texture, Material> _faces = new Dictionary<Texture, Material>();

        /// A plate face's material for its picture: made once per picture (the pictures are cached by what they say).
        static Material Face(Texture t)
        {
            if (_faces.TryGetValue(t, out var m) && m != null) return m;
            m = new Material(_shader) { mainTexture = t };
            m.SetFloat("_Glossiness", 0.04f);
            // retroreflective-like: a little of the picture's own light, so a face in shadow (or under headlights at
            // night) still reads (a face lit from behind was near black, 2026-12-20)
            m.EnableKeyword("_EMISSION");
            m.SetTexture("_EmissionMap", t);
            m.SetColor("_EmissionColor", new Color(Emission, Emission, Emission));   // Retro sets each plate's own every frame
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            _faces[t] = m;
            return m;
        }

        static readonly Dictionary<SignLook, Material> _tips = new Dictionary<SignLook, Material>();
        /// The arrow tip's material: the plate colour with the border along its two slanted edges (as the body's
        /// picture, so the outline runs round the whole arrow; a tip all in the border colour was a black arrowhead on
        /// the white plates), lit like the pictures (Retro).
        static Material Tip(SignLook look)
        {
            if (_tips.TryGetValue(look, out var m) && m != null) return m;
            var tex = TipPicture(SignArt.PlateOf(look), SignArt.BorderOf(look));
            m = new Material(_shader) { mainTexture = tex };
            m.SetFloat("_Glossiness", 0.04f);
            m.EnableKeyword("_EMISSION");
            m.SetTexture("_EmissionMap", tex);
            m.SetColor("_EmissionColor", new Color(Emission, Emission, Emission));
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            _tips[look] = m;
            return m;
        }

        /// The tip's picture, in its own UVs (PlateMesh: the tip's base corners at u 0, v 0 and 1, its point at u 1,
        /// v 0.5); in plate heights the tip is SignArt.Tip long and 1 high, its border SignArt.BorderW wide.
        static Texture2D TipPicture(Color plate, Color border)
        {
            const int N = 128;
            var tex = new Texture2D(N, N, TextureFormat.RGB24, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            var px = new Color[N * N];
            float len = SignArt.Tip, w = SignArt.BorderW, edge = Mathf.Sqrt(len * len + 0.25f);
            for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++)
                {
                    float x = (i + 0.5f) / N * len, y = Mathf.Abs((j + 0.5f) / N - 0.5f);
                    // distance inside from the slanted edge through (0, 0.5) and (len, 0)
                    float d = (0.5f * len - 0.5f * x - len * y) / edge;
                    px[j * N + i] = Weather.On(Color.Lerp(border, plate, Mathf.Clamp01((d - w) * N / len + 0.5f)), x * 1.6f, (j + 0.5f) / N, d);
                }
            tex.SetPixels(px); tex.Apply(true, true);
            return tex;
        }

        /// A picture SignArt dropped: its material goes too.
        public static void Forget(Texture t) { if (t != null && _faces.TryGetValue(t, out var m)) { _faces.Remove(t); if (m != null) Object.Destroy(m); } }

        static void Init()
        {
            if (_shader != null) return;
            _shader = Shader.Find("Standard");
            _metal = new Material(_shader) { mainTexture = Weather.Metal, mainTextureScale = new Vector2(1f, 3f) }; _metal.SetFloat("_Glossiness", 0.12f); _metal.SetFloat("_Metallic", 0f);
            _rim = new Material(_shader) { mainTexture = Weather.Metal, mainTextureScale = new Vector2(2f, 1.25f) }; _rim.SetFloat("_Glossiness", 0.08f);
            // Unity's own cylinder and cube meshes, taken once (a primitive made per sign cost a mesh and a collider each)
            var c = GameObject.CreatePrimitive(PrimitiveType.Cylinder); _cylinder = c.GetComponent<MeshFilter>().sharedMesh; Object.Destroy(c);
            var b = GameObject.CreatePrimitive(PrimitiveType.Cube); _cube = b.GetComponent<MeshFilter>().sharedMesh; Object.Destroy(b);
        }

        static GameObject Part(string name, Transform parent, Mesh mesh, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        /// The post at `foot` (world position on the ground), the plate along `dir` (flat, the way into the side road).
        /// leftFace: the picture a reader left of dir sees (the tip on their left), rightFace the other's; often the same.
        public static GameObject Build(Vector3 foot, Vector3 dir, Texture leftFace, Texture rightFace, SignLook look)
        {
            Init();
            var go = new GameObject("RoadSign");
            go.transform.position = foot;
            dir.y = 0; dir.Normalize();
            go.transform.rotation = Quaternion.LookRotation(Vector3.Cross(dir, Vector3.up), Vector3.up);   // local x = dir, local z = left of dir

            var pole = Part("pole", go.transform, _cylinder, _metal);
            pole.transform.localScale = new Vector3(PoleR * 2, PoleH / 2, PoleR * 2);
            pole.transform.localPosition = new Vector3(0, PoleH / 2, 0);
            var cap = pole.AddComponent<CapsuleCollider>(); cap.radius = 0.5f; cap.height = 2f;

            // the plate starts just past the pole (a pole over its tail hid the route's shield, 2026-12-20)
            var bracket = Part("bracket", go.transform, _cube, _metal);
            bracket.transform.localScale = new Vector3(PoleR * 2 + 0.04f, 0.06f, 0.05f);
            bracket.transform.localPosition = new Vector3(PoleR + 0.01f, PlateY, 0);

            var plate = new GameObject("plate");
            plate.transform.SetParent(go.transform, false);
            plate.transform.localPosition = new Vector3(L / 2 + PoleR + 0.01f, PlateY, 0);
            plate.AddComponent<MeshFilter>().sharedMesh = PlateMesh();
            plate.AddComponent<MeshRenderer>().sharedMaterials = new[] { Face(leftFace), Face(rightFace), _rim, Tip(look) };
            var box = plate.AddComponent<BoxCollider>();
            box.size = new Vector3(L, H, T);
            var parts = go.AddComponent<SignParts>();
            parts.Pictures.Add(leftFace as RenderTexture); parts.Pictures.Add(rightFace as RenderTexture);
            return go;
        }

        /// The intersection board at `foot`, its face toward `facing` (toward the driver approaching the junction).
        /// frontFace is the picture the approaching driver reads (submesh 0, +z); the back is bare metal.
        public static GameObject BuildBoard(Vector3 foot, Vector3 facing, Texture frontFace)
        {
            Init();
            var go = new GameObject("RoadSign");
            go.transform.position = foot;
            facing.y = 0; facing.Normalize();
            go.transform.rotation = Quaternion.LookRotation(facing, Vector3.up);   // local z = facing, local x horizontal
            var pole = Part("pole", go.transform, _cylinder, _metal);
            pole.transform.localScale = new Vector3(PoleR * 2, PoleH / 2, PoleR * 2);
            pole.transform.localPosition = new Vector3(0, PoleH / 2, 0);
            var cap = pole.AddComponent<CapsuleCollider>(); cap.radius = 0.5f; cap.height = 2f;
            var bracket = Part("bracket", go.transform, _cube, _metal);
            bracket.transform.localScale = new Vector3(PoleR * 2 + 0.04f, 0.06f, 0.06f);
            bracket.transform.localPosition = new Vector3(0, PlateY, 0);
            var plate = new GameObject("plate");
            plate.transform.SetParent(go.transform, false);
            plate.transform.localPosition = new Vector3(0, PlateY, PoleR + 0.02f);
            plate.AddComponent<MeshFilter>().sharedMesh = BoardMesh();
            plate.AddComponent<MeshRenderer>().sharedMaterials = new[] { Face(frontFace), _rim, _rim };
            var box = plate.AddComponent<BoxCollider>();
            box.size = new Vector3(L, BoardH, T);
            var parts = go.AddComponent<SignParts>();
            parts.Pictures.Add(frontFace as RenderTexture);
            return go;
        }

        /// The big sign before an intersection, its face toward `facing`: BigL by BigH on two posts, its back bare metal.
        /// The posts go PostsDown below `foot`, so a slope beside the road leaves neither hanging.
        public const float BigL = 6.4f, BigH = BigL * SignArt.BigHpx / SignArt.BigWpx, BigY = 2.0f + BigH / 2f, PostsDown = 5f;
        public static GameObject BuildBig(Vector3 foot, Vector3 facing, Texture face)
        {
            Init();
            var go = new GameObject("RoadSign");
            go.transform.position = foot;
            facing.y = 0; facing.Normalize();
            go.transform.rotation = Quaternion.LookRotation(facing, Vector3.up);
            float top = BigY + BigH / 2f - 0.1f, len = top + PostsDown;
            foreach (float x in new[] { -BigL * 0.3f, BigL * 0.3f })
            {
                var pole = Part("pole", go.transform, _cylinder, _metal);
                pole.transform.localScale = new Vector3(0.2f, len / 2, 0.2f);
                pole.transform.localPosition = new Vector3(x, top - len / 2, 0);
                var cap = pole.AddComponent<CapsuleCollider>(); cap.radius = 0.5f; cap.height = 2f;
            }
            var plate = new GameObject("plate");
            plate.transform.SetParent(go.transform, false);
            plate.transform.localPosition = new Vector3(0, BigY, 0.1f + T / 2 + 0.01f);
            if (_bigBoard == null) _bigBoard = BoardMesh(BigL, BigH);
            plate.AddComponent<MeshFilter>().sharedMesh = _bigBoard;
            plate.AddComponent<MeshRenderer>().sharedMaterials = new[] { Face(face), _rim, _rim };
            plate.AddComponent<BoxCollider>().size = new Vector3(BigL, BigH, T);
            go.AddComponent<SignParts>().Pictures.Add(face as RenderTexture);
            return go;
        }

        /// A corner sign at `foot`, its face toward `facing`: the diamond and the speed plate under it on one pole.
        public const float CornerH = 1.95f, CornerW = CornerH * SignArt.CornerWpx / SignArt.CornerHpx, CornerY = 2.15f;
        public static GameObject BuildDiamond(Vector3 foot, Vector3 facing, Texture face)
        {
            Init();
            var go = new GameObject("RoadSign");
            go.transform.position = foot;
            facing.y = 0; facing.Normalize();
            go.transform.rotation = Quaternion.LookRotation(facing, Vector3.up);
            float top = CornerY + CornerH * 0.3f, len = top + 1.5f;   // (its foot well in the ground on a slope)
            var pole = Part("pole", go.transform, _cylinder, _metal);
            pole.transform.localScale = new Vector3(PoleR * 2, len / 2, PoleR * 2);
            pole.transform.localPosition = new Vector3(0, top - len / 2, 0);
            var cap = pole.AddComponent<CapsuleCollider>(); cap.radius = 0.5f; cap.height = 2f;
            var plate = new GameObject("plate");
            plate.transform.SetParent(go.transform, false);
            plate.transform.localPosition = new Vector3(0, CornerY, PoleR + T / 2 + 0.01f);
            if (_diamond == null) _diamond = DiamondMesh();
            plate.AddComponent<MeshFilter>().sharedMesh = _diamond;
            plate.AddComponent<MeshRenderer>().sharedMaterials = new[] { Face(face), _rim };
            plate.AddComponent<BoxCollider>().size = new Vector3(CornerW * 0.7f, CornerH, T);
            go.AddComponent<SignParts>().Pictures.Add(face as RenderTexture);
            return go;
        }

        static Mesh _diamond;
        /// The two plates cut out of the picture: the diamond (corners a little cut) and the speed plate; front, back, edges.
        static Mesh DiamondMesh()
        {
            float r = SignArt.CornerHalf, y = SignArt.CornerY, c = 0.05f * r, sw = SignArt.SpeedW, hz = T / 2;
            var shapes = new[]
            {
                new[] { new Vector2(-c, y - r), new Vector2(c, y - r), new Vector2(r, y - c), new Vector2(r, y + c), new Vector2(c, y + r), new Vector2(-c, y + r), new Vector2(-r, y + c), new Vector2(-r, y - c) },
                new[] { new Vector2(-sw, SignArt.SpeedBottom), new Vector2(sw, SignArt.SpeedBottom), new Vector2(sw, SignArt.SpeedTop), new Vector2(-sw, SignArt.SpeedTop) },
            };
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var n = new List<Vector3>(); var front = new List<int>(); var rim = new List<int>();
            foreach (var p in shapes)
            {
                for (int side = 0; side < 2; side++)
                {
                    int s0 = v.Count; float z = side == 0 ? hz : -hz;
                    foreach (var q in p)
                    {
                        // (seen from +z, x runs to the reader's left: the picture's x is turned round)
                        v.Add(new Vector3(-q.x * CornerH, q.y * CornerH, z)); n.Add(new Vector3(0, 0, side == 0 ? 1 : -1));
                        uv.Add(new Vector2(q.x / (2 * r) + 0.5f, q.y + 0.5f));
                    }
                    var tris = side == 0 ? front : rim;
                    for (int i = 1; i + 1 < p.Length; i++) { tris.Add(s0); tris.Add(side == 0 ? s0 + i + 1 : s0 + i); tris.Add(side == 0 ? s0 + i : s0 + i + 1); }
                }
                for (int i = 0; i < p.Length; i++)
                {
                    var a = p[i]; var b = p[(i + 1) % p.Length]; int s0 = v.Count; var o = new Vector3(-(b.y - a.y), -(b.x - a.x), 0).normalized;
                    foreach (var q in new[] { a, b }) foreach (float z in new[] { hz, -hz }) { v.Add(new Vector3(-q.x * CornerH, q.y * CornerH, z)); n.Add(o); uv.Add(new Vector2(z > 0 ? 0 : 0.05f, q.x + q.y)); }
                    rim.Add(s0); rim.Add(s0 + 1); rim.Add(s0 + 2); rim.Add(s0 + 1); rim.Add(s0 + 3); rim.Add(s0 + 2);
                    rim.Add(s0); rim.Add(s0 + 2); rim.Add(s0 + 1); rim.Add(s0 + 1); rim.Add(s0 + 2); rim.Add(s0 + 3);
                }
            }
            var mesh = new Mesh { name = "RoadSignDiamond" };
            mesh.SetVertices(v); mesh.SetNormals(n); mesh.SetUVs(0, uv);
            mesh.subMeshCount = 2; mesh.SetTriangles(front, 0); mesh.SetTriangles(rim, 1); mesh.RecalculateBounds(); mesh.RecalculateTangents();
            return mesh;
        }

        static Mesh _board, _bigBoard;
        static Mesh BoardMesh() => _board != null ? _board : _board = BoardMesh(L, BoardH);
        static Mesh BoardMesh(float w, float h)
        {
            float hx = w / 2, hy = h / 2, hz = T / 2;
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var n = new List<Vector3>();
            var faceA = new List<int>(); var faceB = new List<int>(); var rim = new List<int>();
            void Face(float z, List<int> tris)
            {
                int s0 = v.Count;
                var corners = new[] { new Vector2(-hx, -hy), new Vector2(hx, -hy), new Vector2(hx, hy), new Vector2(-hx, hy) };
                foreach (var p in corners)
                {
                    v.Add(new Vector3(p.x, p.y, z)); n.Add(new Vector3(0, 0, Mathf.Sign(z)));
                    float u = z > 0 ? (hx - p.x) / w : (p.x + hx) / w;
                    uv.Add(new Vector2(u, (p.y + hy) / h));
                }
                if (z > 0) { tris.Add(s0); tris.Add(s0 + 1); tris.Add(s0 + 2); tris.Add(s0); tris.Add(s0 + 2); tris.Add(s0 + 3); }
                else { tris.Add(s0); tris.Add(s0 + 2); tris.Add(s0 + 1); tris.Add(s0); tris.Add(s0 + 3); tris.Add(s0 + 2); }
            }
            Face(hz, faceA); Face(-hz, faceB);
            var outline = new[] { new Vector2(-hx, -hy), new Vector2(hx, -hy), new Vector2(hx, hy), new Vector2(-hx, hy) };
            for (int i = 0; i < outline.Length; i++)
            {
                var p0 = outline[i]; var p1 = outline[(i + 1) % outline.Length];
                var nn = new Vector3(p1.y - p0.y, -(p1.x - p0.x), 0).normalized;
                int s0 = v.Count;
                v.Add(new Vector3(p0.x, p0.y, hz)); v.Add(new Vector3(p1.x, p1.y, hz)); v.Add(new Vector3(p1.x, p1.y, -hz)); v.Add(new Vector3(p0.x, p0.y, -hz));
                for (int k = 0; k < 4; k++) { n.Add(nn); uv.Add(Vector2.zero); }
                rim.Add(s0); rim.Add(s0 + 1); rim.Add(s0 + 2); rim.Add(s0); rim.Add(s0 + 2); rim.Add(s0 + 3);
                rim.Add(s0); rim.Add(s0 + 2); rim.Add(s0 + 1); rim.Add(s0); rim.Add(s0 + 3); rim.Add(s0 + 2);
            }
            var mesh = new Mesh { name = "RoadSignBoard" };
            mesh.SetVertices(v); mesh.SetNormals(n); mesh.SetUVs(0, uv);
            mesh.subMeshCount = 3;
            mesh.SetTriangles(faceA, 0); mesh.SetTriangles(faceB, 1); mesh.SetTriangles(rim, 2);
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh _mesh;
        /// The plate in its own space: x along the plate (the tip at +x), y up, z its thickness. Submeshes: 0 the body's
        /// face at +z (read from there: the reader's right is -x), 1 the body's face at -z (the reader's right is +x),
        /// each mapped so its picture reads left to right; 2 the rim; 3 the arrow tip, both faces.
        static Mesh PlateMesh()
        {
            if (_mesh != null) return _mesh;
            float hx = L / 2, hy = H / 2, hz = T / 2, bx = hx - TipM, body = L - TipM;
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var n = new List<Vector3>();
            var faceA = new List<int>(); var faceB = new List<int>(); var rim = new List<int>(); var tip = new List<int>();
            void Body(float z, List<int> tris)
            {
                int s0 = v.Count;
                var corners = new[] { new Vector2(-hx, -hy), new Vector2(bx, -hy), new Vector2(bx, hy), new Vector2(-hx, hy) };
                foreach (var p in corners)
                {
                    v.Add(new Vector3(p.x, p.y, z)); n.Add(new Vector3(0, 0, Mathf.Sign(z)));
                    float u = z > 0 ? (bx - p.x) / body : (p.x + hx) / body;
                    uv.Add(new Vector2(u, (p.y + hy) / H));
                }
                // wound clockwise as its reader sees it
                if (z > 0) { tris.Add(s0); tris.Add(s0 + 1); tris.Add(s0 + 2); tris.Add(s0); tris.Add(s0 + 2); tris.Add(s0 + 3); }
                else { tris.Add(s0); tris.Add(s0 + 2); tris.Add(s0 + 1); tris.Add(s0); tris.Add(s0 + 3); tris.Add(s0 + 2); }
            }
            void Tip(float z)
            {
                int s0 = v.Count;
                var tuv = new[] { new Vector2(0, 0), new Vector2(1, 0.5f), new Vector2(0, 1) };
                int k = 0;
                foreach (var p in new[] { new Vector2(bx, -hy), new Vector2(hx, 0), new Vector2(bx, hy) })
                { v.Add(new Vector3(p.x, p.y, z)); n.Add(new Vector3(0, 0, Mathf.Sign(z))); uv.Add(tuv[k++]); }
                if (z > 0) { tip.Add(s0); tip.Add(s0 + 1); tip.Add(s0 + 2); } else { tip.Add(s0); tip.Add(s0 + 2); tip.Add(s0 + 1); }
            }
            Body(hz, faceA); Body(-hz, faceB); Tip(hz); Tip(-hz);
            var outline = new[] { new Vector2(-hx, -hy), new Vector2(bx, -hy), new Vector2(hx, 0), new Vector2(bx, hy), new Vector2(-hx, hy) };
            for (int i = 0; i < outline.Length; i++)
            {
                var p0 = outline[i]; var p1 = outline[(i + 1) % outline.Length];
                var nn = new Vector3(p1.y - p0.y, -(p1.x - p0.x), 0).normalized;
                int s0 = v.Count;
                v.Add(new Vector3(p0.x, p0.y, hz)); v.Add(new Vector3(p1.x, p1.y, hz)); v.Add(new Vector3(p1.x, p1.y, -hz)); v.Add(new Vector3(p0.x, p0.y, -hz));
                for (int k = 0; k < 4; k++) { n.Add(nn); uv.Add(Vector2.zero); }
                // both windings: the rim is seen from outside whichever way round the outline runs
                rim.Add(s0); rim.Add(s0 + 1); rim.Add(s0 + 2); rim.Add(s0); rim.Add(s0 + 2); rim.Add(s0 + 3);
                rim.Add(s0); rim.Add(s0 + 2); rim.Add(s0 + 1); rim.Add(s0); rim.Add(s0 + 3); rim.Add(s0 + 2);
            }
            _mesh = new Mesh { name = "RoadSignPlate" };
            _mesh.SetVertices(v); _mesh.SetNormals(n); _mesh.SetUVs(0, uv);
            _mesh.subMeshCount = 4;
            _mesh.SetTriangles(faceA, 0); _mesh.SetTriangles(faceB, 1); _mesh.SetTriangles(rim, 2); _mesh.SetTriangles(tip, 3);
            _mesh.RecalculateBounds();
            return _mesh;
        }
    }

    /// What a sign made for itself (its pictures and their materials): gone with it.
    public sealed class SignParts : MonoBehaviour
    {
        public readonly List<Object> Owned = new List<Object>();
        /// Its pictures: SignArt's (cached by what they say), given back, not destroyed.
        public readonly List<RenderTexture> Pictures = new List<RenderTexture>();
        private void OnDestroy()
        {
            foreach (var o in Owned) if (o != null) Destroy(o);
            foreach (var rt in Pictures) SignArt.Release(rt);
        }
    }
}
