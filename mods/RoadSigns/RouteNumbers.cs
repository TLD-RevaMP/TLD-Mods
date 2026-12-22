using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using HarmonyLib;
using TLDRevamp.Multiplayer;
using UnityEngine;

namespace RoadSigns
{
    /// Route numbers: the main road is 1, every other route gets the next number when its first sign is made (asked for
    /// 2026-12-20: numbered when a sign first shows it; saved per save).
    ///
    /// Who decides: alone or hosting, this machine; in someone else's session, the host. A joiner whose sign needs a
    /// route it has no number for asks the host ("ask"), the host gives it the next one and tells everyone ("num"); a
    /// player who joins gets the host's whole table ("table", in parts). A joiner's sign waits for its number.
    ///
    /// Saving: beside the save, `<save>.roadsigns` (lines "a b number"; the first "next N"), written when the game saves
    /// (alone or hosting), moved along with the autosaves, read when a save is read. A new game starts empty. Without
    /// this mod the file is ignored.
    [HarmonyPatch]
    public static class RouteNumbers
    {
        public const string Ext = ".roadsigns";
        static readonly Dictionary<(long, long), int> Table = new Dictionary<(long, long), int>();
        static int _next = 2;
        /// Read from a save, used when its world starts.
        static Dictionary<(long, long), int> _fromSave; static int _fromSaveNext;
        static bool _saveRead;
        static readonly Dictionary<(long, long), float> Asked = new Dictionary<(long, long), float>();
        static readonly Queue<(long, long, int)> ToSend = new Queue<(long, long, int)>();
        static float _sendAt;
        public static long Assigned, AskedCount, Received, Written, Read;

        public static int Count => Table.Count;

        /// For other mods (the Head Unit's map reads it by reflection, so neither needs the other): changes whenever a
        /// number is given, received or the table is cleared; Snapshot is every route's identity and number as
        /// (a, b, number) triples, the route's identity being its smallest link (RoadAtlas dot ids a < b).
        public static int Version { get; private set; }
        public static long[] Snapshot()
        {
            var a = new long[Table.Count * 3]; int i = 0;
            foreach (var kv in Table) { a[i++] = kv.Key.Item1; a[i++] = kv.Key.Item2; a[i++] = kv.Value; }
            return a;
        }
        static bool Decides => !MpApi.InSession || MpApi.IsHost;

        public static void Init()
        {
            MpApi.OnEvent(Plugin.Mod, "ask", e =>
            {
                if (!MpApi.IsHost) return;
                long a = e.Data.Long(), b = e.Data.Long();
                if (e.Data.Bad) return;
                Assign((a, b));
            });
            MpApi.OnEvent(Plugin.Mod, "num", e =>
            {
                long a = e.Data.Long(), b = e.Data.Long(); int n = e.Data.Int();
                if (e.Data.Bad || MpApi.IsHost) return;
                Table[(a, b)] = n; if (n >= _next) _next = n + 1; Received++; Version++;
            });
            MpApi.OnEvent(Plugin.Mod, "table", e =>
            {
                if (MpApi.IsHost) return;
                int count = e.Data.VarInt();
                for (int i = 0; i < count && !e.Data.Bad; i++)
                {
                    long a = e.Data.Long(), b = e.Data.Long(); int n = e.Data.Int();
                    if (e.Data.Bad) break;
                    Table[(a, b)] = n; if (n >= _next) _next = n + 1; Received++;
                }
                Version++;
            });
            MpApi.SessionStarted += () => { if (!MpApi.IsHost) { Table.Clear(); _next = 2; Asked.Clear(); Version++; } };
            MpApi.PlayerJoined += p => { if (MpApi.IsHost) foreach (var kv in Table) ToSend.Enqueue((kv.Key.Item1, kv.Key.Item2, kv.Value)); };
        }

        /// A world starts (the game's map start: a new game, or a save just read): a save's table, or none for a new
        /// game. A joiner keeps what the host sends.
        [HarmonyPatch(typeof(mapSettingScript), nameof(mapSettingScript.FStart))]
        [HarmonyPrefix]
        static void WorldStarts(bool _newGame)
        {
            if (MpApi.InSession && !MpApi.IsHost) return;
            Table.Clear(); _next = 2; Asked.Clear();
            if (!_newGame && _saveRead && _fromSave != null) { foreach (var kv in _fromSave) Table[kv.Key] = kv.Value; _next = Math.Max(2, _fromSaveNext); }
            Version++;
            _fromSave = null; _saveRead = false;
        }

        /// Route `id`'s number, or 0 while a joiner waits for the host's.
        public static int Get((long, long) id)
        {
            if (Table.TryGetValue(id, out int n)) return n;
            if (Decides) return Assign(id);
            float now = Time.realtimeSinceStartup;
            if (!Asked.TryGetValue(id, out float at) || now - at > 5f)
            {
                Asked[id] = now; AskedCount++;
                MpApi.SendEvent(Plugin.Mod, "ask", w => { w.Long(id.Item1); w.Long(id.Item2); }, EventTarget.Host);
            }
            return 0;
        }

