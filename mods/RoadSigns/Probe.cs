using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using RoadSigns.Core;
using UnityEngine;

namespace RoadSigns
{
    /// Checks for the plan's M0, called through TLD Revamp's debug bridge (`call RoadSigns.Probe.<name> ...`).
    public static class Probe
    {
        static readonly CultureInfo Ic = CultureInfo.InvariantCulture;
        static string N(double v) => double.IsNaN(v) || double.IsInfinity(v) ? "null" : v.ToString("R", Ic);
        static string Js(string s) => s == null ? "null" : "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        /// Every place generator of the map (its settings, and which buildings it can make, per kind: by the main road,
        /// by a side road, away from roads; for every biome and per biome), the road generators' settings, and for every
        /// building it names: its prefab, its distance from the road, and its item spawners' census (each category or
        /// item's expected count: its weight's share of the spawner times the spawner's chance, summed over the
        /// building). Written to BepInEx/tldrevamp-evidence/roadsigns-dump.json.
        public static string Dump()
        {
            var map = menuhandler.s != null ? menuhandler.s.currentMainMap : null;
            if (map == null) return "no map";
            var sb = new StringBuilder("{\"seed\":" + map.seed + ",\"roadGens\":[");
            sb.Append(string.Join(",", (map.roadGens ?? new List<roadGenScript>()).Where(g => g != null).Select(g =>
                "{\"main\":" + B(g.hasMainRoad) + ",\"side\":" + B(g.hasSideRoad) + ",\"chunkSize\":" + N(g.chunkSize) + ",\"innerChunkSize\":" + N(g.innerChunkSize) +
                ",\"minDots\":" + g.minDotCount + ",\"maxDots\":" + g.maxDotCount + ",\"emptySideRoadChance\":" + N(g.emptySideRoadChance) +
                ",\"marginPercent\":" + N(g.marginPercent) + ",\"minDistPercent\":" + N(g.minDistPercent) + ",\"chunkDist\":" + g.chunkDist + "}")));
            sb.Append("],\"poiGens\":[");
            var ids = new SortedSet<int>();
            bool first = true;
            foreach (var p in map.poiGens ?? new List<poiGenScript>())
            {
                if (p == null) continue;
                if (!first) sb.Append(','); first = false;
                sb.Append("{\"name\":" + Js(p.name) + ",\"index\":" + p.index + ",\"chunkSize\":" + N(p.chunkSize) + ",\"minCount\":" + p.minCount + ",\"maxCount\":" + p.maxCount +
                          ",\"minDistBetween\":" + N(p.minDistBetween) + ",\"mainChance\":" + N(p.mainRoadPOIChance) + ",\"sideChance\":" + N(p.sideRoadPOIChance) + ",\"farChance\":" + N(p.farPOIChance) +
                          ",\"roadAffects\":" + B(p.roadAffects) + ",\"genNearRoad\":" + B(p.genNearRoad) + ",\"genDistant\":" + B(p.genDistant) + ",\"round\":" + N(p.round) +
                          ",\"roadgen\":" + B(p.roadgen != null) + ",\"all\":" + Kinds(p.allbiomes, ids) + ",\"biomes\":[");
                sb.Append(string.Join(",", (p.biomes ?? new List<poiGenScript.perBiomeClass>()).Select(b => Kinds(b, ids))));
                sb.Append("]}");
            }
            sb.Append("],\"buildings\":[");
            first = true;
            foreach (int id in ids)
            {
                var prefab = itemdatabase.s.Building(id);
                if (!first) sb.Append(",\n"); first = false;
                string name = Enum.IsDefined(typeof(itemdatabase.b), id) ? ((itemdatabase.b)id).ToString() : id.ToString(Ic);
                var poi = prefab != null ? prefab.GetComponent<poiScript>() : null;
                sb.Append("{\"id\":" + id + ",\"enum\":" + Js(name) + ",\"prefab\":" + Js(prefab != null ? prefab.name : null) +
                          ",\"roadMin\":" + N(poi != null ? poi.roadMinDist : double.NaN) + ",\"roadMax\":" + N(poi != null ? poi.roadMaxDist : double.NaN) +
                          ",\"census\":" + Census(prefab) + "}");
            }
            sb.Append("]}");
            var dir = Path.Combine(Paths.BepInExRootPath, "tldrevamp-evidence");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "roadsigns-dump.json");
            File.WriteAllText(path, sb.ToString());
            return $"{(map.poiGens ?? new List<poiGenScript>()).Count} place generators, {ids.Count} buildings: {path}";
        }

