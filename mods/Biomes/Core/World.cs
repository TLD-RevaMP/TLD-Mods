using System;

namespace Biomes.Core
{
    /// A Biomes world for one seed: biome weights and heights at any point, the same on every machine.
    public sealed class World
    {
        public readonly int Seed;
        public readonly RegionMap Regions;
        public readonly Landforms Forms;
        /// The route-finder for road links over hard land (Router).
        public readonly Router Routes;
        public readonly Water Waters;

        public World(int seed)
        {
            Seed = seed;
            Regions = new RegionMap(seed);
            Forms = new Landforms(seed);
            Routes = new Router(this);
            Waters = new Water(this, seed);
            Forms.ShortRoom = Waters.ShortRoom;
            Forms.WeightsAt = Regions.Weights;
        }

        /// The distance (m) from a point to the main road's line (in the game: the line through the road generator's
        /// own dots, RoadLine; off-game: the straight line x = 0).
        public Func<double, double, double> RoadDistance
        {
            get => Regions.RoadDistance;
            set => Regions.RoadDistance = value;
        }

        /// The landform layer: what the road takes its height from (no canyons cut into it).
        public double Landform(double x, double z) => Landform(x, z, Regions.Weights(x, z));

        public double Landform(double x, double z, BiomeWeights w) => Landform(x, z, w, RoadDistance(x, z));

        /// The landform as it is `roadDist` metres from the road (0: in the road's own corridor).
        public double Landform(double x, double z, BiomeWeights w, double roadDist)
        {
            // in the Extreme Peaks' foothill belt the neighbour's land keeps its own road valley along the peaks' valley
            // too (the way the road is planned there), fading out with the peaks: the route-finder plans over the land
            // with no road in it, and there a neighbour's mountains stood ~1 km high at the dots, so the blend climbed
            // 15-20 % between dots and planned roads cut 40-90 m into it (2026-12-14). How much: by the peaks' share at
            // the valley's centre, not here: links are planned where the peaks reach the road at all (Router.PlanBelow),
            // and a planned road crosses land with none of the peaks in it (a 43 m mesa on seed 424242)
            double other = roadDist;
            if (roadDist > 0)
            {
                double c = Forms.ValleyCentre(z);
                if (!double.IsNaN(c) && Math.Abs(x - c) < BeltFade)
                {
                    double f = Noise.SmoothStep(0.25 * Router.PlanBelow, Router.PlanBelow, BeltShare(z));   // (all of it wherever a link is planned)
                    if (f > 0) other = Math.Min(roadDist, Math.Abs(x - c) + BeltFade * (1 - f));
                }
            }
            double h = 0;
            for (int i = 0; i < w.Count; i++) { var b = w.Get(i); h += w.Weight(i) * Forms.Landform(b, x, z, b == Biome.ExtremePeaks ? roadDist : other); }
            // the peaks' cols, level across the valley (Landforms.ColTerm): by the peaks' share at the valley's centre
            double share = Forms.DotLine != null ? BeltShareHere(z) : 0;
            if (share > 0) h += share * Forms.ColTerm(x, z);
            return h;
        }

        /// How far off the peaks' valley a neighbour's road valley is pushed where the peaks fade out of the blend (m):
        /// past the widest any landform shapes itself to the road, so it fades away and does not end in a step.
        public const double BeltFade = 6000;

        /// The Extreme Peaks' share at their valley's centre, the most of it within BeltReach of z along the valley
        /// (0 where the valley is unknown): a link is planned all the way if the peaks reach it anywhere (Router.Wants),
        /// and a dot just outside the belt stood at a neighbour's 800 m mountainside with no valley, so the road went a
        /// km round it into the peaks' walls (seed 1, -324 km, 2026-12-14). Worked out every 50 m of z and kept (it
        /// depends on z alone), straight between.
        public double BeltShare(double z)
        {
            double q = Math.Floor(z / 50), t = z / 50 - q;
            double a = BeltMax((long)q), b = BeltMax((long)q + 1);
            return a + (b - a) * t;
        }

        public const double BeltReach = 4000;

