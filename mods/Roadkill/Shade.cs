using System.Collections.Generic;
using UnityEngine;

namespace Roadkill
{
    /// The game's blood drawn darker in one draw instead of several.
    ///
    /// The material is Unity's Projector/Multiply: what is under it is multiplied by lerp(white, texture, falloff), the
    /// falloff a ramp along the projector's depth. A mark drawn n times over (the 2nd and later draws `inner` times the
    /// size of the first: a dark core) multiplies by the product of those. That product, taken at the depth where the
    /// mark meets its surface (`depth`, 0 near clip .. 1 far clip), is baked once into a copy of the material, with the
    /// falloff divided by its value there: exact on the surface, close to it a little in front and behind.
    /// So a splat, a stain or a body mark costs one projector instead of 2-4, and each projector draws every renderer it
    /// touches again.
    internal static class Shade
    {
        internal static bool Enabled = true;    // off: drawn in layers, as before (for an A/B)
        private static readonly Dictionary<int, Material> Baked = new Dictionary<int, Material>();
        private static bool _failed, _logged;
        internal static long Bakes;

        /// The material for `layers` draws in one (framed white); null: draw them one by one (with Splats.Mat).
        internal static Material For(int layers, float inner, float depth)
        {
            var mat = Splats.Mat;
            if (mat == null) return null;
            if (!Enabled || _failed) return layers <= 1 ? mat : null;   // one layer too: for the white frame
            int key = layers * 1000000 + Mathf.RoundToInt(inner * 100f) * 1000 + Mathf.RoundToInt(depth * 100f);
            if (Baked.TryGetValue(key, out var m) && m != null) return m;
            try { m = Bake(mat, layers, inner, depth); }
            catch (System.Exception e)
            {
                _failed = true;
                Plugin.Log.LogWarning("roadkill: the blood could not be baked darker, it is drawn in layers (" + e.Message + ")");
                return null;
            }
            Baked[key] = m; Bakes++;
            return m;
        }

        private static Material Bake(Material mat, int layers, float inner, float depth)
        {
            var src = mat.HasProperty("_ShadowTex") ? mat.GetTexture("_ShadowTex") : null;
            var fall = mat.HasProperty("_FalloffTex") ? mat.GetTexture("_FalloffTex") : null;
            if (src == null) throw new System.Exception("no _ShadowTex");
            int w = Mathf.Clamp(src.width, 16, 1024), h = Mathf.Clamp(src.height, 16, 1024);
            var px = Read(src, w, h);

            // the falloff where the mark meets its surface (the shader samples it at (depth, 0))
            float f0 = 1f; Color[] fpx = null; int fw = 0, fh = 0;
            if (fall != null)
            {
                fw = Mathf.Clamp(fall.width, 2, 1024); fh = Mathf.Clamp(fall.height, 1, 64);
                fpx = Read(fall, fw, fh);
                f0 = FallAt(fpx, fw, depth);
                if (f0 < 0.05f) throw new System.Exception("the falloff is " + f0 + " at depth " + depth);
            }

            // the shader works on the values it samples: in linear colour space those are the decoded ones
            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            var lin = new Color[px.Length];
            for (int i = 0; i < px.Length; i++) lin[i] = linear ? px[i].linear : px[i];
            // a white frame: a projector does not stop at its square, everything in its depth range past the square gets
            // the clamped edge texel, and the game's texture has blood on its edges (a band of red across flat ground)
            Frame(lin, w, h, 2);
            var outPx = new Color[px.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var c = Mul(lin[y * w + x], f0);
                    // the smaller draws over the same centre; outside their square they sample their (clamped) edge, as the real ones do
                    var ci = Mul(Sample(lin, w, h, 0.5f + ((x + 0.5f) / w - 0.5f) / inner, 0.5f + ((y + 0.5f) / h - 0.5f) / inner), f0);
                    for (int k = 1; k < layers; k++) { c.r *= ci.r; c.g *= ci.g; c.b *= ci.b; }
                    var o = linear ? new Color(c.r, c.g, c.b).gamma : new Color(c.r, c.g, c.b);
                    o.a = 1f;
                    outPx[y * w + x] = o;
                }

            // sampled like the game's: the same mipmaps (a blurrier mip is paler), filter and wrap
            bool mips = src is Texture2D t2 && t2.mipmapCount > 1;
            if (!_logged)
            {
                _logged = true;
                Plugin.Log.LogInfo($"roadkill: blood baked from {src.name} {src.width}x{src.height} (mips {mips}), falloff {(fall != null ? fall.name + " " + fall.width + "x" + fall.height : "none")}, " +
                                   $"{QualitySettings.activeColorSpace} colour; x{layers} at depth {depth:F2}: falloff {f0:F2}");
            }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, mips) { name = "roadkillblood x" + layers, wrapMode = src.wrapMode, filterMode = src.filterMode, anisoLevel = src.anisoLevel };
            tex.SetPixels(outPx);
            tex.Apply(mips, false);
            for (int m = 1; m < tex.mipmapCount; m++)   // the smaller mips mix the frame with blood: white again
            {
                int mw = Mathf.Max(1, w >> m), mh = Mathf.Max(1, h >> m);
                var mp = tex.GetPixels(m); Frame(mp, mw, mh, 1); tex.SetPixels(mp, m);
            }
            tex.Apply(false, true);
            var baked = new Material(mat) { name = "roadkillblood x" + layers };
            baked.SetTexture("_ShadowTex", tex);

