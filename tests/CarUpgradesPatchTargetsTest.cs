// Car Upgrades: every Harmony patch attribute resolves to exactly one method, the way Harmony resolves it.
// 2026-12-20: `RandomSpawned` has two overloads; the unqualified patch made Harmony's PatchAll throw half-way through the
// mod's classes (logged only in Unity's Player.log), so spawning and the M2 variants were never patched. This test fails
// on such a target before the mod reaches a game.
//
// Inputs (environment): CAR_UPGRADES_DLL = the built mod (default: the mod's Release build), TLD_DIR = the game folder
// (default: Steam's library), TLD_MPAPI = TLDRevamp.Multiplayer.dll (default: the one installed in the game).
// Without the game's assemblies: SKIP, exit 0.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

static class CarUpgradesPatchTargetsTest
{
    static int Main()
    {
        string here = AppContext.BaseDirectory;
        string repo = Path.GetFullPath(Path.Combine(here, "../../../.."));
        if (!Directory.Exists(Path.Combine(repo, "mods"))) repo = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory()));
        string game = Environment.GetEnvironmentVariable("TLD_DIR");
        if (string.IsNullOrEmpty(game)) game = Path.Combine(Environment.GetEnvironmentVariable("HOME") ?? "", ".local/share/Steam/steamapps/common/The Long Drive");
        string managed = Path.Combine(game, "TheLongDrive_Data/Managed");
        string mod = Environment.GetEnvironmentVariable("CAR_UPGRADES_DLL");
        if (string.IsNullOrEmpty(mod)) mod = Path.Combine(repo, "mods/CarUpgrades/bin/Release/netstandard2.1/CarUpgrades.dll");
        string mpapi = Environment.GetEnvironmentVariable("TLD_MPAPI");
        if (string.IsNullOrEmpty(mpapi)) mpapi = Path.Combine(game, "BepInEx/plugins/TLDRevamp/TLDRevamp.Multiplayer.dll");
        if (!File.Exists(Path.Combine(managed, "Assembly-CSharp.dll")) || !File.Exists(mod))
        {
            Console.WriteLine("SKIP: needs the game's assemblies (TLD_DIR) and a built CarUpgrades.dll (CAR_UPGRADES_DLL)");
            return 0;
        }

        var paths = Directory.GetFiles(managed, "*.dll").ToList();
        foreach (var core in new[] { Path.Combine(game, "BepInEx/core/0Harmony.dll"), Path.Combine(game, "BepInEx/core/BepInEx.dll"), mpapi })
            if (File.Exists(core)) paths.Add(core);
        paths.Add(mod);
        using var ctx = new MetadataLoadContext(new PathAssemblyResolver(paths), "mscorlib");
        var asm = ctx.LoadFromAssemblyPath(mod);

        int checks = 0; var bad = new List<string>();
        foreach (var t in asm.GetTypes())
        {
            var classAttr = Patch(t.GetCustomAttributesData());
            if (classAttr == null) continue;
            foreach (var m in t.GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                var data = m.GetCustomAttributesData();
                if (data.Any(a => a.AttributeType.Name == "HarmonyTargetMethods" || a.AttributeType.Name == "HarmonyTargetMethod")) continue;
                var own = Patch(data); if (own == null) continue;
                var p = classAttr.Merge(own);
                if (p.Type == null || p.Name == null) { bad.Add(t.Name + "." + m.Name + ": no target type or name"); continue; }
                checks++;
                string why = Resolve(p);
                if (why != null) bad.Add(t.Name + "." + m.Name + " → " + p.Type.Name + "." + p.Name + (p.Args != null ? "(" + string.Join(", ", p.Args.Select(a => a.Name)) + ")" : "") + ": " + why);
            }
        }
        if (checks == 0) bad.Add("no patch methods found: the reader is broken");
        foreach (var b in bad) Console.WriteLine("FAIL " + b);
        Console.WriteLine((bad.Count == 0 ? "PASS" : "FAIL") + ": " + checks + " patch targets checked, " + bad.Count + " bad");
        return bad.Count == 0 ? 0 : 1;
    }

    sealed class P
    {
        public Type Type; public string Name; public Type[] Args; public bool Special;
        public P Merge(P o) => new P { Type = o.Type ?? Type, Name = o.Name ?? Name, Args = o.Args ?? Args, Special = o.Special || Special };
    }

    /// The merged arguments of the HarmonyPatch attributes in `data` (null: none). Constructor forms used: (), (Type),
    /// (Type, string), (Type, string, Type[]), (string), (string, Type[]); a MethodType other than Normal is noted.
    static P Patch(IList<CustomAttributeData> data)
    {
        P r = null;
        foreach (var a in data.Where(a => a.AttributeType.FullName == "HarmonyLib.HarmonyPatch"))
        {
            r ??= new P();
            foreach (var arg in a.ConstructorArguments)
            {
                if (arg.Value is Type ty) r.Type = ty;
                else if (arg.Value is string s) r.Name = s;
                else if (arg.Value is IReadOnlyCollection<CustomAttributeTypedArgument> list && arg.ArgumentType.IsArray)
                {
                    if (arg.ArgumentType.GetElementType().FullName == "System.Type") r.Args = list.Select(x => (Type)x.Value).ToArray();
                }
                else if (arg.ArgumentType.Name == "MethodType" && Convert.ToInt32(arg.Value) != 0) r.Special = true;
            }
        }
        return r;
    }

    /// Harmony: the declared method of that name (with those argument types if given), else the first base type that
    /// declares one. Null when exactly one matches; else why not.
    static string Resolve(P p)
    {
        if (p.Special) return null;   // getters/setters/constructors: none in this mod; not checked
        const BindingFlags all = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        for (var t = p.Type; t != null; t = t.BaseType)
        {
            var named = t.GetMethods(all).Where(m => m.Name == p.Name).ToList();
            if (named.Count == 0) continue;
            if (p.Args != null)
                named = named.Where(m => m.GetParameters().Select(x => x.ParameterType.FullName).SequenceEqual(p.Args.Select(x => x.FullName))).ToList();
            if (named.Count == 1) return null;
            if (named.Count == 0) return "no overload with those argument types";
            return "ambiguous: " + named.Count + " overloads (" + string.Join(" | ", named.Select(m => "(" + string.Join(", ", m.GetParameters().Select(x => x.ParameterType.Name)) + ")")) + "): name the argument types";
        }
        return "missing: no method of that name";
    }
}
