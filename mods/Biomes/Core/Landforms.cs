using System;

namespace Biomes.Core
{
    /// Each biome's own height function (m), in two layers: the landform (the big smooth shape the road takes its
    /// height from) and the cuts (canyons carved below it). All numbers here are first guesses for the milestone 0
    /// pictures, to be tuned against the game's own heights.
    public sealed class Landforms
    {
        readonly uint _s;
        public Func<double, double, double> GameHills;
        /// The main road's general line: at a z, the x of the line through the road generator's own dots, and how far
        /// (in z) the nearest dot is (World sets it; off-game the line x = 0, no dots). The Extreme Peaks' valley follows
        /// it, so the dots lie on its floor and the route-finder finds a way along it.
        public Func<double, (double x, double gap)> DotLine;
        /// The z of the dots either side of z (in the game: RoadLine.DotLink); null or NaN where not known.
        public Func<double, (double z0, double z1)> DotLink;
        /// A crossroads world: roads run every way, so the Extreme Peaks keep a valley around every road (roadDist), not
        /// one along the main road's line, and no cols (its roads are not planned).
        public bool Crossroads;   // the game's own height (today's hills); off-game an approximation

        public Landforms(int seed)
        {
            _s = Noise.Hash((uint)seed, 200);
            // the wind that lines up the dunes: one of 16 directions per world
            uint h = Noise.Hash(_s, 1);
            int k = (int)(h & 15);
            double[] c = { 1, 0.92388, 0.70711, 0.38268, 0, -0.38268, -0.70711, -0.92388, -1, -0.92388, -0.70711, -0.38268, 0, 0.38268, 0.70711, 0.92388 };
            _windX = c[k]; _windZ = c[(k + 4) & 15];
        }

        readonly double _windX, _windZ;
        uint S(uint i) => Noise.Hash(_s, i);

        /// The landform of one biome at a point. `roadDist` is the distance to the main road's line (m).
        public double Landform(Biome b, double x, double z, double roadDist)
        {
            switch (b)
            {
                case Biome.Hills: return GameHills != null ? GameHills(x, z) : 45 * Noise.Fbm(x, z, 2200, 5, S(10));
                case Biome.Prairie: return 4 + 9 * Noise.Fbm(x, z, 3500, 3, S(11)) + 2 * Noise.Fbm(x, z, 500, 2, S(12)) + Relief(x, z, PrairieRelief);
                case Biome.Forest: return 12 + 32 * Noise.Fbm(x, z, 1400, 5, S(13)) + Relief(x, z, ForestRelief);
                case Biome.Taiga: return 20 + 22 * Noise.Fbm(x, z, 1800, 4, S(14)) + Relief(x, z, TaigaRelief);
                case Biome.WinterForest: return 15 + 28 * Noise.Fbm(x, z, 1500, 5, S(17)) + Relief(x, z, ForestRelief);
                case Biome.SaltFlat: return -14 + 0.3 * Noise.Fbm(x, z, 900, 2, S(15));
                case Biome.Dunes: return Dunes(x, z, roadDist);
                case Biome.Mesas: return Mesas(x, z, roadDist);
                case Biome.CanyonLand: return 90 + 12 * Noise.Fbm(x, z, 2500, 4, S(16)) + Relief(x, z, CanyonRelief);
                case Biome.Mountains: return Mountains(x, z, roadDist);
                case Biome.Badlands: return Badlands(x, z, roadDist);
                case Biome.Swamp: return Swamp(x, z, roadDist);
                case Biome.ExtremePeaks: return ExtremePeaks(x, z, roadDist);
                default: return 0;
            }
        }

        /// Rolling relief (playtest 2026-12-14: "it's not Denmark"; hundreds of km of flat road and land, driving
        /// only curves, no ups and downs; think Norway, the road makes you feel the land): hills and saddles a few km
        /// across, amp m from the lowest to the highest at most (about half that usually), on top of each green biome's own
        /// small rolls. A balance: the vanilla game is hilly everywhere, which tires; salt flats and swamps stay flat.
        public static double ReliefScale = 1, ForestRelief = 90, TaigaRelief = 110, PrairieRelief = 35, CanyonRelief = 25;

        double Relief(double x, double z, double amp)
        {
            if (ReliefScale <= 0 || amp <= 0) return 0;
            double hills = Noise.Fbm(x, z, 3200, 3, S(90));
            double crests = Noise.Ridged(x + 1777, z - 913, 2600, 2, S(91)) - 0.45;
            // and shorter rolls on them: a rise and a dip every few hundred metres of road
            double rolls = Noise.Fbm(x - 3331, z + 2207, 1300, 2, S(92));
            // (mostly hills on the land, not hollows under it: a forest pushed down to -3 m beside a mountain pass at
            // 150-170 m made the climb into the range 12.8 % over 100 m)
            double shortHills = ShortRelief > 0 || Dynamic != DynamicRoads.Off ? (amp / ForestRelief) * ShortHills(x, z) : 0;
            double scale = 1;
            if (Dynamic != DynamicRoads.Off) Character(x, z, out _, out _, out scale);
            return amp * ReliefScale * scale * (0.7 * hills + 0.5 * crests + 0.4 * rolls + 0.2) + shortHills;
        }

        /// Short hills on top (m at forest relief, scaled with each biome's relief; wavelength ShortWave m): the rises and
        /// dips a road goes over every few hundred metres (playtest 2026-12-14, the screenshot he liked; chosen
        /// 2026-12-15 with the planned forest roads, Router.PlanForests). 0: none.
        public static double ShortRelief = 28, ShortWave = 350;
        /// (with ShortRoomAt: none by rivers, creeks and the road's dots; the road layer takes the same)
        public double ShortHills(double x, double z)
        {
            if (Dynamic != DynamicRoads.Off) { Character(x, z, out double c, out double h, out _); return (c * CrestLayer(x, z) + h * HillLayer(x, z)) * ShortRoomAt(x, z); }
            return ShortRelief > 0 ? ShortRelief * Noise.Fbm(x + 811, z - 1913, ShortWave, 2, S(96)) * ShortRoomAt(x, z) : 0;
        }

        /// The road's character changing along the world (2026-12-19: a style chosen once "doesn't switch up and
        /// change that much"): flat stretches, rolling hills, short crests and hilly climbs, each place its own mix.
        /// Off: one style everywhere (RoadStyle's Crests, Rolling, Hilly or Flat, as worlds made before kept).
        ///  - ByBiome: each biome its own character (forest crests, prairie rolling, taiga hilly ...), a slow wander
        ///    of +-0.2 on it, so two forests far apart differ; changes over a biome border's kilometres.
        ///  - ByNoise: a slow noise over the land (about 9 km across) picks the character, whatever the biome.
        public enum DynamicRoads { Off, ByBiome, ByNoise }
        public static DynamicRoads Dynamic = DynamicRoads.Off;
        /// The player's lean: -1 (much flatter) .. +1 (much hillier); 0 the mix as it is.
        public static double DynamicBias = 0;
        /// ByNoise: the noise's wavelength (m); ByBiome: how far (0..1) and how slowly (m) a place wanders off its biome's character.
        public static double NoiseWave = 18000, Wander = 0.35, WanderWave = 15000;
        /// The two short layers' wavelengths (m): crests (as Crests) and longer hills (as Rolling/Hilly).
        public const double CrestWave = 350, HillWave = 750;
        public double CrestLayer(double x, double z) => Noise.Fbm(x + 811, z - 1913, CrestWave, 2, S(96));
        public double HillLayer(double x, double z) => Noise.Fbm(x - 2917, z + 4111, HillWave, 2, S(99));
        /// The biomes' weights at a point (the world sets it: for ByBiome).
        public Func<double, double, BiomeWeights> WeightsAt;