        /// The Extreme Peaks' share at their valley's centre at z itself (0 where unknown), straight between 50 m steps.
        public double BeltShareHere(double z)
        {
            double q = Math.Floor(z / 50), t = z / 50 - q;
            double a = BeltShareAt((long)q), b = BeltShareAt((long)q + 1);
            if (double.IsNaN(a) || double.IsNaN(b)) return 0;
            return a + (b - a) * t;
        }   // (the game's dots are up to ~3.5 km apart)

        readonly System.Collections.Concurrent.ConcurrentDictionary<long, double> _belt = new System.Collections.Concurrent.ConcurrentDictionary<long, double>(),
            _beltMax = new System.Collections.Concurrent.ConcurrentDictionary<long, double>();

        double BeltMax(long q)
        {
            if (_beltMax.TryGetValue(q, out double v)) return v;
            int k = (int)(BeltReach / 50);
            v = 0; bool known = true;
            for (long i = q - k; i <= q + k; i++) { double s = BeltShareAt(i); if (double.IsNaN(s)) known = false; else v = Math.Max(v, s); }
            if (!known) return v;   // (not kept: the dots may not be known yet)
            if (_beltMax.Count > 200000) _beltMax.Clear();
            _beltMax[q] = v;
            return v;
        }

        double BeltShareAt(long q)
        {
            if (_belt.TryGetValue(q, out double v)) return v;
            double z = q * 50.0, c = Forms.ValleyCentre(z);
            if (double.IsNaN(c)) return double.NaN;   // (not kept: the dots may not be known yet)
            v = Regions.Weights(c, z).Of(Biome.ExtremePeaks);
            if (_belt.Count > 400000) _belt.Clear();
            _belt[q] = v;
            return v;
        }

        /// The ground's height: the land (Land), shaped to the road beside it (an embankment or a cutting, RoadSide).
        public double Height(double x, double z) => Height(x, z, Regions.Weights(x, z));

        public double Height(double x, double z, BiomeWeights w)
        {
            double h = Land(x, z, w);
            if (!ShapeRoadSides) return h;
            double d = RoadDistance(x, z);
            if (d >= RoadFlat + RoadReachMax) return h;
            return RoadSide(x, z, h, d, w);
        }

        /// The land as it is with no road anywhere: what the route-finder plans a road over (Router).
        public double NaturalHeight(double x, double z)
        {
            var w = Regions.Weights(x, z);   // (its border ramps from the dot line: never the road's own way, RegionMap.BandDistance)
            double h = Landform(x, z, w, 1e9);
            double canyon = CanyonStrength(w);
            if (canyon > 0) h -= Forms.CanyonCut(x, z, 1e9) * canyon;
            return h;
        }

        /// The land before the water and the road shape it: the landform minus the canyons where canyon land is (what
        /// Water.Carve carves into).
        public double Uncarved(double x, double z, BiomeWeights w)
        {
            double h = Landform(x, z, w);
            double canyon = CanyonStrength(w);
            if (canyon > 0) h -= Forms.CanyonCut(x, z, RoadDistance(x, z)) * canyon;
            return h;
        }

        /// The land before the road shapes it: the landform minus the canyons where canyon land is.
        public double Land(double x, double z) => Land(x, z, Regions.Weights(x, z));

        public double Land(double x, double z, BiomeWeights w)
        {
            double h = Landform(x, z, w);
            double canyon = CanyonStrength(w);
            double rd = RoadDistance(x, z);
            if (canyon > 0) h -= Forms.CanyonCut(x, z, rd) * canyon;
            return Waters.Carve(x, z, h, w, rd);
        }

        /// The water's surface at x/z (rivers and lakes), NaN where it is dry.
        public double WaterLevel(double x, double z) => Waters.Level(x, z);

        /// The height of the road's surface at its point nearest to x/z (in the game: RoadLine.RoadY, with the road
        /// generator's hold of its dots' heights near each dot; NaN where the path is unknown). Off-game the road is
        /// the line x = 0, with the road layer's height.
        public Func<double, double, double> RoadY;

