using System;
using System.Threading;
using Biomes.Core;
using TLDRevamp.Multiplayer;
using UnityEngine;

namespace Biomes
{
    /// The Biomes landscape as TLD Revamp's terrain source: heights from Core.World, the ground colour the game's
    /// TerrainBiome shader reads, and the game's three biome numbers for its roads, buildings, weather and footsteps.
    /// Tests: where a terrain tile's time goes on Biomes' side, per layer (FarSkyline.Layer: near, distant, far). Off: two
    /// branches a call. Bridge: set Biomes.TileProf.On True, call Biomes.TileProf.Reset, then get Biomes.TileProf.Json.
    /// The main thread's calls (the game's roads, spawner and places asking for heights at a world's start) count apart,
    /// as the layer "main".
    public static class TileProf
    {
        public static volatile bool On;
        public const int Ground = 0, Road = 1, Blend = 2, Colour = 3, ColWeights = 4, ColPalette = 5, ColWaterLevel = 6, ColHeightAgain = 7, N = 8;
        static readonly string[] Names = { "ground", "road", "blend", "colour", "colWeights", "colPalette", "colWaterLevel", "colHeightAgain" };
        static readonly long[] _ticks = new long[4 * N], _calls = new long[4 * N];
        /// The game's main thread (set at the plugin's start).
        public static int MainThread = -1;

        public static long Start() => On ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        /// (FrameLog) the main thread's total ticks so far for item i.
        public static long MainTicks(int i) => System.Threading.Interlocked.Read(ref _ticks[3 * N + i]);
        /// Adds the time since t0 to item i of this thread's layer; returns now (for the next step).
        public static long Add(int i, long t0)
        {
            if (t0 == 0) return 0;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            int k = (System.Threading.Thread.CurrentThread.ManagedThreadId == MainThread ? 3 : FarSkyline.Layer) * N + i;
            System.Threading.Interlocked.Add(ref _ticks[k], now - t0);
            System.Threading.Interlocked.Increment(ref _calls[k]);
            return now;
        }
        public static string Reset() { Array.Clear(_ticks, 0, _ticks.Length); Array.Clear(_calls, 0, _calls.Length); lock (_callers) { _callers.Clear(); _seen = 0; } return "ok"; }

