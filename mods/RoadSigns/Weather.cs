using System.Collections.Generic;
using UnityEngine;

namespace RoadSigns
{
    /// Decades of desert on the signs (asked for 2026-12-22: "way too shiny to be in an apocalyptic setting ... more gritty"):
    /// sun-bleached paint, sand, rust from the edges and running down, scratches to the metal. The masks are made once in
    /// the menu; over a sign's picture they are three more quads for the graphics card (SignArt), so a sign costs no more
    /// to make. The rust thins toward the middle of a plate: what it says stays readable.
    static class Weather
    {
        /// How much of it there is: 0 a new sign, 1 as designed.
        public static float Amount = 1f;
        static readonly Color Sand = new Color(0.60f, 0.49f, 0.35f), Rust = new Color(0.25f, 0.12f, 0.06f), RustLight = new Color(0.42f, 0.22f, 0.10f), Bare = new Color(0.33f, 0.31f, 0.29f);
        const int N = 256;
        static Material _sand, _rust, _scratch;
        static Mesh _sandMesh, _rustMesh, _scratchMesh;
        static Texture2D _metal;
        static float[] _blotch;

        /// Tiling value noise, `octaves` of it from `cells` cells across; 0..1.
        static float Noise(float u, float v, int cells, int octaves, int seed)
        {
            float sum = 0, amp = 0.5f, all = 0;
            for (int o = 0; o < octaves; o++, cells *= 2, amp *= 0.55f, seed += 131)
            {
                float x = u * cells, y = v * cells;
                int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
                float fx = x - x0, fy = y - y0; fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
                float a = Mathf.Lerp(Hash(x0, y0, cells, seed), Hash(x0 + 1, y0, cells, seed), fx), b = Mathf.Lerp(Hash(x0, y0 + 1, cells, seed), Hash(x0 + 1, y0 + 1, cells, seed), fx);
                sum += amp * Mathf.Lerp(a, b, fy); all += amp;
            }
            return sum / all;
        }
        static float Hash(int x, int y, int cells, int seed)
        {
            x = ((x % cells) + cells) % cells; y = ((y % cells) + cells) % cells;
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177);
            h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777215f;
        }

