using System;
using HarmonyLib;

namespace Biomes
{
    /// Far mountains keep their skyline. The game draws the land in three layers: near tiles with a height every
    /// 2.5 m to ~0.4 km, a distant layer with one every 122 m to 15 km, and a far one with one every 923 m to 72 km
    /// (2026-12-14, read in the game). A 2-3 km wide peak seen from 20 km is two or three of those points, a blob; the
    /// pinnacles go between 0.4 and 15 km. So for a distant tile's point Biomes gives a height toward the highest ground
    /// within its reach (five samples, the point and four around it), not the exact spot: ridges and peaks keep their
    /// height instead of sagging between points (2026-12-14: far mountains looked blunt, as the far canyons do).
    /// The point's colour (snow) follows the height it is given. The far layer only (see Share).
    ///
    /// Each tile is built on one background thread inside terrainGenScript.GenerateTileMesh, so its point spacing is
    /// kept for that thread while it runs. The near tiles (2.5 m) are left exact.
    [HarmonyPatch]
    public static class FarSkyline
    {
        /// Off: the far layer raised toward its highest ground stood up to 1.2 km over the land near the player, where
        /// the game pushes that layer down only ~850 m (and less from ~7.6 km, none from ~11.7 km): it broke through the
        /// nearer terrain as giant blocks with vertical sides, the "Minecraft walls" (playtest 2026-12-14,
        /// measured in the game). It took effect only once RevaMP's worker-built tiles were hooked (the same day).
        public static bool On = false;
        [ThreadStatic] static float _spacing;
        /// The terrain layer of the tile being built on this thread: 0 near, 1 distant (~122 m), 2 far (~923 m). For TileProf.
        internal static int Layer => _spacing <= 0 ? 0 : _spacing <= 500 ? 1 : 2;

        /// How far toward the highest ground a point of a layer with this spacing goes: the far layer (15-72 km) 3/4;
        /// the distant layer not at all: it starts ~0.4 km off, pushed only ~50 m under the near tiles, and raised even
        /// a third of the way it stood through them as a flat ledge on a steep slope (2026-12-14).
        public static double Share(double spacing) => spacing > 500 ? 0.75 : 0;

        [HarmonyPatch(typeof(terrainGenScript), "GenerateTileMesh")]
        [HarmonyPrefix]
        static void Before(terrainGenScript __instance) { GameTiles++; _spacing = __instance.isDistantTerrain ? __instance.vertexDist : 0; }

        /// (diagnostics: tiles seen by each hook; heights asked with a distant spacing, and with none)
        public static int GameTiles, WorkerTiles;
        public static float MaxSeen; public static string LastWorker = "";

        [HarmonyPatch(typeof(terrainGenScript), "GenerateTileMesh")]
        [HarmonyFinalizer]
        static void After() => _spacing = 0;

        /// The distant layer keeps under the road. Its points are 122 m apart, and between them it is flat: where the
        /// road runs in a cutting or along a slope, the layer's triangles stood over the road, which showed from afar
        /// only in dashes, from where the near tiles end (~0.4 km) on (2026-12-14). Its points within about one spacing
        /// of the road go down to just under the road's height there (never up); the near tiles are exact.
        public static bool RoadUnderOn = true;
        public const double RoadUnderDepth = 1.5;

        /// (diagnostics: distant points asked, near the road, with no road height known, lowered)
        public static int Asked, Near, Unknown, Lowered;

        static double RoadUnder(Core.World w, double x, double z, double h, double s)
        {
            if (!RoadUnderOn) return h;
            Asked++;
            double d = w.RoadDistance(x, z);
            // (a point of a 122 m grid triangle over the road can be ~1.4 spacings from it)
            if (double.IsNaN(d) || d >= 1.6 * s) return h;
            Near++;
            // the lowest road within half a spacing (at a hairpin the nearest leg can be the higher one: the turn stayed
            // covered where the layer went only under that)
            double road = w.RoadSurface(x, z), r2 = s * 0.5;
            if (double.IsNaN(road)) { Unknown++; return h; }
            foreach (var (ox, oz) in new[] { (r2, 0.0), (-r2, 0.0), (0.0, r2), (0.0, -r2) })
            {
                if (w.RoadDistance(x + ox, z + oz) > 1.2 * s) continue;
                double o = w.RoadSurface(x + ox, z + oz);
                if (!double.IsNaN(o) && o < road) road = o;
            }
            double under = road - RoadUnderDepth;
            if (h <= under) return h;
            Lowered++;
            double k = 1 - Core.Noise.SmoothStep(1.45 * s, 1.6 * s, d);
            return h - (h - under) * k;
        }