        /// Who asks on the main thread (tests): every call's time goes to the game methods on its stack (the first three
        /// of Assembly-CSharp outside terrainGenSettings), read every CallerEvery-th call and reused in between; with the
        /// distance of the asked point from the player. Bridge: get Biomes.TileProf.CallersJson.
        public static int CallerEvery = 10;
        sealed class Who { public long Calls, Ticks, Sampled; public long[] Dist = new long[5]; }
        static readonly System.Collections.Generic.Dictionary<string, Who> _callers = new System.Collections.Generic.Dictionary<string, Who>();
        static long _seen; static string _last = "?";
        static readonly double[] DistEdges = { 300, 1000, 3000, 10000 };
        public static void Caller(int kind, double x, double z, long t0)
        {
            if (t0 == 0 || System.Threading.Thread.CurrentThread.ManagedThreadId != MainThread) return;
            long dt = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            lock (_callers)
            {
                if (_seen++ % CallerEvery == 0)
                {
                    var sb = new System.Text.StringBuilder();
                    int n = 0;
                    try
                    {
                        var st = new System.Diagnostics.StackTrace(1, false);
                        for (int i = 0; i < st.FrameCount && n < 3; i++)
                        {
                            var m = st.GetFrame(i)?.GetMethod();
                            var t = m?.DeclaringType;
                            // (a Harmony-patched game method runs as a dynamic method without a type: "DMD<Type::Method>")
                            if (m != null && t == null && m.Name.StartsWith("DMD<") && !m.Name.Contains("terrainGenSettings"))
                            { if (n++ > 0) sb.Append(" < "); sb.Append(m.Name); continue; }
                            if (t == null || t.Assembly.GetName().Name != "Assembly-CSharp" || t == typeof(terrainGenSettings)) continue;
                            if (n++ > 0) sb.Append(" < ");
                            sb.Append(t.Name).Append('.').Append(m.Name);
                        }
                    }
                    catch (Exception e) { sb.Append("stack failed ").Append(e.GetType().Name); }
                    _last = (n == 0 && sb.Length == 0 ? "(no game frame)" : sb.ToString());
                }
                string key = Names[kind] + ": " + _last;
                if (!_callers.TryGetValue(key, out var who)) _callers[key] = who = new Who();
                who.Calls++; who.Ticks += dt;
                try
                {
                    if (mainscript.s != null && mainscript.s.player != null)
                    {
                        var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
                        double d = Math.Sqrt((me.x - x) * (me.x - x) + (me.z - z) * (me.z - z));
                        int b = 0; while (b < DistEdges.Length && d >= DistEdges[b]) b++;
                        who.Dist[b]++;
                    }
                }
                catch { }
            }
        }
        /// {"kind: A.M < B.M": [calls, ms, [<300 m, <1 km, <3 km, <10 km, beyond]], ...}, most time first.
        public static string CallersJson
        {
            get
            {
                var sb = new System.Text.StringBuilder("{");
                double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                lock (_callers)
                {
                    var keys = new System.Collections.Generic.List<string>(_callers.Keys);
                    keys.Sort((a, b) => _callers[b].Ticks.CompareTo(_callers[a].Ticks));
                    bool first = true;
                    foreach (var k in keys)
                    {
                        var w = _callers[k];
                        if (!first) sb.Append(','); first = false;
                        sb.Append('"').Append(k.Replace("\"", "'")).Append("\":[").Append(w.Calls).Append(',').Append((w.Ticks * f).ToString("F1", ci)).Append(",[")
                          .Append(string.Join(",", w.Dist)).Append("]]");
                    }
                }
                return sb.Append('}').ToString();
            }
        }
        /// {"near":{"ground":[calls, ms total, us each], ...}, "distant":..., "far":...}
        public static string Json
        {
            get
            {
                var sb = new System.Text.StringBuilder("{");
                string[] layers = { "near", "distant", "far", "main" };
                double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                for (int l = 0; l < 4; l++)
                {
                    if (l > 0) sb.Append(',');
                    sb.Append('"').Append(layers[l]).Append("\":{");
                    for (int i = 0; i < N; i++)
                    {
                        long c = _calls[l * N + i]; double ms = _ticks[l * N + i] * f;
                        if (i > 0) sb.Append(',');
                        sb.Append('"').Append(Names[i]).Append("\":[").Append(c).Append(',').Append(ms.ToString("F1", System.Globalization.CultureInfo.InvariantCulture))
                          .Append(',').Append((c > 0 ? ms * 1000 / c : 0).ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append(']');
                    }
                    sb.Append('}');
                }
                return sb.Append('}').ToString();
            }
        }
    }

    public static class Landscape
    {
        public static readonly TerrainSource Source = new TerrainSource
        {
            Id = "biomes",
            Name = "Biomes",
            MainRoadOnly = true,
            SettingsPlugin = Plugin.Guid,
            Ground = Ground,
            Road = Road,
            RoadBlend = RoadBlend,
            Colour = Colour,
            BiomeNumber = c => BiomeNumber(c, true),
            BiomeNumberNoSnow = c => BiomeNumber(c, false),
        };

        /// The same landscape with side roads (milestone 5): the game's crossroads layout, every road shaping the land.
        public static readonly TerrainSource CrossSource = new TerrainSource
        {
            Id = "biomes-crossroads-2",
            Name = "Biomes (crossroads)",
            MainRoadOnly = false,
            SettingsPlugin = Plugin.Guid,
            Ground = Ground,
            Road = Road,
            RoadBlend = RoadBlend,
            Colour = Colour,
            BiomeNumber = c => BiomeNumber(c, true),
            BiomeNumberNoSnow = c => BiomeNumber(c, false),
        };