        /// The road's character at x/z, 0 flat .. 1/3 rolling .. 2/3 crests .. 1 hilly, and from it the two short layers'
        /// heights (m, at forest relief) and the rolling relief's scale.
        public void Character(double x, double z, out double crests, out double hills, out double relief)
        {
            if (_chOwner == this && _chx == x && _chz == z) { crests = _chC; hills = _chH; relief = _chR; return; }
            double c = CharacterValue(x, z);
            // piecewise between the four characters: (crests m, hills m, relief scale)
            double t = c * 3; int k = Math.Min(2, (int)t); double f = t - k;
            crests = Noise.Lerp(CharC[k], CharC[k + 1], f); hills = Noise.Lerp(CharH[k], CharH[k + 1], f); relief = Noise.Lerp(CharR[k], CharR[k + 1], f);
            _chOwner = this; _chx = x; _chz = z; _chC = crests; _chH = hills; _chR = relief;
        }
        /// The character alone: 0 flat .. 1/3 rolling .. 2/3 crests .. 1 hilly.
        public double CharacterValue(double x, double z)
        {
            double c;
            if (Dynamic == DynamicRoads.ByNoise) c = Noise.SmoothStep(0.2, 0.8, Noise.To01(Noise.Fbm(x + 6061, z - 1717, NoiseWave, 2, S(97))));
            else
            {
                var w = WeightsAt != null ? WeightsAt(x, z) : default;
                double sum = 0, wsum = 0;
                for (int i = 0; i < w.Count; i++) { double wi = w.Weight(i); sum += wi * BiomeCharacter(w.Get(i)); wsum += wi; }
                c = (wsum > 0 ? sum / wsum : 0.66) + Wander * Noise.Fbm(x - 9341, z + 3307, WanderWave, 2, S(97));
            }
            c = Noise.Clamp01(c + 0.35 * DynamicBias);
            // never hilly in the mountains' and peaks' foothill belt (planned roads there cut 20-24 m into the hills) nor
            // past crests where every road climbs them (crossroads worlds: 12 % over 100 m)
            var fw = WeightsAt != null ? WeightsAt(x, z) : default;
            double foot = Noise.SmoothStep(0, 0.05, fw.Of(Biome.Mountains) + fw.Of(Biome.ExtremePeaks));
            return Math.Min(c, Noise.Lerp(Crossroads && LinkDistance == null ? 0.66 : 1, 0.5, foot));
        }

        // flat, rolling, crests, hilly
        public static double[] CharC = { 0, 6, 28, 14 }, CharH = { 0, 30, 0, 50 }, CharR = { 0.25, 0.75, 1, 1.3 };
        [ThreadStatic] static Landforms _chOwner;
        [ThreadStatic] static double _chx, _chz, _chC, _chH, _chR;

        /// Each biome's own character (ByBiome): 0 flat .. 1 hilly.
        public static double BiomeCharacter(Biome b) => b switch
        {
            Biome.Forest => 0.66, Biome.WinterForest => 0.55, Biome.Taiga => 0.95, Biome.Prairie => 0.3, Biome.CanyonLand => 0.45, Biome.Hills => 0.5,
            _ => 0.5,
        };

        /// The short hills the road layer takes back (World.RoadHeightPlain), per layer as RoadShortFollow's steepness
        /// limit allows (a shorter or higher hill is followed less). `k`: the steepness (m per m of wavelength).
        public double ShortFollow(double x, double z, double k)
        {
            if (Dynamic == DynamicRoads.Off)
                return ShortRelief > 0 ? Math.Min(1, k * ShortWave / ShortRelief) * ShortHills(x, z) : 0;
            Character(x, z, out double c, out double h, out _);
            double room = ShortRoomAt(x, z);
            if (room <= 0) return 0;
            double v = 0;
            if (c > 0) v += Math.Min(1, k * CrestWave / c) * c * CrestLayer(x, z);
            if (h > 0) v += Math.Min(1, k * HillWave / h) * h * HillLayer(x, z);
            return v * room;
        }

        /// How much of the short hills there is here, 0..1 (the world sets it: Water.ShortRoom, none by rivers and creeks,
        /// whose level is taken from the land around: over the hills their water tilted 4.2 % and stood over the dips).
        public Func<double, double, double> ShortRoom;
        [ThreadStatic] static Landforms _srOwner;
        [ThreadStatic] static double _srx, _srz, _srv;

        /// (each biome of a blend asks for the same point: worked out once)
        double ShortRoomAt(double x, double z)
        {
            if (_srOwner == this && _srx == x && _srz == z) return _srv;
            var f = ShortRoom;
            double v = f != null ? f(x, z) : 1;
            // (none by the road's dots either, where its links start and end at a fixed height: a short hill beside a
            // dot made a planned road cut 17 m into it, seed 1 at 348 km; as the peaks' moraines)
            if (DotDistance != null) v *= Noise.SmoothStep(120, 400, DotDistance(x, z));
            else if (DotLine != null) { var (_, gap) = DotLine(z); v *= Noise.SmoothStep(120, 400, gap); }
            _srv = v; _srOwner = this; _srx = x; _srz = z;
            return _srv;
        }
        /// How much of the short hills a biome mix has (1: forest's).
        public static double ShortShare(BiomeWeights w) => ReliefScale <= 0 ? 0 :
            (ForestRelief * (w.Of(Biome.Forest) + w.Of(Biome.WinterForest)) + TaigaRelief * w.Of(Biome.Taiga) + PrairieRelief * w.Of(Biome.Prairie) + CanyonRelief * w.Of(Biome.CanyonLand)) / ForestRelief;

        /// New worlds' dunes (SandSea; set with the river style Long, so worlds made before keep their land). The first ones
        /// (playtest 2026-12-24) were 210 m apart, dead straight and even, and stopped where the detailed land ends: beyond
        /// ~0.4 km the game has a height every 122 m, too few to hold them.
        public static bool WideDunes;

        /// A sand sea: great dunes 500-720 m apart, 15-50 m high, their steep side 25-35 degrees, wide enough for the distant land's points; two sets
        /// at an angle, the higher one showing, so crests wind, split and join; their height comes and goes along them; small dunes on top.
        double SandSea(double x, double z, double roadDist)
        {
            double u = x * _windX + z * _windZ, v = -x * _windZ + z * _windX;
            double bend = Noise.Fbm(x, z, 1700, 3, S(21));
            double high = Noise.To01(Noise.Fbm(x, z, 2100, 2, S(22)));
            double a = (14 + 36 * high) * Dune((u + 300 * bend) / 500);
            double b = (16 + 34 * (1 - high)) * Dune((u * 0.88 + v * 0.47 - 240 * bend + 311) / 720);
            double d = a - b, big = 0.5 * (a + b + Math.Sqrt(d * d + 16));     // the higher one, rounded where they meet
            double small = 3.2 * Noise.SmoothStep(-0.35, 0.45, Noise.Fbm(x, z, 520, 2, S(24))) * Dune((u + 0.25 * v + 300 * bend) / 84);
            double by = Noise.SmoothStep(40, 300, roadDist);   // lower beside a road
            return 4 + 8 * Noise.Fbm(x, z, 4000, 3, S(23)) + (0.25 + 0.75 * by) * big + (0.1 + 0.9 * by) * small;
        }

