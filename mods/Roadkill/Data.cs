using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Roadkill
{
    /// Each item's splats as RevaMP object data (API 7): saved with the world (`<save>.moddata`), kept with the item when
    /// a part moves to another car, and given back when the item is built (Received). A change is written once a frame at
    /// most (MarkDirty → Tick), only where the item is run (SetObjectData refuses another player's copy).
    ///
    /// The first byte says what it is: 1 a car's or part's splats (below), 2 a body's blood (Bodies).
    /// Format 1: version byte, count byte, then per splat 18 bytes: position (3 floats, item space), direction (3 sbytes,
    /// ×127), size (cm), roll, variant.
    internal static class Data
    {
        private const byte Format = 1;
        private static readonly HashSet<GameObject> Dirty = new HashSet<GameObject>();
        internal static long Written, Read, Skipped;

        internal static void MarkDirty(GameObject item) { if (item != null) Dirty.Add(item); }

        internal static void Tick()
        {
            if (Dirty.Count == 0) return;
            var items = new List<GameObject>(Dirty);
            Dirty.Clear();
            foreach (var item in items)
            {
                if (item == null) continue;
                var bytes = Bodies.IsBody(item) ? Bodies.Encode(item) : Encode(Splats.SpecsOf(item));
                if (Revamp.SetData(item, bytes)) Written++;
            }
        }

        internal static byte[] Encode(List<Splats.Spec> specs)
        {
            if (specs.Count == 0) return null;
            int n = Mathf.Min(specs.Count, 255);
            var ms = new MemoryStream(2 + 18 * n);
            var w = new BinaryWriter(ms);
            w.Write(Format); w.Write((byte)n);
            for (int i = specs.Count - n; i < specs.Count; i++)
            {
                var s = specs[i];
                w.Write(s.Pos.x); w.Write(s.Pos.y); w.Write(s.Pos.z);
                w.Write((sbyte)Mathf.RoundToInt(Mathf.Clamp(s.Dir.x, -1f, 1f) * 127f));
                w.Write((sbyte)Mathf.RoundToInt(Mathf.Clamp(s.Dir.y, -1f, 1f) * 127f));
                w.Write((sbyte)Mathf.RoundToInt(Mathf.Clamp(s.Dir.z, -1f, 1f) * 127f));
                w.Write((byte)Mathf.Clamp(Mathf.RoundToInt(s.Size * 100f), 1, 255));
                w.Write(s.Roll); w.Write(s.Variant);
            }
            return ms.ToArray();
        }

        internal static List<Splats.Spec> Decode(byte[] data)
        {
            var specs = new List<Splats.Spec>();
            if (data == null || data.Length < 2 || data[0] != Format) return specs;
            var r = new BinaryReader(new MemoryStream(data));
            r.ReadByte();
            int n = r.ReadByte();
            if (data.Length < 2 + 18 * n) return specs;
            for (int i = 0; i < n; i++)
            {
                var pos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                var dir = new Vector3(r.ReadSByte(), r.ReadSByte(), r.ReadSByte()) / 127f;
                float size = r.ReadByte() / 100f;
                byte roll = r.ReadByte(), variant = r.ReadByte();
                if (!IsFinite(pos) || pos.sqrMagnitude > 400f || dir.sqrMagnitude < 0.25f) continue;   // 20 m: no splat is that far from its item
                specs.Add(new Splats.Spec { Pos = pos, Dir = dir.normalized, Size = size, Roll = roll, Variant = variant });
            }
            return specs;
        }

        private static bool IsFinite(Vector3 v) => !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) || float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z));

        /// The item's data arrived (a world loading, or changed while it is here): its splats (or its body's blood) are
        /// made again from it, unless they already are what it says.
        internal static void Received(GameObject item, byte[] data, bool building)
        {
            if (item == null) return;
            if (data != null && data.Length > 0 && data[0] == Bodies.Format) { Bodies.Received(item, data); return; }
            if (data == null && Bodies.IsBody(item)) { Bodies.Clear(item); return; }
            var specs = Decode(data);
            var now = Encode(Splats.SpecsOf(item));
            var want = Encode(specs);
            if (Same(now, want)) { Skipped++; return; }
            Read++;
            Splats.Clear(item);
            foreach (var s in specs) Splats.Add(item, s, false);
        }

        private static bool Same(byte[] a, byte[] b)
        {
            if (a == null || b == null) return a == b;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }
}
