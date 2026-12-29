using System;
using System.Collections.Generic;
using UnityEngine;

namespace Biomes
{
    /// Trees made in code in the game's own style (the style study, 2026-12-06): simple shapes wearing the game's own
    /// photo textures, matte and muted, like its stub trees. Only textures the game already has, so the colours match
    /// by construction:
    ///   trunks and branches  the stub tree's bark photo (material "halottfa") and its normal map
    ///   leafy crowns, bushes the moss photo the ground uses for grass (TerrainBiome _GrassTexture / _GrassNormal)
    ///   pine tiers           the pine-needle photo the ground uses for the forest floor (_DirtTexture / _DirtNormal)
    ///   snow                 the snow texture (_SnowTexture), as the game's winter variants use it
    /// 300-1,000 triangles a tree, soft shading, texture coordinates in metres. Each kind has three variants; the
    /// scenery spawner copies them (Scenery). Trees get a trunk collider; bushes none (cars drive through).
    public static class TreeMaker
    {
        public enum Kind { Pine, SnowPine, Leafy, LeafyLight, Birch, Bush, Bare, SnowLeafy, SnowBush, Log, SnowLog, MossRock, SnowRock }

        /// The forest floor (fallen logs, rocks): from the Vegetation pack only, none made in code.
        public static bool IsUnder(Kind k) => k >= Kind.Log;

        static GameObject _holder;
        static readonly Dictionary<Kind, GameObject[]> _templates = new Dictionary<Kind, GameObject[]>();
        static readonly Dictionary<string, Material> _mats = new Dictionary<string, Material>();
        static Texture _bark, _barkN, _moss, _mossN, _needles, _needlesN, _snow;
        static bool _texturesRead;
        public static string TextureReport = "not read";

        // metres one texture repeat covers
        const float BarkTile = 1.6f, LeafTile = 2.2f, NeedleTile = 1.8f, SnowTile = 2.5f;

        public static GameObject[] Templates(Kind kind)
        {
            // the pack-only kinds: code trees have no bare or snowy broadleaf ones (the green ones stand in for them)
            if (kind == Kind.Bare || IsUnder(kind)) return new GameObject[0];
            if (kind == Kind.SnowLeafy) kind = Kind.Leafy;
            if (kind == Kind.SnowBush) kind = Kind.Bush;
            if (_templates.TryGetValue(kind, out var t) && t[0] != null) return t;
            ReadTextures();
            if (_holder == null)
            {
                _holder = new GameObject("BiomesTreeTemplates") { hideFlags = HideFlags.HideAndDontSave };
                _holder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_holder);
            }
            t = new GameObject[3];
            for (int v = 0; v < t.Length; v++) t[v] = Make(kind, v);
            _templates[kind] = t;
            return t;
        }

