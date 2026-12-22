using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Biomes
{
    /// Tests: for every frame over SlowMs, what the main thread did on Biomes' side in it: the ground, road and colour it
    /// asked (TileProf's main layer), the road tables it built or waited for (RoadProf), and garbage collections. Needs
    /// TileProf.On. The time is Time.realtimeSinceStartup at the frame's end (as RevaMP's session log, to match its hitch
    /// records). Bridge: set Biomes.FrameLog.On True, get Biomes.FrameLog.Json, call Biomes.FrameLog.Reset.
    public static class FrameLog
    {
        public static volatile bool On;
        public static double SlowMs = 100;
        static double _last;
        static long _g, _r, _c, _b, _w;
        static int _gc0, _gc1;
        static readonly List<string> _rows = new List<string>();

        /// Counters read each frame (deltas go in a slow frame's row): TLD Revamp's PureRoads and distant-tile queue (by
        /// reflection: a probe), and the buildings spawned so far.
        static readonly string[] CounterNames = { "lookups", "generated", "linkWaits", "held", "spawnsHeld", "farDone", "farWaits", "buildings", "prepareMs", "farMs", "retriesSkipped" };
        static readonly long[] _cprev = new long[11];
        static Func<long>[] _counters;
        static Func<long> Field(string type, string name)
        {
            var t = HarmonyLib.AccessTools.TypeByName(type);
            var f = t != null ? HarmonyLib.AccessTools.Field(t, name) : null;
            if (f == null) return () => 0;
            return () => Convert.ToInt64(f.GetValue(null));
        }
        static long Buildings()
        {
            var ms = menuhandler.s != null ? menuhandler.s.currentMainMap : null;
            long n = 0;
            if (ms == null || ms.poiGens == null) return 0;
            foreach (var pg in ms.poiGens)
                if (pg != null && pg.chunks != null)
                    foreach (var ch in pg.chunks) foreach (var kv in ch.Value.pois) if (kv.Value != null && kv.Value.pobj != null) n++;
            return n;
        }
        static long[] Counters()
        {
            if (_counters == null)
                _counters = new Func<long>[] {
                    Field("TLDRevamp.Fixes.PureRoads", "Lookups"), Field("TLDRevamp.Fixes.PureRoads", "Generated"),
                    Field("TLDRevamp.Fixes.PureRoads", "LinkWaits"), Field("TLDRevamp.Fixes.PureRoads", "HeldForBudget"),
                    Field("TLDRevamp.Fixes.PureRoads", "SpawnsHeld"),
                    Field("TLDRevamp.Fixes.TerrainHorizon", "PureFarDone"), Field("TLDRevamp.Fixes.TerrainHorizon", "PureFarWaits"),
                    Buildings,
                    Field("TLDRevamp.Fixes.PureRoads", "PrepareMs"), Field("TLDRevamp.Fixes.TerrainHorizon", "PureFarMs"),
                    Field("TLDRevamp.Fixes.PureRoads", "RetriesSkipped") };
            var v = new long[_counters.Length];
            for (int i = 0; i < v.Length; i++) { try { v[i] = _counters[i](); } catch { v[i] = 0; } }
            return v;
        }

        /// (Biomes' runner, LateUpdate) the frame that is ending.
        public static void Tick()
        {
            if (!On) { _last = 0; return; }
            double now = Time.realtimeSinceStartupAsDouble;
            long g = TileProf.MainTicks(TileProf.Ground), r = TileProf.MainTicks(TileProf.Road), c = TileProf.MainTicks(TileProf.Colour);
            long b = RoadProf.MainTicks(true), w = RoadProf.MainTicks(false);
            int gc0 = GC.CollectionCount(0), gc1 = GC.CollectionCount(1);
            var cv = Counters();
            if (_last > 0)
            {
                double ms = (now - _last) * 1000;
                if (ms >= SlowMs && _rows.Count < 2000)
                {
                    double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    var ci = CultureInfo.InvariantCulture;
                    _rows.Add("{\"t\":" + now.ToString("F3", ci) + ",\"ms\":" + ms.ToString("F1", ci) +
                              ",\"ground\":" + ((g - _g) * f).ToString("F1", ci) + ",\"road\":" + ((r - _r) * f).ToString("F1", ci) +
                              ",\"colour\":" + ((c - _c) * f).ToString("F1", ci) + ",\"built\":" + ((b - _b) * f).ToString("F1", ci) +
                              ",\"waited\":" + ((w - _w) * f).ToString("F1", ci) + ",\"gc0\":" + (gc0 - _gc0) + ",\"gc1\":" + (gc1 - _gc1) + ",\"who\":" + TopWho(f) + Deltas(cv) + "}");
                }
            }
            RoadProf.FrameWho.Clear();
            Array.Copy(cv, _cprev, cv.Length);
            _last = now; _g = g; _r = r; _c = c; _b = b; _w = w; _gc0 = gc0; _gc1 = gc1;
        }

        static string Deltas(long[] cv)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < cv.Length; i++) sb.Append(",\"").Append(CounterNames[i]).Append("\":").Append(cv[i] - _cprev[i]);
            return sb.ToString();
        }

        static string TopWho(double f)
        {
            var l = new List<KeyValuePair<string, long>>(RoadProf.FrameWho);
            l.Sort((a, b) => b.Value.CompareTo(a.Value));
            var sb = new System.Text.StringBuilder("[");
            for (int i = 0; i < l.Count && i < 3; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("[\"").Append(l[i].Key.Replace("\"", "'")).Append("\",").Append((l[i].Value * f).ToString("F1", CultureInfo.InvariantCulture)).Append(']');
            }
            return sb.Append(']').ToString();
        }

        public static string Json { get { lock (_rows) return "[" + string.Join(",", _rows) + "]"; } }
        public static string Reset() { lock (_rows) _rows.Clear(); _last = 0; return "ok"; }
    }
}
