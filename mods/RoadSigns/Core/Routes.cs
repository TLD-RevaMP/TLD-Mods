using System;
using System.Collections.Generic;

namespace RoadSigns.Core
{
    /// How a route ends, followed from a side road's mouth on the main road.
    public enum RouteEnd
    {
        /// Not known yet: a road chunk it needs isn't loaded (Walk.Need says which).
        Pending,
        /// It meets the main road again (Walk.Rejoin, Walk.Route1).
        Rejoins,
        /// It runs into another road and stops there (no straight way on).
        EndsAtRoad,
        /// A dot with no other road.
        DeadEnd,
        /// It goes on past MaxLength, or farther than MaxAside from the main road.
        NoReturn
    }

    /// What a sign at a side road's mouth says: the road followed as it is ("it says what you drive").
    public sealed class Walk
    {
        public RouteEnd End;
        /// The dot on the main road it starts from and the link it starts along.
        public long Mouth;
        public Link First;
        /// Metres along the route to where it ends (the main road again, the other road, the dead end, or how far it
        /// was followed).
        public double Length;
        /// Metres to the first dot where another road leaves it (NaN: none before the end).
        public double NextJunction = double.NaN;
        /// Where it meets the main road again, and the main road's own length between the mouth and there; Route1Dir +1
        /// when that is north of the mouth along the main road (the way its links run), -1 south.
        public long Rejoin;
        public double Route1 = double.NaN;
        public int Route1Dir;
        /// The main road's places between the mouth and the rejoin.
        public int Route1Places;
        /// The route's places (and of them fuel, shops, workshops, houses), and its links in order.
        public int Places, Fuel, Shops, Workshops, Houses, Water;
        public readonly List<Link> Links = new List<Link>();
        /// The chunk to load before it can be known (Pending).
        public (int i, int j) Need;
        /// The route's identity: its smallest link key (the same from both of its ends when it is shorter than the walk).
        public (long, long) Id;
        /// Metres saved by taking it instead of the main road (negative: longer). NaN unless it rejoins.
        public double Saving => End == RouteEnd.Rejoins ? Route1 - Length : double.NaN;
    }

    /// One side-road intersection sign: a driver arriving along Approach at At is shown Out as the way back to Route 1,
    /// with Distance the actual route distance from the junction back to the main road. TurnDeg is the signed turn from
    /// the approach's travel direction to Out leaving the junction: positive is right, negative is left, 0 straight.
    public sealed class JunctionWay
    {
        public long At;
        public Link Approach, Out;
        public double Distance, TurnDeg;
        /// Unit direction leaving At along Out (the arrow tip's way), and the approach's travel direction toward At.
        public double OutX, OutZ, TravelX, TravelZ;
    }

    /// Routes: chains of side links that go on straight-ish through each dot, as real roads do. At a dot where only two
    /// roads meet, the road simply goes on (a bend). Where more meet, the side links are paired by the smallest turn
    /// (greedy), up to MaxTurnDeg; a link left without a partner ends its route there.
    /// The main road is its own route (Route 1) and every route ends where it meets it.
    public static class Routes
    {
        public static double MaxTurnDeg = 50.0;
        /// How far along a link its direction at a dot is measured (its first metres can be a straight stub).
        public static double DirReachM = 100.0;
        public static double MaxLength = 60000.0;
        public static double MaxAside = 30000.0;
        /// How far the main road is followed to find the rejoin's distance.
        public static double MaxRoute1 = 200000.0;

        /// The side link a route arriving at dot n along `from` goes on along, or null (its route ends at n).
        public static Link Continue(RoadGraph g, long n, Link from)
        {
            var links = g.At(n);
            var side = new List<Link>(links.Count);
            foreach (var l in links) if (!l.Main) side.Add(l);
            if (side.Count < 2) return null;
            // only two roads at the dot: a bend in one road, whatever its angle
            if (side.Count == 2 && links.Count == 2) return side[0] == from ? side[1] : side[1] == from ? side[0] : null;
            var dir = new (double x, double z)[side.Count];
            for (int k = 0; k < side.Count; k++) { side[k].Leaving(n, DirReachM, out double dx, out double dz); dir[k] = (dx, dz); }
            // every pair by its turn: straight on is leaving in opposite directions (dot product -1)
            var pairs = new List<(double turn, int a, int b)>();
            for (int a = 0; a < side.Count; a++)
                for (int b = a + 1; b < side.Count; b++)
                {
                    double dot = -(dir[a].x * dir[b].x + dir[a].z * dir[b].z);
                    double turn = Math.Acos(Math.Max(-1.0, Math.Min(1.0, dot))) * 180.0 / Math.PI;
                    if (turn <= MaxTurnDeg) pairs.Add((turn, a, b));
                }
            // ties broken by the links' keys, so every machine pairs the same way
            pairs.Sort((p, q) =>
            {
                int c = p.turn.CompareTo(q.turn);
                if (c != 0) return c;
                c = Cmp(side[p.a].Key, side[q.a].Key);
                return c != 0 ? c : Cmp(side[p.b].Key, side[q.b].Key);
            });
            var used = new bool[side.Count];
            foreach (var (_, a, b) in pairs)
            {
                if (used[a] || used[b]) continue;
                used[a] = used[b] = true;
                if (side[a] == from) return side[b];
                if (side[b] == from) return side[a];
            }
            return null;
        }

