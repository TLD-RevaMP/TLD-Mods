using System;
using System.Runtime.CompilerServices;
using TLDRevamp.Multiplayer;
using UnityEngine;

namespace CarUpgrades
{
    /// TLD Revamp (required, decision 13): the mod registers itself (the join check makes every player have the same
    /// version) and keeps its small per-part settings as RevaMP object data (API 7): a coilover's height and stiffness, a
    /// diff lock switch's state. Every call of a newer API member sits in a method of its own.
    internal static class Revamp
    {
        internal static bool Found;
        internal static int Api;
        internal static ModInfo Mod;
        internal static event Action<GameObject, byte[], bool> DataArrived;

        internal static void Init()
        {
            try
            {
                var api = Type.GetType("TLDRevamp.Multiplayer.MpApi, TLDRevamp.Multiplayer", false);
                if (api == null) { Plugin.Log.LogError("TLD Revamp is required (its multiplayer API was not found)"); return; }
                Found = true;
                Api = (int)api.GetField("ApiVersion").GetRawConstantValue();
                Register();
                if (Api >= 7) Hook(); else Plugin.Log.LogWarning("TLD Revamp API " + Api + ": part settings need API 7 and are kept only until the world is reloaded");
            }
            catch (Exception e) { Plugin.Log.LogWarning("TLD Revamp's multiplayer API: " + e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Register() => Mod = MpApi.RegisterMod("carupgrades", "Car Upgrades", Plugin.Version, typeof(Plugin).Assembly);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Hook() => MpApi.OnObjectData(Mod, (go, data, building) =>
        {
            try { DataArrived?.Invoke(go, data, building); }
            catch (Exception e) { Plugin.Log.LogError("object data on " + (go != null ? go.name : "?") + ": " + e); }
        });

        internal static bool InSession { get { try { return Found && InSessionNow(); } catch { return false; } } }
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool InSessionNow() => MpApi.InSession;
        internal static bool IsHost { get { try { return !InSession || IsHostNow(); } catch { return true; } } }
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool IsHostNow() => MpApi.IsHost;

        internal static bool SetData(GameObject go, byte[] data)
        {
            if (Api < 7 || go == null) return false;
            try { return SetDataNow(go, data); } catch (Exception e) { Plugin.Fault("object data", e); return false; }
        }
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool SetDataNow(GameObject go, byte[] data) => MpApi.SetObjectData(Mod, go, data);

        internal static byte[] GetData(GameObject go)
        {
            if (Api < 7 || go == null) return null;
            try { return GetDataNow(go); } catch { return null; }
        }
        [MethodImpl(MethodImplOptions.NoInlining)] private static byte[] GetDataNow(GameObject go) => MpApi.GetObjectData(Mod, go);

        /// The object is run on this machine (not another player's copy).
        internal static bool Simulated(GameObject go)
        {
            if (!InSession || Api < 5 || go == null) return true;
            try { return SimulatedNow(go); } catch { return true; }
        }
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool SimulatedNow(GameObject go) => MpApi.SimulatedHere(go);

        /// A change made on a machine that doesn't simulate the object goes to the one that does (a mod event).
        internal static void Ask(string name, Action<RecordWriter> write)
        {
            try { AskNow(name, write); } catch (Exception e) { Plugin.Fault("event " + name, e); }
        }
        [MethodImpl(MethodImplOptions.NoInlining)] private static void AskNow(string name, Action<RecordWriter> write) => MpApi.SendEvent(Mod, name, write);

        internal static void OnEvent(string name, Action<ModEvent> h)
        {
            if (!Found) return;
            try { OnEventNow(name, h); } catch (Exception e) { Plugin.Fault("event " + name, e); }
        }
        [MethodImpl(MethodImplOptions.NoInlining)] private static void OnEventNow(string name, Action<ModEvent> h) => MpApi.OnEvent(Mod, name, h);
    }
}
