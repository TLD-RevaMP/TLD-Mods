using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace LamborghiniFixes
{
    // Lamborghini fixes + Native spawn: makes the beta's unfinished Car11 (the wedge-shaped mid-engine supercar, items
    // 402/403 and parts 408-416) a car that spawns in the world and works like the finished ones. The game's own prefabs
    // are copied once the item database exists, fixed, and put back in its place; the missing parts are added as items
    // of their own (Catalogue: front lid 109200, seven gauges 109210-109216).
    [BepInPlugin(Guid, "Lamborghini fixes + Native spawn", Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "anonymoustld.lamborghinifixes";
        public const string Version = "0.1.0";
        internal static ManualLogSource Log;

        private void Awake()
        {
            Log = Logger;
            var h = new Harmony(Guid);
            try { Catalogue.Install(h); } catch (System.Exception e) { Log.LogError("patches failed: " + e); }
            // a test run steps on an object of its own: objects made this early (BepInEx's manager, this plugin) do not
            // live into the game on the beta without RevaMP
            if (Diag.Mode != null)
                h.Patch(AccessTools.Method(typeof(itemdatabase), "ItemInit"), postfix: new HarmonyMethod(typeof(Plugin), nameof(StartDiag)));
            Logger.LogInfo("Lamborghini fixes + Native spawn " + Version + " loaded" + (Diag.Mode != null ? " (diag " + Diag.Mode + ")" : ""));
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