        /// One dune, 0..1, along the wind: a long rise to a sharp crest, a short steep fall that eases out at its foot.
        static double Dune(double p)
        {
            p -= Math.Floor(p);
            if (p < 0.82) { double t = p / 0.82; return t * t * (1.7 - 0.7 * t); }
            double q = (1 - p) / 0.18; return q * Math.Sqrt(Math.Sqrt(q));
        }

        /// The first dunes: long ridges across one wind direction: gentle windward slope, steep lee side; lower near the road.
        double Dunes(double x, double z, double roadDist)
        {
            if (WideDunes) return SandSea(x, z, roadDist);
            double u = x * _windX + z * _windZ;             // along the wind
            double v = -x * _windZ + z * _windX;            // along the ridges
            // a fixed spacing (a spacing that varied would multiply the absolute position and curl the ridges into
            // rings far from the start); the ridges wander through the warp instead
            const double wave = 210;
            double p = (u + 90 * Noise.Fbm(v * 0.4, u, 1400, 3, S(21))) / wave;
            p -= Math.Floor(p);
            double ridge = p < 0.78 ? p / 0.78 : (1 - p) / 0.22;
            ridge = ridge * ridge * (3 - 2 * ridge);
            double amp = 18 * Noise.To01(Noise.Fbm(x, z, 5000, 2, S(22))) + 10;   // 10-28 m dunes
            amp *= 0.25 + 0.75 * Noise.SmoothStep(60, 300, roadDist);     // lower right beside the road (its exact path, RoadLine)
            return 6 + 8 * Noise.Fbm(x, z, 4000, 3, S(23)) + amp * ridge;
        }

        /// Flat desert floor with flat-topped mesas and buttes; none on the road's corridor. Their sides are rock
        /// layers like the canyon walls (2026-12-09: the smooth ramps up to flat tops looked like "sloped steps",
        /// primitive): a caprock cliff at the rim, cliff bands and scree below it, a concave scree apron at the foot;
        /// the rim ragged (spurs, alcoves, ravines cut back into the mesa) and the cliffs rocky.
        double Mesas(double x, double z, double roadDist)
        {
            double floor = 2 + 4 * Noise.Fbm(x, z, 2500, 3, S(30)) + Relief(x, z, MesaFloorRelief);
            double m = Noise.Fbm(x + 400 * Noise.Fbm(x, z, 900, 2, S(31)), z, 2400, 4, S(32)) + 0.06;
            m -= 1.2 * (1 - Noise.SmoothStep(MesaClear, MesaClear + MesaClearRamp, roadDist));        // no mesa within MesaClear of the road (its exact path, RoadLine): the road runs under their walls
            // the rim's line: pushed in and out, ravines cut back into it
            m += 0.018 * Noise.Fbm(x, z, 160, 2, S(34)) - 0.03 * Noise.SmoothStep(0.55, 0.95, Noise.Ridged(x + 77, z - 151, 200, 2, S(35)));
            double top = 55 + 40 * Noise.To01(Noise.Fbm(x, z, 6000, 2, S(33)));
            double lower = MesaSide(m, 0.155, 0.215, x, z, out double c1);
            double upper = MesaSide(m, 0.345, 0.39, x + 1301, z - 707, out double c2);
            double h = floor + lower * top + upper * 0.6 * top;
            // rock on the cliff bands, a finer grit on the whole side
            double side = Math.Min(1, 4 * lower * (1 - lower) + 4 * upper * (1 - upper));
            h += ((Noise.Ridged(x, z, 28, 3, S(36)) - 0.4) * 0.08 * Math.Max(c1, c2) + 0.015 * Noise.Fbm(x, z, 16, 2, S(37))) * top * side;
            // ravines down the scree below the cliffs (not into the cliff bands, which keep their edge)
            double rav = Noise.Ridged(x + 431, z - 263, 75, 3, S(38));
            h -= 0.07 * top * rav * rav * side * (1 - Math.Max(c1, c2));
            return h;
        }

        /// How far up a mesa's side the land is at mesa-ness m (0 below the foot of its scree apron at m0, 1 on the
        /// top past the rim at m1), as rock layers (Strata, the canyon walls' layers); `cliff`: how much of a cliff band.
        double MesaSide(double m, double m0, double m1, double x, double z, out double cliff)
        {
            cliff = 0;
            if (m <= m0) return 0;
            if (m >= m1) return 1;
            double u = (m - m0) / (m1 - m0);
            return 1 - Strata(0.25 + 0.75 * u, x, z, out cliff);
        }

        /// The valley floor's own relief (playtest 2026-12-14: a flat floor and a road dead straight for
        /// kilometres, "insane boring"; a mountain road climbs, descends, follows the land): moraine mounds and hollows
        /// ~0.7-1.1 km across, tens of metres high, and gentle rises along the valley. The route-finder winds round
        /// the mounds and the road goes up and down over the rest.
        public static double FloorReliefScale = 1, MoraineHeight = 24, MoundHeight = 22, AlongHeight = 30;

        public double FloorRelief(double x, double z)
        {
            if (FloorReliefScale <= 0) return 0;
            double mounds = Noise.Fbm(x, z, 700, 3, S(93));
            // moraine ridges lying across the valley (stretched across it, x), broken by gaps: the road winds through
            // the gaps rather than climb them (its planner prices a metre climbed like 6 m of road)
            double ridges = Math.Max(0, Noise.Ridged(0.3 * x - 2711, z + 1301, 520, 2, S(94)) - 0.4) / 0.6;
            double gaps = Noise.SmoothStep(-0.15, 0.2, Noise.Fbm(x + 917, z - 433, 450, 2, S(97)));
            // (none by the road's dots, where its links start and end at a fixed height: a dot on a ridge was an 18 m
            // cutting)
            if (DotDistance != null) gaps *= Noise.SmoothStep(120, 400, DotDistance(x, z));
            else if (DotLine != null) { var (_, gap) = DotLine(z); gaps *= Noise.SmoothStep(120, 400, gap); }
            double along = Noise.Fbm(5555.5, z, 2400, 2, S(95));   // rises and dips along the valley, the same across it
            return FloorReliefScale * (MoundHeight * mounds + MoraineHeight * ridges * gaps + AlongHeight * along);
        }

        /// The valleys' floor in the Extreme Peaks (m): low, rising and falling a little over tens of km.
        public double PeaksFloor(double x, double z) => 120 + 70 * Noise.Fbm(x, z, 16000, 2, S(60));   // near its neighbours' heights: a 260 m floor met canyon land's 150 m rim at 15 %

