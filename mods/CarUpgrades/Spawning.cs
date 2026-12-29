using System;
using HarmonyLib;
using UnityEngine;

namespace CarUpgrades
{
    /// Our parts turn up where the game already puts their kind of part (plan §6, decision 9: about as rare as the game's
    /// V8 engine, better parts rarer). The game's spawn spots call tosaveitemscript.RandomSpawned on what they spawned,
    /// with the spot's entry (its `prefab` is the category asked for). Engine and radiator lists pick evenly and ignore
    /// weights, so nothing is added to them: we roll beside the game's spawn instead. In a session a place's spots run
    /// on one machine only (the first player there), and RevaMP shares everything new they put in the save, ours too.
    [HarmonyPatch]
    internal static class Spawning
    {
        internal static float Rate = 1f;            // a host setting later (×0.5 / ×1 / ×2)
        internal static long Spawned, Calls;
        internal static readonly System.Collections.Generic.Dictionary<string, int> Cats = new System.Collections.Generic.Dictionary<string, int>();   // census: spawn calls per category

        // two overloads (with and without the spawn entry): name the one with it, or Harmony refuses the whole class
        [HarmonyPatch(typeof(tosaveitemscript), nameof(tosaveitemscript.RandomSpawned), new[] { typeof(newRandomStuffSpawnScript.item) })]
        [HarmonyPostfix]
        static void AfterRandomSpawned(tosaveitemscript __instance, newRandomStuffSpawnScript.item _item)
        {
            try
            {
                if (__instance == null || _item == null || !Items.Registered || Items.IsOurs(__instance.id)) return;
                string cat = _item.isitem ? "" : _item.prefab ?? "";
                Calls++; var key = cat.Length > 0 ? cat : __instance.GetComponent<enginescript>() != null ? "(engine item)" : __instance.GetComponent<coolantTankscript>() != null ? "(radiator item)" : "(item)";
                Cats[key] = Cats.TryGetValue(key, out var n) ? n + 1 : 1;
                Variants.Rolled(__instance);   // engines: Sport/Race blocks; radiators: aluminium/race cores
                var e = __instance.GetComponent<enginescript>();
                if (cat == "engine" || e != null)
                {
                    if (Roll(0.07f)) Intake(__instance, true);          // plan §6: a race carburettor beside about every 14th engine,
                    else if (Roll(0.03f)) Intake(__instance, false);    // a turbo or the supercharger beside about every 33rd
                }
                else if (cat == "wheelstuff" || cat == "wheel" || cat == "tire" || cat == "rim" || cat == "rimtire")
                {
                    if (Roll(0.03f)) { Near(__instance, 9502); Near(__instance, 9502); }
                    else if (Roll(0.015f)) Near(__instance, 9507);   // brake kits: Sport, Race rarer (decision 9)
                    else if (Roll(0.007f)) Near(__instance, 9508);
                }
                else if (cat == "attachable")
                {
                    if (Roll(0.04f)) Near(__instance, Families.DiffBaseId);
                    else if (Roll(0.015f)) Near(__instance, Families.DiffBaseId + 1);
                    else if (Roll(0.015f)) Near(__instance, Families.DiffBaseId + 2);
                    else if (Roll(0.02f)) Near(__instance, 9506);
                }
            }
            catch (Exception ex) { Plugin.Fault("spawning", ex); }
        }

        /// An intake beside an engine: three times in four one made for that engine (if it has one), otherwise any engine's.
        static void Intake(tosaveitemscript engine, bool carb)
        {
            var all = Intakes.All.FindAll(i => i.Usable && (i.Kind == Kind.RaceCarb) == carb); var own = all.FindAll(i => Array.IndexOf(i.Engines, engine.id) >= 0);
            var from = own.Count > 0 && UnityEngine.Random.value < 0.75f ? own : all;
            if (from.Count > 0) Near(engine, from[UnityEngine.Random.Range(0, from.Count)].Id);
        }

        static bool Roll(float p) => UnityEngine.Random.value < p * Rate;

        /// One of ours beside a spawned item, as the game spawns: built, started, held still until something touches it.
        internal static GameObject Near(tosaveitemscript beside, int id)
        {
            var prefab = itemdatabase.s.items[id]; if (prefab == null) return null;
            var dir = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f) * Vector3.forward;
            var g = UnityEngine.Object.Instantiate(prefab, beside.transform.position + dir * 0.7f + Vector3.up * 0.15f, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f));
            var rb = g.GetComponent<Rigidbody>(); if (rb != null) rb.isKinematic = true;
            g.GetComponent<tosaveitemscript>()?.FStart();
            Spawned++;
            return g;
        }
    }
}
