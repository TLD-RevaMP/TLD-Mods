using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using BepInEx.Configuration;
using HomebrewRadio.Core;
using UnityEngine;
using UnityEngine.Networking;

namespace HomebrewRadio
{
    /// The optional converter (decision 4). Off by default; turning it on in the settings is the player's yes to download
    /// ffmpeg: BtbN's LGPL Windows build from GitHub (about 80 MB), checked against that release's checksums, the same
    /// build the head unit offers (a copy the head unit already has is used instead). Then:
    ///  - music files the game can't play (m4a, wma, opus...) get Ogg Vorbis copies in BepInEx/cache/HomebrewRadio,
    ///    one at a time on a worker thread at low priority, and play like any other track; the originals are only read;
    ///  - Ogg and AAC internet streams are decoded through it (Core.StreamConnection).
    internal static class Converter
    {
        public const string FfmpegBase = "https://github.com/BtbN/FFmpeg-Builds/releases/latest/download/";
        public const string FfmpegZip = "ffmpeg-master-latest-win64-lgpl-shared.zip";

        internal static ConfigEntry<string> StatusEntry;
        private static string _ownDir, _headUnitExe, _cacheDir;
        private static bool _downloading;
        private static readonly ConcurrentQueue<string> Wanted = new ConcurrentQueue<string>();
        private static readonly ConcurrentDictionary<string, string> Done = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, string> Failed = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static Thread _worker;
        private static volatile string _status = "";
        private static volatile bool _changed;
        internal static int Converted, ConvertFailures;

        internal static string OwnExe => Path.Combine(_ownDir, "ffmpeg.exe");

        internal static void Init()
        {
            _ownDir = Path.Combine(BepInEx.Paths.ConfigPath, "HomebrewRadio", "ffmpeg");
            _headUnitExe = Path.Combine(BepInEx.Paths.ConfigPath, "HeadUnit", "ffmpeg", "ffmpeg.exe");
            _cacheDir = Path.Combine(BepInEx.Paths.CachePath, "HomebrewRadio");
            StatusEntry = Plugin.Cfg.Bind("Formats", "ConverterStatus", "", new ConfigDescription("What the converter is doing.", null,
                new ConfigurationManagerAttributes { ReadOnly = true }));
            Plugin.ConverterOn.SettingChanged += (_, __) => Apply();
            Apply();
        }

        /// The setting turned on or off: find or fetch ffmpeg, or stop using it.
        private static void Apply()
        {
            if (!Plugin.ConverterOn.Value) { Ffmpeg.Path = null; SetStatus("off: m4a, wma, opus and Ogg/AAC streams are skipped"); return; }
            var exe = File.Exists(OwnExe) ? OwnExe : File.Exists(_headUnitExe) ? _headUnitExe : null;
            if (exe != null) { Ffmpeg.Path = exe; SetStatus("ready (" + (exe == OwnExe ? "Homebrew Radio's" : "the head unit's") + " ffmpeg)"); Stations.Rescanned(); return; }
            if (!_downloading) Plugin.RunnerInstance.StartCoroutine(Download());
        }

        private static void SetStatus(string s) { _status = s; _changed = true; }

        /// Main thread: shows the status, picks up finished copies.
        internal static void Tick()
        {
            if (_changed) { _changed = false; if (StatusEntry.Value != _status) StatusEntry.Value = _status; }
        }

        /// The playable copy of a file the game can't open, or null (not converted (yet), or the converter is off).
        internal static string CopyOf(string original) => Ffmpeg.Available && Done.TryGetValue(original, out var c) && File.Exists(c) ? c : null;

        /// Queues the files of a station that need converting (when the converter is ready); finished ones are kept in the
        /// cache across starts, named by the original's path, size and time.
        internal static void Want(IEnumerable<string> originals)
        {
            if (!Ffmpeg.Available) return;
            foreach (var o in originals)
            {
                if (Done.ContainsKey(o) || Failed.ContainsKey(o)) continue;
                var c = CachePath(o);
                if (c != null && File.Exists(c)) { Done[o] = c; continue; }
                Wanted.Enqueue(o);
            }
            if (_worker == null && !Wanted.IsEmpty)
            {
                _worker = new Thread(Work) { IsBackground = true, Name = "HomebrewRadio converter", Priority = System.Threading.ThreadPriority.BelowNormal };
                _worker.Start();
            }
        }