        /// The Extreme Peaks (2026-12-13: "Switzerland... insane peaks... mountain ranges with passes"): long
        /// ranges of sharp peaks, 2.5 to 3.6 km high, between wide green valleys at 80-190 m. A range runs one way for
        /// tens of km (its line turns slowly across the land), its crest broken by cols every 10-20 km (the passes);
        /// crags and aretes on the high slopes. Until Biomes plans the road's way through them (RoadRoute), the main road
        /// keeps to a valley floor carved along its line, the ranges rising from about 0.6 km off it.
        double ExtremePeaks(double x, double z, double roadDist)
        {
            double floor = PeaksFloor(x, z) + FloorRelief(x, z);
            double rise = PeaksRise(x, z);
            // the road's valley: a U-shaped trough, a flat floor ~0.35 km either side of the road and steep sides beyond;
            // the land is the lower of the mountains and the trough, so the mountains keep their own spurs, gullies and
            // side valleys down to the floor and are only cut where they stood in the valley (scaling the mountains
            // down toward the road made every wall facing it one smooth ramp, a cone from the road: 2026-12-14)
            // its edge weaves in and out along the valley: side valleys opening off it, spurs reaching toward the road
            // (the floor never narrower than ~200 m)
            double weave = 520 * Noise.Fbm(x, z, 1600, 3, S(74));
            bool line = Router.On && !Crossroads;
            double dotGap = 1e9;
            // (a planned crossroads world: a valley along every road's straight line, as wide as the planner needs)
            bool net = LinkDistance != null;
            double vd = line ? ValleyDistance(x, z, out dotGap) : net ? LinkDistance(x, z) : roadDist;
            // the floor ~0.45-0.7 km either side (a valley, not a slot: 2026-12-14), the walls rising over ~2.4 km
            double half = line ? ValleyHalf(z) : net ? 550 : 350;
            double t = Noise.Clamp01((vd - half - Math.Max(-150, weave)) / (line ? 2400 : net ? 2000 : 1700));
            double trough = TroughHeight * t * t * (3 - 2 * t) * (0.55 + 0.45 * t);
            // where it cuts a mountain its wall is the face you see: ribs and gullies on it, not a smooth plane (a flat-faced
            // block on the valley side, 2026-12-14)
            if (t > 0) trough += Noise.SmoothStep(0, 0.25, t) * (240 * (Noise.Ridged(x, z, 520, 3, S(75)) - 0.45) + 70 * Noise.Fbm(x, z, 180, 2, S(76)));
            double h = floor + SoftMin(rise, trough, 120);
            // now and then a col across the valley: the one place the road climbs (rare by design). In the game it is
            // added to the whole blend, not here (World.Landform, ColTerm); off the game it stays the peaks' own.
            if (line && dotGap >= 1e8) h += ColAt(x, z, t, dotGap);
            return h;
        }

        /// The col across the valley at x, z (m over the floor), as the game has it (0 off the game). It is level across
        /// the valley's floor: World.Landform adds it to the whole blend by the peaks' share at the valley's centre. As
        /// part of the peaks' own land, weighted by their share at each point, it tilted across the floor where the
        /// peaks' edge ran along the valley (0.95 to 0.58 across it): one side ~56 m higher than the other, and the
        /// serpentine's legs climbed 10 % (2026-12-14).
        public double ColTerm(double x, double z)
        {
            if (!Router.On || Crossroads || DotLine == null) return 0;
            double vd = ValleyDistance(x, z, out double dotGap);
            if (dotGap >= 1e8) return 0;
            double weave = 520 * Noise.Fbm(x, z, 1600, 3, S(74));
            double t = Noise.Clamp01((vd - ValleyHalf(z) - Math.Max(-150, weave)) / 2400);
            return ColAt(x, z, t, dotGap);
        }

        /// (the col's height at x, z: t is how far up the valley's wall, 0 on its floor)
        double ColAt(double x, double z, double t, double dotGap)
        {
            // a saddle: its front edge curves across the valley's walls, and it rises over the walls too, fading out
            // slowly, so no shelf with cliffs where it met them (depending on z alone it stood across the valley like a
            // dam, 2026-12-14). In the game the front runs straight across the flat floor and curves only up the walls:
            // curving across the floor too, a serpentine's legs from one side to the other climbed 10 %.
            bool game = dotGap < 1e8;
            double zw = z + 1800 * Noise.Fbm(x, z, 9000, 2, S(81)) * (game ? Noise.SmoothStep(0, 0.4, t) : 1);
            double col = game ? ColSloped(zw, 0) : ValleyCol(zw);
            // no higher than the road can climb from the nearer dot (dots lie on the valley floor, ~3 km apart):
            // ColGrade of the way there. A 420 m col between dots 3 km apart could not be climbed at 8 % and down
            // again: the road ran through it in a cut ~40 m deep (2026-12-14).
            if (col > 0) col = Math.Max(0, SoftMin(col, ColGrade * dotGap, 40));
            // A steep col (now and then, StepPresence) is a valley step instead: a flat floor HeadwallFlat m from each
            // dot, a face at HeadwallGrade up to a flat upper floor HeadwallTop m higher, and down again the same way.
            // The road climbs each face in a serpentine of stacked hairpins (Router.Serpentine). 12-14: hairpins
            // rare, never on flat ground, legs across the slope; the stacked look (a 30 % step) over a zigzag up a 14 %
            // tent. Shaped by its own noise on the far side, a col's other face stayed a gentle zigzag.
            if (game)
            {
                double p = StepPresence(z);
                if (p > 0)
                {
                    double wall = SoftMin(HeadwallGrade * Math.Max(0, dotGap - HeadwallFlat), HeadwallTop, 30);
                    col = Noise.Lerp(col, Math.Max(0, wall), p);
                }
            }
            // (its bumps a quarter as big on the flat floor in the game: ±30 m of them on a high col broke a serpentine's
            // legs, the land along one rising and falling across it, 2026-12-14)
            double bumps = col / 420 * 45 * Noise.Fbm(x, z, 900, 2, S(82)) * (game ? 0.25 + 0.75 * Noise.SmoothStep(0, 0.3, t) : 1);
            return col > 0 ? col * (1 - Noise.SmoothStep(0.15, 1.1, t)) + bumps : 0;
        }

        /// The Extreme Peaks' valley: winding ~0.6 km (at most ~1.3 km) either side of the road's general line between the dots
        /// (at a dot it is on the line, so every dot lies on the valley's floor).
        public double ValleyDistance(double x, double z) => ValleyDistance(x, z, out _);

        /// The valley's centre line at z (the dot line and its meander), or NaN where the peaks have no such valley
        /// (off the game, crossroads worlds, routing off).
        public double ValleyCentre(double z)
        {
            if (DotLine == null || !Router.On || Crossroads) return double.NaN;
            var (lx, gap) = DotLine(z);
            if (double.IsNaN(lx)) return double.NaN;
            return lx + Meander(z, gap);
        }

        /// How far inside the Extreme Peaks' valley floor x/z is (m from where its walls start; negative on them), as
        /// ExtremePeaks shapes it; NaN where the valley is not known (off the game's dot line, crossroads worlds).
        public double FloorInside(double x, double z)
        {
            if (DotLine == null || !Router.On || Crossroads) return double.NaN;
            double vd = ValleyDistance(x, z, out _);
            double weave = 520 * Noise.Fbm(x, z, 1600, 3, S(74));
            return ValleyHalf(z) + Math.Max(-150, weave) - vd;
        }

