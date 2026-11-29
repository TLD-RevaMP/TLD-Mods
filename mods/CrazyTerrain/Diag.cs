using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Text;
using BepInEx;
using UnityEngine;

namespace CrazyTerrain
{
    /// Unattended check of a build (test copies only): TheLongDrive.exe -ctdiag <new|off|load|ui> (ui: DiagUi) [-ctseed N] [-ctshape "100% x2 Low x0.85"]
    /// Menu: opens the new-game screen, logs its row and screenshots it. new / off: starts a new game with the config's
    /// shape (or -ctshape: intensity, height, roughness, hill width; off: Crazy terrain off, picked on the row) and the seed, writes the terrain layers and height statistics against
    /// the game's own ground, screenshots from the ground and from above, autosaves and quits. load: continues the last
    /// save and writes the same. Results: BepInEx/CrazyTerrain-diag.txt and BepInEx/CrazyTerrain-*.png.
    internal static class Diag
    {
        static string _mode, _shape;
        static int _seed = 12345;
        static int _state;
        static float _at;
        static Vector3d _spawn;
        static string Out => Path.Combine(Paths.BepInExRootPath, "CrazyTerrain-diag.txt");
        static string Png(string what) => Path.Combine(Paths.BepInExRootPath, "CrazyTerrain-" + _mode + "-" + what + ".png");
        static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

