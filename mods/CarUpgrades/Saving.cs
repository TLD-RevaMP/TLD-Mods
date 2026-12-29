using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization.Formatters.Binary;
using HarmonyLib;

namespace CarUpgrades
{
    /// Decision 6: the mod's own items (intakes, coilovers, diffs, the diff lock switch) never reach the game's save file,
    /// so a world saved with them loads clean without the mod: no "error" objects, no dangling slots.
    ///  - Saving: the game writes a deep copy of its world (`new savedata(savedatascript.s.data)` → SaveToData → file).
    ///    After SaveToData filled that copy, every record of ours leaves it: the item records, every per-type record with
    ///    the same save id (condition, tanks, usables, attach links...), the entries in containers' lists (physLocks), and
    ///    the player's inventory slots and held item. They go into `<save>.carupgrades` beside the save (binary, the
    ///    game's own record types), moved along with the autosaves. The live world is never touched.
    ///  - Loading: right after the game read a save into savedatascript.s.data and before it builds anything, the side
    ///    file's records go back in, container and inventory entries restored. They keep their save ids; a world played and
    ///    saved without the mod can have given some of them to new objects, and those parts get a new id.
    ///  - Without the mod: the side file is ignored; the save has no trace of the items.
    /// Single player and the host only: a joiner never writes the world.
    [HarmonyPatch]
    internal static class Saving
    {
        const string Ext = ".carupgrades";
        const int Version = 1;
        internal static long Written, Read, ItemsOut, ItemsIn;

        [Serializable]
        sealed class Side
        {
            public int Version;
            public Dictionary<string, ArrayList> Lists = new Dictionary<string, ArrayList>();
            public List<Stored> Stored = new List<Stored>();
            public List<Inv> Inventory = new List<Inv>();
            public uint Held; public bool HeldRight;
        }

        [Serializable]
        sealed class Inv { public int Slot; public uint Id; }

        [Serializable]
        sealed class Stored { public uint Container; public int Ind; public uint Id; public vector3 Pos; public vector3 Rot; }

        static Side _pending;

        static IEnumerable<FieldInfo> ListFields() => typeof(itemDataClass).GetFields(BindingFlags.Public | BindingFlags.Instance)
            .Where(f => f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(List<>));

        static uint IdOf(object rec) => rec is iid a ? a.id : rec is iid2 b ? b.id : 0u;

        // ------------------------------------------------------------------ out of the copy being written

