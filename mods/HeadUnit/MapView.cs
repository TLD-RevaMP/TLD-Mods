using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using UnityEngine;

namespace HeadUnit
{
    /// The NAV tab's map, drawn in the screen's phosphor as the rest of the CRT: the game's roads around the car (the
    /// road generators' pieces in the loaded area: their bones where a piece is built, a dashed line from end to end
    /// where it isn't yet), the main road brighter, the road ahead brightest, the car as a chevron, heading up, on a
    /// dot grid. Redrawn up to 30 times a second (twice a second looked like an old car's navigation, playtest
    /// 2026-10-15), 15 at 5 km and 10 at 10 km, on this machine only.
    ///
    /// The far zooms (5 and 10 km, 2026-12-20) show what the road generators hold around the player: the roads of the
    /// chunks they keep, a few km to over 10 km depending on where the car is in its 10 km chunk. So that a far zoom
    /// costs the frame no more than a near one, the drawing is split:
    ///  - every few seconds, on the main thread, the roads the generators hold are copied once each into plain arrays
    ///    (a road's bones never change once it is built; only new roads are copied) (RoadCopy);
    ///  - a worker thread picks the roads in reach of the car and thins each to about a pixel at the zoom shown, into
    ///    a flat list of segments (Segments), rebuilt when the car has moved a tenth of the view or the zoom changes;
    ///  - each redraw only turns that list into pixels.
    public sealed partial class MapView : IDisposable
    {
        public const int Wpx = 301, Hpx = 220;                      // the map's window (602 × 440 on the screen), a pixel every two
        /// Metres from the car to the top edge. Only ever appended to: the car's shared state keeps the index.
        public static readonly float[] Zooms = { 60f, 120f, 250f, 500f, 1000f, 2000f, 5000f, 10000f, 25000f, 50000f, 100000f };
        public int Zoom = 2;
        public Texture2D Texture;
        private readonly Color32[] _px = new Color32[Wpx * Hpx], _clear = new Color32[Wpx * Hpx];
        public static readonly float FrameS = 1f / 30f, FarFrameS = 1f / 15f, FarthestFrameS = 1f / 10f;
        /// From this zoom on the map is redrawn every FarFrameS, the farthest every FarthestFrameS: measured in the game
        /// (2026-12-20, bench, standing), 10 km drew ~5.5k segments in 1.05 ms a redraw against 2 km's 0.36 ms; at 10 a
        /// second that is ~10.5 ms a second, as 2 km at 30. A pixel there is 57 m: a tenth of a second moves the car
        /// under one.
        public const int FarZoom = 6;
        /// From 25 km on (index 8) the roads come from TLD Revamp's road atlas (MapView.Atlas.cs): the game holds roads
        /// only ~13-20 km around the car. Without the atlas the zoom ends at 10 km.
        public const int AtlasZoom = 8, NearMaxZoom = 7;
        /// The farthest zoom offered now: 100 km with the atlas, 10 km without.
        public static int MaxZoomNow => AtlasReady() ? Zooms.Length - 1 : NearMaxZoom;

        /// North up (the compass pressed) or the car's heading up; the view's middle moved from the car by dragging
        /// (metres, world x/z). This machine's own view: not shared.
        public bool NorthUp;
        public double PanX, PanZ;
        public bool Panned => PanX != 0 || PanZ != 0;
        // the last picture's frame, for turning a pixel back into the world (Grab, DragTo)
        private Vector3d _lCentre; private Vector3 _lFwd = Vector3.forward, _lRight = Vector3.right; private float _lScale = 1f, _lCx, _lCy;
        private double _grabX, _grabZ; private bool _grabbing;
        private readonly Color32 _bg = new Color32(5, 8, 6, 255), _road, _unbuilt, _ahead, _car;
        /// The main road's colour and the other roads' (the probe counts them).
        public readonly Color32 MainColor, RoadColor, LoopColor;
        private readonly Color32 _faint;
        private float _next;

