using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using TLDRevamp.Multiplayer;
using UnityEngine;

namespace Roadkill
{
    /// Roadkill between players (TLD Revamp's mod events; positions are global, every machine has its own origin):
    ///  - burst: the blood burst and its sound, played on every other machine;
    ///  - carhit: a player run over by someone else's car; the machine that runs that car puts the splats on it;
    ///  - stains: new road stains, to everyone (the sender included); and the host's whole list for a joiner (stainsreq);
    ///  - wash: a splat washed off a copy, to the machine that runs the item, which takes it off and writes the item's
    ///    data again (the splats themselves go to everyone as object data).
    /// Without TLD Revamp, or outside a session, everything happens here only (a stain is added at once).
    internal static class Net
    {
        internal static long Sent, Received, Dropped;
        internal static bool GotList;   // a part of the host's stain list came (no second ask)
        private static bool _on;
        private static readonly Queue<List<Stains.Stain>> Outbox = new Queue<List<Stains.Stain>>();
        private static float _sendAt;
        private const int PerEvent = 28;   // stains in one event (33 bytes each, under the 1 KB cap)

        internal static void Init()
        {
            if (!Revamp.Found || !Revamp.HasObjectData) return;
            try { Register(); _on = true; }
            catch (Exception e) { Plugin.Log.LogWarning("roadkill events: " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Register()
        {
            MpApi.OnEvent(Revamp.Mod, "burst", e => Safe("burst", () => OnBurst(e)));
            MpApi.OnEvent(Revamp.Mod, "carhit", e => Safe("carhit", () => OnCarHit(e)));
            MpApi.OnEvent(Revamp.Mod, "stains", e => Safe("stains", () => OnStains(e)));
            MpApi.OnEvent(Revamp.Mod, "stainsreq", e => Safe("stainsreq", () => OnStainsRequest()));
            MpApi.OnEvent(Revamp.Mod, "wash", e => Safe("wash", () => OnWash(e)));
        }

        private static void Safe(string what, Action a)
        {
            Received++;
            try { a(); } catch (Exception e) { Plugin.Fault("roadkill event " + what, e); }
        }

        private static bool Live => _on && Revamp.InSession;

        private static void G(RecordWriter w, Vector3 unity) { var g = mainscript.GlobalFromUnityPos(unity); w.Double(g.x); w.Double(g.y); w.Double(g.z); }
        private static Vector3 G(RecordReader r) => mainscript.UnityPosFromGlobal(new Vector3d(r.Double(), r.Double(), r.Double()));

        // ------------------------------------------------------------ burst

        internal static void SendBurst(Vector3 point, Vector3 travel, float strength, float size, bool human)
        {
            if (!Live) return;
            Count(SendNow("burst", w => { G(w, point); w.Vector3(travel); w.Float(strength); w.Float(size); w.Bool(human); }, EventTarget.Others));
        }

        private static void OnBurst(ModEvent e)
        {
            var r = e.Data;
            var point = G(r); var travel = r.Vector3(); float strength = r.Float(), size = r.Float(); bool human = r.Bool();
            if (float.IsNaN(point.x) || travel.sqrMagnitude > 4f) return;
            Effects.Burst(point, travel.normalized, Mathf.Clamp01(strength), Mathf.Clamp01(size), human);
        }

        // ------------------------------------------------------------ a player run over by someone else's car

        internal static void SendCarHit(Hits.Kill k, float strength)
        {
            if (!Live) return;
            var car = k.T.Car.transform.root;
            uint id = WorldId(car.gameObject);
            if (id == 0) { Dropped++; return; }
            Count(SendNow("carhit", w =>
            {
                w.UInt(id);
                w.Vector3(car.InverseTransformPoint(k.T.Point)); w.Vector3(car.InverseTransformDirection(k.T.Into));
                w.Float(k.T.Speed); w.Float(strength); w.Float(k.Size); w.Bool(k.Human);
            }, EventTarget.All));
        }

        private static void OnCarHit(ModEvent e)
        {
            var r = e.Data;
            var go = FindWorld(r.UInt());
            if (go == null || !Revamp.Simulated(go)) return;
            var car = go.GetComponentInChildren<carscript>();
            if (car == null) return;
            var root = car.transform.root;
            var point = root.TransformPoint(r.Vector3()); var into = root.TransformDirection(r.Vector3()).normalized;
            float speed = r.Float(), strength = Mathf.Clamp01(r.Float()), size = Mathf.Clamp01(r.Float()); bool human = r.Bool();
            if (float.IsNaN(point.x) || (point - root.position).sqrMagnitude > 100f) return;
            Splats.OnHit(new Hits.Touch { Car = car, Point = point, Into = into, Speed = speed, Time = Time.time }, strength, size, Plugin.Reduced, human);
        }

        // ------------------------------------------------------------ stains

        /// A new stain: to every player (this one included). Alone: added here at once.
        internal static void SendStain(Stains.Stain s)
        {
            if (!Live) { Stains.Add(s, true); return; }
            if (!SendStains(new List<Stains.Stain> { s }, EventTarget.All)) Stains.Add(s, true);   // dropped: at least here
        }

        private static bool SendStains(List<Stains.Stain> list, EventTarget to)
        {
            bool ok = SendNow("stains", w =>
            {
                w.Bool(to == EventTarget.All);   // fresh (merge with a near one) or the host's list
                w.Byte((byte)list.Count);
                foreach (var s in list) { w.UInt(s.Id); w.Double(s.At.x); w.Double(s.At.y); w.Double(s.At.z); w.Byte(s.Yaw); w.Byte(s.Size); w.Byte(s.Kind); w.Byte(s.Strength); }
            }, to);
            Count(ok);
            return ok;
        }

        private static void OnStains(ModEvent e)
        {
            var r = e.Data;
            bool fresh = r.Bool(); int n = r.Byte();
            if (!fresh) GotList = true;
            for (int i = 0; i < n; i++)
            {
                var s = new Stains.Stain { Id = r.UInt(), At = new Vector3d(r.Double(), r.Double(), r.Double()), Yaw = r.Byte(), Size = r.Byte(), Kind = r.Byte(), Strength = r.Byte() };
                if (double.IsNaN(s.At.x + s.At.y + s.At.z) || double.IsInfinity(s.At.x + s.At.y + s.At.z)) continue;
                Stains.Add(s, fresh);
            }
        }

        internal static void AskStains()
        {
            if (!Live) return;
            Count(SendNow("stainsreq", w => { }, EventTarget.Host));
        }

        /// The host: a joiner wants the list. Sent to everyone but the host (the others drop the ones they have), a few
        /// events a second.
        private static void OnStainsRequest()
        {
            if (!Revamp.IsHost) return;
            Outbox.Clear();   // a list on its way goes again whole (to everyone: the others drop what they have)
            var all = Stains.All;
            for (int i = 0; i < all.Count; i += PerEvent) Outbox.Enqueue(all.GetRange(i, Math.Min(PerEvent, all.Count - i)));
        }

        internal static void Tick()
        {
            if (Outbox.Count == 0 || Time.time < _sendAt) return;
            if (!Live) { Outbox.Clear(); return; }
            _sendAt = Time.time + 0.2f;
            SendStains(Outbox.Dequeue(), EventTarget.Others);
        }

        // ------------------------------------------------------------ a wash on a copy

        internal static void SendWash(GameObject item, Splats.Spec spec)
        {
            if (!Live) return;
            uint id = WorldId(item);
            if (id == 0) { Dropped++; return; }
            Count(SendNow("wash", w => { w.UInt(id); w.Vector3(spec.Pos); }, EventTarget.All));
        }

        private static void OnWash(ModEvent e)
        {
            var r = e.Data;
            var item = FindWorld(r.UInt()); var pos = r.Vector3();
            if (item == null || !Revamp.Simulated(item)) return;
            Splats.WashedElsewhere(item, pos);
        }

        // ------------------------------------------------------------ the API, one member per method

        private static void Count(bool ok) { if (ok) Sent++; else Dropped++; }

        private static bool SendNow(string name, Action<RecordWriter> write, EventTarget to)
        {
            try { return Send(name, write, to); } catch (Exception e) { Plugin.Fault("roadkill event", e); return false; }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Send(string name, Action<RecordWriter> write, EventTarget to) => MpApi.SendEvent(Revamp.Mod, name, write, to);

        private static uint WorldId(GameObject go) { try { return WorldIdNow(go); } catch { return 0; } }
        [MethodImpl(MethodImplOptions.NoInlining)] private static uint WorldIdNow(GameObject go) => MpApi.WorldObjectId(go);

        private static GameObject FindWorld(uint id) { if (id == 0) return null; try { return FindWorldNow(id); } catch { return null; } }
        [MethodImpl(MethodImplOptions.NoInlining)] private static GameObject FindWorldNow(uint id) => MpApi.FindWorldObject(id);
    }
}