        static Diag()
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-ctdiag") _mode = args[i + 1].ToLowerInvariant();
                if (args[i] == "-ctseed") int.TryParse(args[i + 1], out _seed);
                if (args[i] == "-ctshape") _shape = args[i + 1];
            }
        }

        internal static void Log(string s) => Write(s);

        static void Write(string s)
        {
            Plugin.Log.LogInfo("[diag] " + s);
            File.AppendAllText(Out, DateTime.Now.ToString("HH:mm:ss") + " " + s + Environment.NewLine);
        }

        public static void Tick()
        {
            if (_mode == null) return;
            try { Step(); }
            catch (Exception e) { Write("ERROR in step " + _state + ": " + e); _mode = null; Application.Quit(); }
        }

        static void Step()
        {
            float now = Time.realtimeSinceStartup;
            var d = DataFromMenuScript.s;
            switch (_state)
            {
                case 0:   // the main menu is up
                    if (d == null || !d.mainmenu || !menuhandler.isStarted() || gamemodesettingsscript.s == null) return;
                    _state = 1; _at = now + 6f;
                    Write("---- run " + _mode + " seed " + _seed + ", Crazy Terrain " + Plugin.Version);
                    return;
                case 1:
                    if (now < _at) return;
                    if (_mode == "ui") { _state = 200; return; }
                    if (_mode != "load") OpenNewGameScreen();
                    _state = 2; _at = now + 3f;
                    return;
                case 2:
                    if (now < _at) return;
                    Write("new-game rows: " + NewGameUi.Status());
                    ScreenCapture.CaptureScreenshot(Png("menu"));
                    _state = 3; _at = now + 2f;
                    return;
                case 3:
                    if (now < _at) return;
                    if (_mode == "load")
                    {
                        Write("continuing the last save: " + mainscript.GetLastSavePath());
                        menuhandler.s.AutoContinue();
                    }
                    else
                    {
                        if (_mode == "off") NewGameUi.PickIntensity("Off");
                        else if (_shape != null)
                        {
                            // "100% x2 Low x0.85 Some Some Some": intensity, height, roughness, hill width, mountains, cliffs,
                            // canyons, as the mods list's card sets them
                            var f = _shape.Split(' ');
                            if (f.Length == 7)
                            {
                                NewGameUi.PickIntensity(f[0]);
                                Plugin.Height.Value = f[1]; Plugin.Roughness.Value = f[2]; Plugin.Width.Value = f[3];
                                Plugin.Mountains.Value = f[4]; Plugin.Cliffs.Value = f[5]; Plugin.Canyons.Value = f[6];
                            }
                        }
                        d.seed = _seed;
                        Write("new game, crazy terrain " + NewGameUi.Chosen());
                        menuhandler.s.PressedStart();
                    }
                    _state = 4; _at = now + 600f;
                    return;
                case 4:   // in the world
                    if (d != null && !d.mainmenu && mainscript.s != null && mainscript.s.player != null && menuhandler.s != null && menuhandler.s.currentMainMap != null)
                    {
                        _spawn = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
                        try { kaposztaleves.s.settings.god = true; } catch (Exception e) { Write("no god mode: " + e.Message); }   // the test's teleports may drop the player
                        Write($"world loaded: seed {World.Seed}, {World.Source}, crazy terrain {World.Current}; {Terrain.Applied} terrain setting(s) shaped; the player first at {_spawn}");
                        Report(menuhandler.s.currentMainMap);
                        _state = 5; _at = now + 40f;
                    }
                    else if (now > _at) { Write("the world never loaded"); Application.Quit(); _mode = null; }
                    return;
                case 5:
                    if (now < _at) return;
                    var p = mainscript.s.player.transform.position;
                    Write("the player stands at " + mainscript.GlobalFromUnityPos(p) + ", ground there " + menuhandler.s.currentMainMap.terrainGenSettings[0].Height(mainscript.GlobalFromUnityPos(p)).ToString("F1", Ci));
                    ScreenCapture.CaptureScreenshot(Png("ground"));
                    _state = 14; _at = now + 2f;
                    return;
                case 14:   // back to where the world first put the player (by the main road), for the buildings there
                    if (now < _at) return;
                    mainscript.s.player.Teleport(mainscript.UnityPosFromGlobal(_spawn) + Vector3.up * 2f);
                    Write("back at the first spawn " + _spawn);
                    _state = 12; _at = now + 25f;
                    return;
                case 12:
                    if (now < _at) return;
                    RoadsideReport(menuhandler.s.currentMainMap, menuhandler.s.currentMainMap.terrainGenSettings[0]);
                    if (GoToRoadsideBuilding()) { _state = 15; _at = now + 25f; return; }
                    _state = 15;
                    return;
                case 15:
                    if (now < _at) return;
                    if (mainscript.s == null || mainscript.s.player == null) { Write("the player is gone (a fall?)"); _state = 10; return; }
                    GroundCheck();
                    if (AimAtRoadsideBuilding()) { _state = 13; _at = now + 4f; return; }
                    _state = 20;
                    return;
                case 13:
                    if (now < _at) return;
                    ScreenCapture.CaptureScreenshot(Png("roadside"));
                    _state = 20; _at = now + 2f;
                    return;
                case 20:   // the next landform: stand off from it while its ground loads
                    if (now < _at) return;
                    if (_shots.Count == 0) { _state = 6; return; }
                    if (mainscript.s == null || mainscript.s.player == null) { Write("no player for the landform shots"); _state = 10; return; }
                    {
                        var sh = _shots[0];
                        mainscript.s.player.enabled = true;
                        var standG = new Vector3d(sh.Stand.x, menuhandler.s.currentMainMap.terrainGenSettings[0].Height(sh.Stand) + 3.0, sh.Stand.z);
                        mainscript.s.player.Teleport(mainscript.UnityPosFromGlobal(standG));
                        Write($"{sh.Name}: standing at {standG}, looking at {sh.Target}");
                    }
                    _state = 21; _at = now + 22f;
                    return;
                case 21:
                    if (now < _at) return;
                    if (mainscript.s == null || mainscript.s.player == null) { Write("the player is gone (a fall?); no more landform shots"); _state = 10; return; }
                    {
                        var sh = _shots[0];
                        var pl = mainscript.s.player;
                        pl.enabled = false;
                        var from = pl.transform.position + Vector3.up * sh.Up;
                        var rot = Quaternion.LookRotation(mainscript.UnityPosFromGlobal(sh.Target) - from);
                        foreach (var c in new[] { pl.Cam, pl.farCamera })
                        {
                            if (c == null) continue;
                            c.transform.SetParent(null, true);
                            c.transform.SetPositionAndRotation(from, rot);
                        }
                    }
                    _state = 22; _at = now + 4f;
                    return;
                case 22:
                    if (now < _at) return;
                    ScreenCapture.CaptureScreenshot(Png(_shots[0].Name));
                    _shots.RemoveAt(0);
                    _state = 20; _at = now + 2f;
                    return;
                case 6:
                    if (now < _at) return;
                    Look(350f, 35f);
                    _state = 7; _at = now + 10f;
                    return;
                case 7:
                    if (now < _at) return;
                    ScreenCapture.CaptureScreenshot(Png("above"));
                    _state = 8; _at = now + 2f;
                    return;
                case 8:
                    if (now < _at) return;
                    Look(60f, 6f);
                    _state = 9; _at = now + 8f;
                    return;
                case 9:
                    if (now < _at) return;
                    ScreenCapture.CaptureScreenshot(Png("horizon"));
                    _state = 10; _at = now + 2f;
                    return;
                case 10:
                    if (now < _at) return;
                    if (_mode != "load") { savedatascript.s.saveScreen.AutoSave(); Write("autosaved"); }
                    _state = 11; _at = now + 5f;
                    return;
                case 11:
                    if (now < _at) return;
                    Write("done, quitting");
                    _mode = null;
                    Application.Quit();
                    return;
                case 200:   // -ctdiag ui (DiagUi)
                    if (!DiagUi.Step(now)) return;
                    Write("done, quitting");
                    _mode = null;
                    Application.Quit();
                    return;
            }
        }

        /// Every building near the player against the ground it stands on: the terrain tiles' own colliders under its
        /// middle and on a ring around it (its flattened ground's inner radius, at most 8 m). Positive: above the ground.
        static void GroundCheck()
        {
            var map = menuhandler.s.currentMainMap;
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            int n = 0, floating = 0, buried = 0, pois = 0;
            var sb = new StringBuilder();
            var names = new SortedDictionary<string, int>();
            {
                var hits = new StringBuilder();
                foreach (var h in Physics.RaycastAll(mainscript.s.player.transform.position + Vector3.up * 80f, Vector3.down, 400f, ~0, QueryTriggerInteraction.Ignore))
                    hits.Append(' ').Append(h.collider.name).Append('/').Append(LayerMask.LayerToName(h.collider.gameObject.layer)).Append('@').Append(h.point.y.ToString("F1", Ci))
                        .Append(h.collider.GetComponentInParent<newTerrainTileScript>() != null ? "[tile]" : "");
                Write("under the player:" + hits);
            }
            foreach (var pg in map.poiGens)
            {
                if (pg == null) continue;
                foreach (var ch in pg.chunks.Values)
                    foreach (var poi in ch.pois.Values)
                    {
                        if (poi.pobj == null) continue;
                        double dx = poi.pos.x - me.x, dz = poi.pos.z - me.z;
                        if (dx * dx + dz * dz > 600.0 * 600.0) continue;
                        pois++;
                        names[poi.poiName] = names.TryGetValue(poi.poiName, out int c) ? c + 1 : 1;
                        var u = mainscript.UnityPosFromGlobal(poi.pos);
                        float? mid = Ground(u);
                        if (mid == null) continue;
                        n++;
                        float r = 8f;
                        foreach (var a in poi.terrainAligns) r = Math.Min(r, (float)a.minRadius);
                        float ringMax = float.MinValue, ringMin = float.MaxValue;
                        for (int k = 0; k < 8; k++)
                        {
                            float ang = k * Mathf.PI / 4f;
                            var g = Ground(u + new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r));
                            if (g == null) continue;
                            ringMax = Math.Max(ringMax, u.y - g.Value); ringMin = Math.Min(ringMin, u.y - g.Value);
                        }
                        float gap = u.y - mid.Value;
                        bool bad = gap > 0.5f || ringMax > 0.75f, deep = gap < -0.5f;
                        if (bad) floating++;
                        if (deep) buried++;
                        sb.Append(string.Format(Ci, "\n   {0}{1}{2} at {3:F0} m: base {4:F2} above the ground in its middle, ring ({5:F1} m) {6:F2}..{7:F2}",
                            bad ? "FLOATS " : deep ? "BURIED " : "", poi.poiName, poi.alignedToRoad ? " (by a road)" : "", Math.Sqrt(dx * dx + dz * dz),
                            gap, r, ringMin, ringMax));
                    }
            }
            var kinds = new StringBuilder();
            foreach (var kv in names) kinds.Append(' ').Append(kv.Key).Append(" x").Append(kv.Value);
            Write($"ground check: {pois} building(s) within 600 m ({kinds.ToString().Trim()}), {n} over terrain tiles, {floating} with ground under them missing, {buried} sunk:" + sb);
        }

        /// The ground under a point: the highest terrain tile collider there.
        static float? Ground(Vector3 u)
        {
            float? best = null;
            foreach (var h in Physics.RaycastAll(u + Vector3.up * 80f, Vector3.down, 400f, ~0, QueryTriggerInteraction.Ignore))
                if (h.collider != null && h.collider.GetComponentInParent<newTerrainTileScript>() != null && (best == null || h.point.y > best.Value)) best = h.point.y;
            return best;
        }

        /// The player 40 m from the nearest building beside a road (any distance), so the detailed ground there loads.
        static bool GoToRoadsideBuilding()
        {
            var map = menuhandler.s.currentMainMap;
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            poiGenScript.poiClass best = null; double bestD = double.MaxValue;
            foreach (var pg in map.poiGens)
            {
                if (pg == null) continue;
                foreach (var ch in pg.chunks.Values)
                    foreach (var poi in ch.pois.Values)
                    {
                        if (!poi.alignedToRoad || poi.poiName.StartsWith("haz")) continue;
                        double dx = poi.pos.x - me.x, dz = poi.pos.z - me.z, d = dx * dx + dz * dz;
                        if (d < bestD) { bestD = d; best = poi; }
                    }
            }
            if (best == null) { Write("no building beside a road anywhere yet"); return false; }
            var stand = best.pos + new Vector3d(40, 0, 0);
            stand.y = map.terrainGenSettings[0].Height(stand) + 3.0;
            mainscript.s.player.enabled = true;
            mainscript.s.player.Teleport(mainscript.UnityPosFromGlobal(stand));
            Write($"to {best.poiName} at {best.pos} ({Math.Sqrt(bestD):F0} m away; the raw ground there {map.terrainGenSettings[0].Height(best.pos):F1} m)");
            return true;
        }

        /// The camera 22 m from the nearest building set beside a road (bus stops, petrol stations), looking at it.
        static bool AimAtRoadsideBuilding()
        {
            var map = menuhandler.s.currentMainMap;
            var pl = mainscript.s.player;
            var me = mainscript.GlobalFromUnityPos(pl.transform.position);
            poiGenScript.poiClass best = null; double bestD = double.MaxValue;
            foreach (var pg in map.poiGens)
            {
                if (pg == null) continue;
                foreach (var ch in pg.chunks.Values)
                    foreach (var poi in ch.pois.Values)
                    {
                        if (poi.pobj == null || !poi.alignedToRoad || poi.poiName.StartsWith("haz")) continue;
                        double dx = poi.pos.x - me.x, dz = poi.pos.z - me.z, d = dx * dx + dz * dz;
                        if (d < bestD) { bestD = d; best = poi; }
                    }
            }
            if (best == null || bestD > 600.0 * 600.0) { Write("no building beside a road within 600 m"); return false; }
            var u = mainscript.UnityPosFromGlobal(best.pos);
            var side = Quaternion.Euler(best.rot) * Vector3.forward;
            side.y = 0f; if (side.sqrMagnitude < 0.01f) side = Vector3.forward;
            var from = u - side.normalized * 22f + Vector3.up * 5f;
            pl.enabled = false;
            var rot = Quaternion.LookRotation(u + Vector3.up * 1.5f - from);
            foreach (var c in new[] { pl.Cam, pl.farCamera })
            {
                if (c == null) continue;
                c.transform.SetParent(null, true);
                c.transform.SetPositionAndRotation(from, rot);
            }
            Write($"camera on {best.poiName} at {best.pos} ({Math.Sqrt(bestD):F0} m away)");
            return true;
        }

        /// The game's new-game screen: the menu window that holds the game-mode settings.
        static void OpenNewGameScreen()
        {
            var m = menuhandler.s;
            var g = gamemodesettingsscript.s;
            for (int i = 0; i < m.menuWindows.Count; i++)
                foreach (var o in m.menuWindows[i].objs)
                    if (o != null && g != null && g.transform.IsChildOf(o.transform))
                    {
                        Write("the new-game screen is menu window " + i);
                        m.OpenMenuWindow(i);
                        return;
                    }
            Write("no menu window holds the game-mode settings");
        }

        /// The camera this far above the player's head, looking along +z (the main road) this far down. The distant
        /// terrain has a camera of its own (farCamera): it goes along.
        static void Look(float up, float pitch)
        {
            var pl = mainscript.s.player;
            var cam = pl.Cam;
            if (cam == null) return;
            pl.enabled = false;   // stop the controller from moving the camera back
            var pos = pl.transform.position + Vector3.up * (1.7f + up);
            var rot = Quaternion.Euler(pitch, 0f, 0f);
            foreach (var c in new[] { cam, pl.farCamera })
            {
                if (c == null) continue;
                c.transform.SetParent(null, true);
                c.transform.SetPositionAndRotation(pos, rot);
            }
        }

        /// The terrain layers of every terrain setting of the map (as the map has them, before the shape) and the
        /// ground's statistics with the shape against the game's own, around the start.
        static void Report(mapSettingScript map)
        {
            var sb = new StringBuilder();
            var all = new List<terrainGenSettings>();
            foreach (var s in map.terrainGenSettings) if (s != null && !all.Contains(s)) all.Add(s);
            foreach (var g in map.terrainGen) if (g != null && g.setting != null && !all.Contains(g.setting)) all.Add(g.setting);
            foreach (var s in all)
            {
                sb.Append("\n== terrain setting '").Append(s.name).Append("' (list index ").Append(map.terrainGenSettings.IndexOf(s)).Append(") used by:");
                foreach (var g in map.terrainGen)
                    if (g != null && g.setting == s)
                        sb.Append(' ').Append(g.name).Append(g.isDistantTerrain ? "[distant" : "[near").Append(" tile ").Append(g.tileSize.ToString("0", Ci)).Append(" res ").Append(g.resolution).Append(" reach ").Append(g.drawDistance.ToString("0", Ci)).Append(']');
                sb.Append("\n   snow ").Append(s.snowMinHeight.ToString("0.#", Ci)).Append("..").Append(s.snowMaxHeight.ToString("0.#", Ci)).Append(" snowHeightNoise ").Append(Layer(s.snowHeightNoise));
                var orig = Terrain.OriginalNoises(s);
                for (int i = 0; i < orig.Length; i++)
                {
                    sb.Append("\n   [").Append(i).Append("] mask ").Append(Layer(orig[i].maskNoise))
                      .Append("\n       warp dir ").Append(Layer(orig[i].deformNoiseDir)).Append(" str ").Append(Layer(orig[i].deformNoiseStr));
                    if (orig[i].noises != null)
                        for (int j = 0; j < orig[i].noises.Length; j++) sb.Append("\n       layer ").Append(j).Append(' ').Append(Layer(orig[i].noises[j]));
                }
                sb.Append("\n   now ").Append(s.terrainNoises.Length).Append(" layer group(s)");
            }
            Write("terrain layers:" + sb);

            var crazy = map.terrainGenSettings[0];
            var plain = Vanilla(crazy, map);
            var start = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            Write("around the start " + start + ", 4 km square, 50 m grid:");
            Write("  game's terrain: " + Stats(plain, start, 4000, 50));
            Write("  this world:     " + Stats(crazy, start, 4000, 50));
            Write("  fine (1 km, 10 m), game's: " + Stats(plain, start, 1000, 10));
            Write("  fine (1 km, 10 m), world:  " + Stats(crazy, start, 1000, 10));
            LandformReport(crazy, start);
        }

        sealed class Shot { public string Name; public Vector3d Target, Stand; public float Up; }
        static readonly List<Shot> _shots = new List<Shot>();

        /// Each landform of the world: how much of a 12 km square it covers, its strongest point near the start (a
        /// screenshot goes there), and how far a road's height differs from the ground's there.
        static void LandformReport(terrainGenSettings s, Vector3d c)
        {
            _shots.Clear();
            var names = new[] { "", "bumps", "mountains", "cliffs", "canyons" };
            for (int i = 0; i < s.terrainNoises.Length; i++)
            {
                var g = s.terrainNoises[i];
                int kind = Landforms.KindOf(g);
                if (kind == 0) continue;
                int on = 0, all = 0; double best = 0; Vector3d at = c;
                const double size = 12000, step = 100;
                for (double x = -size / 2; x <= size / 2; x += step)
                    for (double z = -size / 2; z <= size / 2; z += step)
                    {
                        var p = new Vector3d(c.x + x, 0, c.z + z);
                        double v = g.Noise(p);
                        all++;
                        if (Math.Abs(v) > 5.0) on++;
                        if (Math.Abs(v) > Math.Abs(best) && Math.Abs(x) < 4000 && Math.Abs(z) < 4000) { best = v; at = p; }
                    }
                double road = Landforms.RoadHeight(s, at), ground = s.Height(at);
                Write(string.Format(Ci, "  {0}: {1:P0} of 12 km square over 5 m; strongest near the start {2:F0} m at ({3:F0}, {4:F0}); there the ground {5:F0} m, a road would be at {6:F0} m",
                    names[kind], (double)on / all, best, at.x, at.z, ground, road));
                if (kind >= 2)
                {
                    at.y = ground;
                    // look from a stand-off point: mountains from farther and higher
                    double off = kind == 2 ? 900 : 260;
                    _shots.Add(new Shot { Name = names[kind], Target = at, Stand = new Vector3d(at.x - off, 0, at.z - off * 0.6), Up = kind == 2 ? 120f : 45f });
                }
            }
        }

        /// Buildings beside a road stand at the road's height, set back from it. The detailed ground near the player is
        /// flattened under them; the distant terrain shows the raw ground, so there they float or sink by this much.
        static void RoadsideReport(mapSettingScript map, terrainGenSettings s)
        {
            int n = 0; double sum = 0, worst = 0; string worstName = "";
            foreach (var pg in map.poiGens)
            {
                if (pg == null) continue;
                foreach (var ch in pg.chunks.Values)
                    foreach (var poi in ch.pois.Values)
                    {
                        if (!poi.alignedToRoad) continue;
                        double d = poi.pos.y - s.Height(poi.pos);
                        n++; sum += Math.Abs(d);
                        if (Math.Abs(d) > Math.Abs(worst)) { worst = d; worstName = poi.poiName + " at " + poi.pos; }
                    }
            }
            Write(string.Format(Ci, "roadside buildings against the raw ground: {0}, mean {1:F1} m, worst {2:F1} m ({3})", n, n > 0 ? sum / n : 0, worst, worstName));
        }

        static string Layer(terrainGenSettings.noiseSetting n) =>
            n.freq == 0f ? "none" : string.Format(Ci, "{0}{1} freq {2:0.##} ampl {3:0.###} cov {4:0.##} trans {5:0.##} oct {6} lac {7:0.##} pers {8:0.##}",
                n.nf, n.inverse ? " inverse" : "", n.freq, n.ampl, n.coverage, n.transition, n.octaves, n.lacunarity, n.persistence);

        /// The map's ground as the game makes it: a copy of the setting with the map's own layers, seeded as the game seeds
        /// them, never shaped. Never a live Unity object: Height only reads its fields.
        static terrainGenSettings Vanilla(terrainGenSettings s, mapSettingScript map)
        {
            var t = (terrainGenSettings)FormatterServices.GetUninitializedObject(typeof(terrainGenSettings));
            Terrain.CopyOriginal(s, t);
            t.biomeNoises = Terrain.Copy(s.biomeNoises);
            Terrain.Bypass = true;
            try { t.FStart(map); }
            finally { Terrain.Bypass = false; }
            return t;
        }

        static string Stats(terrainGenSettings s, Vector3d c, double size, double step)
        {
            int n = (int)(size / step) + 1;
            var h = new double[n, n];
            double min = double.MaxValue, max = double.MinValue, sum = 0, sum2 = 0;
            int snow = 0, desert = 0;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    var p = new Vector3d(c.x - size / 2 + i * step, 0, c.z - size / 2 + j * step);
                    double v = s.Height(p);
                    h[i, j] = v; sum += v; sum2 += v * v;
                    if (v < min) min = v;
                    if (v > max) max = v;
                    if ((i & 3) == 0 && (j & 3) == 0)
                    {
                        int b = s.GetBiomeInt(s.Biome(p, v));
                        if (b == 1) snow++; else if (b == 0) desert++;
                    }
                }
            var slopes = new List<double>();
            for (int i = 0; i + 1 < n; i++)
                for (int j = 0; j + 1 < n; j++)
                {
                    double dx = (h[i + 1, j] - h[i, j]) / step, dz = (h[i, j + 1] - h[i, j]) / step;
                    slopes.Add(Math.Atan(Math.Sqrt(dx * dx + dz * dz)) * 180 / Math.PI);
                }
            slopes.Sort();
            double mean = sum / (n * n), sd = Math.Sqrt(Math.Max(0, sum2 / (n * n) - mean * mean));
            int biomes = ((n + 3) / 4) * ((n + 3) / 4);
            return string.Format(Ci, "height {0:F0}..{1:F0} m (range {2:F0}, mean {3:F0}, sd {4:F1}); slope median {5:F1}°, 90% {6:F1}°, max {7:F1}°; snow {8:P0}, desert {9:P0}",
                min, max, max - min, mean, sd, slopes[slopes.Count / 2], slopes[slopes.Count * 9 / 10], slopes[slopes.Count - 1],
                (double)snow / biomes, (double)desert / biomes);
        }
    }
}
