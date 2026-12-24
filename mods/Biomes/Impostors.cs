using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Biomes
{
    /// Far trees as impostors: two crossed cards with a picture of the tree on them, instead of its thousands of leaf
    /// triangles; the far forest (FarForest) draws them, a patch of forest per mesh (2026-12-08
    /// on the bench, i5-3470 + GTX 1080 Ti, winter forest: 45 fps with ~5000 trees of ~7000 triangles in range, 108 with
    /// the trees hidden, 83 with those beyond 120 m hidden).
    ///
    /// The picture is taken once per template when it is made: a copy of the tree, unlit (its own colours, no lighting
    /// baked in), rendered from the side by an orthographic camera into a texture with a clear background. The cards are
    /// lit like the leaves (normals up and out), so far trees darken and brighten with the day like near ones.
    public static partial class Impostors
    {
        public static int Made, Failed;
        public static string LastError = "";
        const int Layer = 31;   // a layer nothing in the game draws, for the picture
        /// Leaves drawn with Biomes/TreeCut are drawn with the Standard cut-out for the picture (false: tests, as before).
        public static bool LeavesAsStandard = true;


        /// Each template's picture and its size (the far forest packs the pictures into one texture).
        /// Each template's second picture: its normals as the picture sees them, in alpha the light its crown lets through (none
        /// without Biomes' shaders). The same size as the first.
        public static readonly Dictionary<GameObject, Color32[]> Normals = new Dictionary<GameObject, Color32[]>();
        /// How much of the light a metre of crown overhead takes.
        public static float CrownTakes = 0.16f;
        public static readonly Dictionary<GameObject, (Texture2D tex, Bounds bounds)> Info = new Dictionary<GameObject, (Texture2D, Bounds)>();

        /// Take a finished template's picture (root with a child "mesh" holding the MeshFilter/MeshRenderer), for the
        /// far forest's cards. No per-tree LOD: a 90 m model-to-card switch on every tree was a wave of pops through a
        /// forest (2026-12-08) for ~3 fps; trees are full models up to the far forest's patches.
        public static void Add(GameObject template)
        {
            try
            {
                var mr = template.GetComponentInChildren<MeshRenderer>(true);
                var mf = mr != null ? mr.GetComponent<MeshFilter>() : null;
                if (mf == null || mf.sharedMesh == null) return;
                var tex = Picture(template, mr, mf, out Bounds b, out var normals);
                if (tex == null) { Failed++; return; }
                Info[template] = (tex, b);
                if (normals != null) Normals[template] = normals; else Normals.Remove(template);
                Made++;
            }
            catch (Exception e) { Failed++; LastError = e.Message; Plugin.Once("impostor", e); }
        }

        /// The tree drawn from the side in plain white light, on a clear background: its own colours and its leaves'
        /// cut-out shape.
        static Texture2D Picture(GameObject template, MeshRenderer mr, MeshFilter mf, out Bounds b, out Color32[] normals)
        {
            normals = null;
            b = mf.sharedMesh.bounds;
            var offset = mf.transform.localPosition;
            b.center += offset;
            // The game ships no unlit shaders, and a build only has the Standard shader variants its own materials use:
            // emission on a cut-out material (the first way, 2026-12-08) is not among them, so cut-out leaves came out
            // black and far pines were dark. So the tree's own materials, lit only by a white ambient light with
            // every light off for the shot: Standard then draws its plain texture colour (in forward rendering with an
            // opaque alpha where it is drawn, on a clear background: the cut-out shape)
            var standard = Shader.Find("Standard");
            if (standard == null) { LastError = "no Standard shader"; return null; }

            float w = Mathf.Max(b.size.x, b.size.z), h = b.size.y;
            int th = 256, tw = Mathf.Clamp(Mathf.NextPowerOfTwo(Mathf.CeilToInt(th * w / Mathf.Max(h, 0.1f))), 32, 256);
            var go = new GameObject("BiomesImpostorShot") { layer = Layer, hideFlags = HideFlags.HideAndDontSave };
            var far = new Vector3(0, -5000, 0);   // out of everybody's sight
            go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
            var shotMats = new List<Material>();
            foreach (var m in mr.sharedMaterials)
            {
                // Biomes' own leaf shader (Biomes/TreeCut, 2026-12-15) drew nothing in this shot: every picture came out
                // as bare trunks and branches, and far forests stood leafless (seen from above 2026-12-19). For the shot
                // the leaves are drawn as before, with the game's Standard cut-out (same texture, colour and cutoff).
                Material u;
                if (m != null && m.shader != null && m.shader.name == "Biomes/TreeCut" && LeavesAsStandard)
                {
                    u = new Material(standard) { mainTexture = m.mainTexture, color = m.HasProperty("_Color") ? m.color : Color.white };
                    u.SetFloat("_Mode", 1f);
                    u.SetFloat("_Cutoff", m.HasProperty("_Cutoff") ? m.GetFloat("_Cutoff") : 0.45f);
                    u.EnableKeyword("_ALPHATEST_ON");
                    u.SetOverrideTag("RenderType", "TransparentCutout");
                    u.renderQueue = (int)RenderQueue.AlphaTest;
                    u.SetInt("_Cull", 0);
                }
                else u = new Material(m != null ? m : new Material(standard));
                u.SetFloat("_Glossiness", 0f); u.SetFloat("_Metallic", 0f);
                u.EnableKeyword("_SPECULARHIGHLIGHTS_OFF"); u.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
                shotMats.Add(u);
            }
            var shotR = go.AddComponent<MeshRenderer>();
            shotR.sharedMaterials = shotMats.ToArray();
            shotR.lightProbeUsage = LightProbeUsage.Off;          // the ambient light below, not a probe's
            shotR.reflectionProbeUsage = ReflectionProbeUsage.Off;
            shotR.shadowCastingMode = ShadowCastingMode.Off; shotR.receiveShadows = false;
            go.transform.position = far + offset;

            var camGo = new GameObject("BiomesImpostorCam") { hideFlags = HideFlags.HideAndDontSave };
            var cam = camGo.AddComponent<Camera>();
            cam.enabled = false;
            cam.orthographic = true;
            cam.orthographicSize = h * 0.5f;
            cam.aspect = (float)tw / th;
            cam.cullingMask = 1 << Layer;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0, 0, 0, 0);
            cam.renderingPath = RenderingPath.Forward;   // deferred would drop the alpha
            cam.allowHDR = false; cam.allowMSAA = false;
            var centre = far + b.center;
            cam.transform.position = centre - Vector3.forward * (w + 10f);
            cam.transform.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);
            cam.nearClipPlane = 0.1f; cam.farClipPlane = 2 * w + 20f;
            var rt = RenderTexture.GetTemporary(tw, th, 16, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            bool fog = RenderSettings.fog;
            var ambient = RenderSettings.ambientMode; var ambientLight = RenderSettings.ambientLight; float reflections = RenderSettings.reflectionIntensity;
            var probe = RenderSettings.ambientProbe; float ambientIntensity = RenderSettings.ambientIntensity;
            RenderSettings.fog = false;
            var white = new SphericalHarmonicsL2(); white.AddAmbientLight(Color.white);
            RenderSettings.ambientMode = AmbientMode.Flat; RenderSettings.ambientLight = Color.white; RenderSettings.ambientIntensity = 1f;
            RenderSettings.ambientProbe = white; RenderSettings.reflectionIntensity = 0f;
            var lights = new List<Light>();
            foreach (var l in UnityEngine.Object.FindObjectsOfType<Light>()) if (l.enabled) { l.enabled = false; lights.Add(l); }
            Texture2D tex = null;
            try
            {
                cam.Render();
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                tex = new Texture2D(tw, th, TextureFormat.RGBA32, true) { name = "impostor " + mr.name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
                tex.ReadPixels(new Rect(0, 0, tw, th), 0, 0);
                if (Shaders.ImpostorNormal != null) normals = NormalShot(cam, shotR, shotMats, tex, h / th);
                if (Shaders.TreeViews != null && Shaders.ImpostorNormal != null) TakeViews(template, mf.sharedMesh, offset, b, far, go.transform, cam, shotR, shotMats, tex);
                Bleed(tex);
                Dither(tex);
                tex.Apply(true, false);   // kept readable: the far forest packs the pictures into one texture
                RenderTexture.active = prev;
            }
            finally
            {
                if (RenderTexture.active == rt) RenderTexture.active = null;
                RenderSettings.fog = fog;
                RenderSettings.ambientMode = ambient; RenderSettings.ambientLight = ambientLight; RenderSettings.reflectionIntensity = reflections;
                RenderSettings.ambientProbe = probe; RenderSettings.ambientIntensity = ambientIntensity;
                foreach (var l in lights) if (l != null) l.enabled = true;
                cam.targetTexture = null;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.DestroyImmediate(camGo);
                UnityEngine.Object.DestroyImmediate(go);
                foreach (var m in shotMats) UnityEngine.Object.DestroyImmediate(m);
            }
            return tex;
        }

        /// The same shot again with Biomes/ImpostorNormal, and each pixel's shade by the crown above it in the picture.
        static Color32[] NormalShot(Camera cam, MeshRenderer r, List<Material> made, Texture2D colour, float metres)
        {
            int w = colour.width, h = colour.height; var mats = r.sharedMaterials; var ns = new Material[mats.Length];
            for (int k = 0; k < mats.Length; k++)
            {
                bool cut = mats[k].IsKeywordEnabled("_ALPHATEST_ON") || mats[k].renderQueue >= 2450 && mats[k].HasProperty("_Cutoff");
                ns[k] = new Material(Shaders.ImpostorNormal) { mainTexture = mats[k].mainTexture };
                ns[k].SetFloat("_Cutoff", cut && mats[k].HasProperty("_Cutoff") ? mats[k].GetFloat("_Cutoff") : 0f);
                made.Add(ns[k]);
            }
            var rt = RenderTexture.GetTemporary(w, h, 16, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var was = cam.targetTexture; var active = RenderTexture.active; r.sharedMaterials = ns; cam.targetTexture = rt;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            try { cam.Render(); RenderTexture.active = rt; t.ReadPixels(new Rect(0, 0, w, h), 0, 0); }
            finally { RenderTexture.active = active; cam.targetTexture = was; r.sharedMaterials = mats; RenderTexture.ReleaseTemporary(rt); }
            var n = t.GetPixels32(); UnityEngine.Object.DestroyImmediate(t);
            var c = colour.GetPixels32(); var open = new float[n.Length];
            for (int x = 0; x < w; x++)
            {
                float over = 0;
                for (int y = h - 1; y >= 0; y--) { int i = y * w + x; open[i] = Mathf.Exp(-CrownTakes * over); if (c[i].a >= 100) over += metres; }
            }
            var o = new Color32[n.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float s = 0; int m = 0;   // (columns side by side differ by single leaves: smoothed over 7)
                    for (int d = -3; d <= 3; d++) if (x + d >= 0 && x + d < w) { s += open[y * w + x + d]; m++; }
                    int i = y * w + x; var q = n[i].a >= 100 ? n[i] : new Color32(128, 230, 204, 0);
                    q.a = (byte)Mathf.RoundToInt(255f * s / m); o[i] = q;
                }
            return o;
        }

        /// Clear pixels take the colour of a covered neighbour, so the mipmaps of the far cards do not fade the leaves'
        /// edges to black.
        static void Bleed(Texture2D t)
        {
            var px = t.GetPixels32();
            int w = t.width, h = t.height;
            for (int pass = 0; pass < 4; pass++)
            {
                var src = (Color32[])px.Clone();
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int i = y * w + x;
                        if (src[i].a >= 100) continue;
                        int r = 0, g = 0, bl = 0, n = 0;
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int xx = x + dx, yy = y + dy;
                                if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue;
                                var c = src[yy * w + xx];
                                if (c.a < 100 && pass == 0) continue;
                                if (c.r + c.g + c.b == 0) continue;
                                r += c.r; g += c.g; bl += c.b; n++;
                            }
                        if (n > 0) px[i] = new Color32((byte)(r / n), (byte)(g / n), (byte)(bl / n), src[i].a);
                    }
            }
            t.SetPixels32(px);
        }

        /// Covered pixels get a fixed noise alpha between 0.6 and 1 (clear stay 0): drawn with the cutoff at 0.4 the
        /// picture is whole, and moving the cutoff from just over 1 down to 0.6 dissolves the cards in pixel by pixel
        /// (FarForest fades a patch's cards in and out that way instead of swapping in one frame).
        static void Dither(Texture2D t)
        {
            var px = t.GetPixels32(0);
            uint h = 2166136261u;
            for (int i = 0; i < px.Length; i++)
            {
                h = (h ^ (uint)i) * 16777619u; h ^= h >> 13; h *= 0x5bd1e995u; h ^= h >> 15;
                if (px[i].a >= 100) px[i].a = (byte)(153 + h % 103);
                else px[i].a = 0;
            }
            t.SetPixels32(px, 0);
        }

        /// Two crossed cards the tree's height and width, standing on its foot, each with both faces: the tree turned by
        /// `rot`, scaled by `scale` and moved to `at`, its picture at `uvRect` of the texture.
        public static void AppendCards(Bounds b, Rect uvRect, Quaternion rot, float scale, Vector3 at, List<Vector3> v, List<Vector2> uv, List<Vector3> n, List<int> t, bool bothSides = true)
        {
            float w = Mathf.Max(b.size.x, b.size.z) * 0.5f, y0 = b.min.y, y1 = b.max.y;
            var c = new Vector3(b.center.x, 0, b.center.z);
            for (int d = 0; d < 2; d++)
            {
                var dir = d == 0 ? Vector3.right : Vector3.forward;
                var out1 = Vector3.Cross(Vector3.up, dir);
                for (int sd = 0; sd < (bothSides ? 2 : 1); sd++)
                {
                    float side = sd == 0 ? 1f : -1f;
                    int s = v.Count;
                    v.Add(at + rot * ((c - dir * w + Vector3.up * y0) * scale));
                    v.Add(at + rot * ((c + dir * w + Vector3.up * y0) * scale));
                    v.Add(at + rot * ((c + dir * w + Vector3.up * y1) * scale));
                    v.Add(at + rot * ((c - dir * w + Vector3.up * y1) * scale));
                    uv.Add(new Vector2(uvRect.xMin, uvRect.yMin)); uv.Add(new Vector2(uvRect.xMax, uvRect.yMin)); uv.Add(new Vector2(uvRect.xMax, uvRect.yMax)); uv.Add(new Vector2(uvRect.xMin, uvRect.yMax));
                    // lit like the leaves: up and out, not across the card
                    var nn = rot * (out1 * side * 0.6f + Vector3.up * 0.8f).normalized;
                    for (int k = 0; k < 4; k++) n.Add(nn);
                    if (side > 0) { t.Add(s); t.Add(s + 2); t.Add(s + 1); t.Add(s); t.Add(s + 3); t.Add(s + 2); }
                    else { t.Add(s); t.Add(s + 1); t.Add(s + 2); t.Add(s); t.Add(s + 2); t.Add(s + 3); }
                }
            }
        }

        public static Material CardMaterial(Texture2D tex)
        {
            var m = new Material(Shader.Find("Standard")) { color = Color.white, mainTexture = tex, name = "impostor" };
            m.SetFloat("_Glossiness", 0f);
            m.SetFloat("_GlossyReflections", 0f); m.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
            m.SetFloat("_SpecularHighlights", 0f); m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            m.SetFloat("_Mode", 1f);
            m.SetFloat("_Cutoff", 0.4f);
            m.EnableKeyword("_ALPHATEST_ON");
            m.SetOverrideTag("RenderType", "TransparentCutout");
            m.renderQueue = (int)RenderQueue.AlphaTest;
            m.enableInstancing = true;
            return m;
        }
    }
}