        public double RoadSurface(double x, double z)
        {
            // the road's own height, less a ford's dip (the game takes it from the road layer, RoadHeight, at its points
            // every 10 m; between them it is straight, so within a few cm of this)
            double r = RoadSurfacePlain(x, z);
            if (double.IsNaN(r) || RoadDistance(x, z) > FordDipReach) return r;
            // the dip as at the road's own nearest point: the road is flat across its width
            double nx = 0, nz = z;
            var f = RoadNearest;
            if (f != null && !f(x, z, out nx, out nz)) return r;
            return r - Waters.FordDipAt(nx, nz);
        }

        public delegate bool NearestFunc(double x, double z, out double nx, out double nz);
        /// The road's point nearest to x/z (in the game: RoadLine.Nearest; off-game the road is the line x = 0).
        public NearestFunc RoadNearest;

        /// How high a river may stand at x/z for all the roads round it (in the game's crossroads: RoadLine.RiverRoom; null or
        /// NaN: by the nearest road, Core.Water.SteppedBase).
        public Func<double, double, double> RiverRoom;

        /// Beyond this distance from the road a ford's dip no longer shapes the ground (RoadSide's blend is small there).
        public const double FordDipReach = 20;


        /// The road's surface without the dips at fords (what decides where a ford is: Water.Fordness).
        public double RoadSurfacePlain(double x, double z)
        {
            var f = RoadY;
            return f != null ? f(x, z) : RoadHeightPlain(0, z);
        }

        /// RoadBlend at the road's point nearest to x/z (in the game: RoadLine.RoadCentreBlend; off-game at x = 0): the
        /// ground beside the road is shaped to it unless the road is bridged there, so a side canyon that runs along
        /// the road is filled at its edge (no drop right off the road) while one under a bridge stays open.
        public Func<double, double, double> RoadCentreBlend;

        public double CentreBlend(double x, double z)
        {
            var f = RoadCentreBlend;
            return f != null ? f(x, z) : RoadBlend(0, z);
        }

        /// The ground beside the road: level with it out to RoadFlat m from its middle, then sloping back to the land
        /// over a distance that grows with the height to make up (RoadSlope m out per m up or down, at least
        /// RoadReachMin, at most RoadReachMax), so a road above the land stands on an embankment and one below it runs
        /// in a cutting. The game blends the ground to its road too, but only over its few align metres: the land could
        /// stand 8 m and more off the road there, a wall or a ledge right at its edge (2026-12-09, the road generator
        /// holds its dots' heights over the first and last 10-25 % of each link). Not where a side canyon drops away
        /// under a bridge (RoadBlend).
        public bool ShapeRoadSides = true;
        /// RoadSlope 8: the bank's steepest point (its smoothstep is 1.5 times its average) ~11 degrees. The game's
        /// terrain shader blends rock in from any slope, full at ~19 degrees (RockTint makes gentle ground stay ground
        /// in Biomes worlds, from ~8): at 3 (bank sides of 14-18 degrees, measured) an 8 m bank over flat land stood out
        /// as two pale rock bands along the road (2026-12-14).
        public const double RoadFlat = 6, RoadSlope = 8, RoadReachMin = 8, RoadReachMax = 150;

        /// In mesa and badlands land the banks are steep (RoughRoadSlope m out per m): the land drops away or stands
        /// over the road right beside it, a hard road through hard land (playtest 2026-12-14: a wide smoothed
        /// band each side made it flat and easy; rock there is the land's own).
        public static double RoughRoadSlope = 3.5;

        double RoadSide(double x, double z, double land, double d, BiomeWeights w)
        {
            double road = RoadSurface(x, z);
            if (double.IsNaN(road)) return land;   // the path is unknown here: the game's own blend only
            double diff = road - land;
            double slope = RoughRoadSlope < RoadSlope ? Noise.Lerp(RoadSlope, RoughRoadSlope, Noise.SmoothStep(0.3, 0.8, w.Of(Biome.Mesas) + w.Of(Biome.Badlands))) : RoadSlope;
            double reach = Math.Min(RoadReachMax, RoadReachMin + slope * Math.Abs(diff));
            if (d >= RoadFlat + reach) return land;
            double k = 1 - Noise.SmoothStep(RoadFlat, RoadFlat + reach, d);
            if (k <= 0) return land;
            double blend = CentreBlend(x, z);
            if (double.IsNaN(blend)) blend = RoadBlend(x, z);
            return land + diff * k * blend;
        }

