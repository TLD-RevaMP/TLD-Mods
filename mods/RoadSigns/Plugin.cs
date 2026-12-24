using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using TLDRevamp.Multiplayer;
using UnityEngine;

namespace RoadSigns
{
    /// Road Signs: at the mouth of each side road a sign saying its route number, how far its next junction is, where it
    /// meets the main road again and how much shorter or longer that is than the main road, and the places worth
    /// stopping at along it; at side-road intersections, boards showing which outgoing arm leads back to Route 1 and
    /// how far. Needs TLD Revamp with its road atlas (mod API 9): with an older one it stays off.
    [BepInPlugin(Guid, "Road Signs", Version)]
    [BepInDependency("tldrevamp.core")]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "tldrevamp.roadsigns";
        public const string Version = "0.3.0";
        /// The TLD Revamp mod API this needs: 9, the road atlas.
        public const int NeedsApi = 9;
        internal static ManualLogSource Log;
        internal static ModInfo Mod;

        private void Awake()
        {
            Log = Logger;
            int api = RevampApi();
            if (api < NeedsApi)
            {
                Log.LogWarning($"Road Signs {Version} needs TLD Revamp with mod API {NeedsApi} (the road atlas); this one has {api}: off");
                return;
            }
            Mod = MpApi.RegisterMod("roadsigns", "Road Signs", Version);
            var corners = Config.Bind("Signs", "CornerSigns", true, "Yellow warning signs before tight corners, with the corner's shape and a comfortable speed.");
            CornerSigns.On = corners.Value; corners.SettingChanged += (_, _2) => CornerSigns.On = corners.Value;
            RouteNumbers.Init();
            new Harmony(Guid).PatchAll(typeof(Plugin).Assembly);
            var go = new GameObject("RoadSignsRunner") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            go.AddComponent<Runner>();
            Log.LogInfo($"Road Signs {Version}");
        }

        /// The loaded TLD Revamp's mod API (MpApi.ApiVersion is a constant: read from the loaded assembly, not the one
        /// this was built against); 0 when it can't be read.
        private static int RevampApi()
        {
            try { return (int)typeof(MpApi).GetField("ApiVersion").GetValue(null); }
            catch (System.Exception) { return 0; }
        }
    }

    // (the methods compiled ahead in the menu)
    /// Per-frame work on an object of our own (the game destroys BepInEx's manager object once its scene loads).
    public sealed class Runner : MonoBehaviour
    {
        private float _faultAt = -100f;
        private bool _warm;
        private void Update()
        {
            // once, in the menu: the plates' first drawing and the code's first run cost tens of ms (2026-12-20)
            if (!_warm && Time.frameCount > 30 && (menuhandler.s == null || menuhandler.s.currentMainMap == null))
            {
                _warm = true;
                try { Warm(); } catch (System.Exception e) { Plugin.Log.LogWarning("warm-up: " + e.Message); }
            }
            try { RouteNumbers.Tick(); } catch (System.Exception e) { Plugin.Log.LogError("route numbers: " + e.Message); }
            try { Retro.Tick(); } catch (System.Exception e) { Plugin.Log.LogError("retro: " + e.Message); }
            try { CornerSigns.Tick(); } catch (System.Exception e) { CornerSigns.On = false; Plugin.Log.LogError("corner signs, off now: " + e); }
            try { Signs.Tick(); }
            catch (System.Exception e)
            {
                Signs.Fault();
                if (Time.realtimeSinceStartup - _faultAt < 10f) return;
                _faultAt = Time.realtimeSinceStartup;
                Plugin.Log.LogError("signs: " + e);
            }
        }

        private static void Warm()
        {
            // every method of this mod compiled now (a first use in a world was a 4-8 ms step, 2026-12-20): every type,
            // nested and compiler-made ones (lambdas, iterators) included; generic ones only through the run below
            foreach (var t in typeof(Plugin).Assembly.GetTypes())
            {
                if (t.ContainsGenericParameters) continue;
                foreach (var m in t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly))
                    if (!m.IsAbstract && !m.ContainsGenericParameters)
                        try { System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(m.MethodHandle); } catch { }
                foreach (var m in t.GetConstructors(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance))
                    try { System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(m.MethodHandle); } catch { }
            }
            SignArt.Warm();
            AtlasGraph.Warm();
            Retro.Apply(Vector3.zero);
            Signs.ResetCosts(); AtlasGraph.MaxAddMs = 0;
            Plugin.Log.LogInfo("warmed up: " + AtlasGraph.WarmResult);
        }
    }
}
