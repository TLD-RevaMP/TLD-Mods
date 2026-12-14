using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace LamborghiniFixes
{
    // Lamborghini fixes + Native spawn: makes the beta's unfinished Car11 (the wedge-shaped mid-engine supercar, items
    // 402/403 and parts 408-416) a car that spawns in the world and works like the finished ones. The game's own prefabs
    // are copied once the item database exists, fixed, and put back in its place; the missing parts are added as items
    // of their own (Catalogue: front lid 109200, seven gauges 109210-109216). 0.2.0 merges Car11Finisher in: Car11's
    // own collision (body, glass, tunnel), storage over the whole cabin and a frunk under the front lid (Body). With
    // TLD RevaMP's multiplayer it registers itself, so every player in a session has it.
    [BepInPlugin(Guid, "Lamborghini fixes + Native spawn", Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "anonymoustld.lamborghinifixes";
        public const string Version = "0.2.0";
        internal static ManualLogSource Log;

        private void Awake()
        {
            Log = Logger;
            bool multiplayer = RegisterWithMultiplayerApi();
            var h = new Harmony(Guid);
            try { Catalogue.Install(h); } catch (System.Exception e) { Log.LogError("patches failed: " + e); }
            // a test run steps on an object of its own: objects made this early (BepInEx's manager, this plugin) do not
            // live into the game on the beta without RevaMP
            if (Diag.Mode != null)
                h.Patch(AccessTools.Method(typeof(itemdatabase), "ItemInit"), postfix: new HarmonyMethod(typeof(Plugin), nameof(StartDiag)));
            Logger.LogInfo("Lamborghini fixes + Native spawn " + Version + " loaded" + (Diag.Mode != null ? " (diag " + Diag.Mode + ")" : "")
                + (multiplayer ? ", registered with RevaMP multiplayer" : ""));
        }

        // A car fixed on one machine and not on another would differ in its parts, colliders and storage boxes: with
        // TLD RevaMP's multiplayer, the mod's id and version must match for every player in a session.
        private static bool RegisterWithMultiplayerApi()
        {
            var api = System.Type.GetType("TLDRevamp.Multiplayer.MpApi, TLDRevamp.Multiplayer", false);
            var register = api?.GetMethod("RegisterMod", new[] { typeof(string), typeof(string), typeof(string), typeof(System.Reflection.Assembly) });
            if (register == null) return false;
            register.Invoke(null, new object[] { "lamborghinifixes", "Lamborghini fixes + Native spawn", Version + (Catalogue.Off ? "-off" : ""), typeof(Plugin).Assembly });
            return true;
        }

        private static Runner runner;

        private static void StartDiag()
        {
            if (runner) return;
            var go = new GameObject("LamborghiniFixes diag");
            DontDestroyOnLoad(go);
            runner = go.AddComponent<Runner>();
            runner.StartCoroutine(Diag.Run(runner));
        }

        internal sealed class Runner : MonoBehaviour { }
    }
}