        static void ReadTextures()
        {
            if (_texturesRead) return;
            _texturesRead = true;
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (m == null) continue;
                if (m.name == "halottfa" && _bark == null) { _bark = m.mainTexture; _barkN = m.HasProperty("_BumpMap") ? m.GetTexture("_BumpMap") : null; }
                if (m.shader != null && m.shader.name == "TerrainBiome" && _moss == null)
                {
                    _moss = m.GetTexture("_GrassTexture"); _mossN = m.GetTexture("_GrassNormal");
                    _needles = m.GetTexture("_DirtTexture"); _needlesN = m.GetTexture("_DirtNormal");
                    _snow = m.GetTexture("_SnowTexture");
                }
            }
            TextureReport = $"bark {Name(_bark)}, moss {Name(_moss)}, needles {Name(_needles)}, snow {Name(_snow)}";
            Plugin.Log.LogInfo("trees: textures " + TextureReport);
        }

        static string Name(Texture t) => t != null ? t.name : "missing";

        /// A matte Standard material on one of the game's textures, tinted a little.
        static Material Mat(string key, Texture tex, Texture normal, Color tint)
        {
            if (_mats.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(Shader.Find("Standard")) { name = "Biomes" + key, color = tint, enableInstancing = PackTrees.Instancing };
            PackTrees.Made.Add(m);
            if (tex != null) m.mainTexture = tex;
            if (normal != null) { m.SetTexture("_BumpMap", normal); m.EnableKeyword("_NORMALMAP"); }
            m.SetFloat("_Glossiness", 0f);
            m.SetFloat("_GlossyReflections", 0f); m.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
            m.SetFloat("_SpecularHighlights", 0f); m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            _mats[key] = m;
            return m;
        }

        static GameObject Make(Kind kind, int variant)
        {
            var rnd = new System.Random(7919 * (int)kind + 31 * variant + 5);
            var trunk = new Builder(BarkTile);
            var crown = new Builder(kind == Kind.Pine || kind == Kind.SnowPine ? NeedleTile : LeafTile);
            var snow = new Builder(SnowTile);
            float height;
            Material crownMat;
            Color barkTint = new Color(1f, 1f, 1f);
            switch (kind)
            {
                case Kind.Pine:
                case Kind.SnowPine:
                {
                    height = 10f + 3.5f * variant;
                    trunk.Trunk(Vector3.zero, 0.34f, 0.12f, height * 0.9f, 8, rnd);
                    int tiers = 4 + variant;
                    float bottom = height * 0.18f, span = height * 0.82f;
                    for (int i = 0; i < tiers; i++)
                    {
                        float f = (float)i / tiers;
                        float y = bottom + span * f * 0.92f;
                        float r = height * 0.27f * (1f - f * 0.78f) * (0.92f + 0.16f * (float)rnd.NextDouble());
                        float h = span / tiers * 1.9f;
                        crown.Tier(new Vector3(0, y, 0), r, h, 11, rnd);
                        if (kind == Kind.SnowPine) snow.Tier(new Vector3(0, y + h * 0.3f, 0), r * 0.8f, h * 0.72f, 11, rnd);
                    }
                    // the moss photo, darker and bluer than the leafy trees' (the pine-needle photo is a ground texture: too brown)
                    var tint = kind == Kind.SnowPine ? new Color(0.85f, 1.1f, 0.95f) : new[] { new Color(0.9f, 1.25f, 0.92f), new Color(0.95f, 1.3f, 0.95f), new Color(0.85f, 1.15f, 0.9f) }[variant];
                    crownMat = Mat("Needles" + kind + variant, _moss, _mossN, tint);
                    break;
                }
                case Kind.Bush:
                {
                    height = 1.5f + 0.5f * variant;
                    float r = height * 0.55f;
                    crown.Clump(new Vector3(0, r * 0.55f, 0), r, rnd);
                    for (int i = 0; i < 2 + variant; i++)
                    {
                        double a = rnd.NextDouble() * Math.PI * 2;
                        float d = r * (0.55f + 0.4f * (float)rnd.NextDouble());
                        crown.Clump(new Vector3((float)Math.Cos(a) * d, r * 0.45f, (float)Math.Sin(a) * d), r * (0.6f + 0.3f * (float)rnd.NextDouble()), rnd);
                    }
                    crownMat = Mat("Bush" + variant, _moss, _mossN, new[] { new Color(1.25f, 1.5f, 1.0f), new Color(1.35f, 1.5f, 0.95f), new Color(1.2f, 1.4f, 1.0f) }[variant]);
                    break;
                }
                default:
                {
                    bool slim = kind == Kind.Birch;
                    height = (slim ? 9f : 8f) + 2f * variant;
                    float trunkH = height * (slim ? 0.48f : 0.4f);
                    trunk.Trunk(Vector3.zero, slim ? 0.2f : 0.32f, slim ? 0.12f : 0.18f, trunkH + height * 0.15f, 8, rnd);
                    float cr = height * (slim ? 0.22f : 0.3f);
                    Vector3 top = new Vector3(0, trunkH + cr * 0.55f, 0);
                    // branches from the upper trunk out into the crown
                    int branches = 3 + variant;
                    var clumpAt = new List<Vector3> { top };
                    for (int i = 0; i < branches; i++)
                    {
                        double a = (i + 0.3 * rnd.NextDouble()) / branches * Math.PI * 2;
                        float d = cr * (0.75f + 0.35f * (float)rnd.NextDouble());
                        var from = new Vector3(0, trunkH * (0.82f + 0.15f * (float)rnd.NextDouble()), 0);
                        var to = new Vector3((float)Math.Cos(a) * d, trunkH + cr * (0.35f + 0.5f * (float)rnd.NextDouble()), (float)Math.Sin(a) * d);
                        trunk.Branch(from, to, slim ? 0.08f : 0.12f, 6);
                        clumpAt.Add(to);
                    }
                    crown.Clump(top, cr, rnd);
                    for (int i = 1; i < clumpAt.Count; i++) crown.Clump(clumpAt[i], cr * (0.58f + 0.22f * (float)rnd.NextDouble()), rnd);
                    if (slim) barkTint = new Color(0.95f, 0.93f, 0.88f);
                    var tints = kind == Kind.LeafyLight
                        ? new[] { new Color(1.55f, 1.55f, 0.85f), new Color(1.6f, 1.45f, 0.75f), new Color(1.5f, 1.55f, 0.9f) }
                        : kind == Kind.Birch
                            ? new[] { new Color(1.4f, 1.6f, 0.95f), new Color(1.45f, 1.6f, 0.9f), new Color(1.55f, 1.5f, 0.8f) }
                            : new[] { new Color(1.2f, 1.55f, 1.0f), new Color(1.3f, 1.6f, 1.0f), new Color(1.15f, 1.45f, 0.95f) };
                    crownMat = Mat("Leaves" + kind + variant, _moss, _mossN, tints[variant]);
                    break;
                }
            }
            var go = new GameObject("BiomesTree" + kind + variant);
            go.transform.SetParent(_holder.transform, false);
            var parts = new List<Builder>();
            var mats = new List<Material>();
            if (trunk.Count > 0) { parts.Add(trunk); mats.Add(Mat("Bark" + (kind == Kind.Birch ? "Birch" : ""), _bark, _barkN, barkTint)); }
            parts.Add(crown); mats.Add(crownMat);
            if (snow.Count > 0) { parts.Add(snow); mats.Add(Mat("Snow", _snow, null, Color.white)); }
            var mesh = new Mesh { name = go.name };
            Builder.Fill(mesh, parts);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = mats.ToArray();
            PackTrees.PutBack(go);   // moved with the world when its origin shifts, like the game's own scenery
            if (kind == Kind.Bush) return go;
            var col = go.AddComponent<CapsuleCollider>();
            col.radius = kind == Kind.Birch ? 0.22f : 0.33f;
            col.height = height * 0.5f;
            col.center = new Vector3(0, height * 0.25f, 0);
            return go;
        }

        /// Geometry with soft normals and texture coordinates in metres (divided by the texture's tile size).
        sealed class Builder
        {
            readonly List<Vector3> _v = new List<Vector3>(), _n = new List<Vector3>();
            readonly List<Vector2> _uv = new List<Vector2>();
            readonly List<int> _t = new List<int>();
            readonly float _tile;
            public Builder(float tile) { _tile = tile; }
            public int Count => _v.Count;

            int V(Vector3 p, Vector3 n, float u, float v) { _v.Add(p); _n.Add(n.normalized); _uv.Add(new Vector2(u / _tile, v / _tile)); return _v.Count - 1; }

            /// A tapered, slightly crooked trunk: rings around, the bark wrapped once around it.
            public void Trunk(Vector3 at, float r0, float r1, float h, int sides, System.Random rnd)
            {
                int rings = 5;
                float lean = 0.15f;
                var dx = new float[rings + 1]; var dz = new float[rings + 1];
                for (int k = 0; k <= rings; k++) { dx[k] = k == 0 ? 0 : dx[k - 1] + lean * ((float)rnd.NextDouble() - 0.5f); dz[k] = k == 0 ? 0 : dz[k - 1] + lean * ((float)rnd.NextDouble() - 0.5f); }
                int start = _v.Count;
                for (int k = 0; k <= rings; k++)
                {
                    float f = (float)k / rings, r = Mathf.Lerp(r0, r1, f), y = h * f;
                    for (int i = 0; i <= sides; i++)
                    {
                        float a = i * Mathf.PI * 2 / sides;
                        var dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                        V(at + new Vector3(dx[k], y, dz[k]) + dir * r, dir, a * r0 * 1.0f + 0f, y);
                    }
                }
                Grid(start, rings, sides);
            }

            /// A branch: a thin tube from one point to another.
            public void Branch(Vector3 from, Vector3 to, float r, int sides)
            {
                Vector3 axis = (to - from).normalized;
                Vector3 side = Vector3.Cross(axis, Vector3.up); if (side.sqrMagnitude < 1e-4f) side = Vector3.right; side.Normalize();
                Vector3 side2 = Vector3.Cross(axis, side);
                float len = (to - from).magnitude;
                int start = _v.Count;
                for (int k = 0; k <= 1; k++)
                {
                    float rr = k == 0 ? r : r * 0.45f;
                    for (int i = 0; i <= sides; i++)
                    {
                        float a = i * Mathf.PI * 2 / sides;
                        var dir = side * Mathf.Cos(a) + side2 * Mathf.Sin(a);
                        V((k == 0 ? from : to) + dir * rr, dir, a * r, k * len);
                    }
                }
                Grid(start, 1, sides);
            }

            /// A pine tier: a drooping skirt of needles from a ring near the top out to a wider, lower ring.
            public void Tier(Vector3 at, float r, float h, int sides, System.Random rnd)
            {
                int start = _v.Count;
                // three rings: the tip, a shoulder, the drooping rim
                float[] rf = { 0f, 0.62f, 1f }, yf = { 1f, 0.38f, 0f };
                for (int k = 0; k < 3; k++)
                {
                    for (int i = 0; i <= sides; i++)
                    {
                        float a = i * Mathf.PI * 2 / sides;
                        float jag = k == 2 ? 0.88f + 0.24f * (float)rnd.NextDouble() : 1f;
                        var dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                        var p = at + dir * (r * rf[k] * jag) + new Vector3(0, h * yf[k], 0);
                        var n = (dir * h * 0.9f + Vector3.up * r).normalized;
                        V(p, n, a * r, (1 - yf[k]) * h + rf[k] * r);
                    }
                }
                Grid(start, 2, sides);
                // underside: the rim back to the trunk, so the tier is not hollow from below
                int c = V(at + new Vector3(0, h * 0.05f, 0), Vector3.down, 0, 0);
                int rim = start + 2 * (sides + 1);
                for (int i = 0; i < sides; i++) { _t.Add(c); _t.Add(rim + i + 1); _t.Add(rim + i); }
            }

            /// A rounded, lumpy clump of leaves: a small sphere of rings, its surface pushed in and out.
            public void Clump(Vector3 c, float r, System.Random rnd)
            {
                int rings = 5, sides = 9;
                int start = _v.Count;
                var bump = new float[(rings + 1) * (sides + 1)];
                for (int k = 0; k <= rings; k++)
                    for (int i = 0; i <= sides; i++)
                        bump[k * (sides + 1) + i] = i == sides ? bump[k * (sides + 1)] : 0.82f + 0.3f * (float)rnd.NextDouble();
                for (int k = 0; k <= rings; k++)
                {
                    float lat = Mathf.PI * k / rings;   // 0 top .. PI bottom
                    for (int i = 0; i <= sides; i++)
                    {
                        float lon = i * Mathf.PI * 2 / sides;
                        var dir = new Vector3(Mathf.Sin(lat) * Mathf.Cos(lon), Mathf.Cos(lat) * 0.82f, Mathf.Sin(lat) * Mathf.Sin(lon));
                        float b = k == 0 || k == rings ? 1f : bump[k * (sides + 1) + i];
                        V(c + dir * (r * b), dir + Vector3.up * 0.25f, lon * r, lat * r);
                    }
                }
                Grid(start, rings, sides);
            }

            /// Quads between consecutive rings of (sides + 1) vertices, wound to face outwards.
            void Grid(int start, int rings, int sides)
            {
                int w = sides + 1;
                for (int k = 0; k < rings; k++)
                    for (int i = 0; i < sides; i++)
                    {
                        int a = start + k * w + i, b = a + 1, cc = a + w, d = cc + 1;
                        _t.Add(a); _t.Add(cc); _t.Add(d);
                        _t.Add(a); _t.Add(d); _t.Add(b);
                    }
            }

            public static void Fill(Mesh mesh, List<Builder> parts)
            {
                var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>();
                var subs = new List<List<int>>();
                foreach (var p in parts)
                {
                    int o = v.Count;
                    v.AddRange(p._v); n.AddRange(p._n); uv.AddRange(p._uv);
                    var t = new List<int>(p._t.Count);
                    for (int i = 0; i + 2 < p._t.Count; i += 3)
                    {
                        int a = p._t[i], b = p._t[i + 1], c = p._t[i + 2];
                        // Unity's front face is clockwise: face the way the vertex normals point
                        var face = Vector3.Cross(p._v[b] - p._v[a], p._v[c] - p._v[a]);
                        if (Vector3.Dot(face, p._n[a] + p._n[b] + p._n[c]) < 0) { int x = b; b = c; c = x; }
                        t.Add(a + o); t.Add(b + o); t.Add(c + o);
                    }
                    subs.Add(t);
                }
                mesh.SetVertices(v); mesh.SetNormals(n); mesh.SetUVs(0, uv);
                mesh.subMeshCount = subs.Count;
                for (int s = 0; s < subs.Count; s++) mesh.SetTriangles(subs[s], s);
                mesh.RecalculateTangents();
                mesh.RecalculateBounds();
            }
        }
    }
}
