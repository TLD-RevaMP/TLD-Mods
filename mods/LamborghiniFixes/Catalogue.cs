using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LamborghiniFixes
{
    // Puts the fixed Car11 into the game's item database. The first time the database is there, its Car11 prefabs
    // (shell, Full, and the parts the fixes touch) are copied under an inactive library object, fixed, and the
    // database's entries for those ids point at the copies from then on. The new parts are appended to
    // itemdatabase.items (the F1 menu lists that array) and answered for their ids by itemdatabase.Item / CheckType
    // (the game looks items up by id when spawning and loading saves).
    internal static class Catalogue
    {
        internal const int IdMin = 109200, IdMax = 109300;
        // 109201/109202 were the first build's two-dial and five-dial parts (no longer made)
        internal const int HoodId = 109200, SpeedoId = 109210, RevsId = 109211, FuelId = 109212, TempId = 109213, OilTempId = 109214, OilId = 109215, BatteryId = 109216;
        internal static readonly int[] GaugeIds = { SpeedoId, RevsId, FuelId, TempId, OilTempId, OilId, BatteryId };
        private static readonly Dictionary<int, GameObject> replaced = new Dictionary<int, GameObject>();
        private static readonly Dictionary<int, GameObject> added = new Dictionary<int, GameObject>();
        private static GameObject library;
        private static bool built, building;

        // -c11nofix (test copies): the game's Car11 as it is, for before/after pictures
        internal static readonly bool Off = Environment.GetCommandLineArgs().Contains("-c11nofix");

        internal static void Install(Harmony h)
        {
            if (Off) return;
            Gauges.Install(h);
            h.Patch(AccessTools.Method(typeof(itemdatabase), "ItemInit"), postfix: new HarmonyMethod(typeof(Catalogue), nameof(AfterDatabase)));
            h.Patch(AccessTools.Method(typeof(mainscript), "Awake"), postfix: new HarmonyMethod(typeof(Catalogue), nameof(AfterDatabase)));
            h.Patch(AccessTools.Method(typeof(itemdatabase), "Item", new[] { typeof(int) }), prefix: new HarmonyMethod(typeof(Catalogue), nameof(Resolve)));
            h.Patch(AccessTools.Method(typeof(itemdatabase), "Item", new[] { typeof(int), typeof(GameObject).MakeByRefType() }),
                prefix: new HarmonyMethod(typeof(Catalogue), nameof(TryResolve)));
            h.Patch(AccessTools.Method(typeof(itemdatabase), "CheckType"), prefix: new HarmonyMethod(typeof(Catalogue), nameof(CheckType)));
            h.Patch(AccessTools.Method(typeof(itemdatabase), "CategoryInit"), postfix: new HarmonyMethod(typeof(Catalogue), nameof(AfterCategories)));
        }

        private static bool Ours(int id) => id >= IdMin && id < IdMax;

        private static void AfterDatabase() { if (itemdatabase.s) Register(itemdatabase.s); }

        // World spawns pick from itemdatabase.categories (newRandomStuffSpawnScript: a spot asks for a category, the
        // game takes a random id of its list and instantiates itemdatabase.items[id]). Car11 and its parts were in
        // none of them, so they never turned up in the world. Each goes in the list its kind belongs to, beside the
        // other cars' (new parts by their place in itemdatabase.items, which is what the spawner indexes).
        private static void AfterCategories(itemdatabase __instance)
        {
            var db = __instance;
            if (!Register(db) || db.categories == null) return;
            int Index(int id) => added.TryGetValue(id, out var p) ? Array.IndexOf(db.items, p) : -1;
            var adds = new (itemdatabase.k k, int id)[] {
                (itemdatabase.k.kaszni, 402), (itemdatabase.k.carfull, 403), (itemdatabase.k.ldoor, 413), (itemdatabase.k.rdoor, 414),
                (itemdatabase.k.rim, 408), (itemdatabase.k.rim, 410), (itemdatabase.k.tire, 409), (itemdatabase.k.tire, 411),
                (itemdatabase.k.headlight, 412), (itemdatabase.k.engine, 415), (itemdatabase.k.coolant, 416),
                (itemdatabase.k.hood, Index(HoodId)) }.Concat(GaugeIds.Select(g => (itemdatabase.k.carkmh, Index(g)))).ToArray();
            foreach (var (k, id) in adds)
            {
                var c = db.categories[(int)k];
                if (id < 0 || c == null || c.items == null || c.items.Contains(id)) continue;
                c.items = c.items.Concat(new[] { id }).ToArray();
                if (c.itemchances != null && c.itemchances.Length == c.items.Length - 1) c.itemchances = c.itemchances.Concat(new[] { c.itemchances.Min() }).ToArray();
            }
        }

        internal static bool Register(itemdatabase db)
        {
            if (built) { Point(db); return added.Count > 0; }
            if (building || !db || db.items == null || db.items.Length <= 416) return false;
            building = true;
            try
            {
                library = new GameObject("LamborghiniFixes library");
                library.SetActive(false);
                Object.DontDestroyOnLoad(library);
                Fixes.Build(db, library.transform, replaced, added);
                built = true;
                Point(db);
                return added.Count > 0;
            }
            catch (Exception e) { Plugin.Log.LogError("build failed, Car11 left as the game has it: " + e); built = true; replaced.Clear(); added.Clear(); return false; }
            finally { building = false; }
        }

        // the database's own entries for the fixed ids point at the copies; the new parts are appended once
        private static void Point(itemdatabase db)
        {
            foreach (var kv in replaced) if (kv.Value && db.items[kv.Key] != kv.Value) db.items[kv.Key] = kv.Value;
            var add = added.OrderBy(kv => kv.Key).Select(kv => kv.Value).Where(p => p && !db.items.Contains(p)).ToArray();
            if (add.Length == 0) return;
            db.items = db.items.Concat(add).ToArray();
            foreach (var p in add) Plugin.Log.LogInfo(p.name + " at F1 index " + Array.IndexOf(db.items, p));
        }

        internal static GameObject Added(int id) => added.TryGetValue(id, out var p) ? p : null;

        private static bool Resolve(itemdatabase __instance, int id, ref GameObject __result)
        { if (!Ours(id)) return true; __result = Register(__instance) && added.TryGetValue(id, out var p) ? p : __instance.gerror; return false; }

        private static bool TryResolve(itemdatabase __instance, int id, ref GameObject _obj, ref bool __result)
        { if (!Ours(id)) return true; __result = Register(__instance) && added.TryGetValue(id, out var p); _obj = __result ? added[id] : __instance.gerror; return false; }

        private static bool CheckType(itemdatabase __instance, int id, ref bool __result)
        { if (!Ours(id)) return true; __result = Register(__instance) && added.ContainsKey(id); return false; }
    }
}
