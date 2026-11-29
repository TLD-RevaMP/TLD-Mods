using System;
using System.IO;
using System.Text;
using BepInEx;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CrazyTerrain
{
    /// The settings as a player meets them (test copies only): TheLongDrive.exe -ctdiag ui
    /// TLD Revamp's mods list opened, Crazy Terrain's own Settings button pressed, the card's rows logged and
    /// screenshotted, its Mountains button pressed (the config file must change) and pressed back round to where it was;
    /// then the game's new-game screen with the Crazy terrain row, a pick on it (the config must follow) and back.
    internal static class DiagUi
    {
        static int _state;
        static float _at;
        static string _mountainsBefore, _intensityBefore;
        static readonly Type Mods = AccessTools.TypeByName("TLDRevamp.Net.ModsScreen");

        static string Png(string what) => Path.Combine(Paths.BepInExRootPath, "CrazyTerrain-ui-" + what + ".png");
        static string Cfg => File.ReadAllText(Path.Combine(Paths.ConfigPath, Plugin.Guid + ".cfg"));
        static void Write(string s) => Diag.Log("ui: " + s);

        /// True when done.
        public static bool Step(float now)
        {
            switch (_state)
            {
                case 0:
                    if (Mods == null) { Write("no TLD Revamp mods list"); _state = 10; return false; }
                    AccessTools.Method(Mods, "Open", new[] { typeof(GameObject), typeof(bool) }).Invoke(null, new object[] { null, true });
                    _state = 1; _at = now + 6f;
                    return false;
                case 1:   // find the mod as a player would: its name in the list's search box
                    if (now < _at) return false;
                    foreach (var f in UnityEngine.Object.FindObjectsOfType<TMP_InputField>())
                        if (f.placeholder is TMP_Text ph && ph.text.StartsWith("Search")) { f.text = "Crazy"; Write("searched the list for 'Crazy'"); break; }
                    _state = 11; _at = now + 3f;
                    return false;
                case 11:
                    if (now < _at) return false;
                    var settings = SettingsButton();
                    Write(settings == null ? "no Settings button on a Crazy Terrain row" : "pressing Crazy Terrain's Settings");
                    if (settings != null) settings.onClick.Invoke();
                    _state = 2; _at = now + 2f;
                    return false;
                case 2:
                    if (now < _at) return false;
                    Write("the card:" + CardRows());
                    ScreenCapture.CaptureScreenshot(Png("card"));
                    _state = 3; _at = now + 2f;
                    return false;
                case 3:
                    if (now < _at) return false;
                    {
                        _mountainsBefore = Plugin.Mountains.Value;
                        var b = RowButton("Mountains");
                        if (b == null) { Write("no Mountains button on the card"); _state = 5; return false; }
                        b.onClick.Invoke();
                        string file = Line(Cfg, "Mountains =");
                        Write($"Mountains pressed: {_mountainsBefore} -> {Plugin.Mountains.Value}, button '{b.GetComponentInChildren<TMP_Text>(true)?.text}', file '{file}'");
                        // round to where it was (Off, Few, Some, Many)
                        for (int i = 0; i < 3; i++) b.onClick.Invoke();
                        Write($"pressed round again: {Plugin.Mountains.Value}, file '{Line(Cfg, "Mountains =")}'");
                    }
                    _state = 5; _at = now + 1f;
                    return false;
                case 5:
                    if (now < _at) return false;
                    AccessTools.Method(Mods, "Close")?.Invoke(null, null);
                    _state = 6; _at = now + 2f;
                    return false;
                case 6:   // the new-game screen: the menu window that shows our row
                    if (now < _at) return false;
                    {
                        var m = menuhandler.s;
                        var row = RowDropdown();
                        int found = -1;
                        for (int i = 0; i < m.menuWindows.Count && row != null; i++)
                        {
                            m.OpenMenuWindow(i);
                            if (row.gameObject.activeInHierarchy) { found = i; break; }
                            m.OpenMenuWindow(i);   // the same id again closes it
                        }
                        Write(found < 0 ? "no menu window shows the Crazy terrain row" + (row == null ? " (no row)" : "") : "the new-game screen is menu window " + found);
                    }
                    _state = 7; _at = now + 2f;
                    return false;
                case 7:
                    if (now < _at) return false;
                    Write("new-game rows: " + NewGameUi.Status());
                    ScreenCapture.CaptureScreenshot(Png("newgame"));
                    _state = 8; _at = now + 2f;
                    return false;
                case 8:
                    if (now < _at) return false;
                    {
                        _intensityBefore = Plugin.Intensity.Value;
                        var dd = RowDropdown();
                        if (dd != null)
                        {
                            dd.value = Array.IndexOf(Choices.Intensity.Names, "200%");
                            Write($"row picked '{dd.captionText.text}': config {Plugin.Intensity.Value}, file '{Line(Cfg, "CrazyTerrain =")}', next world {NewGameUi.Chosen()}");
                            dd.value = Math.Max(0, Array.IndexOf(Choices.Intensity.Names, _intensityBefore));
                            Write($"row back to '{dd.captionText.text}': config {Plugin.Intensity.Value}");
                        }
                    }
                    _state = 10; _at = now + 1f;
                    return false;
                case 10:
                    return now >= _at;
            }
            return false;
        }

        static string Line(string text, string start)
        {
            foreach (var l in text.Split('\n')) if (l.TrimStart().StartsWith(start)) return l.Trim();
            return "";
        }

        static TMP_Dropdown RowDropdown()
        {
            foreach (var dd in Resources.FindObjectsOfTypeAll<TMP_Dropdown>())
                if (dd != null && dd.name == "DropdownCrazyTerrain" && dd.gameObject.scene.IsValid()) return dd;
            return null;
        }

        /// The Settings button on the mods list's row that names Crazy Terrain, as a player sees it.
        static Button SettingsButton()
        {
            foreach (var b in UnityEngine.Object.FindObjectsOfType<Button>())
            {
                var t = b.GetComponentInChildren<TMP_Text>(true);
                if (t == null || t.text != "Settings") continue;
                for (var p = b.transform.parent; p != null; p = p.parent)
                {
                    bool ours = false;
                    foreach (var x in p.GetComponentsInChildren<TMP_Text>(true)) if (x.text.Contains("Crazy Terrain")) { ours = true; break; }
                    if (!ours) continue;
                    // the nearest ancestor holding our name: our row only when it holds a single Settings button
                    int n = 0;
                    foreach (var y in p.GetComponentsInChildren<Button>(true)) if (y.GetComponentInChildren<TMP_Text>(true)?.text == "Settings") n++;
                    return n == 1 ? b : null;
                }
            }
            return null;
        }

        static Transform Card()
        {
            foreach (var t in Resources.FindObjectsOfTypeAll<RectTransform>())
                if (t.name == "ModSettings" && t.gameObject.activeInHierarchy) return t;
            return null;
        }

        static string CardRows()
        {
            var card = Card();
            if (card == null) return " (no card open)";
            var sb = new StringBuilder();
            foreach (var t in card.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.StartsWith("Setting ") && !t.name.StartsWith("Section ") && t.name != "Title") continue;
                sb.Append("\n   ").Append(t.name).Append(" ::");
                foreach (var x in t.GetComponentsInChildren<TMP_Text>(true)) if (x.gameObject.activeInHierarchy && x.text.Length > 0) sb.Append(" | ").Append(x.text);
            }
            return sb.ToString();
        }

        static Button RowButton(string key)
        {
            var card = Card();
            if (card == null) return null;
            foreach (var t in card.GetComponentsInChildren<Transform>(true))
                if (t.name == "Setting " + key) return t.GetComponentInChildren<Button>(true);
            return null;
        }
    }
}
