using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace Roadkill
{
    /// Roadkill: a car that kills a creature leaves blood.
    ///  - Hit: a creature that dies right after a car touched it fast enough (Hits) is a roadkill.
    ///  - Burst: the game's own blood particles and the car's crash-blood sound at the contact (Effects).
    ///  - Splats: copies of the game's own crash-blood projector on the outside of the car, where it hit, on the part it
    ///    hit (Splats). The sponge and the cleaning spray wash them off like the windscreen blood; they are looks only:
    ///    the game's windscreen blood, which kills its driver on the next crash, is never touched.
    ///  - Saved: each part's splats are RevaMP's object data on that part (API 7, Data), so they stay with the world and
    ///    with the part. Without RevaMP they last until the car is loaded again.
    [BepInPlugin(Guid, "Roadkill", Version)]
    [BepInDependency("tldrevamp.core", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "tldrevamp.roadkill", Version = "0.1.0";

        internal static ManualLogSource Log;
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> MinKmh;
        internal static ConfigEntry<int> MaxSplats;
        internal static ConfigEntry<int> Layers;
        internal static ConfigEntry<bool> Verbose;

        private void Awake()
        {
            Log = Logger;
            Enabled = Config.Bind("Gore", "Enabled", true, "Off: no blood from roadkill (splats already on cars stay until washed).");
            MinKmh = Config.Bind("Gore", "MinKmh", 25f, new ConfigDescription(
                "A kill counts as roadkill only when the car hit the creature at least this fast (km/h, relative speed).", new AcceptableValueRange<float>(5f, 200f)));
            MaxSplats = Config.Bind("Gore", "MaxSplatsPerPart", 24, new ConfigDescription(
                "Splats kept on one car body or part; the oldest goes first.", new AcceptableValueRange<int>(1, 64)));
            Layers = Config.Bind("Gore", "SplatDarkness", 2, new ConfigDescription(
                "How dark a splat is: the game's blood projector drawn this many times over (it is pale in daylight once).", new AcceptableValueRange<int>(1, 3)));
            Verbose = Config.Bind("Debug", "Verbose", false, "Log every hit and every splat.");
            Revamp.Init();
            new Harmony(Guid).PatchAll(typeof(Plugin).Assembly);
            // The game destroys BepInEx's manager object (this plugin's) once its scene loads: per-frame work runs on an
            // object of our own.
            var go = new GameObject("RoadkillRunner") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            go.AddComponent<Runner>();
            Log.LogInfo($"Roadkill {Version}: TLD Revamp " + (!Revamp.Found ? "not found: splats last until the car is loaded again" :
                        Revamp.HasObjectData ? "API " + Revamp.Api + " (splats saved with the world)" :
                        "API " + Revamp.Api + ": splats need RevaMP with object data (API 7) to be saved"));
        }

        private static float _faultAt = -100f;
        /// Logged once in a while, not every frame.
        internal static void Fault(string what, Exception e)
        {
            if (Time.realtimeSinceStartup - _faultAt < 10f) return;
            _faultAt = Time.realtimeSinceStartup;
            Log.LogError(what + ": " + e);
        }

        /// The game's "reduced gibs" setting: less of everything.
        internal static bool Reduced
        {
            get { try { return settingsscript.s != null && settingsscript.s.S.BReducedGibs; } catch { return false; } }
        }
    }

    public sealed class Runner : MonoBehaviour
    {
        private void Update()
        {
            try { Data.Tick(); } catch (Exception e) { Plugin.Fault("saving splats", e); }
        }
    }
}
