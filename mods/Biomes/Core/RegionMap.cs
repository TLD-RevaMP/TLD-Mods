using System;

namespace Biomes.Core
{
    /// Up to four biomes and their weights (summing to 1) at one point.
    public struct BiomeWeights
    {
        public Biome B0, B1, B2, B3;
        public double W0, W1, W2, W3;
        public int Count;
        /// The biome region the point is in, and how far it is from the region's nearest border (m).
        public Biome Own;
        public double BorderDistance;

        public void Add(Biome b, double w)
        {
            if (w <= 0) return;
            for (int i = 0; i < Count; i++)
                if (Get(i) == b) { Set(i, b, Weight(i) + w); return; }
            if (Count < 4) { Set(Count++, b, w); return; }
            // full: the weakest gives way (the caller normalizes again, so the weights still sum to 1)
            int weakest = 0;
            for (int i = 1; i < 4; i++) if (Weight(i) < Weight(weakest)) weakest = i;
            if (w > Weight(weakest)) Set(weakest, b, w);
        }

        public Biome Get(int i) => i == 0 ? B0 : i == 1 ? B1 : i == 2 ? B2 : B3;
        public double Weight(int i) => i == 0 ? W0 : i == 1 ? W1 : i == 2 ? W2 : W3;

        void Set(int i, Biome b, double w)
        {
            switch (i)
            {
                case 0: B0 = b; W0 = w; break;
                case 1: B1 = b; W1 = w; break;
                case 2: B2 = b; W2 = w; break;
                default: B3 = b; W3 = w; break;
            }
        }

        public void Scale(double f) { W0 *= f; W1 *= f; W2 *= f; W3 *= f; }

        public void Normalize()
        {
            double s = W0 + W1 + W2 + W3;
            if (s <= 0) return;
            W0 /= s; W1 /= s; W2 /= s; W3 /= s;
        }

        public double Of(Biome b)
        {
            for (int i = 0; i < Count; i++) if (Get(i) == b) return Weight(i);
            return 0;
        }

        public Biome Strongest()
        {
            Biome best = B0; double w = W0;
            for (int i = 1; i < Count; i++) if (Weight(i) > w) { w = Weight(i); best = Get(i); }
            return best;
        }
    }

    /// The biome map, in two layers.
    ///
    /// Regions: the world is split into large irregular regions (a jittered cell pattern, stretched along the main
    /// road so a drive usually spends 30-40 km, about a quarter of an hour, in one), each one biome picked from slow
    /// "climate" noises (heat, wetness, ruggedness), so neighbours make sense. Where two regions meet they blend over
    /// a width that depends on the pair: wide fades between similar land, sharp edges at plateaus and mesas, a prairie
    /// strip between dry land and woods (never side by side), and always a gentle ramp where the main road crosses.
    ///
    /// Patches: some biomes are small by nature (a salt flat, a field of mesas, a patch of badlands, a grove, a
    /// clearing). A finer cell pattern puts 5-10 km patches of them inside the large regions, chosen to fit the
    /// region around them (a salt flat in the dunes, a grove on the prairie, a meadow in the forest).
    public sealed class RegionMap
    {
        public const double CellX = 28000, CellZ = 40000;  // region cell spacing across / along the main road (m)
        public const double PatchX = 7000, PatchZ = 8000;   // patch cell spacing
        const double Jitter = 0.7;
        readonly uint _seed, _warpA, _warpB, _heat, _wet, _rug, _pick, _patch, _patchKind, _patchWarp;
        public Func<double, double, double> RoadDistance = (x, z) => Math.Abs(x);
        /// The distance the gentle ramps at borders near the road are measured from (null: RoadDistance). In a Biomes
        /// main-road world: from the line through the road generator's dots (RoadLine.DotLine), which the road keeps
        /// within ~0.6 km of, not from the road's own way: the road's way is planned over these biomes (Router), and
        /// asking for it here froze the world's start (each plan asking for the next chunk's road, 2026-12-14).
        public Func<double, double, double> BandDistance;   // distance (m) to the main road's line