        /// The canyons fade out over the rim band so they never run into a neighbouring biome's land.
        public static double CanyonStrength(BiomeWeights w) => Noise.SmoothStep(0.5, 0.95, w.Of(Biome.CanyonLand));

        /// Half the length (m) of the stretch of road the road's height is averaged over, and the samples taken.
        /// (450 until 2026-12-14: the road a 900 m average of the land, flat; wanted: it to go up and down with it)
        public static double RoadSpan = 300;

        /// What the road takes its height from: the landform with the main canyons in it (the road goes down into
        /// them) but not the side canyons (it bridges those), averaged along the road (north-south) so short steep
        /// bits of the land don't become steep bits of road.
        public double RoadHeight(double x, double z) => RoadHeightPlain(x, z) - Waters.FordDipAt(x, z);

        /// The road layer without the dips at fords: what the dips are measured from (RoadLine.RoadLayer, so the
        /// road's own height there, RoadY, is the undipped one and RoadSurface takes the dip off it).
        public double RoadHeightPlain(double x, double z)
        {
            if (Crossroads) return (_around ??= new Water.Grid(50, 16, RoadHeightAround)).At(x, z);
            double sum = 0;
            // in the Extreme Peaks the samples follow the valley's winding (the road's corridor there), not the line
            // straight north: that ran up the valley's walls where it wound off, and the road layer at a dot stood up
            // to 410 m over the valley floor; every planned link climbed to it (2026-12-14)
            double c0 = Forms.ValleyCentre(z), share = double.IsNaN(c0) ? 0 : Regions.Weights(x, z).Of(Biome.ExtremePeaks);
            // the land every 50 m RoadSpan either way: the road follows it (up and down with the hills,
            // 2026-12-14). (Blending in a wider average where the short one is steep made steep stretches of its own
            // where the blend changed: 26 % in canyon land.)
            const int N = (int)(2 * WideSpan / 50) + 1;
            Span<double> hs = stackalloc double[N];
            // elsewhere along the dots' line: where it runs off north the samples followed a line straight north beside
            // the road, through the land across it (canyon walls: the road layer fell 24 m in 100 m at 89.3 km, seed
            // 12345, 1.6 km off x = 0, 2026-12-15)
            var dl = Forms.DotLine;
            double l0 = dl != null && FollowDotLine ? dl(z).x : double.NaN;
            for (int i = 0; i < N; i++)
            {
                double zz = z - WideSpan + 50.0 * i;
                double xs = x;
                if (share > 0) { double cz = Forms.ValleyCentre(zz); if (!double.IsNaN(cz)) xs = x + share * (cz - c0); }
                if (!double.IsNaN(l0)) { double lz = dl(zz).x; if (!double.IsNaN(lz)) xs += (1 - share) * (lz - l0); }
                // the land as it is in the road's own corridor (road distance 0): the real road curves off this
                // north-south line, and since its exact path is known the landforms come close to it (dunes, terraces
                // and mesas from tens of metres), so sampling them as they stand would lift the road onto an embankment
                // over its own corridor (2026-12-09, badlands and dunes)
                var w = Regions.Weights(xs, zz);
                double h = Landform(xs, zz, w, 0);
                double canyon = CanyonStrength(w);
                // (Rim: the road stays on the plateau, bridging the main canyons as the side ones)
                if (canyon > 0 && Landforms.CanyonRoad != Landforms.CanyonRoads.Rim)
                {
                    Forms.CanyonCuts(xs, zz, 0, out double main, out _);
                    h -= main * canyon;
                }
                hs[i] = h;
            }
            double wide = 0, narrow = 0, behind = 0, ahead = 0; int nn = 0, nb = 0, na = 0, half = N / 2;
            for (int i = 0; i < N; i++)
            {
                wide += hs[i];
                double off = 50.0 * i - WideSpan;
                if (Math.Abs(off) <= RoadSpan + 1e-6)
                {
                    narrow += hs[i]; nn++;
                    if (off < 0) { behind += hs[i]; nb++; } else if (off > 0) { ahead += hs[i]; na++; }
                }
            }
            wide /= N; narrow /= nn;
            // mountains and canyon land keep the old 900 m average (their passes and the canyons' main cuts made it
            // 12.3 % over 100 m at 600 m), blended by their share here: it changes over kilometres, so the blend makes
            // no steep bit of its own
            var bw = Regions.Weights(x, z);
            double rough = Noise.Clamp01(4 * (bw.Of(Biome.Mountains) + bw.Of(Biome.CanyonLand)));   // (all of it from a share of a quarter: the climb into a range at its border was 13.9 %)
            double spread = rough;
            // (the road's character, Landforms.Dynamic: a flat stretch takes the wide average too, so it is flat)
            // (not by mountains or peaks: there the dots' heights from the wide average made the planned links between
            // them cut 20-24 m into the foothills)
            if (Landforms.Dynamic != Landforms.DynamicRoads.Off)
                spread = Math.Max(spread, (1 - Noise.SmoothStep(0.1, 0.35, Forms.CharacterValue(x, z))) * (1 - Noise.SmoothStep(0, 0.05, bw.Of(Biome.Mountains) + bw.Of(Biome.ExtremePeaks))));
            double road = Noise.Lerp(narrow, wide, spread);
            // the short hills (Landforms.ShortRelief) are gone in a 600 m average: the road takes RoadShortFollow of them
            // back, over them rather than through them in cuttings (playtest 2026-12-14: roads too flat, a trench)
            // (a pointwise layer has no grade limit: shorter or higher hills are followed less, as steep as 16 m every 800 m
            // at most; the planned links (Router.PlanForests) go over them in full under the grade limit)
            if (Landforms.Dynamic != Landforms.DynamicRoads.Off)
            {
                if (RoadShortFollow > 0) road += RoadShortFollow * (1 - rough) * Landforms.ShortShare(bw) * Forms.ShortFollow(x, z, ShortFollowSteepness);
            }
            else if (Landforms.ShortRelief > 0 && RoadShortFollow > 0)   // (as before, to the bit: the worlds made with one style)
                road += RoadShortFollow * Math.Min(1, ShortFollowSteepness * Landforms.ShortWave / Landforms.ShortRelief) * (1 - rough) * Landforms.ShortShare(bw) * Forms.ShortHills(x, z);
            return road;
        }

