using System.Collections.Generic;
using RoadSigns.Core;
using TLDRevamp.Multiplayer;
using UnityEngine;

namespace RoadSigns
{
    /// A yellow diamond on the driver's right before every tight corner, for both directions, on every road: the corner's
    /// shape and the speed it takes. The corners come from the roads' courses in TLD Revamp's road atlas (Core.Corners),
    /// so a sign is up before its road is in sight, and every player's machine puts up the same ones.
    public static class CornerSigns
    {
        public static bool On = true;
        /// The sign stands this far before its corner (nearer where the road before it leaves no room), its middle this
        /// far right of the road's middle.
        public static float BeforeM = 130f, LeastM = 45f, AsideM = 6.2f, BuildM = 1000f, RemoveM = 1400f;
        /// A link's course is read this far into the roads it goes on as at its ends.
        const double ReachM = 320;

        public sealed class Sign { public Corner Corner; public double Gx, Gz, Gy, Rx, Rz, Dx, Dz; public GameObject Go; public Renderer Plate; public bool Failed; public string Why; }
        static readonly Dictionary<(long, long), List<Sign>> _links = new Dictionary<(long, long), List<Sign>>();
        public static readonly List<Sign> Up = new List<Sign>();
        static readonly Queue<Sign> _waiting = new Queue<Sign>();
        static readonly Queue<Link> _unread = new Queue<Link>();
        static readonly System.Collections.Concurrent.ConcurrentQueue<(int epoch, (long, long) key, List<Sign> signs)> _read = new System.Collections.Concurrent.ConcurrentQueue<(int, (long, long), List<Sign>)>();
        static int _epoch;
        static readonly HashSet<(long, long)> _asked = new HashSet<(long, long)>();
        static float _at; static int _world = -1;
        public static int Read, Built;
        public static double MaxReadMs, MaxBuildMs;

        public static void Tick()
        {
            if (!On || AtlasGraph.Graph == null || !RoadAtlas.Available || mainscript.s == null || mainscript.s.player == null) { Clear(); return; }
            if (RoadAtlas.World != _world) { Clear(); _world = RoadAtlas.World; }
            // (a world with the main road alone has no route signs, whose step feeds the graph otherwise)
            if (!RoadAtlas.HasSideRoads && AtlasGraph.Pump()) return;
            while (_read.TryDequeue(out var got)) if (got.epoch == _epoch) { _links[got.key] = got.signs; Read++; }
            foreach (var s in Up) if (s.Go != null) s.Go.transform.position = mainscript.UnityPosFromGlobal(new Vector3d(s.Gx, s.Gy, s.Gz));
            // one piece of work a frame: a link's corners, else one sign, else (every half second) the look around
            if (_waiting.Count > 0) { var t = System.Diagnostics.Stopwatch.StartNew(); Build(_waiting.Dequeue()); MaxBuildMs = System.Math.Max(MaxBuildMs, t.Elapsed.TotalMilliseconds); return; }
            if (_unread.Count > 0) { var t = System.Diagnostics.Stopwatch.StartNew(); ReadLink(_unread.Dequeue()); if (Read > 2) MaxReadMs = System.Math.Max(MaxReadMs, t.Elapsed.TotalMilliseconds); return; }
            if (Time.realtimeSinceStartup < _at) return;
            _at = Time.realtimeSinceStartup + 0.5f;
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position); var g = AtlasGraph.Graph;
            RoadAtlas.ChunkAt(me.x, me.z, out int ci, out int cj);
            for (int a = -1; a <= 1; a++)
                for (int b = -1; b <= 1; b++)
                {
                    if (!AtlasGraph.Ask(ci + a, cj + b)) continue;
                    foreach (var n in g.NodesIn(ci + a, cj + b))
                        foreach (var l in g.At(n))
                        {
                            if (_links.TryGetValue(l.Key, out var list))
                            {
                                foreach (var s in list)
                                    if (s.Go == null && !s.Failed && Near(s, me, BuildM) && !_waiting.Contains(s)) _waiting.Enqueue(s);
                            }
                            else if (!_asked.Contains(l.Key) && Within(l, me, BuildM + 400) && Ends(g, l)) { _asked.Add(l.Key); _unread.Enqueue(l); }
                        }
                }
            for (int i = Up.Count - 1; i >= 0; i--)
                if (!Near(Up[i], me, RemoveM)) { Object.Destroy(Up[i].Go); Up[i].Go = null; Up[i].Plate = null; Up.RemoveAt(i); }
            // (a sign that found no ground is tried again once the player has been away)
            foreach (var list in _links.Values) foreach (var s in list) if (s.Failed && !Near(s, me, RemoveM)) s.Failed = false;
        }

