using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using TLDRevamp.Multiplayer;
using UnityEngine;

namespace HeadUnit
{
    /// Route numbers on the map, as the Road Signs mod gives them (the same on every player's map: its numbers are the
    /// host's): read by reflection from RoadSigns.RouteNumbers (Version, Snapshot: identity a, b, number), so neither
    /// mod needs the other. A route's identity is its smallest road link; its number is drawn in a small box at that
    /// link's middle, found in TLD Revamp's road atlas. At the far zooms only where that link is drawn (the main road
    /// or a way back to it). Without Road Signs or the atlas: no numbers.
    public sealed partial class MapView
    {
        private sealed class Label { public int N; public string S; public double X, Z; public bool Found; public float TriedAt = -10f; }
        private static readonly Dictionary<(long, long), Label> _labels = new Dictionary<(long, long), Label>();
        private static Func<int> _numbersVersion;
        private static Func<long[]> _numbersSnapshot;
        private static Func<double[]> _anchors;
        private static double[] _anchorPts = new double[0];
        private static readonly Dictionary<int, string> _texts = new Dictionary<int, string>();
        private static float _numbersLookAt, _labelsAt;
        private static int _numbersSeen = -1;
        private static volatile HashSet<(long, long)> _shownFar = new HashSet<(long, long)>();
        public static int LabelsDrawn, LabelsKnown;