        public RegionMap(int seed)
        {
            _seed = (uint)seed;
            _warpA = Noise.Hash(_seed, 101); _warpB = Noise.Hash(_seed, 102);
            _heat = Noise.Hash(_seed, 103); _wet = Noise.Hash(_seed, 104); _rug = Noise.Hash(_seed, 105); _pick = Noise.Hash(_seed, 106);
            _patch = Noise.Hash(_seed, 107); _patchKind = Noise.Hash(_seed, 108); _patchWarp = Noise.Hash(_seed, 109);
        }

        public void CellCentre(int i, int j, out double cx, out double cz)
        {
            uint h = Noise.Hash(i, j, _seed);
            cx = (i + 0.5 + (Noise.Unit(h) - 0.5) * Jitter) * CellX;
            cz = (j + 0.5 + (Noise.Unit(Noise.Hash(h, 7)) - 0.5) * Jitter) * CellZ;
        }

        /// Exact caches of the per-cell answers (region cells, patch cells): each is a function of its integers alone, and
        /// a biome lookup asked them ~250 times (25 region cells, nine patch cells each with its own region lookup), ~3
        /// noises apiece: most of a ground height's cost (2026-12-15: 80 us). Lock-free: one 64-bit word an entry,
        /// key and answer together, so a reader on another thread sees either a whole entry or a miss.
        readonly long[] _cellCache = new long[CacheSize], _patchCache = new long[CacheSize];
        const int CacheSize = 1 << 13;

        static int CacheSlot(int i, int j) => (int)((uint)(i * 73856093 ^ j * 19349663) & (CacheSize - 1));

        // entry: bits 0..7 the answer + 1 (0: empty), bits 8..63 the key's low 56 bits checked with i/j kept to 28 bits
        static bool CacheGet(long[] c, int i, int j, out Biome b)
        {
            long e = System.Threading.Volatile.Read(ref c[CacheSlot(i, j)]);
            b = Biome.Count;
            if ((e & 0xff) == 0 || !Fits(i) || !Fits(j) || (long)((ulong)e >> 8) != Packed(i, j)) return false;
            b = (Biome)((e & 0xff) - 1);
            return true;
        }

        static void CachePut(long[] c, int i, int j, Biome b)
        {
            if (!Fits(i) || !Fits(j)) return;
            System.Threading.Volatile.Write(ref c[CacheSlot(i, j)], Packed(i, j) << 8 | ((long)b + 1));
        }

        static bool Fits(int v) => v >= -(1 << 27) && v < (1 << 27);
        static long Packed(int i, int j) => ((long)(i & 0xfffffff) << 28) | (long)(j & 0xfffffff);

        /// A region's biome: its climate's pick, except that every other region along the road gives way to a related
        /// biome when it would repeat the region before it, so one biome never runs on for two regions in a row.
        public Biome CellBiome(int i, int j)
        {
            if (CacheGet(_cellCache, i, j, out var cached)) return cached;
            var r = CellBiomeUncached(i, j);
            CachePut(_cellCache, i, j, r);
            return r;
        }

        Biome CellBiomeUncached(int i, int j)
        {
            Biome b = ClimateBiome(i, j);
            if ((j & 1) != 0 && b == ClimateBiome(i, j - 1)) b = Related(b, Noise.Unit(Noise.Hash(i, j, _pick + 1)));
            return b;
        }

