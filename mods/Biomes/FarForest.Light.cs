using System;
using System.Collections.Generic;
using UnityEngine;

namespace Biomes
{
    /// Lighter trees for the middle distance (GPU trees, 2026-12-23).
    ///
    /// A pack tree has thousands of leaf cards. On Ultra the trees out to 220 m, and their shadows in four cascades, came
    /// to 40-65 million triangles a frame (a playtest's recording: 130 fps on open land, 55 in forest, the graphics card
    /// the limit). From LightM on, a leaf card is a few pixels: there a tree keeps a share of its cards, each made larger
    /// so the crown covers the same area. The trunk stays whole. Which cards stay is a fixed choice per model, so a tree
    /// looks the same every time and on every machine.
    public static partial class FarForest
    {
        /// From this distance (m) on, a patch's trees are the lighter ones (0: never); their shadows from LightShadowM on.
        public static float LightM = 60f, LightShadowM = 25f;
        /// The share of the leaf cards that stays.
        public static float LightKeep = 0.35f;
        /// How much of the lost area the cards that stay make up for (1: all of it; they overlap less than before, so all of it is too much).
        public static float LightFill = 0.9f;
        static float _lightMWas = -1;
        static readonly Queue<Part> _lightTodo = new Queue<Part>();
        /// Tests: triangles of all parts, full and light, and the longest a part took to make (ms).
        public static int LightFull, LightLess, LightParts; public static double LightWorstMs;

        /// Tests: million triangles of the near trees as last gathered: seen, and in shadow blocks (each drawn once per cascade it reaches).
        public static string LightTriangles()
        {
            double seen = 0, shade = 0; double T(Part p) => p.Mesh != null ? p.Mesh.GetIndexCount(p.Sub) / 3e6 : 0;
            foreach (var p in _parts) seen += T(p) * (p.Count + p.CountFar);
            foreach (var b in _blocks.Values) if (b.Used) foreach (var kv in b.Parts) shade += T(kv.Key) * kv.Value.Count;
            return $"seen {seen:0.0} shadow {shade:0.0} | parts {LightParts}, triangles {LightFull} -> {LightLess}, waiting {_lightTodo.Count}, worst {LightWorstMs:0.0} ms";
        }

        /// One a frame, as models come into use.
        static void MakeLight(Part p)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                if (p.Mesh == null || !p.Mesh.isReadable || !(p.Mat.renderQueue >= 2450 || p.Mat.IsKeywordEnabled("_ALPHATEST_ON"))) return;   // leaves only
                var tris = p.Mesh.GetTriangles(p.Sub);
                var mesh = Lighter(p.Mesh, tris, LightKeep, LightFill, out int less);
                LightFull += tris.Length / 3; LightLess += mesh != null ? less : tris.Length / 3;
                if (mesh == null) return;
                var q = new Part { Mesh = mesh, Sub = 0, Mat = p.Mat, Local = p.Local, Layer = p.Layer, Cast = p.Cast, Receive = p.Receive };
                _parts.Add(q); p.Light = q; LightParts++; _gpuDirty = true;
            }
            catch (Exception e) { Plugin.Once("lighter tree", e); }
            finally { LightWorstMs = Math.Max(LightWorstMs, (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency); }
        }

        /// A mesh of a share of the cards (pieces joined by shared corners) of these triangles; null when there is nothing to gain.
        static Mesh Lighter(Mesh full, int[] tris, float keep, float fill, out int left)
        {
            left = 0;
            var v = full.vertices; var uv = full.uv; var n = full.normals;
            // corners at the same place are one corner: the packs' faces don't share vertices
            var at = new Dictionary<Vector3, int>(); var parent = new List<int>(); var corner = new int[tris.Length];
            int Root(int a) { while (parent[a] != a) a = parent[a] = parent[parent[a]]; return a; }
            for (int i = 0; i < tris.Length; i++)
            {
                if (!at.TryGetValue(v[tris[i]], out int c)) { c = parent.Count; at[v[tris[i]]] = c; parent.Add(c); }
                corner[i] = c;
            }
            for (int i = 0; i < tris.Length; i += 3) { int a = Root(corner[i]); parent[Root(corner[i + 1])] = a; parent[Root(corner[i + 2])] = a; }
            var sum = new Dictionary<int, Vector3>(); var num = new Dictionary<int, int>(); var order = new Dictionary<int, int>();
            for (int i = 0; i < tris.Length; i++)
            {
                int c = Root(corner[i]); sum.TryGetValue(c, out var s); sum[c] = s + v[tris[i]]; num.TryGetValue(c, out int k); num[c] = k + 1;
                if (!order.ContainsKey(c)) order[c] = order.Count;
            }
            if (order.Count < 40) return null;   // (a crown of a few big pieces: each one would be missed)
            float grow = Mathf.Sqrt(1f + (1f / keep - 1f) * fill);
            var ov = new List<Vector3>(); var ouv = new List<Vector2>(); var on = new List<Vector3>(); var ot = new List<int>(); var made = new Dictionary<(int, int), int>();
            for (int i = 0; i < tris.Length; i++)
            {
                int c = Root(corner[i]);
                // the golden ratio's multiples: evenly spread over the cards in their order in the model, so over the crown
                double pick = order[c] * 0.6180339887498949; if (pick - Math.Floor(pick) >= keep) continue;
                if (!made.TryGetValue((c, tris[i]), out int o))
                {
                    var mid = sum[c] / num[c]; o = ov.Count; made[(c, tris[i])] = o;
                    ov.Add(mid + (v[tris[i]] - mid) * grow); if (uv.Length > 0) ouv.Add(uv[tris[i]]); if (n.Length > 0) on.Add(n[tris[i]]);
                }
                ot.Add(o);
            }
            if (ot.Count == 0) return null;
            left = ot.Count / 3;
            var m = new Mesh { name = full.name + " light" };
            if (ov.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(ov); if (ouv.Count > 0) m.SetUVs(0, ouv); if (on.Count > 0) m.SetNormals(on); m.SetTriangles(ot, 0); m.RecalculateBounds();
            return m;
        }
    }
}