        // --- what is drawn: the worker's last list, in metres from its origin (where the car was when it was built)
        private sealed class Segments
        {
            public double Ox, Oz;
            public int Zoom, Count, Roads;
            public float[] P;                        // x0, z0, x1, z1 per segment
            public byte[] Style;                     // Style* per segment
            public double BuildMs;
        }
        private const byte StyleMain = 0, StyleMainUnbuilt = 1, StyleRoad = 2, StyleUnbuilt = 3, StyleLoop = 4, StyleFaint = 5;
        private volatile Segments _ready;
        private int _busy;                           // 1 while a worker builds for this view
        private double _builtX = double.NaN, _builtZ, _builtZoomM;
        private int _builtVersion = -1;
        private bool _builtAtlas;

        // --- the roads the generators hold, copied (shared by every unit's map; filled on the main thread, the arrays
        // never change after that, so a worker may read them)
        private sealed class RoadCopy
        {
            public double[] Xz;                      // x, z per point
            public bool Built, Main;
            public double MinX, MinZ, MaxX, MaxZ;
            public bool Loop;                        // the atlas's: a side road on a way back to the main road (MapLoops)
            public double MidX = double.NaN, MidZ;   // halfway along it (the main road's "1" label), worked out once
            public int Count;                        // the bones it was copied from (a road built later is copied again)
        }
        private static float _roadsAt;
        private static readonly Dictionary<roadGenScript.roadClass, RoadCopy> _copies = new Dictionary<roadGenScript.roadClass, RoadCopy>();
        private static readonly HashSet<roadGenScript.roadClass> _seen = new HashSet<roadGenScript.roadClass>();
        private static readonly List<roadGenScript.roadClass> _gone = new List<roadGenScript.roadClass>();
        private static RoadCopy[] _snapshot = new RoadCopy[0];
        private static int _version;
        /// Seconds between two looks at what the generators hold.
        public const float RoadsEveryS = 3f;

        // --- measurements (the probe reads them)
        public static double LastSnapshotMs, MaxSnapshotMs, LastDrawMs, MaxDrawMs, DrawMsSum;
        public static long Draws, Builds;
        private static volatile string _workerError;