        /// `dotGap`: how far in z the nearest dot is (1e9 off the game: no dots known).
        public double ValleyDistance(double x, double z, out double dotGap)
        {
            var (lx, gap) = DotLine != null ? DotLine(z) : (0.0, 0.0);   // off-game: the line x = 0, unwinding (its road is straight, not planned)
            dotGap = DotLine != null ? gap : 1e9;
            if (double.IsNaN(lx)) lx = 0;
            return Math.Abs(x - (lx + Meander(z, gap)));
        }

        /// The valley's winding off the dot line (m): ~±0.6 km over ~8 km (at most ~1.3 km), and bends every ~1-2 km on
        /// top (MeanderShort), so the road follows a valley that turns rather than a straight floor kilometres long
        /// (playtest 2026-12-14: "insane boring"). None at the dots (every dot is on the valley's floor).
        public static double MeanderShort = 400, MeanderShortWave = 1400;
        double Meander(double z, double gap)
        {
            double m = 2600 * Noise.Fbm(1234.5, z, 8000, 2, S(77)) * Noise.SmoothStep(250, 1500, gap);
            // (the short bends only clear of the dots' last 350 m: faded over 1.5 km like the long winding, they were
            // gone on links ~3 km long, and the valley ran straight from dot to dot)
            // (nor where a col crosses the valley: bending under a col's serpentine, it cut 17 m into the land and bent 7 m
            // tight, the game's dots at 354 km on seed 12345)
            if (MeanderShort > 0) m += MeanderShort * Noise.Fbm(4321.5, z, MeanderShortWave, 2, S(98)) * Noise.SmoothStep(80, 350, gap) * (1 - Noise.SmoothStep(3, 30, ColSloped(z, 0)));
            return m;
        }

        /// Half the valley floor's width at z (m), before its edge weaves (it weaves in by at most 150 m).
        public double ValleyHalf(double z) => ValleyHalfMin + ValleyHalfRange * Noise.To01(Noise.Fbm(2345.6, z, 6000, 2, S(79)));
        public static double ValleyHalfMin = 450, ValleyHalfRange = 250;

        /// How steeply a col may rise from the nearer dot, on average (see ExtremePeaks).
        public const double ColGrade = 0.07;

        public double ColNoise(double z) => Noise.Fbm(5432.1, z, 26000, 2, S(78));

        /// A steep col's headwall: how steeply it rises (on average, from HeadwallFlat m off the nearer dot), and how
        /// much of a col is steep at z (0-1): decided over a few km, so of a col that spans several links (every dot pulls
        /// it down to the floor: one saddle per link) about one saddle in four is steep. All of a long col steep gave 29
        /// hairpins in 12 km (2026-12-14): hairpins are to be rare.
        public static double HeadwallGrade = 0.30;
        public static double HeadwallFlat = 900;
        /// The highest a steep col's step goes (m over the floor; 0: no limit, the faces meet in a ridge).
        public static double HeadwallTop = 200;
        public double SteepCol(double z) => Noise.SmoothStep(0.16, 0.24, Noise.Fbm(9876.5, z, 5000, 1, S(83)));

        /// How steep the col is on the link z is on: the same all the way from dot to dot (SteepCol at the link's middle),
        /// so it changes only at a dot, where every col is down to the floor. Blended along z, a change from gentle to
        /// steep within a few hundred metres was itself a face of 22 % (2026-12-14).
        /// How much the link z is on is a valley step (0-1, the same from dot to dot): a steep link (SteepAt) that has a
        /// col somewhere along it.
        public double StepPresence(double z)
        {
            var f = DotLink;
            if (f == null) return 0;
            var (z0, z1) = f(z);
            if (double.IsNaN(z0) || double.IsNaN(z1)) return 0;
            double steep = SteepCol((z0 + z1) / 2);
            if (steep <= 0) return 0;
            double c = 0;
            for (int i = 1; i < 8; i++) c = Math.Max(c, ColAt((long)Math.Floor((z0 + (z1 - z0) * i / 8) / 25)));
            return steep * Noise.SmoothStep(30, 120, c);
        }

        public double SteepAt(double z)
        {
            var f = DotLink;
            if (f == null) return SteepCol(z);
            var (z0, z1) = f(z);
            return double.IsNaN(z0) || double.IsNaN(z1) ? SteepCol(z) : SteepCol((z0 + z1) / 2);
        }

        /// The col with its faces no steeper than ColGrade (HeadwallGrade on a steep col, `steep` between): the lowest of
        /// slopes at that grade from every point of it, worked out every 25 m and kept. Capped only from the dots, its
        /// own face could still be steeper where the dots are far apart (13 % between dots 6.6 km apart in the game,
        /// and the road cut 42 m into it, 2026-12-14).
        public double ColSloped(double z, double steep)
        {
            double q = Math.Floor(z / 25), t = z / 25 - q;
            double g = Sloped((long)q, false) * (1 - t) + Sloped((long)q + 1, false) * t;
            if (steep <= 0) return g;
            double s = Sloped((long)q, true) * (1 - t) + Sloped((long)q + 1, true) * t;
            return g + (s - g) * steep;
        }

        readonly System.Collections.Concurrent.ConcurrentDictionary<long, double> _colGentle = new System.Collections.Concurrent.ConcurrentDictionary<long, double>(),
            _colSteep = new System.Collections.Concurrent.ConcurrentDictionary<long, double>(), _colRaw = new System.Collections.Concurrent.ConcurrentDictionary<long, double>();

        double Sloped(long q, bool steep)
        {
            var cache = steep ? _colSteep : _colGentle;
            if (cache.TryGetValue(q, out double v)) return v;
            double grade = steep ? HeadwallGrade : ColGrade;
            int reach = (int)Math.Ceiling(420 / grade / 25);
            v = ColAt(q);
            for (int i = 1; i <= reach && v > grade * 25 * i; i++)
                v = Math.Min(v, Math.Min(ColAt(q - i), ColAt(q + i)) + grade * 25 * i);
            if (cache.Count > 400000) cache.Clear();
            cache[q] = v;
            return v;
        }

        double ColAt(long q)
        {
            if (_colRaw.TryGetValue(q, out double v)) return v;
            v = ValleyCol(q * 25.0);
            if (_colRaw.Count > 400000) _colRaw.Clear();
            _colRaw[q] = v;
            return v;
        }

        /// A col across the valley at this z (m over the floor): rare, up to 420 m high, a few km long.
        public double ValleyCol(double z)
        {
            double n = ColNoise(z);
            // the noise is over 0.27 ~12 % of the way and over 0.4 ~3 % (2026-12-14: 0.5-0.68 was never reached)
            return 420 * Noise.SmoothStep(0.27, 0.4, n);
        }

        /// The road's trough in the Extreme Peaks reaches this high (m) at its rim, ~2 km off the road.
        public const double TroughHeight = 3200;

        /// The smaller of a and b, rounded over k (no crease where they meet).
        static double SoftMin(double a, double b, double k)
        {
            double h = Noise.Clamp01(0.5 + 0.5 * (b - a) / k);
            return b + (a - b) * h - k * h * (1 - h);
        }