        private static void Work()
        {
            while (true)
            {
                while (Wanted.TryDequeue(out var o))
                {
                    if (Done.ContainsKey(o) || !Ffmpeg.Available) continue;
                    var c = CachePath(o);
                    if (c == null) continue;
                    SetStatus("converting " + Path.GetFileName(o) + " (" + Wanted.Count + " more)");
                    string why;
                    try { Directory.CreateDirectory(Path.GetDirectoryName(c)); why = Ffmpeg.ConvertFile(o, c); }
                    catch (Exception e) { why = e.Message; }
                    if (why == null) { Done[o] = c; Converted++; Stations.Rescanned(); }
                    else { Failed[o] = why; ConvertFailures++; Plugin.Log.LogWarning("can't convert " + Path.GetFileName(o) + ": " + why); }
                }
                if (Ffmpeg.Available) SetStatus("ready; " + Converted + " converted" + (ConvertFailures > 0 ? ", " + ConvertFailures + " couldn't be" : ""));
                Thread.Sleep(500);
            }
        }

        private static string CachePath(string original)
        {
            try
            {
                var fi = new FileInfo(original);
                if (!fi.Exists) return null;
                string key = original + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
                using (var sha = SHA256.Create())
                {
                    var h = sha.ComputeHash(Encoding.UTF8.GetBytes(key));
                    var sb = new StringBuilder();
                    for (int i = 0; i < 12; i++) sb.Append(h[i].ToString("x2"));
                    return Path.Combine(_cacheDir, "converted", sb + ".ogg");
                }
            }
            catch { return null; }
        }

        /// ffmpeg from BtbN's GitHub releases: checksums first, the zip checked against them, its bin/ programs and
        /// libraries (not ffplay) unpacked into a folder made beside the final one, then moved into place.
        private static IEnumerator Download()
        {
            _downloading = true;
            try
            {
                string want = null;
                SetStatus("downloading ffmpeg's checksums...");
                using (var req = UnityWebRequest.Get(FfmpegBase + "checksums.sha256"))
                {
                    yield return req.SendWebRequest();
                    if (req.result == UnityWebRequest.Result.Success)
                        foreach (var line in req.downloadHandler.text.Split('\n'))
                        {
                            var p = line.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                            if (p.Length == 2 && p[1].TrimStart('*') == FfmpegZip) want = p[0].ToLowerInvariant();
                        }
                }
                if (want == null) { SetStatus("couldn't read ffmpeg's checksums: not downloaded (turn the converter off and on to try again)"); yield break; }
                byte[] data = null;
                using (var req = UnityWebRequest.Get(FfmpegBase + FfmpegZip))
                {
                    var op = req.SendWebRequest();
                    while (!op.isDone)
                    {
                        SetStatus($"downloading ffmpeg... {req.downloadedBytes / 1048576f:0} MB" + (req.downloadProgress > 0f ? $" ({Mathf.RoundToInt(req.downloadProgress * 100f)}%)" : ""));
                        yield return new WaitForSecondsRealtime(0.5f);
                    }
                    if (req.result != UnityWebRequest.Result.Success) { SetStatus("ffmpeg download failed: " + req.error); yield break; }
                    data = req.downloadHandler.data;
                }
                string hash;
                using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
                if (hash != want) { SetStatus("ffmpeg's download didn't match its checksum: thrown away"); yield break; }
                SetStatus("unpacking ffmpeg...");
                yield return null;
                string err = null;
                try
                {
                    string tmp = _ownDir + ".part";
                    if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                    Directory.CreateDirectory(tmp);
                    using (var zip = new System.IO.Compression.ZipArchive(new MemoryStream(data)))
                        foreach (var e in zip.Entries)
                        {
                            var parts = e.FullName.Split('/');
                            if (parts.Length != 3 || parts[1] != "bin" || parts[2].Length == 0 || parts[2] == "ffplay.exe") continue;
                            if (!parts[2].EndsWith(".exe") && !parts[2].EndsWith(".dll")) continue;
                            using (var src = e.Open()) using (var dst = File.Create(Path.Combine(tmp, parts[2]))) src.CopyTo(dst);
                        }
                    if (!File.Exists(Path.Combine(tmp, "ffmpeg.exe"))) err = "ffmpeg's download has no ffmpeg.exe";
                    else
                    {
                        if (Directory.Exists(_ownDir)) Directory.Delete(_ownDir, true);
                        Directory.CreateDirectory(Path.GetDirectoryName(_ownDir));
                        Directory.Move(tmp, _ownDir);
                    }
                }
                catch (Exception e) { err = "ffmpeg couldn't be unpacked: " + e.Message; }
                if (err != null) { SetStatus(err); yield break; }
                Plugin.Log.LogInfo($"ffmpeg downloaded and checked (sha256 {want.Substring(0, 12)})");
                if (Plugin.ConverterOn.Value) { Ffmpeg.Path = OwnExe; SetStatus("ready"); Stations.Rescanned(); }
            }
            finally { _downloading = false; }
        }
    }
}