            if (fpx != null)
            {
                // the falloff over f0: 1 on the surface, the same ramp in front of and behind it
                var fo = new Color[fpx.Length];
                for (int i = 0; i < fpx.Length; i++) fo[i] = new Color(1f, 1f, 1f, Mathf.Clamp01(fpx[i].a / f0));
                var ftex = new Texture2D(fw, fh, TextureFormat.RGBA32, false, true) { name = "roadkillfalloff", wrapMode = fall.wrapMode, filterMode = fall.filterMode };
                ftex.SetPixels(fo);
                ftex.Apply(false, true);
                baked.SetTexture("_FalloffTex", ftex);
            }
            return baked;
        }

        /// The outer `n` texels white.
        private static void Frame(Color[] px, int w, int h, int n)
        {
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (x < n || y < n || x >= w - n || y >= h - n) px[y * w + x] = Color.white;
        }

        /// What one draw multiplies by: lerp(white, texel, falloff).
        private static Color Mul(Color c, float f) => new Color(1f - f * (1f - c.r), 1f - f * (1f - c.g), 1f - f * (1f - c.b));

        /// The falloff's alpha at u along its bottom row (linear interpolation, clamped).
        private static float FallAt(Color[] px, int w, float u)
        {
            float fx = Mathf.Clamp(u * w - 0.5f, 0f, w - 1);
            int x0 = (int)fx, x1 = Mathf.Min(x0 + 1, w - 1);
            return Mathf.Lerp(px[x0].a, px[x1].a, fx - x0);
        }

        /// A texture's texels (it is not readable: through a render texture, sRGB like the texture, so the values match it).
        private static Color[] Read(Texture src, int w, int h)
        {
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
            var was = RenderTexture.active;
            var read = new Texture2D(w, h, TextureFormat.RGBA32, false);
            try
            {
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                read.Apply(false);
                return read.GetPixels();
            }
            finally { RenderTexture.active = was; RenderTexture.ReleaseTemporary(rt); Object.Destroy(read); }
        }

        /// Bilinear, clamped to the edge.
        private static Color Sample(Color[] px, int w, int h, float u, float v)
        {
            float fx = Mathf.Clamp(u * w - 0.5f, 0f, w - 1), fy = Mathf.Clamp(v * h - 0.5f, 0f, h - 1);
            int x0 = (int)fx, y0 = (int)fy, x1 = Mathf.Min(x0 + 1, w - 1), y1 = Mathf.Min(y0 + 1, h - 1);
            float tx = fx - x0, ty = fy - y0;
            var a = Color.Lerp(px[y0 * w + x0], px[y0 * w + x1], tx);
            var b = Color.Lerp(px[y1 * w + x0], px[y1 * w + x1], tx);
            return Color.Lerp(a, b, ty);
        }
    }
}
