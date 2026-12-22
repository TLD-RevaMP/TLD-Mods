using System.Collections.Generic;
using RoadSigns.Core;
using TLDRevamp.Multiplayer;

namespace RoadSigns
{
    /// The route maths' road graph, filled from TLD Revamp's road atlas (API 9) as its chunks and their places arrive:
    /// a chunk is added once its links AND its places are known, so every link carries its places' counts from the start.
    /// Main thread. Kept only for one world (RoadAtlas.World).
    public static class AtlasGraph
    {
        public static RoadGraph Graph;
        static int _world = -1;
        /// Dots on the main road, by chunk: where a side road leaves it is a mouth (once the dot's links are all known:
        /// RoadGraph.Complete).
        public static readonly Dictionary<(int, int), List<long>> MainNodes = new Dictionary<(int, int), List<long>>();
        static readonly Dictionary<(long, long), Link> _links = new Dictionary<(long, long), Link>();
        static readonly HashSet<(int, int)> _waiting = new HashSet<(int, int)>();
        static readonly Dictionary<(int, int), RoadPlaces> _placesFirst = new Dictionary<(int, int), RoadPlaces>();
        public static int Chunks, Links, Places;

        public static bool Ready => Graph != null && RoadAtlas.Available && RoadAtlas.HasSideRoads;

        /// Every frame or so: a new world starts afresh.
        public static void Check()
        {
            if (!RoadAtlas.Available) { if (Graph != null) Reset(-1); return; }
            if (RoadAtlas.World != _world) Reset(RoadAtlas.World);
        }

        static void Reset(int world)
        {
            _world = world;
            Graph = new RoadGraph(id => { RoadAtlas.NodeChunk(id, out int i, out int j, out _); return (i, j); });
            MainNodes.Clear(); _links.Clear(); _waiting.Clear(); _placesFirst.Clear(); _asked.Clear();
            Chunks = Links = Places = 0;
        }

        /// Chunks added to the graph at most per frame (a teleport makes nine ready at once: ~25 ms in one frame).
        public static int AddsPerFrame = 1;
        public static double MaxAddMs;
        static int _frame = -1, _added;

        /// Chunks asked for (Ask), added one a frame by Pump.
        static readonly HashSet<(int, int)> _asked = new HashSet<(int, int)>();
        static readonly List<(int, int)> _done = new List<(int, int)>();

        /// Ask for chunk (i, j): added by a later Pump once its links and places are known (true: in the graph already).
        public static bool Ask(int i, int j)
        {
            if (Graph == null) return false;
            if (Graph.HasChunk(i, j)) return true;
            _asked.Add((i, j));
            return false;
        }

        /// One asked chunk into the graph if one is ready (true: one was added this call). Its own frame: the sign steps
        /// and the scan wait (an add is ~0.3-2 ms).
        public static bool Pump()
        {
            if (Graph == null || _asked.Count == 0) return false;
            bool added = false;
            _done.Clear();
            foreach (var k in _asked)
            {
                if (Graph.HasChunk(k.Item1, k.Item2)) { _done.Add(k); continue; }
                if (added) continue;
                var c = RoadAtlas.Chunk(k.Item1, k.Item2);
                var p = RoadAtlas.Places(k.Item1, k.Item2);
                if (c == null || p == null || c.World != _world || p.World != _world) continue;
                var t = System.Diagnostics.Stopwatch.StartNew();
                Add(c, p);
                double ms = t.Elapsed.TotalMilliseconds; if (ms > MaxAddMs) MaxAddMs = ms;
                AddMsLast = ms;
                _done.Add(k); added = true;
            }
            foreach (var k in _done) _asked.Remove(k);
            return added;
        }
        public static double AddMsLast;

        /// Ask for chunk (i, j) and add it now if it is ready (the probes; the game's own asks go through Ask and Pump).
        public static bool Want(int i, int j)
        {
            if (Graph == null) return false;
            if (Graph.HasChunk(i, j)) return true;
            var c = RoadAtlas.Chunk(i, j);
            var p = RoadAtlas.Places(i, j);
            if (c == null || p == null || c.World != _world || p.World != _world) return false;
            if (UnityEngine.Time.frameCount != _frame) { _frame = UnityEngine.Time.frameCount; _added = 0; }
            if (_added >= AddsPerFrame) return false;
            _added++;
            var t = System.Diagnostics.Stopwatch.StartNew();
            Add(c, p);
            double ms = t.Elapsed.TotalMilliseconds; if (ms > MaxAddMs) MaxAddMs = ms;
            return true;
        }

        static void Add(RoadChunk c, RoadPlaces p)
        {
            var nodes = new List<(long, double, double, bool)>(c.Nodes.Length);
            foreach (var n in c.Nodes) nodes.Add((n.Id, n.X, n.Z, n.OnMainRoad));
            var links = new List<Link>(c.Links.Length);
            foreach (var l in c.Links)
            {
                var k = l.From < l.To ? (l.From, l.To) : (l.To, l.From);
                if (_links.ContainsKey(k)) continue;
                var link = new Link { A = l.From, B = l.To, Main = l.Kind == RoadKind.Main, Length = l.Length, Path = l.Path };
                _links[k] = link; links.Add(link);
            }
            Graph.AddChunk(c.I, c.J, nodes, links);
            Chunks++; Links += links.Count;
            // places name links in this chunk or a neighbour: count each on its link, now or once that link is known
            foreach (var pl in p.All)
            {
                if (pl.From == 0 && pl.To == 0) continue;
                var sort = PlaceKinds.Of(pl.Name);
                if (sort == PlaceSort.None) continue;
                var k = pl.From < pl.To ? (pl.From, pl.To) : (pl.To, pl.From);
                if (_links.TryGetValue(k, out var link)) { PlaceKinds.Count(link, sort); Places++; }
                else Pending.Add((k, sort));
            }
            for (int n = Pending.Count - 1; n >= 0; n--)
                if (_links.TryGetValue(Pending[n].Item1, out var link)) { PlaceKinds.Count(link, Pending[n].Item2); Places++; Pending.RemoveAt(n); }
            var mains = new List<long>();
            foreach (var n in c.Nodes) if (n.OnMainRoad) mains.Add(n.Id);
            MainNodes[(c.I, c.J)] = mains;
        }

