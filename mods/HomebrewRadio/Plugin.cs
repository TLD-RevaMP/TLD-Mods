using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace HomebrewRadio
{
    /// Homebrew Radio: your own radio stations (PLAN.md).
    ///  - Stations are folders: every subfolder of Documents/TheLongDrive/HomebrewRadio is one, with its music, or a
    ///    playlist / link file naming an internet stream (Core/Library).
    ///  - Each station has its own frequency on the FM or AM dial of every radio, kept in this mod's settings and
    ///    changeable there (Stations, Core/Dial).
    ///  - Music stations play on every radio (Player); the game's own custom radio is off by default and loads without
    ///    its stutter when turned on (GameCustomRadio).
    [BepInPlugin(Guid, "Homebrew Radio", Version)]
    [BepInDependency("tldrevamp.core", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "tldrevamp.homebrewradio", Version = "0.1.0";

        internal static ManualLogSource Log;
        internal static ConfigFile Cfg;
        internal static ConfigEntry<string> RootFolder;
        internal static ConfigEntry<bool> Rescan;
        internal static ConfigEntry<KeyCode> SkipKey;
        internal static ConfigEntry<bool> GameCustomRadio;
        internal static ConfigEntry<bool> SameFiles;
        internal static ConfigEntry<bool> ShareTitles;
        internal static ConfigEntry<bool> ConverterOn;
        internal static ConfigEntry<bool> Verbose;
        internal static ConfigEntry<bool> FindStations;
        internal static ConfigEntry<KeyCode> BrowserKey;
        internal static MonoBehaviour RunnerInstance;

        /// Where the stations are: the setting, else next to the game's own CustomRadio folder (pathscript.path()).
        internal static string Root
        {
            get
            {
                var r = RootFolder.Value?.Trim();
                if (!string.IsNullOrEmpty(r)) return r;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "TheLongDrive", "HomebrewRadio");
            }
        }

        private void Awake()
        {
            Bundled.Install();
            Log = Logger;
            Cfg = Config;
            RootFolder = Config.Bind("General", "Folder", "",
                "The Homebrew Radio folder: every folder in it is a station. Empty: Documents/TheLongDrive/HomebrewRadio (made with a README on first start).");
            Rescan = Config.Bind("General", "Rescan", false, "Turn on to look at the folder again now (it turns itself off). The folder is also looked at every half minute.");
            FindStations = Config.Bind("General", "FindStations", false,
                "Turn on to open the station browser: search the public radio-browser.info directory and add internet stations (it turns itself off).");
            BrowserKey = Config.Bind("General", "FindStationsKey", KeyCode.None, "A key that opens the station browser in game (none by default).");
            SkipKey = Config.Bind("General", "SkipKey", KeyCode.PageDown, "Look at a radio's tuning knob on one of your stations and press this to skip to the next song.");
            GameCustomRadio = Config.Bind("General", "GameCustomRadio", false,
                "The game's own Custom Radio station (its one music folder, set in the game's settings). Off while Homebrew Radio is installed; on: it plays again, without its stutter.");
            SameFiles = Config.Bind("Multiplayer", "PlayWithSameFiles", true,
                "In multiplayer, play another player's music station in sync when you have the same files. Sends only a fingerprint of the song playing, never file names.");
            ShareTitles = Config.Bind("Multiplayer", "ShareWhatsPlaying", false,
                "Let other players see the title of the song your music station plays, even when they don't have it.");
            ConverterOn = Config.Bind("Formats", "Converter", false,
                "On: downloads ffmpeg once (about 80 MB, BtbN's LGPL build from GitHub, checked) to play m4a, aac, wma, opus and tracker (mod, xm, it, s3m) files (as copies in BepInEx/cache) and Ogg and AAC streams. Your music files are only read.");
            Verbose = Config.Bind("Debug", "Verbose", false, "Log every station change and every song.");

            Revamp.Init();
            new Harmony(Guid).PatchAll(typeof(Plugin).Assembly);
            // The game destroys BepInEx's manager object (this plugin's) once its scene loads: per-frame work runs on an
            // object of our own.
            var go = new GameObject("HomebrewRadioRunner") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            RunnerInstance = go.AddComponent<Runner>();
            Converter.Init();
            Browser.Toggle(false);   // made now, so its key works from the start
            Stations.Start();
            Log.LogInfo($"Homebrew Radio {Version}: stations in {Root}; TLD Revamp " + (Revamp.Found ? "API " + Revamp.Api : "not found (single player only)"));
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

    internal sealed class Runner : MonoBehaviour
    {
        private void Update()
        {
            long t0 = Cost.T0(), a0 = Cost.A0();
            try { UpdateNow(); } finally { Cost.Add(Cost.Runner, t0, a0); }
        }

        private void UpdateNow()
        {
            try { Stations.Tick(); Converter.Tick(); } catch (Exception e) { Plugin.Fault("stations", e); }
            if (Plugin.FindStations.Value) { Plugin.FindStations.Value = false; Browser.Toggle(true); }
            try { Session.Tick(); } catch (Exception e) { Plugin.Fault("session", e); }
            try { if (mainscript.s != null) { Player.Tick(); GameCustomRadio.Tick(); } } catch (Exception e) { Plugin.Fault("radios", e); }
        }
    }
}