        [HarmonyPatch(typeof(savedatascript), nameof(savedatascript.SaveToData))]
        [HarmonyPostfix]
        static void AfterSaveToData(savedata _data)
        {
            _pending = null;
            try
            {
                if (_data == null || savedatascript.s == null || ReferenceEquals(_data, savedatascript.s.data) || _data.itemData == null) return;
                var ours = new HashSet<uint>(_data.itemData.items.Where(i => Items.IsOurs(i.prefabID)).Select(i => i.id));
                if (ours.Count == 0) return;
                var side = new Side { Version = Version };
                foreach (var f in ListFields())
                {
                    if (f.Name == nameof(itemDataClass.physLocks)) continue;
                    var list = (IList)f.GetValue(_data.itemData); if (list == null) continue;
                    var moved = new ArrayList();
                    for (int i = list.Count - 1; i >= 0; i--)
                        if (ours.Contains(IdOf(list[i]))) { moved.Insert(0, list[i]); list.RemoveAt(i); }
                    if (moved.Count > 0) side.Lists[f.Name] = moved;
                }
                foreach (var pl in _data.itemData.physLocks)
                {
                    if (pl?.IDs == null || !pl.IDs.Any(ours.Contains)) continue;
                    var ids = new List<uint>(); var ps = new List<vector3>(); var rs = new List<vector3>();
                    for (int k = 0; k < pl.IDs.Length; k++)
                    {
                        if (ours.Contains(pl.IDs[k])) { side.Stored.Add(new Stored { Container = pl.id, Ind = pl.ind, Id = pl.IDs[k], Pos = pl.poss[k], Rot = pl.rots[k] }); continue; }
                        ids.Add(pl.IDs[k]); ps.Add(pl.poss[k]); rs.Add(pl.rots[k]);
                    }
                    pl.IDs = ids.ToArray(); pl.poss = ps.ToArray(); pl.rots = rs.ToArray();
                }
                var p = _data.player;
                if (p != null)
                {
                    if (p.inventory != null)
                        for (int k = 0; k < p.inventory.Length; k++)
                            if (ours.Contains(p.inventory[k])) { side.Inventory.Add(new Inv { Slot = k, Id = p.inventory[k] }); p.inventory[k] = 0; }
                    if (p.heldItem && ours.Contains(p.heldItemID)) { side.Held = p.heldItemID; side.HeldRight = p.heldItemRightHand; p.heldItem = false; p.heldItemID = 0; }
                }
                _pending = side; ItemsOut += ours.Count;
            }
            catch (Exception e) { Plugin.Log.LogError("save: our items could not be moved out of the save (they stay in it): " + e); _pending = null; }
        }

        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.Save), new[] { typeof(savedata), typeof(UnityEngine.Texture2D), typeof(string), typeof(bool) })]
        [HarmonyPostfix]
        static void AfterSave(string _text, bool __runOriginal)
        {
            if (!__runOriginal || !Revamp.IsHost) { _pending = null; return; }
            try
            {
                string path = pathscript.SaveDataName(pathscript.UnDuckStringBecauseItIsDuckedByDefault(_text)) + Ext;
                if (_pending == null) { if (File.Exists(path)) File.Delete(path); return; }
                using (var fs = new FileStream(path, FileMode.Create)) new BinaryFormatter().Serialize(fs, _pending);
                Written++;
            }
            catch (Exception e) { Plugin.Log.LogError("save: " + Ext + " not written: " + e); }
            finally { _pending = null; }
        }

        // ------------------------------------------------------------------ back in when a save is read

        [HarmonyPatch(typeof(newSaveScreenScript), nameof(newSaveScreenScript.ReadSave))]
        [HarmonyPostfix]
        static void AfterReadSave(string _name)
        {
            try
            {
                var data = savedatascript.s != null ? savedatascript.s.data : null;
                string path = _name + Ext;
                if (data == null || data.itemData == null || !File.Exists(path)) return;
                Side side;
                using (var fs = new FileStream(path, FileMode.Open)) side = (Side)new BinaryFormatter().Deserialize(fs);
                if (side == null || side.Version != Version) { Plugin.Log.LogWarning(Ext + ": unknown version, ignored"); return; }
                var taken = new HashSet<uint>(data.itemData.items.Select(i => i.id));
                var renamed = new Dictionary<uint, uint>();
                if (side.Lists.TryGetValue(nameof(itemDataClass.items), out var its))
                {
                    uint last = data.lastID;
                    foreach (var id in taken) last = Math.Max(last, id);
                    foreach (save_item i in its) last = Math.Max(last, i.id);
                    foreach (save_item i in its) if (taken.Contains(i.id)) renamed[i.id] = ++last;
                    data.lastID = last;
                }
                uint Now(uint id) => renamed.TryGetValue(id, out var n) ? n : id;
                if (renamed.Count > 0) Plugin.Log.LogInfo(Ext + ": " + renamed.Count + " item(s) got a new save id (theirs is taken)");
                foreach (var f in ListFields())
                {
                    if (!side.Lists.TryGetValue(f.Name, out var moved)) continue;
                    var list = (IList)f.GetValue(data.itemData);
                    foreach (var rec in moved)
                    {
                        if (rec is iid a) a.id = Now(a.id); else if (rec is iid2 b) b.id = Now(b.id);
                        list.Add(rec);
                    }
                }
                foreach (var s in side.Stored)
                {
                    var pl = data.itemData.physLocks.FirstOrDefault(x => x.id == s.Container && x.ind == s.Ind);
                    if (pl == null) continue;   // the container is gone: the item stays at its own saved spot
                    pl.IDs = (pl.IDs ?? new uint[0]).Concat(new[] { Now(s.Id) }).ToArray();
                    pl.poss = (pl.poss ?? new vector3[0]).Concat(new[] { s.Pos }).ToArray();
                    pl.rots = (pl.rots ?? new vector3[0]).Concat(new[] { s.Rot }).ToArray();
                }
                var p = data.player;
                if (p != null)
                {
                    foreach (var v in side.Inventory)
                        if (p.inventory != null && v.Slot < p.inventory.Length && p.inventory[v.Slot] == 0) p.inventory[v.Slot] = Now(v.Id);
                    if (side.Held != 0 && !p.heldItem) { p.heldItem = true; p.heldItemID = Now(side.Held); p.heldItemRightHand = side.HeldRight; }
                }
                Read++; ItemsIn += its != null ? its.Count : 0;
                Plugin.Log.LogInfo(Ext + ": " + (its != null ? its.Count : 0) + " item(s) back in the world");
            }
            catch (Exception e) { Plugin.Log.LogError("load: " + Ext + " not read: " + e); }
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
    }
}