        public MapView(Color accent)
        {
            Color32 Lit(float k) => new Color32((byte)(5 + accent.r * 250f * k), (byte)(8 + accent.g * 247f * k), (byte)(6 + accent.b * 249f * k), 255);
            _ahead = _car = Lit(1f); MainColor = Lit(0.7f); RoadColor = Lit(0.42f); _road = RoadColor; _unbuilt = Lit(0.2f);
            LoopColor = Lit(0.55f); _faint = Lit(0.24f);
            var dot = Lit(0.16f);
            for (int y = 0; y < Hpx; y++) for (int x = 0; x < Wpx; x++) _clear[y * Wpx + x] = x % 8 == 4 && y % 8 == 4 ? dot : _bg;
            Texture = new Texture2D(Wpx, Hpx, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        }

        public void Dispose() { if (Texture != null) UnityEngine.Object.Destroy(Texture); }

        public void ZoomBy(int d) => SetZoom(Zoom + d);
        /// The zoom the car's screen is at (UnitState.Zoom): redrawn at once when it changes.
        public void SetZoom(int z) { z = Mathf.Clamp(z, 0, Zooms.Length - 1); if (z != Zoom) { Zoom = z; _next = 0f; } }

        public static string ZoomText(int z) { float m = Zooms[z]; return m >= 1000f ? $"{m / 1000f:0.#} km" : $"{m:0} m"; }

        /// The farthest a point in the picture is from the car: its top corners, 150 px across and 176 px up from the
        /// car, at 176 px to the zoom's distance.
        public static double Reach(int zoom) => Zooms[zoom] * 1.32;

        public void Draw(Transform car, List<Vector3d> ahead)
        {
            if (Time.realtimeSinceStartup < _next || mainscript.s == null) return;
            _next = Time.realtimeSinceStartup + (Zoom >= Zooms.Length - 3 ? FarthestFrameS : Zoom >= FarZoom ? FarFrameS : FrameS);
            long t0 = Stopwatch.GetTimestamp();
            var pos = mainscript.GlobalFromUnityPos(car.position);
            var cfwd = car.forward; cfwd.y = 0f;
            if (cfwd.sqrMagnitude < 1e-4f) cfwd = Vector3.forward;
            cfwd.Normalize();
            var fwd = NorthUp ? Vector3.forward : cfwd;
            var right = new Vector3(fwd.z, 0f, -fwd.x);
            // the car near the bottom middle (most of the picture is the road ahead); north up, in the middle
            float scale = Hpx * 0.8f / Zooms[Zoom];             // pixels a metre
            float cx = Wpx * 0.5f, cy = NorthUp ? Hpx * 0.5f : Hpx * 0.2f;
            var centre = new Vector3d(pos.x + PanX, pos.y, pos.z + PanZ);
            _lCentre = centre; _lFwd = fwd; _lRight = right; _lScale = scale; _lCx = cx; _lCy = cy;
            Vector2 P(Vector3d g)
            {
                float dx = (float)(g.x - centre.x), dz = (float)(g.z - centre.z);
                return new Vector2(cx + (dx * right.x + dz * right.z) * scale, cy + (dx * fwd.x + dz * fwd.z) * scale);
            }

            bool atlas = Zoom >= AtlasZoom && AtlasReady();
            if (atlas) AtlasTick(centre.x, centre.z, Reach(Zoom) + Zooms[Zoom] * 0.15); else Snapshot();
            Request(centre, atlas);
            Array.Copy(_clear, _px, _px.Length);
            var s = _ready;
            if (s != null)
            {
                // the list's points are metres from its origin; the picture's from the view's middle
                float ox = (float)(s.Ox - centre.x), oz = (float)(s.Oz - centre.z);
                float ax = right.x * scale, az = right.z * scale, bx = fwd.x * scale, bz = fwd.z * scale;
                var p = s.P; var st = s.Style;
                // far out a road is tens of metres a pixel: thinner lines (and half the pixels to set)
                bool far = Zoom >= FarZoom;
                for (int i = 0; i < s.Count; i++)
                {
                    int k = i * 4;
                    float x0 = p[k] + ox, z0 = p[k + 1] + oz, x1 = p[k + 2] + ox, z1 = p[k + 3] + oz;
                    var a = new Vector2(cx + x0 * ax + z0 * az, cy + x0 * bx + z0 * bz);
                    var b = new Vector2(cx + x1 * ax + z1 * az, cy + x1 * bx + z1 * bz);
                    switch (st[i])
                    {
                        case StyleMain: Line(a, b, MainColor, far ? 2 : 3); break;
                        case StyleMainUnbuilt: Line(a, b, MainColor, 2, dashed: true); break;
                        case StyleRoad: Line(a, b, _road, far ? 1 : 2); break;
                        case StyleLoop: Line(a, b, LoopColor, 1); break;
                        case StyleFaint: Line(a, b, _faint, 1); break;
                        default: Line(a, b, _unbuilt, 1, dashed: true); break;
                    }
                }
            }
            if (ahead != null) for (int i = 1; i < ahead.Count; i++) Line(P(ahead[i - 1]), P(ahead[i]), _ahead, 3);
            // route numbers (Road Signs), over the roads, under the car
            // doubled digits at every zoom (single ones were ~8 px high at 1440p: too small to read in the car)
            if (AtlasReady()) { LabelsTick(); DrawLabels(atlas, 2); }
            // the car: the NAV tab's chevron (rows from its tip, as the screen's icon) heading up; north up, an arrow
            // pointing the way it goes
            var cp = P(pos);
            if (!NorthUp)
            {
                int px0 = Mathf.FloorToInt(cp.x), py0 = Mathf.FloorToInt(cp.y);
                for (int row = 0; row < Chevron.Length; row++)
                    for (int x = 0; x < 12; x++)
                        if (Chevron[row][x] == '#') { Dot(px0 - 6 + x, py0 + 4 - row * 2, _car); Dot(px0 - 6 + x, py0 + 3 - row * 2, _car); }
            }
            else
            {
                var d = new Vector2(cfwd.x, cfwd.z); var n = new Vector2(d.y, -d.x);
                Vector2 tip = cp + d * 7f, l = cp - d * 5f + n * 6f, r = cp - d * 5f - n * 6f, notch = cp - d * 1.5f;
                Line(tip, l, _car, 2); Line(tip, r, _car, 2); Line(l, notch, _car, 2); Line(r, notch, _car, 2);
            }
            Texture.SetPixels32(_px);
            Texture.Apply(false);
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            LastDrawMs = ms; if (ms > MaxDrawMs) MaxDrawMs = ms; DrawMsSum += ms; Draws++;
            var err = _workerError;
            if (err != null) { _workerError = null; Plugin.Log.LogError("map worker: " + err); }
        }

        /// The compass pressed: north up or heading up, and back to the car.
        public void ToggleNorth() { NorthUp = !NorthUp; Recentre(); }
        public void Recentre() { PanX = PanZ = 0; _grabbing = false; _next = 0f; }

        /// The world point under map pixel (x right, y up from the picture's bottom), in the last picture.
        private void World(Vector2 px, out double x, out double z)
        {
            float dx = (px.x - _lCx) / _lScale, dy = (px.y - _lCy) / _lScale;
            x = _lCentre.x + _lRight.x * dx + _lFwd.x * dy;
            z = _lCentre.z + _lRight.z * dx + _lFwd.z * dy;
        }

        /// A drag starts at map pixel `px`: that point of the world stays under the crosshair (DragTo).
        public void Grab(Vector2 px) { World(px, out _grabX, out _grabZ); _grabbing = true; }
        public void Release() => _grabbing = false;
        public bool Grabbing => _grabbing;

        /// The crosshair is at map pixel `px` while held: the view moved so the grabbed point is under it.
        public void DragTo(Vector2 px)
        {
            if (!_grabbing) return;
            World(px, out double x, out double z);
            double dx = _grabX - x, dz = _grabZ - z;
            if (dx * dx + dz * dz < 1e-6) return;
            PanX += dx; PanZ += dz;
            // the frame moves with it, so the next pixel of the same drag is measured from here
            _lCentre = new Vector3d(_lCentre.x + dx, _lCentre.y, _lCentre.z + dz);
            _next = 0f;
        }

        private static readonly string[] Chevron = { ".....##.....", "....####....", "...######...", "..###..###..", ".###....###." };

        /// The roads the generators hold, copied where new (main thread, every RoadsEveryS). The ring of chunks the
        /// game remakes every frame holds only roads not built yet (two points each), so the copies stay cheap.
        private static void Snapshot()
        {
            if (Time.realtimeSinceStartup < _roadsAt) return;
            _roadsAt = Time.realtimeSinceStartup + RoadsEveryS;
            long t0 = Stopwatch.GetTimestamp();
            var gens = menuhandler.s != null && menuhandler.s.currentMainMap != null ? menuhandler.s.currentMainMap.roadGens : null;
            _seen.Clear();
            bool changed = false;
            if (gens != null)
                foreach (var g in gens)
                {
                    if (g == null || g.chunks == null) continue;
                    foreach (var ch in g.chunks.Values)
                    {
                        if (ch?.roads == null) continue;
                        foreach (var r in ch.roads)
                        {
                            if (r == null || !_seen.Add(r)) continue;
                            int n = 0;
                            if (r.roadElements != null) foreach (var el in r.roadElements) if (el?.bonePos != null) n += el.bonePos.Count;
                            bool main = r.roadType == roadGenScript.roadTypeEmu.mainRoad;
                            if (_copies.TryGetValue(r, out var c) && c.Count == n && c.Main == main) continue;
                            _copies[r] = Copy(r, n, main);
                            changed = true;
                        }
                    }
                }
            _gone.Clear();
            foreach (var k in _copies.Keys) if (!_seen.Contains(k)) _gone.Add(k);
            foreach (var k in _gone) _copies.Remove(k);
            if (changed || _gone.Count > 0)
            {
                var a = new RoadCopy[_copies.Count];
                _copies.Values.CopyTo(a, 0);
                _snapshot = a;
                _version++;
            }
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            LastSnapshotMs = ms; if (ms > MaxSnapshotMs) MaxSnapshotMs = ms;
        }

        private static RoadCopy Copy(roadGenScript.roadClass r, int bones, bool main)
        {
            var c = new RoadCopy { Count = bones, Main = main, Built = bones >= 2 };
            if (c.Built)
            {
                c.Xz = new double[bones * 2];
                int i = 0;
                foreach (var el in r.roadElements)
                {
                    if (el?.bonePos == null) continue;
                    foreach (var b in el.bonePos) { c.Xz[i++] = b.x; c.Xz[i++] = b.z; }
                }
            }
            else c.Xz = new[] { r.start.x, r.start.z, r.end.x, r.end.z };
            c.MinX = c.MinZ = double.MaxValue; c.MaxX = c.MaxZ = double.MinValue;
            for (int i = 0; i < c.Xz.Length; i += 2)
            {
                if (c.Xz[i] < c.MinX) c.MinX = c.Xz[i];
                if (c.Xz[i] > c.MaxX) c.MaxX = c.Xz[i];
                if (c.Xz[i + 1] < c.MinZ) c.MinZ = c.Xz[i + 1];
                if (c.Xz[i + 1] > c.MaxZ) c.MaxZ = c.Xz[i + 1];
            }
            return c;
        }

        /// A new list from the worker when the held roads, the zoom or (by a tenth of the view) the car's place changed.
        private void Request(Vector3d pos, bool atlas)
        {
            double zm = Zooms[Zoom];
            int version = atlas ? _atlasVersion : _version;
            bool moved = double.IsNaN(_builtX) || Math.Abs(pos.x - _builtX) > zm * 0.1 || Math.Abs(pos.z - _builtZ) > zm * 0.1;
            if (!moved && _builtZoomM == zm && _builtVersion == version && _builtAtlas == atlas) return;
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
            var roads = atlas ? _atlasSnapshot : _snapshot; int zoom = Zoom; double ox = pos.x, oz = pos.z;
            _builtX = ox; _builtZ = oz; _builtZoomM = zm; _builtVersion = version; _builtAtlas = atlas;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { _ready = Build(roads, zoom, ox, oz); Interlocked.Increment(ref Builds); }
                catch (Exception e) { _workerError = e.ToString(); }
                finally { Interlocked.Exchange(ref _busy, 0); }
            });
        }