        /// The crossroads worlds made with Biomes 0.1.0 (no room for junctions: Core.Junctions): registered only when such
        /// a save is loaded or such a host joined, so the new-game screen offers one crossroads landscape.
        public static readonly TerrainSource OldCrossSource = new TerrainSource
        {
            Id = "biomes-crossroads",
            Name = "Biomes (crossroads of 0.1)",
            MainRoadOnly = false,
            SettingsPlugin = Plugin.Guid,
            Ground = Ground,
            Road = Road,
            RoadBlend = RoadBlend,
            Colour = Colour,
            BiomeNumber = c => BiomeNumber(c, true),
            BiomeNumberNoSnow = c => BiomeNumber(c, false),
            LinkReady = CrossSource.LinkReady,
        };

        /// This world's source: crossroads or main road only.
        public static TerrainSource Chosen
        {
            get
            {
                if (!Crossroads) return Source;
                if (WorldChoice.JunctionRoom) return CrossSource;
                bool known = false; foreach (var s in TerrainApi.Sources) known |= s == OldCrossSource;
                if (!known) { if (OldCrossSource.LinkReady == null) OldCrossSource.LinkReady = CrossSource.LinkReady; TerrainApi.Register(OldCrossSource); }
                return OldCrossSource;
            }
        }
        public static bool Crossroads;

        static volatile World _world;
        static volatile terrainGenSettings _game;
        public static World World => _world;

        /// Crossroads worlds with planned roads: the land of the far layer alone (a point every ~923 m, 15 to 72 km off). By
        /// the straight links (RoadNet), not the planned roads, and with no river beds cut into it: each of its points had
        /// every side road round it planned, 4-6 ms a point and over 2000 links in a world's first minute, and the last
        /// tiles a joining player waits for came at one in 2.5 s (2026-12-23). A world of its own, so nothing worked out by
        /// this rougher distance is kept for the land the players stand on.
        static volatile World _farWorld;
        public static volatile bool FarOwnLand = true;

        static World FarLand(int seed)
        {
            var w = new World(seed) { Crossroads = true, ShapeRoadSides = false };
            w.RoadDistance = RoadNet.Distance;
            w.RoadY = (x, z) => double.NaN;
            w.Forms.DotLine = RoadLine.DotLine; w.Forms.DotLink = RoadLine.DotLink; w.Forms.GameHills = GameHills;
            w.Forms.Axis = RoadNet.Axis; w.Forms.LinkDistance = RoadNet.Distance; w.Forms.DotDistance = RoadNet.DotDistance;
            w.Regions.BandDistance = RoadNet.Distance;
            return w;
        }

        /// Shape the ground beside the road to it (World.RoadSide); off only for comparisons in tests (next world).
        public static volatile bool ShapeSides = true;

        /// The world for this seed (main thread, at the map's start).
        public static void Start(int seed, mapSettingScript ms, bool crossroads = false)
        {
            Crossroads = crossroads;
            _game = ms != null && ms.terrainGenSettings != null && ms.terrainGenSettings.Count > 0 ? ms.terrainGenSettings[0] : null;
            var w = new World(seed);
            w.RoadDistance = RoadLine.Distance;
            w.RoadY = RoadLine.RoadY;
            w.Forms.DotLine = RoadLine.DotLine;
            w.Forms.DotLink = RoadLine.DotLink;
            if (!crossroads)
                w.Regions.BandDistance = (x, z) => { var (lx, _) = RoadLine.DotLine(z); return Math.Abs(x - (double.IsNaN(lx) ? 0 : lx)); };
            w.RoadNearest = RoadLine.Nearest; w.RiverRoom = RoadLine.RiverRoom;
            w.Crossroads = crossroads;
            w.RoadDirection = RoadLine.Direction;
            w.ShapeRoadSides = ShapeSides;
            w.Forms.GameHills = GameHills;
            w.RoadCentreBlend = RoadLine.RoadCentreBlend;
            // RoadY: the road without the dips at fords (World.RoadSurface adds them from their own formula: RoadY's 20 m
            // path and grid would blur a 36 m dip)
            RoadLine.RoadLayer = w.RoadHeightPlain;
            if (crossroads && WorldChoice.JunctionRoom)
            {
                w.Junctions = new Junctions(RoadNet.JunctionsIn, w.Waters.BareRiverLine, w.Waters.BareCreekLine);
                w.Forms.Axis = RoadNet.Axis;
                w.Forms.LinkDistance = RoadNet.Distance;
                w.Forms.DotDistance = RoadNet.DotDistance;
                w.Regions.BandDistance = RoadNet.Distance;
                w.Routes.Others = RoadNet.Others;
                w.Routes.Heading = RoadNet.Heading;
            }
            RoadLine.BlendLayer = w.RoadBlend;
            _farWorld = crossroads && WorldChoice.JunctionRoom ? FarLand(seed) : null;
            RoadLine.Publish(() => _world = w);
            ForgetMemo();
        }