        static string B(bool b) => b ? "true" : "false";

        static string Kinds(poiGenScript.perBiomeClass c, SortedSet<int> ids)
        {
            if (c == null) return "null";
            string L(List<itemdatabase.b> l) { if (l == null) return "[]"; foreach (var x in l) ids.Add((int)x); return "[" + string.Join(",", l.Select(x => ((int)x).ToString(Ic))) + "]"; }
            return "{\"main\":" + L(c.poisMainRoad) + ",\"side\":" + L(c.poisSideRoad) + ",\"far\":" + L(c.poisFar) + "}";
        }

        /// A prefab's item spawners: the expected count of each category or item (a spawner's weights as shares, times
        /// its chance to spawn; a prefab's spawners have not spawned yet, so their chances are still weights).
        static string Census(GameObject prefab)
        {
            if (prefab == null) return "null";
            var sums = new Dictionary<string, double>();
            int spawners = 0;
            foreach (var s in prefab.GetComponentsInChildren<newRandomStuffSpawnScript>(true))
            {
                if (s.items == null || s.items.Length == 0 || s.dontSpawn) continue;
                double tot = 0;
                var w = new double[s.items.Length];
                for (int i = 0; i < s.items.Length; i++) { w[i] = Math.Max(0, s.items[i].chance == 0 ? 1 : s.items[i].chance); tot += w[i]; }
                if (tot <= 0) continue;
                spawners++;
                for (int i = 0; i < s.items.Length; i++)
                {
                    var it = s.items[i];
                    string key = (it.isitem ? "i:" : "k:") + (it.G != null ? "G:" + it.G.name : it.prefab);
                    sums.TryGetValue(key, out var v);
                    sums[key] = v + w[i] / tot * Mathf.Clamp01(s.chanceToSpawn);
                }
            }
            return "{\"spawners\":" + spawners + ",\"expect\":{" + string.Join(",", sums.OrderByDescending(x => x.Value).Select(x => Js(x.Key) + ":" + N(Math.Round(x.Value, 3)))) + "}}";
        }
    
        // ------------------------------------------------------------------ signs (B1)