        /// A biome that can stand in for another in the same climate.
        static Biome Related(Biome b, double pick)
        {
            switch (b)
            {
                case Biome.Forest: return pick < 0.65 ? Biome.Hills : Biome.Prairie;
                case Biome.Prairie: return pick < 0.5 ? Biome.Hills : Biome.Badlands;
                case Biome.Taiga: return pick < 0.35 ? Biome.Mountains : pick < 0.7 ? Biome.WinterForest : Biome.Forest;
                case Biome.WinterForest: return pick < 0.5 ? Biome.Taiga : pick < 0.75 ? Biome.Mountains : Biome.Forest;
                case Biome.Mountains: return pick < 0.4 ? Biome.Taiga : pick < 0.7 ? Biome.WinterForest : Biome.Forest;
                case Biome.Dunes: return pick < 0.6 ? Biome.Mesas : Biome.CanyonLand;
                case Biome.Mesas: return pick < 0.6 ? Biome.Dunes : Biome.Badlands;
                case Biome.CanyonLand: return pick < 0.5 ? Biome.Mesas : Biome.Badlands;
                case Biome.Badlands: return pick < 0.5 ? Biome.Dunes : Biome.Mesas;
                case Biome.Swamp: return pick < 0.6 ? Biome.Forest : Biome.Prairie;
                case Biome.ExtremePeaks: return pick < 0.6 ? Biome.Mountains : Biome.Taiga;
                default: return pick < 0.5 ? Biome.Forest : Biome.Prairie;
            }
        }

        /// The climate at a region's centre decides its biome.
        Biome ClimateBiome(int i, int j)
        {
            CellCentre(i, j, out double cx, out double cz);
            double heat = Spread(Noise.Fbm(cx, cz, 105000, 3, _heat));
            double wet = Spread(Noise.Fbm(cx, cz, 85000, 3, _wet));
            double rug = Spread(Noise.Fbm(cx, cz, 75000, 3, _rug));
            double pick = Noise.Unit(Noise.Hash(i, j, _pick));
            if (rug > 0.78)
            {
                if (heat > 0.55 && wet < 0.5) return Biome.CanyonLand;
                // the most rugged, not hot: the Extreme Peaks, now and then (a rare thing to experience)
                return rug > 0.88 && heat < 0.55 ? Biome.ExtremePeaks : Biome.Mountains;
            }
            if (heat > 0.58)
            {
                if (wet < 0.48)
                    return pick < 0.4 ? Biome.Dunes : pick < 0.6 ? Biome.Mesas : pick < 0.82 ? Biome.CanyonLand : Biome.Badlands;   // salt flats come as patches
                return wet < 0.62 ? (pick < 0.45 ? Biome.Prairie : Biome.Hills) : pick < 0.4 ? Biome.Swamp : Biome.Forest;   // warm and wet: woods or swamp
            }
            if (heat < 0.36) return wet > 0.42 ? (pick < 0.5 ? Biome.Taiga : Biome.WinterForest) : pick < 0.3 ? Biome.Prairie : pick < 0.65 ? Biome.Mountains : Biome.Taiga;   // cold and dry: steppe, mountains, thin pines
            if (wet > 0.56) return wet > 0.7 && pick < 0.3 ? Biome.Swamp : Biome.Forest;
            if (wet > 0.38) return pick < 0.62 ? Biome.Hills : Biome.Prairie;
            return pick < 0.35 ? Biome.Badlands : pick < 0.55 ? Biome.Mesas : pick < 0.7 ? Biome.Dunes : Biome.Prairie;   // a cooler desert
        }

        /// The climate's wetness at a point, 0..1 (what picks forests over prairie, and where lakes are likelier).
        public double Wetness(double x, double z) => Spread(Noise.Fbm(x, z, 85000, 3, _wet));

        /// Climate noise (about -0.6..0.6) to 0..1, stretched so every climate is common.
        static double Spread(double n) => Noise.Clamp01(0.5 + 1.6 * n);