        private static int Cmp((long, long) x, (long, long) y) { int c = x.Item1.CompareTo(y.Item1); return c != 0 ? c : x.Item2.CompareTo(y.Item2); }

        /// The route that leaves main-road dot `mouth` along side link `first`, followed to its end (all at once; the
        /// game follows it a few links a frame with a Walker).
        public static Walk Follow(RoadGraph g, long mouth, Link first)
        {
            var w = new Walker(g, mouth, first);
            while (!w.Step(int.MaxValue)) { }
            return w.Walk;
        }

        /// The main road's length (and places) from `a` to `b`, both on it: its links followed both ways from `a`.
        /// False (and the walk Pending) while a chunk on the way isn't loaded; false with NaN when not found.
        public static bool Route1Between(RoadGraph g, long a, long b, Walk w)
        {
            new Route1Search(a, b).Step(g, w, int.MaxValue);
            return !double.IsNaN(w.Route1) && w.End != RouteEnd.Pending;
        }

        internal static int CmpKey((long, long) x, (long, long) y) => Cmp(x, y);

        /// Following side link `leave` away from `from` along the route (straightest continuation at each dot), the
        /// actual distance to the main road: false when it never reaches it, or when a chunk on the way isn't loaded
        /// (waits, need: that chunk). Deterministic and cheap enough to plan intersection signs.
        public static bool BackWay(RoadGraph g, long from, Link leave, out double distance, out bool waits, out (int i, int j) need)
        {
            distance = 0; waits = false; need = default;
            var seen = new HashSet<(long, long)>();
            long at = from; Link link = leave;
            while (true)
            {
                if (!seen.Add(link.Key)) return false;              // a closed ring that misses the main road
                distance += link.Length;
                if (distance > MaxLength) return false;
                long n = link.Other(at);
                if (g.OnMain(n)) return true;
                if (!g.Complete(n, out need)) { waits = true; return false; }
                if (g.At(n).Count <= 1) return false;
                var next = Continue(g, n, link);
                if (next == null) return false;                     // ends at another road
                at = n; link = next;
            }
        }

        /// The intersection signs for the junction at `at`: for every approach except the one arm that itself leads back
        /// to Route 1, the outgoing arm toward Route 1 (the shortest actual route distance among its arms; a tie broken
        /// by the links' keys) and the distance. Empty when `at` is on the main road, has fewer than three arms, or no
        /// arm reaches Route 1. False with waits=true when a chunk on a candidate route isn't loaded yet. Approaches are
        /// in link-key order, so the same junction gives the same signs on every machine.
        public static bool JunctionWays(RoadGraph g, long at, List<JunctionWay> ways, out bool waits, out (int i, int j) need)
        {
            ways.Clear(); waits = false; need = default;
            if (g.OnMain(at)) return false;
            if (!g.Complete(at, out need)) { waits = true; return false; }
            var links = new List<Link>();
            foreach (var l in g.At(at)) if (!l.Main) links.Add(l);
            if (links.Count < 3) return false;
            links.Sort((a, b) => Cmp(a.Key, b.Key));
            Link best = null; double bestDist = double.MaxValue;
            foreach (var l in links)
            {
                if (BackWay(g, at, l, out double d, out bool w, out var nd))
                {
                    if (d < bestDist || (d == bestDist && best != null && Cmp(l.Key, best.Key) < 0)) { best = l; bestDist = d; }
                }
                else if (w) { waits = true; need = nd; return false; }
            }
            if (best == null) return false;
            double bx, bz; best.Leaving(at, DirReachM, out bx, out bz);
            foreach (var l in links)
            {
                if (l == best) continue;
                double ax, az; l.Leaving(at, DirReachM, out ax, out az);
                // the driver travels toward the junction: the opposite of leaving it along the approach
                double tx = -ax, tz = -az;
                double right = bx * tz - bz * tx, fwd = bx * tx + bz * tz;
                double turn = Math.Atan2(right, fwd) * 180.0 / Math.PI;
                ways.Add(new JunctionWay
                {
                    At = at, Approach = l, Out = best, Distance = bestDist, TurnDeg = turn,
                    OutX = bx, OutZ = bz, TravelX = tx, TravelZ = tz
                });
            }
            return ways.Count > 0;
        }
    }

