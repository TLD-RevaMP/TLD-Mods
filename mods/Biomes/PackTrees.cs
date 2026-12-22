using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using BepInEx;
using UnityEngine;

namespace Biomes
{
    /// Trees from free model packs (CC0 models; textures partly stock photos, see CREDITS.md), loaded at runtime from
    /// OBJ files and their textures: no asset bundle, no Unity editor. They come from Biomes.art (Art: one packed
    /// file, as shipped) or, in development, BepInEx/plugins/Biomes/TreePacks/<pack>/; neither is in git.
    ///
    /// OBJ is right-handed, Unity left-handed: x is mirrored and the triangles turned. Bark is opaque; leaves (a PNG
    /// with transparency) are alpha-cut and two-sided, as leaf cards are seen from both sides. All matte, like the
    /// game's own objects.
    public static class PackTrees
    {
        public static string Root => Path.Combine(Paths.PluginPath, "Biomes", "TreePacks");
        static GameObject _holder;
        /// The templates loaded so far (for the frame-time probes).
        public static IEnumerable<GameObject> Templates => _cache.Values;
        static readonly Dictionary<string, GameObject> _cache = new Dictionary<string, GameObject>();
        static readonly Dictionary<string, Texture2D> _textures = new Dictionary<string, Texture2D>();