        /// How far (m) a biome's region reaches into its neighbours as it fades out. Each side of a border fades over
        /// the other side's width, so a weight never jumps, whichever region is nearest.
        static double Edge(Biome b)
        {
            switch (b)
            {
                case Biome.Mountains: return 2500;     // a foothill belt
                case Biome.ExtremePeaks: return 2500;  // a foothill belt (3500 was past the 2.5 km the neighbours are looked for in: the weight jumped, 2026-12-14)
                case Biome.CanyonLand: return 150;     // a rim: the plateau ends in a cliff
                case Biome.Mesas: return 350;
                case Biome.SaltFlat: return 500;
                case Biome.Dunes: return 900;
                default: return 1200;                  // a gradual fade, about 2.4 km across the border
            }
        }

        static bool Forbidden(Biome a, Biome b) => Biomes.IsDry(a) && Biomes.IsWooded(b) || Biomes.IsDry(b) && Biomes.IsWooded(a);

        /// How far (m) a point looks for a border with another biome; beyond it BorderDistance stays MaxValue.
        public const double BorderReach = 6000;

        const int Cand = 25;   // 5 x 5 cells: every region within the widest edge (2.5 km) of the point

        /// The patches that fit inside a region of each biome, how often a patch cell holds one, and their mix.
        static Biome PatchFor(Biome region, double roll, double kind)
        {
            switch (region)
            {
                case Biome.Dunes: return roll < 0.45 ? (kind < 0.5 ? Biome.SaltFlat : Biome.Mesas) : Biome.Count;
                case Biome.Mesas: return roll < 0.38 ? (kind < 0.4 ? Biome.Dunes : kind < 0.7 ? Biome.SaltFlat : Biome.Badlands) : Biome.Count;
                case Biome.Badlands: return roll < 0.30 ? (kind < 0.5 ? Biome.Mesas : Biome.SaltFlat) : Biome.Count;
                case Biome.Prairie: return roll < 0.38 ? (kind < 0.4 ? Biome.Forest : kind < 0.7 ? Biome.Badlands : Biome.Hills) : Biome.Count;
                case Biome.Forest: return roll < 0.30 ? (kind < 0.45 ? Biome.Prairie : Biome.Hills) : Biome.Count;
                case Biome.Taiga: return roll < 0.23 ? (kind < 0.5 ? Biome.Prairie : Biome.WinterForest) : Biome.Count;
                case Biome.WinterForest: return roll < 0.25 ? Biome.Taiga : Biome.Count;   // a stand of snowy pines
                case Biome.Hills: return roll < 0.38 ? (kind < 0.5 ? Biome.Forest : Biome.Prairie) : Biome.Count;
                case Biome.Swamp: return roll < 0.3 ? Biome.Forest : Biome.Count;   // a wooded island
                default: return Biome.Count;   // mountains and canyon land: a patch would punch a pit into them
            }
        }

        public BiomeWeights Weights(double x, double z) => Weights(x, z, double.NaN);

        /// The biomes as they would be with no road anywhere (no gentle ramps at the road): what the route-finder plans
        /// over. It must not ask for the road: the road's way is what it is working out (asking froze the world at its
        /// start, each plan asking for the next chunk's road, 2026-12-14).
        public BiomeWeights NaturalWeights(double x, double z) => Weights(x, z, 1e9);

        /// `roadDist`: the distance to the road to use (NaN: ask RoadDistance).
        public BiomeWeights Weights(double x, double z, double roadDist0)
        {
            // the last answer per thread: a landform asks again for the point its caller just looked up (Water.ShortRoom
            // under Landforms.ShortHills, 2026-12-15: a third of a ground height's cost)
            // (and only while the road's distance comes from the same function: a tool may set another)
            bool memo = double.IsNaN(roadDist0);
            var rdf = BandDistance ?? RoadDistance;
            if (memo && _wOwner == this && _wRd == rdf && _wx == x && _wz == z) return _ww;
            var r = WeightsUncached(x, z, roadDist0);
            if (memo) { _wOwner = this; _wRd = rdf; _wx = x; _wz = z; _ww = r; }
            return r;
        }

        [ThreadStatic] static RegionMap _wOwner;
        [ThreadStatic] static Func<double, double, double> _wRd;
        [ThreadStatic] static double _wx, _wz;
        [ThreadStatic] static BiomeWeights _ww;