        static int Assign((long, long) id)
        {
            if (Table.TryGetValue(id, out int n)) { if (MpApi.InSession) ToSend.Enqueue((id.Item1, id.Item2, n)); return n; }
            n = _next++;
            Table[id] = n; Assigned++; Version++;
            if (MpApi.InSession) MpApi.SendEvent(Plugin.Mod, "num", w => { w.Long(id.Item1); w.Long(id.Item2); w.Int(n); }, EventTarget.Others);
            return n;
        }

        /// Every frame: the host's table to a player who joined, in parts of 40 numbers, 10 parts a second at most.
        public static void Tick()
        {
            if (ToSend.Count == 0 || !MpApi.InSession || !MpApi.IsHost || Time.realtimeSinceStartup < _sendAt) return;
            _sendAt = Time.realtimeSinceStartup + 0.1f;
            var part = new List<(long, long, int)>();
            while (part.Count < 40 && ToSend.Count > 0) part.Add(ToSend.Dequeue());
            MpApi.SendEvent(Plugin.Mod, "table", w => { w.VarInt(part.Count); foreach (var p in part) { w.Long(p.Item1); w.Long(p.Item2); w.Int(p.Item3); } }, EventTarget.Others);
        }

        // ------------------------------------------------------------------ the side file

        static string Text()
        {
            var sb = new StringBuilder("next " + _next.ToString(CultureInfo.InvariantCulture) + "\n");
            foreach (var kv in Table) sb.Append(kv.Key.Item1.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(kv.Key.Item2.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(kv.Value.ToString(CultureInfo.InvariantCulture)).Append('\n');
            return sb.ToString();
        }

        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.Save), new[] { typeof(savedata), typeof(Texture2D), typeof(string), typeof(bool) })]
        [HarmonyPostfix]
        static void AfterSave(string _text, bool __runOriginal)
        {
            if (!__runOriginal || !Decides) return;
            try
            {
                string path = pathscript.SaveDataName(pathscript.UnDuckStringBecauseItIsDuckedByDefault(_text)) + Ext;
                if (Table.Count == 0) { if (File.Exists(path)) File.Delete(path); return; }
                File.WriteAllText(path, Text());
                Written++;
            }
            catch (Exception e) { Plugin.Log.LogError("save: " + Ext + " not written: " + e.Message); }
        }

        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.ReadSave))]
        [HarmonyPostfix]
        static void AfterReadSave(string _name)
        {
            _saveRead = true; _fromSave = null; _fromSaveNext = 2;
            try
            {
                string path = _name + Ext;
                if (!File.Exists(path)) return;
                var t = new Dictionary<(long, long), int>(); int next = 2;
                foreach (var line in File.ReadAllLines(path))
                {
                    var f = line.Split(' ');
                    if (f.Length == 2 && f[0] == "next" && int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int nx)) next = nx;
                    else if (f.Length == 3 && long.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long a)
                             && long.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long b)
                             && int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)) { t[(a, b)] = n; if (n >= next) next = n + 1; }
                }
                _fromSave = t; _fromSaveNext = next; Read++;
            }
            catch (Exception e) { Plugin.Log.LogError("load: " + Ext + " not read: " + e.Message); }
        }

        /// The game's autosave rotation (1 → 2 → 3) moves our side files the same way.
        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.AutoSave))]
        [HarmonyPrefix, HarmonyPriority(Priority.Last)]
        static void RotateWithAutosaves(bool __runOriginal)
        {
            if (!__runOriginal) return;
            try
            {
                string d1 = pathscript.SaveDataName(pathscript.autosaveName1), d2 = pathscript.SaveDataName(pathscript.autosaveName2), d3 = pathscript.SaveDataName(pathscript.autosaveName3);
                if (!File.Exists(d1)) return;
                if (File.Exists(d3) && File.Exists(d2)) Del(d3 + Ext);
                if (File.Exists(d2)) { Del(d3 + Ext); Mv(d2 + Ext, d3 + Ext); }
                Del(d2 + Ext); Mv(d1 + Ext, d2 + Ext);
            }
            catch (Exception e) { Plugin.Log.LogWarning("autosave rotation of " + Ext + ": " + e.Message); }
        }
        static void Del(string p) { if (File.Exists(p)) File.Delete(p); }
        static void Mv(string a, string b) { if (File.Exists(a)) File.Move(a, b); }

        /// The table as it is (the warm-up's made-up sign takes numbers: Restore gives them back).
        internal static (int next, long assigned, List<(long, long)> keys) Mark() => (_next, Assigned, new List<(long, long)>(Table.Keys));
        internal static void Restore((int next, long assigned, List<(long, long)> keys) m)
        {
            var keep = new HashSet<(long, long)>(m.keys);
            var drop = new List<(long, long)>();
            foreach (var k in Table.Keys) if (!keep.Contains(k)) drop.Add(k);
            foreach (var k in drop) Table.Remove(k);
            _next = m.next; Assigned = m.assigned; Asked.Clear(); Version++;
        }

        /// For the probe: the table's size and counters.
        public static string Describe() => $"{{\"routes\":{Table.Count},\"next\":{_next},\"assigned\":{Assigned},\"asked\":{AskedCount},\"received\":{Received},\"written\":{Written},\"read\":{Read},\"decides\":{(Decides ? "true" : "false")}}}";
    }
}