    /// What the big sign on the main road before an intersection needs (pure: tested without the game).
    public static class Advance
    {
        /// The point `metres` back along the main road from dot `n`, coming in on main link `approach`: on `link`, `m`
        /// metres from its dot `from` (the one nearer the intersection). Stops `clear` metres short of an earlier
        /// intersection (`metres` is then what it got). False when there is less than `least`, or with waits when a chunk
        /// on the way isn't loaded.
        public static bool Back(RoadGraph g, long n, Link approach, ref double metres, double clear, double least,
            out Link link, out long from, out double m, out bool waits, out (int i, int j) need)
        {
            link = approach; from = n; m = 0; waits = false; need = default;
            double before = 0;
            while (true)
            {
                if (metres <= before + link.Length) { m = metres - before; return metres >= least; }
                long o = link.Other(from);
                if (!g.Complete(o, out need)) { waits = true; return false; }
                Link next = null; bool crossing = false;
                foreach (var l in g.At(o)) { if (!l.Main) crossing = true; else if (l != link) next = l; }
                if (crossing || next == null)
                {
                    // the road before this one's intersection: its own signs stand there
                    metres = Math.Max(before + 1.0, before + link.Length - clear);
                    m = metres - before;
                    return metres >= least;
                }
                before += link.Length; from = o; link = next;
            }
        }

        /// The way a driver coming in along `approach` to `n` turns to leave along `leave`: -1 left, 0 on, +1 right.
        public static int Turn(long n, Link approach, Link leave)
        {
            approach.Leaving(n, Routes.DirReachM, out double ax, out double az);
            leave.Leaving(n, Routes.DirReachM, out double bx, out double bz);
            double tx = -ax, tz = -az;
            double deg = Math.Atan2(bx * tz - bz * tx, bx * tx + bz * tz) * 180.0 / Math.PI;
            return deg > 10.0 ? 1 : deg < -10.0 ? -1 : 0;
        }

        /// Whether a route rejoins the main road ahead of a driver coming in along `approach` (not behind them).
        public static bool Ahead(long n, Link approach, Walk w) => w.End == RouteEnd.Rejoins && w.Route1Dir != 0 && w.Route1Dir > 0 == (approach.B == n);

        /// The road that saves the most, of those that come back to the main road ahead: its index, or -1 when none
        /// saves at least `least` km. A tie goes to the first.
        public static int Best(IReadOnlyList<(bool ahead, double savingKm)> roads, double least = 0.05)
        {
            int best = -1;
            for (int i = 0; i < roads.Count; i++)
                if (roads[i].ahead && roads[i].savingKm >= least && (best < 0 || roads[i].savingKm > roads[best].savingKm)) best = i;
            return best;
        }
    }

    /// The main road followed both ways from `a` until `b`, a few links at a time.
    internal sealed class Route1Search
    {
        readonly long _a, _b;
        int _dir; long _at; Link _prev; double _len; int _places;
        public Route1Search(long a, long b) { _a = a; _b = b; _at = a; }

        /// Up to `links` main links further (true: finished: found (w.Route1 set), not found (NaN), or waiting for a
        /// chunk (w.End Pending, w.Need), to go on from the same place once it is loaded).
        public bool Step(RoadGraph g, Walk w, int links)
        {
            for (; _dir < 2; _dir++, _at = _a, _prev = null, _len = 0, _places = 0)
            {
                while (_len <= Routes.MaxRoute1)
                {
                    if (links-- <= 0) return false;
                    if (!g.Complete(_at, out var need)) { w.End = RouteEnd.Pending; w.Need = need; return true; }
                    Link next = null;
                    foreach (var l in g.At(_at))
                    {
                        if (!l.Main || l == _prev) continue;
                        // first step: one way is the link leaving from its A end (north, the way main links run), the
                        // other the one arriving at its B end
                        if (_prev == null && (_dir == 0 ? l.A != _at : l.B != _at)) continue;
                        next = l; break;
                    }
                    if (next == null) break;
                    _len += next.Length; _places += next.Places;
                    _at = next.Other(_at); _prev = next;
                    if (_at == _b) { w.Route1 = _len; w.Route1Dir = _dir == 0 ? 1 : -1; w.Route1Places = _places; w.End = RouteEnd.Rejoins; return true; }
                }
            }
            return true;
        }
    }

    /// A route followed a few links at a time (a long one is hundreds of links: in one frame it was several
    /// milliseconds, 2026-12-20). Step until it says it is done; a walk waiting for a chunk (Walk.End Pending, Walk.Need)
    /// goes on from where it stopped once the chunk is in the graph (the graph only grows).
    public sealed class Walker
    {
        readonly RoadGraph _g;
        readonly long _mouth;
        readonly HashSet<(long, long)> _seen = new HashSet<(long, long)>();
        Link _link; long _at; (long, long) _id;
        bool _added, _walked, _finished, _routed;
        int _settled;                                // links whose places are known for good (Settle)
        Route1Search _r1;
        public readonly Walk Walk;