        BiomeWeights WeightsUncached(double x, double z, double roadDist0)
        {
            var w = RegionWeights(x, z, roadDist0);

            // the patch layer: a finer jittered pattern, each cell maybe a patch that fits the region at its centre
            double px = x + 900 * Noise.Fbm(x, z, 4000, 2, _patchWarp), pz = z + 900 * Noise.Fbm(x, z, 4000, 2, _patchWarp + 1);
            int pi = (int)Math.Floor(px / PatchX), pj = (int)Math.Floor(pz / PatchZ);
            var pb = PatchBlockAt(pi, pj);
            Span<double> dist = stackalloc double[9];
            int nearest = 0;
            for (int n = 0; n < 9; n++)
            {
                double cx = pb.Cx[n], cz = pb.Cz[n];
                dist[n] = Math.Sqrt((cx - px) * (cx - px) + (cz - pz) * (cz - pz));
                if (dist[n] < dist[nearest]) nearest = n;
            }
            double roadDist = double.IsNaN(roadDist0) ? (BandDistance ?? RoadDistance)(x, z) : roadDist0;
            double roadBand = 1500 * (1 - Noise.SmoothStep(600, 3000, roadDist));   // the same gentle ramp as region borders
            double strength = 0, sum = 0, nearPatch = double.MaxValue;
            Span<byte> kinds = stackalloc byte[9];
            Span<double> ts = stackalloc double[9];
            for (int k = 0; k < 9; k++)
            {
                kinds[k] = (byte)Biome.Count;
                double g = (dist[k] - dist[nearest]) * 0.5;
                if (g >= Math.Max(1200, roadBand)) continue;
                Biome b = (Biome)pb.B[k];
                if (b == Biome.Count) continue;
                // a patch weighs 1 inside its cell and fades out over its edge width beyond it; two patches side by
                // side share their border half and half
                double t = k == nearest ? 1 : 1 - Noise.SmoothStep(0, Math.Max(Edge(b), roadBand), g);
                if (k != nearest) nearPatch = Math.Min(nearPatch, g);
                kinds[k] = (byte)b; ts[k] = t; sum += t;
                if (t > strength) strength = t;
            }
            if (strength <= 0) return w;
            Biome inside = (Biome)kinds[nearest];
            if (inside != Biome.Count)
            {
                // inside a patch: its border is the nearest other cell's
                double border = double.MaxValue;
                for (int k = 0; k < 9; k++) if (k != nearest && kinds[k] != (byte)inside) border = Math.Min(border, (dist[k] - dist[nearest]) * 0.5);
                w.BorderDistance = Math.Min(w.BorderDistance, border);
            }
            else w.BorderDistance = Math.Min(w.BorderDistance, nearPatch);
            Biome own = inside != Biome.Count ? inside : w.Own;
            w.Scale(1 - strength);
            for (int k = 0; k < 9; k++) if (kinds[k] != (byte)Biome.Count) w.Add((Biome)kinds[k], strength * ts[k] / sum);
            w.Normalize();
            w.Own = own;
            return w;
        }

        /// The patch biome of a patch cell, or Biome.Count when it holds none. Only well inside a region, so a patch
        /// never straddles two regions.
        public Biome PatchAt(int i, int j)
        {
            if (CacheGet(_patchCache, i, j, out var cached)) return cached;
            var r = PatchAtUncached(i, j);
            CachePut(_patchCache, i, j, r);
            return r;
        }

