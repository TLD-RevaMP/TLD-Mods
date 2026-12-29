using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using UnityEngine;
using UnityEngine.Rendering;

namespace Biomes
{
    /// Milestone 0: reads what the game's terrain, scenery and shaders can do, for the plan (through TLD RevaMP's
    /// debug bridge: `call Biomes.Probe.Dump`, `call Biomes.Probe.Textures`). Writes into BepInEx/Biomes-probe/.
    /// What it writes describes the game's own assets: it stays on the test machine and never goes into git.
    public static class Probe
    {
        const BindingFlags Inst = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        static string Dir => Path.Combine(Paths.BepInExRootPath, "Biomes-probe");
        static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        /// The world's generators (terrain, scenery, roads, the map), the shaders loaded and the terrain/water materials.
        public static string Dump()
        {
            Directory.CreateDirectory(Dir);
            var sb = new StringBuilder("{");
            var map = menuhandler.s != null ? menuhandler.s.currentMainMap : null;
            sb.Append("\"map\":").Append(map != null ? Obj(map, 1) : "null");

            sb.Append(",\"terrainGens\":[");
            int n = 0;
            foreach (var t in UnityEngine.Object.FindObjectsOfType<terrainGenScript>())
            {
                if (n++ > 0) sb.Append(',');
                sb.Append("{\"object\":").Append(Str(t.gameObject.name)).Append(",\"fields\":").Append(Obj(t, 1));
                sb.Append(",\"materialInfo\":").Append(Mat(t.material)).Append(",\"grassMaterialInfo\":").Append(Mat(t.grassMaterial));
                // what a live tile's renderer actually draws with (instances may differ from the generator's material)
                MeshRenderer mr = null;
                if (t.terrains != null) foreach (var tile in t.terrains.Values) { if (tile != null) { mr = tile.GetComponent<MeshRenderer>(); if (mr != null) break; } }
                sb.Append(",\"tileRenderer\":");
                if (mr == null) sb.Append("null");
                else
                {
                    sb.Append("{\"materials\":[");
                    var ms = mr.sharedMaterials;
                    for (int i = 0; i < ms.Length; i++) { if (i > 0) sb.Append(','); sb.Append(Mat(ms[i])); }
                    sb.Append("],\"shadow\":").Append(Str(mr.shadowCastingMode.ToString())).Append('}');
                }
                sb.Append('}');
            }
            sb.Append(']');

            sb.Append(",\"terrainSettings\":[");
            n = 0;
            foreach (var s in UnityEngine.Object.FindObjectsOfType<terrainGenSettings>())
            {
                if (n++ > 0) sb.Append(',');
                sb.Append("{\"object\":").Append(Str(s.gameObject.name)).Append(",\"json\":").Append(JsonUtility.ToJson(s)).Append('}');
            }
            sb.Append(']');

            sb.Append(",\"objGens\":[");
            n = 0;
            foreach (var o in UnityEngine.Object.FindObjectsOfType<objGenScript>())
            {
                if (n++ > 0) sb.Append(',');
                sb.Append("{\"object\":").Append(Str(o.gameObject.name)).Append(",\"fields\":").Append(Obj(o, 1)).Append(",\"categories\":[");
                for (int i = 0; o.categories != null && i < o.categories.Count; i++)
                {
                    var c = o.categories[i];
                    if (i > 0) sb.Append(',');
                    sb.Append("{\"fields\":").Append(Obj(c, 2)).Append(",\"prefabInfo\":[");
                    for (int j = 0; c.prefabs != null && j < c.prefabs.Count; j++)
                    {
                        if (j > 0) sb.Append(',');
                        sb.Append(Prefab(c.prefabs[j].prefab));
                    }
                    sb.Append("]}");
                }
                sb.Append("]}");
            }
            sb.Append(']');

            sb.Append(",\"roadGens\":[");
            n = 0;
            foreach (var r in UnityEngine.Object.FindObjectsOfType<roadGenScript>())
            {
                if (n++ > 0) sb.Append(',');
                sb.Append("{\"object\":").Append(Str(r.gameObject.name)).Append(",\"fields\":").Append(Obj(r, 1)).Append('}');
            }
            sb.Append(']');

            sb.Append(",\"poiGens\":[");
            n = 0;
            foreach (var p in UnityEngine.Object.FindObjectsOfType<poiGenScript>())
            {
                if (n++ > 0) sb.Append(',');
                sb.Append("{\"object\":").Append(Str(p.gameObject.name)).Append(",\"fields\":").Append(Obj(p, 1)).Append('}');
            }
            sb.Append(']');

            var shaders = new SortedDictionary<string, int>();
            foreach (var sh in Resources.FindObjectsOfTypeAll<Shader>()) shaders[sh.name] = shaders.TryGetValue(sh.name, out int k) ? k + 1 : 1;
            sb.Append(",\"shaders\":[");
            n = 0;
            foreach (var kv in shaders) { if (n++ > 0) sb.Append(','); sb.Append(Str(kv.Key)); }
            sb.Append(']');

            // every loaded material on the shaders a biome world would reuse
            sb.Append(",\"materials\":[");
            n = 0;
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (m == null || m.shader == null) continue;
                string s = m.shader.name;
                if (!(s.Contains("Water") || s.Contains("Terrain") || s.Contains("Grass") || s.Contains("SpeedTree"))) continue;
                if (n++ > 0) sb.Append(',');
                sb.Append(Mat(m));
            }
            sb.Append("]}");

            string path = Path.Combine(Dir, "probe.json");
            File.WriteAllText(path, sb.ToString());
            return path + " " + sb.Length + " chars";
        }