        /// Worker thread: the roads within reach of (ox, oz), each thinned so that no kept point is nearer the last
        /// kept one than a pixel (1.5 at the far zooms) at this zoom (the road's ends always kept), as segments from (ox, oz); the main road
        /// last, so it is drawn over the others.
        private static Segments Build(RoadCopy[] roads, int zoom, double ox, double oz)
        {
            long t0 = Stopwatch.GetTimestamp();
            // the view moves a tenth of its distance before the next list: reach that far beyond its corners
            double reach = Reach(zoom) + Zooms[zoom] * 0.15;
            // metres a pixel; far out points 1.5 pixels apart. Measured offline (2026-12-20, ~400 km of synthetic held
            // roads, 10 m bones): at 10 km one pixel apart and 2-3 px lines was 6.5k segments, 1.1 ms a redraw; at 1.5 px
            // with the far lines 4.5k segments, 0.5 ms, at 15 redraws a second the same per second as 2 km at 30.
            double step = Zooms[zoom] / (Hpx * 0.8) * (zoom >= FarZoom ? 1.5 : 1.0);
            double step2 = step * step;
            double x0 = ox - reach, x1 = ox + reach, z0 = oz - reach, z1 = oz + reach;
            var under = new List<float>(4096); var over = new List<float>(1024);
            var underSt = new List<byte>(1024); var overSt = new List<byte>(256);
            // the atlas's far zooms: the main road and the ways back to it; the other roads left out
            var mid = new List<float>(1024); var midSt = new List<byte>(256);
            // (faint at 25 km was a mesh of ~9k segments, 2 ms a redraw, 2026-12-20: left out at every far zoom)
            bool hideOthers = zoom >= AtlasZoom;
            int roadsIn = 0;
            foreach (var r in roads)
            {
                if (r.MaxX < x0 || r.MinX > x1 || r.MaxZ < z0 || r.MinZ > z1) continue;
                roadsIn++;
                byte style = r.Main ? (r.Built ? StyleMain : StyleMainUnbuilt) : r.Loop ? StyleLoop : zoom >= AtlasZoom ? StyleFaint : (r.Built ? StyleRoad : StyleUnbuilt);
                if (style == StyleFaint && hideOthers) continue;
                var p = r.Main ? over : r.Loop ? mid : under; var st = r.Main ? overSt : r.Loop ? midSt : underSt;
                var xz = r.Xz;
                int n = xz.Length / 2;
                double lx = xz[0], lz = xz[1];
                for (int i = 1; i < n; i++)
                {
                    double x = xz[i * 2], z = xz[i * 2 + 1];
                    double dx = x - lx, dz = z - lz;
                    if (i < n - 1 && dx * dx + dz * dz < step2) continue;
                    // a segment wholly beyond one side of the reach square is left out
                    if (!((lx < x0 && x < x0) || (lx > x1 && x > x1) || (lz < z0 && z < z0) || (lz > z1 && z > z1)))
                    {
                        p.Add((float)(lx - ox)); p.Add((float)(lz - oz)); p.Add((float)(x - ox)); p.Add((float)(z - oz));
                        st.Add(style);
                    }
                    lx = x; lz = z;
                }
            }
            var s = new Segments { Ox = ox, Oz = oz, Zoom = zoom, Roads = roadsIn, Count = underSt.Count + midSt.Count + overSt.Count };
            s.P = new float[s.Count * 4]; s.Style = new byte[s.Count];
            under.CopyTo(s.P, 0); mid.CopyTo(s.P, under.Count); over.CopyTo(s.P, under.Count + mid.Count);
            underSt.CopyTo(s.Style, 0); midSt.CopyTo(s.Style, underSt.Count); overSt.CopyTo(s.Style, underSt.Count + midSt.Count);
            s.BuildMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            return s;
        }