        public static void Stop() { _world = null; _farWorld = null; _game = null; RoadLine.RoadLayer = null; RoadLine.BlendLayer = null; ForgetMemo(); }

        /// The last colour and road height asked on each thread, kept: the game asks twice at one point. Its road
        /// generation (roadClass.Generate) takes GetBiomeInt and then GetBiomeIntNoSnow of every road element's first
        /// point, each Biome(pos) = Biome(pos, Height(pos)), so the road height and the colour at the same point twice.
        /// 12-20 on the bench that was 1.3 s of the main thread before a new world could be played, and most of the
        /// 250-370 ms hitches after. The same x, z (and height) in the same world give the same answer: the memo
        /// changes no result. Back 2026-12-20 (it was taken out the same morning for gaining nothing, when the road tables
        /// being built cold dominated): with those built ahead (TLD Revamp's LinkReady), laying a warm link still cost
        /// 76-92 ms of road layer on the main thread, half of it the second question.
        /// Off: every call computed (tests). MemoVerify: every hit computed again and compared
        /// (MemoChecks, MemoMismatches). Bridge: Biomes.Landscape.Memo / MemoVerify / MemoStats.
        public static volatile bool Memo = true, MemoVerify;
        public static long MemoHits, MemoChecks, MemoMismatches;
        public static string MemoLastMismatch = "";
        public static string MemoStats => $"hits {Interlocked.Read(ref MemoHits)} checks {Interlocked.Read(ref MemoChecks)} mismatches {Interlocked.Read(ref MemoMismatches)} {MemoLastMismatch}";
        /// A new world or a changed setting that colours the ground: every thread's memo is stale.
        public static void ForgetMemo() => Interlocked.Increment(ref _memoEpoch);
        static int _memoEpoch;
        [ThreadStatic] static int _cEpoch, _rEpoch;
        [ThreadStatic] static bool _cHas, _rHas, _cGrass, _cWater;
        [ThreadStatic] static int _cBands;
        [ThreadStatic] static World _cWorld, _rWorld;
        [ThreadStatic] static double _cx, _cz, _ch, _rx, _rz, _rh;
        [ThreadStatic] static Color _cc;

        static void Mismatch(string what)
        {
            Interlocked.Increment(ref MemoMismatches);
            MemoLastMismatch = what;
        }

        public static double Ground(double x, double z)
        {
            var w = _world;
            long t0 = TileProf.Start();
            var far = FarOwnLand && FarSkyline.Layer == 2 ? _farWorld : null;
            double h = w == null ? 0 : far != null ? far.Uncarved(x, z, far.Regions.Weights(x, z)) : FarSkyline.Height(w, x, z);
            TileProf.Caller(TileProf.Ground, x, z, t0);
            TileProf.Add(TileProf.Ground, t0);
            return h;   // near tiles: the exact height; distant ones: the skyline kept
        }