        /// In the menu: a made-up chunk through the graph, a route walk and its numbers, so their code (its generic
        /// dictionaries and lists) is compiled before a world (the first add in a world took 16 ms, 2026-12-20).
        /// What the warm-up's made-up signs got to (logged).
        public static string WarmResult = "";
        public static void Warm()
        {
            Reset(-2);
            // a made-up chunk whose neighbours are in (so its dots are complete and walks end, 2026-12-20: with none, every
            // walk waited for a chunk and the steps after it were never run): main dots a (south) and m (north), side
            // dots b (a junction: a-b-m nearly straight, so a way back; b-c leaves it) and c (a crossing road d-c-e that
            // b-c can't go on along: it ends there)
            long a = RoadAtlas.NodeId(0, 0, 0), m = RoadAtlas.NodeId(0, 0, 1), b = RoadAtlas.NodeId(0, 0, 2), c = RoadAtlas.NodeId(0, 0, 3),
                 d = RoadAtlas.NodeId(0, 0, 4), e = RoadAtlas.NodeId(0, 0, 5);
            RoadLink L(long f, long t, RoadKind k, double x0, double z0, double x1, double z1) =>
                new RoadLink { From = f, To = t, Kind = k, Length = System.Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0)), Path = new[] { x0, z0, x1, z1 }, Coarse = new[] { x0, z0, x1, z1 } };
            var chunk = new RoadChunk
            {
                I = 0, J = 0, World = -2,
                Nodes = new[]
                {
                    new RoadNode { Id = a, X = 0, Z = 0, OnMainRoad = true }, new RoadNode { Id = m, X = 0, Z = 1000, OnMainRoad = true },
                    new RoadNode { Id = b, X = 100, Z = 500 }, new RoadNode { Id = c, X = 900, Z = 520 },
                    new RoadNode { Id = d, X = 900, Z = 900 }, new RoadNode { Id = e, X = 900, Z = 100 },
                },
                Links = new[]
                {
                    L(a, m, RoadKind.Main, 0, 0, 0, 1000), L(a, b, RoadKind.Side, 0, 0, 100, 500),
                    L(b, m, RoadKind.Side, 100, 500, 0, 1000), L(b, c, RoadKind.Side, 100, 500, 900, 520),
                    L(c, d, RoadKind.Side, 900, 520, 900, 900), L(c, e, RoadKind.Side, 900, 520, 900, 100),
                }
            };
            var places = new RoadPlaces { I = 0, J = 0, World = -2, All = new[] { new RoadPlace { Building = 1, Name = "Muhely", From = a, To = b, Kind = PlaceKind.SideRoad } } };
            Add(chunk, places);
            foreach (var (i, j) in new[] { (0, -1), (-1, 0), (-1, -1), (1, 0), (0, 1), (1, 1), (-1, 1), (1, -1) })   // all around: a walk's places settle
                Add(new RoadChunk { I = i, J = j, World = -2, Nodes = new RoadNode[0], Links = new RoadLink[0] }, new RoadPlaces { I = i, J = j, World = -2, All = new RoadPlace[0] });
            foreach (var n in new[] { a, m }) foreach (var l in Graph.At(n)) Routes.Follow(Graph, n, l);
            // a sign's own steps (its walk over frames, what it says, its place, its faces) from both main dots, the
            // scan's collections, a chunk asked for and pumped
            var said = new List<string>();
            foreach (var n in new[] { a, m }) foreach (var l in Graph.At(n)) if (!l.Main) said.Add(Signs.WarmSteps(n, l));
            foreach (var l in Graph.At(b)) if (l.Other(b) == c) said.Add(Signs.WarmSteps(b, l));   // ends at the crossing road
            var jways = new List<JunctionWay>();
            if (Routes.JunctionWays(Graph, b, jways, out _, out _) && jways.Count > 0)
                said.Add(Signs.WarmJunction(b, jways[0].Approach, jways[0].Out, jways[0].Distance, jways[0].TurnDeg));
            WarmResult = string.Join("; ", said);
            Signs.WarmScan(a);
            Ask(5, 5); Pump(); Ask(0, 0); Pump();
            Reset(-1);
        }

        /// Why chunk (i, j) isn't in the graph yet.
        public static string Why(int i, int j)
        {
            if (Graph == null) return "no graph";
            if (Graph.HasChunk(i, j)) return "in";
            var c = RoadAtlas.Chunk(i, j);
            var p = RoadAtlas.Places(i, j);
            return (c == null ? "links not ready" : "links ready") + ", " + (p == null ? "places not ready" : "places ready") + (c != null && p != null ? ", waiting its turn" : "");
        }

        /// Places whose link wasn't in the graph yet when their chunk came.
        static readonly List<((long, long), PlaceSort)> Pending = new List<((long, long), PlaceSort)>();
    }
}