        /// The signs around the player: index, where, what each says or why it isn't built yet.
        public static string SignList()
        {
            var sb = new StringBuilder("{\"graph\":{\"chunks\":" + AtlasGraph.Chunks + ",\"links\":" + AtlasGraph.Links + ",\"places\":" + AtlasGraph.Places +
                "},\"tickMs\":" + N(Signs.LastTickMs) + ",\"tickMsMax\":" + N(Signs.MaxTickMs) + ",\"buildMsMax\":" + N(Signs.MaxBuildMs) +
                ",\"buildMsMean\":" + N(Signs.Builds > 0 ? Signs.BuildMsSum / Signs.Builds : 0) + ",\"builds\":" + Signs.Builds + ",\"walkMsMax\":" + N(Signs.MaxStepMs[0]) + ",\"noise\":\"" + Signs.NoiseOver1 + " of " + Signs.NoiseCount + " over 1 ms, max " + Signs.NoiseMax.ToString("F2") + (Signs.NoiseAlloc ? " (allocating)" : "") + ", gc " + (UnityEngine.Scripting.GarbageCollector.isIncremental ? "incremental" : "whole") + " " + UnityEngine.Scripting.GarbageCollector.GCMode + "\"" + ",\"cpu\":\"steps over 1 ms: " + Signs.SlowSwitched + " switched, " + Signs.SlowClean + " clean (cpu " + Signs.SlowCpuMs.ToString("F1") + " of " + Signs.SlowWallMs.ToString("F1") + " ms wall); under: " + Signs.FastSwitched + " switched, " + Signs.FastClean + " clean; noise over: " + Signs.NoiseSlowSwitched + "/" + Signs.NoiseSlowClean + ", under: " + Signs.NoiseFastSwitched + "/" + Signs.NoiseFastClean + "\"" + ",\"kindsOver1\":\"" + string.Join(" ", Signs.KindOver1) + " of " + string.Join(" ", Signs.KindCount) + "\"" + ",\"modelMsMax\":" + N(Signs.MaxStepMs[3]) + ",\"placeMsMax\":" + N(Signs.MaxStepMs[4]) + ",\"pictureMsMax\":" + N(Signs.MaxStepMs[1]) + ",\"postMsMax\":" + N(Signs.MaxStepMs[2]) + ",\"addMsMax\":" + N(AtlasGraph.MaxAddMs) + ",\"buildMsMaxNoGc\":" + N(Signs.MaxBuildNoGcMs) + ",\"tickMsMaxNoGc\":" + N(Signs.MaxTickNoGcMs) + ",\"gcSteps\":" + Signs.GcSteps + ",\"slow\":" + Js(string.Join("; ", Signs.SlowLog)) + ",\"drawn\":" + SignArt.Drawn + ",\"reused\":" + SignArt.Reused + ",\"buildsOver1ms\":" + Signs.Over1 + ",\"buildsOver4ms\":" + Signs.Over4 +
                ",\"ticks\":" + Signs.Ticks + ",\"ticksOver1ms\":" + Signs.TickOver1 + ",\"ticksOver4ms\":" + Signs.TickOver4 + ",\"signs\":[");
            int i = 0;
            foreach (var x in Signs.All.Values)
            {
                if (i > 0) sb.Append(',');
                var m = x.Model;
                sb.Append("{\"i\":" + i++ + ",\"kind\":" + Js(x.Kind == Signs.SignKind.Junction ? "junction" : x.Kind == Signs.SignKind.Big ? "big" : "mouth") + ",\"built\":" + B(x.Go != null) + ",\"why\":" + Js(x.Why) + ",\"g\":[" + N(x.Gx) + "," + N(x.Gz) + "]" + (x.Walk != null ? ",\"rid\":\"" + x.Walk.Id.Item1 + "_" + x.Walk.Id.Item2 + "\"" : ""));
                if (m != null)
                    sb.Append(",\"route\":" + Js(m.Route) + ",\"end\":" + Js(m.End.ToString()) + ",\"km\":" + N(Math.Round(m.Length, 2)) + ",\"save\":" + N(Math.Round(m.Saving, 2)) +
                              ",\"next\":" + N(Math.Round(m.NextJunction, 2)) + ",\"endsAt\":" + Js(m.EndsAt) + ",\"places\":[" + m.Fuel + "," + m.Shops + "," + m.Workshops + "," + m.Houses + "," + m.Water + "],\"loop\":[" + B(x.Walk != null && Signs.Face(x, true).Loop) + "," + B(x.Walk != null && Signs.Face(x, false).Loop) + "]" +
                              (x.Kind == Signs.SignKind.Junction ? ",\"junction\":true,\"turn\":" + m.Turn + ",\"backKm\":" + N(Math.Round(m.Length, 2)) + ",\"at\":" + Js(x.At.ToString(Ic)) + ",\"approach\":" + Js(x.Approach.Key.Item1 + "_" + x.Approach.Key.Item2) + ",\"out\":" + Js(x.Out.Key.Item1 + "_" + x.Out.Key.Item2) + ",\"turnDeg\":" + N(Math.Round(x.TurnDeg, 1)) + ",\"dir\":[" + N(Math.Round(x.Dir.x, 3)) + "," + N(Math.Round(x.Dir.z, 3)) + "]" : ""));
                sb.Append('}');
            }
            return sb.Append("]}").ToString();
        }

