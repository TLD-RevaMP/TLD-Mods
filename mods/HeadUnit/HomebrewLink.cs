using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace HeadUnit
{
    /// Homebrew Radio's stations on the head unit (its own folders and internet stations on their own frequencies), when
    /// that mod is installed: read through its public HomebrewRadio.Api by reflection, so neither mod needs the other.
    public static class HomebrewLink
    {
        private static MethodInfo _stations, _nowPlaying;
        private static float _lookedAt = -100f;
        private static bool _found;

        /// Homebrew Radio is installed (looked for again every few seconds until found: plugins load in any order).
        public static bool Found
        {
            get
            {
                if (_found || Time.realtimeSinceStartup - _lookedAt < 5f) return _found;
                _lookedAt = Time.realtimeSinceStartup;
                try
                {
                    var api = Type.GetType("HomebrewRadio.Api, HomebrewRadio", false);
                    if (api == null) return false;
                    _stations = api.GetMethod("Stations", new[] { typeof(bool) });
                    _nowPlaying = api.GetMethod("NowPlaying", new[] { typeof(radioscript) });
                    _found = _stations != null && _nowPlaying != null;
                }
                catch { _found = false; }
                return _found;
            }
        }

        /// Its stations on a band: (frequency, name).
        public static List<KeyValuePair<float, string>> Stations(bool am)
        {
            var list = new List<KeyValuePair<float, string>>();
            if (!Found) return list;
            try
            {
                if (_stations.Invoke(null, new object[] { am }) is string[] rows)
                    foreach (var row in rows)
                    {
                        int bar = row.IndexOf('|');
                        if (bar > 0 && float.TryParse(row.Substring(0, bar), NumberStyles.Float, CultureInfo.InvariantCulture, out var fr))
                            list.Add(new KeyValuePair<float, string>(fr, row.Substring(bar + 1)));
                    }
            }
            catch (Exception e) { Fault(e); }
            return list;
        }

        /// What plays on the radio when it is on one of Homebrew Radio's stations, else null.
        public static string NowPlaying(radioscript r)
        {
            if (!Found || r == null) return null;
            try { return _nowPlaying.Invoke(null, new object[] { r }) as string; }
            catch (Exception e) { Fault(e); return null; }
        }

        private static float _faultAt = -100f;
        private static void Fault(Exception e)
        {
            if (Time.realtimeSinceStartup - _faultAt < 30f) return;
            _faultAt = Time.realtimeSinceStartup;
            Plugin.Log.LogWarning("Homebrew Radio's stations: " + (e.InnerException ?? e).Message);
        }
    }
}
