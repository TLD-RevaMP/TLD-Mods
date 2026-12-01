using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace CarEditor
{
    /// Car Editor: one panel (F7) for a car and its engine.
    ///  - Wheels: where the stock wheels sit and how far their suspension travels.
    ///  - Axles: what each axle does (steers, powered, brakes, handbrake), and axles added to the car, with real hub slots
    ///    for rims and tyres like the stock ones.
    ///  - Engine: the engine's numbers (torque, RPM, fuel and oil use, heat...), kept on the engine part.
    ///  - Car: final drive, gear ratios, steering angle, brakes.
    /// Wheels, final drive, gears and wheel roles are the game's own car values, which TLD Revamp's car tuning syncs and
    /// saves. Added axles, engine and car stats are this mod's data on the car or engine, which RevaMP's object data
    /// (API 7) keeps with the world and sends to every player, before the car is built on their machine.
    [BepInPlugin(Guid, "Car Editor", Version)]
    [BepInDependency("tldrevamp.core", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "anonymoustld.careditor", Version = "0.1.0";

        internal static ManualLogSource Log;
        internal static ConfigEntry<KeyboardShortcut> OpenKey;
        internal static ConfigEntry<float> UiScale;

        private void Awake()
        {
            Log = Logger;
            OpenKey = Config.Bind("Keys", "OpenPanel", new KeyboardShortcut(KeyCode.F7),
                "Opens and closes the Car Editor for the car you sit in or look at.");
            UiScale = Config.Bind("Panel", "Scale", 1f, new ConfigDescription(
                "Size of the panel: 1 = sized for the screen's height, 1.25 = a quarter bigger.", new AcceptableValueRange<float>(0.5f, 3f)));
            Revamp.Init();
            new Harmony(Guid).PatchAll(typeof(Plugin).Assembly);
            // The game destroys BepInEx's manager object (this plugin's) once its scene loads: Update and OnGUI run on an
            // object of our own.
            var go = new GameObject("CarEditorRunner") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            go.AddComponent<Runner>();
            Log.LogInfo($"Car Editor {Version}: {OpenKey.Value} opens the panel; TLD Revamp " +
                        (!Revamp.Found ? "not found: changes last until the car is loaded again" :
                         Revamp.HasObjectData ? "API " + Revamp.Api + " (added axles, engine and car stats saved and shared)" :
                         "API " + Revamp.Api + ": added axles need RevaMP with object data (API 7); engine and car stats are not kept"));
        }

        private static float _faultAt = -100f;
        /// Logged once in a while, not every frame.
        internal static void Fault(string what, Exception e)
        {
            if (Time.realtimeSinceStartup - _faultAt < 10f) return;
            _faultAt = Time.realtimeSinceStartup;
            Log.LogError(what + ": " + e);
        }
    }

    public sealed class Runner : MonoBehaviour
    {
        private void Update()
        {
            try { Panel.Tick(); } catch (Exception e) { Plugin.Fault("panel", e); }
            try { Data.Tick(); } catch (Exception e) { Plugin.Fault("data", e); }
            try { Diag.Tick(); } catch (Exception e) { Plugin.Fault("diag", e); }
        }

        private void OnGUI()
        {
            try { Panel.Draw(); } catch (Exception e) { Diag._drawFault = true; Plugin.Fault("panel drawing", e); }
        }
    }
}
