using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Biomes
{
    /// GPU trees in mirrors (2026-12-24). A car mirror is a camera of its own. The near trees were one batch for every
    /// camera, and Unity culls a batch as a whole: each mirror drew every tree within ~100 m on all sides at full detail
    /// (a playtest's recording, standing beside two cars in a forest: 80 million triangles a frame, 23 without the cars).
    /// Now the batch is for the player's cameras only, and a mirror gets its own just before it draws: the patches it can
    /// see, in the lighter models (FarForest.Light) from a few metres on, as its picture is a few hundred pixels.
    public static partial class FarForest
    {
        /// Tests: off gives every camera the whole near batch, as before.
        public static bool Mirrors = true;
        static bool _mirrorsWas = true, _hooked;
        /// In a mirror a patch's trees are the lighter ones from this distance (m).
        public static float MirrorLightM = 12f;
        public static int MirrorDraws, MirrorTrees;
        static readonly Plane[] _mirrorPlanes = new Plane[6];
        static readonly Dictionary<Part, ShadowPart> _mirrorParts = new Dictionary<Part, ShadowPart>();

        static void HookMirrors()
        {
            if (_hooked) return;
            _hooked = true; Camera.onPreCull += MirrorTreesFor; Camera.onPostRender += AfterMirror;
        }

        static bool _nearMirror;
        static void AfterMirror(Camera cam) { if (_nearMirror) { _nearMirror = false; SetNear(); } }

        static void MirrorTreesFor(Camera cam)
        {
            if (!Gpu || !Mirrors || !PerCamera || SkipMain || _drawn.Count == 0 || cam == null) return;
            // only cameras that draw the world into a picture; the player's have the trees already
            if (cam.targetTexture == null || cam.orthographic || (cam.cullingMask & 1) == 0 || cam.cameraType != CameraType.Game || _viewCams.Contains(cam)) return;
            // (beyond a few metres a mirror shows the trees' pictures)
            bool perTree = PerTree;
            if (perTree) { SetNear(true); _nearMirror = true; }
            try
            {
                GeometryUtility.CalculateFrustumPlanes(cam, _mirrorPlanes);
                foreach (var sp in _mirrorParts.Values) sp.Count = 0;
                var at = cam.transform.position; float far = cam.farClipPlane; int trees = 0;
                foreach (var (cell, _) in _drawn)
                {
                    var b = cell.Gpu.Bounds; float dist = Mathf.Sqrt(b.SqrDistance(at));
                    if (dist > far || perTree && dist > MirrorRealM + 4f || !GeometryUtility.TestPlanesAABB(_mirrorPlanes, b)) continue;
                    foreach (var kv in cell.Gpu.ByPart)
                    {
                        var p = !perTree && dist > MirrorLightM && LightM > 0 && kv.Key.Light != null ? kv.Key.Light : kv.Key;
                        if (!_mirrorParts.TryGetValue(p, out var sp)) _mirrorParts[p] = sp = new ShadowPart();
                        if (perTree) { int was = sp.Count; sp.Count = CopyNear(kv.Value, ref sp.M, was, at, MirrorRealM + 4f); trees += sp.Count - was; continue; }
                        int need = sp.Count + kv.Value.Count;
                        if (sp.M.Length < need) Array.Resize(ref sp.M, Math.Max(need, sp.M.Length * 2));
                        kv.Value.CopyTo(sp.M, sp.Count); sp.Count = need; trees += kv.Value.Count;
                    }
                }
                foreach (var kv in _mirrorParts)
                {
                    var p = kv.Key; var sp = kv.Value;
                    if (sp.Count == 0) continue;
                    var rp = Params(p, ShadowCastingMode.Off);
                    rp.camera = cam; rp.worldBounds = new Bounds(at, Vector3.one * (far * 2f + 50f));
                    for (int start = 0; start < sp.Count; start += 1023) { int n = Math.Min(1023, sp.Count - start); Lit(ref rp, n); Graphics.RenderMeshInstanced(rp, p.Mesh, p.Sub, sp.M, n, start); }
                }
                MirrorDraws++; MirrorTrees = trees;
            }
            catch (Exception e) { Plugin.Once("trees in mirrors", e); Mirrors = false; }
        }
    }
}