        static bool Near(Sign s, Vector3d me, float r) => (s.Gx - me.x) * (s.Gx - me.x) + (s.Gz - me.z) * (s.Gz - me.z) < r * r;

        /// Whether the link runs this near (its course every ~100 m).
        static bool Within(Link l, Vector3d me, double r)
        {
            var p = l.Path;
            for (int k = 0; k + 1 < p.Length; k += 20) { double dx = p[k] - me.x, dz = p[k + 1] - me.z; if (dx * dx + dz * dz < r * r) return true; }
            return false;
        }

        /// Every road at both of the link's dots is known (what it goes on as there).
        static bool Ends(RoadGraph g, Link l)
        {
            bool all = true;
            foreach (var n in new[] { l.A, l.B }) if (!g.Complete(n, out var need)) { AtlasGraph.Ask(need.i, need.j); all = false; }
            return all;
        }

        /// A link's corners, both ways, and where their signs go.
        static void ReadLink(Link l)
        {
            var g = AtlasGraph.Graph; var key = l.Key; int epoch = _epoch;
            // its course from a little before its first dot to a little past its second, along the road it goes on as
            var before = End(g, l, l.A); var after = End(g, l, l.B);
            var course = new List<double>(l.Path.Length + 200);
            for (int k = before.Count - 2; k >= 2; k -= 2) { course.Add(before[k]); course.Add(before[k + 1]); }
            double from = Corners.Length(before), to = from + Corners.Length(l.Path);
            course.AddRange(l.Path);
            for (int k = 2; k + 1 < after.Count; k += 2) { course.Add(after[k]); course.Add(after[k + 1]); }
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try { _read.Enqueue((epoch, key, Find(course, from, to))); }
                catch (System.Exception e) { Plugin.Log.LogWarning("corner signs: " + e.Message); }
            });
        }

        static List<Sign> Find(List<double> course, double from, double to)
        {
            var list = new List<Sign>();
            for (int way = 0; way < 2; way++)
            {
                if (way == 1)
                {
                    var back = new List<double>(course.Count); for (int k = course.Count - 2; k >= 0; k -= 2) { back.Add(course[k]); back.Add(course[k + 1]); }
                    double whole = Corners.Length(course), f = whole - to; to = whole - from; from = f; course = back;
                }
                var all = Corners.Find(course);
                for (int c = 0; c < all.Count; c++)
                {
                    // the corners that start on this link are its own (the neighbour's course has the others)
                    if (all[c].Start < from || all[c].Start >= to) continue;
                    double at = Corners.SignAt(all, c, BeforeM, LeastM);
                    if (double.IsNaN(at) || !Corners.Point(course, at, out double x, out double z, out double dx, out double dz)) continue;
                    // right of the direction driven: (dz, -dx)
                    list.Add(new Sign { Corner = all[c], Rx = x, Rz = z, Gx = x + dz * AsideM, Gz = z - dx * AsideM, Dx = dx, Dz = dz });
                }
            }
            return list;
        }

        /// The first ReachM of the road link l goes on as at dot n (from n outwards); just the dot where it ends there.
        static List<double> End(RoadGraph g, Link l, long n)
        {
            var o = new List<double>(); var next = Routes.Continue(g, n, l);
            if (l.Main) foreach (var m in g.At(n)) if (m.Main && m.Key != l.Key) next = m;
            if (next == null) { o.Add(l.X(n)); o.Add(l.Z(n)); return o; }
            var p = next.Path; int cnt = p.Length / 2; bool fromA = next.A == n; double walked = 0;
            for (int k = 0; k < cnt && walked < ReachM; k++)
            {
                int i = fromA ? k : cnt - 1 - k; double x = p[2 * i], z = p[2 * i + 1];
                if (o.Count > 0) { double ex = x - o[o.Count - 2], ez = z - o[o.Count - 1]; walked += System.Math.Sqrt(ex * ex + ez * ez); }
                o.Add(x); o.Add(z);
            }
            return o;
        }

        static void Build(Sign s)
        {
            if (s.Go != null) return;
            s.Failed = true;
            if (!Signs.Ground(s.Rx, s.Rz, out double road)) { s.Failed = false; return; }   // the road isn't there yet: asked again
            // off the road's edge a little farther where another sign stands or the ground drops away
            for (double aside = AsideM; aside < AsideM + 3.5; aside += 1.1)
            {
                double x = s.Rx + s.Dz * aside, z = s.Rz - s.Dx * aside;
                if (!Signs.Ground(x, z, out double y)) { s.Why = "no ground"; s.Failed = false; return; }   // the land isn't there yet: asked again
                if (System.Math.Abs(y - road) > 2.2) { s.Why = (y - road).ToString("F1") + " m off the road's height"; continue; }
                if (Signs.NearAny(x, z, 4.5)) { s.Why = "another sign"; continue; }
                if (OnOther(s, x, z)) { s.Why = "on a road"; continue; }
                s.Gx = x; s.Gz = z; s.Gy = y;
                var pic = SignArt.Render(new SignModel { Corner = s.Corner }, SignLook.White);
                s.Go = SignPost.BuildDiamond(mainscript.UnityPosFromGlobal(new Vector3d(x, y, z)), new Vector3((float)-s.Dx, 0, (float)-s.Dz), pic);
                s.Plate = s.Go.transform.Find("plate").GetComponent<Renderer>();
                s.Failed = false; Up.Add(s); Built++;
                return;
            }
        }

        /// Another road runs there (a junction): the post would stand on it.
        static bool OnOther(Sign s, double x, double z)
        {
            var g = AtlasGraph.Graph; RoadAtlas.ChunkAt(x, z, out int ci, out int cj);
            for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++)
                foreach (var n in g.NodesIn(ci + a, cj + b)) foreach (var l in g.At(n))
                    if (Signs.PathDist(l, x, z) < AsideM - 1.5) return true;
            return false;
        }

        public static void Clear()
        {
            if (_links.Count == 0 && Up.Count == 0 && _asked.Count == 0) return;
            _epoch++;
            foreach (var s in Up) if (s.Go != null) Object.Destroy(s.Go);
            Up.Clear(); _links.Clear(); _waiting.Clear(); _unread.Clear(); _asked.Clear(); _at = 0;
        }

        /// Tests: the signs of the links read so far, nearest first: x, z, way driven, what they say.
        public static string List(int most)
        {
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position); var l = new List<Sign>(); double km = 0;
            foreach (var kv in _links.Values) l.AddRange(kv);
            foreach (var n in _links.Keys) foreach (var k in AtlasGraph.Graph.At(n.Item1)) if (k.Key == n) { km += k.Length / 1000; break; }
            l.Sort((a, b) => ((a.Gx - me.x) * (a.Gx - me.x) + (a.Gz - me.z) * (a.Gz - me.z)).CompareTo((b.Gx - me.x) * (b.Gx - me.x) + (b.Gz - me.z) * (b.Gz - me.z)));
            var ic = System.Globalization.CultureInfo.InvariantCulture; var sb = new System.Text.StringBuilder();
            sb.Append(l.Count).Append(" signs on ").Append(_links.Count).Append(" links, ").Append(km.ToString("F0", ic)).Append(" km; up ").Append(Up.Count).Append(", read ").Append(MaxReadMs.ToString("F1", ic)).Append(" ms, build ").Append(MaxBuildMs.ToString("F1", ic)).Append(" ms");
            for (int i = 0; i < l.Count && i < most; i++)
                sb.Append('|').Append(string.Format(ic, "{0:F1} {1:F1} {2:F2} {3:F2} {4} {5} {6} r{7:F0} {8:F0}deg {9}", l[i].Gx, l[i].Gz, l[i].Dx, l[i].Dz, l[i].Corner.Kind, l[i].Corner.Side, l[i].Corner.Kmh, l[i].Corner.Radius, l[i].Corner.TurnDeg, l[i].Go != null ? "up" : l[i].Failed ? "no-room: " + l[i].Why : "-"));
            return sb.ToString();
        }
    }
}
