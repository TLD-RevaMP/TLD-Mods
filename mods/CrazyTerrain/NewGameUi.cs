using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace CrazyTerrain
{
    /// The intensity's row on the game's new-game screen, built from a clone of the game's own map dropdown so it looks
    /// and behaves like the game's other rows (as TLD Revamp's terrain row and Road End's). It goes under the lowest row
    /// there (the map's, RevaMP's terrain row, Road End's). A pick writes the config, so it is the intensity of the next
    /// new game and stays picked; the rest of the shape is on the mod's Settings card in the mods list. If the screen
    /// isn't the layout we know, no row is added and new games take the config's shape.
    [HarmonyPatch]
    public static class NewGameUi
    {
        const float RowStep = 85f;   // the game's rows on that screen are this far apart

        sealed class Row
        {
            public string Name, Label;
            public Choices Choices;
            public Func<BepInEx.Configuration.ConfigEntry<string>> Entry;
            public TMP_Dropdown Dropdown;
        }

        static readonly Row[] Rows =
        {
            new Row { Name = "DropdownCrazyTerrain", Label = "Crazy terrain:", Entry = () => Plugin.Intensity, Choices = Choices.Intensity },
        };

        public static string LastError = "";

        /// The shape of the next new game.
        public static Shape Chosen() => OtherGround.ForNewGame() == null ? Shape.ForNewGame() : Shape.Off;

        /// Rows as the screen shows them, for the diagnostics.
        public static string Status()
        {
            var parts = new List<string>();
            foreach (var r in Rows)
                parts.Add(r.Dropdown == null ? r.Name + ": none" :
                    $"{r.Name} '{r.Dropdown.captionText?.text}' at {((RectTransform)r.Dropdown.transform).anchoredPosition}, active {r.Dropdown.gameObject.activeInHierarchy}");
            return string.Join("; ", parts) + (LastError.Length > 0 ? "; " + LastError : "");
        }

        /// Pick the intensity as a player would (the diagnostics): through the row when it is there.
        public static void PickIntensity(string name)
        {
            var r = Rows[0];
            int i = r.Choices.IndexOf(name);
            if (i < 0) return;
            if (r.Dropdown != null) r.Dropdown.value = i;
            else r.Entry().Value = name;
        }

        public static void TryBuild(menuhandler menu)
        {
            if (menu == null) return;
            _menu = menu;
            try
            {
                TMP_Dropdown map = null;
                foreach (var dd in menu.GetComponentsInChildren<TMP_Dropdown>(true))
                {
                    var ds = dd.GetComponent<dropdownsetting>();
                    if (ds != null && ds.dtype == dropdownsetting.dropdowntype.maps) { map = dd; break; }
                }
                if (map == null) { LastError = "the new-game screen has no map dropdown"; return; }
                var parent = map.transform.parent;
                if (parent == null) { LastError = "the map dropdown has no parent"; return; }
                var mapRect = (RectTransform)map.transform;
                float y = Lowest(parent, mapRect) - RowStep;
                for (int i = 0; i < Rows.Length; i++, y -= RowStep) Build(Rows[i], map, parent, mapRect, y);
                LastError = "";
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Plugin.Log.LogWarning("the Crazy terrain rows could not be added to the new-game screen: " + e.Message);
            }
        }

        /// The lowest row other mods put under the map's: TLD Revamp's terrain row (and its hint line), Road End's.
        static float Lowest(Transform parent, RectTransform mapRect)
        {
            float y = mapRect.anchoredPosition.y;
            var terrain = parent.Find("DropdownTerrain");
            if (terrain != null && terrain.gameObject.activeSelf)
            {
                y = Math.Min(y, ((RectTransform)terrain).anchoredPosition.y);
                var hint = terrain.Find("TextTerrainOld2023Hint");
                if (hint != null && hint.gameObject.activeSelf) y -= RowStep * 0.6f;
            }
            var choice = parent.Find("TerrainChoiceRow") as RectTransform;   // the TerrainChoice mod's row, in the terrain row's place
            if (choice != null && choice.gameObject.activeSelf) y = Math.Min(y, choice.anchoredPosition.y);
            var roadEnd = parent.Find("DropdownRoadEnd");
            if (roadEnd != null && roadEnd.gameObject.activeSelf) y = Math.Min(y, ((RectTransform)roadEnd).anchoredPosition.y);
            return y;
        }

        static void Build(Row row, TMP_Dropdown map, Transform parent, RectTransform mapRect, float y)
        {
            var existing = parent.Find(row.Name);
            if (existing != null)
            {
                ((RectTransform)existing).anchoredPosition = new Vector2(mapRect.anchoredPosition.x, y);
                if (row.Dropdown != null) Show(row);
                return;
            }
            var go = UnityEngine.Object.Instantiate(map.gameObject, parent);
            go.name = row.Name;
            var rect = (RectTransform)go.transform;
            rect.anchoredPosition = new Vector2(mapRect.anchoredPosition.x, y);
            rect.sizeDelta = mapRect.sizeDelta;
            // the clone's own dropdown script would fill it with the maps and write the map choice
            foreach (var c in go.GetComponentsInChildren<dropdownsetting>(true)) UnityEngine.Object.Destroy(c);
            StripLanguage(go);
            var dd = go.GetComponent<TMP_Dropdown>();
            if (dd == null) { UnityEngine.Object.Destroy(go); LastError = "the map dropdown has no TMP_Dropdown"; return; }
            dd.onValueChanged = new TMP_Dropdown.DropdownEvent();
            // the map dropdown carries its row label ("Map:") as a child: on the clone it names our row
            foreach (var t in go.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (t == dd.captionText || t == dd.itemText) continue;
                if (dd.template != null && t.transform.IsChildOf(dd.template)) continue;
                t.text = row.Label;
            }
            dd.ClearOptions();
            dd.AddOptions(new List<string>(row.Choices.Names));
            row.Dropdown = dd;
            Show(row);
            dd.onValueChanged.AddListener(v =>
            {
                if (v < 0 || v >= row.Choices.Names.Length) return;
                row.Entry().Value = row.Choices.Names[v];
                Plugin.Log.LogInfo($"new games: {row.Label} {row.Choices.Names[v]} ({Chosen()})");
            });
            Plugin.Log.LogInfo($"the new-game screen has the '{row.Label}' row");
        }

        /// The row shows the config's value (it may have changed in the file since). With a terrain that has its own
        /// ground it is greyed out and says which; the pick is kept for when the game's ground is picked again.
        static void Show(Row row)
        {
            var dd = row.Dropdown;
            string other = OtherGround.ForNewGame();
            dd.interactable = other == null;
            int i = Math.Max(0, row.Choices.IndexOf(row.Entry().Value));
            if (dd.value != i) dd.SetValueWithoutNotify(i);
            string text = other == null ? row.Choices.Names[i] : "Not with " + other;
            if (dd.captionText == null) return;
            if (dd.captionText.text != text) dd.captionText.text = text;
            float alpha = other == null ? 1f : 0.45f;
            if (dd.captionText.alpha != alpha) dd.captionText.alpha = alpha;
        }

        static float _next;
        static menuhandler _menu;

        /// A few times a second while the new-game screen is open: the Terrain row above may have been changed, and the
        /// TerrainChoice mod adds its row a moment after the menu starts.
        internal static void Tick()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.2f;
            var dd = Rows[0].Dropdown;
            if (dd != null && dd.gameObject.activeInHierarchy && _menu != null) TryBuild(_menu);
        }

        /// The game's language script on a clone would write the original's word back ("Map:").
        static void StripLanguage(GameObject root)
        {
            foreach (var c in root.GetComponentsInChildren<languagetext>(true))
            {
                if (ls.l != null) { ls.l.texts.Remove(c); ls.l.tmps.Remove(c); }
                UnityEngine.Object.DestroyImmediate(c);
            }
        }

        // after TLD Revamp's terrain row and Road End's (same hooks), so ours goes under them
        [HarmonyPatch(typeof(menuhandler), "Start")]
        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        private static void AfterMenuStart(menuhandler __instance) => TryBuild(__instance);

        [HarmonyPatch(typeof(menuhandler), nameof(menuhandler.LoadMainMenu))]
        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        private static void AfterLoadMainMenu(menuhandler __instance) => TryBuild(__instance);

        [HarmonyPatch(typeof(menuhandler), nameof(menuhandler.UpdMapName), new Type[0])]
        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        private static void AfterMapName(menuhandler __instance) => TryBuild(__instance);
    }
}