        public static double RoadShortFollow = 0.85, ShortFollowSteepness = 16.0 / 800;
        /// The road layer's samples along the dots' line (RoadHeightPlain); off: straight north as before. Tried on
        /// 2026-12-15 (game, seed 12345): canyon land's worst 100 m 23.9 -> 17.9 % but 4.25 -> 4.63 % of it over 10 % (the
        /// road's own path wanders ~0.7 km off the dots' line across the canyons' edges), forest 8.4 -> 10 % (the dots'
        /// heights moved): left off.
        public static bool FollowDotLine = false;

        /// The widest stretch (either way, m) the road's height is averaged over, on steep land.
        public const double WideSpan = 450;

        /// Crossroads worlds (side roads run every way): roads take their height from the land in their corridor
        /// averaged over a disc of RoadSpan (the centre and two rings, 17 samples), not along the north-south line.
        /// Room for the places where roads meet (crossroads worlds made since 2026-12-23); null: none is made.
        public Junctions Junctions { get => _junctions; set { _junctions = value; Forms.Junctions = value; } }
        Junctions _junctions;
        public bool Crossroads { get => _crossroads; set { _crossroads = value; Forms.Crossroads = value; } }
        bool _crossroads;
        /// Cached on a 50 m grid (the game asks for a road height at every point of every road it lays: worked out
        /// each time, the roads near the player took two minutes to be placed, 2026-12-09); the average is smooth, so
        /// reading it bilinear from the grid changes it by centimetres.
        Water.Grid _around;

