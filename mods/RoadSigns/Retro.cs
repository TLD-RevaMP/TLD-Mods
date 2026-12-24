using System.Collections.Generic;
using UnityEngine;

namespace RoadSigns
{
    /// Retroreflective plates (asked for 2026-12-20: "reflective like real road signs ... if you can get that effect down it
    /// will be beautiful"): real sign sheeting sends a headlight's light back towards the headlight, so to the driver
    /// behind it a plate lights up at night while it stays plain painted sheeting by day. The game's own Standard shader
    /// does that here through each plate's emission, worked out every frame from the car headlights in the world:
    ///  - by day a little of the picture's own light (DayGlow, fading with the game's daylight: no glow at night);
    ///  - plus, per headlight (a spot light of a car's headlightscript, on): how much the plate is inside its beam, how
    ///    squarely the plate faces it, how close the viewer's eye is to the light's own direction from the plate (sheeting
    ///    returns light in a narrow cone: a few degrees), and its distance;
    /// the picture's white parts light up, its ink stays dark, so it reads.
    public static class Retro
    {
        /// The day glow (by full daylight), the retroreflection's gain, the return cone's half angle (degrees), the
        /// distance (m) at which a headlight's return halves, and how far from the viewer plates are worked out.
        public static float DayGlow = 0.27f, Gain = 1.5f, Max = 0.8f, ConeDeg = 3.5f, HalfM = 45f, RangeM = 300f;
        static readonly List<Light> _lights = new List<Light>();
        static float _lightsAt;
        static MaterialPropertyBlock _mpb;
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
        public static float LastDay, LastMax;

        /// Every frame: the plates as the player's eye sees them.
        public static void Tick()
        {
            if (mainscript.s == null || mainscript.s.player == null) return;
            var cam = mainscript.s.player.Cam;
            Apply(cam != null ? cam.transform.position : mainscript.s.player.transform.position);
        }

        /// The plates as an eye at `eye` sees them (the probe's pictures use their camera's).
        public static void Apply(Vector3 eye)
        {
            if (Time.realtimeSinceStartup >= _lightsAt) Lights();
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            float day = Daylight();
            LastDay = day; LastMax = 0;
            foreach (var s in Signs.All.Values) if (s.Plate != null) Light(s.Plate, eye, day);
            foreach (var s in CornerSigns.Up) if (s.Plate != null) Light(s.Plate, eye, day);
        }

        static void Light(Renderer plate, Vector3 eye, float day)
        {
            {
                var p = plate.transform.position;
                float e = DayGlow * day;
                if ((p - eye).sqrMagnitude < RangeM * RangeM)
                {
                    var n = plate.transform.forward;   // the plate's faces: +z and -z
                    var toEye = (eye - p).normalized;
                    foreach (var L in _lights)
                    {
                        if (L == null || !L.isActiveAndEnabled || L.intensity <= 0f) continue;
                        var lp = L.transform.position;
                        var toPlate = p - lp;
                        float dist = toPlate.magnitude;
                        if (dist < 0.5f || dist > L.range * 2f + 50f) continue;
                        var dir = toPlate / dist;
                        // inside the beam
                        float off = Vector3.Angle(L.transform.forward, dir), half = L.spotAngle * 0.5f;
                        float beam = off >= half ? 0f : 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(half * 0.6f, half, off));
                        if (beam <= 0f) continue;
                        // facing the light (either face), and the eye near the light's own line from the plate
                        float facing = Mathf.Abs(Vector3.Dot(n, dir));
                        float obs = 1f - Mathf.Clamp01(Vector3.Angle(-dir, toEye) / ConeDeg);
                        float fall = 1f / (1f + (dist / HalfM) * (dist / HalfM));
                        e += Gain * L.intensity * beam * facing * obs * obs * fall;
                    }
                }
                e = Mathf.Min(e, Max);   // old sheeting: it lights up, it doesn't glare
                if (e > LastMax) LastMax = e;
                plate.GetPropertyBlock(_mpb);
                _mpb.SetColor(EmissionId, new Color(e, e, e));
                plate.SetPropertyBlock(_mpb);
            }
        }

        /// The game's daylight, 0 (night) to 1 (day): its ambient between its night and day values.
        public static float Daylight()
        {
            var n = napszakvaltakozas.s;
            if (n == null || n.dayAmbient <= n.nightAmbient) return 1f;
            return Mathf.Clamp01(Mathf.InverseLerp(n.nightAmbient, n.dayAmbient, n.ambient));
        }

        /// The car headlights in the world (every second: cars come and go).
        static void Lights()
        {
            _lightsAt = Time.realtimeSinceStartup + 1f;
            _lights.Clear();
            foreach (var h in Object.FindObjectsOfType<headlightscript>())
            {
                if (h.states == null) continue;
                foreach (var st in h.states)
                    if (st?.lights != null)
                        foreach (var lc in st.lights)
                            if (lc?.L != null)
                                foreach (var L in lc.L)
                                    if (L != null && L.type == LightType.Spot && !_lights.Contains(L)) _lights.Add(L);
            }
        }

        public static int LightCount => _lights.Count;
    }
}
