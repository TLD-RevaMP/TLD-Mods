using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace Roadkill
{
    /// Blood on the road: a stain under every roadkill, and a smear where the body comes to rest after a hard hit (it is
    /// thrown down the road). They stay for good.
    ///
    /// A stain is the game's blood projector pointing down at the ground, drawn only on the ground's own layer (a car or
    /// a player over it stays clean). Only the nearest ones within StainRangeM of the camera are made; the rest are
    /// numbers in a list (global coordinates: the game's floating origin moves the world around them).
    ///
    /// Saved next to the world, as RevaMP and Maintenance keep their own tables: `<save>.roadkill`, written with every
    /// save by the machine whose world it is (single player or the host), moved along with the autosaves, read once per
    /// world. In a session every new stain goes to every player (Net), and a joiner asks the host for the list once its
    /// world is up.
    internal static class Stains
    {
        internal const byte Impact = 0, Smear = 1;
        internal const int MaxKept = 4000, MaxShown = 48;
        private const string Header = "roadkill stains 1";

        internal struct Stain
        {
            public uint Id;
            public Vector3d At;        // global, on the ground
            public byte Yaw;           // the long side's heading, 256ths of a circle
            public byte Size;          // cm, half the long side
            public byte Kind;          // Impact or Smear
            public byte Strength;      // 0..255: how dark (layers)
        }

        internal static readonly List<Stain> All = new List<Stain>();
        private static readonly HashSet<uint> Ids = new HashSet<uint>();
        private static readonly Dictionary<uint, GameObject> Shown = new Dictionary<uint, GameObject>();
        internal static long Added, Merged, FilesRead, FilesWritten;
        private static string _readSave;
        private static int _world;
        private static float _scanAt;
        private static Vector3d _origin;
        private static bool _asked;
        private static float _askAgainAt = -1f;

        private static bool OwnsWorld => !Revamp.InSession || Revamp.IsHost;

        // ------------------------------------------------------------ making them

        /// A fresh roadkill (the deciding machine): the stain under it, and the body watched for a smear.
        internal static void FromHit(Hits.Kill k, float strength, Vector3 travel)
        {
            if (!Plugin.RoadStains.Value) return;
            // the game's splatter fills a part of its picture: a projector this big leaves a stain about half as wide
            float size = (k.Human ? 1.3f : 0.75f) * Mathf.Lerp(0.8f, 1.3f, strength) * (k.Kind == Kind.Rabbit ? Mathf.Lerp(0.8f, 1.2f, k.Size) : 1f) * Plugin.StainSize.Value;
            if (Ground(k.T.Point, k.T.Car.transform.root, k.Body, out var at))
                Net.SendStain(New(at, travel, size, Impact, strength));
            bool pool = k.Kind == Kind.Player && Plugin.CorpsePool.Value;
            if (k.Body != null && ((strength > 0.3f && !Plugin.Reduced) || pool))
                Watching.Add(new Watch { Body = k.Body, Hit = at, Travel = travel, Size = size * 1.4f, Strength = strength, Until = Time.time + 8f, Pool = pool });
        }

        private static Stain New(Vector3 at, Vector3 heading, float size, byte kind, float strength)
        {
            uint id;
            do id = (uint)UnityEngine.Random.Range(1, int.MaxValue) ^ ((uint)UnityEngine.Random.Range(0, 2) << 31); while (id == 0 || Ids.Contains(id));
            heading.y = 0f;
            float yaw = heading.sqrMagnitude > 1e-4f ? Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg : UnityEngine.Random.Range(0f, 360f);
            return new Stain
            {
                Id = id, At = mainscript.GlobalFromUnityPos(at),
                Yaw = (byte)(Mathf.RoundToInt(Mathf.Repeat(yaw, 360f) / 360f * 256f) & 255),
                Size = (byte)Mathf.Clamp(Mathf.RoundToInt(size * 100f), 5, 255), Kind = kind,
                Strength = (byte)Mathf.Clamp(Mathf.RoundToInt(strength * 255f), 0, 255),
            };
        }

        /// The ground under a point: the first solid surface below it that is not the car, the body or a creature.
        private static bool Ground(Vector3 near, Transform car, GameObject body, out Vector3 at)
        {
            at = near;
            var hits = Physics.RaycastAll(near + Vector3.up * 1.5f, Vector3.down, 6f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue; bool found = false;
            foreach (var h in hits)
            {
                if (h.collider == null || h.collider.attachedRigidbody != null && !h.collider.attachedRigidbody.isKinematic) continue;   // things that move: not ground
                if (car != null && h.collider.transform.IsChildOf(car)) continue;
                if (body != null && h.collider.transform.IsChildOf(body.transform)) continue;
                if (h.collider.GetComponentInParent<breakablescript>() != null || h.collider.GetComponentInParent<fpscontroller>() != null) continue;
                if (h.distance < best) { best = h.distance; at = h.point; found = true; }
            }
            return found;
        }

        // the body after a hard hit: thrown down the road, it leaves a smear where it stops
        private struct Watch { public GameObject Body; public Vector3 Hit; public Vector3 Travel; public float Size, Strength, Until, StillSince; public bool Pool; }
        private static readonly List<Watch> Watching = new List<Watch>();

        private static void WatchBodies()
        {
            for (int i = Watching.Count - 1; i >= 0; i--)
            {
                var w = Watching[i];
                if (w.Body == null) { Watching.RemoveAt(i); continue; }
                var limbs = Bodies.Limbs(w.Body);
                Transform trunk = null; float mass = -1f; float speed = 0f;
                foreach (var l in limbs)
                {
                    var rb = l != null ? l.GetComponent<Rigidbody>() : null;
                    if (rb == null) continue;
                    speed = Mathf.Max(speed, rb.velocity.magnitude);
                    if (rb.mass > mass) { mass = rb.mass; trunk = l; }
                }
                if (trunk == null) { Watching.RemoveAt(i); continue; }
                if (speed < 0.6f) { if (w.StillSince <= 0f) w.StillSince = Time.time; }
                else w.StillSince = 0f;
                bool still = w.StillSince > 0f && Time.time - w.StillSince > 0.4f;
                if (!still && Time.time < w.Until) { Watching[i] = w; continue; }
                Watching.RemoveAt(i);
                if (w.Pool)
                {
                    // a corpse's pool, where it lies (round, darker), also when it fell where it was hit
                    if (Ground(trunk.position, null, w.Body, out var pat)) Net.SendStain(New(pat, w.Travel, w.Size * 0.8f, Impact, Mathf.Max(w.Strength, 0.7f)));
                    continue;
                }
                // only a body that went somewhere: a rabbit that dropped where it was hit has its stain already
                if ((trunk.position - w.Hit).sqrMagnitude < 3f * 3f) continue;
                if (Ground(trunk.position, null, w.Body, out var at)) Net.SendStain(New(at, w.Travel, w.Size, Smear, w.Strength));
            }
        }

        /// A stain from anywhere (made here, from another player, from the host's list). Returns false for one it has.
        internal static bool Add(Stain s, bool fresh)
        {
            if (s.Id == 0 || Ids.Contains(s.Id)) return false;
            if (fresh)
            {
                // on top of one we have: that one gets darker instead (a long trip must not pile up stains)
                for (int i = All.Count - 1; i >= 0 && i >= All.Count - 400; i--)
                {
                    var o = All[i];
                    var d = o.At - s.At;
                    if (o.Kind == s.Kind && d.x * d.x + d.z * d.z < 0.35 * 0.35 && Math.Abs(d.y) < 1.0)
                    {
                        o.Strength = (byte)Mathf.Max(o.Strength, s.Strength); o.Size = (byte)Mathf.Max(o.Size, s.Size); All[i] = o;
                        Merged++; Hide(o.Id); _scanAt = 0f;
                        return false;
                    }
                }
            }
            All.Add(s); Ids.Add(s.Id); Added++;
            while (All.Count > MaxKept) { Ids.Remove(All[0].Id); Hide(All[0].Id); All.RemoveAt(0); }
            _scanAt = 0f;   // shown on the next frame
            return true;
        }

        // ------------------------------------------------------------ showing them

        internal static void Tick()
        {
            EnsureWorld();
            if (Watching.Count > 0) WatchBodies();
            if (mainscript.s == null) return;
            var origin = mainscript.s.visszarakva;
            if (origin != _origin) { _origin = origin; foreach (var kv in Shown) Place(kv.Value, Find(kv.Key)); }
            if (Time.time < _scanAt) return;
            _scanAt = Time.time + 1f;
            AskHost();
            var cam = Camera.main != null ? Camera.main.transform : (mainscript.s.player != null ? mainscript.s.player.transform : null);
            if (cam == null || !Plugin.RoadStains.Value) { HideAll(); return; }
            var here = mainscript.GlobalFromUnityPos(cam.position);
            float range = Plugin.StainRangeM.Value;
            var want = new List<(double D, int I)>();
            for (int i = 0; i < All.Count; i++)
            {
                var d = All[i].At - here;
                double dd = d.x * d.x + d.y * d.y + d.z * d.z;
                if (dd < range * range) want.Add((dd, i));
            }
            want.Sort((a, b) => a.D.CompareTo(b.D));
            var keep = new HashSet<uint>();
            for (int k = 0; k < want.Count && k < MaxShown; k++)
            {
                var s = All[want[k].I];
                keep.Add(s.Id);
                if (!Shown.ContainsKey(s.Id)) Show(s);
            }
            var drop = new List<uint>();
            foreach (var id in Shown.Keys) if (!keep.Contains(id)) drop.Add(id);
            foreach (var id in drop) Hide(id);
        }

        private static Stain Find(uint id) { foreach (var s in All) if (s.Id == id) return s; return default; }

        internal static int ShownCount => Shown.Count;

        private static void Show(Stain s)
        {
            if (Splats.Mat == null) return;
            var go = new GameObject("RoadkillStain");
            Place(go, s);
            // only the ground it lies on (its own layer, and the terrain's): a car or a player over it stays clean
            int mask = 1 << 17, layer = 17;
            var at = mainscript.UnityPosFromGlobal(s.At);
            if (Physics.Raycast(at + Vector3.up * 0.5f, Vector3.down, out var h, 3f, ~0, QueryTriggerInteraction.Ignore) && h.collider != null)
            {
                mask |= 1 << h.collider.gameObject.layer;
                var r = h.collider.GetComponent<Renderer>();
                if (r != null) mask |= 1 << r.gameObject.layer;
                layer = r != null ? r.gameObject.layer : h.collider.gameObject.layer;   // drawn by the camera that draws that ground
            }
            float size = s.Size / 100f, strength = s.Strength / 255f;
            float aspect = s.Kind == Smear ? 0.45f : 0.75f;   // long along the heading
            int layers = Mathf.Clamp(Plugin.Layers.Value + 1 + (strength > 0.6f ? 1 : 0), 2, 4);   // asphalt is dark: one more than on a car
            var baked = Shade.For(layers, 0.75f, (1f - 0.5f) / (1.6f - 0.5f));   // all of them in one draw
            var heading = Quaternion.Euler(0f, s.Yaw * (360f / 256f), 0f) * Vector3.forward;
            if (baked != null && Decal.Usable && Decal.Make(go, at, heading, size, size * aspect, mask, layer, baked)) { Shown[s.Id] = go; return; }
            if (baked != null) layers = 1;
            for (int i = 0; i < layers; i++)
            {
                var p = new GameObject("Projector").AddComponent<Projector>();
                p.transform.SetParent(go.transform, false);
                p.material = baked ?? Splats.Mat;
                p.orthographic = true;
                p.orthographicSize = size * (i == 0 ? 1f : 0.75f);
                p.aspectRatio = aspect;   // long along the heading (the projector's up)
                p.nearClipPlane = 0.5f;
                p.farClipPlane = 1.6f;
                p.ignoreLayers = ~mask;
            }
            Shown[s.Id] = go;
        }

        /// 1 m above its spot, looking down, its long side along the heading.
        private static void Place(GameObject go, Stain s)
        {
            if (go == null) return;
            go.transform.position = mainscript.UnityPosFromGlobal(s.At) + Vector3.up * 1f;
            var heading = Quaternion.Euler(0f, s.Yaw * (360f / 256f), 0f) * Vector3.forward;
            go.transform.rotation = Quaternion.LookRotation(Vector3.down, heading);
        }

        private static void Hide(uint id) { if (Shown.TryGetValue(id, out var go)) { if (go != null) UnityEngine.Object.Destroy(go); Shown.Remove(id); } }
        private static void HideAll() { foreach (var go in Shown.Values) if (go != null) UnityEngine.Object.Destroy(go); Shown.Clear(); }

        // ------------------------------------------------------------ the world's list

        private static void EnsureWorld()
        {
            int id = mainscript.s != null ? mainscript.s.GetInstanceID() : 0;
            if (id == _world) return;
            _world = id;
            HideAll(); All.Clear(); Ids.Clear(); Watching.Clear();
            _asked = false; _askAgainAt = -1f; Net.GotList = false;
            if (id == 0 || !OwnsWorld || _readSave == null) return;
            Read(_readSave + ".roadkill");
        }

        /// A joiner: the host's stains, once its world is up (and once more a little later: a list sent while the world
        /// was still loading went with the loading screen).
        private static void AskHost()
        {
            if (!Revamp.InSession || Revamp.IsHost || mainscript.s == null || mainscript.s.player == null) return;
            if (!_asked) { _asked = true; _askAgainAt = Time.time + 20f; Net.AskStains(); }
            else if (_askAgainAt > 0f && Time.time > _askAgainAt) { _askAgainAt = -1f; if (!Net.GotList) Net.AskStains(); }   // the first ask was lost (or the host has none)
        }

        private static void Read(string path)
        {
            if (!File.Exists(path)) return;
            try
            {
                var lines = File.ReadAllLines(path);
                if (lines.Length == 0 || lines[0] != Header) throw new Exception("not a stain table");
                var ci = CultureInfo.InvariantCulture;
                for (int i = 1; i < lines.Length; i++)
                {
                    var p = lines[i].Split(' ');
                    if (p.Length != 8 || !uint.TryParse(p[0], out uint sid) || !double.TryParse(p[1], NumberStyles.Float, ci, out double x) ||
                        !double.TryParse(p[2], NumberStyles.Float, ci, out double y) || !double.TryParse(p[3], NumberStyles.Float, ci, out double z) ||
                        !byte.TryParse(p[4], out byte yaw) || !byte.TryParse(p[5], out byte size) || !byte.TryParse(p[6], out byte kind) ||
                        !byte.TryParse(p[7], out byte strength) || double.IsNaN(x + y + z) || double.IsInfinity(x + y + z)) continue;
                    Add(new Stain { Id = sid, At = new Vector3d(x, y, z), Yaw = yaw, Size = size, Kind = kind, Strength = strength }, false);
                }
                FilesRead++;
                Plugin.Log.LogInfo($"road stains: {All.Count} loaded with {Path.GetFileName(path)}");
            }
            catch (Exception e) { Plugin.Log.LogWarning("road stains: " + Path.GetFileName(path) + " not readable: " + e.Message); }
        }

        private static void Write(string path)
        {
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(Header).Append('\n');
            foreach (var s in All)
                sb.Append(s.Id).Append(' ').Append(s.At.x.ToString("0.###", ci)).Append(' ').Append(s.At.y.ToString("0.###", ci)).Append(' ')
                  .Append(s.At.z.ToString("0.###", ci)).Append(' ').Append(s.Yaw).Append(' ').Append(s.Size).Append(' ').Append(s.Kind).Append(' ')
                  .Append(s.Strength).Append('\n');
            File.WriteAllText(path, sb.ToString());
            FilesWritten++;
        }

        private static string SavePath(string text) => pathscript.SaveDataName(pathscript.UnDuckStringBecauseItIsDuckedByDefault(text));

        // Every scene change goes through ResetStuff (new game, load, main menu, joining): no file yet. The game reading a
        // save: that file.
        [HarmonyPatch(typeof(DataFromMenuScript), nameof(DataFromMenuScript.ResetStuff))]
        private static class WorldReset { private static void Postfix() { _readSave = null; _world = -1; } }

        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.ReadSave))]
        private static class FromReadSave { private static void Postfix(string _name) { _readSave = _name; _world = -1; } }   // already the file's path

        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.Save))]
        private static class WithSave
        {
            private static void Postfix(string _text, bool __runOriginal)
            {
                if (!__runOriginal || !OwnsWorld) return;
                try
                {
                    string path = SavePath(_text);
                    _readSave = path;
                    if (All.Count > 0) Write(path + ".roadkill");
                    else if (File.Exists(path + ".roadkill")) File.Delete(path + ".roadkill");   // another world's, from before
                }
                catch (Exception e) { Plugin.Log.LogWarning("road stains: not saved: " + e.Message); }
            }
        }

        /// The game's autosave rotation (autosave1 → 2 → 3, before writing the new autosave1) moves the save files; their
        /// stain tables move the same way. Only when the autosave really runs, and last, after RevaMP's blockers.
        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.AutoSave))]
        private static class RotateWithAutosaves
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(bool __runOriginal)
            {
                if (!__runOriginal) return;
                try
                {
                    const string x = ".roadkill";
                    string d1 = pathscript.SaveDataName(pathscript.autosaveName1), d2 = pathscript.SaveDataName(pathscript.autosaveName2),
                           d3 = pathscript.SaveDataName(pathscript.autosaveName3);
                    if (!File.Exists(d1)) return;
                    if (File.Exists(d3) && File.Exists(d2)) Del(d3 + x);
                    if (File.Exists(d2)) { Del(d3 + x); Mv(d2 + x, d3 + x); }
                    Del(d2 + x); Mv(d1 + x, d2 + x);
                }
                catch (Exception e) { Plugin.Log.LogWarning("road stains: autosave rotation: " + e.Message); }
            }
            private static void Del(string p) { if (File.Exists(p)) File.Delete(p); }
            private static void Mv(string a, string b) { if (File.Exists(a)) File.Move(a, b); }
        }
    }
}