        /// How far the Extreme Peaks stand over their valley floor here (m), as the land is, before any road shapes it.
        /// The ranges run one way across each 60 km cell (from the seed); near a cell's edges the neighbours' ways blend
        /// in. (Not a rotation by an angle that varies over the land: far from the origin that sheared the land into
        /// cliffs, 2026-12-13.)
        public double PeaksRise(double x, double z)
        {
            const double C = 60000, B = 0.18;   // cell size, and the share of it at each edge where neighbours blend in
            double gx = x / C, gz = z / C;
            int i = (int)Math.Floor(gx), j = (int)Math.Floor(gz);
            double fx = gx - i, fz = gz - j;
            double wx = Noise.SmoothStep(1 - B, 1, fx) * 0.5 + (1 - Noise.SmoothStep(0, B, fx)) * 0.5;   // share of the x-neighbour
            int nx = fx > 0.5 ? i + 1 : i - 1;
            double wz = Noise.SmoothStep(1 - B, 1, fz) * 0.5 + (1 - Noise.SmoothStep(0, B, fz)) * 0.5;
            int nz = fz > 0.5 ? j + 1 : j - 1;
            double sum = 0, wsum = 0;
            for (int a = 0; a < 2; a++)
                for (int b = 0; b < 2; b++)
                {
                    double w = (a == 0 ? 1 - wx : wx) * (b == 0 ? 1 - wz : wz);
                    if (w < 1e-4) continue;
                    int ci = a == 0 ? i : nx, cj = b == 0 ? j : nz;
                    double ang = Math.PI * Noise.Unit(Noise.Hash(ci, cj, S(61)));
                    sum += w * RangesAlong(x, z, Math.Cos(ang), Math.Sin(ang));
                    wsum += w;
                }
            return wsum > 0 ? sum / wsum : 0;
        }

        /// Cirques: the cells glaciers carve on the high ground (m), and how much of the height a bowl's middle loses.
        public const double CirqueCell = 2200;
        public static double CirqueDepth = 0.42;

        /// Ranges running along the direction (ca, sa): stretched 2.6 times along it.
        double RangesAlong(double x, double z, double ca, double sa)
        {
            double along = (x * ca + z * sa) / 2.6, across = -x * sa + z * ca;
            double wa = along + 1500 * Noise.Fbm(x, z, 12000, 2, S(62)), wc = across + 1100 * Noise.Fbm(x + 777, z - 313, 9000, 2, S(63));
            double r = Noise.Ridged(wa, wc, 6000, 5, S(64));                 // the ranges' crests
            double tall = 2600 + 1000 * Noise.To01(Noise.Fbm(x, z, 40000, 2, S(65)));   // 2.6-3.6 km ranges
            // cols: notches along a range, every 10-20 km, down to ~45 % of its height
            double col = Noise.SmoothStep(0.55, 0.85, Noise.Fbm(wa * 2.6 / 3.2, wc / 3.2, 14000, 2, S(66)));
            double h = tall * Math.Pow(Noise.Clamp01(r), 1.6) * (1 - 0.55 * col);
            // glaciers' work (2026-12-14: the ranges looked round, "Peppa Pig" mountains): bowls (cirques) carved into
            // the flanks, open downhill: only part way up a range's side, never on its crest or the land below (carved
            // there too they left closed rings, like craters). Between them the flank stands as sharp ribs.
            Noise.Worley(wa * 2.6 + 400 * Noise.Fbm(x, z, 3000, 2, S(70)), wc + 400 * Noise.Fbm(x - 911, z + 517, 3000, 2, S(71)), CirqueCell, S(72), out double f1, out double f2);
            double inner = Noise.Clamp01((f2 - f1) / (0.55 * CirqueCell));   // 0 between bowls, 1 in a bowl's middle
            double flank = Noise.SmoothStep(0.38, 0.55, r) * (1 - Noise.SmoothStep(0.72, 0.9, r));
            h -= CirqueDepth * tall * 0.35 * flank * inner * inner * (3 - 2 * inner);
            // the skyline: teeth along the crests (pinnacles and notches), strongest at the top
            double crest = Noise.SmoothStep(0.7, 0.95, r);
            h += 520 * crest * (Noise.Ridged(wa * 2.6 / 1.3, wc, 700, 4, S(73)) - 0.45);
            double high = Noise.SmoothStep(600, 1800, h);
            // crags on the high slopes
            h += 300 * high * (Noise.Ridged(wa * 2.6 / 1.6, wc, 900, 4, S(67)) - 0.35);
            // gullies and ribs down every slope (couloirs, buttresses), not only on the high crags: the walls read as rock,
            // not one smooth slope (2026-12-13, as the canyon walls before them)
            double slopeBand = Noise.SmoothStep(120, 700, h);
            h += 110 * slopeBand * (Noise.Ridged(wa * 2.6 / 2.2, wc, 420, 3, S(69)) - 0.42);
            // the lower slopes: knolls and rounded spurs
            h += 60 * Noise.Fbm(x, z, 2200, 3, S(68)) * (1 - high);
            return Math.Max(0, h);
        }

        /// Ridged peaks, lowered into a saddle along the main road (the pass).
        double Mountains(double x, double z, double roadDist)
        {
            if (LinkDistance != null) roadDist = Math.Min(roadDist, LinkDistance(x, z));   // (the pass is there before its road is planned)
            double wx = x + 900 * Noise.Fbm(x, z, 9000, 2, S(40));
            // near the road only the big shapes: the fine crags would make the pass too steep to drive
            double near = Noise.SmoothStep(300, 2500, roadDist);
            double r = Noise.Lerp(Noise.Ridged(wx, z, 7000, 2, S(41)), Noise.Ridged(wx, z, 7000, 6, S(41)), near);
            double peaks = 1100 * r * r;   // the game's own mountains reach about 1.3 km
            double pass = 0.1 + 0.9 * Noise.SmoothStep(600, 4000, roadDist);
            return 60 + 40 * Noise.Fbm(x, z, 5000, 3, S(42)) + peaks * pass;
        }

        /// Eroded hills: sharp ridged crests, gullies down their sides and fine rills on the slopes, like real badlands;
        /// no terraces (2026-12-09: terraced shelves and risers looked like "sloped steps", primitive). The
        /// strata stay as colour (Landscape.Strata, bands BadlandsStep m thick). The hills rise from 15 m beside the
        /// road (the road's sides are shaped to it, World.RoadSide).
        public const double BadlandsStep = 7.5;
        public static double BadlandsRoadRough = 0.8, MesaFloorRelief = 45, MesaClear = 30, MesaClearRamp = 160;

        double Badlands(double x, double z, double roadDist)
        {
            // two crossing ridge fields, widened (a ridged field alone is thin crests over wide flats): little flat
            // ground, as in real badlands
            double r = Math.Max(Noise.Ridged(x, z, 800, 4, S(50)), 0.85 * Noise.Ridged(x + 517, z - 293, 520, 3, S(54)));
            r = Math.Pow(r, 0.75);
            double slope = Noise.SmoothStep(0.15, 0.55, r) * Noise.SmoothStep(0.97, 0.75, r);   // the hills' sides
            // gullies: warped so they branch and wander, cut down from the crests (1 - ridged: a V along each line)
            double wx = 90 * Noise.Fbm(x, z, 300, 2, S(56)), wz = 90 * Noise.Fbm(x + 913, z - 377, 300, 2, S(57));
            double gully = Noise.Ridged(x + 37 + wx, z - 91 + wz, 210, 4, S(53));
            double rills = Noise.Ridged(x - 211 + 0.4 * wx, z + 59 + 0.4 * wz, 70, 3, S(55)) - 0.45;
            double h = 46 * r + 22 * gully * Noise.SmoothStep(0.2, 0.6, r) + 10 * rills * slope;
            // the road runs along a smoothed floor; the hills start a few tens of metres out
            // the road's corridor keeps BadlandsRoadRough of the hills (2026-12-14: hard land, a hard road; on a
            // smoothed floor it was flat and easy): the road pitches over the ridges and dips through the gullies
            double near = Noise.SmoothStep(15, 140, roadDist);
            h = Noise.Lerp(Noise.Lerp(12 * Noise.Fbm(x, z, 2500, 2, S(52)), h, BadlandsRoadRough), h, near);
            return 12 + h + 6 * Noise.Fbm(x, z, 3000, 2, S(51));
        }

