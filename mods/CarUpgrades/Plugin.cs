using System;
using BepInEx;
using BepInEx.Logging;
using UnityEngine;
using System.Linq;

namespace CarUpgrades
{
    /// Performance parts to find in the world and fit to a car: see README.md. Items.cs and intakes.txt hold the parts;
    /// Probe.cs adds the dev-bridge command `cup` for tests, which only a copy with RevaMP's dev tools can reach.
    [BepInPlugin(Guid, "Car Upgrades", Version)]
    [BepInDependency("tldrevamp.core", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "tldrevamp.carupgrades", Version = "0.1.0";
        internal static ManualLogSource Log;
        internal static int PatchClasses, PatchFailed;   // startup: patch classes in / failed (bench scripts check `cup patches`)
        private static float _faultAt = -100f;

        /// Logged once in a while, not every frame.
        internal static void Fault(string what, Exception e)
        {
            if (Time.realtimeSinceStartup - _faultAt < 10f) return;
            _faultAt = Time.realtimeSinceStartup;
            Log.LogError(what + ": " + e);
        }

        private void Awake()
        {
            Log = Logger;
            // The game destroys BepInEx's manager object once its scene loads: our own object runs instead.
            var go = new GameObject("CarUpgradesRunner") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            go.AddComponent<Runner>();
            Revamp.Init();
            Variants.Init();
            // each patch class on its own: one that fails (12-20: an ambiguous RandomSpawned stopped PatchAll half-way,
            // silently, leaving spawning and the variants unpatched) is logged and the others still go in
            var harmony = new HarmonyLib.Harmony(Guid); int classes = 0, failed = 0;
            foreach (var t in HarmonyLib.AccessTools.GetTypesFromAssembly(typeof(Plugin).Assembly))
            {
                if (!t.IsDefined(typeof(HarmonyLib.HarmonyPatch), false)) continue;
                try { harmony.CreateClassProcessor(t).Patch(); classes++; }
                catch (Exception e) { failed++; Log.LogError("Car Upgrades: patching " + t.Name + " failed: " + e); }
            }
            PatchClasses = classes; PatchFailed = failed;
            Log.LogInfo("Car Upgrades: " + classes + " patch classes in" + (failed > 0 ? ", " + failed + " FAILED" : ""));
            CupEngine.Hook();
        }
    }

    /// On the prefab of every car that takes our parts: each car made from it gets its suspension and brake drivers in its
    /// first frame, after the game's own Start calls (looking for cars in the whole world every 2 s took 30 ms a time).
    public sealed class CupCar : MonoBehaviour
    {
        private void Update()
        {
            enabled = false;
            var c = GetComponent<carscript>(); if (c == null) return;
            try { CupSuspension.Attach(c); CupBrakes.Attach(c); CupLinks.Attach(c); }
            catch (Exception e) { Plugin.Fault("car", e); }
        }
    }

    public sealed class Runner : MonoBehaviour
    {
        private bool _registered;
        private float _next;

        private void Update()
        {
            if (_registered || Time.realtimeSinceStartup < _next) return;
            _next = Time.realtimeSinceStartup + 2f;
            try { _registered = Probe.TryRegister(); }
            catch (Exception e) { Plugin.Log.LogWarning("probe: " + e.Message); _next += 30f; }
        }

        /// The hover line (plan §5): what a loose or fitted part of ours is and what it fits, under the crosshair. The
        /// game itself shows nothing for items; its knobs show their own readout.
        private string _hover; private float _hoverAt;
        private void OnGUI()
        {
            try
            {
                if (mainscript.s == null || mainscript.s.player == null || !mainscript.s.crsrLocked) return;
                if (Time.realtimeSinceStartup >= _hoverAt)
                {
                    _hoverAt = Time.realtimeSinceStartup + 0.1f; _hover = null;
                    var cam = mainscript.s.player.Cam; var held = Mounting.Held(mainscript.s.player);
                    if (held != null) Mounting.Look(mainscript.s.player, held); else Mounting.Clear();
                    if (cam != null && Physics.Raycast(cam.transform.position, cam.transform.forward, out var hit, Mathf.Max(2f, mainscript.s.player.FrayRange), ~0, QueryTriggerInteraction.Collide))
                    {
                        var p = hit.collider.GetComponentInParent<CupPart>();
                        if (p != null && p.D != null && hit.collider.GetComponent<usablescript>() == null) _hover = p.D.Name + "  ·  fits " + p.D.Fits + Effect(p);
                        else if (p == null) _hover = Variants.Hover(hit.collider.gameObject);
                    }
                }
                if (Event.current.type != EventType.Repaint || (_hover == null && Mounting.Line == null && Mounting.Held(mainscript.s.player) == null)) return;
                var st = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperCenter, fontSize = Mathf.RoundToInt(Screen.height / 50f) };
                var r = new Rect(0, Screen.height * 0.5f + Screen.height * 0.035f, Screen.width, Screen.height * 0.05f);
                void Text(Rect at, string what)
                {
                    st.normal.textColor = new Color(0, 0, 0, 0.8f); GUI.Label(new Rect(at.x + 1, at.y + 1, at.width, at.height), what, st);
                    st.normal.textColor = new Color(1f, 0.95f, 0.85f); GUI.Label(at, what, st);
                }
                if (_hover != null) Text(r, _hover);
                if (Mounting.Line != null) Text(new Rect(r.x, r.y + st.fontSize * 1.5f, r.width, r.height), Mounting.Line);
                Mounting.Draw(mainscript.s.player.Cam, Text);
            }
            catch (Exception e) { Plugin.Fault("hover", e); }
        }

        private static int Percent(CupPart p) => Mathf.RoundToInt((Intakes.Of(p.D.Id)?.Torque ?? 0f) * 100f);
        private static string Effect(CupPart p)
        {
            switch (p.D.Kind)
            {
                case Kind.RaceCarb: return "  ·  +" + Percent(p) + " % torque high up, more fuel, more heat";
                case Kind.Turbo: return "  ·  +" + Percent(p) + " % torque on boost, much more heat";
                case Kind.Blower: return "  ·  +" + Percent(p) + " % torque at any speed, much more heat and fuel";
                case Kind.Coilover: var s = CupSuspension.Settings(p.gameObject); return "  ·  stiffness " + s.Stiff + "/10, height " + s.Height.ToString("+0;-0;0") + " cm";
                case Kind.Lsd: return "  ·  sends torque to the wheel that grips";
                case Kind.Locker: return "  ·  both wheels always turn together";
                case Kind.SwitchLocker: return "  ·  locked while a diff lock switch in the car is on";
                case Kind.DiffSwitch: return "  ·  click to lock or unlock the car's switchable diff";
                case Kind.BrakeSport: return "  ·  bites harder, more grip while braking: stops about 14 % shorter";
                case Kind.BrakeRace: return "  ·  much harder bite, much more grip while braking: stops about 22 % shorter";
            }
            return "";
        }
    }
}