        public static double Road(double x, double z)
        {
            var w = _world;
            long t0 = TileProf.Start();
            double h;
            int epoch = Volatile.Read(ref _memoEpoch);
            if (Memo && _rHas && x == _rx && z == _rz && ReferenceEquals(w, _rWorld) && _rEpoch == epoch)
            {
                h = _rh;
                Interlocked.Increment(ref MemoHits);
                if (MemoVerify)
                {
                    double again = w == null ? 0 : w.RoadHeight(x, z);
                    Interlocked.Increment(ref MemoChecks);
                    if (BitConverter.DoubleToInt64Bits(again) != BitConverter.DoubleToInt64Bits(h)) Mismatch($"road {x:R} {z:R}: {h:R} / {again:R}");
                }
            }
            else
            {
                h = w == null ? 0 : w.RoadHeight(x, z);
                _rx = x; _rz = z; _rh = h; _rWorld = w; _rEpoch = epoch; _rHas = true;
            }
            TileProf.Caller(TileProf.Road, x, z, t0);
            TileProf.Add(TileProf.Road, t0);
            return h;
        }

        public static double RoadBlend(double x, double z)
        {
            var w = _world;
            long t0 = TileProf.Start();
            double b = w == null ? 1 : w.RoadBlend(x, z);
            TileProf.Add(TileProf.Blend, t0);
            return b;
        }

        /// The game's own rolling hills (its first height layer, without its rare 1.3 km mountain layer: those
        /// mountains are Biomes' own), on a copy of the noise (its Noise writes scratch into the struct it runs on).
        static double GameHills(double x, double z)
        {
            var g = _game;
            if (g == null || g.terrainNoises == null || g.terrainNoises.Length == 0) return 0;
            var copy = g.terrainNoises[0];
            return copy.Noise(new Vector3d(x, 0, z));
        }

        // ------------------------------------------------------------------ the ground colour

        /// Vertex colour channels of the TerrainBiome shader, per biome (r sand, g grass, b snow, a dirt / grass
        /// blades): first guesses, tuned in the game.
        static readonly Color[] Palette = new Color[(int)Biome.Count];

        static Landscape()
        {
            Palette[(int)Biome.Hills] = new Color(0, 1, 0, 0);          // replaced by the game's own colour below
            Palette[(int)Biome.Forest] = new Color(0, 0.5f, 0, 1);
            Palette[(int)Biome.Taiga] = new Color(0, 0.3f, 0.95f, 0.6f);
            Palette[(int)Biome.WinterForest] = new Color(0, 0.15f, 1, 0.45f);
            Palette[(int)Biome.Prairie] = new Color(0, 1, 0, 1);
            Palette[(int)Biome.Dunes] = new Color(1, 0, 0, 0);
            Palette[(int)Biome.Mesas] = new Color(1, 0.1f, 0, 0.3f);
            Palette[(int)Biome.SaltFlat] = new Color(0.8f, 0, 0.6f, 0);
            Palette[(int)Biome.CanyonLand] = new Color(1, 0.05f, 0, 0.4f);
            Palette[(int)Biome.Mountains] = new Color(0.2f, 0.5f, 0, 0.6f);
            Palette[(int)Biome.Badlands] = new Color(0.4f, 0, 0, 1);       // grey-brown: dirt over a little sand
            Palette[(int)Biome.Swamp] = new Color(0, 1, 0, 1);
            Palette[(int)Biome.ExtremePeaks] = new Color(0.05f, 0.75f, 0, 0.55f);   // alpine meadow over dirt; rock faces: the shader's own cliff texture            // the game's grass between the pools (2026-12-09: a muddy colour read as dry desert floor)
        }

        /// For tests in the game: paint the ground in bands of pure channels instead (see Probe.ColourBands).
        public static volatile int Bands;

        /// Grass under the leafy forests (Settings: Trees.ForestGrass): the forest's ground in the prairie's colour
        /// (0, 1, 0, 1). The game puts its own grass on a terrain tile only when the tile's colour is exactly that
        /// (newTerrainTileScript.Grass), so forest interiors grow it and the edges blend to the neighbours without it.
        /// 2026-12-09 on the bench: a lush floor at no frame-time cost (57.5 fps against 57.7 on the bare floor).
        public static volatile bool ForestGrass = true;