        /// A template tree from an OBJ (null if it can't be read). texDirs: where its textures are looked for.
        /// solid: a convex collider of the model's own shape (logs and rocks lie wide); false: an upright trunk capsule.
        /// picture: take its far-forest picture (trees; not the forest floor, which never turns into cards).
        public static GameObject Load(string obj, string[] texDirs, float scale, bool solid = false, bool picture = true)
        {
            string key = obj + "|" + scale.ToString(CultureInfo.InvariantCulture) + (solid ? "|solid" : "");
            if (_cache.TryGetValue(key, out var t) && t != null) return t;
            if (!Art.Exists(obj)) return null;
            if (_holder == null)
            {
                _holder = new GameObject("BiomesPackTreeTemplates") { hideFlags = HideFlags.HideAndDontSave };
                _holder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(_holder);
            }
            var parsed = Ahead(obj) ?? Parse(obj);
            if (parsed == null) return null;
            var mtl = parsed.Mtl; var outV = parsed.V; var outT = parsed.T; var outN = parsed.N; var subs = parsed.Subs;
            bool hasNormals = parsed.HasNormals;
            // the model's size: each vertex as the parser read it (mirrored x), times the scale, as the parser once did
            if (scale != 1f) for (int i = 0; i < outV.Count; i++) outV[i] = outV[i] * scale;
            if (outV.Count == 0) return null;
            var mats = new List<Material>();
            var triLists = new List<List<int>>();
            foreach (var (matName, tris) in subs)
            {
                if (tris.Count == 0) continue;
                var tex = FindTexture(mtl.TryGetValue(matName, out var file) ? file : null, matName, texDirs);
                bool cut = tex != null && HasTransparency(tex);   // PNGs load as ARGB32 or RGBA32: look at the alpha itself
                Shaders.Load();
                bool own = cut && Shaders.Ready;   // Biomes' leaf shader: both sides from one copy (Shaders)
                var m = own ? Shaders.Cut(tex, 0.45f) : Matte(tex, cut);
                if (own) Made.Add(m);
                if (cut)
                {
                    // leaf cards lit like a round crown: normals out from the trunk and up, not across the card
                    // (a flat card's own normal lights it black when seen edge-on to the sun)
                    foreach (int idx in tris)
                    {
                        var pv = outV[idx];
                        outN[idx] = (new Vector3(pv.x, 0, pv.z).normalized * 0.6f + Vector3.up * 0.8f).normalized;
                    }
                    // the back of the leaves: the same triangles the other way round (not with Biomes' own shader,
                    // which draws both sides of one copy)
                    if (!own)
                    {
                    var back = new List<int>(tris.Count);
                    for (int i = 0; i + 2 < tris.Count; i += 3)
                        for (int k = 2; k >= 0; k--)
                        {
                            int src = tris[i + k];
                            outV.Add(outV[src]); outT.Add(outT[src]); outN.Add(outN[src]);   // round-crown normals: the same on both sides
                            back.Add(outV.Count - 1);
                        }
                    tris.AddRange(back);
                    }
                }
                mats.Add(m); triLists.Add(tris);
            }
            var mesh = new Mesh { name = Path.GetFileNameWithoutExtension(obj) };
            if (outV.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(outV); mesh.SetUVs(0, outT); mesh.SetNormals(outN);
            mesh.subMeshCount = triLists.Count;
            for (int i = 0; i < triLists.Count; i++) mesh.SetTriangles(triLists[i], i);
            if (!hasNormals) mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            // stand it on its lowest point
            var b = mesh.bounds;
            var go = new GameObject("BiomesPack_" + mesh.name);
            go.transform.SetParent(_holder.transform, false);
            var child = new GameObject("mesh");
            child.transform.SetParent(go.transform, false);
            child.transform.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            child.AddComponent<MeshRenderer>().sharedMaterials = mats.ToArray();
            // Trees: no game component for the floating origin. Every such component sits in one game list that each
            // destroyed one searches twice; with a forest's ~13000 trees in it, a building or road chunk going cost up to
            // 1-2 s (bench, 2026-12-14). FarForest moves Biomes' trees itself when the origin shifts. Logs and rocks (few,
            // placed by the game's own spawner) keep it.
            if (!picture) PutBack(go);
            if (solid) child.AddComponent<MeshCollider>().convex = true;   // its sharedMesh: the MeshFilter's
            else
            {
                var col = go.AddComponent<CapsuleCollider>();
                col.radius = Mathf.Clamp(Mathf.Min(b.size.x, b.size.z) * 0.06f, 0.2f, 0.5f);
                col.height = b.size.y * 0.5f;
                col.center = new Vector3(0, b.size.y * 0.25f, 0);
            }
            if (picture) Impostors.Add(go);   // its picture, for the far forest (taken even with far pictures off, so the setting can turn on mid-game)
            _cache[key] = go;
            return go;
        }

        static visszarako _gameTree;

        /// The game moves its world objects when the floating origin shifts (up and down too) only if they carry its
        /// visszarako component; without it a tree placed before a long jump is left hundreds of metres in the air or
        /// under the ground. Each template gets one with the settings of the game's own stub tree.
        public static void PutBack(GameObject go)
        {
            if (go.GetComponent<visszarako>() != null) return;
            if (_gameTree == null)
                foreach (var a in Resources.FindObjectsOfTypeAll<GameObject>())
                    if (a != null && a.name == "HalottFa" && !a.scene.IsValid() && a.transform.parent == null) { _gameTree = a.GetComponent<visszarako>(); break; }
            var v = go.AddComponent<visszarako>();
            // the stub tree's settings, field by field (a JSON round trip per far-forest card mesh cost more than the mesh)
            if (_gameTree != null)
            {
                v.dontlookUnderMap = _gameTree.dontlookUnderMap; v.importantUnderMapLook = _gameTree.importantUnderMapLook; v.importantRayPos = _gameTree.importantRayPos;
                v.rb = _gameTree.rb; v.onlyY = _gameTree.onlyY; v.moveWhenParented = _gameTree.moveWhenParented; v.terrain = _gameTree.terrain;
                v.noWarp = _gameTree.noWarp; v.world = _gameTree.world; v.dont = _gameTree.dont;
            }
            v.started = false;
        }

        /// A model as read from its OBJ (no Unity objects: a worker can make it): its vertices one per face corner, x
        /// mirrored, not yet scaled; the faces' triangles per material; and its MTL's textures by material.
        sealed class Parsed
        {
            public Dictionary<string, string> Mtl;
            public List<Vector3> V = new List<Vector3>(), N = new List<Vector3>(); public List<Vector2> T = new List<Vector2>();
            public List<(string mat, List<int> tris)> Subs = new List<(string, List<int>)>();
            public bool HasNormals = true;
        }

        static Parsed Parse(string obj)
        {
            var r = new Parsed { Mtl = ReadMtl(obj) };
            var v = new List<Vector3>(); var vt = new List<Vector2>(); var vn = new List<Vector3>();
            var outV = r.V; var outT = r.T; var outN = r.N; var subs = r.Subs;
            List<int> cur = null;
            foreach (var raw in Art.Lines(obj))
            {
                var line = raw.Trim();
                if (line.Length < 2) continue;
                var f = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                switch (f[0])
                {
                    case "v": v.Add(new Vector3(-P(f[1]), P(f[2]), P(f[3]))); break;
                    case "vt": vt.Add(new Vector2(P(f[1]), f.Length > 2 ? P(f[2]) : 0)); break;
                    case "vn": vn.Add(new Vector3(-P(f[1]), P(f[2]), P(f[3]))); break;
                    case "usemtl":
                        string name = f.Length > 1 ? f[1] : "";
                        var hit = subs.Find(s => s.mat == name);
                        if (hit.tris == null) { hit = (name, new List<int>()); subs.Add(hit); }
                        cur = hit.tris;
                        break;
                    case "f":
                        if (cur == null) { subs.Add(("", new List<int>())); cur = subs[subs.Count - 1].tris; }
                        var poly = new List<int>();
                        for (int i = 1; i < f.Length; i++)
                        {
                            var p = f[i].Split('/');
                            int vi = Index(p[0], v.Count);
                            outV.Add(v[vi]);
                            outT.Add(p.Length > 1 && p[1].Length > 0 ? vt[Index(p[1], vt.Count)] : Vector2.zero);
                            if (p.Length > 2 && p[2].Length > 0) outN.Add(vn[Index(p[2], vn.Count)]); else { outN.Add(Vector3.up); r.HasNormals = false; }
                            poly.Add(outV.Count - 1);
                        }
                        // a fan, turned for Unity's handedness
                        for (int i = 1; i + 1 < poly.Count; i++) { cur.Add(poly[0]); cur.Add(poly[i + 1]); cur.Add(poly[i]); }
                        break;
                }
            }
            return r;
        }

        // ------------------------------------------------------------------ read ahead (2026-12-19)
        // Reading the models was most of a world's start: on the bench 6.8 s of the first world's 14 s until the player
        // could move (unpacking Biomes.art, splitting 39 MB of OBJ text, parsing it), all on the main thread inside the
        // map's start. A worker now does all of that from the plugin's start, while the game is at its main menu; the
        // world's start only makes the Unity objects (meshes, textures, pictures) from what it read. Same parser, same
        // numbers: the templates are the same (checked mesh by mesh, Probe.TemplateHash).
        static System.Threading.Thread _aheadThread;
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Parsed> _ahead = new System.Collections.Concurrent.ConcurrentDictionary<string, Parsed>(StringComparer.Ordinal);
        public static int AheadParsed, AheadUsed, ParsedAtStart; public static double AheadMs, AheadWaitedMs; public static string AheadError = "";

        /// Start reading every model of the art file on a worker (the shipped art file only; the loose development folder
        /// is read at the world's start as before).
        public static void ReadAhead()
        {
            if (_aheadThread != null) return;
            _aheadThread = new System.Threading.Thread(() =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    var names = Art.Names;
                    if (names == null) return;
                    var objs = new List<string>();
                    foreach (var n in names) if (n.EndsWith(".obj", StringComparison.OrdinalIgnoreCase)) objs.Add(n);
                    foreach (var n in objs)
                    {
                        var full = Path.Combine(Root, n);
                        _ahead[Art.Key(full)] = Parse(full);
                        AheadParsed++;
                    }
                }
                catch (Exception e) { AheadError = e.GetType().Name + ": " + e.Message; }
                finally { AheadMs = sw.Elapsed.TotalMilliseconds; }
            }) { IsBackground = true, Name = "Biomes models", Priority = System.Threading.ThreadPriority.BelowNormal };
            _aheadThread.Start();
        }

