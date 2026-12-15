using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace Roadkill
{
    /// Roadkill: a car that kills a creature leaves blood.
    ///  - Hit: a rabbit, a mansion worker or a player that dies right after a car touched it fast enough (Hits) is a
    ///    roadkill.
    ///  - Burst: the game's own blood particles and the car's crash-blood sound at the contact (Effects).
    ///  - Splats: copies of the game's own crash-blood projector on the outside of the car, where it hit, on the part it
    ///    hit (Splats). The sponge and the cleaning spray wash them off like the windscreen blood; they are looks only:
    ///    the game's windscreen blood, which kills its driver on the next crash, is never touched.
    ///  - Body: blood on what was run over (Bodies), saved as its object data.
    ///  - Road: a stain under the hit and a smear where a thrown body stops (Stains), kept for good next to the save.
    ///  - Saved: each part's splats are RevaMP's object data on that part (API 7, Data), so they stay with the world and
    ///    with the part, and every player sees them; bursts, stains and washes on another player's car go as events (Net).
    ///    Without RevaMP splats and body blood last until the world is loaded again; road stains are kept either way.
    [BepInPlugin(Guid, "Roadkill", Version)]
    [BepInDependency("tldrevamp.core", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "tldrevamp.roadkill", Version = "0.2.0";

        internal static ManualLogSource Log;
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> MinKmh;
        internal static ConfigEntry<int> MaxSplats;
        internal static ConfigEntry<int> Layers;
        internal static ConfigEntry<bool> BodyBlood;
        internal static ConfigEntry<float> BodyTint;
        internal static ConfigEntry<bool> RoadStains;
        internal static ConfigEntry<float> StainRangeM;
        internal static ConfigEntry<float> StainSize, CorpseTint;
        internal static ConfigEntry<bool> CorpsePool;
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
                "How dark blood is: the game's blood laid this many times over (once is pale in daylight). Drawn in one go either way.", new AcceptableValueRange<int>(1, 3)));
            BodyBlood = Config.Bind("Gore", "BodyBlood", true, "Blood on the body of what was run over (rabbits, mansion workers, a player's corpse).");
            BodyTint = Config.Bind("Gore", "BodyTint", 0.5f, new ConfigDescription(
                "How far a run-over body darkens toward blood red (0: only the blood marks).", new AcceptableValueRange<float>(0f, 1f)));
            CorpseTint = Config.Bind("Gore", "CorpseTint", 0.45f, new ConfigDescription(
                "A run-over player's corpse: how far its clothes darken toward blood red at most (the game draws no blood marks on a player's model).", new AcceptableValueRange<float>(0f, 1f)));
            CorpsePool = Config.Bind("Gore", "CorpsePool", false, "A pool of blood on the ground under a run-over player's corpse, where it comes to rest.");
            RoadStains = Config.Bind("Gore", "RoadStains", true, "A blood stain on the road under each roadkill, and a smear where a thrown body stops. They stay with the world.");
            StainSize = Config.Bind("Gore", "StainSize", 1f, new ConfigDescription(
                "How big road stains are (1: as made; new stains only).", new AcceptableValueRange<float>(0.4f, 2.5f)));
            StainRangeM = Config.Bind("Gore", "StainRangeM", 80f, new ConfigDescription(
                "Road stains are drawn within this distance (m); the 48 nearest at most.", new AcceptableValueRange<float>(20f, 300f)));
            Verbose = Config.Bind("Debug", "Verbose", false, "Log every hit and every splat.");
            Revamp.Init();
            Net.Init();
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
            try { Hits.Tick(); } catch (Exception e) { Plugin.Fault("car speeds", e); }
            try { Data.Tick(); } catch (Exception e) { Plugin.Fault("saving splats", e); }
            try { Bodies.Tick(); } catch (Exception e) { Plugin.Fault("bodies", e); }
            try { Stains.Tick(); } catch (Exception e) { Plugin.Fault("road stains", e); }
            try { Net.Tick(); } catch (Exception e) { Plugin.Fault("roadkill events", e); }
        }
    }
}