        /// A swamp's water level: low and nearly flat, rising and falling a metre or two over kilometres.
        public double SwampLevel(double x, double z) => 3 + 1.5 * Noise.Fbm(x, z, 9000, 2, S(72));

        /// Flat wet land: low hummocks (its pools are carved by Water.SwampPool); the road crosses on a low causeway.
        double Swamp(double x, double z, double roadDist)
        {
            double level = SwampLevel(x, z);
            double h = level + 0.6 + 0.7 * Noise.Fbm(x, z, 260, 3, S(70)) + 0.3 * Noise.Fbm(x, z, 60, 2, S(71));
            double causeway = 1 - Noise.SmoothStep(10, 70, roadDist);
            return Math.Max(h, Noise.Lerp(h, level + 1.6, causeway));
        }

        /// How deep the canyons cut below the canyon land plateau at a point (m, >= 0): the main canyons (wide, the
        /// road goes down into them) and the side canyons (narrow, the road bridges them). Near the main road both are
        /// shallower, so the road's descent into a main canyon stays at a drivable grade.
        public void CanyonCuts(double x, double z, double roadDist, out double main, out double side)
        {
            double wx = x + 700 * Noise.Fbm(x, z, 4000, 3, S(60));
            double wz = z + 700 * Noise.Fbm(z, x, 4000, 3, S(61));
            double n = Math.Abs(Noise.Fbm(wx, wz, 5000, 3, S(62)));       // 0 along winding lines
            double s = Math.Abs(Noise.Fbm(wx, wz, 1500, 2, S(63)));
            double width = 0.045 + 0.04 * Noise.To01(Noise.Fbm(x, z, 8000, 2, S(64)));   // a few hundred m to about 1.5 km rim to rim
            double depth = 140 + 70 * Noise.To01(Noise.Fbm(x, z, 7000, 2, S(65)));
            depth *= 0.35 + 0.65 * Noise.SmoothStep(400, 3000, roadDist);  // 50-75 m deep where the road crosses
            double fade = RimRoad(x, z, wx, wz, roadDist, ref width);
            if (Junctions != null) depth *= Junctions.Canyon(x, z);
            main = Profile(n / width) * depth * fade;
            side = Profile(s / (width * 0.5)) * depth * 0.45 * Noise.To01(Noise.Fbm(x, z, 3000, 2, S(66)) + 0.2);
        }

        /// The main canyon here: how far from its middle line (t: 0 middle, under 0.25 its flat floor, 1 its rim) and its
        /// full depth (m) below the plateau. For the canyon floors' rivers (Water.CanyonRiver).
        /// The canyon road (playtest 2026-12-14: the road fell 24 % into canyons, and ran on canyon floors between
        /// dirt walls, a trench; 12-13: "cross canyons short and square, then run along the rim"). Floor: as before (the
        /// road goes down into the main canyons). Rim: the road stays on the plateau: a main canyon crossing it is
        /// narrowed there to a short bridge (RoadBlend, Bridges), one running along it keeps its rim RimClear m off the road.
        /// Ramp: the road still goes down into a crossing canyon, but there it is shallower (RampDepth) and wider
        /// (RampWiden), its walls long slopes the road descends; one running along it as in Rim.
        public enum CanyonRoads { Floor, Rim, Ramp }
        public static CanyonRoads CanyonRoad = CanyonRoads.Rim;
        public static double RimClear = 90, RimReach = 320, RimNarrow = 0.25, RampWiden = 2.6, RampDepth = 0.55, RimAcross0 = 0.4, RimAcross1 = 0.65;

        /// Crossroads worlds: the directions of the roads within 700 m of a point, as the mean of dx*dx and dx*dz over them
        /// (each road's unit direction where it is nearest, weighted by how near); null: the main road's dots' line.
        public delegate void AxisFunc(double x, double z, out double xx, out double xz);
        public AxisFunc Axis;
        /// Planned crossroads worlds (the game's RoadNet): the distance to the nearest road's straight line, and to the
        /// nearest dot; null elsewhere.
        public Func<double, double, double> LinkDistance, DotDistance;
        public Junctions Junctions;

        /// The main canyon near the road in Rim: its width (narrowed where it crosses the road) and how much of its depth
        /// is left (none beside the road where it runs along it). 1 and the width as it is elsewhere.
        double RimRoad(double x, double z, double wx, double wz, double roadDist, ref double width)
        {
            if (CanyonRoad == CanyonRoads.Floor || roadDist >= 700) return 1;
            // the canyon's line against the road's: the canyon noise's slope (across its line) and the dots' line
            const double e = 25;
            double n0 = Noise.Fbm(wx, wz, 5000, 3, S(62));
            double gx = Noise.Fbm(wx + e, wz, 5000, 3, S(62)) - n0, gz = Noise.Fbm(wx, wz + e, 5000, 3, S(62)) - n0;
            double g = Math.Sqrt(gx * gx + gz * gz);
            double rdx = 0, rdz = 1;
            var dl = DotLine;
            if (dl != null) { double a = dl(z - 150).x, b = dl(z + 150).x; if (!double.IsNaN(a) && !double.IsNaN(b)) { rdx = (b - a) / 300; double l = Math.Sqrt(rdx * rdx + 1); rdx /= l; rdz = 1 / l; } }
            // 1: the canyon crosses the road square; 0: it runs along it
            double across = g > 1e-12 ? Math.Abs(gx * rdx + gz * rdz) / g : 1;
            if (Axis != null && g > 1e-12)
            {
                // side roads run every way: against the roads near here, the nearest counting most (the main road's
                // direction alone let a canyon run on under a side road along it: kilometres of bridge)
                Axis(x, z, out double xx, out double xz);
                across = Math.Sqrt(Math.Max(0, Math.Min(1, (gx * gx * xx + 2 * gx * gz * xz + gz * gz * (1 - xx)) / (g * g))));
            }
            double crossing = Noise.SmoothStep(RimAcross0, RimAcross1, across);
            double near = 1 - Noise.SmoothStep(150, 600, roadDist);
            double along = Noise.SmoothStep(RimClear, RimReach, roadDist);
            if (CanyonRoad == CanyonRoads.Ramp)
            {
                width *= Noise.Lerp(1, Noise.Lerp(1, RampWiden, near), crossing);
                return Noise.Lerp(along, Noise.Lerp(1, RampDepth, near), crossing);
            }
            width *= Noise.Lerp(1, Noise.Lerp(1, RimNarrow, near), crossing);
            return Noise.Lerp(along, 1, crossing);
        }