        static Texture2D Mask(float[] a)
        {
            var t = new Texture2D(N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, name = "RoadSignWear" };
            var px = new Color32[N * N];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a[i]) * 255));
            t.SetPixels32(px); t.Apply(true, true);
            return t;
        }

        static void Make()
        {
            if (_metal != null) return;
            var sand = new float[N * N]; _blotch = new float[N * N]; var scratch = new float[N * N];
            for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++)
                {
                    float u = (i + 0.5f) / N, v = (j + 0.5f) / N;
                    sand[j * N + i] = 0.35f + 0.65f * Noise(u, v, 4, 5, 7);
                    _blotch[j * N + i] = Noise(u, v, 5, 5, 41);
                    // specks where the paint chipped off
                    scratch[j * N + i] = Mathf.SmoothStep(0f, 1f, (Noise(u, v, 40, 2, 97) - 0.80f) / 0.06f);
                }
            // long thin scratches, wrapped round the tile
            var r = new System.Random(5);
            for (int k = 0; k < 26; k++)
            {
                float x = r.Next(N), y = r.Next(N), dir = (float)(r.NextDouble() * 0.9 - 0.45) + (r.Next(3) == 0 ? 1.4f : 0f); int len = 14 + r.Next(60);
                for (int s = 0; s < len; s++)
                {
                    x += Mathf.Cos(dir); y += Mathf.Sin(dir);
                    int xi = ((int)x % N + N) % N, yi = ((int)y % N + N) % N;
                    scratch[yi * N + xi] = Mathf.Max(scratch[yi * N + xi], 0.75f * Mathf.Sin(Mathf.PI * s / len));
                }
            }
            var rust = new float[N * N];
            for (int i = 0; i < rust.Length; i++) rust[i] = Mathf.SmoothStep(0f, 1f, (_blotch[i] - 0.44f) / 0.16f);
            _sandTex = Mask(sand); _rustTex = Mask(rust); _scratchTex = Mask(scratch);

            // galvanised steel gone dull and rusty: the posts, the plates' backs and edges
            _metal = new Texture2D(N, N, TextureFormat.RGB24, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4, name = "RoadSignMetal" };
            var px = new Color[N * N];
            for (int i = 0; i < px.Length; i++)
            {
                float g = 0.75f + 0.5f * (sand[i] - 0.35f) / 0.65f;
                var c = new Color(0.52f, 0.49f, 0.44f) * g;
                c = Color.Lerp(c, Color.Lerp(RustLight, Rust, sand[i]), 0.85f * Mathf.SmoothStep(0f, 1f, (_blotch[i] - 0.42f) / 0.14f));
                c.a = 1; px[i] = c;
            }
            _metal.SetPixels(px); _metal.Apply(true, true);
        }
        static Texture2D _sandTex, _rustTex, _scratchTex;

        public static Texture2D Metal { get { Make(); return _metal; } }

        /// The quads over a picture, on SignArt's rig: `font` the shader the shapes use (the mask's alpha times the colour).
        public static void Install(Transform rig, int layer, Material font)
        {
            Make();
            _sandMesh = Layer(rig, layer, font, _sandTex, 3100, ref _sand);
            _rustMesh = Layer(rig, layer, font, _rustTex, 3101, ref _rust);
            _scratchMesh = Layer(rig, layer, font, _scratchTex, 3102, ref _scratch);
        }
        static Mesh Layer(Transform rig, int layer, Material font, Texture2D mask, int queue, ref Material mat)
        {
            mat = new Material(font) { mainTexture = mask, renderQueue = queue };
            var go = new GameObject("wear") { layer = layer };
            go.transform.SetParent(rig, false);
            var mesh = new Mesh { name = "RoadSignWear" }; mesh.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            return mesh;
        }

        /// The wear for the next picture, `aspect` wide and 1 high; the same content always wears the same (`seed`), so
        /// every player sees the same sign.
        public static void Lay(float aspect, int seed)
        {
            var r = new System.Random(seed);
            float hx = aspect / 2f, a = Amount;
            float Off() => (float)r.NextDouble();
            // sand over all of it, thicker at the foot
            Begin(); var o = new Vector2(Off(), Off());
            Quad(-hx, -0.5f, hx, 0.5f, o, 0.8f, 0.8f, Fade(Sand, 0.42f * a), Fade(Sand, 0.42f * a), Fade(Sand, 0.14f * a), Fade(Sand, 0.14f * a));
            End(_sandMesh);
            // rust: in from the edges, a little everywhere, and runs down from the top (noise stretched tall)
            Begin(); o = new Vector2(Off(), Off());
            float d = 0.20f; Color edge = Fade(Rust, 0.95f * a), none = Fade(Rust, 0.0f), some = Fade(RustLight, 0.16f * a);
            Quad(-hx, -0.5f, hx, 0.5f, o, 1.3f, 1.3f, some, some, some, some);
            Quad(-hx, -0.5f, hx, -0.5f + d, o, 1.6f, 1.6f, edge, edge, none, none);
            Quad(-hx, 0.5f - d, hx, 0.5f, o, 1.6f, 1.6f, none, none, edge, edge);
            Quad(-hx, -0.5f, -hx + d, 0.5f, o, 1.6f, 1.6f, edge, none, none, edge);
            Quad(hx - d, -0.5f, hx, 0.5f, o, 1.6f, 1.6f, none, edge, edge, none);
            Quad(-hx, -0.15f, hx, 0.5f, new Vector2(Off(), Off()), 3.2f, 0.25f, none, none, Fade(RustLight, 0.6f * a), Fade(RustLight, 0.6f * a));
            End(_rustMesh);
            Begin(); o = new Vector2(Off(), Off());
            var b = Fade(Bare, 0.75f * a); Quad(-hx, -0.5f, hx, 0.5f, o, 0.9f, 0.9f, b, b, b, b);
            End(_scratchMesh);
        }

        /// The same wear on the arrow tip's picture (drawn on the processor, once per colour).
        public static Color On(Color paint, float u, float v, float fromEdge)
        {
            Make();
            int i = (int)(Mathf.Repeat(u, 1f) * (N - 1)), j = (int)(Mathf.Repeat(v, 1f) * (N - 1));
            float n = _blotch[j * N + i];
            var c = Color.Lerp(paint, Sand, (0.14f + 0.28f * (1 - v)) * Amount * (0.35f + 0.65f * n));
            float rust = Mathf.SmoothStep(0f, 1f, (n - 0.44f) / 0.16f) * Mathf.Lerp(0.95f, 0.16f, Mathf.Clamp01(fromEdge / 0.20f));
            return Color.Lerp(c, Rust, rust * Amount);
        }

        static Color Fade(Color c, float a) => new Color(c.r, c.g, c.b, Mathf.Clamp01(a));
        static readonly List<Vector3> _v = new List<Vector3>(); static readonly List<Vector2> _uv = new List<Vector2>(); static readonly List<Color> _c = new List<Color>(); static readonly List<int> _t = new List<int>();
        static void Begin() { _v.Clear(); _uv.Clear(); _c.Clear(); _t.Clear(); }
        /// colours: bottom left, bottom right, top right, top left
        static void Quad(float x0, float y0, float x1, float y1, Vector2 o, float su, float sv, Color bl, Color br, Color tr, Color tl)
        {
            int s = _v.Count;
            _v.Add(new Vector3(x0, y0, 0.5f)); _v.Add(new Vector3(x1, y0, 0.5f)); _v.Add(new Vector3(x1, y1, 0.5f)); _v.Add(new Vector3(x0, y1, 0.5f));
            for (int i = s; i < s + 4; i++) _uv.Add(new Vector2(o.x + _v[i].x * su, o.y + _v[i].y * sv));
            _c.Add(bl); _c.Add(br); _c.Add(tr); _c.Add(tl);
            _t.Add(s); _t.Add(s + 2); _t.Add(s + 1); _t.Add(s); _t.Add(s + 3); _t.Add(s + 2);
        }
        static void End(Mesh m) { m.Clear(); m.SetVertices(_v); m.SetUVs(0, _uv); m.SetColors(_c); m.SetTriangles(_t, 0); m.RecalculateBounds(); }
    }
}