        /// For the probe: the list drawn now (segments, roads, worker ms) and the main-thread costs.
        public string Describe()
        {
            var s = _ready;
            string list = s == null ? "no list yet" : $"zoom {ZoomText(s.Zoom)}: {s.Count} segments of {s.Roads} roads, built in {s.BuildMs:0.00} ms";
            return $"{list}; {(NorthUp ? "north up" : "heading up")}{(Panned ? $", panned {PanX:0} {PanZ:0} m" : "")}; numbers {LabelsDrawn} drawn of {LabelsKnown}{(_numbersVersion == null ? " (no Road Signs)" : "")}; {AtlasDescribe()}; held roads {_snapshot.Length}; snapshot {LastSnapshotMs:0.00} ms (max {MaxSnapshotMs:0.00}); " +
                   $"draw {LastDrawMs:0.00} ms (max {MaxDrawMs:0.00}, mean {(Draws > 0 ? DrawMsSum / Draws : 0):0.00} over {Draws}); lists built {Builds}";
        }

        /// For the probe: how far the held roads' built points reach from (x, z) in each direction (m).
        public static string HeldReach(double x, double z)
        {
            double n = 0, s = 0, e = 0, w = 0;
            foreach (var r in _snapshot)
            {
                if (!r.Built) continue;
                n = Math.Max(n, r.MaxZ - z); s = Math.Max(s, z - r.MinZ);
                e = Math.Max(e, r.MaxX - x); w = Math.Max(w, x - r.MinX);
            }
            return $"built roads reach north {n:0} m, south {s:0} m, east {e:0} m, west {w:0} m";
        }

