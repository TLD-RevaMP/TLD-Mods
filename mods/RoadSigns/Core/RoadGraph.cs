using System;
using System.Collections.Generic;

namespace RoadSigns.Core
{
    /// One road link as the sign maths sees it: its two dots (ids), whether it is the main road, its length as driven and
    /// its course (x, z pairs from A to B). Plain data, no Unity: the mod fills it from TLD Revamp's road atlas, the unit
    /// tests (tests/RoadSignsCoreTest) by hand.
    public sealed class Link
    {
        public long A, B;
        public bool Main;
        public double Length;
        public double[] Path;
        /// Places (buildings worth stopping at) beside it, and how many of them are fuel, shops (food), workshops, houses, water.
        public int Places, Fuel, Shops, Workshops, Houses, Water;

        public long Other(long n) => n == A ? B : A;
        /// The same link whichever way round: the smaller dot first.
        public (long, long) Key => A < B ? (A, B) : (B, A);
        public double X(long n) => n == A ? Path[0] : Path[Path.Length - 2];
        public double Z(long n) => n == A ? Path[1] : Path[Path.Length - 1];

        /// Its direction leaving dot n, measured `reach` metres along it (the first metres can be a straight stub).
        public void Leaving(long n, double reach, out double dx, out double dz)
        {
            var p = Path;
            int count = p.Length / 2;
            bool fromA = n == A;
            int first = fromA ? 0 : count - 1, step = fromA ? 1 : -1;
            double x0 = p[first * 2], z0 = p[first * 2 + 1], walked = 0, px = x0, pz = z0;
            double tx = x0, tz = z0;
            for (int k = first + step; k >= 0 && k < count; k += step)
            {
                double x = p[k * 2], z = p[k * 2 + 1];
                walked += Math.Sqrt((x - px) * (x - px) + (z - pz) * (z - pz));
                tx = x; tz = z; px = x; pz = z;
                if (walked >= reach) break;
            }
            dx = tx - x0; dz = tz - z0;
            double l = Math.Sqrt(dx * dx + dz * dz);
            if (l > 1e-9) { dx /= l; dz /= l; }
        }
    }

    /// The road links known so far, by the dots they touch. A dot's links are complete once every chunk that can hold
    /// one of them has been added (Complete): a road chunk keeps the links between its own dots and those to the chunks
    /// above (+z) and right (+x), so a dot's links are in its own chunk, the one below and the one left.
    public sealed class RoadGraph
    {
        private readonly Dictionary<long, List<Link>> _at = new Dictionary<long, List<Link>>();
        private readonly Dictionary<long, (double x, double z, bool main)> _nodes = new Dictionary<long, (double, double, bool)>();
        private readonly HashSet<(int, int)> _chunks = new HashSet<(int, int)>();
        private readonly HashSet<(long, long)> _links = new HashSet<(long, long)>();
        private readonly Dictionary<(int, int), List<long>> _chunkNodes = new Dictionary<(int, int), List<long>>();
        /// The chunk a dot id belongs to (TLD Revamp's RoadAtlas.NodeChunk).
        public Func<long, (int i, int j)> ChunkOf;

        public RoadGraph(Func<long, (int i, int j)> chunkOf) { ChunkOf = chunkOf; }

        public bool HasChunk(int i, int j) => _chunks.Contains((i, j));
        /// The dots a loaded chunk holds (for finding junctions near the player).
        public IReadOnlyList<long> NodesIn(int i, int j) => _chunkNodes.TryGetValue((i, j), out var l) ? l : (IReadOnlyList<long>)Array.Empty<long>();

        /// A chunk's dots (id, x, z, on the main road) and links.
        public void AddChunk(int i, int j, IEnumerable<(long id, double x, double z, bool main)> nodes, IEnumerable<Link> links)
        {
            if (!_chunks.Add((i, j))) return;
            var ids = new List<long>();
            _chunkNodes[(i, j)] = ids;
            foreach (var n in nodes)
            {
                ids.Add(n.id);
                // a dot is on the main road if any chunk says so (a main link may be kept in the chunk below)
                if (_nodes.TryGetValue(n.id, out var had)) _nodes[n.id] = (had.x, had.z, had.main || n.main);
                else _nodes[n.id] = (n.x, n.z, n.main);
            }
            foreach (var l in links)
            {
                if (!_links.Add(l.Key)) continue;
                Add(l.A, l); Add(l.B, l);
                if (l.Main) { Mark(l.A, l); Mark(l.B, l); }
            }
        }

        private void Add(long n, Link l)
        {
            if (!_at.TryGetValue(n, out var list)) _at[n] = list = new List<Link>(4);
            list.Add(l);
        }

        private void Mark(long n, Link l)
        {
            var x = l.X(n); var z = l.Z(n);
            _nodes[n] = _nodes.TryGetValue(n, out var had) ? (had.x, had.z, true) : (x, z, true);
        }

        /// Every link at dot n is known: its own chunk, the one below and the one left have been added.
        public bool Complete(long n, out (int i, int j) need)
        {
            var (i, j) = ChunkOf(n);
            foreach (var c in new[] { (i, j), (i, j - 1), (i - 1, j) })
                if (!_chunks.Contains(c)) { need = c; return false; }
            need = default;
            return true;
        }

        public IReadOnlyList<Link> At(long n) => _at.TryGetValue(n, out var l) ? l : (IReadOnlyList<Link>)Array.Empty<Link>();
        public bool OnMain(long n) => _nodes.TryGetValue(n, out var v) && v.main;
        public bool Pos(long n, out double x, out double z)
        {
            if (_nodes.TryGetValue(n, out var v)) { x = v.x; z = v.z; return true; }
            x = z = double.NaN; return false;
        }
    }
}
