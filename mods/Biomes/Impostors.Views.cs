using System;
using System.Collections.Generic;
using UnityEngine;

namespace Biomes
{
    /// A tree's pictures from eight sides (2026-12-24), for Biomes/TreeViews. One picture for every side only passes for a
    /// tree from ~200 m on, so real trees stood out to there: 40-65 million triangles a frame on Ultra. With the side the
    /// camera is on, the picture stands in from ~50 m. Each tree is one slice of two texture arrays (4 x 2 views: its
    /// colours, and its normals with the crown's shade), compressed: 64 trees ~90 MB of graphics memory.
    public static partial class Impostors
    {
        public const int SheetW = 1024, SheetH = 512, ViewPx = 256, Views = 8;
        /// A bit of clear margin round the tree in each view, so neighbours don't bleed into each other far away.
        const float Margin = 1.03f;
        public sealed class Sheet { public Texture2D Colour, Normals; public float R, Y0, Y1; }
        public static readonly Dictionary<GameObject, Sheet> Sheets = new Dictionary<GameObject, Sheet>();
        /// Tests: ms all sheets took to make so far.
        public static double ViewsMs;

        static void TakeViews(GameObject template, Mesh mesh, Vector3 offset, Bounds b, Vector3 far, Transform tree, Camera cam, MeshRenderer r, List<Material> made, Texture2D front)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            // turned around its foot's axis: as wide as its farthest leaf from there
            float r2 = 0; foreach (var v in mesh.vertices) { float x = v.x + offset.x, z = v.z + offset.z; r2 = Mathf.Max(r2, x * x + z * z); }
            float mid = b.center.y, half = b.size.y * 0.5f * Margin, R = Mathf.Sqrt(r2) * Margin;
            if (R < 0.05f || half < 0.05f) return;
            // the clear parts wear the tree's average colour, so its edges stay its own in the mipmaps
            double cr = 0, cg = 0, cb = 0; int n = 0;
            foreach (var c in front.GetPixels32()) if (c.a >= 100) { cr += c.r; cg += c.g; cb += c.b; n++; }
            if (n == 0) return;
            var mean = new Color32((byte)(cr / n), (byte)(cg / n), (byte)(cb / n), 0);
            var pos = tree.position; var rot = tree.rotation; var size = cam.orthographicSize; var aspect = cam.aspect; var at = cam.transform.position; var farClip = cam.farClipPlane; var bg = cam.backgroundColor;
            var target = cam.targetTexture; var active = RenderTexture.active; var mats = r.sharedMaterials;
            RenderTexture rt = null, rn = null;
            try
            {
                cam.orthographicSize = half; cam.aspect = R / half; cam.farClipPlane = 2 * R + 20f;
                cam.transform.position = far + new Vector3(0, mid, -(R + 10f));
                rt = RenderTexture.GetTemporary(SheetW, SheetH, 16, RenderTextureFormat.ARGB32);
                rn = RenderTexture.GetTemporary(SheetW, SheetH, 16, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                var ns = new Material[mats.Length];
                for (int k = 0; k < mats.Length; k++)
                {
                    bool cut = mats[k].IsKeywordEnabled("_ALPHATEST_ON") || mats[k].renderQueue >= 2450 && mats[k].HasProperty("_Cutoff");
                    ns[k] = new Material(Shaders.ImpostorNormal) { mainTexture = mats[k].mainTexture };
                    ns[k].SetFloat("_Cutoff", cut && mats[k].HasProperty("_Cutoff") ? mats[k].GetFloat("_Cutoff") : 0f);
                    made.Add(ns[k]);
                }
                for (int pass = 0; pass < 2; pass++)
                {
                    cam.targetTexture = pass == 0 ? rt : rn; r.sharedMaterials = pass == 0 ? mats : ns;
                    cam.backgroundColor = new Color(0, 0, 0, 0);
                    for (int k = 0; k < Views; k++)
                    {
                        // view k: from the tree's own direction k * 45 degrees (the camera stands on -z: 180)
                        var turn = Quaternion.Euler(0, 180f - k * 360f / Views, 0);
                        tree.SetPositionAndRotation(far + turn * offset, turn);
                        cam.rect = new Rect(k % 4 / 4f, k / 4 / 2f, 0.25f, 0.5f);
                        cam.aspect = R / half;
                        cam.Render();
                    }
                }
                var colour = new Texture2D(SheetW, SheetH, TextureFormat.RGBA32, true) { name = "views " + mesh.name };
                var normals = new Texture2D(SheetW, SheetH, TextureFormat.RGBA32, true, true) { name = "view normals " + mesh.name };
                RenderTexture.active = rt; colour.ReadPixels(new Rect(0, 0, SheetW, SheetH), 0, 0);
                RenderTexture.active = rn; normals.ReadPixels(new Rect(0, 0, SheetW, SheetH), 0, 0);
                var pc = colour.GetPixels32(); var pn = normals.GetPixels32();
                Shade(pc, pn, mean, 2f * half / ViewPx);
                colour.SetPixels32(pc); normals.SetPixels32(pn);
                colour.Apply(true, false); normals.Apply(true, false);
                colour.Compress(false); normals.Compress(false);
                colour.Apply(false, true); normals.Apply(false, true);
                if (Sheets.TryGetValue(template, out var old)) { UnityEngine.Object.Destroy(old.Colour); UnityEngine.Object.Destroy(old.Normals); }
                Sheets[template] = new Sheet { Colour = colour, Normals = normals, R = R, Y0 = mid - half, Y1 = mid + half };
            }
            finally
            {
                RenderTexture.active = active; cam.targetTexture = target; r.sharedMaterials = mats; cam.rect = new Rect(0, 0, 1, 1);
                cam.orthographicSize = size; cam.aspect = aspect; cam.transform.position = at; cam.farClipPlane = farClip; cam.backgroundColor = bg;
                tree.SetPositionAndRotation(pos, rot);
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (rn != null) RenderTexture.ReleaseTemporary(rn);
                ViewsMs += (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            }
        }

        /// Per view: coverage 0 or 1, clear parts in the mean colour, and in the normals' alpha how much light the crown above
        /// lets through (as NormalShot does for the single picture).
        static void Shade(Color32[] c, Color32[] n, Color32 mean, float metres)
        {
            System.Threading.Tasks.Parallel.For(0, Views, k =>
            {
                int x0 = k % 4 * ViewPx, y0 = k / 4 * ViewPx; var open = new float[ViewPx * ViewPx]; var row = new float[ViewPx + 1];
                for (int x = 0; x < ViewPx; x++)
                {
                    float light = 1; float step = Mathf.Exp(-CrownTakes * metres);
                    for (int y = ViewPx - 1; y >= 0; y--) { open[y * ViewPx + x] = light; if (c[(y0 + y) * SheetW + x0 + x].a >= 100) light *= step; }
                }
                for (int y = 0; y < ViewPx; y++)
                {
                    for (int x = 0; x < ViewPx; x++) row[x + 1] = row[x] + open[y * ViewPx + x];
                    for (int x = 0; x < ViewPx; x++)
                    {
                        int i = (y0 + y) * SheetW + x0 + x, a = Math.Max(0, x - 3), b = Math.Min(ViewPx, x + 4);
                        var q = n[i].a >= 100 ? n[i] : new Color32(128, 230, 204, 0);
                        q.a = (byte)(255f * (row[b] - row[a]) / (b - a) + 0.5f); n[i] = q;
                        if (c[i].a >= 100) c[i].a = 255; else c[i] = mean;
                    }
                }
            });
        }

        /// All sheets as two texture arrays; the slice of each tree into `slices`. False without any.
        public static bool Arrays(List<GameObject> keys, Dictionary<GameObject, int> slices, out Texture2DArray colour, out Texture2DArray normals)
        {
            colour = normals = null; slices.Clear();
            foreach (var k in keys) if (!Sheets.ContainsKey(k)) return false;
            if (keys.Count == 0 || !SystemInfo.supports2DArrayTextures || keys.Count > SystemInfo.maxTextureArraySlices) return false;
            var f = Sheets[keys[0]].Colour;
            colour = new Texture2DArray(SheetW, SheetH, keys.Count, f.format, true, false) { name = "Biomes tree views", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 1 };
            normals = new Texture2DArray(SheetW, SheetH, keys.Count, f.format, true, true) { name = "Biomes tree view normals", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 1 };
            for (int i = 0; i < keys.Count; i++)
            {
                slices[keys[i]] = i;
                Graphics.CopyTexture(Sheets[keys[i]].Colour, 0, colour, i); Graphics.CopyTexture(Sheets[keys[i]].Normals, 0, normals, i);
            }
            // (nothing of the CPU's copy, which holds no picture)
            colour.Apply(false, true); normals.Apply(false, true);
            for (int i = 0; i < keys.Count; i++) { Graphics.CopyTexture(Sheets[keys[i]].Colour, 0, colour, i); Graphics.CopyTexture(Sheets[keys[i]].Normals, 0, normals, i); }
            return true;
        }
    }
}