        Biome PatchAtUncached(int i, int j)
        {
            uint h = Noise.Hash(i, j, _patch);
            double roll = Noise.Unit(Noise.Hash(h, 11));
            if (roll >= 0.45) return Biome.Count;
            double cx = (i + 0.5 + (Noise.Unit(h) - 0.5) * Jitter) * PatchX, cz = (j + 0.5 + (Noise.Unit(Noise.Hash(h, 7)) - 0.5) * Jitter) * PatchZ;
            // (which region and how far its border is never depend on the road: so not asked, see NaturalWeights)
            var region = RegionWeights(cx, cz, 1e9);
            if (region.BorderDistance < 4000) return Biome.Count;
            return PatchFor(region.Own, roll, Noise.Unit(Noise.Hash(i, j, _patchKind)));
        }

        /// The 5 x 5 region cells round cell ci/cj: their centres and biomes (RegionWeights asks them for every point;
        /// each a function of its integers alone). Cached lock-free: a block is never changed once published.
        sealed class Block
        {
            public int Ci, Cj;
            public readonly double[] Cx = new double[Cand], Cz = new double[Cand];
            public readonly byte[] B = new byte[Cand];
            public bool Mixed;
        }

        readonly Block[] _blocks = new Block[1024];

        /// The 3 x 3 patch cells round pi/pj: their centres and patches (PatchAt), as Block.
        sealed class PatchBlock
        {
            public int Pi, Pj;
            public readonly double[] Cx = new double[9], Cz = new double[9];
            public readonly byte[] B = new byte[9];
        }

        readonly PatchBlock[] _patchBlocks = new PatchBlock[1024];

        PatchBlock PatchBlockAt(int pi, int pj)
        {
            int slot = (int)((uint)(pi * 73856093 ^ pj * 19349663) & (_patchBlocks.Length - 1));
            var b = System.Threading.Volatile.Read(ref _patchBlocks[slot]);
            if (b != null && b.Pi == pi && b.Pj == pj) return b;
            b = new PatchBlock { Pi = pi, Pj = pj };
            int n = 0;
            for (int i = pi - 1; i <= pi + 1; i++)
                for (int j = pj - 1; j <= pj + 1; j++)
                {
                    uint h = Noise.Hash(i, j, _patch);
                    b.Cx[n] = (i + 0.5 + (Noise.Unit(h) - 0.5) * Jitter) * PatchX;
                    b.Cz[n] = (j + 0.5 + (Noise.Unit(Noise.Hash(h, 7)) - 0.5) * Jitter) * PatchZ;
                    b.B[n] = (byte)PatchAt(i, j);
                    n++;
                }
            System.Threading.Volatile.Write(ref _patchBlocks[slot], b);
            return b;
        }

        Block BlockAt(int ci, int cj)
        {
            int slot = (int)((uint)(ci * 73856093 ^ cj * 19349663) & (_blocks.Length - 1));
            var b = System.Threading.Volatile.Read(ref _blocks[slot]);
            if (b != null && b.Ci == ci && b.Cj == cj) return b;
            b = new Block { Ci = ci, Cj = cj };
            bool dry = false, wooded = false;
            int n = 0;
            for (int i = ci - 2; i <= ci + 2; i++)
                for (int j = cj - 2; j <= cj + 2; j++)
                {
                    CellCentre(i, j, out b.Cx[n], out b.Cz[n]);
                    var bb = CellBiome(i, j);
                    b.B[n] = (byte)bb;
                    dry |= Biomes.IsDry(bb); wooded |= Biomes.IsWooded(bb);
                    n++;
                }
            b.Mixed = dry && wooded;
            System.Threading.Volatile.Write(ref _blocks[slot], b);
            return b;
        }

        /// The large regions alone.
        public BiomeWeights RegionWeights(double x, double z) => RegionWeights(x, z, double.NaN);