        /// The distant layer keeps under the rivers too. Its triangles (122 m) ran over a river's 20-40 m channel, so the
        /// far water (FarWater, lifted WaterSurfaces.FarLift over its level) showed only where the layer happened to dip:
        /// rivers seen from the air beyond ~0.8 km as dotted lines and short pieces (2026-12-19; a 40 m lift showed
        /// them longer, the layer covering them). Its points within about a spacing of a river with water go down to
        /// just under that lifted water (never up).
        public static bool RiverUnderOn = true;
        public const double RiverUnderBelow = 1.0;
        static double RiverUnder(Core.World w, double x, double z, double h, double s)
        {
            if (!RiverUnderOn) return h;
            double level = w.Waters.RiverWaterNear(x, z, 1.3 * s);
            if (double.IsNaN(level)) return h;
            double under = level + WaterSurfaces.FarLift - RiverUnderBelow;
            return h <= under ? h : under;
        }

        /// RevaMP builds most tiles on worker threads, from a copy of the game's GenerateTileMesh made at runtime
        /// (TLDRevamp.Fixes.AsyncTerrain, its job's stand-in generator): the hook above never sees those, and in the game
        /// no distant point ever came here with its spacing (2026-12-14). The worker's job carries the stand-in, whose
        /// spacing is the layer's.
        [HarmonyPatch]
        static class Worker
        {
            static System.Reflection.FieldInfo _standIn;
            static bool Prepare() => TargetMethod() != null;
            static System.Reflection.MethodBase TargetMethod()
            {
                var t = AccessTools.TypeByName("TLDRevamp.Fixes.AsyncTerrain");
                var job = t != null ? AccessTools.Inner(t, "Job") : null;
                _standIn = job != null ? AccessTools.Field(job, "StandIn") : null;
                return t != null && _standIn != null ? AccessTools.Method(t, "Generate") : null;
            }
            static void Prefix(object job)
            {
                WorkerTiles++;
                // (by its spacing: the stand-in does not carry the distant flag; near tiles have a point every ~2.6 m)
                try
                {
                    // (a bare copy with no Unity object behind it: Unity's == calls it null, so by reference)
                    var g = _standIn.GetValue(job) as terrainGenScript; bool has = !ReferenceEquals(g, null);
                    _spacing = has && g.vertexDist > 10 ? g.vertexDist : 0;
                    if (has && g.vertexDist > MaxSeen) MaxSeen = g.vertexDist;
                    if (!has) LastWorker = "no stand-in: " + (job == null ? "null job" : job.GetType().Name);
                }
                catch (Exception e) { _spacing = 0; LastWorker = e.GetType().Name + " " + e.Message; }
            }
            static Exception Finalizer(Exception __exception) { _spacing = 0; return __exception; }
        }

        /// The distant layer's own height at one of its points (spacing s), asked from outside a tile's build (FarWater).
        public static double PointHeight(Core.World w, double x, double z, float s)
        {
            float was = _spacing; _spacing = s;
            try { return Height(w, x, z); } finally { _spacing = was; }
        }

        /// The ground's height at x, z for the tile being built on this thread (Landscape.Ground).
        public static double Height(Core.World w, double x, double z)
        {
            double h = w.Height(x, z);
            float s = _spacing;
            if (s > 0 && s <= 500) return RiverUnder(w, x, z, RoadUnder(w, x, z, h, s), s);
            if (!On || s <= 500) return h;
            double share = Share(s);
            double r = s * 0.5, max = h;
            max = Math.Max(max, w.Height(x + r, z));
            max = Math.Max(max, w.Height(x - r, z));
            max = Math.Max(max, w.Height(x, z + r));
            max = Math.Max(max, w.Height(x, z - r));
            return h + (max - h) * share;
        }
    }
}