        /// The model read ahead, waiting for the worker if it is still reading (taken once: a second template of the
        /// same model, at another scale, reads it again).
        static Parsed Ahead(string obj)
        {
            if (_aheadThread == null) { ParsedAtStart++; return null; }
            if (_aheadThread.IsAlive)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                _aheadThread.Join();
                AheadWaitedMs += sw.Elapsed.TotalMilliseconds;
            }
            if (_ahead.TryRemove(Art.Key(obj), out var p)) { AheadUsed++; return p; }
            ParsedAtStart++;
            return null;
        }

        /// After the world's trees are made: what was read ahead and not asked for (another tree source's models) goes.
        public static void DropAhead() { if (_aheadThread != null && !_aheadThread.IsAlive) _ahead.Clear(); }

        /// Tests: a hash of every template made so far (mesh vertices, UVs, normals, triangles per material, the
        /// materials' shader and texture, the collider), sorted by template key: the same with and without reading ahead.
        public static string TemplateHash()
        {
            var keys = new List<string>(_cache.Keys); keys.Sort(StringComparer.Ordinal);
            ulong all = 1469598103934665603UL; int n = 0, verts = 0;
            ulong H(ulong h, float f) { unchecked { var bits = BitConverter.ToUInt32(BitConverter.GetBytes(f), 0); return (h ^ bits) * 1099511628211UL; } }
            ulong Hi(ulong h, int i) { unchecked { return (h ^ (uint)i) * 1099511628211UL; } }
            ulong Hs(ulong h, string str) { if (str == null) return Hi(h, -1); foreach (var c in str) h = Hi(h, c); return h; }
            foreach (var k in keys)
            {
                var go = _cache[k]; if (go == null) continue;
                ulong h = Hs(1469598103934665603UL, k);
                var mf = go.GetComponentInChildren<MeshFilter>(true); var mr = go.GetComponentInChildren<MeshRenderer>(true);
                var m = mf != null ? mf.sharedMesh : null;
                if (m != null)
                {
                    foreach (var x in m.vertices) { h = H(h, x.x); h = H(h, x.y); h = H(h, x.z); }
                    foreach (var x in m.uv) { h = H(h, x.x); h = H(h, x.y); }
                    foreach (var x in m.normals) { h = H(h, x.x); h = H(h, x.y); h = H(h, x.z); }
                    for (int sm = 0; sm < m.subMeshCount; sm++) foreach (var i in m.GetTriangles(sm)) h = Hi(h, i);
                    verts += m.vertexCount;
                    var lp = mf.transform.localPosition; h = H(h, lp.x); h = H(h, lp.y); h = H(h, lp.z);
                }
                if (mr != null) foreach (var mat in mr.sharedMaterials) { h = Hs(h, mat != null && mat.shader != null ? mat.shader.name : "-"); h = Hs(h, mat != null && mat.mainTexture != null ? mat.mainTexture.name : "-"); }
                var cap = go.GetComponent<CapsuleCollider>(); if (cap != null) { h = H(h, cap.radius); h = H(h, cap.height); h = H(h, cap.center.y); }
                if (go.GetComponentInChildren<MeshCollider>(true) != null) h = Hi(h, 77);
                unchecked { all = (all ^ h) * 1099511628211UL; }
                n++;
            }
            return "{\"templates\":" + n + ",\"vertices\":" + verts + ",\"hash\":\"" + all.ToString("x16") + "\",\"ahead\":" + AheadStats + "}";
        }

        public static string AheadStats => "{\"parsedAhead\":" + AheadParsed + ",\"used\":" + AheadUsed + ",\"parsedAtStart\":" + ParsedAtStart +
            ",\"aheadMs\":" + AheadMs.ToString("F0", CultureInfo.InvariantCulture) + ",\"waitedMs\":" + AheadWaitedMs.ToString("F0", CultureInfo.InvariantCulture) +
            ",\"left\":" + _ahead.Count + ",\"error\":\"" + AheadError.Replace("\"", "'") + "\"}";

        static float P(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        static int Index(string s, int count) { int i = int.Parse(s, CultureInfo.InvariantCulture); return i < 0 ? count + i : i - 1; }

        static Dictionary<string, string> ReadMtl(string obj)
        {
            var d = new Dictionary<string, string>();
            string dir = Path.GetDirectoryName(obj), cur = null;
            foreach (var raw in Art.Lines(obj))
            {
                if (!raw.StartsWith("mtllib")) continue;
                var path = Path.Combine(dir, raw.Substring(6).Trim());
                if (!Art.Exists(path)) continue;
                foreach (var l in Art.Lines(path))
                {
                    var line = l.Trim();
                    if (line.StartsWith("newmtl")) cur = line.Substring(6).Trim();
                    else if (line.StartsWith("map_Kd") && cur != null) d[cur] = line.Substring(6).Trim();
                }
            }
            return d;
        }

        /// The texture named in the MTL, else one named like the material (Quaternius' MTLs name none).
        static Texture2D FindTexture(string file, string mat, string[] dirs)
        {
            var names = new List<string>();
            if (!string.IsNullOrEmpty(file)) names.Add(Path.GetFileName(file));
            // Quaternius: material "Bark" is Tree_Bark.jpg, "Birch_Leaves" is Birch_Leaves_Green.png
            foreach (var ext in new[] { ".png", ".jpg" }) { names.Add(mat + ext); names.Add(mat + "_Green" + ext); names.Add("Tree_" + mat + ext); }
            foreach (var d in dirs)
                foreach (var n in names)
                {
                    var p = Path.Combine(d, n);
                    if (!Art.Exists(p)) continue;
                    if (_textures.TryGetValue(p, out var t) && t != null) return t;
                    t = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = n };
                    if (!t.LoadImage(Art.Bytes(p))) continue;
                    t.wrapMode = TextureWrapMode.Repeat;
                    t.filterMode = FilterMode.Trilinear;
                    t.anisoLevel = 4;
                    Mute(t);
                    _textures[p] = t;
                    return t;
                }
            Plugin.Log.LogWarning("pack trees: no texture for material '" + mat + "'" + (string.IsNullOrEmpty(file) ? "" : " (" + file + ")"));
            return null;
        }

        /// Leaves much more saturated than the game's muted look (2026-12-09: Arboles' Rama2 and Trees psx's Branch_05,
        /// Branch, Branch_07 at 0.7; the others 0.3-0.55) glowed neon among the forest: their saturation is brought
        /// down to MaxSaturation, brightness kept. Leaves of a strong yellow or lime (Rama2 and Branch_05 at 52 degrees,
        /// R and Branch_T_01 at 70, where the other green leaves are 75-95) are also turned to the forest's green
        /// (GreenHue); brown leaves (bare and dead
        /// trees, 20-30 degrees, weakly saturated) are left alone. Only cut-out (leaf) textures.
        public static float MaxSaturation = 0.5f;
        public static float GreenHue = 85f / 360f, TurnedSaturation = 0.4f, TurnedValue = 0.85f;
        public static int Muted, Turned;

        static void Mute(Texture2D t)
        {
            if (MaxSaturation >= 1f || !HasTransparency(t)) return;
            var px = t.GetPixels32(0);
            double sat = 0, hx = 0, hz = 0; int n = 0;
            for (int i = 0; i < px.Length; i += 13)
            {
                if (px[i].a < 100) continue;
                Color.RGBToHSV(px[i], out float h, out float s, out _); sat += s; n++;
                hx += s * Math.Cos(2 * Math.PI * h); hz += s * Math.Sin(2 * Math.PI * h);
            }
            if (n == 0 || sat / n <= 0.6) return;
            double hue = Math.Atan2(hz, hx) / (2 * Math.PI); if (hue < 0) hue += 1;
            bool yellow = hue > 40.0 / 360 && hue < 75.0 / 360;
            float shift = yellow ? (float)(GreenHue - hue) : 0f;
            // a turned leaf still read as vivid lime beside the duller greens (2026-12-09, in the game): a little less
            // saturated and darker than the merely muted ones
            float k = (yellow ? TurnedSaturation : MaxSaturation) / (float)(sat / n);
            float dim = yellow ? TurnedValue : 1f;
            for (int i = 0; i < px.Length; i++)
            {
                if (px[i].a == 0) continue;
                Color.RGBToHSV(px[i], out float h, out float s, out float v);
                h += shift; if (h >= 1f) h -= 1f; else if (h < 0f) h += 1f;
                var c = (Color32)Color.HSVToRGB(h, s * k, v * dim);
                c.a = px[i].a; px[i] = c;
            }
            t.SetPixels32(px, 0);
            t.Apply(true, false);
            Muted++; if (yellow) Turned++;
            Plugin.Log.LogInfo($"pack trees: {t.name} muted (saturation {sat / n:0.00} -> {MaxSaturation:0.00})" + (yellow ? $", turned from {hue * 360:0} to {GreenHue * 360:0} degrees" : ""));
        }

        static bool HasTransparency(Texture2D t)
        {
            Color32[] px;
            try { px = t.GetPixels32(0); } catch { return false; }
            for (int i = 0; i < px.Length; i += 7) if (px[i].a < 200) return true;
            return false;
        }

        /// GPU instancing on Biomes' tree, log and rock materials: the copies of one model (one mesh, the same
        /// materials) are drawn together instead of one call each. 2026-12-09 in a leafy forest (desktop, 720p): ~950
        /// tree objects and ~2900 materials drawn; frame rate followed the number of objects, not shadows or triangles.
        public static bool Instancing = true;
        public static readonly List<Material> Made = new List<Material>();

        /// Instancing on or off on every material made so far (a comparison in the game).
        public static int SetInstancing(bool on)
        {
            Instancing = on;
            int n = 0;
            foreach (var m in Made) if (m != null) { m.enableInstancing = on; n++; }
            return n;
        }

        static Material Matte(Texture tex, bool cutout)
        {
            var m = new Material(Shader.Find("Standard")) { color = Color.white, enableInstancing = Instancing };
            Made.Add(m);
            if (tex != null) m.mainTexture = tex;
            m.SetFloat("_Glossiness", 0f);
            m.SetFloat("_GlossyReflections", 0f); m.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
            m.SetFloat("_SpecularHighlights", 0f); m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            if (cutout)
            {
                m.SetFloat("_Mode", 1f);
                m.SetFloat("_Cutoff", 0.45f);
                m.EnableKeyword("_ALPHATEST_ON");
                m.SetOverrideTag("RenderType", "TransparentCutout");
                m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
            }
            return m;
        }

        // ------------------------------------------------------------------ the packs as forest trees

        /// Which trees of a pack stand in for each kind of Biomes tree (picked by eye, 2026-12-07), and its scale.
        public static GameObject[] Catalog(string source, TreeMaker.Kind kind)
        {
            // "elb": everything by Elbolilloduro together (Trees psx, Vegetation, Arboles, the low-poly pack's trees)
            // The bare and snowy broadleaf kinds only come with the Vegetation pack: in the mix only from it, and other
            // packs alone use their green ones (no bare ones)
            bool wintry = kind == TreeMaker.Kind.Bare || kind == TreeMaker.Kind.SnowLeafy || kind == TreeMaker.Kind.SnowBush;
            bool under = TreeMaker.IsUnder(kind);   // the forest floor: logs and rocks (the Vegetation pack has them)
            if (source == "elb")
            {
                var all = new List<GameObject>();
                foreach (var part in wintry || under ? new[] { "veg" } : new[] { "psx", "veg", "arb", "obj1" }) { var p = Catalog(part, kind); if (p != null) all.AddRange(p); }
                return all.ToArray();
            }
            if (under && source != "veg") return new GameObject[0];
            if (wintry && source != "veg")
            {
                if (kind == TreeMaker.Kind.Bare) return new GameObject[0];
                kind = kind == TreeMaker.Kind.SnowBush ? TreeMaker.Kind.Bush : TreeMaker.Kind.Leafy;
            }
            bool pine = kind == TreeMaker.Kind.Pine, snow = kind == TreeMaker.Kind.SnowPine;
            string[] names; string objDir; string[] texDirs; float scale;
            switch (source)
            {
                case "psx":
                    objDir = "psx/obj"; texDirs = new[] { "psx/Trees" }; scale = 1f;
                    names = pine || snow ? new[] { "Tree_3", "Tree_4", "Tree_5" }
                          : kind == TreeMaker.Kind.Bush ? new[] { "Tree_2" }
                          : new[] { "Tree", "Tree_1", "Tree_6", "Tree_7" };
                    break;
                case "veg":
                    // Vegetation: _V summer, _N snow, no suffix bare (winter twigs: Branch, Branch_T, Branch_T2, Branch_T4,
                    // Tree_B); pine bark on Tree_07..09, deciduous on the others; Tree_B small (Tree_B.002/.003 snowy).
                    // The bare ones are the dead trees of the dry land, a bit smaller than the living ones.
                    objDir = "veg/obj"; texDirs = new[] { "veg/Vegetation/Textures" };
                    scale = kind == TreeMaker.Kind.Bare ? 0.5f : kind == TreeMaker.Kind.MossRock || kind == TreeMaker.Kind.SnowRock ? 0.55f
                          : kind == TreeMaker.Kind.Log || kind == TreeMaker.Kind.SnowLog ? 0.9f : 0.65f;
                    names = kind == TreeMaker.Kind.Log ? new[] { "Trunk_V", "Trunk_V.001", "Trunk_01_V", "Trunk_02_V" }
                          : kind == TreeMaker.Kind.SnowLog ? new[] { "Trunk_N", "Trunk_N.001", "Trunk_01_N", "Trunk_02_N" }
                          // the summer (_V, mossy) and snowy (_N) rocks, without the two biggest (8-14 m)
                          : kind == TreeMaker.Kind.MossRock ? new[] { "Rock_V", "Rock_02_V", "Rock_04_V", "Rock_05_V", "Rock_06_V", "Rock_07_V", "Rock_08_V", "Rock_10_V" }
                          : kind == TreeMaker.Kind.SnowRock ? new[] { "Rock_02_N", "Rock_04_N", "Rock_05_N", "Rock_06_N", "Rock_07_N", "Rock_08_N", "Rock_10_N" }
                          : kind == TreeMaker.Kind.Bare ? new[] { "Tree", "Tree_01", "Tree_02", "Tree_03", "Tree_04", "Tree_05", "Tree_06", "Tree_07", "Tree_08", "Tree_09", "Tree_B" }
                          : kind == TreeMaker.Kind.SnowLeafy ? new[] { "Tree_N", "Tree_N_01", "Tree_01_N", "Tree_01_N_01", "Tree_02_N", "Tree_03_N", "Tree_03_N_01",
                                                                     "Tree_04_N", "Tree_04_N_01", "Tree_05_N", "Tree_05_N_01", "Tree_06_N", "Tree_06_N_01" }
                          : kind == TreeMaker.Kind.SnowBush ? new[] { "Tree_B.002", "Tree_B.003" }
                          : pine ? new[] { "Tree_07_V", "Tree_08_V", "Tree_09.001" }
                          : snow ? new[] { "Tree_07_N", "Tree_07_N_01", "Tree_08_N", "Tree_08_N_01", "Tree_09.002", "Tree_09.003" }
                          : kind == TreeMaker.Kind.Bush ? new[] { "Tree_B.001" }
                          : new[] { "Tree_V", "Tree_01_V", "Tree_02_V", "Tree_03_V", "Tree_04_V", "Tree_05_V", "Tree_06_V" };
                    break;
                case "arb":
                    objDir = "arb/obj"; texDirs = new[] { "arb/Arboles", "arb/Arboles/bark_brown_02_2k.blend/textures", "arb/Arboles/rough_wood_2k.blend/textures" }; scale = 1.3f;
                    names = pine || snow || kind == TreeMaker.Kind.Bush ? new string[0]
                          : new[] { "Arbol.001", "Arbol.002", "Arbol.003", "Arbol.004", "Arbol.005", "Arbol.006", "Arbol.007", "Arbol.008", "Arbol.009", "Arbol.010" };
                    break;
                case "obj1":
                    // the 4 trees of "Paquete de modelos low poly estilo psx" (its Arboles.rar); Arbol1 is bare: left out
                    objDir = "obj1/obj"; texDirs = new[] { "obj1/Arboles" }; scale = 0.2f;
                    names = pine || snow || kind == TreeMaker.Kind.Bush ? new string[0] : new[] { "Arbol", "Arbol3", "Arbol4" };
                    break;
                case "crow":
                    objDir = "crow/ultimate_retro_tree_pack/obj"; texDirs = new[] { "crow/ultimate_retro_tree_pack/textures", objDir }; scale = 3f;
                    names = pine || snow ? N(45, 55, 56, 57, 58, 59, 60, 61, 62, 64, 65, 66, 109, 91)
                          : kind == TreeMaker.Kind.Birch || kind == TreeMaker.Kind.LeafyLight ? N(18, 24, 27, 84, 87, 89, 90, 93, 14, 21)
                          : kind == TreeMaker.Kind.Bush ? new string[0]
                          : N(77, 79, 80, 81, 82, 83, 85, 86, 88, 92, 94, 95, 96, 97, 98, 99, 100, 103, 104, 106, 107, 108, 110, 111, 112, 113, 114, 116, 117, 119, 120, 23, 29, 102);
                    break;
                case "quat":
                    objDir = "quat/Textured Stylized Trees - May 2020/OBJ"; texDirs = new[] { "quat/Textured Stylized Trees - May 2020/Textures" }; scale = 1.8f;
                    names = pine || snow ? new[] { "Pine_1", "Pine_2", "Pine_3", "Pine_4", "Pine_5" }
                          : kind == TreeMaker.Kind.Birch || kind == TreeMaker.Kind.LeafyLight ? new[] { "Birch_1", "Birch_2", "Birch_3", "Birch_4", "Birch_5", "Birch_6" }
                          : kind == TreeMaker.Kind.Bush ? new string[0]
                          : new[] { "Tree_1", "Tree_2", "Tree_3", "Tree_4", "Tree_5", "Tree_6", "Tree_7", "Tree_8", "Tree_9", "Tree_10" };
                    break;
                default: return null;
            }
            var dirs = Array.ConvertAll(texDirs, d => Path.Combine(Root, d));
            var list = new List<GameObject>();
            bool solid = under;
            foreach (var n in names) { var t = Load(Path.Combine(Root, objDir, n + ".obj"), dirs, scale, solid, !under); if (t != null) list.Add(t); }
            return list.ToArray();
        }

        static string[] N(params int[] ids) => Array.ConvertAll(ids, i => "tree" + i.ToString("000"));

        // ------------------------------------------------------------------ the comparison rows

        static GameObject _rows;

        /// The three packs in rows beside the player, each starting with the game's own stub tree: Trees psx at
        /// x + 0..., Ultimate Retro PSX at x + 150..., Quaternius at x + 380...; all 40 m north of the player.
        public static string Rows(int on)
        {
            if (_rows != null) UnityEngine.Object.Destroy(_rows);
            if (on == 0) return "cleared";
            _rows = new GameObject("BiomesPackRows");
            var p = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
            var sb = new System.Text.StringBuilder();
            sb.Append(Row(p.x, p.z + 40, "psx", 1f, new[] { "Tree", "Tree_1", "Tree_2", "Tree_3", "Tree_5", "Tree_6", "Tree_7" }, "psx/obj", new[] { "psx/Trees" }));
            var crow = new List<string>();
            for (int i = 1; i <= 120; i += 8) crow.Add("tree" + i.ToString("000"));
            sb.Append(" | ").Append(Row(p.x + 150, p.z + 40, "crow", 3f, crow.ToArray(), "crow/ultimate_retro_tree_pack/obj", new[] { "crow/ultimate_retro_tree_pack/textures", "crow/ultimate_retro_tree_pack/obj" }));
            sb.Append(" | ").Append(Row(p.x + 380, p.z + 40, "quat", 1.3f, new[] { "Tree_1", "Tree_4", "Tree_7", "Birch_1", "Birch_4", "Pine_1", "Pine_3", "Pine_5", "DeadTree_2" },
                "quat/Textured Stylized Trees - May 2020/OBJ", new[] { "quat/Textured Stylized Trees - May 2020/Textures" }));
            return sb.ToString();
        }

        static string Row(double x, double z, string pack, float scale, string[] names, string objDir, string[] texDirs)
        {
            var w = Landscape.World;
            var dirs = Array.ConvertAll(texDirs, d => Path.Combine(Root, d));
            var items = new List<GameObject>();
            foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>())
                if (go != null && go.name == "HalottFa" && !go.scene.IsValid() && go.transform.parent == null) { items.Add(go); break; }
            int loaded = 0;
            foreach (var n in names)
            {
                var t = Load(Path.Combine(Root, objDir, n + ".obj"), dirs, scale);
                if (t != null) { items.Add(t); loaded++; }
            }
            foreach (var a in items)
            {
                double gy = w != null ? w.Height(x, z) : 0;
                var go = UnityEngine.Object.Instantiate(a, mainscript.UnityPosFromGlobal(new Vector3d(x, gy, z)), Quaternion.Euler(0, 180, 0), _rows.transform);
                go.SetActive(true);
                foreach (var rb in go.GetComponentsInChildren<Rigidbody>(true)) rb.isKinematic = true;
                var b = new Bounds(go.transform.position, Vector3.zero);
                foreach (var r in go.GetComponentsInChildren<Renderer>(true)) b.Encapsulate(r.bounds);
                x += Math.Max(5, Math.Min(16, b.size.x)) + 4;
            }
            return pack + " " + loaded + "/" + names.Length;
        }
    }
}