        public BiomeWeights RegionWeights(double x, double z, double roadDistance)
        {
            // warp the lookup so borders wander instead of being straight lines
            double wx = x + 8000 * Noise.Fbm(x, z, 55000, 2, _warpA) + 2000 * Noise.Fbm(x, z, 12000, 2, _warpA + 1);
            double wz = z + 8000 * Noise.Fbm(x, z, 55000, 2, _warpB) + 2000 * Noise.Fbm(x, z, 12000, 2, _warpB + 1);
            int ci = (int)Math.Floor(wx / CellX), cj = (int)Math.Floor(wz / CellZ);
            var blk = BlockAt(ci, cj);

            Span<double> dist = stackalloc double[Cand];
            int nearest = 0;
            for (int n = 0; n < Cand; n++)
            {
                double cx = blk.Cx[n], cz = blk.Cz[n];
                dist[n] = Math.Sqrt((cx - wx) * (cx - wx) + (cz - wz) * (cz - wz));
                if (dist[n] < dist[nearest]) nearest = n;
            }

            var w = new BiomeWeights();
            Biome own = (Biome)blk.B[nearest];
            w.Own = own;
            w.BorderDistance = double.MaxValue;
            // near the main road every border is a gentle ramp, so the road never meets a cliff
            double roadDist = double.IsNaN(roadDistance) ? (BandDistance ?? RoadDistance)(x, z) : roadDistance;
            double roadBand = 1500 * (1 - Noise.SmoothStep(600, 3000, roadDist));

            // each region weighs 1 at the border and fades out over its edge width; the nearest weighs 1
            Span<byte> biome = stackalloc byte[Cand];
            Span<double> gap = stackalloc double[Cand];
            w.Add(own, 1);
            for (int k = 0; k < Cand; k++)
            {
                gap[k] = (dist[k] - dist[nearest]) * 0.5;   // about the distance to the border with that region
                biome[k] = (byte)Biome.Count;
                if (k == nearest) { biome[k] = (byte)own; continue; }
                if (gap[k] >= BorderReach) continue;
                Biome b = (Biome)blk.B[k];
                // the border with another biome (a neighbouring region of the same biome is the same land)
                if (b != own && gap[k] < w.BorderDistance) w.BorderDistance = gap[k];
                if (gap[k] >= 2500) continue;
                biome[k] = (byte)b;
                double t = 1 - Noise.SmoothStep(0, Math.Max(Edge(b), roadBand), gap[k]);
                if (t > 0) w.Add(b, t);
            }
            w.Normalize();

            // dry land and woods never meet: a prairie strip covers their border, whichever region is nearest; near the
            // main road the strip ends over a longer stretch, so the land behind it does not rise too steeply for the road
            double prairie = 0, stripEnd = 1800 + 0.45 * roadBand;
            // (only where the 25 cells hold both dry land and woods: no forbidden pair otherwise)
            if (blk.Mixed)
            for (int a = 0; a < Cand; a++)
            {
                if (gap[a] >= stripEnd || biome[a] == (byte)Biome.Count) continue;
                for (int b = a + 1; b < Cand; b++)
                {
                    if (gap[b] >= stripEnd || biome[b] == (byte)Biome.Count || !Forbidden((Biome)biome[a], (Biome)biome[b])) continue;
                    double between = Math.Abs(dist[a] - dist[b]) * 0.5;   // about the distance to their border
                    double p = (1 - Noise.SmoothStep(700, 1800, between)) * (1 - Noise.SmoothStep(1200, stripEnd, Math.Max(gap[a], gap[b])));
                    if (p > prairie) prairie = p;
                }
            }
            if (prairie > 0)
            {
                double p = Math.Min(prairie, 0.95);
                // the strip keeps dry land from woods; mountains are neither and keep their own (foothill) fade, else
                // they rose where a strip ended, over a few hundred m of road (2026-12-09, seed 12345 at -592 km: 14 %)
                double m = w.Of(Biome.Mountains), e = w.Of(Biome.ExtremePeaks);
                w.Scale(1 - p);
                if (m > 0) w.Add(Biome.Mountains, m * p);
                if (e > 0) w.Add(Biome.ExtremePeaks, e * p);
                w.Add(Biome.Prairie, p * (1 - m - e));
                w.Normalize();
            }
            return w;
        }
    }
}
