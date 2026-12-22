using System;
using System.Collections.Generic;

namespace HeadUnit
{
    /// The far map's "ways back" (the far zoom is to find crossroads and shortcuts): the side roads that lead from
    /// the main road back to it somewhere else. For every main-road dot, the shortest way over side roads only to every
    /// other main-road dot within MaxM is found; the side links on those ways are marked. A road that only leads away
    /// (a dead end, a road off into the desert) is on no such way. Plain data, no game types: a worker runs it.
    public static class MapLoops
    {
        public struct Link { public long A, B; public bool Main; public double Length; }

        /// Per link: true for a side link on the shortest side-roads-only way between two different main-road dots
        /// (dots a main link touches), that way no longer than maxM.
        public static bool[] Mark(IList<Link> links, double maxM)
        {
            var on = new bool[links.Count];
            var at = new Dictionary<long, List<int>>();
            var mains = new HashSet<long>();
            for (int i = 0; i < links.Count; i++)
            {
                var l = links[i];
                if (l.Main) { mains.Add(l.A); mains.Add(l.B); continue; }
                Add(at, l.A, i); Add(at, l.B, i);
            }
            var dist = new Dictionary<long, double>();
            var via = new Dictionary<long, int>();
            var heap = new Heap();
            foreach (long s in mains)
            {
                if (!at.ContainsKey(s)) continue;       // no side road at this dot
                dist.Clear(); via.Clear(); heap.Clear();
                dist[s] = 0; heap.Push(0, s);
                while (heap.Count > 0)
                {
                    heap.Pop(out double d, out long u);
                    if (d > dist[u]) continue;
                    if (u != s && mains.Contains(u))
                    {
                        // another main-road dot: the way here is a way back; it isn't gone through
                        for (long n = u; n != s;) { int li = via[n]; on[li] = true; var l = links[li]; n = l.A == n ? l.B : l.A; }
                        continue;
                    }
                    if (!at.TryGetValue(u, out var ls)) continue;
                    foreach (int li in ls)
                    {
                        var l = links[li];
                        long v = l.A == u ? l.B : l.A;
                        double nd = d + l.Length;
                        if (nd > maxM || v == s) continue;
                        if (dist.TryGetValue(v, out double old) && old <= nd) continue;
                        dist[v] = nd; via[v] = li; heap.Push(nd, v);
                    }
                }
            }
            return on;
        }

        private static void Add(Dictionary<long, List<int>> at, long n, int i)
        {
            if (!at.TryGetValue(n, out var l)) at[n] = l = new List<int>(4);
            l.Add(i);
        }

        /// A binary min-heap of (distance, dot).
        private sealed class Heap
        {
            private readonly List<(double d, long n)> _a = new List<(double, long)>();
            public int Count => _a.Count;
            public void Clear() => _a.Clear();
            public void Push(double d, long n)
            {
                _a.Add((d, n));
                int i = _a.Count - 1;
                while (i > 0) { int p = (i - 1) / 2; if (_a[p].d <= _a[i].d) break; (_a[p], _a[i]) = (_a[i], _a[p]); i = p; }
            }
            public void Pop(out double d, out long n)
            {
                (d, n) = _a[0];
                var last = _a[_a.Count - 1]; _a.RemoveAt(_a.Count - 1);
                if (_a.Count == 0) return;
                _a[0] = last;
                int i = 0;
                while (true)
                {
                    int l = i * 2 + 1, r = l + 1, m = i;
                    if (l < _a.Count && _a[l].d < _a[m].d) m = l;
                    if (r < _a.Count && _a[r].d < _a[m].d) m = r;
                    if (m == i) break;
                    (_a[m], _a[i]) = (_a[i], _a[m]); i = m;
                }
            }
        }
    }
}