        /// Side-road intersection signs the graph knows (kind junction), nearest the player first: up to `max` as
        /// x,z,backKm,turn,built (turn -1 left, 0 straight, +1 right from the approach), plus their approach/out keys.
        public static string Junctions(int max)
        {
            if (mainscript.s?.player == null) return "[]";
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            var list = new List<(double d, Signs.Sign s)>();
            foreach (var s in Signs.All.Values)
            {
                if (s.Kind != Signs.SignKind.Junction || !s.HasPos) continue;
                double d = Math.Sqrt((s.Gx - me.x) * (s.Gx - me.x) + (s.Gz - me.z) * (s.Gz - me.z));
                list.Add((d, s));
            }
            list.Sort((a, b) => a.d.CompareTo(b.d));
            var sb = new StringBuilder("[");
            for (int i = 0; i < list.Count && i < max; i++)
            {
                var x = list[i].s;
                if (i > 0) sb.Append(',');
                sb.Append("{\"i\":" + i + ",\"dist\":" + N(Math.Round(list[i].d)) + ",\"g\":[" + N(Math.Round(x.Gx, 1)) + "," + N(Math.Round(x.Gz, 1)) + "]" +
                          ",\"backKm\":" + N(Math.Round(x.BackM / 1000.0, 2)) + ",\"turnDeg\":" + N(Math.Round(x.TurnDeg, 1)) + ",\"turn\":" + (x.Model != null ? x.Model.Turn : 0) +
                          ",\"built\":" + B(x.Go != null) + ",\"why\":" + Js(x.Why) + ",\"approach\":" + Js(x.Approach != null ? x.Approach.Key.Item1 + "_" + x.Approach.Key.Item2 : null) + ",\"out\":" + Js(x.Out != null ? x.Out.Key.Item1 + "_" + x.Out.Key.Item2 : null) + "}");
            }
            return sb.Append(']').ToString();
        }

        /// Side-road junctions in the loaded graph, nearest the player first: up to `max` as x,z,backKm,ways (how many
        /// intersection boards the junction plans). Useful for finding one to teleport to.
        public static string JunctionSpots(int max)
        {
            var g = AtlasGraph.Graph;
            if (g == null || mainscript.s?.player == null) return "[]";
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            TLDRevamp.Multiplayer.RoadAtlas.ChunkAt(me.x, me.z, out int pi, out int pj);
            var list = new List<(double d, double x, double z, double back, int ways)>();
            var ways = new List<JunctionWay>();
            for (int a = -1; a <= 1; a++)
                for (int b = -1; b <= 1; b++)
                {
                    int ci = pi + a, cj = pj + b;
                    if (!g.HasChunk(ci, cj)) continue;
                    foreach (var n in g.NodesIn(ci, cj))
                    {
                        if (g.OnMain(n) || !g.Pos(n, out double x, out double z)) continue;
                        double d = Math.Sqrt((x - me.x) * (x - me.x) + (z - me.z) * (z - me.z));
                        if (Routes.JunctionWays(g, n, ways, out _, out _) && ways.Count > 0)
                            list.Add((d, x, z, ways[0].Distance / 1000.0, ways.Count));
                    }
                }
            list.Sort((p, q) => p.d.CompareTo(q.d));
            var sb = new StringBuilder("[");
            for (int i = 0; i < list.Count && i < max; i++)
                sb.Append((i > 0 ? "," : "") + "[" + N(Math.Round(list[i].x, 1)) + "," + N(Math.Round(list[i].z, 1)) + "," + N(Math.Round(list[i].back, 2)) + "," + list[i].ways + "," + N(Math.Round(list[i].d)) + "]");
            return sb.Append(']').ToString();
        }

        /// Side-road mouths on the main road the graph knows, nearest the player first: up to `max` as x,z (and how many
        /// side roads leave there).
        public static string Mouths(int max)
        {
            var g = AtlasGraph.Graph;
            if (g == null || mainscript.s?.player == null) return "no graph";
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            var list = new List<(double d, double x, double z, int n)>();
            foreach (var kv in AtlasGraph.MainNodes)
                foreach (var node in kv.Value)
                {
                    if (!g.Complete(node, out _) || !g.Pos(node, out double x, out double z)) continue;
                    int side = 0; foreach (var l in g.At(node)) if (!l.Main) side++;
                    if (side > 0) list.Add((Math.Sqrt((x - me.x) * (x - me.x) + (z - me.z) * (z - me.z)), x, z, side));
                }
            list.Sort((a, b) => a.d.CompareTo(b.d));
            var sb = new StringBuilder("[");
            for (int i = 0; i < list.Count && i < max; i++) sb.Append((i > 0 ? "," : "") + "[" + N(Math.Round(list[i].x, 1)) + "," + N(Math.Round(list[i].z, 1)) + "," + list[i].n + "," + N(Math.Round(list[i].d)) + "]");
            return sb.Append("]").ToString();
        }