        /// The Biomes world at the player: biome weights, the region and patch, ground and road heights, the colour,
        /// the distance to the predicted road line, and the counters of RevaMP's add-on terrain.
        public static string Here()
        {
            var w = Landscape.World;
            var p = mainscript.s != null && mainscript.s.player != null ? mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position) : Vector3d.zero;
            var sb = new StringBuilder("{\"active\":").Append(WorldChoice.Active ? "true" : "false").Append(",\"source\":").Append(Str(WorldChoice.Source))
                .Append(",\"seed\":").Append(WorldChoice.Seed).Append(",\"player\":[").Append(F(p.x)).Append(',').Append(F(p.y)).Append(',').Append(F(p.z)).Append(']');
            if (w != null)
            {
                var bw = w.Regions.Weights(p.x, p.z);
                sb.Append(",\"own\":").Append(Str(bw.Own.ToString())).Append(",\"region\":").Append(Str(w.Regions.RegionWeights(p.x, p.z).Own.ToString()))
                  .Append(",\"weights\":{");
                for (int i = 0; i < bw.Count; i++) { if (i > 0) sb.Append(','); sb.Append(Str(bw.Get(i).ToString())).Append(':').Append(F(Math.Round(bw.Weight(i), 3))); }
                double g = w.Height(p.x, p.z, bw);
                var c = Landscape.Colour(p.x, p.z, g);
                sb.Append("},\"ground\":").Append(F(Math.Round(g, 2))).Append(",\"road\":").Append(F(Math.Round(w.Landform(p.x, p.z, bw), 2)))
                  .Append(",\"roadDistance\":").Append(F(Math.Round(RoadLine.Distance(p.x, p.z), 1)))
                  .Append(",\"colour\":[").Append(F(c.r)).Append(',').Append(F(c.g)).Append(',').Append(F(c.b)).Append(',').Append(F(c.a)).Append(']');
            }
            sb.Append(",\"roadChunks\":").Append(RoadLine.ChunksMade).Append(",\"trees\":").Append(Str(Scenery.Trees)).Append(",\"sceneryChunks\":").Append(Scenery.ChunksAsked)
              .Append(",\"treesPlaced\":").Append(TreesPlaced()).Append(",\"treeTextures\":").Append(Str(TreeMaker.TextureReport)).Append(",\"bridgesBuilt\":").Append(Biomes.Bridges.Built).Append(",\"bridgePieces\":").Append(Biomes.Bridges.Pieces);
            var stats = Type.GetType("TLDRevamp.WorldGen.AddonTerrain, TLDRevamp")?.GetProperty("Stats")?.GetValue(null) as string;
            sb.Append(",\"revamp\":").Append(stats ?? "null");
            return sb.Append('}').ToString();
        }

        /// The predicted road line against the real road generator's dots: for every main-road chunk the real one has
        /// made, its dots and ours (they must be the same).
        public static string RoadCheck()
        {
            var sb = new StringBuilder("[");
            int n = 0;
            foreach (var rg in UnityEngine.Object.FindObjectsOfType<roadGenScript>())
            {
                if (rg.chunks == null) continue;
                foreach (var kv in rg.chunks)
                {
                    if (kv.Key.x != 0) continue;
                    long c = (long)Math.Floor(kv.Key.z / rg.chunkSize + 0.5);
                    var ours = RoadLine.Dots(c);
                    var real = new List<Vector3d>();
                    foreach (var d in kv.Value.dots) real.Add(d.pos);
                    real.Sort((a, b) => a.z.CompareTo(b.z));
                    bool same = ours != null && ours.Length == real.Count * 2;
                    for (int i = 0; same && i < real.Count; i++) same = Math.Abs(ours[2 * i] - real[i].x) < 0.01 && Math.Abs(ours[2 * i + 1] - real[i].z) < 0.01;
                    if (n++ > 0) sb.Append(',');
                    sb.Append("{\"chunk\":").Append(c).Append(",\"key\":").Append(F(kv.Key.z)).Append(",\"same\":").Append(same ? "true" : "false").Append(",\"real\":[");
                    for (int i = 0; i < real.Count; i++) { if (i > 0) sb.Append(','); sb.Append('[').Append(F(Math.Round(real[i].x, 1))).Append(',').Append(F(Math.Round(real[i].z, 1))).Append(']'); }
                    sb.Append("],\"ours\":[");
                    for (int i = 0; ours != null && i < ours.Length; i += 2) { if (i > 0) sb.Append(','); sb.Append('[').Append(F(Math.Round(ours[i], 1))).Append(',').Append(F(Math.Round(ours[i + 1], 1))).Append(']'); }
                    sb.Append("]}");
                }
            }
            return sb.Append(']').ToString();
        }

        /// Bridges on the real road near the player: every road bone (of the chunks the road generator holds) that
        /// stands over a side canyon, with the road's height and the ground under it.
        public static string Bridges()
        {
            var w = Landscape.World;
            if (w == null) return "[]";
            var sb = new StringBuilder("[");
            int n = 0;
            foreach (var rg in UnityEngine.Object.FindObjectsOfType<roadGenScript>())
            {
                if (rg.chunks == null) continue;
                foreach (var ch in rg.chunks.Values)
                {
                    if (ch.roads == null) continue;
                    foreach (var road in ch.roads)
                    {
                        if (road == null || road.roadElements == null) continue;
                        foreach (var el in road.roadElements)
                        {
                            if (el == null || el.bonePos == null) continue;
                            foreach (var b in el.bonePos)
                            {
                                if (!w.Bridge(b.x, b.z)) continue;
                                if (n++ > 0) sb.Append(',');
                                sb.Append('[').Append(F(Math.Round(b.x, 1))).Append(',').Append(F(Math.Round(b.z, 1))).Append(',').Append(F(Math.Round(b.y, 1)))
                                  .Append(',').Append(F(Math.Round(w.Height(b.x, b.z), 1))).Append(']');
                                if (n > 400) return sb.Append(']').ToString();
                            }
                        }
                    }
                }
            }
            return sb.Append(']').ToString();
        }

        static string TreesPlaced()
        {
            var counts = new SortedDictionary<string, (int placed, int planned)>();
            foreach (var gen in UnityEngine.Object.FindObjectsOfType<objGenScript>())
                if (gen.categories != null)
                    foreach (var c in gen.categories)
                    {
                        if (c.name == null || !(c.name.StartsWith("Biomes") || c.name == "Trees")) continue;
                        int placed = 0, planned = 0;
                        foreach (var ch in c.generatedChunks.Values) foreach (var o in ch.objs.Values) { planned++; if (o.obj != null) placed++; }
                        counts[c.name] = (placed, planned);
                    }
            var sb = new StringBuilder("{");
            int n = 0;
            foreach (var kv in counts) { if (n++ > 0) sb.Append(','); sb.Append(Str(kv.Key)).Append(":[").Append(kv.Value.placed).Append(',').Append(kv.Value.planned).Append(']'); }
            return sb.Append('}').ToString();
        }

        // ------------------------------------------------------------------ the style study (2026-12-06)

        /// The game's own scenery and roadside buildings that show its look, by prefab name.
        static readonly string[] StyleNames = { "HalottFa", "HalottFa2", "Cacti", "KO01", "KO02", "BigRock 1", "BigRock 2", "Buszmegallo", "kut", "Torony", "Kereszt", "KERTIBUDI", "Benzinkut01", "Viztorony" };

        static GameObject Asset(string name)
        {
            foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>())
                if (go != null && go.name == name && !go.scene.IsValid() && go.transform.parent == null) return go;
            return null;
        }

        /// Materials, textures, triangle counts and sizes of the game's own objects, and of the biome material pairs
        /// (materialpairscript: the variants materialChangeScript swaps in per biome); textures saved as PNG (at most
        /// 512 px) into BepInEx/Biomes-probe/style/. What it writes is the game's own art: never commit it.
        public static string Style()
        {
            string dir = Path.Combine(Dir, "style");
            Directory.CreateDirectory(dir);
            var saved = new HashSet<string>();
            var sb = new StringBuilder("{\"objects\":[");
            int n = 0;
            foreach (var name in StyleNames)
            {
                var go = Asset(name);
                if (go == null) continue;
                if (n++ > 0) sb.Append(',');
                sb.Append("{\"name\":").Append(Str(name)).Append(",\"info\":").Append(Prefab(go)).Append(",\"materials\":[");
                var mats = new List<Material>();
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                    foreach (var m in r.sharedMaterials) if (m != null && !mats.Contains(m)) mats.Add(m);
                for (int i = 0; i < mats.Count; i++) { if (i > 0) sb.Append(','); sb.Append(Mat(mats[i])); SaveTextures(mats[i], dir, saved); }
                sb.Append("]}");
            }
            sb.Append("],\"pairs\":[");
            if (materialpairscript.m != null && materialpairscript.m.materials != null)
            {
                int k = 0;
                foreach (var pr in materialpairscript.m.materials)
                {
                    if (pr?.m == null) continue;
                    if (k++ > 0) sb.Append(',');
                    sb.Append('[');
                    for (int i = 0; i < pr.m.Length; i++)
                    {
                        if (i > 0) sb.Append(',');
                        var m = pr.m[i];
                        var t = m != null ? m.mainTexture : null;
                        sb.Append(m == null ? "null" : "{\"mat\":" + Str(m.name) + ",\"tex\":" + Str(t != null ? t.name : null) + "}");
                        if (m != null) SaveTextures(m, dir, saved);
                    }
                    sb.Append(']');
                }
            }
            sb.Append("]}");
            File.WriteAllText(Path.Combine(dir, "style.json"), sb.ToString());
            return dir + " " + saved.Count + " textures";
        }

        static void SaveTextures(Material m, string dir, HashSet<string> saved)
        {
            var sh = m.shader;
            for (int i = 0; sh != null && i < sh.GetPropertyCount(); i++)
            {
                if (sh.GetPropertyType(i) != ShaderPropertyType.Texture) continue;
                var tex = m.GetTexture(sh.GetPropertyName(i)) as Texture2D;
                if (tex == null || !saved.Add(tex.name)) continue;
                try { Save(tex, Path.Combine(dir, Safe(tex.name) + ".png"), 512); } catch { }
            }
        }

        /// A row of the game's objects 30 m in front of the player (who faces +z after Look), our placeholder trees
        /// and a SpeedTree after them, for side-by-side screenshots. `clear` 1 removes the last row first.
        public static string Lineup(int which)
        {
            if (_lineup != null) UnityEngine.Object.Destroy(_lineup);
            if (which == 0) return "cleared";
            var w = Landscape.World;
            var p = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            _lineup = new GameObject("BiomesStyleLineup");
            var items = new List<GameObject>();
            foreach (var name in which == 1 ? new[] { "HalottFa", "HalottFa2", "Cacti", "KO02", "BigRock 1", "Buszmegallo", "kut" } : new[] { "HalottFa", "HalottFa2", "Cacti", "KO02" })
            { var a = Asset(name); if (a != null) items.Add(a); }
            foreach (var k in new[] { TreeMaker.Kind.Leafy, TreeMaker.Kind.LeafyLight, TreeMaker.Kind.Birch, TreeMaker.Kind.Pine, TreeMaker.Kind.SnowPine, TreeMaker.Kind.Bush })
                items.Add(TreeMaker.Templates(k)[which == 1 ? 1 : 0]);
            double x = p.x - 30, z = p.z + 30;
            var names = new List<string>();
            foreach (var a in items)
            {
                double gy = w != null ? w.Height(x, z) : p.y;
                var go = UnityEngine.Object.Instantiate(a, mainscript.UnityPosFromGlobal(new Vector3d(x, gy, z)), Quaternion.identity, _lineup.transform);
                go.SetActive(true);
                foreach (var rb in go.GetComponentsInChildren<Rigidbody>(true)) rb.isKinematic = true;
                var b = new Bounds(go.transform.position, Vector3.zero);
                foreach (var r in go.GetComponentsInChildren<Renderer>(true)) b.Encapsulate(r.bounds);
                names.Add(a.name);
                x += Math.Max(4, Math.Min(14, b.size.x)) + 3;
            }
            return string.Join(", ", names);
        }

        static GameObject _lineup;

        /// Placed scenery that does not stand on the ground: for each category the objects whose height is more than
        /// 3 m off the ground the world gives there, with the worst offset and where, and whether the spawner's own
        /// record (objClass.gpos) or the object's real position is wrong.
        public static string Floating()
        {
            var w = Landscape.World;
            if (w == null) return "not a Biomes world";
            var sb = new StringBuilder("{");
            int cats = 0;
            foreach (var gen in UnityEngine.Object.FindObjectsOfType<objGenScript>())
                foreach (var c in gen.categories)
                {
                    int placed = 0, off = 0, recordOff = 0; double worst = 0; Vector3d at = default;
                    foreach (var ch in c.generatedChunks.Values)
                        foreach (var o in ch.objs.Values)
                        {
                            if (o.obj == null) continue;
                            placed++;
                            var g = mainscript.GlobalFromUnityPos(o.obj.transform.position);
                            double ground = w.Height(g.x, g.z);
                            double d = g.y - ground;
                            if (Math.Abs(o.gpos.y - w.Height(o.gpos.x, o.gpos.z)) > 3) recordOff++;
                            if (Math.Abs(d) > 3) { off++; if (Math.Abs(d) > Math.Abs(worst)) { worst = d; at = g; } }
                        }
                    if (placed == 0) continue;
                    if (cats++ > 0) sb.Append(',');
                    sb.Append(Str(c.name)).Append(":{\"placed\":").Append(placed).Append(",\"off\":").Append(off).Append(",\"recordOff\":").Append(recordOff)
                      .Append(",\"worst\":").Append(F(Math.Round(worst, 1))).Append(",\"at\":[").Append(F(Math.Round(at.x))).Append(',').Append(F(Math.Round(at.z))).Append("]}");
                }
            return sb.Append('}').ToString();
        }

        /// Screenshots: let the scenery spawner place this many objects per frame (the game places 3), so a forest is
        /// complete before the picture; 3 puts it back.
        public static string FastSpawn(int perFrame)
        {
            int n = 0;
            foreach (var gen in UnityEngine.Object.FindObjectsOfType<objGenScript>()) { gen.placePerFrame = perFrame; n++; }
            return n + " spawners at " + perFrame + " a frame";
        }

        /// The real road's point nearest to global x/z among the chunks the road generator holds, as "x z yawAlongRoad".
        public static string RoadAt(double x, double z)
        {
            double best = double.MaxValue; Vector3d bp = default, next = default;
            foreach (var rg in UnityEngine.Object.FindObjectsOfType<roadGenScript>())
                if (rg.chunks != null)
                    foreach (var ch in rg.chunks.Values)
                        if (ch.roads != null)
                            foreach (var road in ch.roads)
                                if (road?.roadElements != null)
                                    foreach (var el in road.roadElements)
                                        if (el?.bonePos != null)
                                            for (int i = 0; i + 1 < el.bonePos.Count; i++)
                                            {
                                                var b = el.bonePos[i];
                                                double d = (b.x - x) * (b.x - x) + (b.z - z) * (b.z - z);
                                                if (d < best) { best = d; bp = b; next = el.bonePos[i + 1]; }
                                            }
            if (best == double.MaxValue) return "none";
            if (next.z < bp.z) { var t = bp; bp = next; next = t; }
            return F(Math.Round(bp.x, 1)) + " " + F(Math.Round(bp.z, 1)) + " " + F(Math.Round(next.x - bp.x, 3)) + " " + F(Math.Round(next.z - bp.z, 3));
        }

        /// Scenery objects (every objGen category) within `radius` of the player, by their distance to the nearest road
        /// bone segment: how many stand on the road (< 4 m from its middle) or nearer than their category allows.
        public static string TreesNearRoad(double radius)
        {
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            var segs = new List<(Vector3d a, Vector3d b)>();
            foreach (var rg in UnityEngine.Object.FindObjectsOfType<roadGenScript>())
                if (rg.chunks != null)
                    foreach (var ch in rg.chunks.Values)
                        if (ch.roads != null)
                            foreach (var road in ch.roads)
                                if (road?.roadElements != null)
                                    foreach (var el in road.roadElements)
                                        if (el?.bonePos != null)
                                            for (int i = 0; i + 1 < el.bonePos.Count; i++)
                                            {
                                                var a = el.bonePos[i];
                                                if ((a.x - me.x) * (a.x - me.x) + (a.z - me.z) * (a.z - me.z) < (radius + 200) * (radius + 200)) segs.Add((a, el.bonePos[i + 1]));
                                            }
            int objs = 0, onRoad = 0, tooNear = 0;
            var ex = new List<string>(); var cats = new List<string>();
            foreach (var gen in UnityEngine.Object.FindObjectsOfType<objGenScript>())
                if (gen.categories != null)
                    foreach (var c in gen.categories)
                    {
                        if (c?.generatedChunks == null) continue;
                        int cOn = 0, cNear = 0, cAll = 0;
                        foreach (var chunk in c.generatedChunks.Values)
                            if (chunk?.objs != null)
                                foreach (var o in chunk.objs.Values)
                                {
                                    double dx = o.gpos.x - me.x, dz = o.gpos.z - me.z;
                                    if (dx * dx + dz * dz > radius * radius) continue;
                                    cAll++;
                                    double best = double.MaxValue;
                                    foreach (var (a, b) in segs)
                                    {
                                        double sx = b.x - a.x, sz = b.z - a.z, l2 = sx * sx + sz * sz;
                                        double t = l2 > 0 ? Math.Max(0, Math.Min(1, ((o.gpos.x - a.x) * sx + (o.gpos.z - a.z) * sz) / l2)) : 0;
                                        double qx = a.x + t * sx - o.gpos.x, qz = a.z + t * sz - o.gpos.z;
                                        best = Math.Min(best, qx * qx + qz * qz);
                                    }
                                    best = Math.Sqrt(best);
                                    if (best < 4) { cOn++; if (ex.Count < 12) ex.Add(c.name + " at " + F(Math.Round(o.gpos.x)) + " " + F(Math.Round(o.gpos.z)) + " " + F(Math.Round(best, 1)) + " m from the road's middle" + (o.obj != null ? " (object)" : " (card/none)")); }
                                    else if (best < c.minDistFromRoad) cNear++;
                                }
                        objs += cAll; onRoad += cOn; tooNear += cNear;
                        if (cAll > 0) cats.Add(c.name + " " + cAll + "/" + cOn + "/" + cNear + " min " + F(c.minDistFromRoad) + " mult " + F(c.nearRoadMultiplier) + " tile " + c.useTile);
                    }
            return "{\"segments\":" + segs.Count + ",\"objects\":" + objs + ",\"onRoad\":" + onRoad + ",\"tooNear\":" + tooNear +
                   ",\"categories\":" + Str(string.Join("; ", cats)) + ",\"examples\":" + Str(string.Join("; ", ex)) + "}";
        }

        /// How far each kind of scattered object is drawn, against how far the detailed land reaches and where the distant
        /// land's shader pushes it down (an object beyond the detailed land stands over lowered land).
        public static string DrawReach()
        {
            var o = new List<string>();
            foreach (var g in UnityEngine.Object.FindObjectsOfType<terrainGenScript>())
                o.Add((g.isDistantTerrain ? "far land " : "near land ") + F(g.drawDistance) + " m, step " + F(g.vertexDist) + (g.isDistantTerrain && g.material != null && g.material.HasProperty("_Amount")
                    ? ", down " + F(g.material.GetFloat("_Amount")) + " from " + F(g.material.GetFloat("_NearDist")) + " to " + F(g.material.GetFloat("_FarDist")) : ""));
            foreach (var g in UnityEngine.Object.FindObjectsOfType<objGenScript>())
                if (g.categories != null) foreach (var c in g.categories) if (!c.disable) o.Add(c.name + " " + F(c.currentDrawDist) + " m (" + F(c.drawDistPercent) + ", " + F(c.drawDistMin) + "-" + F(c.drawDistMax) + ") " + c.generatedChunks.Count + " chunks");
            return Str(string.Join("; ", o));
        }

        /// The distant land against Biomes' own heights: for the game's far ring (newFarTerrainScript, its own noise),
        /// its distant terrain tiles (terrainGenScript.isDistantTerrain) and the near tiles, every `step`-th vertex's
        /// height minus World.Height there, by distance from the player.
        public static string FarLand(int step)
        {
            var w = Landscape.World;
            if (w == null) return "{\"error\":\"not in a Biomes world\"}";
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            var parts = new List<string>();
            void Stats(string name, IEnumerable<MeshFilter> mfs)
            {
                int n = 0; double sum = 0, max = 0, dmin = double.MaxValue, dmax = 0; int visible = 0;
                foreach (var mf in mfs)
                {
                    if (mf == null || mf.sharedMesh == null) continue;
                    var r = mf.GetComponent<Renderer>(); if (r != null && r.enabled && r.gameObject.activeInHierarchy) visible++;
                    var vs = mf.sharedMesh.vertices;
                    for (int i = 0; i < vs.Length; i += Math.Max(1, step))
                    {
                        var g = mainscript.GlobalFromUnityPos(mf.transform.TransformPoint(vs[i]));
                        double d = Math.Sqrt((g.x - me.x) * (g.x - me.x) + (g.z - me.z) * (g.z - me.z));
                        double e = Math.Abs(g.y - w.Height(g.x, g.z));
                        n++; sum += e; max = Math.Max(max, e); dmin = Math.Min(dmin, d); dmax = Math.Max(dmax, d);
                    }
                }
                parts.Add(Str(name) + ":{\"meshes\":" + visible + ",\"verts\":" + n + ",\"meanErr\":" + F(n > 0 ? Math.Round(sum / n, 1) : -1) + ",\"maxErr\":" + F(Math.Round(max, 1)) +
                          ",\"from\":" + F(n > 0 ? Math.Round(dmin) : -1) + ",\"to\":" + F(Math.Round(dmax)) + "}");
            }
            var rings = UnityEngine.Object.FindObjectsOfType<newFarTerrainScript>();
            foreach (var s in rings) Stats("farRing " + s.name + " view " + F(s.farViewDistance) + (s.enabled ? "" : " (off)"), s.mf ?? new MeshFilter[0]);
            if (rings.Length == 0) parts.Add("\"farRing\":\"none\"");
            foreach (var gen in UnityEngine.Object.FindObjectsOfType<terrainGenScript>())
            {
                var mfs = new List<MeshFilter>();
                if (gen.terrains != null) foreach (var t in gen.terrains.Values) if (t != null) { var mf = t.GetComponent<MeshFilter>(); if (mf != null) mfs.Add(mf); }
                bool listed = false;
                var ms = gen.mapSetting;
                if (ms != null && ms.terrainGenSettings != null) foreach (var o in ms.terrainGenSettings) if (ReferenceEquals(o, gen.setting)) listed = true;
                Stats((gen.isDistantTerrain ? "distant " : "near ") + gen.name + " draw " + F(Math.Round(gen.drawDistance)) + " tile " + F(Math.Round(gen.tileSize)) + (listed ? " (map's setting)" : " (own setting)"), mfs);
            }
            return "{" + string.Join(",", parts) + "}";
        }

        /// The drawn water (far tiles and near ones) against the land the game draws over the same spot: every corner and
        /// middle of its triangles, by distance: how many lie under the land, and how far the worked-out land is off.
        public static string WaterUnderLand()
        {
            var w = Landscape.World; if (w == null) return "{\"error\":\"not in a Biomes world\"}";
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            var land = new List<(double x0, double z0, double size, float s, int res, Vector3[] v, double y, bool other, float near, float far, float amount)>(); var info = new List<string>();
            foreach (var gen in UnityEngine.Object.FindObjectsOfType<terrainGenScript>())
            {
                info.Add(gen.name + (gen.isDistantTerrain ? " distant" : "") + " tile " + F(gen.tileSize) + " step " + F(gen.vertexDist) + " draw " + F(gen.drawDistance) + " made " + (gen.terrains != null ? gen.terrains.Count : 0) + (gen.isDistantTerrain && gen.material != null ? " pushed down " + F(gen.material.GetFloat("_Amount")) + " from " + F(gen.material.GetFloat("_NearDist")) + " to " + F(gen.material.GetFloat("_FarDist")) : ""));
                float pn = 0, pf = 0, pa = 0; if (gen.isDistantTerrain && gen.material != null) { pa = gen.material.GetFloat("_Amount"); pn = gen.material.GetFloat("_NearDist"); pf = gen.material.GetFloat("_FarDist"); }
                if (gen.terrains == null) continue;
                foreach (var t in gen.terrains.Values)
                {
                    var mf = t != null ? t.GetComponent<MeshFilter>() : null; if (mf == null || mf.sharedMesh == null) continue;
                    var r = mf.GetComponent<Renderer>(); if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                    var v = mf.sharedMesh.vertices; int res = (int)Math.Round(Math.Sqrt(v.Length)); if (res * res != v.Length || res < 2) continue;
                    var o = mainscript.GlobalFromUnityPos(mf.transform.TransformPoint(v[0])); float s = v[1].x - v[0].x; if (s <= 0) continue;
                    // which way its squares are split: true where the first one's diagonal runs from south-east to north-west
                    bool other = true; var tr = mf.sharedMesh.triangles;
                    for (int k = 0; k + 2 < tr.Length; k += 3) { bool a0 = false, a3 = false; for (int q = 0; q < 3; q++) { a0 |= tr[k + q] == 0; a3 |= tr[k + q] == res + 1; } if (a0 && a3) { other = false; break; } }
                    land.Add((o.x, o.z, s * (res - 1), s, res, v, o.y - v[0].y, other, pn, pf, pa));
                }
            }
            double At(double x, double z, int layer)   // 0 the near land, 1 the distant, 2 the far, as the game draws them: pushed down by the player
            {
                double best = double.NaN;
                foreach (var l in land)
                {
                    if ((l.s > 500 ? 2 : l.s > 10 ? 1 : 0) != layer || x < l.x0 || z < l.z0 || x > l.x0 + l.size || z > l.z0 + l.size) continue;
                    double gx = (x - l.x0) / l.s, gz = (z - l.z0) / l.s; int i = Math.Min(l.res - 2, (int)gx), j = Math.Min(l.res - 2, (int)gz); double fx = gx - i, fz = gz - j;
                    double h00 = l.v[j * l.res + i].y, h10 = l.v[j * l.res + i + 1].y, h01 = l.v[(j + 1) * l.res + i].y, h11 = l.v[(j + 1) * l.res + i + 1].y, h;
                    if (l.other) h = fx + fz <= 1 ? h00 + (h10 - h00) * fx + (h01 - h00) * fz : h11 + (h01 - h11) * (1 - fx) + (h10 - h11) * (1 - fz);
                    else h = fx >= fz ? h00 + (h10 - h00) * fx + (h11 - h10) * fz : h00 + (h01 - h00) * fz + (h11 - h01) * fx;
                    h += l.y; if (l.far != l.near) { double away = Math.Sqrt((x - me.x) * (x - me.x) + (z - me.z) * (z - me.z)); h -= Math.Abs(l.amount) * (1 - Math.Max(0, Math.Min(1, (away - l.near) / (l.far - l.near)))); }
                    if (double.IsNaN(best) || h > best) best = h;
                }
                return best;
            }
            var rows = new SortedDictionary<string, int[]>(); var off = new SortedDictionary<string, double[]>(); var where = new List<string>();
            void Of(string kind, IEnumerable<GameObject> gos)
            {
                foreach (var go in gos)
                {
                    if (go == null) continue; var mf = go.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue;
                    var v = mf.sharedMesh.vertices; var t = mf.sharedMesh.triangles;
                    for (int k = 0; k + 2 < t.Length; k += 3)
                    {
                        var g = mainscript.GlobalFromUnityPos(mf.transform.TransformPoint((v[t[k]] + v[t[k + 1]] + v[t[k + 2]]) / 3));
                        double d = Math.Sqrt((g.x - me.x) * (g.x - me.x) + (g.z - me.z) * (g.z - me.z)); string key = kind + " " + (d < 400 ? "a 0-400" : d < 600 ? "b 400-600" : d < 900 ? "c 600-900" : d < 1500 ? "d 900-1500" : d < 3000 ? "e 1500-3000" : "f 3000+");
                        if (!rows.TryGetValue(key, out var e)) { rows[key] = e = new int[5]; off[key] = new double[2]; } e[0]++;
                        for (int l = 0; l < 3; l++) { double h = At(g.x, g.z, l); if (double.IsNaN(h) || h <= g.y) continue; e[1 + l]++; if (where.Count < 10 && e[1 + l] % 60 == 1) where.Add(kind + " " + F(Math.Round(g.x)) + "," + F(Math.Round(g.z)) + " " + F(Math.Round(d)) + " m off, " + F(Math.Round(h - g.y, 1)) + " m under layer " + l); }
                        double mine = FarWater.LandAt(w, g.x, g.z), real = At(g.x, g.z, 1); if (!double.IsNaN(mine) && !double.IsNaN(real) && d > 900) { double o = Math.Abs(mine - real); off[key][0] += o; off[key][1] = Math.Max(off[key][1], o); }
                    }
                }
            }
            Of("far", FarWater.Roots()); Of("near", WaterSurfaces.Roots());
            var sb = new System.Text.StringBuilder("{\"land\":" + Str(string.Join("; ", info)) + ",\"split\":" + Str("other way on " + land.FindAll(l => l.s > 10 && l.other).Count + " of " + land.FindAll(l => l.s > 10).Count + " distant tiles"));
            foreach (var kv in rows) sb.Append("," + Str(kv.Key) + ":" + Str(kv.Value[0] + " triangles, under the near land " + kv.Value[1] + ", the distant " + kv.Value[2] + ", the far " + kv.Value[3] + "; distant land worked out off by " + F(Math.Round(off[kv.Key][0] / kv.Value[0], 2)) + " m, worst " + F(Math.Round(off[kv.Key][1], 1))));
            return sb.Append(",\"where\":" + Str(string.Join("; ", where)) + ",\"far\":" + Str(FarWater.Stats) + "}").ToString();
        }

        /// Hide (0) or show (1) the game's far ring, for a picture with and without it.
        public static string FarRing(int on)
        {
            int k = 0;
            foreach (var s in UnityEngine.Object.FindObjectsOfType<newFarTerrainScript>())
                if (s.mf != null) foreach (var mf in s.mf) { var r = mf != null ? mf.GetComponent<Renderer>() : null; if (r != null) { r.enabled = on != 0; k++; } }
            return k + " far ring meshes " + (on != 0 ? "shown" : "hidden");
        }

        static string _cutCat; static Vector3d _cutPos;

        /// A tree the game destroys must stay gone (the spawner's saveDestroy). `cut` destroys the Biomes tree object
        /// nearest the player, as the game does when a tree breaks; `check` tells whether that tree is back as an object,
        /// is still in its chunk, and whether the category keeps it in its destroyed list.
        public static string TreeCut(string what)
        {
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            objGenScript.categoryClass cat = null; objGenScript.objClass best = null; double bd = double.MaxValue;
            foreach (var gen in UnityEngine.Object.FindObjectsOfType<objGenScript>())
                if (gen.categories != null)
                    foreach (var c in gen.categories)
                    {
                        if (c?.name == null || !c.name.StartsWith("Biomes") || c.generatedChunks == null) continue;
                        if (what == "check" && c.name != _cutCat) continue;
                        foreach (var chunk in c.generatedChunks.Values)
                            if (chunk?.objs != null)
                                foreach (var o in chunk.objs.Values)
                                {
                                    if (what == "cut" && o.obj == null) continue;
                                    var p = what == "cut" ? me : _cutPos;
                                    double d = (o.gpos.x - p.x) * (o.gpos.x - p.x) + (o.gpos.z - p.z) * (o.gpos.z - p.z);
                                    if (d < bd) { bd = d; best = o; cat = c; }
                                }
                    }
            if (what == "cut")
            {
                if (best == null) return "{\"error\":\"no tree object near\"}";
                _cutCat = cat.name; _cutPos = best.gpos;
                UnityEngine.Object.Destroy(best.obj);
                return "{\"cut\":" + Str(cat.name) + ",\"x\":" + F(Math.Round(best.gpos.x, 2)) + ",\"z\":" + F(Math.Round(best.gpos.z, 2)) + ",\"dist\":" + F(Math.Round(Math.Sqrt(bd), 1)) + ",\"saveDestroy\":" + (cat.saveDestroy ? "true" : "false") + "}";
            }
            int listed = 0;
            if (cat != null && cat.destroyed != null) foreach (var l in cat.destroyed.Values) foreach (var id in l) if (Math.Abs(id.x - _cutPos.x) < 0.01 && Math.Abs(id.z - _cutPos.z) < 0.01) listed++;
            bool there = best != null && bd < 0.0001;
            return "{\"inChunk\":" + (there ? "true" : "false") + ",\"object\":" + (there && best.obj != null ? "true" : "false") + ",\"nearestOther\":" + F(Math.Round(Math.Sqrt(bd), 2)) +
                   ",\"destroyedListed\":" + listed + ",\"far\":" + Str(FarForest.Chunks + " cells, " + FarForest.Builds + " builds") + "}";
        }

        /// Record the screen to numbered JPGs in BepInEx/biomes-video/<name>: the game clock steps 1/fps per frame
        /// (Time.captureFramerate), so the video plays at real speed however slow the machine draws.
        public static string Record(string name, float seconds, int fps)
        {
            var dir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "biomes-video", name);
            System.IO.Directory.CreateDirectory(dir);
            var go = new GameObject("BiomesRecorder") { hideFlags = HideFlags.HideAndDontSave };
            var r = go.AddComponent<Recorder>();
            r.Dir = dir; r.Frames = Mathf.CeilToInt(seconds * fps);
            Time.captureFramerate = fps;
            return "{\"dir\":" + Str(dir) + ",\"frames\":" + r.Frames + "}";
        }

        public static int RecordedFrames = -1;

        class Recorder : MonoBehaviour
        {
            public string Dir; public int Frames; int _n;
            System.Collections.IEnumerator Start()
            {
                RecordedFrames = 0;
                while (_n < Frames)
                {
                    yield return new WaitForEndOfFrame();
                    var tex = ScreenCapture.CaptureScreenshotAsTexture();
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(Dir, "f" + _n.ToString("D5") + ".jpg"), tex.EncodeToJPG(88));
                    Destroy(tex);
                    _n++; RecordedFrames = _n;
                }
                Time.captureFramerate = 0;
                Destroy(gameObject);
            }
        }

        /// Every tree picture (Impostors) to BepInEx/biomes-video/pictures, with its mean colour where it is covered.
        public static string DumpPictures()
        {
            var dir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "biomes-video", "pictures");
            System.IO.Directory.CreateDirectory(dir);
            var rows = new List<string>();
            foreach (var kv in Impostors.Info)
            {
                if (kv.Key == null || kv.Value.tex == null) continue;
                var t = kv.Value.tex; var px = t.GetPixels32(0);
                long r = 0, g = 0, b = 0, n = 0;
                foreach (var c in px) if (c.a > 100) { r += c.r; g += c.g; b += c.b; n++; }
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, kv.Key.name + ".png"), t.EncodeToPNG());
                rows.Add(kv.Key.name + " " + (n > 0 ? (r / n) + "," + (g / n) + "," + (b / n) : "empty") + " cover " + (px.Length > 0 ? (100 * n / px.Length) : 0) + "%");
            }
            return "{\"dir\":" + Str(dir) + ",\"pictures\":" + Str(string.Join("; ", rows)) + "}";
        }

        /// Change one of Biomes' settings as the mods list does ("Graphics.FullTreeDistance" "100"): its config entry.
        public static string Setting(string key, string value)
        {
            var cfg = BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(Plugin.Guid, out var pi) ? pi.Instance.Config : null;
            if (cfg == null) return "{\"error\":\"no config\"}";
            int dot = key.IndexOf('.');
            var def = new BepInEx.Configuration.ConfigDefinition(key.Substring(0, dot), key.Substring(dot + 1));
            if (!cfg.ContainsKey(def)) return "{\"error\":\"no setting " + key + "\"}";
            cfg[def].SetSerializedValue(value);
            var rows = new List<string>();
            foreach (var kv in cfg) rows.Add(kv.Key.Section + "." + kv.Key.Key + "=" + kv.Value.GetSerializedValue());
            return "{\"settings\":" + Str(string.Join("; ", rows)) + ",\"nearM\":" + F(FarForest.NearM) + ",\"fade\":" + F(FarForest.FadeS) + ",\"farOn\":" + (FarForest.On ? "true" : "false") +
                   ",\"density\":" + Str(Settings.WorldDensity.ToString()) + "}";
        }

        /// Biomes trees around the player: generated, standing as objects, with shadows, and far patches showing.
        public static string TreeCount(double radius) { var p = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position); return TreeCountAt(p.x, p.z, radius); }

        public static string TreeCountAt(double x, double z, double radius)
        {
            var me = new Vector3d(x, 0, z);
            int all = 0, objs = 0, shadows = 0; long hash = 17;
            foreach (var gen in UnityEngine.Object.FindObjectsOfType<objGenScript>())
                if (gen.categories != null)
                    foreach (var c in gen.categories)
                    {
                        if (c?.name == null || !c.name.StartsWith("Biomes")) continue;
                        foreach (var ch in c.generatedChunks.Values)
                            foreach (var o in ch.objs.Values)
                            {
                                double dx = o.gpos.x - me.x, dz = o.gpos.z - me.z;
                                if (dx * dx + dz * dz > radius * radius) continue;
                                all++;
                                hash += (long)Math.Round(o.gpos.x * 10) * 31 + (long)Math.Round(o.gpos.z * 10) * 17 + o.prefabIndex;
                                if (o.obj == null) continue;
                                objs++;
                                var r = o.obj.GetComponentInChildren<MeshRenderer>();
                                if (r != null && r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off) shadows++;
                            }
                    }
            return "{\"trees\":" + all + ",\"objects\":" + objs + ",\"withShadows\":" + shadows + ",\"farPatches\":" + FarForest.Chunks + ",\"layout\":" + hash + ",\"density\":" + Str(Settings.WorldDensity.ToString()) + "}";
        }

        /// Every Biomes tree within `radius` of x/z: "category x z prefab rotY scale" per tree (0.1 m), sorted.
        public static string TreeSetAt(double x, double z, double radius)
        {
            var rows = new List<string>();
            foreach (var gen in UnityEngine.Object.FindObjectsOfType<objGenScript>())
                if (gen.categories != null)
                    foreach (var c in gen.categories)
                    {
                        if (c?.name == null || !c.name.StartsWith("Biomes")) continue;
                        foreach (var ch in c.generatedChunks.Values)
                            foreach (var o in ch.objs.Values)
                            {
                                double dx = o.gpos.x - x, dz = o.gpos.z - z;
                                if (dx * dx + dz * dz > radius * radius) continue;
                                rows.Add(c.name + " " + F(Math.Round(o.gpos.x, 1)) + " " + F(Math.Round(o.gpos.z, 1)) + " " + o.prefabIndex + " " + F(Math.Round(o.rot.y, 1)) + " " + F(Math.Round(o.scale, 3)));
                            }
                    }
            rows.Sort(StringComparer.Ordinal);
            return string.Join("|", rows);
        }

        /// Loaded textures whose name holds one of the words ("concrete,stone,brick"): name, size, and a material using it.
        public static string Textures(string words)
        {
            var ws = words.ToLowerInvariant().Split(',');
            var users = new Dictionary<Texture, string>();
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                if (m != null && m.HasProperty("_MainTex") && m.mainTexture != null && !users.ContainsKey(m.mainTexture)) users[m.mainTexture] = m.name + "/" + (m.shader != null ? m.shader.name : "");
            var rows = new List<string>();
            foreach (var t in Resources.FindObjectsOfTypeAll<Texture2D>())
            {
                if (t == null) continue;
                var n = t.name.ToLowerInvariant();
                foreach (var w in ws) if (w.Length > 0 && n.Contains(w)) { rows.Add(t.name + " " + t.width + "x" + t.height + (users.TryGetValue(t, out var u) ? " <- " + u : "")); break; }
            }
            rows.Sort(StringComparer.Ordinal);
            return string.Join("\n", rows);
        }

        /// Bridges as pillar bridges (1) or the milestone 1 plain boxes (0), all built again.
        public static string BridgeStyle(int pillars)
        {
            Biomes.Bridges.Plain = pillars == 0; Biomes.Bridges.Rebuild();
            return "{\"pillars\":" + (pillars != 0 ? "true" : "false") + ",\"built\":" + Biomes.Bridges.Built + ",\"piers\":" + Biomes.Bridges.Piers + ",\"faces\":" + Biomes.Bridges.Pieces + "}";
        }


        /// The options of every new-game Terrain dropdown there is (TerrainChoice's row, RevaMP's), and which is picked.
        public static string TerrainRows()
        {
            var rows = new List<string>();
            foreach (var d in Resources.FindObjectsOfTypeAll<TMPro.TMP_Dropdown>())
            {
                if (d == null || !d.gameObject.scene.IsValid()) continue;
                bool ours = false;
                for (var t = d.transform; t != null; t = t.parent) if (t.name == "TerrainChoiceRow" || t.name.Contains("Terrain")) { ours = true; break; }
                if (!ours) continue;
                var opts = new List<string>(); foreach (var o in d.options) opts.Add(o.text);
                rows.Add(d.transform.parent.name + ": [" + string.Join(" / ", opts) + "] picked " + d.value);
            }
            return string.Join("; ", rows);
        }

        /// The forest floor (grass, logs, rocks) on (1) or off (0), for before/after pictures and frame times.
        public static string Undergrowth(int on)
        {
            int n = 0, objs = 0;
            foreach (var gen in UnityEngine.Object.FindObjectsOfType<objGenScript>())
                if (gen.categories != null)
                    foreach (var c in gen.categories)
                        if (c?.name != null && Scenery.KindOf(c.name, out var k) && TreeMaker.IsUnder(k))
                        {
                            c.disable = on == 0; n++;
                            foreach (var ch in c.generatedChunks.Values) foreach (var o in ch.objs.Values) if (o.obj != null) objs++;
                        }
            return "{\"categories\":" + n + ",\"on\":" + (on != 0 ? "true" : "false") + ",\"objectsStanding\":" + objs + ",\"farPatches\":" + FarForest.Chunks + ",\"builds\":" + FarForest.Builds + "}";
        }

        /// How far the real road strays from RoadLine's line through its dots: every loaded road bone's distance to it.
        public static string RoadDeviation()
        {
            var d = new List<double>(); var dots = new List<double>();
            foreach (var rg in UnityEngine.Object.FindObjectsOfType<roadGenScript>())
                if (rg.chunks != null)
                    foreach (var ch in rg.chunks.Values)
                        if (ch.roads != null)
                            foreach (var road in ch.roads)
                                if (road?.roadElements != null)
                                    foreach (var el in road.roadElements)
                                        if (el?.bonePos != null && el.obj != null) foreach (var b in el.bonePos) { d.Add(RoadLine.Distance(b.x, b.z)); dots.Add(RoadLine.DotDistance(b.x, b.z)); }   // placed pieces only (not shadow generators' data)
            if (d.Count == 0) return "{\"bones\":0}";
            d.Sort();
            int gens = UnityEngine.Object.FindObjectsOfType<roadGenScript>().Length;
            dots.Sort();
            string dotStats = ",\"dotLine\":{\"median\":" + F(Math.Round(dots[dots.Count / 2], 1)) + ",\"max\":" + F(Math.Round(dots[dots.Count - 1], 1)) + "},\"exact\":" + (RoadLine.Exact ? "true" : "false") + ",\"paths\":" + RoadLine.PathsMade + ",\"pathError\":" + Str(RoadLine.PathError);
            return "{\"gens\":" + gens + ",\"bones\":" + d.Count + ",\"median\":" + F(Math.Round(d[d.Count / 2], 1)) + ",\"p90\":" + F(Math.Round(d[(int)(d.Count * 0.9)], 1)) + ",\"p99\":" + F(Math.Round(d[(int)(d.Count * 0.99)], 1)) + ",\"max\":" + F(Math.Round(d[d.Count - 1], 1)) + dotStats + "}";
        }

        /// The biomes the main road runs through, from z0 to z1 (km), from its exact path (nothing loaded): each stretch's
        /// biome (the biggest weight at the road), where it starts and how long it is. "Biome@km+length".
        public static string RoadBiomes(double km0, double km1)
        {
            var w = Landscape.World;
            if (w == null) return "not in a Biomes world";
            var rows = new List<string>();
            Core.Biome cur = Core.Biome.Count; double start = km0 * 1000, step = 250;
            for (double z = km0 * 1000; z <= km1 * 1000; z += step)
            {
                double x = RoadLine.XAt(z);
                if (double.IsNaN(x)) x = 0;
                var bw = w.Regions.Weights(x, z);
                Core.Biome b = bw.Get(0); double best = -1;
                for (int i = 0; i < bw.Count; i++) if (bw.Weight(i) > best) { best = bw.Weight(i); b = bw.Get(i); }
                if (b != cur)
                {
                    if (cur != Core.Biome.Count) rows.Add(cur + "@" + F(Math.Round(start / 1000, 2)) + "+" + F(Math.Round((z - start) / 1000, 2)));
                    cur = b; start = z;
                }
            }
            rows.Add(cur + "@" + F(Math.Round(start / 1000, 2)) + "+" + F(Math.Round((km1 * 1000 - start) / 1000, 2)));
            return string.Join("; ", rows);
        }

        /// Road points within `radius` standing over 8 m above the Biomes ground with no bridge: the worst ones, with
        /// the road's height, the ground's, the land's own road height (RoadHeight) and the biome there.
        public static string RoadHigh(double radius)
        {
            var w = Landscape.World;
            if (w == null) return "[]";
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            var rows = new List<(double d, string s)>();
            foreach (var rg in UnityEngine.Object.FindObjectsOfType<roadGenScript>())
                if (rg.chunks != null)
                    foreach (var ch in rg.chunks.Values)
                        if (ch.roads != null)
                            foreach (var road in ch.roads)
                                if (road?.roadElements != null)
                                    foreach (var el in road.roadElements)
                                        if (el?.bonePos != null && el.obj != null)
                                            foreach (var b in el.bonePos)
                                            {
                                                if ((b.x - me.x) * (b.x - me.x) + (b.z - me.z) * (b.z - me.z) > radius * radius) continue;
                                                double g = w.Height(b.x, b.z), d = b.y - g;
                                                if (d <= 8 || w.Bridge(b.x, b.z)) continue;
                                                rows.Add((d, "[" + F(Math.Round(b.x)) + "," + F(Math.Round(b.z)) + "," + F(Math.Round(b.y, 1)) + "," + F(Math.Round(g, 1)) + "," + F(Math.Round(w.RoadHeight(b.x, b.z), 1)) + "," + Str(w.Regions.Weights(b.x, b.z).Own.ToString()) + "," + F(Math.Round(RoadLine.Distance(b.x, b.z), 1)) + "]"));
                                            }
            rows.Sort((a, b) => b.d.CompareTo(a.d));
            var outRows = new List<string>(); for (int i = 0; i < rows.Count && i < 8; i++) outRows.Add(rows[i].s);
            return "{\"count\":" + rows.Count + ",\"worst\":[" + string.Join(",", outRows) + "]}";
        }

        /// The road's sides as built, for every road bone within `radius` of the player: how far the predicted road
        /// surface (RoadLine.RoadY) is from the bone; the terrain the game built (a ray onto the ground tile) 6 m and
        /// 10 m out against the bone (a step at the road's edge); and the steepest slope of that terrain from 6 to 30 m
        /// out, with the land before road shaping (World.Land) for comparison. Bridged bones are left out.
        public static string RoadSides(double radius)
        {
            var w = Landscape.World;
            if (w == null) return "{\"error\":\"not in a Biomes world\"}";
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            int bones = 0, bridged = 0, sides = 0, steps3 = 0, steep = 0, offPath = 0; double offWorst = 0; string offAt = "";
            double predWorst = 0, edgeWorst = 0, slopeWorst = 0, landEdgeWorst = 0, predSum = 0; int predN = 0;
            string predAt = "", edgeAt = "", slopeAt = "";
            foreach (var rg in UnityEngine.Object.FindObjectsOfType<roadGenScript>())
                if (rg.chunks != null)
                    foreach (var ch in rg.chunks.Values)
                        if (ch.roads != null)
                            foreach (var road in ch.roads)
                                if (road?.roadElements != null)
                                    foreach (var el in road.roadElements)
                                    {
                                        if (el?.bonePos == null || el.obj == null) continue;
                                        for (int i = 0; i + 1 < el.bonePos.Count; i++)
                                        {
                                            var b = el.bonePos[i]; var nb = el.bonePos[i + 1];
                                            if ((b.x - me.x) * (b.x - me.x) + (b.z - me.z) * (b.z - me.z) > radius * radius) continue;
                                            bones++;
                                            double off = RoadLine.ExactDist(b.x, b.z);
                                            if (off > 8) { offPath++; if (off > offWorst) { offWorst = off; offAt = F(Math.Round(b.x)) + " " + F(Math.Round(b.z)) + " " + road.roadType; } }
                                            double ry = RoadLine.RoadY(b.x, b.z);
                                            if (!double.IsNaN(ry)) { double e = Math.Abs(ry - b.y); predSum += e; predN++; if (e > predWorst) { predWorst = e; predAt = F(Math.Round(b.x)) + " " + F(Math.Round(b.z)); } }
                                            if (w.Bridge(b.x, b.z) || w.CentreBlend(b.x, b.z) < 0.5) { bridged++; continue; }
                                            double dx = nb.x - b.x, dz = nb.z - b.z, len = Math.Sqrt(dx * dx + dz * dz);
                                            if (len < 0.01) continue;
                                            double rx = dz / len, rz = -dx / len;
                                            foreach (double side in new[] { -1.0, 1.0 })
                                            {
                                                double prev = double.NaN; double prevOut = 0;
                                                foreach (double o in new[] { 6.0, 10.0, 15.0, 20.0, 25.0, 30.0 })
                                                {
                                                    double px = b.x + side * rx * o, pz = b.z + side * rz * o;
                                                    double g = Ground(px, pz, b.y);
                                                    if (double.IsNaN(g)) { prev = double.NaN; continue; }
                                                    if (o <= 10)
                                                    {
                                                        double step = Math.Abs(g - b.y);
                                                        if (o == 6) { sides++; if (step > 3) steps3++; double le = Math.Abs(w.Land(px, pz) - b.y); if (le > landEdgeWorst) landEdgeWorst = le; }
                                                        if (step > edgeWorst) { edgeWorst = step; edgeAt = F(Math.Round(px)) + " " + F(Math.Round(pz)) + " at " + F(o) + " m"; }
                                                    }
                                                    if (!double.IsNaN(prev))
                                                    {
                                                        double sl = Math.Abs(g - prev) / (o - prevOut);
                                                        double land = Math.Abs(w.Land(px, pz) - w.Land(b.x + side * rx * prevOut, b.z + side * rz * prevOut)) / (o - prevOut);
                                                        if (land < 0.4)
                                                        {
                                                            if (sl > 0.7) steep++;
                                                            if (sl > slopeWorst) { slopeWorst = sl; slopeAt = F(Math.Round(px)) + " " + F(Math.Round(pz)); }
                                                        }
                                                    }
                                                    prev = g; prevOut = o;
                                                }
                                            }
                                        }
                                    }
            return "{\"bones\":" + bones + ",\"offPath\":" + offPath + ",\"offWorst\":" + F(Math.Round(offWorst, 1)) + ",\"offAt\":" + Str(offAt) + ",\"bridged\":" + bridged + ",\"predictedMean\":" + F(predN > 0 ? Math.Round(predSum / predN, 3) : -1) +
                   ",\"predictedWorst\":" + F(Math.Round(predWorst, 2)) + ",\"predictedWorstAt\":" + Str(predAt) +
                   ",\"sides\":" + sides + ",\"edgeSteps3m\":" + steps3 + ",\"edgeWorst\":" + F(Math.Round(edgeWorst, 2)) + ",\"edgeWorstAt\":" + Str(edgeAt) +
                   ",\"landEdgeWorst\":" + F(Math.Round(landEdgeWorst, 2)) +
                   ",\"steepSlopes\":" + steep + ",\"slopeWorst\":" + F(Math.Round(slopeWorst, 2)) + ",\"slopeWorstAt\":" + Str(slopeAt) + "}";
        }

        /// The terrain tile's height under global x/z (a ray from above the road's height), NaN if none is built there.
        static double Ground(double x, double z, double near)
        {
            var from = mainscript.UnityPosFromGlobal(new Vector3d(x, near + 300, z));
            double best = double.NaN; float bestDist = float.MaxValue;
            foreach (var hit in Physics.RaycastAll(from, Vector3.down, 1000f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider == null || hit.collider.GetComponentInParent<newTerrainTileScript>() == null) continue;
                if (hit.distance < bestDist) { bestDist = hit.distance; best = mainscript.GlobalFromUnityPos(hit.point).y; }
            }
            return best;
        }

        /// The road generators' height smoothing flags, and the land's road layer at x/z (what the game reads there).
        public static string RoadGens(double x, double z)
        {
            var rows = new List<string>();
            foreach (var rg in UnityEngine.Object.FindObjectsOfType<roadGenScript>())
                rows.Add(rg.name + " smooth=" + rg.temporaryHeightSmoothing + " maxDiff=" + F(rg.temporaryMaxHeightDifference) + " offset=" + F(rg.offsetty) + " main=" + rg.hasMainRoad + " side=" + rg.hasSideRoad);
            var ms = menuhandler.s != null ? menuhandler.s.currentMainMap : null;
            if (ms?.roadGens != null) foreach (var rg in ms.roadGens) rows.Add("map's: " + (rg != null ? rg.name + " smooth=" + rg.temporaryHeightSmoothing : "null"));
            double road = Landscape.Source.Road != null ? Landscape.Source.Road(x, z) : double.NaN;
            var g = ms != null && ms.terrainGenSettings != null && ms.terrainGenSettings.Count > 0 ? ms.terrainGenSettings[0] : null;
            double game = g != null ? g.Height(new Vector3d(x, 0, z)) : double.NaN;
            return string.Join("; ", rows) + " | road layer " + F(Math.Round(road, 2)) + ", game Height " + F(Math.Round(game, 2)) + ", RoadHeight " + F(Math.Round(Landscape.World.RoadHeight(x, z), 2));
        }

        /// Cost of the road distance (exact path vs dot line) and of a full ground height, over n random points within
        /// 3 km of the road around z (paths made first, so this times queries, not path building).
        public static string RoadCost(double z, int n)
        {
            var w = Landscape.World;
            if (w == null) return "not in a Biomes world";
            var rnd = new System.Random(7);
            var xs = new double[n]; var zs = new double[n];
            for (int i = 0; i < n; i++) { zs[i] = z + (rnd.NextDouble() - 0.5) * 8000; double rx = RoadLine.XAt(zs[i]); xs[i] = (double.IsNaN(rx) ? 0 : rx) + (rnd.NextDouble() - 0.5) * 6000; }
            for (int i = 0; i < 200; i++) RoadLine.Distance(xs[i], zs[i]);
            double sum = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < n; i++) sum += RoadLine.Distance(xs[i], zs[i]);
            double exact = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            for (int i = 0; i < n; i++) sum += RoadLine.DotDistance(xs[i], zs[i]);
            double dots = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            for (int i = 0; i < n; i++) sum += w.Height(xs[i], zs[i]);
            double height = sw.Elapsed.TotalMilliseconds;
            return "{\"n\":" + n + ",\"exactMs\":" + F(Math.Round(exact, 1)) + ",\"dotLineMs\":" + F(Math.Round(dots, 1)) + ",\"heightMs\":" + F(Math.Round(height, 1)) + ",\"check\":" + F(Math.Round(sum % 1000, 3)) + "}";
        }

        /// How much of the ground within `radius` of the player is built: of 25 points on a grid, how many a ray down
        /// hits the terrain at (a terrain tile's collider).
        public static int GroundReady(double radius)
        {
            var p = mainscript.s.player.transform.position;
            int hits = 0;
            for (int i = -2; i <= 2; i++)
                for (int j = -2; j <= 2; j++)
                {
                    var from = p + new Vector3((float)(i * radius / 2), 900, (float)(j * radius / 2));
                    foreach (var h in Physics.RaycastAll(from, Vector3.down, 3000f, ~0, QueryTriggerInteraction.Ignore))
                        if (h.collider is MeshCollider && h.collider.GetComponent<newTerrainTileScript>() != null) { hits++; break; }
                }
            return hits;
        }

        // ------------------------------------------------------------------ frame time: what the trees cost

        static float _near0;
        static List<Renderer> _treeRenderers;
        static HashSet<Material> _treeMats;

        /// The renderers of every placed Biomes tree (those using a pack tree template's materials).
        static List<Renderer> TreeRenderers(bool refresh)
        {
            if (_treeRenderers != null && !refresh) return _treeRenderers;
            _treeMats = new HashSet<Material>();
            foreach (var t in PackTrees.Templates)
                if (t != null) foreach (var r in t.GetComponentsInChildren<Renderer>(true)) foreach (var m in r.sharedMaterials) if (m != null) _treeMats.Add(m);
            _treeRenderers = new List<Renderer>();
            foreach (var r in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
            {
                var ms = r.sharedMaterials;
                if (ms.Length > 0 && ms[0] != null && _treeMats.Contains(ms[0])) _treeRenderers.Add(r);
            }
            return _treeRenderers;
        }

        /// Switch one thing about the placed trees, to measure what it costs: hide (renderers off), shadows (casting off),
        /// instancing (GPU instancing on their materials), putback (their visszarako components off), colliders (off),
        /// far (renderers beyond `arg` m off). on = 1 applies it, 0 undoes it. Returns counts.
        static float _lodBias0;

        public static string TreeKnob(string what, int on, float arg)
        {
            if (_lodBias0 <= 0) _lodBias0 = QualitySettings.lodBias;
            var rs = TreeRenderers(true);
            var me = mainscript.s.player.transform.position;
            int n = 0, tris = 0, inView = 0;
            var cam = Camera.main != null ? Camera.main : UnityEngine.Object.FindObjectOfType<Camera>();
            var planes = cam != null ? GeometryUtility.CalculateFrustumPlanes(cam) : null;
            foreach (var r in rs)
            {
                if (r == null) continue;
                n++;
                if (planes != null && GeometryUtility.TestPlanesAABB(planes, r.bounds)) inView++;
                var mf = r.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null && n < 3000) tris += mf.sharedMesh.triangles.Length / 3;
                switch (what)
                {
                    case "hide": r.enabled = on == 0; break;
                    case "shadows": r.shadowCastingMode = on == 1 ? ShadowCastingMode.Off : ShadowCastingMode.On; break;
                    case "far": r.enabled = on == 0 || (r.bounds.center - me).magnitude <= arg; break;
                    case "putback": foreach (var v in r.GetComponentsInParent<visszarako>(true)) v.enabled = on == 0; break;
                    case "colliders": foreach (var c in r.GetComponentsInParent<Collider>(true)) c.enabled = on == 0; break;
                }
            }
            if (what == "instancing") foreach (var m in _treeMats) m.enableInstancing = on == 1;
            // farforest: 0 = every tree an object again (the game's own place/remove), 1 = the far forest
            if (what == "farforest") { FarForest.On = on == 1; if (on == 0) FarForest.Reset(); }
            // near: the far forest's patches from `arg` m (0 = back to the quality setting's)
            if (what == "near") { if (_near0 == 0) _near0 = FarForest.NearM; FarForest.NearM = on == 1 && arg > 0 ? arg : _near0; }
            return "{\"what\":" + Str(what) + ",\"on\":" + on + ",\"renderers\":" + n + ",\"inView\":" + inView + ",\"materials\":" + _treeMats.Count +
                   ",\"trisFirst3000\":" + tris + ",\"shadowDistance\":" + F(QualitySettings.shadowDistance) + ",\"shadowCascades\":" + QualitySettings.shadowCascades + ",\"lodBias\":" + F(QualitySettings.lodBias) +
                   ",\"farChunks\":" + FarForest.Chunks + ",\"farCards\":" + FarForest.Cards + ",\"farOn\":" + (FarForest.On ? "true" : "false") + ",\"farError\":" + Str(FarForest.LastError) +
                   ",\"impostors\":" + Impostors.Made + ",\"impostorsFailed\":" + Impostors.Failed + ",\"impostorError\":" + Str(Impostors.LastError) + "}";
        }

        /// What stands at a point, top down: the highest solid thing (not a tree, nothing that moves) and whether
        /// anything solid is within `below`..`above` m of height y.
        static void Column(double x, double z, double y, double below, double above, out double top, out bool support, out string topName)
        {
            top = double.MinValue; support = false; topName = "";
            var from = mainscript.UnityPosFromGlobal(new Vector3d(x, y + 300, z));
            foreach (var hit in Physics.RaycastAll(from, Vector3.down, 1200f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider is CapsuleCollider || hit.rigidbody != null) continue;
                double hy = mainscript.GlobalFromUnityPos(hit.point).y;
                if (hy > top) { top = hy; topName = hit.collider.name; }
                if (hy >= y - below && hy <= y + above) support = true;
            }
        }

        /// The road and buildings around the player (the chunks the generators hold, within `radius` m): road bones with
        /// something solid more than 1.5 m above the road (a wall across it), bones with nothing under the wheels (a
        /// gap: a car falls), bones high over the ground with no bridge planned, and buildings whose ground is uneven
        /// (more than 3 m between the corners of a 16 m square around them).
        public static string RoadSurvey(double radius)
        {
            var w = Landscape.World;
            if (w == null) return "{\"error\":\"not in a Biomes world\"}";
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            int bones = 0, walls = 0, gaps = 0, floating = 0, bridgeBones = 0;
            var ex = new List<string>();
            foreach (var rg in UnityEngine.Object.FindObjectsOfType<roadGenScript>())
                if (rg.chunks != null)
                    foreach (var ch in rg.chunks.Values)
                        if (ch.roads != null)
                            foreach (var road in ch.roads)
                                if (road?.roadElements != null)
                                    foreach (var el in road.roadElements)
                                        if (el?.bonePos != null)
                                            foreach (var b in el.bonePos)
                                            {
                                                if ((b.x - me.x) * (b.x - me.x) + (b.z - me.z) * (b.z - me.z) > radius * radius) continue;
                                                bones++;
                                                Column(b.x, b.z, b.y, 1.0, 1.5, out double top, out bool support, out string topName);
                                                bool bridge = w.Bridge(b.x, b.z);
                                                if (bridge) bridgeBones++;
                                                if (top > b.y + 1.5) { walls++; if (ex.Count < 12) ex.Add("wall at " + F(Math.Round(b.x)) + " " + F(Math.Round(b.z)) + ": " + topName + " " + F(Math.Round(top - b.y, 1)) + " m above"); }
                                                else if (!support) { gaps++; if (ex.Count < 12) ex.Add("gap at " + F(Math.Round(b.x)) + " " + F(Math.Round(b.z)) + (bridge ? " (bridge)" : "") + ": top " + topName + " " + F(Math.Round(top - b.y, 1)) + " m"); }
                                                else if (!bridge && b.y - w.Height(b.x, b.z) > 8) floating++;
                                            }
            int pois = 0, slanted = 0;
            var map = menuhandler.s != null ? menuhandler.s.currentMainMap : null;
            if (map != null && map.poiGens != null)
                foreach (var gen in map.poiGens)
                    if (gen != null)
                        foreach (var ch in gen.chunks.Values)
                            foreach (var poi in ch.pois.Values)
                            {
                                var p = poi.pos;
                                if ((p.x - me.x) * (p.x - me.x) + (p.z - me.z) * (p.z - me.z) > radius * radius) continue;
                                pois++;
                                double lo = double.MaxValue, hi = double.MinValue;
                                foreach (var (dx, dz) in new[] { (-8.0, -8.0), (8.0, -8.0), (-8.0, 8.0), (8.0, 8.0) })
                                {
                                    // the terrain the game built there (it flattens the ground under a building), from
                                    // just above the building's floor down; else the world's own height
                                    double g = w.Height(p.x + dx, p.z + dz);
                                    var from = mainscript.UnityPosFromGlobal(new Vector3d(p.x + dx, p.y + 2, p.z + dz));
                                    if (Physics.Raycast(from, Vector3.down, out var hit, 200f, ~0, QueryTriggerInteraction.Ignore)) g = mainscript.GlobalFromUnityPos(hit.point).y;
                                    lo = Math.Min(lo, g); hi = Math.Max(hi, g);
                                }
                                if (hi - lo > 3) { slanted++; if (ex.Count < 16) ex.Add("building at " + F(Math.Round(p.x)) + " " + F(Math.Round(p.z)) + ": ground " + F(Math.Round(hi - lo, 1)) + " m uneven"); }
                            }
            return "{\"bones\":" + bones + ",\"walls\":" + walls + ",\"gaps\":" + gaps + ",\"floating\":" + floating + ",\"bridgeBones\":" + bridgeBones +
                   ",\"buildings\":" + pois + ",\"slanted\":" + slanted + ",\"bridgesBuilt\":" + Biomes.Bridges.Built + ",\"examples\":" + Str(string.Join("; ", ex)) + "}";
        }

        static carscript _car;

        /// Put the car nearest the player on the road at global x/z, facing along the road (north), at `speed` m/s.
        public static string CarOnRoad(double x, double z, float speed) => CarOnRoadToward(x, z, speed, double.NaN, double.NaN);

        /// As CarOnRoad, facing along the road towards global tx/tz (NaN: the road's own direction).
        public static string CarOnRoadToward(double x, double z, float speed, double tx, double tz)
        {
            var r = RoadAt(x, z);
            if (r == "none") return "{\"error\":\"no road\"}";
            var f = r.Split(' ');
            double bx = double.Parse(f[0], CultureInfo.InvariantCulture), bz = double.Parse(f[1], CultureInfo.InvariantCulture);
            var dir = new Vector3(float.Parse(f[2], CultureInfo.InvariantCulture), 0, float.Parse(f[3], CultureInfo.InvariantCulture)).normalized;
            if (!double.IsNaN(tx) && dir.x * (tx - bx) + dir.z * (tz - bz) < 0) dir = -dir;
            var me = mainscript.s.player.transform.position;
            _car = null; float best = float.MaxValue;
            foreach (var c in UnityEngine.Object.FindObjectsOfType<carscript>())
            {
                float d = (c.transform.position - me).sqrMagnitude;
                if (d < best) { best = d; _car = c; }
            }
            if (_car == null) return "{\"error\":\"no car\"}";
            double y = RoadY(bx, bz) + 1.0;
            var rb = _car.GetComponent<Rigidbody>();
            var pos = mainscript.UnityPosFromGlobal(new Vector3d(bx, y, bz));
            var rot = Quaternion.LookRotation(dir, Vector3.up);
            _car.transform.SetPositionAndRotation(pos, rot);
            if (rb != null) { rb.position = pos; rb.rotation = rot; rb.velocity = dir * speed; rb.angularVelocity = Vector3.zero; }
            _car.BhandBrake = false; _car.handbrake = 0;   // a spawned car stands with its handbrake on
            return "{\"car\":" + Str(_car.name) + ",\"at\":[" + F(bx) + "," + F(y) + "," + F(bz) + "],\"local\":[" + F(pos.x) + "," + F(pos.y) + "," + F(pos.z) + "]}";
        }

        /// The road's own height at the bone nearest global x/z (the chunks held).
        static double RoadY(double x, double z)
        {
            double best = double.MaxValue, y = double.NaN;
            foreach (var rg in UnityEngine.Object.FindObjectsOfType<roadGenScript>())
                if (rg.chunks != null)
                    foreach (var ch in rg.chunks.Values)
                        if (ch.roads != null)
                            foreach (var road in ch.roads)
                                if (road?.roadElements != null)
                                    foreach (var el in road.roadElements)
                                        if (el?.bonePos != null)
                                            foreach (var b in el.bonePos)
                                            {
                                                double d = (b.x - x) * (b.x - x) + (b.z - z) * (b.z - z);
                                                if (d < best) { best = d; y = b.y; }
                                            }
            return y;
        }

        /// The car CarOnRoad placed: where it is, how fast, and how far above the road under it (negative: below).
        public static string CarState()
        {
            if (_car == null) return "{\"error\":\"no car\"}";
            var g = mainscript.GlobalFromUnityPos(_car.transform.position);
            var rb = _car.GetComponent<Rigidbody>();
            var w = Landscape.World;
            return "{\"pos\":[" + F(Math.Round(g.x, 1)) + "," + F(Math.Round(g.y, 2)) + "," + F(Math.Round(g.z, 1)) + "],\"speed\":" + F(Math.Round(rb != null ? rb.velocity.magnitude : 0, 1)) +
                   ",\"y\":" + F(Math.Round(g.y, 2)) + ",\"up\":" + F(Math.Round(_car.transform.up.y, 2)) + ",\"aboveRoad\":" + (double.IsNaN(RoadY(g.x, g.z)) ? "null" : F(Math.Round(g.y - RoadY(g.x, g.z), 2))) + ",\"bridge\":" + (w != null && w.Bridge(g.x, g.z) ? "true" : "false") + "}";
        }

        /// Pick a terrain in TLD Revamp's new-game Terrain dropdown by its shown name, as a player's click does (the
        /// dropdown's own value-changed listener runs). Returns the options and what was picked.
        public static string PickTerrain(string name)
        {
            name = (name ?? "").Trim().Trim('"').Replace('_', ' ');   // the bridge splits arguments at spaces: "Main_road_only"
            foreach (var dd in Resources.FindObjectsOfTypeAll<TMPro.TMP_Dropdown>())
            {
                if (dd == null || dd.name != "DropdownTerrain" || !dd.gameObject.scene.IsValid()) continue;
                var names = dd.options.ConvertAll(o => o.text);
                int i = names.IndexOf(name);
                if (i < 0) return "{\"error\":" + Str("no option " + name) + ",\"options\":" + Str(string.Join("|", names)) + "}";
                dd.value = i;
                return "{\"picked\":" + Str(dd.options[dd.value].text) + ",\"chosen\":" + (Landscape.Source.ChosenForNewGame ? "true" : "false") +
                       ",\"options\":" + Str(string.Join("|", names)) + "}";
            }
            return "{\"error\":\"no Terrain dropdown on the new-game screen\"}";
        }

        /// The points the in-game and off-game heights are compared at (BiomeMap `grid`): beside the road (two game runs
        /// must agree there) and 6-12 km away (off-game, where the road is a straight line, must agree there too).
        public static readonly double[] GridX = { -12000, -6000, -800, 300, 6000, 12000 };   // 6 km+ out: the road no longer shapes the land
        public static readonly double[] GridZ = { -60000, 0, 5000, 20000, 50000, 100000, 250000, 400000 };

        /// The world's heights and biomes at the grid points (to the last bit), and, where the terrain is loaded under
        /// one, the height of the terrain the game really built there.
        public static string Grid()
        {
            var w = Landscape.World;
            if (w == null) return "{\"error\":\"not in a Biomes world\"}";
            var sb = new StringBuilder("{\"seed\":").Append(WorldChoice.Seed).Append(",\"points\":[");
            bool first = true;
            foreach (var z in GridZ)
                foreach (var x in GridX)
                {
                    if (!first) sb.Append(','); first = false;
                    var bw = w.Regions.Weights(x, z);
                    sb.Append("{\"x\":").Append(F(x)).Append(",\"z\":").Append(F(z)).Append(",\"h\":").Append(F(w.Height(x, z, bw)))
                      .Append(",\"road\":").Append(F(w.RoadHeight(x, z))).Append(",\"own\":").Append(Str(bw.Own.ToString()))
                      .Append(",\"hills\":").Append(F(bw.Of(Core.Biome.Hills)))
                      .Append(",\"roadDist\":").Append(F(Math.Round(w.RoadDistance(x, z))));   // the real road's line: the off-game tool assumes x = 0
                    var top = mainscript.UnityPosFromGlobal(new Vector3d(x, w.Height(x, z, bw) + 600, z));
                    // the lowest solid thing under the point that is not a tree or something that moves: the ground
                    RaycastHit? ground = null;
                    foreach (var hit in Physics.RaycastAll(top, Vector3.down, 2000f, ~0, QueryTriggerInteraction.Ignore))
                        if (!(hit.collider is CapsuleCollider) && hit.rigidbody == null && (ground == null || hit.distance > ground.Value.distance)) ground = hit;
                    if (ground != null)
                        sb.Append(",\"built\":").Append(F(mainscript.GlobalFromUnityPos(ground.Value.point).y)).Append(",\"builtBy\":").Append(Str(ground.Value.collider.name));
                    sb.Append('}');
                }
            return sb.Append("]}").ToString();
        }

        /// The land across the 10 km lines round chunk i/j (all four sides), every `every` m: how many places step by more
        /// than 1 m within 1 m, and the highest steps (m at x,z) with the road distances either side. `know` 0/1: with the
        /// distance fields' edges as before / as now (RoadLine.EdgesKnow; stays that way: for a test's own world).
        public static string EdgeSteps(int i, int j, double every, int know)
        {
            var w = Landscape.World; double c = RoadLine.ChunkSize; if (w == null || c <= 0) return "no world";
            if (RoadLine.EdgesKnow != (know != 0)) { RoadLine.EdgesKnow = know != 0; RoadLine.ForgetDistances(); }
            var ci = System.Globalization.CultureInfo.InvariantCulture; var t = System.Diagnostics.Stopwatch.StartNew();
            long f0 = RoadLine.FieldsMade, e0 = RoadLine.EdgeTicks, p0 = RoadLine.PathsMade; int n = 0, over = 0, over10 = 0; var worst = new List<(double d, string s)>();
            for (int side = 0; side < 4; side++)
                for (double a = every / 2; a < c; a += every)
                {
                    double line = ((side < 2 ? i : j) + (side % 2 == 0 ? -0.5 : 0.5)) * c, along = ((side < 2 ? j : i) - 0.5) * c + a;
                    double ax = side < 2 ? line - 0.5 : along, az = side < 2 ? along : line - 0.5, bx = side < 2 ? line + 0.5 : along, bz = side < 2 ? along : line + 0.5;
                    double d = Math.Abs(Landscape.Ground(ax, az) - Landscape.Ground(bx, bz)); n++;
                    // (a sheer canyon wall is as steep: it only counts where the road distances disagree)
                    double ra = RoadLine.Distance(ax, az), rb = RoadLine.Distance(bx, bz);
                    if (d <= 1 || Math.Abs(ra - rb) < 3) continue;
                    over++; if (d > 10) over10++;
                    worst.Add((d, string.Format(ci, "{0:F0}m@{1:F0},{2:F0}(road {3:F0}/{4:F0})", d, ax, az, ra, rb)));
                }
            worst.Sort((p, q) => q.d.CompareTo(p.d)); if (worst.Count > 4) worst.RemoveRange(4, worst.Count - 4);
            return string.Format(ci, "know {0}: {1} places, {2} over 1 m, {3} over 10 m; {4} fields, edges {5:F0} ms, all {6} ms, {8} chunks' roads planned; {7}", know, n, over, over10,
                RoadLine.FieldsMade - f0, (RoadLine.EdgeTicks - e0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency, t.ElapsedMilliseconds, string.Join(" ", worst.ConvertAll(q => q.s)), RoadLine.PathsMade - p0);
        }

        /// Stand on the ground at global x/z (plus `above` m) and face the point lx/lz: for screenshots.
        public static string Look(double x, double z, double lx, double lz, double above)
        {
            var w = Landscape.World;
            if (w == null || mainscript.s == null || mainscript.s.player == null) return "not in a Biomes world";
            // the ground really there: next to the road the terrain follows the road's height, which in a canyon
            // descent runs far above the biome's own ground (w.Height); stand on the loaded terrain when there is one
            double y = w.Height(x, z);
            var top = mainscript.UnityPosFromGlobal(new Vector3d(x, Math.Max(y, w.RoadHeight(x, z)) + 600, z));
            float nearest = float.MaxValue;
            foreach (var hit in Physics.RaycastAll(top, Vector3.down, 2000f, ~0, QueryTriggerInteraction.Ignore))
            {
                // not a tree (ours have capsules) and nothing that moves (the player, cars, loose items)
                if (hit.collider is CapsuleCollider || hit.rigidbody != null || hit.distance >= nearest) continue;
                nearest = hit.distance;
                y = mainscript.GlobalFromUnityPos(hit.point).y;
            }
            y += 1.0 + above;
            var u = mainscript.UnityPosFromGlobal(new Vector3d(x, y, z));
            float yaw = (float)(Math.Atan2(lx - x, lz - z) * 180.0 / Math.PI);
            mainscript.s.player.Teleport(u, new Vector3(0f, yaw, 0f));
            mainscript.s.player.FxRot = 0f;
            return "at " + F(Math.Round(x)) + "," + F(Math.Round(y)) + "," + F(Math.Round(z)) + " yaw " + F(Math.Round(yaw));
        }

        /// Paint the ground in 25 m bands of pure colour channels (Landscape.BandSet) for the next terrain made: 1 on, 0 off.
        public static string ColourBands(int on) { Landscape.Bands = on; return "bands " + on; }

        /// The renderers whose screen bounds hold screen point sx/sy (pixels from the top left, as in a shot) within
        /// `range` m of the camera, nearest first: object name, distance and its materials' main textures.
        public static string OnScreen(float sx, float sy, float range)
        {
            var cam = Camera.main != null ? Camera.main : UnityEngine.Object.FindObjectOfType<Camera>();
            if (cam == null) return "no camera";
            float px = sx / 1280f * cam.pixelWidth, py = cam.pixelHeight - sy / 720f * cam.pixelHeight;
            var rows = new List<(float d, string s)>();
            foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (r == null || !r.isVisible) continue;
                var b = r.bounds;
                float d = Vector3.Distance(cam.transform.position, b.center);
                if (d > range) continue;
                Vector3 lo = new Vector3(float.MaxValue, float.MaxValue), hi = new Vector3(float.MinValue, float.MinValue);
                bool behind = false;
                for (int i = 0; i < 8; i++)
                {
                    var c = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = cam.WorldToScreenPoint(c);
                    if (p.z < 0) { behind = true; break; }
                    lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p);
                }
                if (behind || px < lo.x || px > hi.x || py < lo.y || py > hi.y) continue;
                var tex = new List<string>();
                foreach (var m in r.sharedMaterials) if (m != null && m.mainTexture != null) tex.Add(m.mainTexture.name);
                rows.Add((d, r.transform.root.name + "/" + r.name + " " + F(Math.Round(d, 1)) + " m: " + string.Join(",", tex)));
            }
            rows.Sort((a, b) => a.d.CompareTo(b.d));
            var sb = new List<string>(); for (int i = 0; i < rows.Count && i < 12; i++) sb.Add(rows[i].s);
            return string.Join(" | ", sb);
        }

        /// The visible renderers whose root and material hold these words, by object name: how many of each.
        public static string VisibleNames(string root, string mat)
        {
            var d = new Dictionary<string, int>();
            foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (r == null || !r.isVisible || r.sharedMaterial == null || !r.transform.root.name.Contains(root) || !r.sharedMaterial.name.Contains(mat)) continue;
                var mf = r.GetComponent<MeshFilter>();
                string k = r.name + "<" + (r.transform.parent != null ? r.transform.parent.name : "") + " mesh " + (mf != null && mf.sharedMesh != null ? mf.sharedMesh.name + (mf.sharedMesh.isReadable ? "" : " locked") : "-") + " inst " + r.sharedMaterial.enableInstancing + " " + r.sharedMaterial.shader.name + " lod " + (r.GetComponentInParent<LODGroup>() != null);
                d.TryGetValue(k, out int n); d[k] = n + 1;
            }
            var l = new List<KeyValuePair<string, int>>(d); l.Sort((a, b) => b.Value.CompareTo(a.Value));
            var o = new List<string>(); for (int i = 0; i < l.Count && i < 30; i++) o.Add(l[i].Value + "x " + l[i].Key);
            return string.Join("; ", o);
        }

        static readonly List<Renderer> _hiddenBy = new List<Renderer>();
        /// Those renderers off (1) or everything back (0): what they cost.
        public static string HideBy(string root, string mat, int hide)
        {
            if (hide == 0) { foreach (var r in _hiddenBy) if (r != null) r.enabled = true; int n = _hiddenBy.Count; _hiddenBy.Clear(); return "back " + n; }
            foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                if (r != null && r.enabled && r.sharedMaterial != null && r.transform.root.name.Contains(root) && r.sharedMaterial.name.Contains(mat)) { r.enabled = false; _hiddenBy.Add(r); }
            return "hidden " + _hiddenBy.Count;
        }

        /// The visible renderers by material, most first: how many, thousand triangles, how many cast shadows.
        public static string VisibleBy(int top)
        {
            var d = new Dictionary<string, (int n, long t, int s)>();
            foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (r == null || !r.isVisible) continue;
                long t = 0; var mf = r.GetComponent<MeshFilter>(); if (mf != null && mf.sharedMesh != null) for (int i = 0; i < mf.sharedMesh.subMeshCount; i++) t += mf.sharedMesh.GetIndexCount(i) / 3;
                string k = r.transform.root.name.Split('(')[0] + "/" + (r.sharedMaterial != null ? r.sharedMaterial.name.Replace(" (Instance)", "") : "-");
                d.TryGetValue(k, out var v); d[k] = (v.n + r.sharedMaterials.Length, v.t + t, v.s + (r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off ? 1 : 0));
            }
            var l = new List<KeyValuePair<string, (int n, long t, int s)>>(d); l.Sort((a, b) => b.Value.n.CompareTo(a.Value.n));
            var o = new List<string>(); for (int i = 0; i < l.Count && i < top; i++) o.Add($"{l[i].Key} {l[i].Value.n} draws {l[i].Value.t / 1000}k {l[i].Value.s} cast");
            return string.Join("; ", o);
        }

        /// What the cameras draw now: visible renderers, those casting shadows, their materials and triangles, split by
        /// Biomes' trees (ObjGenParent: the spawner's objects; BiomesFarForest: the far cards) and everything else.
        public static string Visible()
        {
            int all = 0, shadow = 0, mats = 0, scen = 0, far = 0; long tris = 0, scenTris = 0;
            foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (r == null || !r.isVisible) continue;
                all++;
                if (r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off) shadow++;
                mats += r.sharedMaterials.Length;
                long t = 0;
                if (r is MeshRenderer) { var mf = r.GetComponent<MeshFilter>(); if (mf != null && mf.sharedMesh != null) for (int i = 0; i < mf.sharedMesh.subMeshCount; i++) t += mf.sharedMesh.GetIndexCount(i) / 3; }
                tris += t;
                string root = r.transform.root.name;
                if (root.StartsWith("ObjGenParent")) { scen++; scenTris += t; }
                else if (root.StartsWith("BiomesFar")) far++;
            }
            return "{\"renderers\":" + all + ",\"shadowCasters\":" + shadow + ",\"materials\":" + mats + ",\"tris\":" + tris +
                   ",\"scenery\":" + scen + ",\"sceneryTris\":" + scenTris + ",\"farCards\":" + far + "}";
        }

        /// GPU instancing on the tree materials on or off (PackTrees.SetInstancing).
        public static string Instancing(int on) => "materials: " + PackTrees.SetInstancing(on != 0) + ", instancing " + (on != 0);

        /// Shaders and materials whose name holds `part` (any case): each material's shader, render queue, keywords,
        /// float/colour/texture properties with values, and how many renderers use it.
        public static string ShaderInfo(string part)
        {
            part = part.ToLowerInvariant();
            var sb = new List<string>();
            foreach (var sh in Resources.FindObjectsOfTypeAll<Shader>())
                if (sh != null && sh.name.ToLowerInvariant().Contains(part))
                {
                    var props = new List<string>();
                    for (int i = 0; i < sh.GetPropertyCount(); i++) props.Add(sh.GetPropertyName(i) + ":" + sh.GetPropertyType(i));
                    sb.Add("SHADER " + sh.name + " queue " + sh.renderQueue + " [" + string.Join(" ", props) + "]");
                }
            var users = new Dictionary<Material, int>();
            foreach (var r in Resources.FindObjectsOfTypeAll<Renderer>())
                if (r != null) foreach (var m in r.sharedMaterials) if (m != null) users[m] = users.TryGetValue(m, out int k) ? k + 1 : 1;
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (m == null || m.shader == null) continue;
                if (!(m.name.ToLowerInvariant().Contains(part) || m.shader.name.ToLowerInvariant().Contains(part))) continue;
                var vals = new List<string>();
                var sh = m.shader;
                for (int i = 0; i < sh.GetPropertyCount(); i++)
                {
                    string n = sh.GetPropertyName(i);
                    switch (sh.GetPropertyType(i))
                    {
                        case UnityEngine.Rendering.ShaderPropertyType.Float: case UnityEngine.Rendering.ShaderPropertyType.Range: vals.Add(n + "=" + F(Math.Round(m.GetFloat(n), 3))); break;
                        case UnityEngine.Rendering.ShaderPropertyType.Color: vals.Add(n + "=" + m.GetColor(n)); break;
                        case UnityEngine.Rendering.ShaderPropertyType.Vector: vals.Add(n + "=" + m.GetVector(n)); break;
                        case UnityEngine.Rendering.ShaderPropertyType.Texture: var t = m.GetTexture(n); vals.Add(n + "=" + (t != null ? t.name + "(" + t.width + "x" + t.height + ")" : "none")); break;
                    }
                }
                sb.Add("MAT " + m.name + " shader " + sh.name + " queue " + m.renderQueue + " users " + (users.TryGetValue(m, out int u) ? u : 0) + " kw [" + string.Join(" ", m.shaderKeywords) + "] " + string.Join(" ", vals));
            }
            return string.Join(" || ", sb);
        }

        /// Water surfaces: tiles sampled, wet ones, waiting, cost per sample.
        public static string Water() => WaterSurfaces.Stats + " held blocks " + RoadLine.HeldBlocks + ", " + F(Math.Round(RoadLine.HeldTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency)) + " ms; all sampling " + F(Math.Round(WaterSurfaces.SampleTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency)) + " ms, points " + WaterSurfaces.Samples;

        /// The first places with water from z0 north: a river crossing of the road (its x, z, level, the road's height,
        /// a bridge there) and the first lake within 8 km of the road (its middle, radius, level).
        public static string WaterSpots(double z0, double km)
        {
            var w = Landscape.World;
            if (w == null) return "{\"error\":\"not in a Biomes world\"}";
            var sb = new List<string>();
            for (double z = z0; z < z0 + km * 1000; z += 50)
            {
                double x = RoadLine.XAt(z); if (double.IsNaN(x)) x = 0;
                if (w.Waters.RiverUnder(x, z, w.Regions.Weights(x, z)) > 0.9)
                {
                    double lvl = w.Waters.Level(x, z);
                    sb.Add("\"river\":[" + F(Math.Round(x)) + "," + F(z) + "," + F(Math.Round(lvl, 1)) + "," + F(Math.Round(w.RoadHeight(x, z), 1)) + "," + (w.Bridge(x, z, 4) ? "true" : "false") + "]");
                    break;
                }
            }
            for (double z = z0; z < z0 + km * 1000; z += 10)
            {
                double x = RoadLine.XAt(z); if (double.IsNaN(x)) x = 0;
                if (w.Waters.Ford(x, z, w.Regions.Weights(x, z)))
                {
                    sb.Add("\"ford\":[" + F(Math.Round(x, 1)) + "," + F(z) + "," + F(Math.Round(w.WaterLevel(x, z), 2)) + "," + F(Math.Round(w.RoadSurface(x, z), 2)) + "]");
                    break;
                }
            }
            for (int j = (int)Math.Floor(z0 / Core.Water.LakeCell); j < (z0 + km * 1000) / Core.Water.LakeCell; j++)
            {
                bool done = false;
                for (int i = -1; i <= 0 && !done; i++)
                {
                    var l = w.Waters.LakeOf(i, j);
                    if (!l.Exists || Math.Abs(l.X) > 8000) continue;
                    sb.Add("\"lake\":[" + F(Math.Round(l.X)) + "," + F(Math.Round(l.Z)) + "," + F(Math.Round(l.Radius)) + "," + F(Math.Round(l.Level, 1)) + "]");
                    done = true;
                }
                if (done) break;
            }
            return "{" + string.Join(",", sb) + "}";
        }

        /// The first canyon river from z0 north within `km` km and 8 km of the road: its x, z and level.
        public static string CanyonRiverAt(double z0, double km)
        {
            var w = Landscape.World;
            if (w == null) return "{}";
            for (double z = z0; z < z0 + km * 1000; z += 100)
                for (double x = -8000; x <= 8000; x += 40)
                {
                    var bw = w.Regions.Weights(x, z);
                    if (bw.Of(Core.Biome.CanyonLand) < 0.9) continue;
                    if (w.Waters.CanyonRiver(x, z, bw, w.RoadDistance(x, z), out double tc, out double lvl) >= Core.Water.Wet && tc < 0.5)
                        return "{\"x\":" + F(x) + ",\"z\":" + F(z) + ",\"level\":" + F(Math.Round(lvl, 2)) + "}";
                }
            return "{}";
        }

        /// Floating: bodies watched, afloat now, engines stalled.
        public static string Afloat() => Buoyancy.Stats;

        /// The nearest car to the player put `above` m over the water's surface at global x/z, level, at rest.
        public static string CarIntoWater(double x, double z, double above)
        {
            var w = Landscape.World;
            if (w == null) return "not in a Biomes world";
            double level = w.WaterLevel(x, z);
            if (double.IsNaN(level)) return "no water at " + F(x) + " " + F(z);
            var me = mainscript.s.player.transform.position;
            carscript car = _car; float best = float.MaxValue;   // the test car once CarOnRoad has picked it
            if (car == null)
                foreach (var c in UnityEngine.Object.FindObjectsOfType<carscript>())
                {
                    float d = (c.transform.position - me).sqrMagnitude;
                    if (d < best) { best = d; car = c; }
                }
            if (car == null) return "no car";
            var rb = car.GetComponent<Rigidbody>();
            car.transform.SetPositionAndRotation(mainscript.UnityPosFromGlobal(new Vector3d(x, level + above, z)), Quaternion.identity);
            if (rb != null) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            return "car " + car.name + " mass " + F(rb != null ? Math.Round(rb.mass) : 0) + " at level " + F(Math.Round(level, 2));
        }

        /// The nearest car: its height over the water's surface below it, its speed, its engine's rpm.
        public static string CarInWater()
        {
            var w = Landscape.World;
            var me = mainscript.s.player.transform.position;
            carscript car = _car; float best = float.MaxValue;   // the test car once CarOnRoad has picked it
            if (car == null)
                foreach (var c in UnityEngine.Object.FindObjectsOfType<carscript>())
                {
                    float d = (c.transform.position - me).sqrMagnitude;
                    if (d < best) { best = d; car = c; }
                }
            if (car == null || w == null) return "{}";
            var rb = car.GetComponent<Rigidbody>();
            var g = mainscript.GlobalFromUnityPos(rb != null ? rb.worldCenterOfMass : car.transform.position);
            double level = w.WaterLevel(g.x, g.z);
            return "{\"above\":" + F(Math.Round(g.y - level, 2)) + ",\"x\":" + F(Math.Round(g.x, 1)) + ",\"z\":" + F(Math.Round(g.z, 1)) + ",\"speed\":" + F(rb != null ? Math.Round(rb.velocity.magnitude, 2) : 0) +
                   ",\"rpm\":" + F(car.Engine != null ? Math.Round(car.Engine.rpm) : -1) + "}";
        }

        /// The nearest rigidbody whose name holds `part`, put `above` m over the water at global x/z (dx east of it).
        public static string ItemIntoWater(string part, double x, double z, double above)
        {
            var rb = NearestBody(part);
            var w = Landscape.World;
            if (rb == null || w == null) return "none";
            double level = w.WaterLevel(x, z);
            if (double.IsNaN(level)) return "no water";
            rb.transform.position = mainscript.UnityPosFromGlobal(new Vector3d(x, level + above, z));
            rb.velocity = Vector3.zero;
            return rb.name + " mass " + F(Math.Round(rb.mass, 1));
        }

        /// The nearest rigidbody whose name holds `part`: its height over the water's surface there.
        public static string ItemAbove(string part)
        {
            var rb = NearestBody(part);
            var w = Landscape.World;
            if (rb == null || w == null) return "none";
            var g = mainscript.GlobalFromUnityPos(rb.worldCenterOfMass);
            return F(Math.Round(g.y - w.WaterLevel(g.x, g.z), 2));
        }

        static Rigidbody NearestBody(string part)
        {
            var me = mainscript.s.player.transform.position;
            Rigidbody best = null; float bd = float.MaxValue;
            foreach (var rb in UnityEngine.Object.FindObjectsOfType<Rigidbody>())
            {
                if (rb == null || rb.name.IndexOf(part, StringComparison.OrdinalIgnoreCase) < 0) continue;
                float d = (rb.position - me).sqrMagnitude;
                if (d < bd) { bd = d; best = rb; }
            }
            return best;
        }

        /// What a ground colour costs, piece by piece (us per call) over n random points within `radius` m of the
        /// player: road distance, biome weights, water level, the whole colour, the ground height, the road layer.
        public static string ColourCost(int n, double radius)
        {
            var w = Landscape.World;
            if (w == null) return "{}";
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            var rnd = new System.Random(7);
            var xs = new double[n]; var zs = new double[n];
            for (int i = 0; i < n; i++) { xs[i] = me.x + (rnd.NextDouble() * 2 - 1) * radius; zs[i] = me.z + (rnd.NextDouble() * 2 - 1) * radius; }
            var sw = new System.Diagnostics.Stopwatch(); double sink = 0;
            var rows = new List<string>();
            void Time(string name, Func<int, double> f)
            {
                sw.Restart(); for (int i = 0; i < n; i++) sink += f(i); sw.Stop();
                rows.Add("\"" + name + "\":" + F(Math.Round(sw.Elapsed.TotalMilliseconds * 1000 / n, 1)));
            }
            Time("distance", i => RoadLine.Distance(xs[i], zs[i]));
            Time("distance2", i => RoadLine.Distance(xs[i] + 0.5, zs[i]));
            Time("weights", i => w.Regions.Weights(xs[i], zs[i]).W0);
            Time("level", i => w.WaterLevel(xs[i], zs[i]));
            Time("colour", i => Landscape.Colour(xs[i], zs[i], 10).r);
            Time("height", i => w.Height(xs[i], zs[i]));
            Time("road", i => w.RoadHeight(xs[i], zs[i]));
            Time("linkdist", i => RoadLine.ExactDist(xs[i], zs[i]));
            return "{" + string.Join(",", rows) + ",\"sink\":" + (sink > 0 ? 1 : 0) + "}";
        }

        /// Holds the time of day for review shots: sets the day clock's start so its time is `t` (seconds into the
        /// day cycle; below 0: the time now, returned to hold later).
        /// The steepest ground within `radius` of (x, z) where `biome` has most of the weight (40 m grid): where, how
        /// high, and which way is downhill (for a camera looking at a mesa side or badlands slope from below).
        public static string Cliff(double x, double z, double radius, string biome)
        {
            var w = Landscape.World;
            if (w == null) return "not in a Biomes world";
            var want = (Core.Biome)Enum.Parse(typeof(Core.Biome), biome);
            double best = -1, bx = 0, bz = 0, gx = 0, gz = 0, bh = 0; const double g = 40;
            for (double ax = x - radius; ax <= x + radius; ax += g)
                for (double az = z - radius; az <= z + radius; az += g)
                {
                    var bw = w.Regions.Weights(ax, az); double wt = 0;
                    for (int i = 0; i < bw.Count; i++) if (bw.Get(i) == want) wt = bw.Weight(i);
                    if (wt < 0.8) continue;
                    double dx = w.Height(ax + 10, az) - w.Height(ax - 10, az), dz = w.Height(ax, az + 10) - w.Height(ax, az - 10);
                    double s = Math.Sqrt(dx * dx + dz * dz) / 20;
                    if (s > best) { best = s; bx = ax; bz = az; gx = -dx; gz = -dz; bh = w.Height(ax, az); }
                }
            if (best < 0) return "none";
            double n = Math.Sqrt(gx * gx + gz * gz); if (n == 0) n = 1;
            return F(bx) + " " + F(bz) + " " + F(Math.Round(gx / n, 3)) + " " + F(Math.Round(gz / n, 3)) + " " + F(Math.Round(bh, 1)) + " " + F(Math.Round(best, 2));
        }

        /// The test car's engine through its own key and starter (`on` 1: key on and crank, 2: key on, 0: key off, -1:
        /// only read), and what it does: rpm, running, the starter, Buoyancy's stall.
        public static string EngineRun(int on)
        {
            var me = mainscript.s.player.transform.position;
            carscript car = _car; float best = float.MaxValue;   // the test car once CarOnRoad has picked it
            if (car == null)
                foreach (var c in UnityEngine.Object.FindObjectsOfType<carscript>())
                {
                    float d = (c.transform.position - me).sqrMagnitude;
                    if (d < best) { best = d; car = c; }
                }
            if (car == null || car.Engine == null) return "{\"error\":\"no car engine\"}";
            var e = car.Engine;
            // the car's own key and starter (it feeds them to its engine every frame): 1 key on and crank, 2 key on
            // (crank released), 0 key off
            // (a car with no driver does not run its starter: the crank also turns the rpm up as the starter would)
            if (on >= 0) { car.ignition = on != 0; car.starting = on == 1; if (on == 1) e.rpm = Mathf.Max(e.rpm, e.shutdownRpm * 2.5f); }
            var g = mainscript.GlobalFromUnityPos(e.transform.position); var w = Landscape.World;
            double lv = w != null ? w.WaterLevel(g.x, g.z) : double.NaN;
            return "{\"rpm\":" + F(Math.Round(e.rpm)) + ",\"running\":" + (e.running ? "true" : "false") + ",\"ignition\":" + (e.ignition ? "true" : "false") +
                   ",\"engineUnder\":" + (double.IsNaN(lv) ? "null" : F(Math.Round(lv - g.y, 2))) + ",\"afloat\":" + Buoyancy.Stats + "}";
        }

        /// The deepest water within `radius` of (x, z) (20 m grid): where, its level and depth.
        public static string DeepWater(double x, double z, double radius)
        {
            var w = Landscape.World; if (w == null) return "none";
            double best = 0, bx = 0, bz = 0, bl = 0;
            for (double ax = x - radius; ax <= x + radius; ax += 20)
                for (double az = z - radius; az <= z + radius; az += 20)
                {
                    double lv = w.WaterLevel(ax, az); if (double.IsNaN(lv)) continue;
                    double d = lv - w.Height(ax, az);
                    if (d > best) { best = d; bx = ax; bz = az; bl = lv; }
                }
            return best <= 0 ? "none" : F(bx) + " " + F(bz) + " " + F(Math.Round(bl, 2)) + " " + F(Math.Round(best, 2));
        }

        /// The test car set down upright on dry ground near (x, z) (searching outwards), still; the spot.
        public static string CarOnLand(double x, double z)
        {
            var w = Landscape.World; if (w == null || _car == null) return "none";
            for (double r = 0; r < 3000; r += 20)
                for (int k = 0; k < 16; k++)
                {
                    double ax = x + r * Math.Cos(k * Math.PI / 8), az = z + r * Math.Sin(k * Math.PI / 8);
                    if (!double.IsNaN(w.WaterLevel(ax, az))) continue;
                    var pos = mainscript.UnityPosFromGlobal(new Vector3d(ax, w.Height(ax, az) + 1.2, az));
                    var rb = _car.GetComponent<Rigidbody>();
                    _car.transform.SetPositionAndRotation(pos, Quaternion.identity);
                    if (rb != null) { rb.position = pos; rb.rotation = Quaternion.identity; rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
                    return F(Math.Round(ax, 1)) + " " + F(Math.Round(az, 1));
                }
            return "none";
        }

        /// Along the road from z0 to z1 (step m, at the road's own x): the road's surface, the ground, the water level,
        /// the centre blend (1: the land is shaped to the road), the ground minus the road.
        public static string RoadProfile(double z0, double z1, double step)
        {
            var w = Landscape.World; if (w == null) return "none";
            var rows = new List<string>();
            for (double z = z0; z <= z1; z += step)
            {
                double x = RoadLine.XAt(z); if (double.IsNaN(x)) x = 0;
                double road = w.RoadSurface(x, z), g = w.Height(x, z), lv = w.WaterLevel(x, z), cb = w.CentreBlend(x, z);
                rows.Add(F(Math.Round(z, 1)) + ":" + F(Math.Round(road, 2)) + "/" + F(Math.Round(g, 2)) + "/" + (double.IsNaN(lv) ? "-" : F(Math.Round(lv, 2))) + "/" + F(Math.Round(cb, 2)) + "/" + F(Math.Round(g - road, 2)));
            }
            return string.Join(" ", rows);
        }

        /// Spray particles alive now (all wheels' emitters).
        public static string SprayCount()
        {
            int n = 0, sys = 0;
            foreach (var ps in UnityEngine.Object.FindObjectsOfType<ParticleSystem>())
                if (ps != null && ps.gameObject.name == "Biomes spray") { sys++; n += ps.particleCount; }
            return sys + " emitters, " + n + " particles";
        }

        /// The game's road points (bones) within `radius` of (x, z): "z:y" each, by z, and the road surface Biomes
        /// works out there (RoadSurface), to check they agree.
        public static string Bones(double x, double z, double radius)
        {
            var w = Landscape.World; var rows = new List<(double z, string s)>();
            foreach (var rg in UnityEngine.Object.FindObjectsOfType<roadGenScript>())
                if (rg.chunks != null)
                    foreach (var ch in rg.chunks.Values)
                        if (ch.roads != null)
                            foreach (var road in ch.roads)
                                if (road?.roadElements != null)
                                    foreach (var el in road.roadElements)
                                        if (el?.bonePos != null)
                                            foreach (var b in el.bonePos)
                                                if ((b.x - x) * (b.x - x) + (b.z - z) * (b.z - z) < radius * radius)
                                                    rows.Add((b.z, F(Math.Round(b.z, 1)) + ":" + F(Math.Round(b.y, 2)) + "/" + (w != null ? F(Math.Round(w.RoadSurface(b.x, b.z), 2)) : "-")));
            rows.Sort((a, b) => a.z.CompareTo(b.z));
            return string.Join(" ", rows.ConvertAll(r => r.s));
        }

        /// The game's road points within `radius` of (x, z) against Biomes' copy of the road (RoadLine): how far each is
        /// from the copy's line sideways and from its height (RoadSurface), the worst of each, and RoadRoute's counts.
        /// The planned links from z0 to z1 (each planned now if not yet): "az..bz: x ax..bx, detour %, switchback points,
        /// tightest radius, highest over the lower end, widest off the straight line" per link.
        public static string Links(double z0, double z1)
        {
            if (!RoadLine.Ready) return "no road";
            for (long n = (long)Math.Floor(z0 / RoadLine.ChunkSize) - 1; n <= (long)Math.Ceiling(z1 / RoadLine.ChunkSize); n++) RoadLine.Path(n);
            var rows = new List<(double, string)>();
            foreach (var kv in RoadRoute.Plans())
            {
                double ax = kv.Key.Item1 / 10.0, az = kv.Key.Item2 / 10.0, bx = kv.Key.Item3 / 10.0, bz = kv.Key.Item4 / 10.0;
                if (Math.Max(az, bz) < z0 || Math.Min(az, bz) > z1) continue;
                var p = kv.Value;
                int tight = 0; double minR = 1e9, tx = 0, tz = 0, wide = 0, low = Math.Min(p.Y[0], p.Y[p.Count - 1]), rise = 0;
                double lx = bx - ax, lz = bz - az, ll = Math.Sqrt(lx * lx + lz * lz);
                for (int i = 1; i + 1 < p.Count; i++)
                {
                    double ux = p.X[i] - p.X[i - 1], uz = p.Z[i] - p.Z[i - 1], vx = p.X[i + 1] - p.X[i], vz = p.Z[i + 1] - p.Z[i];
                    double turn = Math.Abs(Math.Atan2(ux * vz - uz * vx, ux * vx + uz * vz)), r = turn > 1e-4 ? Core.Router.Step / turn : 1e9;
                    if (r < 30) tight++;
                    if (r < minR) { minR = r; tx = p.X[i]; tz = p.Z[i]; }
                    wide = Math.Max(wide, Math.Abs(((p.X[i] - ax) * lz - (p.Z[i] - az) * lx) / ll));
                    rise = Math.Max(rise, p.Y[i] - low);
                }
                rows.Add((az, $"{F(az)}..{F(bz)}: x {F(Math.Round(ax))}..{F(Math.Round(bx))}, detour {F(Math.Round(p.Detour * 100))} %, switchback points {tight}, tightest {F(Math.Round(minR))} m at {F(Math.Round(tx))},{F(Math.Round(tz))}, rise {F(Math.Round(rise))} m, widest {F(Math.Round(wide))} m, hairpins {p.Hairpins}"));
            }
            rows.Sort((a, b) => a.Item1.CompareTo(b.Item1));
            return string.Join("; ", rows.ConvertAll(r => r.Item2));
        }

        /// Crossroads worlds: the links the game built (its real road generator's chunks so far) against Biomes' copy of
        /// them (RoadLine.CrossPath per chunk): links in both, only in the game, only in the copy, and the dots' heights.
        public static string CrossLinks()
        {
            if (!RoadLine.Cross) return "not a crossroads world";
            int chunks = 0, both = 0, onlyGame = 0, onlyCopy = 0; double ymin = 1e9, ymax = -1e9; var ex = new List<string>(); var exGame = new List<string>();
            string Key(double ax, double az, double bx, double bz)
            {
                string a = F(Math.Round(ax)) + "," + F(Math.Round(az)), b = F(Math.Round(bx)) + "," + F(Math.Round(bz));
                return string.CompareOrdinal(a, b) < 0 ? a + "-" + b : b + "-" + a;
            }
            foreach (var rg in UnityEngine.Object.FindObjectsOfType<roadGenScript>())
            {
                if (rg.chunks == null) continue;
                foreach (var kv in rg.chunks)
                {
                    var ch = kv.Value;
                    if (ch.roads == null || ch.roads.Count == 0) continue;
                    foreach (var d in ch.dots) { ymin = Math.Min(ymin, d.pos.y); ymax = Math.Max(ymax, d.pos.y); }
                    long i = (long)Math.Round(kv.Key.x / RoadLine.ChunkSize), j = (long)Math.Round(kv.Key.z / RoadLine.ChunkSize);
                    var game = new HashSet<string>();
                    foreach (var r in ch.roads)
                    {
                        if (!rg.chunks.TryGetValue(r.chunk1, out var c1) || !rg.chunks.TryGetValue(r.chunk2, out var c2)) continue;
                        var a = c1.dots[r.id1].pos; var b = c2.dots[r.id2].pos;
                        game.Add(Key(a.x, a.z, b.x, b.z));
                    }
                    var copy = new HashSet<string>();
                    var p = RoadLine.CrossPath(i, j);
                    if (p != null && p != RoadLine.RoadPath.None)
                        for (int k = 0; k + 3 < p.Links.Length; k += 4) copy.Add(Key(p.Links[k], p.Links[k + 1], p.Links[k + 2], p.Links[k + 3]));
                    chunks++;
                    foreach (var g in game) if (copy.Contains(g)) both++; else { onlyGame++; if (exGame.Count < 8) exGame.Add($"game {i},{j} {g}"); }
                    foreach (var c in copy) if (!game.Contains(c)) { onlyCopy++; if (ex.Count < 4) ex.Add($"copy {i},{j} {c}"); }
                }
            }
            return $"chunks {chunks} links both {both} only game {onlyGame} only copy {onlyCopy}; dot heights {F(Math.Round(ymin))}..{F(Math.Round(ymax))}; " + string.Join("; ", exGame) + " | " + string.Join("; ", ex);
        }

        /// Crossroads worlds, `half` chunks either way of chunk i/j: every junction (a dot three or more roads meet at) and
        /// what is under it, its approach roads' grades over the first 60 m, and roads that cross with no dot there.
        /// Rows "J x z roads bridge river gap maxGrade biome" (bridge: 1 when a bridge stands within 25 m of it) and "X x z dy".
        public static string Junctions(long i0, long j0, long half)
        {
            var w = Landscape.World; if (w == null || !RoadLine.Cross) return "not a crossroads world";
            var at = new Dictionary<(long, long), (double x, double z, List<(double x, double z)> to)>(); var lines = new List<(double ax, double az, double bx, double bz, int line)>(); int nl = 0;
            void Link(double ax, double az, double bx, double bz)
            {
                var k = ((long)Math.Round(ax), (long)Math.Round(az)); if (!at.TryGetValue(k, out var d)) at[k] = d = (ax, az, new List<(double, double)>());
                d.to.Add((bx, bz));
            }
            for (long i = i0 - half; i <= i0 + half; i++)
                for (long j = j0 - half; j <= j0 + half; j++)
                {
                    var p = RoadLine.CrossPath(i, j); if (p == null || p == RoadLine.RoadPath.None) continue;
                    var st = p.LineStarts;
                    for (int l = 0; l < st.Length; l++)
                    {
                        int a = st[l], b = l + 1 < st.Length ? st[l + 1] : p.PointCount; nl++;
                        // the road's own first bend away from each end, not the straight link
                        int s1 = Math.Min(a + 3, b - 1), s2 = Math.Max(b - 4, a);
                        Link(p.Num(a, 0), p.Num(a, 1), p.Num(s1, 0), p.Num(s1, 1)); Link(p.Num(b - 1, 0), p.Num(b - 1, 1), p.Num(s2, 0), p.Num(s2, 1));
                        for (int q = a; q + 1 < b; q++) lines.Add((p.Num(q, 0), p.Num(q, 1), p.Num(q + 1, 0), p.Num(q + 1, 1), nl));
                    }
                }
            var sb = new System.Text.StringBuilder(); int n3 = 0, onBridge = 0, ends = 0;
            foreach (var d in at.Values)
            {
                if (d.to.Count < 3) { if (d.to.Count == 1) ends++; continue; }
                n3++; bool bridge = w.Bridge(d.x, d.z, 4);
                for (int k = 0; k < 8 && !bridge; k++) bridge = w.Bridge(d.x + 25 * Math.Cos(k * Math.PI / 4), d.z + 25 * Math.Sin(k * Math.PI / 4), 4);
                if (bridge) onBridge++;
                double y = w.RoadHeight(d.x, d.z), g = 0; var bw = w.Regions.Weights(d.x, d.z);
                foreach (var t in d.to) { double len = Math.Sqrt((t.x - d.x) * (t.x - d.x) + (t.z - d.z) * (t.z - d.z)); if (len > 1) g = Math.Max(g, Math.Abs(w.RoadHeight(t.x, t.z) - y) / len * 100); }
                sb.Append("J ").Append(F(Math.Round(d.x))).Append(' ').Append(F(Math.Round(d.z))).Append(' ').Append(d.to.Count).Append(bridge ? " 1 " : " 0 ").Append(F(Math.Round(w.Waters.RiverUnder(d.x, d.z, bw), 2))).Append(' ')
                  .Append(F(Math.Round(y - w.Land(d.x, d.z), 1))).Append(' ').Append(F(Math.Round(g, 1))).Append(' ').Append(bw.Own).Append('|');
            }
            // crossings: segments of two roads that meet away from their shared dots, found on a 200 m grid
            var grid = new Dictionary<(long, long), List<int>>(); int cross = 0;
            for (int q = 0; q < lines.Count; q++) { var k = ((long)Math.Floor(lines[q].ax / 200), (long)Math.Floor(lines[q].az / 200)); if (!grid.TryGetValue(k, out var c)) grid[k] = c = new List<int>(); c.Add(q); }
            foreach (var kv in grid)
                foreach (int q in kv.Value)
                    for (int ox = -1; ox <= 1; ox++) for (int oz = -1; oz <= 1; oz++)
                    {
                        if (!grid.TryGetValue((kv.Key.Item1 + ox, kv.Key.Item2 + oz), out var c)) continue;
                        foreach (int r in c)
                        {
                            if (r <= q || lines[r].line == lines[q].line) continue; var A = lines[q]; var B = lines[r];
                            double rx = A.bx - A.ax, rz = A.bz - A.az, sx = B.bx - B.ax, sz = B.bz - B.az, den = rx * sz - rz * sx; if (Math.Abs(den) < 1e-9) continue;
                            double t = ((B.ax - A.ax) * sz - (B.az - A.az) * sx) / den, u = ((B.ax - A.ax) * rz - (B.az - A.az) * rx) / den; if (t < 0 || t > 1 || u < 0 || u > 1) continue;
                            double x = A.ax + t * rx, z = A.az + t * rz; bool dot = false;
                            foreach (var d in at.Values) if (Math.Abs(d.x - x) < 40 && Math.Abs(d.z - z) < 40) { dot = true; break; }
                            if (!dot) { cross++; sb.Append("X ").Append(F(Math.Round(x))).Append(' ').Append(F(Math.Round(z))).Append('|'); }
                        }
                    }
            return $"dots {at.Count} ends {ends} junctions {n3} on or at a bridge {onBridge} crossings without a junction {cross}|" + sb;
        }

        /// Crossroads worlds, `half` chunks round chunk i/j: the roads as they are built: how many are planned, how steep over
        /// 100 m (share of road over 8 / 12 %, worst), the tightest bends, and where two run side by side (nearer than 14 m,
        /// more than 60 m from any dot): "S x z" rows; "G x z grade" the steepest, "B x z radius" the tightest.
        public static string NetSurvey(long i0, long j0, long half)
        {
            var w = Landscape.World; if (w == null || !RoadLine.Cross) return "not a crossroads world";
            var t0 = System.Diagnostics.Stopwatch.StartNew(); int links = 0, planned = 0; double km = 0, o8 = 0, o12 = 0, bends = 0; var gs = new List<(double g, double x, double z)>(); var bs = new List<(double r, double x, double z)>(); var side = new List<string>(); double deep = 0, high = 0, cutKm = 0;
            for (long i = i0 - half; i <= i0 + half; i++)
                for (long j = j0 - half; j <= j0 + half; j++)
                {
                    var p = RoadLine.CrossPath(i, j); if (p == null || p == RoadLine.RoadPath.None) continue;
                    var st = p.LineStarts;
                    for (int l = 0; l < st.Length; l++)
                    {
                        int a = st[l], b = l + 1 < st.Length ? st[l + 1] : p.PointCount; links++; bool pl = !double.IsNaN(p.Num(a + 1, 5)); if (pl) planned++;
                        double ax = p.Num(a, 0), az = p.Num(a, 1), bx = p.Num(b - 1, 0), bz = p.Num(b - 1, 1);
                        var y = new double[b - a]; for (int q = a; q < b; q++) y[q - a] = pl ? p.Num(q, 5) : w.RoadHeightPlain(p.Num(q, 0), p.Num(q, 1));
                        int step = 20, gap = 4;
                        double seg = Math.Sqrt(Math.Pow(p.Num(a + 1, 0) - ax, 2) + Math.Pow(p.Num(a + 1, 1) - az, 2)); if (seg > 0.5) step = Math.Max(1, (int)Math.Round(100 / seg)); gap = Math.Max(1, (int)Math.Round(20 / Math.Max(1, seg)));
                        km += (b - a) * seg / 1000;
                        for (int q = a; q + step < b; q += gap)
                        {
                            double g = Math.Abs(y[q + step - a] - y[q - a]) / (step * seg) * 100; if (g > 8) o8 += gap * seg / 1000; if (g > 12) o12 += gap * seg / 1000;
                            if (g > 9) gs.Add((g, p.Num(q, 0), p.Num(q, 1)));
                            double land = w.NaturalHeight(p.Num(q, 0), p.Num(q, 1)) - y[q - a]; if (land > deep) deep = land; if (-land > high) high = -land; if (land > 15) cutKm += gap * seg / 1000;
                        }
                        for (int q = a + gap; q + gap < b; q += gap)
                        {
                            double ux = p.Num(q, 0) - p.Num(q - gap, 0), uz = p.Num(q, 1) - p.Num(q - gap, 1), vx = p.Num(q + gap, 0) - p.Num(q, 0), vz = p.Num(q + gap, 1) - p.Num(q, 1);
                            double lu = Math.Sqrt(ux * ux + uz * uz), lv = Math.Sqrt(vx * vx + vz * vz); if (lu < 1 || lv < 1) continue;
                            double turn = Math.Acos(Math.Max(-1, Math.Min(1, (ux * vx + uz * vz) / (lu * lv)))), r = turn > 1e-4 ? (lu + lv) / 2 / turn : 1e9; if (r < 60) { bends++; bs.Add((r, p.Num(q, 0), p.Num(q, 1))); }
                            double x = p.Num(q, 0), z = p.Num(q, 1), da = Math.Sqrt((x - ax) * (x - ax) + (z - az) * (z - az)), db = Math.Sqrt((x - bx) * (x - bx) + (z - bz) * (z - bz));
                            if (da > 60 && db > 60 && RoadLine.OtherRoad(x, z, (p, l), 14) < 13.9 && side.Count < 400) side.Add("S " + F(Math.Round(x)) + " " + F(Math.Round(z)));
                        }
                    }
                }
            gs.Sort((a, b) => b.g.CompareTo(a.g)); bs.Sort((a, b) => a.r.CompareTo(b.r));
            var sb = new System.Text.StringBuilder($"links {links} planned {planned} km {F(Math.Round(km))} over8% {F(Math.Round(100 * o8 / Math.Max(1, km), 1))} over12% {F(Math.Round(100 * o12 / Math.Max(1, km), 1))} worst {F(Math.Round(gs.Count > 0 ? gs[0].g : 0, 1))} bends<60m {bends} side by side {side.Count} deepest cut {F(Math.Round(deep))} highest bank {F(Math.Round(high))} cut>15m km {F(Math.Round(cutKm, 1))} in {t0.ElapsedMilliseconds} ms, planning {RoadRoute.CrossPlanMs} ms in all, asked {RoadNet.Asked}|");
            for (int k = 0; k < Math.Min(4, gs.Count); k++) sb.Append($"G {F(Math.Round(gs[k].x))} {F(Math.Round(gs[k].z))} {F(Math.Round(gs[k].g, 1))}|");
            for (int k = 0; k < Math.Min(4, bs.Count); k++) sb.Append($"B {F(Math.Round(bs[k].x))} {F(Math.Round(bs[k].z))} {F(Math.Round(bs[k].r))}|");
            for (int k = 0; k < Math.Min(12, side.Count); k++) sb.Append(side[k]).Append('|');
            return sb.ToString();
        }

        /// What the planned net cost so far.
        public static string NetCost()
        {
            double ms = 1000.0 / System.Diagnostics.Stopwatch.Frequency; var w = Landscape.World; if (w == null) return "no world";
            var r = new System.Random(3); var t = System.Diagnostics.Stopwatch.StartNew(); double sink = 0; for (int i = 0; i < 4000; i++) sink += w.NaturalHeight(r.NextDouble() * 9000, 60000 + r.NextDouble() * 9000);
            double natural = t.Elapsed.TotalMilliseconds / 4; t.Restart(); for (int i = 0; i < 4000; i++) sink += RoadNet.Distance(r.NextDouble() * 9000, 60000 + r.NextDouble() * 9000); double dist = t.Elapsed.TotalMilliseconds / 4;
            t.Restart(); for (int i = 0; i < 4000; i++) sink += w.Junctions == null ? 0 : w.Junctions.Canyon(r.NextDouble() * 9000, 60000 + r.NextDouble() * 9000); double jn = t.Elapsed.TotalMilliseconds / 4;
            return $"plans {RoadRoute.Planned} in {RoadRoute.CrossPlanMs} ms (dot heights {RoadRoute.CrossDotMs}): {Core.Router.Cost()} | nets {RoadLine.NetsMade}: make {RoadLine.NetMake * ms:F0} wait {RoadLine.NetWait * ms:F0} ms | fields {RoadLine.FieldsMade}: {RoadLine.FieldTicks * ms:F0} ms | a height {natural:F1} us, link distance {dist:F1} us, junction {jn:F1} us, {(sink > 1e99 ? 1 : 0)}";
        }

        /// The planned roads from z0 to z1 as points every `step` m: "x,z,y" separated by spaces, links by "|"; and the
        /// links' dots. Planned by Links first.
        public static string PlanPoints(double z0, double z1, double step)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var kv in RoadRoute.Plans())
            {
                double az = kv.Key.Item2 / 10.0, bz = kv.Key.Item4 / 10.0;
                if (Math.Max(az, bz) < z0 || Math.Min(az, bz) > z1) continue;
                var p = kv.Value; int every = Math.Max(1, (int)Math.Round(step / Core.Router.Step));
                if (sb.Length > 0) sb.Append('|');
                for (int i = 0; i < p.Count; i += every) sb.Append(F(Math.Round(p.X[i]))).Append(',').Append(F(Math.Round(p.Z[i]))).Append(',').Append(F(Math.Round(p.Y[i]))).Append(' ');
                sb.Append(F(Math.Round(p.X[p.Count - 1]))).Append(',').Append(F(Math.Round(p.Z[p.Count - 1]))).Append(',').Append(F(Math.Round(p.Y[p.Count - 1])));
            }
            return sb.ToString();
        }

        /// Each cached plan from z0 to z1 against the land now: its deepest cut and highest bank (NaturalHeight - road)
        /// and where; then the same link planned again now: its point count, detour and rise (stale plans show here).
        public static string PlanCut(double z0, double z1)
        {
            var w = Landscape.World; if (w == null) return "none";
            var rows = new List<string>();
            foreach (var kv in RoadRoute.Plans())
            {
                double ax = kv.Key.Item1 / 10.0, az = kv.Key.Item2 / 10.0, bx = kv.Key.Item3 / 10.0, bz = kv.Key.Item4 / 10.0;
                if (Math.Max(az, bz) < z0 || Math.Min(az, bz) > z1) continue;
                var p = kv.Value; double cut = 0, bank = 0; string cutAt = "", bankAt = "";
                for (int i = 0; i < p.Count; i += 4)
                {
                    // (the land as the game makes it under the road, as the plan's heights and the tests take it)
                    double d = w.CorridorHeight(p.X[i], p.Z[i]) - p.Y[i];
                    if (d > cut) { cut = d; cutAt = F(Math.Round(p.X[i])) + "," + F(Math.Round(p.Z[i])); }
                    if (-d > bank) { bank = -d; bankAt = F(Math.Round(p.X[i])) + "," + F(Math.Round(p.Z[i])); }
                }
                var again = w.Routes.Plan(ax, az, p.Y[0], bx, bz, p.Y[p.Count - 1]);
                rows.Add($"{F(az)}..{F(bz)}: ends {F(Math.Round(p.Y[0]))}/{F(Math.Round(p.Y[p.Count - 1]))} m (land {F(Math.Round(w.NaturalHeight(ax, az)))}/{F(Math.Round(w.NaturalHeight(bx, bz)))}), cut {F(Math.Round(cut))} at {cutAt}, bank {F(Math.Round(bank))} at {bankAt}, points {p.Count} detour {F(Math.Round(p.Detour * 100))} % hairpins {p.Hairpins}; now: " +
                         (again == null ? "not planned" : $"points {again.Count} detour {F(Math.Round(again.Detour * 100))} %") + $"; dot line at mid {DotLineNow((az + bz) / 2)}");
            }
            return string.Join("; ", rows);
        }
        /// The main road's dots of chunk n and all its dots, for checking RoadLine.MainDots.
        public static string DotsOf(long n) => $"main {string.Join(" ", Array.ConvertAll(RoadLine.MainDots(n) ?? new double[0], v => F(Math.Round(v))))} | all {string.Join(" ", Array.ConvertAll(RoadLine.Dots(n) ?? new double[0], v => F(Math.Round(v))))}";
        static string DotLineNow(double z) { var (x, gap) = RoadLine.DotLine(z); return F(Math.Round(x)) + " gap " + F(Math.Round(gap)); }

        public static string RouteCheck(double x, double z, double radius)
        {
            var w = Landscape.World; int n = 0; double side = 0, up = 0; string worst = "";
            foreach (var rg in UnityEngine.Object.FindObjectsOfType<roadGenScript>())
                if (rg.chunks != null)
                    foreach (var ch in rg.chunks.Values)
                        if (ch.roads != null)
                            foreach (var road in ch.roads)
                                if (road?.roadElements != null)
                                    foreach (var el in road.roadElements)
                                        if (el?.bonePos != null)
                                            foreach (var b in el.bonePos)
                                            {
                                                if ((b.x - x) * (b.x - x) + (b.z - z) * (b.z - z) > radius * radius) continue;
                                                n++;
                                                double d = w != null ? w.RoadDistance(b.x, b.z) : double.NaN, dy = w != null ? Math.Abs(b.y - w.RoadSurface(b.x, b.z)) : double.NaN;
                                                if (d > side) { side = d; worst = F(Math.Round(b.x, 1)) + "," + F(Math.Round(b.z, 1)); }
                                                if (dy > up) up = dy;
                                            }
            return "{\"planned\":" + RoadRoute.Planned + ",\"unplanned\":" + RoadRoute.Unplanned + ",\"points\":" + n + ",\"worstSideways\":" + F(Math.Round(side, 2)) + ",\"at\":\"" + worst + "\",\"worstHeight\":" + F(Math.Round(up, 3)) + ",\"route\":" + RoadRoute.Stats + "}";
        }

        /// Every game road element with a point within `radius` of (x, z): its points as "x,z,y" separated by ';',
        /// elements by '|' (to plot the road the game holds).
        public static string ElementDump(double x, double z, double radius)
        {
            var els = new List<string>();
            foreach (var rg in UnityEngine.Object.FindObjectsOfType<roadGenScript>())
                if (rg.chunks != null)
                    foreach (var ch in rg.chunks.Values)
                        if (ch.roads != null)
                            foreach (var road in ch.roads)
                                if (road?.roadElements != null)
                                    foreach (var el in road.roadElements)
                                    {
                                        if (el?.bonePos == null) continue;
                                        bool near = false;
                                        foreach (var b in el.bonePos) if ((b.x - x) * (b.x - x) + (b.z - z) * (b.z - z) < radius * radius) near = true;
                                        if (!near) continue;
                                        var pts = new List<string>();
                                        foreach (var b in el.bonePos) pts.Add(F(Math.Round(b.x, 1)) + "," + F(Math.Round(b.z, 1)) + "," + F(Math.Round(b.y, 2)));
                                        els.Add(string.Join(";", pts));
                                    }
            return string.Join("|", els);
        }

        /// Every terrain material (shader TerrainBiome): set its cliff tint's first colour (r g b; negative: read only),
        /// and report each material's two cliff tints.
        public static string CliffTint(float r, float g, float b)
        {
            var rows = new List<string>();
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (m == null || m.shader == null || m.shader.name != "TerrainBiome") continue;
                if (r >= 0) m.SetColor("_CliffColor1", new Color(r, g, b, 1));
                rows.Add(m.name + ": " + m.GetColor("_CliffColor1") + " / " + m.GetColor("_CliffColor2") + " slope " + F(Math.Round(m.GetFloat("_CliffSlopeMin"), 3)) + "-" + F(Math.Round(m.GetFloat("_CliffSlopeMax"), 3)));
            }
            return string.Join("; ", rows);
        }

        /// Every terrain generator (the near tiles and the distant layers): distant or not, its tile size, resolution and
        /// draw distance (the game's scene values), so its vertex spacing.
        public static string TerrainLayers()
        {
            var rows = new List<string>();
            foreach (var t in UnityEngine.Object.FindObjectsOfType<terrainGenScript>())
                rows.Add(t.gameObject.name + ": distant " + t.isDistantTerrain + ", tile " + F(t.tileSize) + " m, res " + t.resolution + " (" + F(Math.Round(t.tileSize / Math.Max(1, t.resolution), 1)) + " m a vertex), draw " + F(t.drawDistance));
            return string.Join("; ", rows);
        }

        /// The parts of the height across the road at (x, z): every `step` m from -span to +span square to the road, the
        /// land as planned (NaturalHeight), the land (Land), the ground (Height), the road (RoadSurface), the Extreme
        /// Peaks' share both ways (no road, real).
        public static string HeightParts(double x, double z, double span, double step)
        {
            var w = Landscape.World; if (w == null) return "none";
            w.RoadDir(x, z, out double dx, out double dz);
            var rows = new List<string>();
            for (double o = -span; o <= span; o += step)
            {
                double px = x + dz * o, pz = z - dx * o;
                rows.Add(F(o) + ": nat " + F(Math.Round(w.NaturalHeight(px, pz), 1)) + " land " + F(Math.Round(w.Land(px, pz), 1)) + " ground " + F(Math.Round(w.Height(px, pz), 1)) +
                         " road " + F(Math.Round(w.RoadSurface(px, pz), 1)) + " ep " + F(Math.Round(w.Regions.NaturalWeights(px, pz).Of(Core.Biome.ExtremePeaks), 2)) + "/" + F(Math.Round(w.Regions.Weights(px, pz).Of(Core.Biome.ExtremePeaks), 2)));
            }
            return string.Join("; ", rows);
        }

        public static string HoldDay(float t)
        {
            var d = napszakvaltakozas.s;
            if (d == null) return "no day cycle";
            float tek = (float)HarmonyLib.AccessTools.Field(typeof(napszakvaltakozas), "tekeres").GetValue(d);
            if (t < 0) return F(d.time + tek - d.startTime);
            d.startTime = d.time + tek - t;
            return "held at " + F(t);
        }

        /// Look as Look does, then tilt the view down by `pitch` degrees (overhead shots).
        public static string LookDown(double x, double z, double lx, double lz, double above, float pitch)
        {
            var r = Look(x, z, lx, lz, above);
            mainscript.s.player.FyRot = pitch;
            return r;
        }

        /// The distant layer under the road (FarSkyline.RoadUnder): points asked, near the road, with no road height
        /// known, lowered; and at x, z: the road's distance and height, the ground's, and what a distant point gets.
        public static string FarRoad(double x, double z)
        {
            var w = Landscape.World; if (w == null) return "none";
            return $"tiles game {FarSkyline.GameTiles} worker {FarSkyline.WorkerTiles} (widest spacing {FarSkyline.MaxSeen}, {FarSkyline.LastWorker}); asked {FarSkyline.Asked} near {FarSkyline.Near} unknown {FarSkyline.Unknown} lowered {FarSkyline.Lowered}; at {F(x)},{F(z)}: road distance {F(Math.Round(w.RoadDistance(x, z), 1))}, road {F(Math.Round(w.RoadSurface(x, z), 2))}, ground {F(Math.Round(w.Height(x, z), 2))}";
        }

        /// What stands on the road within r of the player: colliders within 3 m of the road's middle (every 5 m along its
        /// bones), by object name and parent, and the ground across the road at the player's nearest road point.
        public static string OnRoadThings(double r)
        {
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            var seen = new Dictionary<string, int>(); var ex = new List<string>();
            foreach (var rg in UnityEngine.Object.FindObjectsOfType<roadGenScript>())
                if (rg.chunks != null)
                    foreach (var ch in rg.chunks.Values)
                        if (ch.roads != null)
                            foreach (var road in ch.roads)
                                if (road?.roadElements != null)
                                    foreach (var el in road.roadElements)
                                        if (el?.bonePos != null)
                                            foreach (var b in el.bonePos)
                                            {
                                                if ((b.x - me.x) * (b.x - me.x) + (b.z - me.z) * (b.z - me.z) > r * r) continue;
                                                foreach (var c in Physics.OverlapSphere(mainscript.UnityPosFromGlobal(new Vector3d(b.x, b.y + 2, b.z)), 3f))
                                                {
                                                    if (c == null) continue;
                                                    var go = c.gameObject; string nm = go.name + (go.transform.parent != null ? " < " + go.transform.parent.name : "") + " layer " + LayerMask.LayerToName(go.layer);
                                                    if (nm.Contains("Road") || nm.Contains("road") || nm.Contains("Terrain") || nm.Contains("terrain") || nm.Contains("Player") || nm.Contains("player")) continue;
                                                    seen[nm] = seen.TryGetValue(nm, out int k) ? k + 1 : 1;
                                                    if (ex.Count < 6) { var gp = mainscript.GlobalFromUnityPos(go.transform.position); ex.Add($"{nm} at {F(Math.Round(gp.x))},{F(Math.Round(gp.z))}"); }
                                                }
                                            }
            var w = Landscape.World; var sb = new StringBuilder();
            if (w != null && RoadLine.Nearest(me.x, me.z, out double nx, out double nz))
            {
                RoadLine.Direction(nx, nz, out double dx, out double dz);
                sb.Append($" across at {F(Math.Round(nx))},{F(Math.Round(nz))} road {F(Math.Round(w.RoadSurface(nx, nz), 1))}:");
                for (int o = -60; o <= 60; o += 6) sb.Append($" {o}:{F(Math.Round(Landscape.Ground(nx + dz * o, nz - dx * o), 1))}/{F(Math.Round(w.Land(nx + dz * o, nz - dx * o), 1))}");
            }
            return "things " + string.Join(", ", System.Linq.Enumerable.Select(seen, kv => kv.Key + " x" + kv.Value)) + "; " + string.Join("; ", ex) + sb;
        }

        /// The loaded near terrain tiles against Biomes' ground now: per tile, the largest difference between its mesh's
        /// height and Landscape.Ground at its vertices (every 5th; away from roads and buildings, which the game blends
        /// in): a tile made from another answer than the next one shows as a wall (its skirt) between them.
        public static string TileCheck(double limit)
        {
            int tiles = 0, bad = 0; double worst = 0; var rows = new List<string>();
            foreach (var tg in UnityEngine.Object.FindObjectsOfType<terrainGenScript>())
            {
                if (tg.terrains == null || tg.vertexDist > 10) continue;
                foreach (var kv in tg.terrains)
                {
                    var tile = kv.Value; if (tile == null || tile.mf == null || tile.mf.sharedMesh == null) continue;
                    tiles++;
                    var v = tile.mf.sharedMesh.vertices; var tr = tile.mf.transform;
                    double tileWorst = 0; Vector3d at = default;
                    for (int i = 0; i < v.Length; i += 5)
                    {
                        var g = mainscript.GlobalFromUnityPos(tr.TransformPoint(v[i]));
                        if (RoadLine.Distance(g.x, g.z) < 40) continue;
                        double d = Math.Abs(g.y - Landscape.Ground(g.x, g.z));
                        if (d > tileWorst) { tileWorst = d; at = g; }
                    }
                    worst = Math.Max(worst, tileWorst);
                    if (tileWorst > limit) { bad++; if (rows.Count < 12) rows.Add($"tile {F(Math.Round(kv.Key.x))},{F(Math.Round(kv.Key.z))}: {F(Math.Round(tileWorst, 1))} m at {F(Math.Round(at.x))},{F(Math.Round(at.z))} (mesh {F(Math.Round(at.y, 1))}, now {F(Math.Round(Landscape.Ground(at.x, at.z), 1))})"); }
                }
            }
            return $"near tiles {tiles}, off by more than {F(limit)} m: {bad}, worst {F(Math.Round(worst, 1))} m; " + string.Join("; ", rows);
        }

        /// The distant layers' tiles within r of the player: how far their points stand over Biomes' ground there (the
        /// shader pushes these layers down by _Amount between _NearDist and _FarDist), per layer.
        public static string LayerCheck(double r)
        {
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            var sb = new StringBuilder();
            foreach (var tg in UnityEngine.Object.FindObjectsOfType<terrainGenScript>())
            {
                if (tg.terrains == null || tg.vertexDist <= 10) continue;
                double worst = 0; Vector3d at = default; int n = 0, over50 = 0;
                foreach (var kv in tg.terrains)
                {
                    var tile = kv.Value; if (tile == null || tile.mf == null || tile.mf.sharedMesh == null) continue;
                    var v = tile.mf.sharedMesh.vertices; var tr = tile.mf.transform;
                    foreach (var p in v)
                    {
                        var g = mainscript.GlobalFromUnityPos(tr.TransformPoint(p));
                        double dx = g.x - me.x, dz = g.z - me.z; if (dx * dx + dz * dz > r * r) continue;
                        n++;
                        double d = g.y - Landscape.World.Height(g.x, g.z);
                        if (d > 50) over50++;
                        if (d > worst) { worst = d; at = g; }
                    }
                }
                var m = tg.material;
                sb.Append($"{tg.name} spacing {F(Math.Round(tg.vertexDist))}: points {n}, over the ground by >50 m {over50}, most {F(Math.Round(worst))} m at {F(Math.Round(at.x))},{F(Math.Round(at.z))}");
                if (m != null && m.HasProperty("_Amount")) sb.Append($" (push down {F(m.GetFloat("_Amount"))} from {F(m.GetFloat("_NearDist"))} to {F(m.GetFloat("_FarDist"))})");
                sb.Append("; ");
            }
            return sb.ToString();
        }

        /// The ground across the road at the player's nearest road point, by raycasts every 3 m out to 60 m: height and
        /// slope (degrees) of what was hit; and the terrain materials' rock settings.
        public static string BankSlope()
        {
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            if (!RoadLine.Nearest(me.x, me.z, out double nx, out double nz)) return "no road";
            RoadLine.Direction(nx, nz, out double dx, out double dz);
            var sb = new StringBuilder($"at {F(Math.Round(nx))},{F(Math.Round(nz))}:");
            for (int o = -60; o <= 60; o += 3)
            {
                var g = new Vector3d(nx + dz * o, me.y + 300, nz - dx * o);
                var u = mainscript.UnityPosFromGlobal(g);
                if (Physics.Raycast(u, Vector3.down, out var hit, 1000f, ~0, QueryTriggerInteraction.Ignore))
                    sb.Append($" {o}:{F(Math.Round(mainscript.GlobalFromUnityPos(hit.point).y, 1))}/{F(Math.Round(Vector3.Angle(hit.normal, Vector3.up), 1))}deg/{hit.collider.name}");
            }
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                if (m != null && m.shader != null && m.shader.name == "TerrainBiome" && m.HasProperty("_CliffSlopeMin"))
                { sb.Append($"; {m.name}: min {F(m.GetFloat("_CliffSlopeMin"))} max {F(m.GetFloat("_CliffSlopeMax"))}"); }
            return sb.ToString();
        }

        /// Objects under the scenery's parents that no category's record holds (orphans): how many, how many within 4 m of
        /// the road's middle within r, by name, and examples.
        public static string Orphans(double r)
        {
            var tracked = new HashSet<GameObject>();
            var parents = new HashSet<Transform>();
            foreach (var gen in UnityEngine.Object.FindObjectsOfType<objGenScript>())
                if (gen.categories != null)
                    foreach (var c in gen.categories)
                        if (c?.generatedChunks != null)
                            foreach (var chunk in c.generatedChunks.Values)
                                if (chunk?.objs != null)
                                    foreach (var o in chunk.objs.Values)
                                        if (o.obj != null) { tracked.Add(o.obj); if (o.obj.transform.parent != null) parents.Add(o.obj.transform.parent); }
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            int total = 0, orphans = 0, nearRoad = 0; var names = new Dictionary<string, int>(); var ex = new List<string>();
            foreach (var p in parents)
                foreach (Transform t in p)
                {
                    total++;
                    if (tracked.Contains(t.gameObject)) continue;
                    orphans++;
                    var g = mainscript.GlobalFromUnityPos(t.position);
                    string nm = t.name.Replace("(Clone)", "");
                    names[nm] = names.TryGetValue(nm, out int k) ? k + 1 : 1;
                    if ((g.x - me.x) * (g.x - me.x) + (g.z - me.z) * (g.z - me.z) < r * r && RoadLine.Distance(g.x, g.z) < 4) { nearRoad++; if (ex.Count < 6) ex.Add($"{nm} at {F(Math.Round(g.x, 1))},{F(Math.Round(g.z, 1))} active {t.gameObject.activeSelf}"); }
                }
            var orph = new HashSet<GameObject>();
            foreach (var p in parents) foreach (Transform t in p) if (!tracked.Contains(t.gameObject)) orph.Add(t.gameObject);
            string whose = FarForest.Whose(orph);
            return whose + $"; children {total}, orphans {orphans} ({string.Join(", ", System.Linq.Enumerable.Take(System.Linq.Enumerable.Select(names, kv => kv.Key + " " + kv.Value), 8))}), orphans on the road near {nearRoad}: {string.Join("; ", ex)}";
        }

        /// Scenery objects whose object (not their record) stands within 4 m of the road's middle, within r of the player:
        /// the category, the record's place and the object's, and each one's distance to the road.
        public static string ObjectsOnRoad(double r)
        {
            var me = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            var segs = new List<(Vector3d a, Vector3d b)>();
            foreach (var rg in UnityEngine.Object.FindObjectsOfType<roadGenScript>())
                if (rg.chunks != null)
                    foreach (var ch in rg.chunks.Values)
                        if (ch.roads != null)
                            foreach (var road in ch.roads)
                                if (road?.roadElements != null)
                                    foreach (var el in road.roadElements)
                                        if (el?.bonePos != null)
                                            for (int i = 0; i + 1 < el.bonePos.Count; i++)
                                            {
                                                var a = el.bonePos[i];
                                                if ((a.x - me.x) * (a.x - me.x) + (a.z - me.z) * (a.z - me.z) < (r + 200) * (r + 200)) segs.Add((a, el.bonePos[i + 1]));
                                            }
            double Dist(Vector3d q)
            {
                double best = double.MaxValue;
                foreach (var (a, b) in segs)
                {
                    double sx = b.x - a.x, sz = b.z - a.z, l2 = sx * sx + sz * sz;
                    double t = l2 > 0 ? Math.Max(0, Math.Min(1, ((q.x - a.x) * sx + (q.z - a.z) * sz) / l2)) : 0;
                    double qx = a.x + t * sx - q.x, qz = a.z + t * sz - q.z;
                    best = Math.Min(best, qx * qx + qz * qz);
                }
                return Math.Sqrt(best);
            }
            var rows = new List<string>(); int n = 0, onRoad = 0;
            foreach (var gen in UnityEngine.Object.FindObjectsOfType<objGenScript>())
                if (gen.categories != null)
                    foreach (var c in gen.categories)
                    {
                        if (c?.generatedChunks == null) continue;
                        foreach (var chunk in c.generatedChunks.Values)
                            if (chunk?.objs != null)
                                foreach (var o in chunk.objs.Values)
                                {
                                    if (o.obj == null) continue;
                                    var tp = mainscript.GlobalFromUnityPos(o.obj.transform.position);
                                    if ((tp.x - me.x) * (tp.x - me.x) + (tp.z - me.z) * (tp.z - me.z) > r * r) continue;
                                    n++;
                                    double dt = Dist(tp);
                                    if (dt >= 4) continue;
                                    onRoad++;
                                    if (rows.Count < 10) rows.Add($"{c.name} record {F(Math.Round(o.gpos.x, 1))},{F(Math.Round(o.gpos.z, 1))} ({F(Math.Round(Dist(o.gpos), 1))} m) object {F(Math.Round(tp.x, 1))},{F(Math.Round(tp.z, 1))} ({F(Math.Round(dt, 1))} m) parent {(o.obj.transform.parent != null ? o.obj.transform.parent.name : "-")} chunk {F(Math.Round(o.chunkID.x))},{F(Math.Round(o.chunkID.z))}");
                                }
                    }
            return $"objects {n}, on the road {onRoad}: " + string.Join("; ", rows);
        }

        /// Biomes' nearest-road search (RoadRoute.NearestBone) against the game's own, at points every 7 m within r of
        /// x, z: how many differ by more than 1 m, the largest difference, and an example.
        public static string NearestCheck(double x, double z, double r)
        {
            var roads = mapSettingScript.RoadsNear(new Vector3d(x, 0, z));
            int n = 0, differ = 0; double worst = 0; string ex = "";
            for (double ox = -r; ox <= r; ox += 7)
                for (double oz = -r; oz <= r; oz += 7)
                {
                    var g = new Vector3d(x + ox, 0, z + oz);
                    RoadRoute.NearestOn = true; roadGenScript.NearestPointOnRoadBone(g, roads, out var mine);
                    RoadRoute.NearestOn = false; roadGenScript.NearestPointOnRoadBone(g, roads, out var game);
                    RoadRoute.NearestOn = true;
                    double dm = Math.Sqrt((mine.x - g.x) * (mine.x - g.x) + (mine.z - g.z) * (mine.z - g.z)), dg = Math.Sqrt((game.x - g.x) * (game.x - g.x) + (game.z - g.z) * (game.z - g.z));
                    double d = Math.Sqrt((mine.x - game.x) * (mine.x - game.x) + (mine.z - game.z) * (mine.z - game.z) + (mine.y - game.y) * (mine.y - game.y));
                    n++;
                    if (d > 1) { differ++; if (d > worst) { worst = d; ex = $"at {F(Math.Round(g.x))},{F(Math.Round(g.z))}: mine {F(Math.Round(mine.x, 1))},{F(Math.Round(mine.y, 1))},{F(Math.Round(mine.z, 1))} ({F(Math.Round(dm, 1))} m) game {F(Math.Round(game.x, 1))},{F(Math.Round(game.y, 1))},{F(Math.Round(game.z, 1))} ({F(Math.Round(dg, 1))} m)"; } }
                }
            return $"roads {roads.Count}, points {n}, differ {differ}, worst {F(Math.Round(worst, 1))} m {ex}";
        }

        /// The far road (FarRoad) and the road's kind at z: "kind stretch z0..z1".
        /// Water over the game's own road (its winding line, RoadLine), from..to (km of z): every road point whose water
        /// stands within 0.5 m under the road's height or over it, but at fords (playtest 2026-12-14: a road's
        /// line seen under a river's water). Count, worst and where.
        /// The Biomes water material's shader properties and values (and the game's own water material's, for the waves'
        /// speed and size, 2026-12-14, river waves bouncing too much and too fast).
        /// At x/z: the game's road height (RoadLine.RoadY), Biomes' road surface and layer, the land and the water.
        /// The road's short lines (under `maxM` m) in the chunks from km0 to km1: each line's length, middle, and how far
        /// its road stands under the land there (a short line apart from the main road made a trench, screenshot 10).
        public static string ShortLines(double km0, double km1, double maxM)
        {
            var w = Landscape.World; if (w == null || RoadLine.ChunkSize <= 0) return "none";
            var rows = new List<string>(); int lines = 0;
            for (long n = (long)Math.Floor(km0 * 1000 / RoadLine.ChunkSize); n <= (long)Math.Floor(km1 * 1000 / RoadLine.ChunkSize); n++)
            {
                var p = RoadLine.Path(n); if (p == null || p.PointCount == 0) continue;
                var st = p.LineStarts;
                for (int li = 0; li < st.Length; li++)
                {
                    lines++;
                    int a = st[li], b = li + 1 < st.Length ? st[li + 1] : p.PointCount;
                    double len = 0; for (int i = a + 1; i < b; i++) len += Math.Sqrt(Math.Pow(p.Num(i, 0) - p.Num(i - 1, 0), 2) + Math.Pow(p.Num(i, 1) - p.Num(i - 1, 1), 2));
                    if (len >= maxM) continue;
                    int m = (a + b) / 2; double mx = p.Num(m, 0), mz = p.Num(m, 1);
                    rows.Add($"chunk {n} line {li}/{st.Length}: {F(Math.Round(len))} m at {F(Math.Round(mx))},{F(Math.Round(mz))}, road {F(Math.Round(RoadLine.RoadY(mx, mz), 1))} land {F(Math.Round(w.NaturalHeight(mx, mz), 1))}");
                }
            }
            return $"lines {lines}, short: " + (rows.Count == 0 ? "none" : string.Join("; ", rows));
        }

        /// Tests: the distant terrain layers' tiles drawn or not (what hides far water from a height?).
        /// Tests: every renderer whose bounds come within r of global x/z (y ignored), grouped by object name (digits
        /// dropped), material and shader: count and the biggest bounds. To find what draws a picture.
        public static string RenderersNear(double x, double z, double r)
        {
            var c = mainscript.UnityPosFromGlobal(new Vector3d(x, 0, z));
            var groups = new Dictionary<string, (int n, float big)>();
            foreach (var rd in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (rd == null || !rd.enabled || !rd.gameObject.activeInHierarchy) continue;
                var b = rd.bounds; var p = b.ClosestPoint(new Vector3(c.x, b.center.y, c.z));
                if ((p.x - c.x) * (p.x - c.x) + (p.z - c.z) * (p.z - c.z) > r * r) continue;
                string name = System.Text.RegularExpressions.Regex.Replace(rd.gameObject.name, @"[0-9() ]+", "");
                var m = rd.sharedMaterial;
                string key = name + " | " + (m != null ? m.name : "-") + " | " + (m != null && m.shader != null ? m.shader.name : "-") + " | " + rd.GetType().Name + " | layer " + rd.gameObject.layer;
                groups.TryGetValue(key, out var g);
                groups[key] = (g.n + 1, Math.Max(g.big, b.size.magnitude));
            }
            var list = new List<string>();
            foreach (var kv in groups) list.Add($"{kv.Value.n}x {kv.Key} (biggest {kv.Value.big:0} m)");
            list.Sort();
            return string.Join("\n", list);
        }

        public static string DistantLayers(bool on)
        {
            int n = 0;
            foreach (var tg in UnityEngine.Object.FindObjectsOfType<terrainGenScript>())
            {
                if (tg.terrains == null || tg.vertexDist <= 10) continue;
                foreach (var kv in tg.terrains) { var t = kv.Value; if (t == null) continue; foreach (var r in t.GetComponentsInChildren<MeshRenderer>(true)) { r.enabled = on; n++; } }
            }
            return n + " renderers " + (on ? "on" : "off");
        }

        /// Tests: the water tiles within r of x/z: how many, wet, and their nearest/farthest distance from the player.
        /// Tests: set a float of the rivers' and lakes' material (to compare wave settings in the game).
        public static string WaterFloat(string prop, float v)
        {
            var m = WaterSurfaces.Material(); if (m == null || !m.HasProperty(prop)) return "no " + prop;
            m.SetFloat(prop, v); return prop + " " + m.GetFloat(prop);
        }

        public static string WaterNear(double x, double z, double r) => WaterSurfaces.Near(x, z, r);
        public static string WaterSpikes(double x, double z, double r, double hover) => WaterSurfaces.Spikes(x, z, r, hover);
        public static string WaterShow(string what, bool on) => WaterSurfaces.Show(what, on);

        /// Tests: every renderer whose object or material name contains `part` switched off (hide) or back on.
        static readonly List<Renderer> _hiddenNamed = new List<Renderer>();
        public static string HideNamed(string part, bool hide)
        {
            int n = 0;
            if (hide)
            {
                foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>())
                {
                    if (r == null || !r.enabled) continue;
                    var m = r.sharedMaterial;
                    if (r.gameObject.name.IndexOf(part, StringComparison.OrdinalIgnoreCase) < 0 && (m == null || (m.name.IndexOf(part, StringComparison.OrdinalIgnoreCase) < 0 && (m.shader == null || m.shader.name.IndexOf(part, StringComparison.OrdinalIgnoreCase) < 0)))) continue;
                    r.enabled = false; _hiddenNamed.Add(r); n++;
                }
                return "hidden " + n;
            }
            foreach (var r in _hiddenNamed) if (r != null) { r.enabled = true; n++; }
            _hiddenNamed.Clear();
            return "shown again " + n;
        }
        public static string WaterGaps(double x, double z, double r) => WaterSurfaces.Gaps(x, z, r);
        public static string WaterStale(double x, double z, double r) => WaterSurfaces.Stale(x, z, r);

        /// Across the road at its point nearest x/z: every `step` m out to `half` m each side, the ground (World.Height),
        /// the land before the road shapes it (Uncarved), the road's height and the ground colour's sand channel (r).
        public static string AcrossRoad(double x, double z, double half, double step)
        {
            var w = Landscape.World; if (w == null) return "none";
            if (!RoadLine.Nearest(x, z, out double nx, out double nz)) return "no road";
            w.RoadDir(nx, nz, out double dx, out double dz);
            double ax = dz, az = -dx, road = RoadLine.RoadY(nx, nz);
            var rows = new List<string> { "road " + F(Math.Round(road, 1)) };
            for (double o = -half; o <= half + 1e-6; o += step)
            {
                double px = nx + ax * o, pz = nz + az * o, g = w.Height(px, pz);
                var c = Landscape.Colour(px, pz, g);
                rows.Add($"{F(o)}:{F(Math.Round(g, 1))}/{F(Math.Round(w.Uncarved(px, pz, w.Regions.Weights(px, pz)), 1))}/r{F(Math.Round(c.r, 2))}");
            }
            return string.Join(" ", rows);
        }

        /// The road's feel from km0 to km1 (the game's own road: RoadLine's paths and RoadY), per biome: its length, the
        /// steepest 100 m and how much is over 10 %, crests followed within 150 m by a bend under 100 m radius (blind),
        /// and the worst grade change and kink where two links meet (a dot).
        public static string RoadFeel(double km0, double km1)
        {
            var w = Landscape.World; if (w == null || RoadLine.ChunkSize <= 0) return "none";
            var stats = new Dictionary<Core.Biome, double[]>();   // km, steepest, over10 (samples), samples, blind, worst blind radius, joinGrade, joinKink
            var worst = new Dictionary<Core.Biome, string>(); var steepAt = new Dictionary<Core.Biome, string>();
            for (long n = (long)Math.Floor(km0 * 1000 / RoadLine.ChunkSize); n <= (long)Math.Floor(km1 * 1000 / RoadLine.ChunkSize); n++)
            {
                var p = RoadLine.Path(n); if (p == null || p.PointCount == 0) continue;
                var st = p.LineStarts;
                for (int li = 0; li < st.Length; li++)
                {
                    int a = st[li], b = li + 1 < st.Length ? st[li + 1] : p.PointCount;
                    // resampled every 10 m, with the link (its end dot) of each point
                    var xs = new List<double>(); var zs = new List<double>(); var link = new List<double>();
                    double carry = 0; xs.Add(p.Num(a, 0)); zs.Add(p.Num(a, 1)); link.Add(p.Num(a, 3) * 1e-3 + p.Num(a, 4));
                    for (int i = a + 1; i < b; i++)
                    {
                        double x0 = p.Num(i - 1, 0), z0 = p.Num(i - 1, 1), x1 = p.Num(i, 0), z1 = p.Num(i, 1), l = Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0));
                        double at = 10 - carry;
                        while (at <= l) { double t = at / l; xs.Add(x0 + (x1 - x0) * t); zs.Add(z0 + (z1 - z0) * t); link.Add(p.Num(i, 3) * 1e-3 + p.Num(i, 4)); at += 10; }
                        carry = l - (at - 10);
                    }
                    int m = xs.Count; if (m < 30) continue;
                    var ys = new double[m]; var hd = new double[m];
                    for (int i = 0; i < m; i++) ys[i] = RoadLine.RoadY(xs[i], zs[i]);
                    for (int i = 0; i < m; i++) { int i0 = Math.Max(0, i - 1), i1 = Math.Min(m - 1, i + 1); hd[i] = Math.Atan2(xs[i1] - xs[i0], zs[i1] - zs[i0]); }
                    double Turn(int i0, int i1) { double d = hd[i1] - hd[i0]; while (d > Math.PI) d -= 2 * Math.PI; while (d < -Math.PI) d += 2 * Math.PI; return Math.Abs(d); }
                    for (int i = 0; i + 10 < m; i++)
                    {
                        double z = zs[i]; if (z < km0 * 1000 || z > km1 * 1000) continue;
                        var bio = w.Regions.Weights(xs[i], z).Own;
                        if (!stats.TryGetValue(bio, out var s0)) { stats[bio] = s0 = new double[8]; s0[5] = 1e9; }
                        s0[0] += 0.01; s0[3]++;
                        if (double.IsNaN(ys[i]) || double.IsNaN(ys[i + 10])) continue;
                        double g = Math.Abs(ys[i + 10] - ys[i]) / 100;
                        if (g > s0[1]) { s0[1] = g; steepAt[bio] = $"{Math.Round(xs[i])},{Math.Round(z)} road {Math.Round(ys[i], 1)}->{Math.Round(ys[i + 10], 1)}, layer at the dot line {Math.Round(w.RoadHeightPlain(RoadLine.XAt(z), z), 1)}->{Math.Round(w.RoadHeightPlain(RoadLine.XAt(zs[i + 10]), zs[i + 10]), 1)}"; }
                        if (g > 0.10) s0[2]++;
                        // a crest: highest within 60 m either way, at least 1.5 m over both ends
                        if (i >= 6 && i + 6 < m && ys[i] >= ys[i - 6] && ys[i] >= ys[i + 6] && ys[i] - Math.Max(ys[i - 6], ys[i + 6]) >= 1.5)
                        {
                            double minR = 1e9;
                            for (int k = i; k + 6 < m && k <= i + 15; k++) { double tr = Turn(k, k + 6); if (tr > 1e-4) minR = Math.Min(minR, 60 / tr); }
                            if (minR < 100) { s0[4]++; if (minR < s0[5]) { s0[5] = minR; worst[bio] = $"blind {Math.Round(minR)} m at {Math.Round(xs[i])},{Math.Round(z)}"; } }
                        }
                        // a link's end (its dot): the grade and heading either side
                        if (i >= 5 && i + 5 < m && link[i] != link[i + 1])
                        {
                            double ga = (ys[i] - ys[i - 5]) / 50, gb = (ys[i + 5] - ys[i]) / 50;
                            s0[6] = Math.Max(s0[6], Math.Abs(gb - ga));
                            s0[7] = Math.Max(s0[7], Turn(i - 3, i + 3) * 180 / Math.PI);
                        }
                    }
                }
            }
            var rows = new List<string>();
            foreach (var kv in stats)
            {
                var v = kv.Value;
                rows.Add($"{kv.Key}: {F(Math.Round(v[0], 1))} km, steepest {F(Math.Round(v[1] * 100, 1))} %{(steepAt.TryGetValue(kv.Key, out var sa) ? " (" + sa + ")" : "")}, over 10 % {F(Math.Round(v[2] / Math.Max(1, v[3]) * 100, 2))} %, blind crests {v[4]}{(worst.TryGetValue(kv.Key, out var wr) ? " (" + wr + ")" : "")}, join grade change {F(Math.Round(v[6] * 100, 1))} %, join kink {F(Math.Round(v[7], 1))} deg");
            }
            return string.Join("; ", rows);
        }

        /// The road's character at x/z (Core.Landforms.Dynamic): its value (0 flat .. 1 hilly) and the short layers' heights.
        public static string Character(double x, double z)
        {
            var w = Landscape.World; if (w == null) return "none";
            if (Core.Landforms.Dynamic == Core.Landforms.DynamicRoads.Off) return "off (" + RoadStyle.Current + ")";
            w.Forms.Character(x, z, out double c, out double h, out double r);
            return $"{F(Math.Round(w.Forms.CharacterValue(x, z), 2))} crests {F(Math.Round(c, 1))} m hills {F(Math.Round(h, 1))} m relief x{F(Math.Round(r, 2))}";
        }

        /// Rivers crossing the main road from z0 on: x, z, level, frozen (1/0) each, up to `max` over `km` km.
        public static string Rivers(double z0, double km, int max)
        {
            var w = Landscape.World; if (w == null) return "none"; var l = new List<string>(); double last = -1e9;
            for (double z = z0; z < z0 + km * 1000 && l.Count < max; z += 40)
            {
                if (z - last < 800) continue;
                double x = RoadLine.XAt(z); if (double.IsNaN(x)) x = 0;
                var b = w.Regions.Weights(x, z);
                if (w.Waters.RiverUnder(x, z, b) <= 0.9) continue;
                last = z; l.Add(F(Math.Round(x)) + " " + F(z) + " " + F(Math.Round(w.Waters.Level(x, z), 2)) + " " + (w.Waters.Frozen(x, z) ? 1 : 0) + " " + b.Own);
            }
            return string.Join("|", l);
        }

        public static string RiverLevelAt(double x, double z) { var w = Landscape.World; return w == null ? "none" : F(Math.Round(w.WaterLevel(x, z), 3)); }

        /// Jumps in the river's level along its middle line: walks `half` m both ways and gives the biggest differences over 10 m.
        public static string RiverJumps(double x, double z, double half)
        {
            var L = new List<double[]>(); foreach (var p in RiverLine(x, z, half, 10).Split('|')) { var c = p.Split(' '); if (c.Length == 4) L.Add(Array.ConvertAll(c, v => double.Parse(v, CultureInfo.InvariantCulture))); }
            var J = new List<(double d, string at)>(); int wet = 0;
            for (int i = 1; i < L.Count; i++) if (!double.IsNaN(L[i][2]) && !double.IsNaN(L[i - 1][2])) { wet++; J.Add((Math.Abs(L[i][2] - L[i - 1][2]), F(L[i][0]) + "," + F(L[i][1]))); }
            J.Sort((a, b) => b.d.CompareTo(a.d)); var o = new List<string>(); for (int i = 0; i < 4 && i < J.Count; i++) o.Add(F(Math.Round(J[i].d, 2)) + " m at " + J[i].at);
            return "points " + L.Count + ", wet pairs " + wet + ": " + string.Join("; ", o);
        }

        /// The middle of the river past x/z, from the point nearest on, both ways: "x z level ground" every `step` m.
        public static string RiverLine(double x, double z, double half, double step)
        {
            var w = Landscape.World; if (w == null) return "none"; var o = new List<string>(); const double e = 2;
            for (int dir = -1; dir <= 1; dir += 2)
            {
                double px = x, pz = z; var part = new List<string>();
                for (double t = 0; t <= half; t += step)
                {
                    double gx = 0, gz = 0, gg = 1;
                    for (int k = 0; k < 3; k++)
                    {
                        double n = w.Waters.LineValue(px, pz); gx = (w.Waters.LineValue(px + e, pz) - n) / e; gz = (w.Waters.LineValue(px, pz + e) - n) / e; gg = Math.Sqrt(gx * gx + gz * gz);
                        if (gg < 1e-12) break; px -= n * gx / (gg * gg); pz -= n * gz / (gg * gg);
                    }
                    if (dir == 1 || t > 0) part.Add(F(Math.Round(px, 1)) + " " + F(Math.Round(pz, 1)) + " " + F(Math.Round(w.WaterLevel(px, pz), 2)) + " " + F(Math.Round(w.Height(px, pz), 2)));
                    if (gg < 1e-12) break; px += dir * -gz / gg * step; pz += dir * gx / gg * step;
                }
                if (dir < 0) part.Reverse(); o.AddRange(part);
            }
            return string.Join("|", o);
        }

        public static string RiverWalk(double x, double z, double half, double step)
        {
            var w = Landscape.World; if (w == null) return "none";
            return w.Waters.RiverWalk(x, z, half, step);
        }

        public static string RoadWaterAt(double x, double z)
        {
            var w = Landscape.World; if (w == null) return "none";
            return $"roadY {F(Math.Round(RoadLine.RoadY(x, z), 2))} surface {F(Math.Round(w.RoadSurface(x, z), 2))} layer {F(Math.Round(w.RoadHeight(x, z), 2))} landscape {F(Math.Round(Landscape.Road(x, z), 2))} height {F(Math.Round(w.Height(x, z), 2))} water {F(Math.Round(w.WaterLevel(x, z), 2))} roadDist {F(Math.Round(w.RoadDistance(x, z), 1))}";
        }

        /// Tests: the water with the game's reflection pictures (as it was) or without; how many tiles, and what the tiles near have.
        public static string WaterPictures(bool own)
        {
            WaterSurfaces.OwnPictures = own; int n = 0;
            foreach (var r in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
                if (r.sharedMaterial != null && (r.sharedMaterial.name == "Biomes water" || r.sharedMaterial.name == "Biomes ice"))
                {
                    r.reflectionProbeUsage = own ? UnityEngine.Rendering.ReflectionProbeUsage.BlendProbes : UnityEngine.Rendering.ReflectionProbeUsage.Off;
                    r.lightProbeUsage = own ? UnityEngine.Rendering.LightProbeUsage.BlendProbes : UnityEngine.Rendering.LightProbeUsage.Off; n++;
                }
            return "tiles " + n + ", rings " + WaterRings.Now;
        }

        /// Tests: the dunes' steep faces: colour, and the slopes (normal.y) where it begins and is full.
        public static string SandLook(float r, float g, float b, float min, float max)
        {
            RockTint.SandFace = new Color(r, g, b, 1); RockTint.SandSlopeMin = min; RockTint.SandSlopeMax = max; RockTint.Again(); return "game's " + RockTint.GameTint();
        }

        /// Tests: the car nearest the player, its place in the world; the live reflection pictures and how far they reach.
        public static string CarAt()
        {
            carscript best = null; float d = 1e9f; var me = mainscript.s.player.transform.position;
            foreach (var c in UnityEngine.Object.FindObjectsOfType<carscript>()) { float e = (c.transform.position - me).sqrMagnitude; if (e < d) { d = e; best = c; } }
            if (best == null) return "none"; var g = mainscript.GlobalFromUnityPos(best.transform.position); return F(g.x) + " " + F(g.z) + " " + F(g.y);
        }
        public static string Pictures()
        {
            var sb = new StringBuilder("realtime " + QualitySettings.realtimeReflectionProbes + ";");
            foreach (var p in UnityEngine.Object.FindObjectsOfType<ReflectionProbe>())
                sb.Append(" " + p.transform.root.name + (p.enabled ? " on" : " off") + " size " + p.size + " " + F(Math.Round((p.transform.position - mainscript.s.player.transform.position).magnitude)) + " m;");
            return sb.ToString();
        }

        /// Tests: `frames` pictures, `fps` of the game's time a second, whatever the real speed: a film of moving water.
        public static string Film(string name, int frames, int fps)
        {
            string dir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "tldrevamp-evidence", "film-" + name); System.IO.Directory.CreateDirectory(dir);
            mainscript.s.StartCoroutine(Filming(dir, frames, fps)); return dir;
        }
        static System.Collections.IEnumerator Filming(string dir, int frames, int fps)
        {
            float was = Time.captureDeltaTime; Time.captureDeltaTime = 1f / fps;
            for (int i = 0; i < frames; i++) { yield return new WaitForEndOfFrame(); var t = ScreenCapture.CaptureScreenshotAsTexture(); System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, i.ToString("000") + ".jpg"), t.EncodeToJPG(88)); UnityEngine.Object.Destroy(t); yield return null; }
            Time.captureDeltaTime = was; System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "done"), "");
        }

        public static string WaterShader()
        {
            var sb = new StringBuilder();
            void Dump(Material m)
            {
                if (m == null) { sb.Append("null; "); return; }
                var sh = m.shader; sb.Append(m.name + " (" + sh.name + "):");
                for (int i = 0; i < sh.GetPropertyCount(); i++)
                {
                    string n = sh.GetPropertyName(i); var t = sh.GetPropertyType(i);
                    string v = t == UnityEngine.Rendering.ShaderPropertyType.Float || t == UnityEngine.Rendering.ShaderPropertyType.Range ? F(m.GetFloat(n))
                        : t == UnityEngine.Rendering.ShaderPropertyType.Vector ? m.GetVector(n).ToString("0.###")
                        : t == UnityEngine.Rendering.ShaderPropertyType.Color ? m.GetColor(n).ToString("0.###")
                        : (m.GetTexture(n) != null ? m.GetTexture(n).name + " st" + m.GetTextureScale(n).ToString("0.###") : "none");
                    sb.Append(" " + n + "=" + v);
                }
                sb.Append("; ");
            }
            Dump(WaterSurfaces.Material());
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                if (m != null && m.shader != null && m.shader.name == "Custom/geneszWaterShader" && !m.name.StartsWith("Biomes")) { Dump(m); break; }
            return sb.ToString();
        }

        public static string WaterOnRoad(double fromKm, double toKm)
        {
            var w = Landscape.World; if (w == null || !RoadLine.Ready) return "none";
            int pts = 0, wet = 0, fords = 0, bad = 0; double worst = double.MinValue, wx = 0, wz = 0;
            var sb = new StringBuilder();
            for (long n = (long)Math.Floor(fromKm * 1000 / RoadLine.ChunkSize); n <= (long)Math.Floor(toKm * 1000 / RoadLine.ChunkSize); n++)
            {
                var path = RoadLine.Path(n); if (path == null) continue;
                for (int i = 0; i < path.PointCount; i++)
                {
                    double x = path.Num(i, 0), z = path.Num(i, 1);
                    if (z < fromKm * 1000 || z > toKm * 1000) continue;
                    pts++;
                    double lv = w.WaterLevel(x, z); if (double.IsNaN(lv)) continue;
                    wet++;
                    double road = RoadLine.RoadY(x, z); if (double.IsNaN(road)) continue;
                    var bw = w.Regions.Weights(x, z);
                    w.Waters.Creek(x, z, bw, out double kd, out _, out _, out double kst, out double kcx, out double kcz);
                    if (kst >= Core.Water.Wet && kd < Core.Water.FordDipHalf && w.Waters.Fordness(kcx, kcz) > 0.5) { fords++; continue; }
                    double up = lv - (road - 0.5);
                    if (up > 0) { bad++; if (sb.Length < 600) sb.Append($" {F(Math.Round(x))},{F(Math.Round(z))}:{F(Math.Round(up, 2))}"); }
                    if (up > worst) { worst = up; wx = x; wz = z; }
                }
            }
            return $"points {pts} wet {wet} fords {fords} over {bad}, worst {F(Math.Round(worst, 2))} at {F(Math.Round(wx))},{F(Math.Round(wz))};" + sb;
        }

        public static string FarRoadInfo(double z)
        {
            var w = Landscape.World; if (w == null) return "none";
            long i = Core.RoadKinds.Stretch(w.Seed, z); var (z0, z1) = Core.RoadKinds.Bounds(w.Seed, i);
            return global::Biomes.FarRoad.Stats + $" kind {Core.RoadKinds.At(w.Seed, z)} stretch {i} {F(Math.Round(z0))}..{F(Math.Round(z1))}";
        }

        /// The game's road pieces (itemdatabase.roads): per id its name, the skinned mesh's size and texture mapping
        /// (u, v ranges, x range across), bones and bone length, and each renderer's material, shader and texture.
        public static string RoadPrefabs()
        {
            var sb = new StringBuilder();
            var roads = itemdatabase.s.roads;
            for (int i = 0; i < roads.Length; i++)
            {
                var r = roads[i]; if (r == null) { sb.Append(i + ": null; "); continue; }
                sb.Append(i + " " + r.name + ":");
                var rs = r.GetComponent<roadscript>();
                if (rs != null) sb.Append($" bones {(rs.bones != null ? rs.bones.Length : 0)} boneLength {F(rs.boneLength)} heightAboveSand {F(rs.heightAboveSand)}");
                foreach (var rend in r.GetComponentsInChildren<Renderer>(true))
                {
                    Mesh m = rend is SkinnedMeshRenderer smr ? smr.sharedMesh : rend.GetComponent<MeshFilter>()?.sharedMesh;
                    sb.Append($" [{rend.name} {rend.GetType().Name}");
                    if (m != null)
                    {
                        var v = m.vertices; var uv = m.uv;
                        float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue, u0 = float.MaxValue, u1 = float.MinValue, w0 = float.MaxValue, w1 = float.MinValue;
                        foreach (var p in v) { x0 = Math.Min(x0, p.x); x1 = Math.Max(x1, p.x); y0 = Math.Min(y0, p.y); y1 = Math.Max(y1, p.y); z0 = Math.Min(z0, p.z); z1 = Math.Max(z1, p.z); }
                        foreach (var q in uv) { u0 = Math.Min(u0, q.x); u1 = Math.Max(u1, q.x); w0 = Math.Min(w0, q.y); w1 = Math.Max(w1, q.y); }
                        sb.Append($" verts {v.Length} x {F(x0)}..{F(x1)} y {F(y0)}..{F(y1)} z {F(z0)}..{F(z1)} u {F(u0)}..{F(u1)} v {F(w0)}..{F(w1)} sub {m.subMeshCount}");
                    }
                    foreach (var mat in rend.sharedMaterials)
                        if (mat != null) sb.Append($" mat {mat.name}/{(mat.shader != null ? mat.shader.name : "?")}/{(mat.mainTexture != null ? mat.mainTexture.name : "-")} scale {F(mat.mainTextureScale.x)},{F(mat.mainTextureScale.y)}");
                    sb.Append("]");
                }
                sb.Append("; ");
            }
            return sb.ToString();
        }

        /// The game's terrain layers: name, distant flag, point spacing, tile size, enabled; and the distant-terrain setting.
        public static string Terrains()
        {
            var sb = new StringBuilder();
            foreach (var t in UnityEngine.Object.FindObjectsOfType<terrainGenScript>())
                sb.Append($"{t.name}: distant {t.isDistantTerrain} spacing {F(Math.Round(t.vertexDist, 1))} tile {F(t.tileSize)} on {t.isActiveAndEnabled}; ");
            try { sb.Append("distant terrain setting " + settingsscript.s.S.GetDistantTerrain()); } catch (Exception e) { sb.Append(e.GetType().Name); }
            return sb.ToString();
        }

        /// Hides (or shows again) the player's own body and hands for aerial pictures: looking steeply down, the hands
        /// stood in the top views (2026-12-14). Only renderers that were on are hidden, and only those come back.
        public static string HideBody(bool hide)
        {
            var p = mainscript.s != null ? mainscript.s.player : null;
            if (p == null) return "no player";
            if (hide)
            {
                foreach (var r in p.GetComponentsInChildren<Renderer>(true))
                    if (r != null && r.enabled) { r.enabled = false; _hidden.Add(r); }
                return "hidden " + _hidden.Count;
            }
            int n = 0;
            foreach (var r in _hidden) if (r != null) { r.enabled = true; n++; }
            _hidden.Clear();
            return "shown " + n;
        }

        static readonly System.Collections.Generic.List<Renderer> _hidden = new System.Collections.Generic.List<Renderer>();

        /// The water material's look: "r,g,b,surfaceAlpha,fogAlpha,fogDepthMax,gloss" (no spaces: the bridge splits on them).
        public static string WaterLook(string spec)
        {
            var f = Array.ConvertAll(spec.Split(','), v => float.Parse(v, CultureInfo.InvariantCulture));
            WaterSurfaces.Tint = new Color(f[0], f[1], f[2], 1f);
            if (f.Length > 3) WaterSurfaces.SurfaceAlpha = f[3];
            if (f.Length > 4) WaterSurfaces.FogAlpha = f[4];
            if (f.Length > 5) WaterSurfaces.FogDepthMax = f[5];
            if (f.Length > 6) WaterSurfaces.Gloss = f[6];
            WaterSurfaces.Style(WaterSurfaces.Material());
            return "ok";
        }

        /// The player in the water: in it, under, wading, the level and the head's depth, breath, gravity, velocity.
        public static string Swim()
        {
            var p = mainscript.s != null ? mainscript.s.player : null;
            var head = p != null && p.Cam != null ? mainscript.GlobalFromUnityPos(p.Cam.transform.position) : new Vector3d(0, 0, 0);
            return "{\"inWater\":" + (Swimming.InWater ? "true" : "false") + ",\"under\":" + (Swimming.Under ? "true" : "false") + ",\"wading\":" + (Swimming.Wading ? "true" : "false") +
                   ",\"level\":" + F(Math.Round(Swimming.LevelHere, 2)) + ",\"headY\":" + F(Math.Round(head.y, 2)) + ",\"headDepth\":" + F(Math.Round(Swimming.HeadDepth, 2)) +
                   ",\"breath\":" + F(Math.Round(Swimming.Breath, 1)) + ",\"gravity\":" + (p != null && p.RB != null && p.RB.useGravity ? "true" : "false") +
                   ",\"vy\":" + F(p != null && p.RB != null ? Math.Round(p.RB.velocity.y, 2) : 0) + ",\"fog\":" + (RenderSettings.fog ? "true" : "false") + "}";
        }

        /// Put the player at global x/z, `depth` m under the water's surface there (for swimming tests).
        public static string IntoWater(double x, double z, double depth)
        {
            var w = Landscape.World;
            if (w == null) return "not in a Biomes world";
            double level = w.WaterLevel(x, z);
            if (double.IsNaN(level)) return "no water at " + F(x) + " " + F(z);
            var u = mainscript.UnityPosFromGlobal(new Vector3d(x, level - depth - 1.6, z));
            mainscript.s.player.Teleport(u);
            return "level " + F(Math.Round(level, 2)) + ", ground " + F(Math.Round(w.Height(x, z), 2));
        }

        /// The band colours for ColourBands: "r,g,b,a;r,g,b,a;..." (each band 25 m wide across x, repeating).
        public static string BandColours(string list)
        {
            var cols = new List<Color>();
            foreach (var part in list.Split(';'))
            {
                var f = part.Split(',');
                if (f.Length != 4) continue;
                cols.Add(new Color(float.Parse(f[0], CultureInfo.InvariantCulture), float.Parse(f[1], CultureInfo.InvariantCulture), float.Parse(f[2], CultureInfo.InvariantCulture), float.Parse(f[3], CultureInfo.InvariantCulture)));
            }
            if (cols.Count > 0) { Landscape.BandSet = cols.ToArray(); Landscape.ForgetMemo(); }
            return "bands: " + cols.Count;
        }

        /// Every loaded object whose renderers use one of the shaders a biome world would reuse for plants (SpeedTree,
        /// the grass shader): its root's name, whether it is a prefab asset or in the scene, its size and LODs.
        public static string Plants()
        {
            Directory.CreateDirectory(Dir);
            var roots = new Dictionary<GameObject, string>();
            foreach (var r in Resources.FindObjectsOfTypeAll<Renderer>())
            {
                if (r == null) continue;
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || m.shader == null) continue;
                    string s = m.shader.name;
                    if (!(s.StartsWith("Nature/SpeedTree") || s.Contains("Grass") || s.Contains("Impostor"))) continue;
                    var root = r.transform.root.gameObject;
                    if (!roots.ContainsKey(root)) roots[root] = s;
                }
            }
            var sb = new StringBuilder("[");
            int n = 0;
            foreach (var kv in roots)
            {
                var go = kv.Key;
                if (n++ > 0) sb.Append(',');
                sb.Append("{\"shader\":").Append(Str(kv.Value)).Append(",\"inScene\":").Append(go.scene.IsValid() ? "true" : "false")
                  .Append(",\"active\":").Append(go.activeInHierarchy ? "true" : "false").Append(",\"info\":").Append(Prefab(go)).Append('}');
            }
            sb.Append(']');
            File.WriteAllText(Path.Combine(Dir, "plants.json"), sb.ToString());
            return roots.Count + " plant roots";
        }

        /// The textures of the terrain, grass and water materials as PNG (at most 1024 px), to see what the ground has.
        public static string Textures()
        {
            Directory.CreateDirectory(Dir);
            var done = new HashSet<string>();
            var lines = new List<string>();
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (m == null || m.shader == null) continue;
                string s = m.shader.name;
                if (!(s.Contains("Water") || s.Contains("Terrain") || s.Contains("Grass"))) continue;
                var sh = m.shader;
                for (int i = 0; i < sh.GetPropertyCount(); i++)
                {
                    if (sh.GetPropertyType(i) != ShaderPropertyType.Texture) continue;
                    var tex = m.GetTexture(sh.GetPropertyName(i));
                    if (tex == null || !(tex is Texture2D) || !done.Add(tex.name + "_" + tex.GetInstanceID())) continue;
                    try
                    {
                        string file = Safe(m.name + "__" + sh.GetPropertyName(i) + "__" + tex.name) + ".png";
                        Save(tex, Path.Combine(Dir, file));
                        lines.Add(file + " " + tex.width + "x" + tex.height);
                    }
                    catch (Exception e) { lines.Add(tex.name + " failed: " + e.Message); }
                }
            }
            File.WriteAllLines(Path.Combine(Dir, "textures.txt"), lines);
            return lines.Count + " textures in " + Dir;
        }

        /// Tests: what the car mirrors show now (their pictures, nearest mirror first) into Biomes-probe/mirror-<name>-<i>.png.
        public static string MirrorShot(string name)
        {
            if (mainscript.s == null || mainscript.s.Mirrors == null) return "no mirrors";
            Directory.CreateDirectory(Dir);
            int n = 0; var ms = mainscript.s.Mirrors;
            for (int i = 0; i < ms.Count && i < 5; i++)
            {
                var rt = ms[i].rt != null ? ms[i].rt : ms[i].C != null ? ms[i].C.targetTexture : null;
                if (rt == null) continue;
                Save(rt, Path.Combine(Dir, "mirror-" + Safe(name) + "-" + i + ".png"));
                n++;
            }
            return n + " mirror pictures saved";
        }

        static void Save(Texture tex, string path) => Save(tex, path, 1024);

        static void Save(Texture tex, string path, int max)
        {
            int w = tex.width, h = tex.height;
            while (w > max || h > max) { w /= 2; h /= 2; }
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            Graphics.Blit(tex, rt);
            RenderTexture.active = rt;
            var t2 = new Texture2D(w, h, TextureFormat.RGBA32, false);
            t2.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            t2.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            File.WriteAllBytes(path, t2.EncodeToPNG());
            UnityEngine.Object.Destroy(t2);
        }

        static string Safe(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s) sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
            return sb.ToString();
        }

        /// A material: its shader, keywords, render queue and every shader property with its value.
        static string Mat(Material m)
        {
            if (m == null) return "null";
            var sb = new StringBuilder("{\"name\":").Append(Str(m.name)).Append(",\"shader\":").Append(Str(m.shader != null ? m.shader.name : null));
            sb.Append(",\"queue\":").Append(m.renderQueue).Append(",\"keywords\":[");
            var kw = m.shaderKeywords;
            for (int i = 0; i < kw.Length; i++) { if (i > 0) sb.Append(','); sb.Append(Str(kw[i])); }
            sb.Append("],\"props\":[");
            var sh = m.shader;
            for (int i = 0; sh != null && i < sh.GetPropertyCount(); i++)
            {
                if (i > 0) sb.Append(',');
                string name = sh.GetPropertyName(i);
                var type = sh.GetPropertyType(i);
                sb.Append("{\"name\":").Append(Str(name)).Append(",\"desc\":").Append(Str(sh.GetPropertyDescription(i))).Append(",\"type\":").Append(Str(type.ToString())).Append(",\"value\":");
                switch (type)
                {
                    case ShaderPropertyType.Texture:
                        var t = m.GetTexture(name);
                        sb.Append(t == null ? "null" : "{\"tex\":" + Str(t.name) + ",\"w\":" + t.width + ",\"h\":" + t.height + ",\"dim\":" + Str(t.dimension.ToString()) +
                                  ",\"scale\":" + V(m.GetTextureScale(name)) + ",\"offset\":" + V(m.GetTextureOffset(name)) + "}");
                        break;
                    case ShaderPropertyType.Color: var c = m.GetColor(name); sb.Append("[" + F(c.r) + "," + F(c.g) + "," + F(c.b) + "," + F(c.a) + "]"); break;
                    case ShaderPropertyType.Vector: var v = m.GetVector(name); sb.Append("[" + F(v.x) + "," + F(v.y) + "," + F(v.z) + "," + F(v.w) + "]"); break;
                    case ShaderPropertyType.Int: sb.Append(m.GetInt(name)); break;
                    default: sb.Append(F(m.GetFloat(name))); break;
                }
                if (type == ShaderPropertyType.Range) { var r = sh.GetPropertyRangeLimits(i); sb.Append(",\"range\":[" + F(r.x) + "," + F(r.y) + "]"); }
                sb.Append('}');
            }
            return sb.Append("]}").ToString();
        }

        static string V(Vector2 v) => "[" + F(v.x) + "," + F(v.y) + "]";

        /// A scenery prefab: its renderers' shaders, LODs, size and colliders.
        static string Prefab(GameObject go)
        {
            if (go == null) return "null";
            var sb = new StringBuilder("{\"name\":").Append(Str(go.name)).Append(",\"renderers\":[");
            var shaders = new SortedSet<string>();
            int tris = 0;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var m in r.sharedMaterials) if (m != null && m.shader != null) shaders.Add(m.shader.name);
                var mf = r.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null) tris += mf.sharedMesh.triangles.Length / 3;
            }
            int n = 0;
            foreach (var s in shaders) { if (n++ > 0) sb.Append(','); sb.Append(Str(s)); }
            var lod = go.GetComponentInChildren<LODGroup>(true);
            var b = new Bounds();
            bool first = true;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true)) { if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds); }
            sb.Append("],\"tris\":").Append(tris).Append(",\"lods\":").Append(lod != null ? lod.lodCount : 0);
            sb.Append(",\"size\":[").Append(F(b.size.x)).Append(',').Append(F(b.size.y)).Append(',').Append(F(b.size.z)).Append(']');
            sb.Append(",\"colliders\":").Append(go.GetComponentsInChildren<Collider>(true).Length);
            sb.Append(",\"components\":[");
            n = 0;
            foreach (var c in go.GetComponents<Component>()) { if (c == null) continue; if (n++ > 0) sb.Append(','); sb.Append(Str(c.GetType().Name)); }
            return sb.Append("]}").ToString();
        }

        /// Fields of an object as JSON: numbers, strings, enums, vectors; Unity objects by name; lists and nested classes
        /// up to `depth`; big collections by count only.
        static string Obj(object o, int depth)
        {
            if (o == null) return "null";
            var sb = new StringBuilder("{");
            int n = 0;
            foreach (var f in o.GetType().GetFields(Inst))
            {
                if (f.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false)) continue;
                object v;
                try { v = f.GetValue(o); } catch { continue; }
                if (n++ > 0) sb.Append(',');
                sb.Append(Str(f.Name)).Append(':').Append(Val(v, depth));
            }
            return sb.Append('}').ToString();
        }

        static string Val(object v, int depth)
        {
            switch (v)
            {
                case null: return "null";
                case string s: return Str(s);
                case bool b: return b ? "true" : "false";
                case float f: return float.IsNaN(f) || float.IsInfinity(f) ? Str(f.ToString(CultureInfo.InvariantCulture)) : F(f);
                case double d: return double.IsNaN(d) || double.IsInfinity(d) ? Str(d.ToString(CultureInfo.InvariantCulture)) : F(d);
                case int _: case long _: case short _: case byte _: case uint _: return Convert.ToString(v, CultureInfo.InvariantCulture);
                case Enum e: return Str(e.ToString());
                case Vector3 v3: return "[" + F(v3.x) + "," + F(v3.y) + "," + F(v3.z) + "]";
                case Vector2 v2: return V(v2);
                case Vector3d vd: return "[" + F(vd.x) + "," + F(vd.y) + "," + F(vd.z) + "]";
                case Color c: return "[" + F(c.r) + "," + F(c.g) + "," + F(c.b) + "," + F(c.a) + "]";
                case AnimationCurve ac: return "{\"curveKeys\":" + ac.length + "}";
                case UnityEngine.Object uo: return uo == null ? "null" : Str(uo.GetType().Name + ":" + uo.name);
                case IDictionary dict: return "{\"count\":" + dict.Count + "}";
                case IList list:
                    if (list.Count > 64 || depth <= 0) return "{\"count\":" + list.Count + "}";
                    var sb = new StringBuilder("[");
                    for (int i = 0; i < list.Count; i++) { if (i > 0) sb.Append(','); sb.Append(Val(list[i], depth - 1)); }
                    return sb.Append(']').ToString();
            }
            var t = v.GetType();
            if (t.IsPrimitive) return Str(v.ToString());
            if (depth <= 0 || t.Namespace == "System.Threading" || t.Namespace == "System.Threading.Tasks") return Str(t.Name);
            return Obj(v, depth - 1);
        }

        static string Str(string s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }
    }
}