        public void MainCanyon(double x, double z, double roadDist, out double t, out double depth)
        {
            double wx = x + 700 * Noise.Fbm(x, z, 4000, 3, S(60));
            double wz = z + 700 * Noise.Fbm(z, x, 4000, 3, S(61));
            double n = Math.Abs(Noise.Fbm(wx, wz, 5000, 3, S(62)));
            double width = 0.045 + 0.04 * Noise.To01(Noise.Fbm(x, z, 8000, 2, S(64)));
            depth = 140 + 70 * Noise.To01(Noise.Fbm(x, z, 7000, 2, S(65)));
            depth *= 0.35 + 0.65 * Noise.SmoothStep(400, 3000, roadDist);
            if (Junctions != null) depth *= Junctions.Canyon(x, z);
            t = n / width;
        }

        public double CanyonCut(double x, double z, double roadDist)
        {
            if (!CliffRoughness) { CanyonCuts(x, z, roadDist, out double m0, out double s0); return Math.Max(m0, s0); }
            // the ground's own cut, with rocky walls (CanyonCuts stays smooth: the road takes its height from it)
            double wx = x + 700 * Noise.Fbm(x, z, 4000, 3, S(60));
            double wz = z + 700 * Noise.Fbm(z, x, 4000, 3, S(61));
            double n = Math.Abs(Noise.Fbm(wx, wz, 5000, 3, S(62)));
            double s = Math.Abs(Noise.Fbm(wx, wz, 1500, 2, S(63)));
            double width = 0.045 + 0.04 * Noise.To01(Noise.Fbm(x, z, 8000, 2, S(64)));
            double depth = 140 + 70 * Noise.To01(Noise.Fbm(x, z, 7000, 2, S(65)));
            depth *= 0.35 + 0.65 * Noise.SmoothStep(400, 3000, roadDist);
            double fade = RimRoad(x, z, wx, wz, roadDist, ref width);
            if (Junctions != null) depth *= Junctions.Canyon(x, z);
            double rough = Noise.SmoothStep(40, 150, roadDist);
            double main = RoughProfile(n / width, x, z, rough) * depth * fade;
            double side = RoughProfile(s / (width * 0.5), x + 911, z - 377, rough) * depth * 0.45 * Noise.To01(Noise.Fbm(x, z, 3000, 2, S(66)) + 0.2);
            return Math.Max(main, side);
        }

        /// Rough canyon walls (2026-12-09: "it's just a flat slope on each cliff ... it needs to be a little
        /// rocky", and no rock objects for the frame rate): the land itself. Off for comparisons.
        public static bool CliffRoughness = true;


        /// The stepped wall profile with rock in it: the wall's line pushed in and out by noise (spurs and alcoves, a
        /// step no clean line seen from above), steeper risers (cliff bands, where the game's shader shows its rock),
        /// sharp ridged knobs and ribs on them (8-30 m), and the whole wall a finer grit (first try: too faint to see); never the flat floor or the plateau above the rim. As fractions
        /// of the canyon's depth, so a deep canyon is rougher in metres. `rough` 0..1 fades it out near the road.
        double RoughProfile(double t, double x, double z, double rough)
        {
            if (t >= 1.3 || rough <= 0) return Profile(t);   // the pushes below move the wall by at most 0.19
            // spurs and alcoves (the wall's line pushed in and out) and ravines (sharp ridged cuts back into the wall)
            double tw = t + (0.09 * Noise.Fbm(x, z, 240, 2, S(67)) + 0.03 * Noise.Fbm(x, z, 60, 2, S(70))
                             - 0.07 * Noise.SmoothStep(0.55, 0.95, Noise.Ridged(x + 211, z - 97, 150, 2, S(71)))) * rough;
            double strata = Strata(tw, x, z, out double cliff);
            if (tw >= 1) return Noise.Lerp(Profile(t), 0, rough);
            if (tw < 0.25) return Noise.Lerp(Profile(t), 1, rough);
            double u = (tw - 0.25) / 0.75;
            double wall = Noise.SmoothStep(0, 0.05, u) * Noise.SmoothStep(1, 0.95, u);
            double rock = (Noise.Ridged(x, z, 30, 3, S(68)) - 0.4) * 0.08 * cliff + 0.02 * Noise.Fbm(x, z, 18, 2, S(69));
            return Noise.Lerp(Profile(t), strata + rock * wall, rough);
        }

        /// A canyon wall as rock layers (2026-12-09: the even steps "look like literally a staircase ... not a
        /// natural canyon"): from the floor up, Layers layers, each with its own thickness and hardness from slow noise
        /// (so the wall changes along the canyon: one tall cliff over a scree apron here, several thin bands there).
        /// A hard layer stands as a near-vertical cliff band, a soft one as a steep scree slope; no flat ledges. Returns
        /// the cut (1 at the floor, 0 at the rim) at tw, and how much of a cliff the wall is there (0..1).
        const int Layers = 5;

        double Strata(double tw, double x, double z, out double cliff)
        {
            cliff = 0;
            if (tw >= 1) return 0;
            if (tw < 0.25) return 1;
            double u = (tw - 0.25) / 0.75;   // 0 at the floor's edge, 1 at the rim
            Span<double> th = stackalloc double[Layers], ext = stackalloc double[Layers], hard = stackalloc double[Layers];
            double T = 0, E = 0;
            for (int k = 0; k < Layers; k++)
            {
                th[k] = 0.5 + Noise.To01(Noise.Fbm(x, z, 6000, 1, S(80 + (uint)k)));
                hard[k] = Noise.SmoothStep(0.42, 0.62, Noise.To01(Noise.Fbm(x + 313, z - 71, 5000, 1, S(90 + (uint)k))));
                if (k == 0) hard[k] *= 0.4;   // the lowest: mostly a scree apron at the floor
                ext[k] = th[k] * Noise.Lerp(1.1, 0.2, hard[k]);   // a cliff takes little width for its height
                T += th[k]; E += ext[k];
            }
            // walk up from the floor to u's layer
            double e = 0, h = 0;
            for (int k = 0; k < Layers; k++)
            {
                double ek = ext[k] / E, hk = th[k] / T;
                if (u <= e + ek || k == Layers - 1)
                {
                    double f = Math.Min(1, (u - e) / ek);
                    // a cliff band rounds off at its top (its caprock edge), a scree slope is concave at its foot
                    double g = Noise.Lerp(f * f * (2 - f) * 0.5 + f * 0.5, Noise.SmoothStep(0, 1, f), hard[k]);   // blended: no jump where a layer's hardness crosses over
                    cliff = hard[k] * Noise.SmoothStep(0, 0.15, f) * Noise.SmoothStep(1, 0.85, f);   // 0 at the layer's joints: no jump into the next layer's
                    return 1 - (h + hk * g);
                }
                e += ek; h += hk;
            }
            return 0;
        }

        /// A canyon's cross-section from the middle (0) out to the rim (1): flat floor, stepped walls.
        static double Profile(double t)
        {
            if (t >= 1) return 0;
            if (t < 0.25) return 1;
            double u = (t - 0.25) / 0.75;                   // 0 at the floor's edge, 1 at the rim
            double steps = 3;
            double s = u * steps, f = s - Math.Floor(s);
            double stepped = (Math.Floor(s) + Noise.SmoothStep(0.15, 0.6, f)) / steps;
            return 1 - stepped;
        }
    }
}