        /// The world saved under `name` with the game's own save screen (as a player saving), and whether our side file
        /// is there.
        public static string SaveWorld(string name)
        {
            var screen = savedatascript.s != null ? savedatascript.s.saveScreen : null;
            if (screen == null) screen = UnityEngine.Object.FindObjectOfType<newSaveScreenScript>(true);
            if (screen == null) return "no save screen";
            screen.Save(new savedata(savedatascript.s.data), mainscript.s.menuBackGroundSaveSprite, name, false);
            var path = pathscript.SaveDataName(name);
            return "{\"saved\":" + Js(path) + ",\"side\":" + B(File.Exists(path + RouteNumbers.Ext)) + ",\"numbers\":" + RouteNumbers.Describe() + "}";
        }

        /// The time of day as a part of the game's day + night (0 the day's start, 0.5ish dusk, 0.75 deep night).
        public static string TimeOfDay(float f)
        {
            var n = napszakvaltakozas.s;
            if (n == null) return "no day cycle";
            float target = Mathf.Repeat(f, 1f) * (n.dt + n.nt);
            n.tekeres += target - n.t;
            return $"t {n.t:F0} -> {target:F0} of {n.dt + n.nt:F0}; daylight {Retro.Daylight():F2}";
        }

        /// The headlights of the car nearest the player to `state` (the game's own SwitchState; 0 off).
        public static string Headlights(int state)
        {
            var car = NearestCar(mainscript.s.player.transform.position);
            if (car == null) return "no car";
            // the car's own light switch: its Update sets every headlight from it each frame
            if (car.lightUsable == null) return "no light switch on " + car.name;
            car.lightUsable.UpdTurnState(state, false);
            return $"light switch of {car.name} to {car.lightUsable.currentTurnState}; lights seen {Retro.LightCount}";
        }

        static carscript NearestCar(Vector3 at)
        {
            carscript best = null; float bd = float.MaxValue;
            foreach (var c in UnityEngine.Object.FindObjectsOfType<carscript>()) { float d = (c.transform.position - at).sqrMagnitude; if (d < bd) { bd = d; best = c; } }
            return best;
        }

