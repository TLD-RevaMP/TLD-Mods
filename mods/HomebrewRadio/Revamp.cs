using System;
using System.Runtime.CompilerServices;
using TLDRevamp.Multiplayer;
using UnityEngine;

namespace HomebrewRadio
{
    /// TLD Revamp's multiplayer API. Built against it, but every call sits in a method of its own (NoInlining): without
    /// TLD Revamp installed the type load fails inside that method, the caller catches it, and the mod runs in single
    /// player. The session dial (Session.cs) needs API 2 or newer.
    internal static class Revamp
    {
        internal static bool Found;
        internal static int Api;

        internal static void Init()
        {
            try
            {
                var api = Type.GetType("TLDRevamp.Multiplayer.MpApi, TLDRevamp.Multiplayer", false);
                if (api == null) return;
                Found = true;
                Api = (int)api.GetField("ApiVersion").GetRawConstantValue();
                Register();
            }
            catch (Exception e) { Found = false; Plugin.Log.LogWarning("TLD Revamp's multiplayer API: " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Register() => Net.Register(MpApi.RegisterMod("homebrewradio", "Homebrew Radio", Plugin.Version, typeof(Plugin).Assembly));

        internal static bool InSession { get { try { return Found && InSessionNow(); } catch { return false; } } }
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool InSessionNow() => MpApi.InSession;

        internal static bool IsHost { get { try { return Found && IsHostNow(); } catch { return false; } } }
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool IsHostNow() => MpApi.IsHost;

        internal static int MyPlayerId { get { try { return Found ? MyIdNow() : 0; } catch { return 0; } } }
        [MethodImpl(MethodImplOptions.NoInlining)] private static int MyIdNow() => MpApi.MyPlayerId;

        /// The session clock (the host's), in seconds; this machine's outside a session.
        internal static double SessionTime { get { try { return Found ? SessionTimeNow() : Time.realtimeSinceStartupAsDouble; } catch { return Time.realtimeSinceStartupAsDouble; } } }
        [MethodImpl(MethodImplOptions.NoInlining)] private static double SessionTimeNow() => MpApi.SessionTime;

        internal static string PlayerName(int id)
        {
            try { return Found ? PlayerNameNow(id) : "player " + id; } catch { return "player " + id; }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string PlayerNameNow(int id)
        {
            foreach (var p in MpApi.Players) if (p.Id == id) return string.IsNullOrEmpty(p.Name) ? "player " + id : p.Name;
            return "player " + id;
        }
    }
}
