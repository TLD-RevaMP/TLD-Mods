using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Roadkill
{
    /// Blood on the body of what was run over: a rabbit, a mansion worker, or a player's corpse (the one RevaMP keeps after
    /// the respawn). The game's blood projector on the limb nearest the hit, aimed at the side the car hit, drawn only
    /// on the body's layers; the trunk from that side and the other; and the body darkened toward blood red (a colour
    /// tint on its renderers, never their materials). Where the ground shares the body's layer the marks reach it too:
    /// the body lies in a pool of blood. A player's corpse (the game's player shader takes no projector) shows the tint
    /// and the pool.
    ///
    /// Saved as the body's object data (the body is an item the game saves), so a save, a reload and a player who joins
    /// later see it; the machine that runs the body writes it.
    /// Format 2: version byte, tint byte (0..255), count byte, then per mark 17 bytes: limb byte, position (3 floats,
    /// limb space), direction (3 sbytes ×127), size (cm), roll.
    internal static class Bodies
    {
        internal const byte Format = 2;
        internal const float Standoff = 0.25f, Depth = 0.55f;
        private static readonly Color Blood = new Color(0.42f, 0.04f, 0.035f, 1f);

        internal struct Mark { public byte Limb; public Vector3 Pos; public Vector3 Dir; public float Size; public byte Roll; }

        internal sealed class State { public float Tint; public bool Dressed; public readonly List<Mark> Marks = new List<Mark>(); public readonly List<GameObject> Made = new List<GameObject>(); }

        internal static readonly Dictionary<GameObject, State> ByBody = new Dictionary<GameObject, State>();
        internal static long Bled, Restored;
        private static MaterialPropertyBlock _mpb;
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        internal static bool IsBody(GameObject go) => go != null && ByBody.ContainsKey(go);

        /// The limbs a mark can hang on, in an order that is the same on every machine (the prefab's): the ragdoll's own
        /// list where there is one, else the body's rigidbodies (a player's corpse).
        internal static Transform[] Limbs(GameObject body)
        {
            ragdollactivatescript rd = null;
            var ai = body.GetComponentInChildren<aiscript>(true);
            if (ai != null) rd = ai.ragdoll;
            if (rd == null) { var w = body.GetComponentInChildren<newAiScript>(true); if (w != null) rd = w.ragdol; }
            if (rd == null) rd = body.GetComponentInChildren<ragdollactivatescript>(true);
            var list = new List<Transform>();
            if (rd != null && rd.RBs != null && rd.RBs.Length > 0) { foreach (var rb in rd.RBs) list.Add(rb != null ? rb.transform : null); }
            else foreach (var rb in body.GetComponentsInChildren<Rigidbody>(true)) list.Add(rb.transform);
            return list.ToArray();
        }

        /// A fresh roadkill's blood on its body. Returns the marks made.
        internal static int Bleed(Hits.Kill k, float strength)
        {
            var body = k.Body;
            if (!Plugin.BodyBlood.Value || body == null || Splats.Mat == null) return 0;
            if (!Revamp.Simulated(body)) return 0;   // its owner bleeds it; the others get it with its data
            var limbs = Limbs(body);
            if (limbs.Length == 0) return 0;
            // the limb nearest the hit, and the heaviest one (the trunk) for a hard hit
            int near = -1, main = -1; float nearD = float.MaxValue, mass = -1f;
            for (int i = 0; i < limbs.Length && i < 255; i++)
            {
                if (limbs[i] == null) continue;
                float d = (limbs[i].position - k.T.Point).sqrMagnitude;
                if (d < nearD) { nearD = d; near = i; }
                var rb = limbs[i].GetComponent<Rigidbody>();
                if (rb != null && rb.mass > mass) { mass = rb.mass; main = i; }
            }
            if (near < 0) return 0;
            var st = new State { Tint = Mathf.Lerp(0.25f, 0.6f, strength) * (Plugin.Reduced ? 0.6f : 1f) * Plugin.BodyTint.Value / 0.5f };
            float size = (k.Human ? 0.28f : 0.13f) * Mathf.Lerp(0.8f, 1.2f, k.Kind == Kind.Rabbit ? k.Size : 1f) * Mathf.Lerp(0.8f, 1.25f, strength);
            // where it was hit, and the trunk from that side and the other (a body thrown and turned over still shows it)
            st.Marks.Add(MarkOn(limbs[near], (byte)near, k.T.Into, size));
            if (main >= 0)
            {
                if (main != near) st.Marks.Add(MarkOn(limbs[main], (byte)main, k.T.Into, size * 1.1f));
                if (!Plugin.Reduced) st.Marks.Add(MarkOn(limbs[main], (byte)main, -k.T.Into, size * 0.9f));
            }
            Apply(body, st);
            Bled++;
            Data.MarkDirty(body);
            return st.Marks.Count;
        }

        /// A mark on a limb, seen from the side the car came from (into: the way the body went into the car).
        private static Mark MarkOn(Transform limb, byte index, Vector3 into, float size)
        {
            var dir = -into.normalized;   // from outside, on the side that met the car
            return new Mark
            {
                Limb = index,
                Pos = limb.InverseTransformPoint(limb.position - dir * Standoff),
                Dir = limb.InverseTransformDirection(dir).normalized,
                Size = size,
                Roll = (byte)Random.Range(0, 256),
            };
        }

        private static void Apply(GameObject body, State st)
        {
            Clear(body);
            ByBody[body] = st;
            st.Dressed = body.GetComponentInChildren<playermodeloutfitscript>(true) != null;
            if (st.Dressed) st.Tint = Mathf.Min(st.Tint, Plugin.CorpseTint.Value);   // the whole outfit takes it: not as far
            var limbs = Limbs(body);
            // only the body's own layers: the road and the car under it stay clean
            int mask = 0;
            foreach (var r in body.GetComponentsInChildren<Renderer>(true)) mask |= 1 << r.gameObject.layer;
            foreach (var l in limbs) if (l != null) mask |= 1 << l.gameObject.layer;
            int layers = Mathf.Clamp(Plugin.Layers.Value + 1, 1, 4);   // fur and clothes: one more than on a car
            foreach (var m in st.Marks)
            {
                if (m.Limb >= limbs.Length || limbs[m.Limb] == null) continue;
                var limb = limbs[m.Limb];
                var go = new GameObject("RoadkillBodyBlood");
                go.transform.SetParent(limb, false);
                go.transform.localPosition = m.Pos;
                var dirW = limb.TransformDirection(m.Dir);
                go.transform.rotation = Quaternion.LookRotation(dirW, Mathf.Abs(Vector3.Dot(dirW, Vector3.up)) > 0.9f ? Vector3.forward : Vector3.up) *
                                        Quaternion.Euler(0f, 0f, m.Roll * (360f / 256f));
                var baked = Shade.For(layers, 0.8f, (Standoff - 0.02f) / (Standoff + Depth - 0.02f));
                int draws = baked != null ? 1 : layers;
                for (int i = 0; i < draws; i++)
                {
                    var p = new GameObject("Projector").AddComponent<Projector>();
                    p.transform.SetParent(go.transform, false);
                    p.material = baked ?? Splats.Mat;
                    p.orthographic = true;
                    p.orthographicSize = m.Size * (i == 0 ? 1f : 0.8f);
                    p.aspectRatio = 1f;
                    p.nearClipPlane = 0.02f;
                    p.farClipPlane = Standoff + Depth;
                    p.ignoreLayers = ~mask;
                }
                st.Made.Add(go);
            }
            Tint(body, st.Tint);
        }

        /// The body's renderers darkened toward blood (a property block on each: the shared materials stay as they are).
        private static void Tint(GameObject body, float amount)
        {
            if (amount <= 0.001f) return;
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            var mul = Color.Lerp(Color.white, Blood, Mathf.Clamp01(amount));
            foreach (var r in body.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || r is ParticleSystemRenderer || r.GetComponent<Projector>() != null) continue;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null || !mats[i].HasProperty(ColorId)) continue;
                    r.GetPropertyBlock(_mpb, i);
                    _mpb.SetColor(ColorId, mats[i].GetColor(ColorId) * mul);
                    r.SetPropertyBlock(_mpb, i);
                }
            }
        }

        private static void Untint(GameObject body)
        {
            foreach (var r in body.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) r.SetPropertyBlock(null, i);
            }
        }

        private static float _pruneAt;
        private static readonly List<GameObject> _gone = new List<GameObject>();
        /// Bodies unloaded or destroyed: forgotten (their data stays with the item and comes back with it). A player's
        /// corpse is tinted again every 2 s: the game's player shader takes no projector, so the tint is its blood, and
        /// RevaMP may dress it after we did (a world loading) - the tint goes over whatever colours it wears now.
        internal static void Tick()
        {
            if (Time.time < _pruneAt) return;
            _pruneAt = Time.time + 2f;
            _gone.Clear();
            foreach (var kv in ByBody)
            {
                if (kv.Key == null) { _gone.Add(kv.Key); continue; }
                if (kv.Value.Dressed) Tint(kv.Key, kv.Value.Tint);
            }
            foreach (var k in _gone) ByBody.Remove(k);
        }

        internal static void Clear(GameObject body)
        {
            if (!ByBody.TryGetValue(body, out var st)) return;
            foreach (var go in st.Made) if (go != null) Object.Destroy(go);
            ByBody.Remove(body);
            Untint(body);
        }

        internal static byte[] Encode(GameObject body)
        {
            if (!ByBody.TryGetValue(body, out var st) || st.Marks.Count == 0) return null;
            var ms = new MemoryStream(3 + 17 * st.Marks.Count);
            var w = new BinaryWriter(ms);
            w.Write(Format); w.Write((byte)Mathf.Clamp(Mathf.RoundToInt(st.Tint * 255f), 0, 255)); w.Write((byte)st.Marks.Count);
            foreach (var m in st.Marks)
            {
                w.Write(m.Limb);
                w.Write(m.Pos.x); w.Write(m.Pos.y); w.Write(m.Pos.z);
                w.Write((sbyte)Mathf.RoundToInt(Mathf.Clamp(m.Dir.x, -1f, 1f) * 127f));
                w.Write((sbyte)Mathf.RoundToInt(Mathf.Clamp(m.Dir.y, -1f, 1f) * 127f));
                w.Write((sbyte)Mathf.RoundToInt(Mathf.Clamp(m.Dir.z, -1f, 1f) * 127f));
                w.Write((byte)Mathf.Clamp(Mathf.RoundToInt(m.Size * 100f), 1, 255));
                w.Write(m.Roll);
            }
            return ms.ToArray();
        }

        /// The body's data arrived (a world loading, a copy, the owner's change): its blood is made from it.
        internal static void Received(GameObject body, byte[] data)
        {
            if (body == null || data == null || data.Length < 3 || data[0] != Format) return;
            var st = new State { Tint = data[1] / 255f };
            int n = data[2];
            if (data.Length < 3 + 17 * n) return;
            var r = new BinaryReader(new MemoryStream(data, 3, data.Length - 3));
            for (int i = 0; i < n; i++)
            {
                var m = new Mark { Limb = r.ReadByte() };
                m.Pos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                m.Dir = new Vector3(r.ReadSByte(), r.ReadSByte(), r.ReadSByte()) / 127f;
                m.Size = r.ReadByte() / 100f; m.Roll = r.ReadByte();
                if (float.IsNaN(m.Pos.x) || m.Pos.sqrMagnitude > 4f || m.Dir.sqrMagnitude < 0.25f) continue;
                m.Dir.Normalize();
                st.Marks.Add(m);
            }
            Restored++;
            Apply(body, st);
        }
    }
}
