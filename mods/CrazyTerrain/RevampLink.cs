using System;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace CrazyTerrain
{
    /// TLD Revamp's join: the host's Welcome carries the seed, start car, map and game mode, and the joiner starts a
    /// new game with them. Every machine generates the world itself, so the joiner has to know the host's shape before
    /// its world starts; the mod settings of RevaMP's API (MpApi.RegisterSetting) only reach a joiner once its world is
    /// loaded. So, as TerrainChoice does, the shape rides in the Welcome right after RevaMP's game-mode block
    /// (GameMode.Write / GameMode.Read), behind a 2-byte tag, and the joiner reads it back out before RevaMP reads on.
    /// Low priority: after TerrainChoice's own bytes when it is there too, on both sides.
    ///
    /// The mod registers with RevaMP's API, so RevaMP refuses a join when the host and the joiner don't both have the
    /// same Crazy Terrain, and its world check sees the same generator patches on both.
    internal static class RevampLink
    {
        const byte Tag0 = 0xC7, Tag1 = (byte)'C';

        public static bool Active;
        static MethodInfo _writerU8;
        static FieldInfo _readerBuf, _readerPos, _readerEnd, _inHostWorld;
        static Shape? _pending;
        static float _pendingAt;

        public static void Init(Harmony harmony)
        {
            try
            {
                var gameMode = AccessTools.TypeByName("TLDRevamp.Net.GameMode");
                var writer = AccessTools.TypeByName("TLDRevamp.Net.NetWriter");
                var reader = AccessTools.TypeByName("TLDRevamp.Net.NetReader");
                var safety = AccessTools.TypeByName("TLDRevamp.TestSafety");
                if (gameMode == null || writer == null || reader == null) return;   // no RevaMP
                var write = AccessTools.Method(gameMode, "Write", new[] { writer });
                var read = AccessTools.Method(gameMode, "Read", new[] { reader });
                _writerU8 = AccessTools.Method(writer, "U8", new[] { typeof(byte) });
                _readerBuf = AccessTools.Field(reader, "Buf");
                _readerPos = AccessTools.Field(reader, "Pos");
                _readerEnd = AccessTools.Field(reader, "End");
                _inHostWorld = safety != null ? AccessTools.Field(safety, "InHostWorld") : null;
                if (write == null || read == null || _writerU8 == null || _readerBuf == null || _readerPos == null || _readerEnd == null)
                {
                    Plugin.Log.LogWarning("TLD Revamp found, but not the Welcome code this version knows: joiners won't get the host's terrain.");
                    return;
                }
                harmony.Patch(write, postfix: new HarmonyMethod(typeof(RevampLink), nameof(AfterWrite)) { priority = Priority.Low });
                harmony.Patch(read, postfix: new HarmonyMethod(typeof(RevampLink), nameof(AfterRead)) { priority = Priority.Low });
                Active = true;
            }
            catch (Exception e) { Plugin.Log.LogWarning("TLD Revamp link: " + e.Message); }
        }

        /// Host: the Welcome to a joiner. The shape of the world the host is in: tag, length, ASCII (Shape.Describe).
        static void AfterWrite(object[] __args)
        {
            try
            {
                var w = __args[0];
                var text = Encoding.ASCII.GetBytes(World.Current.Describe());
                _writerU8.Invoke(w, new object[] { Tag0 });
                _writerU8.Invoke(w, new object[] { Tag1 });
                _writerU8.Invoke(w, new object[] { (byte)text.Length });
                foreach (var b in text) _writerU8.Invoke(w, new object[] { b });
            }
            catch (Exception e) { Plugin.Log.LogWarning("TLD Revamp Welcome (host): " + e.Message); }
        }

        /// Joiner: right after RevaMP read the host's game mode, before its world loads.
        static void AfterRead(object[] __args)
        {
            try
            {
                var r = __args[0];
                var buf = (byte[])_readerBuf.GetValue(r);
                int pos = (int)_readerPos.GetValue(r), end = (int)_readerEnd.GetValue(r);
                var shape = Shape.Off;   // a host without the mod plays the game's terrain (RevaMP's mod check refuses that join anyway)
                if (end - pos >= 3 && buf[pos] == Tag0 && buf[pos + 1] == Tag1 && end - pos >= 3 + buf[pos + 2])
                {
                    int n = buf[pos + 2];
                    string text = Encoding.ASCII.GetString(buf, pos + 3, n);
                    if (!Shape.TryParse(text, out shape)) Plugin.Log.LogWarning("The host's crazy terrain '" + text + "' isn't one this version reads: update Crazy Terrain.");
                    _readerPos.SetValue(r, pos + 3 + n);
                }
                _pending = shape;
                _pendingAt = Time.realtimeSinceStartup;
                Plugin.Log.LogInfo("TLD Revamp host's crazy terrain: " + shape);
            }
            catch (Exception e) { Plugin.Log.LogWarning("TLD Revamp Welcome (joiner): " + e.Message); }
        }

        /// This machine plays in a TLD Revamp host's world (a joiner): the host saves it, not this machine.
        public static bool InHostWorld
        {
            get
            {
                try { return _inHostWorld != null && (bool)_inHostWorld.GetValue(null); }
                catch { return false; }
            }
        }

        /// The world now loading is the RevaMP host's: its shape, once.
        public static bool TakeHostShape(out Shape shape)
        {
            shape = Shape.Off;
            if (_pending == null) return false;
            var p = _pending.Value;
            _pending = null;
            bool inHostWorld = _inHostWorld == null || (bool)_inHostWorld.GetValue(null);
            if (!inHostWorld || Time.realtimeSinceStartup - _pendingAt > 300f) return false;   // a join that didn't load
            shape = p;
            return true;
        }

        /// RevaMP's mod check: every player in a session has the same Crazy Terrain. By reflection: the mod builds and
        /// runs without RevaMP.
        public static bool Register(string version)
        {
            var api = Type.GetType("TLDRevamp.Multiplayer.MpApi, TLDRevamp.Multiplayer", false);
            var register = api?.GetMethod("RegisterMod", new[] { typeof(string), typeof(string), typeof(string), typeof(Assembly) });
            if (register == null) return false;
            register.Invoke(null, new object[] { "crazyterrain", "Crazy Terrain", version, typeof(Plugin).Assembly });
            return true;
        }
    }
}
