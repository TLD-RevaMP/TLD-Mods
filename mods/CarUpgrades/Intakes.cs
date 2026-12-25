using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace CarUpgrades
{
    /// One intake: a race carburettor, a turbocharger or a supercharger, made for one engine (plan §3.2). Everything about
    /// it comes from the table in intakes.txt (inside the DLL): where it bolts on, which stock parts it replaces, its
    /// numbers, and its model as simple shapes. The format is described at the top of that file.
    internal sealed class Intake
    {
        internal int Id; internal string Key, Name, Fits; internal Kind Kind; internal float Mass = 5f;
        internal int[] Engines = new int[0];
        internal float BoostFrom = 0.30f, BoostFull = 0.50f;   // a turbo's boost: where it starts and where it is full, as shares of the engine's max rpm
        internal float Torque, Heat, Fuel;              // the most it adds: 0.3 = +30 %
        internal Vector3 Slot, SlotSize = new Vector3(0.13f, 0.09f, 0.13f);
        internal readonly List<Bounds> Cuts = new List<Bounds>(), CarCuts = new List<Bounds>();       // engine space: a stock piece mostly inside goes
        internal readonly List<string> Hide = new List<string>();       // whole stock meshes that go, by name
        internal readonly List<string[]> Loose = new List<string[]>(), Kit = new List<string[]>();
        internal string Needs;                          // the mod it needs (its BepInEx id): without it the part has no place and never turns up
        internal bool Usable => Needs == null || BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey(Needs);
        internal string SlotName => Kind == Kind.RaceCarb ? Items.SlotCarb : Items.SlotTurbo;
        internal string Tag => "cup." + Key;
    }

    internal static class Intakes
    {
        internal static List<Intake> All = Read(Embedded());
        internal static Intake Of(int itemId) { foreach (var i in All) if (i.Id == itemId) return i; return null; }
        internal static IEnumerable<Intake> For(int engineId) => All.Where(i => Array.IndexOf(i.Engines, engineId) >= 0);
        internal static IEnumerable<int> EngineIds => All.Where(i => i.Usable).SelectMany(i => i.Engines).Distinct();
        internal static PartDef Part(Intake i) => new PartDef { Id = i.Id, Key = i.Key, Name = i.Name, Kind = i.Kind, Mass = i.Mass, Fits = i.Fits };

        private static string Embedded()
        {
            using var s = typeof(Intakes).Assembly.GetManifestResourceStream("CarUpgrades.intakes.txt");
            using var r = new StreamReader(s); return r.ReadToEnd();
        }

        internal static float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        internal static Vector3 V(string[] a, int at) => new Vector3(F(a[at]), F(a[at + 1]), F(a[at + 2]));
        internal static Vector3 V(string s) { var p = s.Split(','); return new Vector3(F(p[0]), F(p[1]), F(p[2])); }

        internal static List<Intake> Read(string text)
        {
            var all = new List<Intake>(); Intake c = null; List<string[]> into = null; int n = 0;
            foreach (var raw in text.Split('\n'))
            {
                n++; var line = raw; int hash = line.IndexOf('#'); if (hash >= 0) line = line.Substring(0, hash);
                line = line.Trim(); if (line.Length == 0) continue;
                var a = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries); string rest = line.Substring(a[0].Length).Trim();
                try
                {
                    switch (a[0])
                    {
                        case "intake": c = new Intake { Id = int.Parse(a[1]), Key = a[2], Kind = (Kind)Enum.Parse(typeof(Kind), a[3]) }; all.Add(c); into = null; break;
                        case "engines": c.Engines = a.Skip(1).Select(int.Parse).ToArray(); break;
                        case "name": c.Name = rest; break;
                        case "fits": c.Fits = rest; break;
                        case "needs": c.Needs = rest; break;
                        case "boost": c.BoostFrom = F(a[1]); c.BoostFull = F(a[2]); break;
                    case "adds": c.Torque = F(a[1]); c.Heat = F(a[2]); c.Fuel = F(a[3]); c.Mass = F(a[4]); break;
                        case "slot": c.Slot = V(a, 1); c.SlotSize = V(a, 4); break;
                        case "cut": c.Cuts.Add(new Bounds(V(a, 1), V(a, 4))); break;
                        case "cutcar": c.CarCuts.Add(new Bounds(V(a, 1), V(a, 4))); break;
                        case "hide": c.Hide.Add(rest); break;
                        case "loose": into = c.Loose; break;
                        case "kit": into = c.Kit; break;
                        case "same": { var o = all.First(i => i.Key == a[1]); (into ?? c.Loose).AddRange(into == c.Kit ? o.Kit : o.Loose); break; }
                        default: if (into == null) throw new FormatException("a shape before 'loose' or 'kit'"); into.Add(a); break;
                    }
                }
                catch (Exception e) { throw new FormatException("intakes.txt line " + n + ": " + line, e); }
            }
            return all;
        }
    }
}