        double RoadHeightAround(double x, double z)
        {
            // from the corridor's height cached on a 100 m grid: each corridor height is worked out once per cell, not
            // 17 times per road height (2026-12-09: the game's building placement asked ~2000 road heights a second
            // in a crossroads world at 0.33 ms each, 1-2 fps)
            var g = _corridor ??= new Water.Grid(100, 16, CorridorHeight);
            double sum = g.At(x, z); int n = 1;
            for (int k = 0; k < 8; k++)
            {
                double a = k * Math.PI / 4, a2 = a + Math.PI / 8;
                sum += g.At(x + WideSpan * 0.5 * Math.Cos(a), z + WideSpan * 0.5 * Math.Sin(a));
                sum += g.At(x + WideSpan * Math.Cos(a2), z + WideSpan * Math.Sin(a2));
                n += 2;
            }
            return sum / n;
        }

        Water.Grid _corridor;

        /// The land as the game makes it right under a road passing here (the road layer's samples, RoadHeightPlain):
        /// where the planned road's height comes from (Router.Profile). Most landforms shape themselves to the road
        /// (mountains open a pass, mesas and badlands flatten): a road planned through the peaks' foothill belt over a
        /// mesa's edge rose 16 m over the ground the game then made there (2026-12-14). The peaks themselves don't.
        public double CorridorHeight(double x, double z)
        {
            var w = Regions.Weights(x, z);
            double h = Landform(x, z, w, 0);
            double canyon = CanyonStrength(w);
            if (canyon > 0 && Landforms.CanyonRoad != Landforms.CanyonRoads.Rim) { Forms.CanyonCuts(x, z, 0, out double main, out _); h -= main * canyon; }
            return h;
        }

        /// The direction of the road nearest to x/z (east, north; a unit vector): in the game RoadLine.Direction,
        /// off-game the line x = 0 (north).
        public delegate void DirectionFunc(double x, double z, out double dx, out double dz);
        public DirectionFunc RoadDirection;

        public void RoadDir(double x, double z, out double dx, out double dz)
        {
            var f = RoadDirection;
            if (f != null) f(x, z, out dx, out dz); else { dx = 0; dz = 1; }
        }

        /// How strongly the ground is pulled to the road's height here, 0..1: not where a side canyon drops away
        /// under the road (a bridge spans it), fully everywhere else.
        public double RoadBlend(double x, double z)
        {
            var w = Regions.Weights(x, z);
            // a river under the road: the road bridges it (its height ignores the river), the ground stays carved
            double river = 1 - Noise.SmoothStep(0.3, 0.7, Waters.RiverUnder(x, z, w));
            double canyon = CanyonStrength(w);
            if (canyon <= 0) return river;
            Forms.CanyonCuts(x, z, RoadDistance(x, z), out double main, out double side);
            // how far the canyon goes below the road's own line: a side canyon's (the road went down into the main ones),
            // in Rim either (the road stays on the plateau)
            double gap = (Landforms.CanyonRoad == Landforms.CanyonRoads.Rim ? Math.Max(main, side) : side - main) * canyon;
            // only where the ground really drops away under the road: on a side canyon's wall the ground can still
            // stand above the road (averaged along it, the road may be climbing out of a main canyon there), and the
            // terrain must then be cut down to the road, not left standing across it
            if (gap > 2) gap = Math.Min(gap, RoadHeight(x, z) - Land(x, z, w));
            return Math.Min(river, 1 - Noise.SmoothStep(2, 8, gap));
        }

        /// Is there a bridge on the road at this point (the ground under it is more than `drop` m below it)?
        public bool Bridge(double x, double z, double drop = 8) =>
            (RoadHeight(x, z) - Land(x, z) > drop || Waters.RiverUnder(x, z, Regions.Weights(x, z)) > 0.5) && RoadBlend(x, z) < 0.5;
    }
}
