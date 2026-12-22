using System;
using System.Runtime.CompilerServices;
using TLDRevamp.Multiplayer;
using UnityEngine;

namespace HomebrewRadio
{
    /// The session side of Session.cs, on TLD Revamp's shared objects: every player shares one "dial" object (no model,
    /// no position) whose record is that player's dial (Core.Wire.WriteDial). Copies on the other machines hand the
    /// record to Session.Records under the owner's player id. Only touched when TLD Revamp is installed (Revamp.cs).
    internal static class Net
    {
        // object-typed: loading this class must not need TLD Revamp's types (the mod runs without it)
        private static object _type, _mine;
        private static GameObject _mineGo;
        private static float _sharedAt;
        internal static int Reshares;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Register(ModInfo mod)
        {
            _type = MpApi.RegisterType(mod, new DialType());
            MpApi.SessionEnded += () => { _mine = null; if (_mineGo != null) UnityEngine.Object.Destroy(_mineGo); _mineGo = null; };
        }

        /// Our record changed (Session.Publish): share our dial object the first time, else send the new record.
        internal static void MineChanged(bool changed)
        {
            if (!Revamp.Found || _type == null) return;
            try { MineChangedNow(changed); } catch (Exception e) { Plugin.Fault("session dial", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void MineChangedNow(bool changed)
        {
            if (!MpApi.InSession) return;
            var mine = _mine as SharedObject;
            if (mine == null || mine.Removed || _mineGo == null)
            {
                _mineGo = new GameObject("HomebrewRadio dial (mine)") { hideFlags = HideFlags.HideAndDontSave };
                UnityEngine.Object.DontDestroyOnLoad(_mineGo);
                _mine = MpApi.Share((SharedType)_type, _mineGo);
                _sharedAt = Time.realtimeSinceStartup;
                return;
            }
            // WORKAROUND, remove once RevaMP sends a joiner's pending shares after the host lets it in (being fixed by
            // the join-error-messages work, reported 2026-12-20): a share sent before that is lost (RevaMP dev b558d01:
            // the object stays pending, id 0, and is never sent again), so after 10 s without an id, share it again
            if (mine.Id == 0)
            {
                if (Time.realtimeSinceStartup - _sharedAt < 10f) return;
                mine.Remove();
                if (_mineGo != null) UnityEngine.Object.Destroy(_mineGo);
                _mine = null; _mineGo = null; Reshares++;
                MineChangedNow(true);
                return;
            }
            if (changed) mine.RecordChanged();
        }

        /// A dial object's GameObject keeps its latest record; Session reads them by owner each second.
        internal sealed class Holder : MonoBehaviour { public byte[] Record; }

        /// Every copy of another player's dial: its owner and record (called by Session once a second).
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Collect()
        {
            if (_type == null) return;
            var seen = new System.Collections.Generic.HashSet<int> { MpApi.MyPlayerId };
            foreach (var o in MpApi.Objects)
            {
                if (o == null || o.Removed || !ReferenceEquals(o.Type, _type) || o.IsMine || o.GameObject == null) continue;
                var h = o.GameObject.GetComponent<Holder>();
                if (h?.Record == null) continue;
                Session.Records[o.Owner] = h.Record;
                seen.Add(o.Owner);
            }
            foreach (var k in new System.Collections.Generic.List<int>(Session.Records.Keys)) if (!seen.Contains(k)) Session.Records.Remove(k);
        }

        /// For the probe: our dial object and every dial copy here, and the records Session holds.
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string Describe()
        {
            var sb = new System.Text.StringBuilder();
            var mine = _mine as SharedObject;
            sb.Append("{\"inSession\":").Append(MpApi.InSession ? "true" : "false").Append(",\"me\":").Append(MpApi.MyPlayerId)
              .Append(",\"mine\":").Append(mine == null ? "null" : "{\"id\":" + mine.Id + ",\"owner\":" + mine.Owner + ",\"removed\":" + (mine.Removed ? "true" : "false") + "}")
              .Append(",\"myRecord\":").Append(Session.MyRecord().Length).Append(",\"objects\":[");
            bool first = true;
            foreach (var o in MpApi.Objects)
            {
                if (o == null || !ReferenceEquals(o.Type, _type)) continue;
                if (!first) sb.Append(','); first = false;
                var h = o.GameObject != null ? o.GameObject.GetComponent<Holder>() : null;
                sb.Append("{\"id\":").Append(o.Id).Append(",\"owner\":").Append(o.Owner).Append(",\"mine\":").Append(o.IsMine ? "true" : "false")
                  .Append(",\"go\":").Append(o.GameObject != null ? "true" : "false").Append(",\"record\":").Append(h?.Record?.Length ?? -1).Append('}');
            }
            sb.Append("],\"records\":{");
            first = true;
            foreach (var kv in Session.Records) { if (!first) sb.Append(','); first = false; sb.Append('"').Append(kv.Key).Append("\":").Append(kv.Value?.Length ?? -1); }
            sb.Append("},\"others\":").Append(Session.Others.Count).Append('}');
            return sb.ToString();
        }

        internal sealed class DialType : SharedType
        {
            public override string Name => "dial";
            public override bool AllowTakeOver => false;
            public override int MaxRecordBytes => 8192;

            public override GameObject Create(RecordReader record, Vector3 position, Quaternion rotation)
            {
                var go = new GameObject("HomebrewRadio dial (copy)") { hideFlags = HideFlags.HideAndDontSave };
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.AddComponent<Holder>();
                Read(go, record);
                return go;
            }

            public override void Write(GameObject obj, RecordWriter record) => record.Bytes(Session.MyRecord());

            public override void Read(GameObject obj, RecordReader record)
            {
                var b = record.Bytes(8192);
                if (!record.IsValid || obj == null) return;
                var h = obj.GetComponent<Holder>() ?? obj.AddComponent<Holder>();
                h.Record = b;
            }
        }
    }
}
