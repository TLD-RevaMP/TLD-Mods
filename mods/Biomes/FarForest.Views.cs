using System;
using System.Collections.Generic;
using UnityEngine;

namespace Biomes
{
    /// Real trees up close, pictures from the right side beyond, tree by tree (GPU trees, 2026-12-24).
    ///
    /// Measured on a playtest's recording (1440p, Ultra): the graphics card's time is 7 ms plus
    /// 0.22 ms per million triangles, and a dense forest drew 40-80 million, nearly all of them trees past 50 m. Those are now
    /// two triangles each (Biomes/TreeViews, Impostors.Views). A tree changes over RealBandM metres in a screen-door pattern
    /// both shaders share, so nothing pops and no patch switches as a whole.
    public static partial class FarForest
    {
        /// Tests: off keeps the one-sided pictures and whole patches switching, as before.
        public static bool UseViews = true;
        public static float RealBandM = 12f;
        /// Tests: a fixed distance (m) instead of the one from the setting.
        public static float RealTestM;
        /// Real trees stand to here (m): three tenths of the full model distance (Ultra 66, Medium 45).
        public static float RealM => RealTestM > 0 ? RealTestM : Mathf.Clamp(NearM * 0.3f, 30f, 120f);
        /// In a mirror real trees stand to here (m).
        public static float MirrorRealM = 12f;
        static Material _viewMat; static Texture2DArray _views, _viewNormals;
        static readonly Dictionary<GameObject, int> _slices = new Dictionary<GameObject, int>();
        static readonly List<Vector2> _uv3 = new List<Vector2>();
        static readonly int NearId = Shader.PropertyToID("_BiomesNear");

        static bool PerTree => Gpu && UseViews && Billboards && _viewMat != null;
        /// Patches within this distance keep their trees' places for drawing: for the real trees, and for every shadow.
        static float NearNow => !PerTree ? NearM : Mathf.Max(RealM + RealBandM, Settings.Shadows && QualitySettings.shadows != ShadowQuality.Disable ? (TreeShadowM > 0 ? Mathf.Min(TreeShadowM, QualitySettings.shadowDistance) : QualitySettings.shadowDistance) : 0f);
        /// Trees cast their shadow from pictures beyond this (m).
        static float ProxyFromM => PerTree && ShadowProxyM <= 0 ? PictureShadowsM : ShadowProxyM;

        static Vector4 NearFor(float real) => new Vector4(real - RealBandM * 0.5f, real + RealBandM * 0.5f, 0, 0);
        static void SetNear(bool mirror = false) => Shader.SetGlobalVector(NearId, !PerTree ? Vector4.zero : mirror ? new Vector4(MirrorRealM, MirrorRealM + 4f, 0, 0) : NearFor(RealM));

        static void MakeCards(objGenScript.categoryClass c, Cell cell)
        {
            cell.Mesh = Build(c, cell); _buildsThisFrame++;
            if (!(cell.Mesh is null)) { cell.R = cell.Mesh.GetComponent<MeshRenderer>(); cell.Cut = Hidden; cell.LastT = -1; cell.Shown = cell.Mesh.activeSelf; Apply(cell); }
        }

        static void MakeViews(List<GameObject> keys)
        {
            DropViews();
            if (Shaders.TreeViews == null || !Impostors.Arrays(keys, _slices, out _views, out _viewNormals)) return;
            _viewMat = new Material(Shaders.TreeViews) { color = Color.white, name = "tree views", renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest };
            _viewMat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF"); _viewMat.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
            _viewMat.SetTexture("_Views", _views); _viewMat.SetTexture("_ViewNormals", _viewNormals);
            Plugin.Log.LogInfo($"far forest: {keys.Count} trees from {Impostors.Views} sides each, taken in {Impostors.ViewsMs:0} ms");
        }

        static void DropViews()
        {
            if (_viewMat != null) UnityEngine.Object.Destroy(_viewMat);
            if (_views != null) UnityEngine.Object.Destroy(_views);
            if (_viewNormals != null) UnityEngine.Object.Destroy(_viewNormals);
            _viewMat = null; _views = _viewNormals = null; _slices.Clear();
        }

        /// The trees of `from` within `m` metres (level) of `at`, added to `to`.
        static int CopyNear(List<Matrix4x4> from, ref Matrix4x4[] to, int count, Vector3 at, float m)
        {
            if (to.Length < count + from.Count) Array.Resize(ref to, Math.Max(count + from.Count, to.Length * 2));
            float m2 = m * m;
            for (int i = 0; i < from.Count; i++)
            {
                var t = from[i]; float dx = t.m03 - at.x, dz = t.m23 - at.z;
                if (dx * dx + dz * dz < m2) to[count++] = t;
            }
            return count;
        }

        /// Tests: what is on, and the distance.
        public static string ViewStats() => $"per tree {PerTree}, real to {RealM:0} m, patches to {NearNow:0} m, shadow pictures from {ProxyFromM:0} m, sheets {Impostors.Sheets.Count} in {Impostors.ViewsMs:0} ms, real parts drawn {GpuTrees}";
        /// Tests: every patch's cards made again (after UseViews changed).
        public static string Remake(bool views) { UseViews = views; Billboards = !Billboards; SetBillboards(!Billboards); return ViewStats(); }
    }
}
