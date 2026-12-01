using System;
using System.Runtime.CompilerServices;
using TLDRevamp.Multiplayer;
using UnityEngine;

namespace CarEditor
{
    /// TLD Revamp, as the editor uses it. The installed RevaMP may be older than the API this was built against: its
    /// version is read first, and every call of a newer member sits in a method of its own (a missing member throws when
    /// that method is compiled, which the caller catches).
    ///  - API 7 (object data): added axles, engine and car stats are kept with the world and sent to every player.
    ///    Without it the editor still changes wheels, final drive and gears (RevaMP's car tuning), the rest only here.
    ///  - API 5 (SimulatedHere): who may edit in a session; older: the driver.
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
        private static void Register() => Mod = MpApi.RegisterMod("careditor", "Car Editor", Plugin.Version, typeof(Plugin).Assembly);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void HookObjectData() => MpApi.OnObjectData(Mod, (go, data, building) =>
        {
            try { Data.Received(go, data, building); }
            catch (Exception e) { Plugin.Log.LogError("object data on " + (go != null ? go.name : "?") + ": " + e); }
        });

        internal static bool InSession { get { try { return Found && InSessionNow(); } catch { return false; } } }
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool InSessionNow() => MpApi.InSession;

        /// Saved and sent (API 7); false: not allowed here (another player's copy) or no API 7.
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

        /// null: this machine may change the car. Else why not, for the panel. In a session only the car's owner may
        /// (RevaMP takes a car's tuning and its data only from the owner; a change on a copy would be undone).
        internal static string WhyNot(carscript car)
        {
            if (car == null) return "No car.";
            if (!InSession) return null;
            var pl = mainscript.s != null ? mainscript.s.player : null;
            bool driver = pl != null && pl.seat != null && pl.seat.Car == car && (pl.seat.driverSeat0 || pl.seat.driverSeat1);
            if (Api >= 5)
            {
                try
                {
                    if (SimulatedHereNow(car.gameObject)) return null;
                    return driver ? "Taking the car over from its owner..." : "Another player has this car. Sit in its driver's seat to take it over.";
                }
                catch { }
            }
            return driver ? null : "In multiplayer, sit in the driver's seat to change this car.";
        }
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool SimulatedHereNow(GameObject go) => MpApi.SimulatedHere(go);

        /// The car or part is run on this machine (not another player's copy); true without a session or an older RevaMP.
        internal static bool Simulated(GameObject go)
        {
            if (!InSession || Api < 5 || go == null) return true;
            try { return SimulatedHereNow(go); } catch { return true; }
        }
    }
}
