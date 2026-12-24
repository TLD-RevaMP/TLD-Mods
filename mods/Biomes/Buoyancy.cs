using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Biomes
{
    /// Things float (milestone 4). Rigidbodies near the player that stand in a Biomes river, lake, creek or pool get
    /// lift from the water they push aside, at the four bottom corners of their bounds (so they tilt and bob), the
    /// water's drag, and a river's current. Cars float at first and fill over about a minute and a half, then sink;
    /// a car's engine under water stalls and will not start again until it is out (Stall). A car's wheels in water
    /// (a ford, a shallow bank) are held back by it, more the faster they go, and throw spray (Wheels). Items float or sink by how dense they are (their mass against a quarter of
    /// their bounds' volume: a car engine of 55 kg sinks, a 9 kg wooden box floats). Frozen water: ice on top (a collider), water under it.
    ///
    /// Only bodies this game simulates: RevaMP keeps another player's objects kinematic here and moves them from that
    /// player's game, where their own buoyancy runs.
    public static class Buoyancy
    {
        public static bool On = true;
        public const float WaterDensity = 1000f, FillSeconds = 90f, CarStartFloat = 0.32f, CarEndFloat = 0.03f, ItemFill = 0.25f, Reach = 450f, FloodDepth = 0.2f;
        public static int Bodies, Afloat, Stalled;

        sealed class Body
        {
            public Rigidbody Rb; public carscript Car; public Vector3[] Corners = new Vector3[4]; public float Height, Volume;
            public float Flooded; public double Level = double.NaN; public float NextLevel; public bool Frozen; public Vector3 Flow;
            public List<Wheel> Wheels; public bool NearWater;
        }

        sealed class Wheel
        {
            public WheelCollider W; public ParticleSystem Spray; public Vector3 Last; public bool HasLast; public float Acc;
        }

        /// Engines whose intake was under water this moment (Time.time): they cannot run (Stall).
        static readonly Dictionary<enginescript, float> _drowned = new Dictionary<enginescript, float>();

        /// The game decides at the top of each frame whether an engine can run from its rpm, and its starter then turns
        /// it up: zeroing the rpm first keeps a drowned engine from catching at any frame rate.
        [HarmonyPatch(typeof(enginescript), "Update")]
        static class Stall
        {
            static void Prefix(enginescript __instance)
            {
                if (_drowned.Count > 0 && _drowned.TryGetValue(__instance, out float t))
                {
                    if (Time.time - t < 0.5f) __instance.rpm = 0;
                    else _drowned.Remove(__instance);
                }
            }
        }

        static readonly Dictionary<Rigidbody, Body> _bodies = new Dictionary<Rigidbody, Body>();
        static float _nextScan;

        /// Every physics step, from the plugin's runner.
        public static void FixedStep()
        {
            var w = Landscape.World;
            if (!On || w == null || !WorldChoice.Active || mainscript.s == null || mainscript.s.player == null)
            {
                if (_bodies.Count > 0) { _bodies.Clear(); foreach (var go in _sprays) if (go != null) UnityEngine.Object.Destroy(go); _sprays.Clear(); }
                return;
            }
            if (Time.time >= _nextScan) { _nextScan = Time.time + 1f; Scan(w); }
            float dt = Time.fixedDeltaTime;
            Afloat = 0;
            foreach (var b in _bodies.Values)
            {
                var rb = b.Rb;
                if (rb == null) continue;
                if (Time.time >= b.NextLevel)
                {
                    b.NextLevel = Time.time + 0.25f;
                    var g = mainscript.GlobalFromUnityPos(rb.worldCenterOfMass);
                    b.Level = w.WaterLevel(g.x, g.z);
                    bool ice = !double.IsNaN(b.Level) && w.Waters.Frozen(g.x, g.z);
                    b.Frozen = ice && g.y > b.Level;   // on the ice; under it is water
                    if (ice && !b.Frozen) b.Level -= WaterSurfaces.IceThick;
                    w.Waters.Flow(g.x, g.z, out double fx, out double fz);
                    b.Flow = new Vector3((float)fx, 0, (float)fz);
                    if (!double.IsNaN(b.Level)) b.Level = mainscript.UnityPosFromGlobal(new Vector3d(g.x, b.Level, g.z)).y;
                    if (b.Wheels != null)
                    {
                        // a car: is there water under it or within a second or two ahead of it (fords are short)
                        var cv = rb.isKinematic ? Vector3.zero : rb.velocity;
                        b.NearWater = !double.IsNaN(b.Level) || !double.IsNaN(w.WaterLevel(g.x + cv.x, g.z + cv.z)) || !double.IsNaN(w.WaterLevel(g.x + 2 * cv.x, g.z + 2 * cv.z));
                    }
                }
                if (b.Wheels != null) Wheels(w, b, dt);
                if (rb.isKinematic) continue;
                if (double.IsNaN(b.Level) || b.Frozen) continue;
                float level = (float)b.Level;
                float sub = 0, deepest = 0;
                float k = b.Car != null ? Mathf.Lerp(CarStartFloat, CarEndFloat, b.Flooded / FillSeconds) : ItemFill;
                for (int i = 0; i < 4; i++)
                {
                    var p = rb.transform.TransformPoint(b.Corners[i]);
                    float f = Mathf.Clamp01((level - p.y) / b.Height);
                    if (f <= 0) continue;
                    deepest = Mathf.Max(deepest, level - p.y);
                    sub += f * 0.25f;
                    float lift = WaterDensity * Physics.gravity.magnitude * b.Volume * 0.25f * f * k;
                    rb.AddForceAtPosition(Vector3.up * lift, p + Vector3.up * (b.Height * f * 0.5f), ForceMode.Force);
                }
                if (sub <= 0) continue;
                Afloat++;
                // the water's drag, and its current
                var v = rb.velocity;
                var rel = v - b.Flow;
                rb.AddForce(-rel * rb.mass * (0.6f + 1.6f * sub) * sub, ForceMode.Force);
                rb.angularVelocity *= Mathf.Exp(-dt * 1.2f * sub);
                if (b.Car != null)
                {
                    // water at the sills (0.2 m up the bounds: the wheels' or the floor pan's bottom; more than a ford): it leaks in. Not a share of
                    // the bounds: a tall collider (a rack, a load) made that never true and the car floated for good
                    if (deepest > FloodDepth) b.Flooded = Mathf.Min(FillSeconds, b.Flooded + dt);
                    var e = b.Car.Engine;
                    if (e != null && e.transform.position.y < level - 0.1f) { if (e.rpm > 0) Stalled++; e.rpm = 0; _drowned[e] = Time.time; }   // a flooded engine stalls
                }
            }
        }

        /// What stands in the water now: where, how far out it reaches (m), its own number (WaterRings).
        public static void InWater(List<(int id, Vector3 at, float reach)> into)
        {
            foreach (var b in _bodies.Values)
            {
                if (b.Rb == null || double.IsNaN(b.Level) || b.Frozen) continue;
                float low = float.MaxValue; for (int i = 0; i < 4; i++) low = Mathf.Min(low, b.Rb.transform.TransformPoint(b.Corners[i]).y);
                if (low > b.Level || low + b.Height < b.Level) continue;   // (over the water, or all of it under)
                var c = b.Rb.worldCenterOfMass; into.Add((b.Rb.GetInstanceID(), new Vector3(c.x, (float)b.Level, c.z), Mathf.Clamp(Mathf.Pow(Mathf.Max(0.001f, b.Volume), 1 / 3f) * 0.45f, 0.1f, 1.4f)));
            }
        }

        static void Scan(Core.World w)
        {
            var me = mainscript.s.player.transform.position;
            var keep = new HashSet<Rigidbody>();
            foreach (var rb in UnityEngine.Object.FindObjectsOfType<Rigidbody>())
            {
                if (rb == null || rb == mainscript.s.player.RB) continue;
                // another player's objects are kinematic here (their owner simulates them): only their wheels' spray
                if (rb.isKinematic && rb.GetComponent<carscript>() == null) continue;
                if ((rb.position - me).sqrMagnitude > Reach * Reach) continue;
                if (rb.GetComponentInParent<fpscontroller>() != null) continue;
                bool known = _bodies.ContainsKey(rb);
                if (!known)
                {
                    var g = mainscript.GlobalFromUnityPos(rb.position);
                    // cars are followed wherever they are (they reach a ford between two scans); other things once in water
                    if (rb.GetComponent<carscript>() == null && double.IsNaN(w.WaterLevel(g.x, g.z))) continue;
                    var b = Measure(rb);
                    if (b == null) continue;
                    _bodies[rb] = b;
                }
                keep.Add(rb);
            }
            var gone = new List<Rigidbody>();
            foreach (var rb in _bodies.Keys) if (rb == null || !keep.Contains(rb)) gone.Add(rb);
            foreach (var rb in gone)
            {
                if (_bodies.TryGetValue(rb, out var ob) && ob.Wheels != null)
                    foreach (var wh in ob.Wheels) if (wh.Spray != null) { _sprays.Remove(wh.Spray.gameObject); UnityEngine.Object.Destroy(wh.Spray.gameObject, 1.5f); }
                _bodies.Remove(rb);
            }
            // bodies that have left the water are dropped by the next scan when their level is dry and they are far
            Bodies = _bodies.Count;
        }

        /// The body's size: its colliders' bounds, as four bottom corners in its own frame, its height and volume.
        static Body Measure(Rigidbody rb)
        {
            var cols = rb.GetComponentsInChildren<Collider>();
            bool any = false; Bounds bb = default;
            foreach (var c in cols)
            {
                if (c == null || c.isTrigger || !c.enabled) continue;
                if (!any) { bb = c.bounds; any = true; } else bb.Encapsulate(c.bounds);
            }
            if (!any || bb.size.y < 0.02f) return null;
            var b = new Body { Rb = rb, Car = rb.GetComponent<carscript>(), Height = bb.size.y, Volume = bb.size.x * bb.size.y * bb.size.z };
            if (b.Car != null)
            {
                b.Wheels = new List<Wheel>();
                foreach (var t in rb.GetComponentsInChildren<talajnezo>())
                    if (t != null && t.W != null) b.Wheels.Add(new Wheel { W = t.W, Spray = MakeSpray(t, b.Car) });
            }
            float y = bb.min.y;
            b.Corners[0] = rb.transform.InverseTransformPoint(new Vector3(bb.min.x, y, bb.min.z));
            b.Corners[1] = rb.transform.InverseTransformPoint(new Vector3(bb.max.x, y, bb.min.z));
            b.Corners[2] = rb.transform.InverseTransformPoint(new Vector3(bb.min.x, y, bb.max.z));
            b.Corners[3] = rb.transform.InverseTransformPoint(new Vector3(bb.max.x, y, bb.max.z));
            return b;
        }

        public const float TyreWidth = 0.22f, WheelDrag = 0.5f;
        public static int Spraying;

        /// A car's wheels in water: each wet tyre pushes water aside (drag ~ its wet front area x speed squared, at the
        /// tyre, so the nose dips into a ford taken fast) and throws spray. The drag only on cars this game simulates.
        static void Wheels(Core.World w, Body b, float dt)
        {
            if (!b.NearWater || b.Frozen) { foreach (var wh in b.Wheels) wh.HasLast = false; return; }
            var rb = b.Rb;
            foreach (var wh in b.Wheels)
            {
                if (wh.W == null || !wh.W.gameObject.activeInHierarchy) continue;
                wh.W.GetWorldPose(out Vector3 centre, out _);
                var bottom = centre - rb.transform.up * wh.W.radius;
                var vel = wh.HasLast ? (bottom - wh.Last) / dt : Vector3.zero;
                wh.Last = bottom; wh.HasLast = true;
                var g = mainscript.GlobalFromUnityPos(bottom);
                double lv = w.WaterLevel(g.x, g.z);
                if (double.IsNaN(lv)) continue;
                float depth = Mathf.Clamp((float)(mainscript.UnityPosFromGlobal(new Vector3d(g.x, lv, g.z)).y - bottom.y), 0, wh.W.radius * 2);
                if (depth <= 0.01f) continue;
                var flat = new Vector3(vel.x, 0, vel.z); float speed = flat.magnitude;
                if (!rb.isKinematic && speed > 0.3f)
                {
                    float f = 0.5f * WaterDensity * TyreWidth * depth * speed * speed * WheelDrag;
                    f = Mathf.Min(f, rb.mass * 2.5f);   // a wheel's share, kept from throwing the car
                    rb.AddForceAtPosition(-flat / speed * f, bottom + Vector3.up * depth * 0.5f, ForceMode.Force);
                }
                if (wh.Spray == null || speed < 1.5f) continue;
                wh.Acc += Mathf.Min(speed - 1.5f, 15f) * Mathf.Clamp01(depth / 0.2f) * 14f * dt;
                int n = (int)wh.Acc; wh.Acc -= n;
                if (n > 0) Spraying++;
                for (int i = 0; i < n; i++)
                {
                    var side = rb.transform.right * UnityEngine.Random.Range(-1.6f, 1.6f);
                    var ep = new ParticleSystem.EmitParams
                    {
                        position = bottom + Vector3.up * depth + UnityEngine.Random.insideUnitSphere * 0.15f,
                        velocity = Vector3.up * UnityEngine.Random.Range(1.5f, 2f + speed * 0.25f) + side + flat * UnityEngine.Random.Range(0.15f, 0.5f),
                        startSize = UnityEngine.Random.Range(0.25f, 0.6f),
                        startLifetime = UnityEngine.Random.Range(0.5f, 0.9f),
                        applyShapeToPosition = false
                    };
                    wh.Spray.Emit(ep, 1);
                }
            }
        }

        static Material _sprayMat;
        /// A spray emitter for one wheel, drawn with the car's coolant-steam material (white puffs; the wheel's dust
        /// material drew it as a faint dither, 2026-12-13), the dust's if a car has no steam, in the colour of water.
        static ParticleSystem MakeSpray(talajnezo t, carscript car)
        {
            if (_sprayMat == null)
            {
                _sprayMat = PickSprayMaterial();
                if (_sprayMat == null)
                {
                    var dust = t.ps != null ? t.ps.GetComponent<ParticleSystemRenderer>() : null;
                    if (dust == null || dust.sharedMaterial == null) return null;
                    _sprayMat = dust.sharedMaterial;
                }
                Plugin.Log.LogInfo("spray: material " + _sprayMat.name + " (" + (_sprayMat.shader != null ? _sprayMat.shader.name : "?") + ")");
            }
            var go = new GameObject("Biomes spray");
            UnityEngine.Object.DontDestroyOnLoad(go);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var m = ps.main;
            // looping with no emission of its own (only the bursts below): a non-looping system stops playing after its
            // duration, and a stopped one no longer moves or draws what it is given
            m.loop = true; m.playOnAwake = false; m.maxParticles = 400; m.simulationSpace = ParticleSystemSimulationSpace.World;
            m.gravityModifier = 1.2f; m.startColor = new Color(0.82f, 0.88f, 0.92f, 0.55f);
            var em = ps.emission; em.enabled = false;
            var sh = ps.shape; sh.enabled = false;
            var col = ps.colorOverLifetime; col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                         new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(0.7f, 0.5f), new GradientAlphaKey(0, 1) });
            col.color = grad;
            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = _sprayMat; rend.renderMode = ParticleSystemRenderMode.Billboard;
            ps.Play();
            _sprays.Add(go);
            return ps;
        }
        static readonly List<GameObject> _sprays = new List<GameObject>();

        /// Of the particle materials the game has loaded, the likeliest to look like spray (by name: water spray (the
        /// game's own, alpha blended: reads on light water), splash, water,
        /// steam, snow, smoke, in that order); null if none. Every candidate is logged once.
        static Material PickSprayMaterial()
        {
            string[] want = { "waterspray", "splash", "water", "steam", "snow", "smoke" };
            Material best = null; int bestRank = int.MaxValue;
            var seen = new List<string>();
            foreach (var r in Resources.FindObjectsOfTypeAll<ParticleSystemRenderer>())
            {
                var m = r != null ? r.sharedMaterial : null;
                if (m == null) continue;
                string name = m.name.ToLowerInvariant(), entry = m.name + " [" + (m.shader != null ? m.shader.name : "?") + "] on " + r.gameObject.name;
                if (!seen.Contains(entry) && seen.Count < 60) seen.Add(entry);
                for (int k = 0; k < want.Length; k++)
                    if (k < bestRank && (name.Contains(want[k]) || r.gameObject.name.ToLowerInvariant().Contains(want[k]))) { best = m; bestRank = k; }
            }
            Plugin.Log.LogInfo("spray: particle materials loaded: " + string.Join("; ", seen));
            return best;
        }

        public static string Stats => "{\"bodies\":" + Bodies + ",\"afloat\":" + Afloat + ",\"stalled\":" + Stalled + ",\"spraying\":" + Spraying + ",\"drowned\":" + _drowned.Count + "}";
    }
}