        public static void ResetCounters() { MaxSnapshotMs = MaxDrawMs = DrawMsSum = 0; Draws = 0; Builds = 0; }

        private void Line(Vector2 a, Vector2 b, Color32 c, int width, bool dashed = false)
        {
            // clip to the picture (with a margin) before stepping along it
            if ((a.x < -50 && b.x < -50) || (a.x > Wpx + 50 && b.x > Wpx + 50) || (a.y < -50 && b.y < -50) || (a.y > Hpx + 50 && b.y > Hpx + 50)) return;
            float len = Vector2.Distance(a, b);
            if (len > 4000f) return;
            int steps = Mathf.Max(1, Mathf.CeilToInt(len));
            int h = width / 2;
            for (int i = 0; i <= steps; i++)
            {
                if (dashed && i % 8 >= 4) continue;
                var p = Vector2.Lerp(a, b, i / (float)steps);
                int x = Mathf.RoundToInt(p.x), y = Mathf.RoundToInt(p.y);
                for (int oy = -h; oy <= width - 1 - h; oy++)
                    for (int ox = -h; ox <= width - 1 - h; ox++) Dot(x + ox, y + oy, c);
            }
        }

        private void Dot(int x, int y, Color32 c) { if (x >= 0 && x < Wpx && y >= 0 && y < Hpx) _px[y * Wpx + x] = c; }
    }
}