        public Walker(RoadGraph g, long mouth, Link first)
        {
            _g = g; _mouth = mouth; _link = first; _at = mouth; _id = first.Key;
            Walk = new Walk { Mouth = mouth, First = first, End = RouteEnd.Pending };
        }

        public bool Done => _finished;
        RouteEnd _end;

        enum Settled { Yes, OutOfShare, WaitsForChunk }

        /// Every chunk around every dot of the route in the graph? (WaitsForChunk: Walk.Need says which; OutOfShare:
        /// this step's links are used, on next step.)
        Settled Settle(ref int links)
        {
            var w = Walk;
            for (; _settled < w.Links.Count; _settled++)
            {
                if (links-- <= 0) return Settled.OutOfShare;
                var l = w.Links[_settled];
                foreach (long n in new[] { l.A, l.B })
                {
                    var (ci, cj) = _g.ChunkOf(n);
                    for (int di = -1; di <= 1; di++)
                        for (int dj = -1; dj <= 1; dj++)
                            if (!_g.HasChunk(ci + di, cj + dj)) { w.Need = (ci + di, cj + dj); return Settled.WaitsForChunk; }
                }
            }
            return Settled.Yes;
        }

        /// Up to `links` links further (true: the walk is finished, or it waits for a chunk: Walk.End says which).
        public bool Step(int links)
        {
            if (_finished) return true;
            var w = Walk;
            w.End = RouteEnd.Pending;
            while (!_walked)
            {
                if (links-- <= 0) return false;
                if (!_added)
                {
                    if (!_seen.Add(_link.Key)) { w.End = RouteEnd.NoReturn; _walked = true; break; }   // a closed ring of side roads
                    w.Links.Add(_link);
                    w.Length += _link.Length;
                    w.Places += _link.Places; w.Fuel += _link.Fuel; w.Shops += _link.Shops; w.Workshops += _link.Workshops; w.Houses += _link.Houses; w.Water += _link.Water;
                    if (Routes.CmpKey(_link.Key, _id) < 0) _id = _link.Key;
                    _added = true;
                }
                long n = _link.Other(_at);
                if (!_g.Complete(n, out var need)) { w.Need = need; return true; }   // Pending: on from here later
                if (_g.OnMain(n)) { w.End = RouteEnd.Rejoins; w.Rejoin = n; _walked = true; break; }
                var others = _g.At(n);
                if (others.Count >= 3 && double.IsNaN(w.NextJunction)) w.NextJunction = w.Length;
                if (others.Count <= 1) { w.End = RouteEnd.DeadEnd; _walked = true; break; }
                var next = Routes.Continue(_g, n, _link);
                if (next == null) { w.End = RouteEnd.EndsAtRoad; _walked = true; break; }
                if (w.Length > Routes.MaxLength || (_g.Pos(n, out double x, out _) && Math.Abs(x) > Routes.MaxAside)) { w.End = RouteEnd.NoReturn; _walked = true; break; }
                _at = n; _link = next; _added = false;
            }
            w.Id = _id;
            if (!_routed)
            {
                if (_r1 == null && w.End != RouteEnd.Rejoins) { _routed = true; _end = w.End; }
                else
                {
                    // the main road's own length between the mouth and the rejoin (Pending again while a chunk on it is missing)
                    if (_r1 == null) _r1 = new Route1Search(_mouth, w.Rejoin);
                    w.End = RouteEnd.Rejoins;
                    if (!_r1.Step(_g, w, links)) { w.End = RouteEnd.Pending; return false; }
                    if (w.End == RouteEnd.Pending) return true;
                    _routed = true; _end = RouteEnd.Rejoins;
                }
            }
            // its places: a link is given the places of the buildings in any chunk next to its dots' chunks, whenever
            // those chunks come; counted only once all of them are in, so every machine counts the same (two players
            // saw fuel 0 and 1 on one sign, 2026-12-20)
            var settled = Settle(ref links);
            if (settled != Settled.Yes) { w.End = RouteEnd.Pending; return settled == Settled.WaitsForChunk; }
            w.Places = w.Fuel = w.Shops = w.Workshops = w.Houses = w.Water = 0;
            foreach (var l in w.Links) { w.Places += l.Places; w.Fuel += l.Fuel; w.Shops += l.Shops; w.Workshops += l.Workshops; w.Houses += l.Houses; w.Water += l.Water; }
            w.End = _end;
            _finished = true;
            return true;
        }
    }
}
