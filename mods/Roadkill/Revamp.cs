using System;
using System.Runtime.CompilerServices;
using TLDRevamp.Multiplayer;
using UnityEngine;

namespace Roadkill
{
    /// TLD Revamp, as Roadkill uses it. The installed RevaMP may be older than the API this was built against: its
    /// version is read first, and every call of a newer member sits in a method of its own (a missing member throws when
    /// that method is compiled, which the caller catches).
    ///  - API 7 (object data): each part's splats and each body's blood are kept with the world and sent to every player;
    ///    the mod's events (Net) go with it.
    ///  - API 5 (SimulatedHere): only the machine that runs the car decides a roadkill.
    internal static class Revamp
    {
        internal static bool Found;
        internal static int Api;
        internal static bool HasObjectData => Api >= 7;
        internal static ModInfo Mod;

        internal static void Init()
        {
            try
            {
                var api = Type.GetType("TLDRevamp.Multiplayer.MpApi, TLDRevamp.Multiplayer", false);
                if (api == null) return;
                Found = true;
                Api = (int)api.GetField("ApiVersion").GetRawConstantValue();
                Register();
                if (HasObjectData) HookObjectData();
            }
            catch (Exception e) { Plugin.Log.LogWarning("TLD Revamp's multiplayer API: " + e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Register() => Mod = MpApi.RegisterMod("roadkill", "Roadkill", Plugin.Version, typeof(Plugin).Assembly);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void HookObjectData() => MpApi.OnObjectData(Mod, (go, data, building) =>
        {
            try { Data.Received(go, data, building); }
            catch (Exception e) { Plugin.Log.LogError("splats on " + (go != null ? go.name : "?") + ": " + e); }
        });

        internal static bool InSession { get { try { return Found && InSessionNow(); } catch { return false; } } }
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool InSessionNow() => MpApi.InSession;

        internal static bool IsHost { get { try { return Found && IsHostNow(); } catch { return false; } } }
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool IsHostNow() => MpApi.IsHost;

        /// Saved (API 7); false: not allowed here (another player's copy) or no API 7.
        internal static bool SetData(GameObject go, byte[] data)
        {
            if (!HasObjectData || go == null) return false;
            try { return SetDataNow(go, data); } catch (Exception e) { Plugin.Fault("object data", e); return false; }
        }
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool SetDataNow(GameObject go, byte[] data) => MpApi.SetObjectData(Mod, go, data);

        internal static byte[] GetData(GameObject go)
        {
            if (!HasObjectData || go == null) return null;
            try { return GetDataNow(go); } catch { return null; }
        }
        [MethodImpl(MethodImplOptions.NoInlining)] private static byte[] GetDataNow(GameObject go) => MpApi.GetObjectData(Mod, go);

        /// The car or part is run on this machine (not another player's copy); true without a session or an older RevaMP.
        internal static bool Simulated(GameObject go)
        {
            if (!InSession || Api < 5 || go == null) return true;
            try { return SimulatedHereNow(go); } catch { return true; }
        }
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool SimulatedHereNow(GameObject go) => MpApi.SimulatedHere(go);
    }
}
