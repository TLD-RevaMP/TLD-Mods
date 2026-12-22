using System;
using UnityEngine;

namespace Biomes
{
    /// Swamp mist. The game's own weather already follows Biomes' land (Landscape gives it the game's three biome
    /// numbers: desert-like biomes get its sandstorms and desert sky, snowy ones its snowfall and winter sky); a swamp
    /// is "green" to it, so it gets nothing of its own. In a swamp the view thickens into a pale mist, most at dawn and
    /// at night, thinner at midday, fading in and out at the swamp's edge.
    ///
    /// The game works its fog out in its day cycle's physics step (napszakvaltakozas) and switches fog on or off just
    /// before each render (camscript: off with distant terrain). The mist is set after both, in Camera.onPreRender,
    /// towards its own density (never a multiple of the game's, which a fast frame would compound); the game's own
    /// value is remembered, so the mist lifts back to exactly it. Each player's own view.
    public static class Mist
    {
        public static bool On = true;
        /// Exponential fog density at full mist (mist of 1): ~300 m visibility by day, less at dawn and night.
        public static float DayDensity = 0.010f, DawnDensity = 0.022f, NightDensity = 0.016f;

        /// How much mist now (0..1): the swamp's weight where the player is, smoothed.
        public static float Amount;
        static float _target, _nextSample;
        static bool _hooked, _set;
        static float _gameDensity, _written = -1;
        static Color _gameColour, _writtenColour;
        static bool _gameFog; static FogMode _gameMode;

        /// Every frame, from the plugin's runner.
        public static void Tick()
        {
            var w = Landscape.World;
            if (!On || w == null || !WorldChoice.Active || mainscript.s == null || mainscript.s.player == null) { _target = 0; Amount = Mathf.MoveTowards(Amount, 0, Time.deltaTime); return; }
            Hook();
            if (Time.time >= _nextSample)
            {
                _nextSample = Time.time + 0.5f;
                var g = mainscript.GlobalFromUnityPos(mainscript.s.player.transform.position);
                var bw = w.Regions.Weights(g.x, g.z);
                double sw = 0;
                for (int i = 0; i < bw.Count; i++) if (bw.Get(i) == Core.Biome.Swamp) sw += bw.Weight(i);
                _target = Mathf.Clamp01((float)sw);
            }
            Amount = Mathf.MoveTowards(Amount, _target, Time.deltaTime / 8f);   // walks in and out over seconds
        }

        static void Hook()
        {
            if (_hooked) return;
            _hooked = true;
            Camera.onPreRender += c =>
            {
                try { Apply(c); } catch (Exception e) { Plugin.Once("mist", e); }
            };
        }

        static void Apply(Camera c)
        {
            if (c == null) return;
            // the game's own values: whatever is there unless it is still what the mist wrote last
            if (!_set || !Mathf.Approximately(RenderSettings.fogDensity, _written)) _gameDensity = RenderSettings.fogDensity;
            if (!_set || RenderSettings.fogColor != _writtenColour) _gameColour = RenderSettings.fogColor;
            if (!_set) { _gameFog = RenderSettings.fog; _gameMode = RenderSettings.fogMode; }
            if (Amount <= 0.001f || Swimming.Under)
            {
                if (_set)
                {
                    _set = false;
                    if (!Swimming.Under) { RenderSettings.fogDensity = _gameDensity; RenderSettings.fogColor = _gameColour; RenderSettings.fogMode = _gameMode; RenderSettings.fog = _gameFog; }
                }
                return;
            }
            if (!_set) { _gameFog = RenderSettings.fog; _gameMode = RenderSettings.fogMode; }
            _set = true;
            var d = napszakvaltakozas.s;
            float mist;
            if (d == null || d.nappal) mist = DayDensity;
            else if (d.reggeledik) mist = DawnDensity;
            else if (d.esteledik) mist = Mathf.Lerp(DayDensity, NightDensity, 0.5f);
            else mist = NightDensity;
            float a = Amount * Amount * (3 - 2 * Amount);
            // with distant terrain the game has fog off: then the mist alone, from nothing
            float baseDensity = RenderSettings.fog ? _gameDensity : 0f;
            RenderSettings.fog = true;
            // the game's own fog mode is kept (no jump at the swamp's edge): the same visibility in squared fog is
            // reached with ~0.58 of the density (exp(-(d z)^2) = 0.05 at z = 1.73 / d, exp(-d z) at z = 3 / d)
            if (RenderSettings.fogMode == FogMode.ExponentialSquared) mist *= 0.58f;
            else if (RenderSettings.fogMode == FogMode.Linear) RenderSettings.fogMode = FogMode.Exponential;
            _written = Mathf.Lerp(baseDensity, Mathf.Max(baseDensity, mist), a);
            RenderSettings.fogDensity = _written;
            // the mist's colour from the game's own fog colour (which follows the time of day and the sky): paler and
            // greyer, a little lighter, never lighter than the sky it stands in at night
            float lum = _gameColour.grayscale;
            var mc = Color.Lerp(_gameColour, new Color(lum, lum * 1.02f, lum), 0.6f) * 1.08f; mc.a = 1;
            _writtenColour = Color.Lerp(_gameColour, mc, a);
            RenderSettings.fogColor = _writtenColour;
        }
    }
}
