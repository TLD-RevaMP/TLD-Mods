using System;
using System.IO;
using System.Reflection;

namespace HomebrewRadio
{
    /// The MP3 decoder (NLayer, MIT) is inside this DLL as a resource: a mod in RevaMP's list is one DLL. The runtime asks
    /// for it the first time a stream is decoded.
    internal static class Bundled
    {
        static Assembly _nlayer;

        internal static void Install() => AppDomain.CurrentDomain.AssemblyResolve += (_, e) => new AssemblyName(e.Name).Name == "NLayer" ? NLayer() : null;

        static Assembly NLayer()
        {
            if (_nlayer != null) return _nlayer;
            using (var s = typeof(Bundled).Assembly.GetManifestResourceStream("NLayer.dll"))
            using (var m = new MemoryStream())
            {
                if (s == null) return null;
                s.CopyTo(m);
                return _nlayer = Assembly.Load(m.ToArray());
            }
        }
    }
}