        /// A night picture of the nearest sign from the driver's seat of the nearest car, put `dist` m before the sign on
        /// the main road (right lane, `side` which way), facing along the road, its headlights as they are.
        public static string NightShot(double gx, double gz, string name, float dist, int side)
        {
            var x = Nearest(gx, gz);
            if (x == null || x.Go == null) return "no built sign";
            if (!MainNear(x.Gx, x.Gz, out double qx, out double qz, out double tx, out double tz)) return "no main road near the sign";
            if (side < 0) { tx = -tx; tz = -tz; }
            double ex = qx - tx * dist + tz * 2.0, ez = qz - tz * dist - tx * 2.0;
            var up = mainscript.UnityPosFromGlobal(new Vector3d(ex, 0, ez));
            if (!Physics.Raycast(new Vector3(up.x, 3000f, up.z), Vector3.down, out var hit, 6000f, ~0, QueryTriggerInteraction.Ignore)) return "ground not loaded";
            var car = NearestCar(mainscript.s.player.transform.position);
            if (car == null) return "no car";
            var fwd = new Vector3((float)tx, 0, (float)tz);
            var rb = car.GetComponent<Rigidbody>();
            if (rb != null) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; rb.isKinematic = true; }
            car.transform.SetPositionAndRotation(hit.point + Vector3.up * 0.9f, Quaternion.LookRotation(fwd, Vector3.up));
            Physics.SyncTransforms();
            var eye = car.transform.position + Vector3.up * 0.55f - car.transform.right * 0.35f + car.transform.forward * 0.1f;
            var plate = x.Plate != null ? x.Plate.transform.position : x.Go.transform.position + Vector3.up * 2.5f;
            var look = Vector3.Lerp(eye + fwd * 30f, plate, 0.6f);
            return Shoot("roadsigns_" + name, eye, look) + $" (retro max {Retro.LastMax:F2}, daylight {Retro.LastDay:F2})";
        }

        /// Retro's view of the nearest car's lights and the sign nearest (gx, gz): every Light under the car's
        /// headlightscripts (type, on, intensity, range, cone) and, for the plate, its beam / facing / return / distance.
        public static string RetroDebug(double gx, double gz)
        {
            var car = NearestCar(mainscript.s.player.transform.position);
            if (car == null) return "no car";
            var x = Nearest(gx, gz);
            var sb = new StringBuilder("{\"car\":" + Js(car.name) + ",\"daylight\":" + N(Retro.Daylight()) + ",\"lights\":[");
            var cam = mainscript.s.player.Cam != null ? mainscript.s.player.Cam.transform.position : mainscript.s.player.transform.position;
            bool first = true;
            foreach (var L in car.GetComponentsInChildren<Light>(true))
            {
                if (!first) sb.Append(','); first = false;
                sb.Append("{\"name\":" + Js(L.name) + ",\"type\":" + Js(L.type.ToString()) + ",\"on\":" + B(L.isActiveAndEnabled) + ",\"i\":" + N(L.intensity) +
                          ",\"range\":" + N(L.range) + ",\"spot\":" + N(L.spotAngle) + ",\"head\":" + B(L.GetComponentInParent<headlightscript>() != null));
                if (x?.Plate != null)
                {
                    var p = x.Plate.transform.position; var to = p - L.transform.position; var dir = to.normalized;
                    sb.Append(",\"dist\":" + N(to.magnitude) + ",\"off\":" + N(Vector3.Angle(L.transform.forward, dir)) + ",\"facing\":" + N(Mathf.Abs(Vector3.Dot(x.Plate.transform.forward, dir))) +
                              ",\"ret\":" + N(Vector3.Angle(-dir, (cam - p).normalized)));
                }
                sb.Append('}');
            }
            return sb.Append("],\"retroMax\":" + N(Retro.LastMax) + ",\"seen\":" + Retro.LightCount + "}").ToString();
        }

        /// The main road's point nearest (x, z) and its direction there.
        static bool MainNear(double sx, double sz, out double qx, out double qz, out double tx, out double tz)
        {
            double best = double.MaxValue; qx = qz = 0; tx = 0; tz = 1;
            var g = AtlasGraph.Graph;
            TLDRevamp.Multiplayer.RoadAtlas.ChunkAt(sx, sz, out int ci, out int cj);
            for (int a = ci - 1; a <= ci + 1; a++)
                for (int b = cj - 1; b <= cj + 1; b++)
                    if (AtlasGraph.MainNodes.TryGetValue((a, b), out var mains))
                        foreach (var node in mains)
                            foreach (var l in g.At(node))
                            {
                                if (!l.Main) continue;
                                var p = l.Path;
                                for (int k = 2; k < p.Length; k += 2)
                                {
                                    double ax = p[k - 2], az = p[k - 1], bx = p[k], bz = p[k + 1], ddx = bx - ax, ddz = bz - az, l2 = ddx * ddx + ddz * ddz;
                                    if (l2 <= 0) continue;
                                    double t = Math.Max(0, Math.Min(1, ((sx - ax) * ddx + (sz - az) * ddz) / l2));
                                    double px = ax + ddx * t, pz = az + ddz * t, d = (px - sx) * (px - sx) + (pz - sz) * (pz - sz);
                                    if (d < best) { best = d; qx = px; qz = pz; double ll = Math.Sqrt(l2); tx = ddx / ll; tz = ddz / ll; }
                                }
                            }
            return best < double.MaxValue;
        }

        /// The route number table (B2): routes, next, counters.
        public static string Numbers() => RouteNumbers.Describe();

        /// The control for the costs: 1 times a fixed small piece of work in frames with no sign work.
        /// Per-step CPU numbers on (1) or off; counters reset.
        public static string CpuOn(int on)
        {
            CpuClock.On = on != 0;
            Signs.SlowSwitched = Signs.SlowClean = Signs.FastSwitched = Signs.FastClean = 0;
            Signs.NoiseSlowSwitched = Signs.NoiseSlowClean = Signs.NoiseFastSwitched = Signs.NoiseFastClean = 0;
            Signs.SlowCpuMs = Signs.SlowWallMs = 0;
            return "cpu " + CpuClock.On;
        }

        /// The clocks' resolution: `ms` of busy work, what each clock saw.
        public static string CpuCheck(float ms)
        {
            var a = CpuClock.Now(); var t = System.Diagnostics.Stopwatch.StartNew();
            double x = 0; while (t.Elapsed.TotalMilliseconds < ms) x += Math.Sqrt(x + 1);
            var b = CpuClock.Now();
            return "wall " + t.Elapsed.TotalMilliseconds.ToString("F2") + " ms, " + CpuClock.Delta(a, b) + (x < 0 ? "!" : "");
        }

        /// The cost counters back to zero (after a teleport has settled: what a drive costs).
        public static string ResetCosts()
        {
            Signs.ResetCosts(); AtlasGraph.MaxAddMs = 0;
            return "reset";
        }

        public static string NoiseOn(int on) { Signs.Noise = on != 0; Signs.NoiseAlloc = on == 2; Signs.NoiseCount = Signs.NoiseOver1 = 0; Signs.NoiseMax = 0; return "noise " + Signs.Noise; }

        /// Another look for every sign (0 green, 1 white, 2 blue): made again.
        public static string SetLook(int look) { Signs.Look = (SignLook)look; Signs.Rebuild(); return "look " + Signs.Look; }

        /// A picture of sign i (TheLongDrive_Data/roadsigns_<name>.png, 1920 x 1080, the player's camera's settings):
        /// mode "drive": from the driver's seat on the main road, `dist` m before the mouth, `side` +1/-1 which way along
        /// the main road; "face": face-on, `dist` m from the plate, `side` +1 left of the side road, -1 right.
        public static string ShotSign(double gx, double gz, string name, string mode, float dist, int side)
        {
            var x = Nearest(gx, gz);
            if (x == null || x.Go == null) return "no built sign near " + gx + "," + gz;
            var plate = x.Go.transform.Find("plate");
            var target = plate != null ? plate.position : x.Go.transform.position + Vector3.up * 2.3f;
            Vector3 eye;
            if (x.Kind != Signs.SignKind.Mouth && mode != "face")
            {
                // from the approach road, `dist` m before the post, in the right lane: FaceDir points back along the
                // approach toward the approaching driver, so the eye is target + FaceDir * dist, shifted toward the road
                var f = x.FaceDir; f.y = 0; f.Normalize();
                var right = new Vector3(-f.z, 0, f.x);   // the driver's right when travelling toward the junction (-f)
                double lane = x.Kind == Signs.SignKind.Big ? Signs.BigAsideM - 2.0 : 3.0;
                double ex = x.Gx + f.x * dist - right.x * lane, ez = x.Gz + f.z * dist - right.z * lane;
                var upJ = mainscript.UnityPosFromGlobal(new Vector3d(ex, 0, ez));
                if (!Physics.Raycast(new Vector3(upJ.x, 3000f, upJ.z), Vector3.down, out var hitJ, 6000f, ~0, QueryTriggerInteraction.Ignore)) return "ground not loaded at the eye";
                eye = hitJ.point + Vector3.up * 1.35f;
            }
            else if (mode == "face")
            {
                if (x.Kind != Signs.SignKind.Mouth)
                {
                    // the board's face normal is FaceDir (toward the approaching driver); side >= 0 is the front
                    var f = x.FaceDir; f.y = 0; f.Normalize();
                    eye = target + f * (side >= 0 ? dist : -dist);
                }
                else
                {
                    var left = Vector3.Cross(Vector3.up, x.Dir).normalized * -1f;   // left of the way in
                    eye = target + left * (side >= 0 ? dist : -dist);
                }
                eye.y = target.y - 0.4f;
            }
            else
            {
                // the main road's point nearest the sign and its direction there; the eye `dist` m back along it (`side`:
                // which way), in its right lane, at a driver's height, looking at the sign
                double sx = x.Gx, sz = x.Gz, best = double.MaxValue, qx = 0, qz = 0, tx = 0, tz = 1;
                var g = AtlasGraph.Graph;
                TLDRevamp.Multiplayer.RoadAtlas.ChunkAt(sx, sz, out int ci, out int cj);
                for (int a = ci - 1; a <= ci + 1; a++)
                    for (int b = cj - 1; b <= cj + 1; b++)
                        if (AtlasGraph.MainNodes.TryGetValue((a, b), out var mains))
                            foreach (var node in mains)
                                foreach (var l in g.At(node))
                                {
                                    if (!l.Main) continue;
                                    var p = l.Path;
                                    for (int k = 2; k < p.Length; k += 2)
                                    {
                                        double ax = p[k - 2], az = p[k - 1], bx = p[k], bz = p[k + 1], ddx = bx - ax, ddz = bz - az, l2 = ddx * ddx + ddz * ddz;
                                        if (l2 <= 0) continue;
                                        double t = Math.Max(0, Math.Min(1, ((sx - ax) * ddx + (sz - az) * ddz) / l2));
                                        double px = ax + ddx * t, pz = az + ddz * t, d = (px - sx) * (px - sx) + (pz - sz) * (pz - sz);
                                        if (d < best) { best = d; qx = px; qz = pz; double ll = Math.Sqrt(l2); tx = ddx / ll; tz = ddz / ll; }
                                    }
                                }
                if (best == double.MaxValue) return "no main road near the sign";
                if (side < 0) { tx = -tx; tz = -tz; }
                // coming along +t towards the sign: start dist back, keep to the right lane
                double ex = qx - tx * dist + tz * 2.0, ez = qz - tz * dist - tx * 2.0;
                var up = mainscript.UnityPosFromGlobal(new Vector3d(ex, 0, ez));
                if (!Physics.Raycast(new Vector3(up.x, 3000f, up.z), Vector3.down, out var hit, 6000f, ~0, QueryTriggerInteraction.Ignore)) return "ground not loaded at the eye";
                eye = hit.point + Vector3.up * 1.35f;
            }
            return Shoot("roadsigns_" + name, eye, target);
        }

        static Signs.Sign Nearest(double gx, double gz)
        {
            Signs.Sign best = null; double bd = double.MaxValue;
            foreach (var v in Signs.All.Values)
            {
                if (v.Go == null) continue;
                double d = (v.Gx - gx) * (v.Gx - gx) + (v.Gz - gz) * (v.Gz - gz);
                if (d < bd) { bd = d; best = v; }
            }
            return best;
        }

        /// The pictures' size (asked for 2026-12-20: at 1440p, to judge legibility).
        public static int ShotW = 2560, ShotH = 1440;

        static string Shoot(string name, Vector3 eye, Vector3 target)
        {
            Retro.Apply(eye);   // the plates as this eye sees them
            var go = new GameObject("RoadSignsProbeCam");
            try
            {
                var cam = go.AddComponent<Camera>();
                var src = mainscript.s.player.Cam;
                if (src != null) cam.CopyFrom(src);
                cam.fieldOfView = 60f; cam.nearClipPlane = 0.05f;
                go.transform.position = eye;
                go.transform.rotation = Quaternion.LookRotation(target - eye, Vector3.up);
                var rt = new RenderTexture(ShotW, ShotH, 24);
                cam.targetTexture = rt; cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(ShotW, ShotH, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, ShotW, ShotH), 0, 0); tex.Apply();
                RenderTexture.active = null; cam.targetTexture = null;
                var path = Path.Combine(Application.dataPath, name + ".png");
                File.WriteAllBytes(path, tex.EncodeToPNG());
                UnityEngine.Object.Destroy(tex); rt.Release(); UnityEngine.Object.Destroy(rt);
                return path;
            }
            finally { UnityEngine.Object.Destroy(go); }
        }

        /// The nearest sign's plate pictures as flat images (TheLongDrive_Data/roadsigns_plate_<name>_<look>_<face>.png):
        /// each look, each face (L: read from the left of the way in, R: from the right; a face can say LOOP).
        public static string PlatePictures(double gx, double gz, string name)
        {
            var x = Nearest(gx, gz);
            if (x?.Model == null) return "no sign near " + gx + "," + gz;
            var paths = new List<string>();
            foreach (SignLook look in Enum.GetValues(typeof(SignLook)))
                foreach (bool left in new[] { true, false })
                {
                    var rt = SignArt.Render(Signs.Face(x, left), look);
                    var t = new Texture2D(SignArt.Wpx, SignArt.Hpx, TextureFormat.RGB24, false);
                    var prev = RenderTexture.active; RenderTexture.active = rt;
                    t.ReadPixels(new Rect(0, 0, SignArt.Wpx, SignArt.Hpx), 0, 0); t.Apply();
                    RenderTexture.active = prev;
                    var path = Path.Combine(Application.dataPath, "roadsigns_plate_" + name + "_" + look + "_" + (left ? "L" : "R") + ".png");
                    File.WriteAllBytes(path, t.EncodeToPNG());
                    UnityEngine.Object.Destroy(t); SignArt.Release(rt);
                    paths.Add(path);
                }
            return string.Join(" ", paths);
        }
}
}