        public static Color Colour(double x, double z, double height)
        {
            long t0 = TileProf.Start();
            var w = _world;
            bool water = _roadGen == 0 || RoadStyle.RiversCurrent == Core.Water.RiverStyles.Classic;
            // the distant land has a point every ~127 m: the few that fall on a river's bank made a row of sandy blotches
            // along it, seen from the air (2026-12-23). Its rivers are FarWater's; the land there keeps its own colour.
            if (FarSkyline.Layer != 0) water = false;
            int epoch = Volatile.Read(ref _memoEpoch), bands = Bands;
            bool grass = ForestGrass;
            Color c;
            if (Memo && _cHas && x == _cx && z == _cz && height == _ch && water == _cWater && ReferenceEquals(w, _cWorld) && _cEpoch == epoch
                && _cGrass == grass && _cBands == bands)
            {
                c = _cc;
                Interlocked.Increment(ref MemoHits);
                if (MemoVerify)
                {
                    var again = Colour(x, z, height, water);
                    Interlocked.Increment(ref MemoChecks);
                    if (again != c || again.r != c.r || again.g != c.g || again.b != c.b || again.a != c.a)
                        Mismatch($"colour {x:R} {z:R} {height:R}: {c} / {again}");
                }
            }
            else
            {
                c = Colour(x, z, height, water);
                _cx = x; _cz = z; _ch = height; _cc = c; _cWater = water; _cWorld = w; _cEpoch = epoch; _cGrass = grass; _cBands = bands; _cHas = true;
            }
            TileProf.Caller(TileProf.Colour, x, z, t0);
            TileProf.Add(TileProf.Colour, t0);
            return c;
        }

        /// The game's road generator asks the colour at each road piece's start only for its biome number (which road
        /// model: desert, snowy or plain): the land's colour, without the water. The water's level there cost ~360 us a
        /// call and built the smoothed-land grids cold tens of km along every new road (biomes-perf 2026-12-20: ~1.75 s on
        /// the main thread in the first 30 s, frames of 230-620 ms), and a river's mud read as desert, so the road
        /// pieces over a river got the desert road. Only in worlds with the newer rivers (Repaired, Network): a Classic world
        /// (every world made before 2026-12-20) keeps its road pieces exactly as they were.
        [ThreadStatic] static int _roadGen;

        [HarmonyLib.HarmonyPatch(typeof(roadGenScript.roadClass), nameof(roadGenScript.roadClass.Generate))]
        static class RoadGenColour
        {
            [HarmonyLib.HarmonyPrefix] static void Prefix() => _roadGen++;
            [HarmonyLib.HarmonyFinalizer] static Exception Finalizer(Exception __exception) { _roadGen--; return __exception; }
        }

        /// Is the land at x/z grassland, the water left out (TileGrass)?
        public static bool GrassLand(double x, double z)
        {
            var c = Colour(x, z, 0, false);
            return c.r < 0.02f && c.b < 0.02f && c.g > 0.98f && c.a > 0.98f;
        }

        /// The game grows grass on a whole terrain tile or not by one colour, at the tile's corner, water and all: a corner
        /// on a river's mud took the grass off its whole tile and the river ran between square holes in the grass
        /// (2026-12-15, beside every bridge). In Biomes worlds a tile is grassy when its land is; the water's own mud
        /// colour still keeps the blades off its bed, and the grass under the water is pressed flat (WaterSurfaces).
        [HarmonyLib.HarmonyPatch(typeof(newTerrainTileScript), nameof(newTerrainTileScript.Grass))]
        static class TileGrass
        {
            [HarmonyLib.HarmonyPostfix]
            static void Postfix(newTerrainTileScript __instance, ref bool __result)
            {
                if (__result || !WorldChoice.Active || _world == null || __instance == null || __instance.t == null) return;
                try
                {
                    var g = mainscript.GlobalFromUnityPos(__instance.t.position);
                    __result = GrassLand(g.x, g.z);
                }
                catch (Exception e) { Plugin.Once("tile grass", e); }
            }
        }

