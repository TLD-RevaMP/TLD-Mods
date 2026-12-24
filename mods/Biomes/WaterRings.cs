using System.Collections.Generic;
using UnityEngine;

namespace Biomes
{
    /// Rings on the water round whatever moves in it: cars, things thrown in, swimmers. Only a look (the shader Biomes/River
    /// draws them), worked out on each machine for itself. A ring starts where the thing stands, runs outwards and fades;
    /// faster things start them more often, so a moving car leaves a wake of them.
    static class WaterRings
    {
        const int Most = 16; const float Speed = 1.3f, Life = 4.5f, Reach = 130f;
        struct Ring { public Vector3d At; public float Born, From, Strength; }
        sealed class Source { public Vector3d Last; public float Seen, Next; }
        static readonly List<Ring> _rings = new List<Ring>();
        static readonly Dictionary<int, Source> _sources = new Dictionary<int, Source>();
        static readonly List<(int id, Vector3 at, float reach)> _now = new List<(int, Vector3, float)>();
        static readonly List<int> _gone = new List<int>();
        static readonly Vector4[] _send = new Vector4[Most];
        static readonly int Rings = Shader.PropertyToID("_BiomesRings"), Count = Shader.PropertyToID("_BiomesRingCount");
        static float _nextLook; static int _sent = -1;
        public static int Now => _rings.Count;

        public static void Tick()
        {
            if (Shaders.River == null) return;
            var me = mainscript.s != null ? mainscript.s.player : null;
            bool on = me != null && WorldChoice.Active && Landscape.World != null;
            if (!on) { _rings.Clear(); _sources.Clear(); }
            else if (Time.time >= _nextLook) { _nextLook = Time.time + 0.1f; Look(me); }
            for (int i = _rings.Count - 1; i >= 0; i--) if (Time.time - _rings[i].Born > Life || Time.time < _rings[i].Born) _rings.RemoveAt(i);
            if (_rings.Count == 0 && _sent == 0) return;
            for (int i = 0; i < _rings.Count; i++)
            {
                var r = _rings[i]; float t = Time.time - r.Born; var p = mainscript.UnityPosFromGlobal(r.At);
                _send[i] = new Vector4(p.x, p.z, r.From + Speed * t, r.Strength * Mathf.Clamp01(t * 5) * (1 - t / Life) / (1 + 0.35f * t));
            }
            Shader.SetGlobalVectorArray(Rings, _send); Shader.SetGlobalFloat(Count, _sent = _rings.Count);
        }

        static void Look(fpscontroller me)
        {
            _now.Clear(); Buoyancy.InWater(_now);
            if ((Swimming.InWater || Swimming.Wading) && !Swimming.Under) _now.Add((0, me.transform.position, 0.25f));
            foreach (var (id, at, reach) in _now)
            {
                if ((at - me.transform.position).sqrMagnitude > Reach * Reach) continue;
                var g = mainscript.GlobalFromUnityPos(at);
                if (!_sources.TryGetValue(id, out var s)) { _sources[id] = s = new Source { Last = g, Seen = Time.time, Next = Time.time + 0.4f }; Add(g, reach, 1.2f); continue; }   // (in it goes: a splash)
                float dt = Mathf.Max(0.02f, Time.time - s.Seen), v = (float)System.Math.Sqrt((g.x - s.Last.x) * (g.x - s.Last.x) + (g.z - s.Last.z) * (g.z - s.Last.z)) / dt;
                s.Last = g; s.Seen = Time.time;
                if (Time.time < s.Next) continue;
                float fast = Mathf.Clamp01(v / 4f); s.Next = Time.time + Mathf.Lerp(1.5f, 0.35f, fast);
                Add(g, reach, Mathf.Lerp(0.4f, 1.1f, fast));
            }
            _gone.Clear(); foreach (var kv in _sources) if (Time.time - kv.Value.Seen > 2f) _gone.Add(kv.Key);
            foreach (int id in _gone) _sources.Remove(id);
        }

        static void Add(Vector3d at, float from, float strength)
        {
            if (_rings.Count >= Most) _rings.RemoveAt(0);   // (the oldest: the faintest)
            _rings.Add(new Ring { At = at, Born = Time.time, From = from, Strength = strength });
        }
    }
}
