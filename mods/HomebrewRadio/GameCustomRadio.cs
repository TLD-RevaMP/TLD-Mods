using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using HarmonyLib;
using HomebrewRadio.Core;
using UnityEngine;
using UnityEngine.Networking;

namespace HomebrewRadio
{
    /// The game's own Custom Radio station (decision 7).
    ///  - Off while Homebrew Radio is installed (our setting, not the game's: the game's saved settings are never
    ///    changed): its station stays silent, as with no music in its folder.
    ///  - On: it plays as the game made it, without its stutter. The game calls LoadRandomSong every frame while the
    ///    station has no song, and each call scans the whole folder tree and starts another load. Here the folder is read
    ///    on a worker thread (again only when it changes) and one song loads at a time.
    internal static class GameCustomRadio
    {
        private static readonly object Lock = new object();
        private static List<string> _files;
        private static string _scannedPath;
        private static DateTime _scannedStamp;
        private static volatile bool _scanning;
        private static bool _loading;
        private static volatile bool _reshuffle;
        private static int _current = -1;
        private static readonly List<int> NotYetPlayed = new List<int>();
        internal static int Calls, LoadsStarted, Scans;

        [HarmonyPatch(typeof(custommusicscript), nameof(custommusicscript.LoadRandomSong))]
        static class LoadRandomSongPatch
        {
            [HarmonyPrefix]
            static bool Prefix()
            {
                Calls++;
                try { if (Plugin.GameCustomRadio.Value) Next(); }
                catch (Exception e) { Plugin.Fault("the game's custom radio", e); }
                return false;   // never the game's own (its per-call folder scan)
            }
        }

        private static void Next()
        {
            if (_loading) return;
            string path = settingsscript.s != null ? settingsscript.s.S.SCustomRadioPath : null;
            if (string.IsNullOrEmpty(path)) return;
            List<string> files;
            lock (Lock) files = _scannedPath == path ? _files : null;
            if (files == null || (DateTime.UtcNow - _checkedAt).TotalSeconds > 30) Rescan(path);
            if (files == null || files.Count == 0) return;
            if (_reshuffle) { _reshuffle = false; NotYetPlayed.Clear(); }
            if (NotYetPlayed.Count == 0) for (int i = 0; i < files.Count; i++) NotYetPlayed.Add(i);
            if (files.Count > 1) NotYetPlayed.Remove(_current);
            if (NotYetPlayed.Count == 0) NotYetPlayed.Add(0);
            int k = UnityEngine.Random.Range(0, NotYetPlayed.Count);
            _current = NotYetPlayed[k];
            NotYetPlayed.RemoveAt(k);
            if (_current >= files.Count) { _current = -1; return; }
            Plugin.RunnerInstance.StartCoroutine(Load(files[_current]));
        }

        private static DateTime _checkedAt = DateTime.MinValue;

        /// Reads the folder on a worker thread: every file the game itself plays (its own extension list), subfolders too.
        private static void Rescan(string path)
        {
            _checkedAt = DateTime.UtcNow;
            if (_scanning) return;
            _scanning = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (!Directory.Exists(path)) { lock (Lock) { _files = new List<string>(); _scannedPath = path; } return; }
                    var stamp = Library.Stamp(path);
                    lock (Lock) if (_scannedPath == path && stamp == _scannedStamp && _files != null) return;
                    var list = new List<string>();
                    foreach (var f in Directory.GetFiles(path, "*", SearchOption.AllDirectories)) if (Formats.IsPlayable(f)) list.Add(f);   // the game's own list, but no tracker modules: Unity reports them 2^32 ms long
                    list.Sort(StringComparer.OrdinalIgnoreCase);
                    lock (Lock) { _files = list; _scannedPath = path; _scannedStamp = stamp; }
                    _reshuffle = true;
                    Scans++;
                }
                catch (Exception e) { Plugin.Log.LogWarning("the game's custom radio folder: " + e.Message); }
                finally { _scanning = false; }
            });
        }

        private static IEnumerator Load(string file)
        {
            _loading = true;
            LoadsStarted++;
            var dh = Player.Clips("file://" + file, file);   // tracker modules load whole (the game streamed them: they never played)
            using (var wr = new UnityWebRequest("file://" + file, "GET", dh, null))
            {
                yield return wr.SendWebRequest();
                AudioClip clip = null;
                if (wr.result == UnityWebRequest.Result.Success) { try { clip = dh.audioClip; } catch { } }
                _loading = false;
                var ch = Channel();
                if (clip == null || ch == null) { if (clip != null) UnityEngine.Object.Destroy(clip); yield break; }
                if (ch.currentClip != null) UnityEngine.Object.Destroy(ch.currentClip, 1f);
                ch.currentClip = clip;
                ch.cTime = 0f;
                ch.startTime = Time.time;
                ch.cMaxTime = clip.length;
            }
        }

        /// The game's custom station (AM in this build; found by its flag, not its place in the list).
        internal static mainscript.radioCH Channel()
        {
            var m = mainscript.s;
            if (m == null) return null;
            foreach (var list in new[] { m.radioChsAM, m.radioChs })
                if (list != null) foreach (var c in list) if (c != null && c.custom) return c;
            return null;
        }

        /// Turned off in the settings while it plays: its song stops.
        internal static void Tick()
        {
            if (Plugin.GameCustomRadio.Value) return;
            var ch = Channel();
            if (ch != null && ch.currentClip != null)
            {
                foreach (var r in UnityEngine.Object.FindObjectsOfType<radioscript>())
                    if (r.SC != null && r.SC.clip == ch.currentClip) { r.SC.Stop(); r.SC.clip = null; }
                UnityEngine.Object.Destroy(ch.currentClip, 1f);
                ch.currentClip = null;
            }
        }
    }
}