        static Color Colour(double x, double z, double height, bool water)
        {
            if (Bands > 0) return BandColour(x);
            var w = _world;
            if (w == null) return new Color(0, 1, 0, 0);
            long t0 = TileProf.Start();
            var bw = w.Regions.Weights(x, z);
            t0 = TileProf.Add(TileProf.ColWeights, t0);
            Color c = default;
            for (int i = 0; i < bw.Count; i++)
            {
                var b = bw.Get(i);
                var pc = b == Biome.Hills ? GameColour(x, z, height)
                       : b == Biome.Forest && ForestGrass ? new Color(0, 1, 0, 1)
                       : b == Biome.Badlands ? Strata(x, z, height, bw)
                       : Palette[(int)b];
                c += pc * (float)bw.Weight(i);
            }
            t0 = TileProf.Add(TileProf.ColPalette, t0);
            // the game grows its grass on a tile only when the tile's colour is exactly (0, 1, 0, 1), and biomes blend
            // over kilometres (a forest 1.6 km inside its region is still 22 % mountains): where the grassy biomes
            // (prairie, and forest with forest grass on) make most of the mix, the ground is pure grass. Its edge is a
            // tile edge, as the game's own grassland ends; the biome number (sand and snow shares) stays the same.
            double grassy = bw.Of(Biome.Prairie) + bw.Of(Biome.Swamp) + (ForestGrass ? bw.Of(Biome.Forest) : 0);
            if (grassy >= 0.6 || (c.r < 0.02f && c.b < 0.02f && c.g > 0.98f && c.a > 0.98f)) c = new Color(0, 1, 0, 1);
            // under water and at the water's edge: mud and sand, never the game's grass (milestone 3)
            double level = water ? w.WaterLevel(x, z) : double.NaN;
            t0 = TileProf.Add(TileProf.ColWaterLevel, t0);
            // (the height given may not be the carved bed: the game also asks for a tile's colour with its road layer's
            // height, which stands over the water, and the tile then grew its grass on a lake bed; so the ground itself)
            if (!double.IsNaN(level)) { height = Math.Min(height, w.Height(x, z, bw)); t0 = TileProf.Add(TileProf.ColHeightAgain, t0); }
            if (!double.IsNaN(level) && height < level + 0.4 && !Core.Water.Frozen(bw))   // (ice: the snowy shore stays snowy)
            {
                var bed = new Color(0.45f, 0f, 0.05f, 0.85f);
                c = Color.Lerp(bed, c, (float)Core.Noise.SmoothStep(level - 0.3, level + 0.4, height));
                if (c.r < 0.02f && c.b < 0.02f && c.g > 0.98f && c.a > 0.98f) c.r = 0.05f;
            }
            // snow on the mountain tops
            double m = bw.Of(Biome.Mountains);
            if (m > 0)
            {
                double line = 520 + 120 * Core.Noise.Fbm(x, z, 3000, 3, 77);
                c.b = Math.Max(c.b, (float)(m * Core.Noise.SmoothStep(line - 60, line + 60, height)));
            }
            // the Extreme Peaks: snow from ~1.15 km, more on the gentler high ground (glaciers, snowfields)
            double e = bw.Of(Biome.ExtremePeaks);
            if (e > 0)
            {
                // above the tree line grey scree (dirt with a little of the snow channel: grey, not the sandy pink of
                // dirt alone, 2026-12-13), then snow
                double bare = e * Core.Noise.SmoothStep(PeaksTreeLine - 100, PeaksTreeLine + 250, height);
                c = Color.Lerp(c, new Color(0, 0.08f, 0.28f, 1), (float)bare);
                double line = 1150 + 200 * Core.Noise.Fbm(x, z, 4000, 3, 79);
                c.b = Math.Max(c.b, (float)(e * Core.Noise.SmoothStep(line - 100, line + 150, height)));
            }
            return c;
        }

        /// The tree line in the Extreme Peaks (m).
        public const double PeaksTreeLine = 1000;

