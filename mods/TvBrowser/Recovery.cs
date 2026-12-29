using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace TvBrowser
{
    /// What to do when the browser closed by itself. Pure, unit tested.
    internal sealed class Recovery
    {
        public enum Step { Again, WithoutGraphicsCard, Replace, GiveUp }
        /// How its files are: as they were unpacked, damaged (or missing), or not known (unpacked by a version of the mod
        /// before 0.5.2, which kept no list of them).
        public enum Files { Whole, Damaged, Unknown }

        /// One that ran this long worked: it is just started again. (Seconds.)
        public const float LongRun = 120f;
        /// Another close this soon after such a restart counts as not working after all.
        public const float Soon = 600f;

        /// Pages are drawn without the graphics card, until the game closes.
        public bool NoGraphicsCard;
        /// The browser was downloaded anew (once in a game, so that a broken one isn't downloaded over and over).
        public bool Replaced;
        private float _againAt = float.NegativeInfinity;

        public Step Next(Files files, float ranFor, float now)
        {
            if (files == Files.Damaged) return Replace();
            if (ranFor >= LongRun && now - _againAt > Soon) { _againAt = now; return Step.Again; }
            if (!NoGraphicsCard) { NoGraphicsCard = true; return Step.WithoutGraphicsCard; }
            return files == Files.Unknown ? Replace() : Step.GiveUp;
        }

        private Step Replace()
        {
            if (Replaced) return Step.GiveUp;
            Replaced = true;
            return Step.Replace;
        }

        /// The player asks for another try: everything may be tried again but the download.
        public void Retry() { NoGraphicsCard = false; _againAt = float.NegativeInfinity; }

        // ------------------------------------------------------------------ its exit code

        /// Windows' exit code in words, for the player and the log.
        public static string Exit(int code)
        {
            string hex = "0x" + unchecked((uint)code).ToString("X8");
            switch (unchecked((uint)code))
            {
                case 0: return "it closed normally (exit code 0)";
                case 1: return "it couldn't set itself up, or was ended by another program (exit code 1)";
                case 2: return "it couldn't reach the game (exit code 2)";
                case 0xC0000005: return "it crashed (exit code " + hex + ")";
                case 0x80000003: return "it stopped itself after an error (exit code " + hex + ")";
                case 0xC0000409: return "it crashed (exit code " + hex + ")";
                case 0xC000001D: return "this processor lacks something it needs (exit code " + hex + ")";
                case 0xC0000022: return "Windows or an antivirus denied it access (exit code " + hex + ")";
                case 0xC0000135: return "one of its files is missing (exit code " + hex + ")";
                case 0xC0000139: return "one of its files doesn't fit the others (exit code " + hex + ")";
                case 0xC0000142: return "one of its files couldn't start (exit code " + hex + ")";
                case 0xC000007B: return "one of its files is damaged (exit code " + hex + ")";
                case 0xC0000428: return "Windows refused one of its files (exit code " + hex + ")";
                case 0xC0000017:
                case 0xE0000008: return "the computer ran out of memory (exit code " + hex + ")";
                default: return "exit code " + (code >= 0 && code < 65536 ? code.ToString() : hex);
            }
        }

        // ------------------------------------------------------------------ its own log

        /// The last lines of the browser's log, for the game's: no web addresses past their site, no user names in paths.
        public static List<string> Tail(string text, int lines)
        {
            var all = new List<string>();
            foreach (var l in text.Split('\n'))
            {
                string s = l.Trim();
                if (s.Length == 0) continue;
                s = Clean(s);
                all.Add(s.Length > 300 ? s.Substring(0, 300) + "..." : s);
            }
            if (all.Count > lines) all.RemoveRange(0, all.Count - lines);
            return all;
        }

        /// Chromium's graphics process couldn't load its files or was denied them: its sandbox has no right to read the
        /// browser's folder (SandboxAccess). In words, or null.
        public static string GraphicsPart(IEnumerable<string> tail)
        {
            foreach (var l in tail)
                if (l.Contains("GPU process exited") && (l.Contains("exit_code=-1073741515") || l.Contains("exit_code=-1073741790")))
                    return "Windows didn't let its graphics part read the browser's folder";
            return null;
        }

        internal static string Clean(string s)
        {
            s = Regex.Replace(s, @"(https?://)(?:[^\s/@""']*@)?([^\s/?#""']+)[^\s""']*", "$1$2/...");
            s = Regex.Replace(s, @"([A-Za-z]:[\\/]+(?:Users|users)[\\/]+)[^\\/""']+", "$1...");
            return Regex.Replace(s, @"(/home/)[^/\s""']+", "$1...");
        }

        // ------------------------------------------------------------------ its files

        /// The list of the browser's files, kept next to them when they are unpacked: a line each, "sha256 size path".
        public const string ListName = "files.txt";

        public static string Line(string rel, long size, byte[] sha) =>
            BitConverter.ToString(sha).Replace("-", "").ToLowerInvariant() + " " + size + " " + rel.Replace('\\', '/');

        /// The files under `dir` against the list there. `needed`: what must be there in any case (a list or not).
        /// Not `thorough`: only that they are there with their sizes (quick: before every start). `what`: the first one wrong.
        public static Files Check(string dir, IEnumerable<string> needed, bool thorough, out string what)
        {
            what = null;
            foreach (var rel in needed)
            {
                var f = new FileInfo(Path.Combine(dir, rel));
                if (!f.Exists) { what = rel + " is missing"; return Files.Damaged; }
                if (f.Length == 0) { what = rel + " is empty"; return Files.Damaged; }
            }
            string list = Path.Combine(dir, ListName);
            if (!File.Exists(list)) return Files.Unknown;
            var listed = new HashSet<string>();
            foreach (var line in File.ReadAllLines(list))
            {
                var p = line.Split(new[] { ' ' }, 3);
                if (p.Length != 3 || p[0].Length != 64 || !long.TryParse(p[1], out long size)) return Files.Unknown;
                listed.Add(p[2]);
                var f = new FileInfo(Path.Combine(dir, p[2]));
                if (!f.Exists) { what = p[2] + " is missing"; return Files.Damaged; }
                if (f.Length != size) { what = p[2] + " has the wrong size"; return Files.Damaged; }
                if (!thorough) continue;
                using (var sha = SHA256.Create())
                using (var s = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20))
                    if (Line(p[2], size, sha.ComputeHash(s)) != line) { what = p[2] + " was changed"; return Files.Damaged; }
            }
            foreach (var rel in needed) if (!listed.Contains(rel)) return Files.Unknown;
            return Files.Whole;
        }
    }
}