        /// Road Signs' number table, if that mod is loaded (looked for every few seconds until found).
        private static bool NumbersLinked()
        {
            if (_numbersVersion != null) return true;
            if (Time.realtimeSinceStartup < _numbersLookAt) return false;
            _numbersLookAt = Time.realtimeSinceStartup + 5f;
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var t = asm.GetType("RoadSigns.RouteNumbers", false);
                    if (t == null) continue;
                    var v = t.GetProperty("Version", BindingFlags.Public | BindingFlags.Static)?.GetGetMethod();
                    var s = t.GetMethod("Snapshot", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                    if (v == null || s == null) return false;
                    _numbersVersion = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), v);
                    _numbersSnapshot = (Func<long[]>)Delegate.CreateDelegate(typeof(Func<long[]>), s);
                    // each built sign's route number where its side road leaves the main road (the near zooms)
                    var an = asm.GetType("RoadSigns.Signs", false)?.GetMethod("Anchors", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                    if (an != null) _anchors = (Func<double[]>)Delegate.CreateDelegate(typeof(Func<double[]>), an);
                    return true;
                }
            }
            catch (Exception e) { _workerError = "route numbers: " + e.Message; }
            return false;
        }

        /// Main thread, about once a second: the table read again when it changed; labels not placed yet looked for in
        /// the atlas (a link is kept in its lower or left dot's chunk).
        private static void LabelsTick()
        {
            if (Time.realtimeSinceStartup < _labelsAt) return;
            _labelsAt = Time.realtimeSinceStartup + 1f;
            if (!NumbersLinked() || !AtlasReady()) return;
            int v = _numbersVersion();
            if (v != _numbersSeen)
            {
                _numbersSeen = v;
                var a = _numbersSnapshot();
                var keep = new HashSet<(long, long)>();
                for (int i = 0; i + 2 < a.Length; i += 3)
                {
                    var k = (a[i], a[i + 1]); keep.Add(k);
                    if (_labels.TryGetValue(k, out var l)) { if (l.N != (int)a[i + 2]) { l.N = (int)a[i + 2]; l.S = null; } }
                    else _labels[k] = new Label { N = (int)a[i + 2] };
                }
                var gone = new List<(long, long)>();
                foreach (var k in _labels.Keys) if (!keep.Contains(k)) gone.Add(k);
                foreach (var k in gone) _labels.Remove(k);
            }
            LabelsKnown = _labels.Count;
            if (_anchors != null) _anchorPts = _anchors();
            int tries = 0;
            foreach (var kv in _labels)
            {
                var l = kv.Value;
                if (l.Found || Time.realtimeSinceStartup - l.TriedAt < 3f || tries >= 16) continue;
                tries++; l.TriedAt = Time.realtimeSinceStartup;
                PlaceLabel(kv.Key, l);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PlaceLabel((long, long) key, Label l)
        {
            foreach (long dot in new[] { key.Item1, key.Item2 })
            {
                RoadAtlas.NodeChunk(dot, out int i, out int j, out _);
                var c = RoadAtlas.Chunk(i, j);
                if (c?.Links == null) continue;
                foreach (var lk in c.Links)
                {
                    if (lk == null || Math.Min(lk.From, lk.To) != key.Item1 || Math.Max(lk.From, lk.To) != key.Item2) continue;
                    var p = lk.Coarse != null && lk.Coarse.Length >= 4 ? lk.Coarse : lk.Path;
                    Middle(p, out l.X, out l.Z);
                    l.Found = true;
                    return;
                }
            }
        }

        /// The point halfway along a course (x, z pairs).
        internal static void Middle(double[] p, out double x, out double z)
        {
            double total = 0;
            for (int k = 2; k + 1 < p.Length; k += 2) total += Math.Sqrt((p[k] - p[k - 2]) * (p[k] - p[k - 2]) + (p[k + 1] - p[k - 1]) * (p[k + 1] - p[k - 1]));
            double half = total / 2, run = 0;
            for (int k = 2; k + 1 < p.Length; k += 2)
            {
                double seg = Math.Sqrt((p[k] - p[k - 2]) * (p[k] - p[k - 2]) + (p[k + 1] - p[k - 1]) * (p[k + 1] - p[k - 1]));
                if (run + seg >= half && seg > 0)
                {
                    double t = (half - run) / seg;
                    x = p[k - 2] + (p[k] - p[k - 2]) * t; z = p[k - 1] + (p[k + 1] - p[k - 1]) * t;
                    return;
                }
                run += seg;
            }
            x = p[0]; z = p[1];
        }

        // 3 x 5 digits, rows top to bottom
        private static readonly string[] Digits =
        {
            "111101101101111", "010110010010111", "111001111100111", "111001111001111", "101101111001001",
            "111100111001111", "111100111101111", "111001001001001", "111101111101111", "111101111001111",
        };
        private readonly List<RectInt> _placed = new List<RectInt>();

        /// The numbers in reach drawn as small boxes, `scale` pixels a font pixel; one over another is left out.
        private void DrawLabels(bool far, int scale)
        {
            LabelsDrawn = 0;
            _placed.Clear();
            var shown = _shownFar;
            foreach (var kv in _labels)
            {
                var l = kv.Value;
                if (!l.Found || (far && !shown.Contains(kv.Key))) continue;
                // the picture's frame of this redraw (Draw sets it first)
                float dx = (float)(l.X - _lCentre.x), dz = (float)(l.Z - _lCentre.z);
                var c = new Vector2(_lCx + (dx * _lRight.x + dz * _lRight.z) * _lScale, _lCy + (dx * _lFwd.x + dz * _lFwd.z) * _lScale);
                if (Box(l.S ?? (l.S = l.N.ToString()), c, scale)) LabelsDrawn++;
            }
            // the near zooms: each sign's route at its side road's start (a route's identity link can be far away)
            if (!far)
            {
                var ap = _anchorPts;
                for (int i = 0; i + 2 < ap.Length; i += 3)
                {
                    float dx = (float)(ap[i] - _lCentre.x), dz = (float)(ap[i + 1] - _lCentre.z);
                    var c = new Vector2(_lCx + (dx * _lRight.x + dz * _lRight.z) * _lScale, _lCy + (dx * _lFwd.x + dz * _lFwd.z) * _lScale);
                    int n = (int)ap[i + 2];
                    if (!_texts.TryGetValue(n, out var t)) _texts[n] = t = n.ToString();
                    if (Box(t, c, scale)) LabelsDrawn++;
                }
            }
            // the main road: "1" halfway along its pieces, at least a fifth of the picture apart
            var roads = far ? _atlasSnapshot : _snapshot;
            _ones.Clear();
            foreach (var r in roads)
            {
                if (!r.Main || !r.Built || r.Xz == null || r.Xz.Length < 4) continue;
                if (double.IsNaN(r.MidX)) Middle(r.Xz, out r.MidX, out r.MidZ);
                float dx = (float)(r.MidX - _lCentre.x), dz = (float)(r.MidZ - _lCentre.z);
                var c = new Vector2(_lCx + (dx * _lRight.x + dz * _lRight.z) * _lScale, _lCy + (dx * _lFwd.x + dz * _lFwd.z) * _lScale);
                bool near = false;
                foreach (var o1 in _ones) if ((o1 - c).sqrMagnitude < 60f * 60f) { near = true; break; }
                if (near) continue;
                if (Box("1", c, scale)) _ones.Add(c);
            }
            // near in, no piece's middle in the picture: "1" on the main road where it is nearest the picture's upper
            // middle (the way ahead)
            if (_ones.Count == 0)
            {
                float tx = Wpx * 0.5f, ty = Hpx * 0.62f;
                double bestD = double.MaxValue; Vector2 best = default;
                foreach (var r in roads)
                {
                    if (!r.Main || !r.Built || r.Xz == null) continue;
                    var xz = r.Xz;
                    for (int k = 0; k + 1 < xz.Length; k += 2)
                    {
                        float dx = (float)(xz[k] - _lCentre.x), dz = (float)(xz[k + 1] - _lCentre.z);
                        float px = _lCx + (dx * _lRight.x + dz * _lRight.z) * _lScale, py = _lCy + (dx * _lFwd.x + dz * _lFwd.z) * _lScale;
                        if (px < 8 || py < 8 || px > Wpx - 8 || py > Hpx - 8) continue;
                        double d = (px - tx) * (px - tx) + (py - ty) * (py - ty);
                        if (d < bestD) { bestD = d; best = new Vector2(px, py); }
                    }
                }
                if (bestD < double.MaxValue) Box("1", best, scale);
            }
        }
        private readonly List<Vector2> _ones = new List<Vector2>();

        /// A number in a box centred on c (false: off the picture or over another).
        private bool Box(string s, Vector2 c, int scale)
        {
            int w = (s.Length * 4 - 1) * scale + 4, h = 5 * scale + 4;
            int x0 = Mathf.RoundToInt(c.x) - w / 2, y0 = Mathf.RoundToInt(c.y) - h / 2;
            if (x0 < 0 || y0 < 0 || x0 + w > Wpx || y0 + h > Hpx) return false;
            var r = new RectInt(x0 - 1, y0 - 1, w + 2, h + 2);
            foreach (var o in _placed) if (o.Overlaps(r)) return false;
            _placed.Add(r);
            // a box: dark inside, a bright edge (as a route shield), the digits bright
            for (int y = y0; y < y0 + h; y++)
                for (int x = x0; x < x0 + w; x++)
                    Dot(x, y, x == x0 || x == x0 + w - 1 || y == y0 || y == y0 + h - 1 ? _car : _bg);
            int tx = x0 + 2;
            foreach (char ch in s)
            {
                var g = Digits[ch - '0'];
                for (int row = 0; row < 5; row++)
                    for (int col = 0; col < 3; col++)
                        if (g[row * 3 + col] == '1')
                            for (int sy = 0; sy < scale; sy++)
                                for (int sx = 0; sx < scale; sx++)
                                    Dot(tx + col * scale + sx, y0 + h - 3 - row * scale - sy, _car);
                tx += 4 * scale;
            }
            return true;
        }
    }
}