        /// The badlands' strata: horizontal bands by height, each one of a few sediment colours (the sand channel's orange,
        /// a buff, a blue-grey clay from a part of the snow channel, a dark band), picked per band from the seed, a
        /// little wavy across the land. Every colour keeps red over a third, so the game still counts the ground as
        /// desert (BiomeNumber: weather, footsteps). 2026-12-09 in the game: sand against dirt alone looked alike; a
        /// part of the snow channel gives a grey clay that stands out from the sand on a hillside.
        static readonly Color[] StrataSet =
        {
            new Color(1f, 0, 0, 0.2f),        // orange sand
            new Color(0.7f, 0, 0.12f, 0.6f),  // buff
            new Color(0.4f, 0, 0.32f, 0.85f), // blue-grey clay
            new Color(0.5f, 0, 0, 1f),        // dark red-brown
            new Color(0.85f, 0, 0.1f, 0.5f),  // tan
        };

        /// Beside the road the bands come from the land as it stood before the road levelled it (out to StrataRoadM): the
        /// cleared, flat ground there was one band, a flat orange strip along the badlands roads (12-14 playtest).
        public static double StrataRoadM = 90;

        static Color Strata(double x, double z, double height, Core.BiomeWeights bw)
        {
            var w = _world;
            if (w != null && StrataRoadM > 0)
            {
                double rd = w.RoadDistance(x, z);
                if (rd < StrataRoadM)
                {
                    double before = w.Landform(x, z, bw, 1e9);
                    if (!double.IsNaN(before)) height = Core.Noise.Lerp(before, height, Core.Noise.SmoothStep(StrataRoadM * 0.4, StrataRoadM, rd));
                }
            }
            double layer = (height + 3 * Core.Noise.Fbm(x, z, 1200, 2, 91)) / Core.Landforms.BadlandsStep;
            double fl = Math.Floor(layer), f = layer - fl;
            uint seed = (uint)(w != null ? w.Seed : 0);
            Color a = StrataSet[(int)(Core.Noise.Hash((int)fl, 17, seed) % (uint)StrataSet.Length)];
            Color b = StrataSet[(int)(Core.Noise.Hash((int)fl + 1, 17, seed) % (uint)StrataSet.Length)];
            // the shelf (lower part of a step) in its own colour, the change on the riser
            return Color.Lerp(a, b, (float)Core.Noise.SmoothStep(0.6, 0.9, f));
        }

        /// Today's hills keep the game's own colour.
        static Color GameColour(double x, double z, double height)
        {
            var g = _game;
            if (g == null || g.biomeNoises == null || g.biomeNoises.Length < 4) return new Color(0, 1, 0, 0);
            var p = new Vector3d(x, 0, z);
            var n0 = g.biomeNoises[0]; var n1 = g.biomeNoises[1]; var n2 = g.biomeNoises[2]; var n3 = g.biomeNoises[3];
            var sn = g.snowHeightNoise;
            Color c;
            c.r = Mathf.Clamp01((float)n0.Noise(p));
            c.g = Mathf.Clamp01((float)n1.Noise(p));
            c.b = Mathf.Clamp01((float)Math.Max(Mathd.InverseLerp(g.snowMinHeight, g.snowMaxHeight, height + sn.Noise(p)), n2.Noise(p)));
            c.a = Mathf.Clamp01((float)n3.Noise(p));
            return c;
        }

        /// Bands 25 m wide across x, each one pure or mixed channel, to see what the shader makes of them.
        public static Color[] BandSet =
        {
            new Color(1, 0, 0, 0), new Color(0, 1, 0, 0), new Color(0, 0, 1, 0), new Color(0, 0, 0, 1),
            new Color(0, 1, 0, 1), new Color(1, 0, 0, 1), new Color(0, 0, 0, 0), new Color(1, 1, 1, 1),
        };

        static Color BandColour(double x)
        {
            int i = (int)Math.Floor(x / 25.0);
            i %= BandSet.Length; if (i < 0) i += BandSet.Length;
            return BandSet[i];
        }

        /// The game's biome numbers from our colours: snow only where the ground is really snowy (salt flats are
        /// white-ish but desert), desert where there is sand, else grass.
        static int BiomeNumber(Color c, bool snow)
        {
            if (snow && c.b > 0.8f) return 1;
            if (c.r > 0.33f) return 0;
            return 2;
        }
    }
}
