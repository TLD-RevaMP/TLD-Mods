using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace Biomes
{
    /// Far patches drawn together (2026-12-23). A 50 m patch of one tree kind is one mesh of pictures, so a forest out to
    /// 800 m was ~4900 separate draws and one to 1500 m ~12800: 49 -> 33 -> 27 fps on the bench, for the draws alone (all
    /// the pictures share one texture). Patches that are far off and done fading are merged, every kind together, into one
    /// mesh per 200 m square; a square is split into its patches again as soon as one of them has something to do (its
    /// trees come, its chunk goes), and merged anew once it has been quiet for a moment. What is drawn stays the same.
    public static partial class FarForest
    {
        public static bool Blocks = true;
        public static float BlockFromM = 300f;    // patches nearer than this stay on their own: their trees come soon
        /// (tree by tree, FarForest.Views, a patch's pictures stay as they are when its trees come: together everywhere)
        static float BlockFrom => PerTree && BlockNear ? 0f : BlockFromM;
        /// Tests: off keeps patches nearer than BlockFromM on their own.
        public static bool BlockNear = true;
        public static float BlockQuietS = 0.8f;
        public const double SquareM = 200;
        public static int BlockBuilds, BlockSplits; public static double BlockMaxMs;

        class Square
        {
            public readonly HashSet<Cell> Cells = new HashSet<Cell>();   // every patch that is ready, merged or not yet
            public int Merged; public float ChangedAt;
            public GameObject Go; public MeshRenderer R; public Vector3d Anchor; public double X, Z;
        }
        static readonly Dictionary<(long, long), Square> _squares = new Dictionary<(long, long), Square>();
        static readonly List<Cell> _near = new List<Cell>();
        static readonly List<(long, long)> _emptySquares = new List<(long, long)>();

        /// A patch far off, all its pictures shown and none of its trees standing: ready to be drawn with its neighbours.
        static void Join(Cell cell, double d2)
        {
            if (!Blocks || cell.Square != null || d2 < BlockFrom * BlockFrom || cell.Placed > 0 || cell.Cut != Shown || HideCards || cell.R is null) return;
            var key = ((long)Math.Floor(cell.Centre.x / SquareM), (long)Math.Floor(cell.Centre.z / SquareM));
            if (!_squares.TryGetValue(key, out var b)) _squares[key] = b = new Square { X = (key.Item1 + 0.5) * SquareM, Z = (key.Item2 + 0.5) * SquareM };
            b.Cells.Add(cell); b.ChangedAt = _now; cell.Square = b;
        }

        /// The patch is on its own again (and so are its neighbours, until they are merged without it).
        static void Leave(Cell cell)
        {
            var b = cell.Square;
            if (b == null) return;
            Split(b);
            b.Cells.Remove(cell); cell.Square = null; b.ChangedAt = _now;
        }

        static void Split(Square b)
        {
            if (b.Go is null) return;
            foreach (var c in b.Cells) if (c.InSquare) { c.InSquare = false; if (!(c.Mesh is null)) c.Mesh.SetActive(c.Shown); }
            UnityEngine.Object.Destroy(b.Go); b.Go = null; b.R = null; b.Merged = 0; BlockSplits++;
        }

        static readonly List<Vector3> _bv = new List<Vector3>(), _bn = new List<Vector3>(), _pv = new List<Vector3>(), _pn = new List<Vector3>();
        static readonly List<Vector2> _bu = new List<Vector2>(), _bu2 = new List<Vector2>(), _pu = new List<Vector2>(), _pu2 = new List<Vector2>(), _bu3 = new List<Vector2>(), _pu3 = new List<Vector2>();
        static readonly List<int> _bt = new List<int>(), _pt = new List<int>();

        /// Once a frame: one square merged at most, and each square on the camera that draws it (as CardLayer does for a patch).
        static void BlocksTick()
        {
            if (_squares.Count == 0) return;
            if (mainscript.s == null || mainscript.s.player == null) return;
            LookAtCamera();
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            Square next = null; double nextD2 = double.MaxValue;
            _emptySquares.Clear();
            foreach (var kv in _squares)
            {
                var b = kv.Value;
                if (b.Cells.Count == 0) { Split(b); _emptySquares.Add(kv.Key); continue; }
                if (!Blocks) { Split(b); foreach (var c in b.Cells) c.Square = null; b.Cells.Clear(); continue; }
                double dx = b.X - me.x, dz = b.Z - me.z, d2 = dx * dx + dz * dz;
                if (!(b.Go is null))
                {
                    int layer = CardsOnce && Math.Sqrt(d2) + SquareM * 0.71 + 35 < _nearFar ? CardsNearLayer : 0;
                    if (b.Go.layer != layer) b.Go.layer = layer;
                }
                if (b.Merged != b.Cells.Count && b.Cells.Count > 1 && _now - b.ChangedAt > BlockQuietS && d2 < nextD2) { next = b; nextD2 = d2; }
            }
            foreach (var k in _emptySquares) _squares.Remove(k);
            if (next == null) return;
            long t = System.Diagnostics.Stopwatch.GetTimestamp();
            // the patches the player has come near to stay on their own from here on: their trees are next
            double far = BlockFrom * 0.85; _near.Clear();
            foreach (var c in next.Cells) { double dx = c.Centre.x - me.x, dz = c.Centre.z - me.z; if (dx * dx + dz * dz < far * far) _near.Add(c); }
            if (_near.Count > 0) { Split(next); foreach (var c in _near) { next.Cells.Remove(c); c.Square = null; } }
            if (next.Cells.Count > 1) Merge(next); else next.Merged = next.Cells.Count;
            BlockMaxMs = Math.Max(BlockMaxMs, (System.Diagnostics.Stopwatch.GetTimestamp() - t) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
        }

        static void Merge(Square b)
        {
            _bv.Clear(); _bn.Clear(); _bu.Clear(); _bu2.Clear(); _bu3.Clear(); _bt.Clear();
            Material mat = null; Vector3d anchor = default; Bounds bounds = default; bool any = false;
            foreach (var c in b.Cells)
            {
                if (c.Mesh is null || c.R == null) continue;
                var m = c.Mesh.GetComponent<MeshFilter>().sharedMesh; if (m == null) continue;
                if (!any) { mat = c.R.sharedMaterial; anchor = c.Anchor; }
                var off = new Vector3((float)(c.Anchor.x - anchor.x), (float)(c.Anchor.y - anchor.y), (float)(c.Anchor.z - anchor.z));
                m.GetVertices(_pv); m.GetNormals(_pn); m.GetUVs(0, _pu); m.GetUVs(1, _pu2); m.GetUVs(2, _pu3); m.GetTriangles(_pt, 0);
                int s = _bv.Count;
                for (int i = 0; i < _pv.Count; i++) _bv.Add(_pv[i] + off);
                _bn.AddRange(_pn); _bu.AddRange(_pu); _bu2.AddRange(_pu2); _bu3.AddRange(_pu3);
                for (int i = 0; i < _pt.Count; i++) _bt.Add(_pt[i] + s);
                var mb = m.bounds; mb.center += off;
                if (any) bounds.Encapsulate(mb); else { bounds = mb; any = true; }
            }
            b.Merged = b.Cells.Count;
            if (!any) return;
            var mesh = new Mesh { name = "Biomes far forest" };
            if (_bv.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(_bv); mesh.SetNormals(_bn); mesh.SetUVs(0, _bu); if (_bu2.Count == _bv.Count) mesh.SetUVs(1, _bu2); if (_bu3.Count == _bv.Count) mesh.SetUVs(2, _bu3);
            mesh.SetTriangles(_bt, 0, false); mesh.bounds = bounds; mesh.UploadMeshData(true);
            var go = new GameObject("Biomes far forest");
            go.transform.position = mainscript.UnityPosFromGlobal(anchor);
            go.AddComponent<MeshFilter>().sharedMesh = mesh; go.AddComponent<DestroyMesh>().Mesh = mesh;
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = ShadowCastingMode.Off;
            var block = new MaterialPropertyBlock(); block.SetFloat("_Cutoff", Shown); r.SetPropertyBlock(block);
            if (!(b.Go is null)) { go.layer = b.Go.layer; UnityEngine.Object.Destroy(b.Go); }
            b.Go = go; b.R = r; b.Anchor = anchor; BlockBuilds++;
            foreach (var c in b.Cells) if (!c.InSquare) { c.InSquare = true; if (!(c.Mesh is null)) c.Mesh.SetActive(false); }
        }

        static void BlocksReposition()
        {
            foreach (var b in _squares.Values) if (b.Go != null) b.Go.transform.position = mainscript.UnityPosFromGlobal(b.Anchor);
        }

        static void BlocksReset()
        {
            foreach (var b in _squares.Values) { if (!(b.Go is null)) UnityEngine.Object.Destroy(b.Go); foreach (var c in b.Cells) { c.Square = null; c.InSquare = false; } }
            _squares.Clear();
        }

        /// Tests: squares drawn, the patches in them, the shown patches still on their own, and whether any patch is drawn
        /// twice or not at all.
        public static string BlockStats()
        {
            int squares = 0, merged = 0, alone = 0, twice = 0, lost = 0;
            foreach (var b in _squares.Values) if (!(b.Go is null)) squares++;
            foreach (var d in _cells.Values) foreach (var l in d.Values) foreach (var c in l)
            {
                if (c.Mesh is null || !c.Shown) continue;
                bool own = c.Mesh.activeSelf;
                if (c.InSquare) { merged++; if (own) twice++; if (c.Square == null || c.Square.Go == null) lost++; } else { alone++; if (!own) lost++; }
            }
            return squares + " squares of " + merged + " patches, " + alone + " alone, twice " + twice + ", lost " + lost + ", merges " + BlockBuilds + ", splits " + BlockSplits + ", longest merge " + BlockMaxMs.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " ms";
        }

        /// Tests: drawn together (1) or every patch on its own (0), live.
        public static string UseBlocks(int on) { Blocks = on != 0; return "blocks " + Blocks; }
    }
}
