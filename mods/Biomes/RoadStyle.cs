using System;
using BepInEx.Configuration;
using TLDRevamp.Multiplayer;

namespace Biomes
{
    /// How the forests' and plains' land and main road go up and down: a world setting (it shapes the land), chosen for
    /// new games in Biomes' settings and written down with the world's seed (WorldChoice), so a save always keeps the
    /// land it was made with. Crests was picked from shots of all of them (2026-12-15).
    ///  - Crests: the road planned over short hills, a crest of 8-14 m every 300-400 m (the default).
    ///  - Rolling: the road planned over gentler, longer hills (30 m every ~650 m).
    ///  - Hilly: bigger hills (45 m every ~800 m), the road winding round some of them.
    ///  - Flat: as before 2026-12-15 (the road averaged over 600 m, no short hills, the peaks' valleys and the mesa and
    ///    badlands roads as they were): every world made before then.
    ///  - Varied (the default since 2026-12-19), VariedFlatter, VariedHillier: the road's character changes along the
    ///    world on its own (Core.Landforms.Dynamic): flat stretches, rolling hills, crests and hilly climbs; the two
    ///    others lean the mix flatter or hillier. (2026-12-19: one style "doesn't switch up and change that much".)
    public static class RoadStyle
    {
        public enum Styles { Crests, Rolling, Hilly, Flat, Varied, VariedFlatter, VariedHillier }

        static ConfigEntry<Styles> _entry;
        static ConfigEntry<Core.Landforms.CanyonRoads> _canyon;
        static ConfigEntry<Core.Water.RiverStyles> _rivers;

        /// The rivers for new games (Core.Water.Use; a save keeps its own).
        public static Core.Water.RiverStyles RiversForNewGames => _rivers != null ? _rivers.Value : Core.Water.RiverStyles.Long;

        /// The rivers of the world that runs now.
        public static Core.Water.RiverStyles RiversCurrent = Core.Water.RiverStyles.Classic;

        /// The canyon roads for new games (Core.Landforms.CanyonRoad; a save keeps its own).
        public static Core.Landforms.CanyonRoads CanyonForNewGames => _canyon != null ? _canyon.Value : Core.Landforms.CanyonRoads.Rim;

        /// The style of the world that runs now.
        public static Styles Current = Styles.Varied;

        /// The setting for new games.
        public static Styles ForNewGames => _entry != null ? _entry.Value : Styles.Varied;

        public static void Bind(ConfigFile cfg, ModInfo mod)
        {
            _entry = cfg.Bind("World", "Roads", Styles.Varied,
                "How the land and the main road go up and down in forests and plains, for NEW games (a save keeps its own): " +
                "Varied = it changes along the way, flat stretches, rolling hills, short crests and hilly climbs; " +
                "VariedFlatter / VariedHillier = the same, leaning flatter or hillier; or one style everywhere: " +
                "Crests = short rises and dips every few hundred metres; Rolling = longer, gentler hills; Hilly = bigger hills, " +
                "the road winding round some; Flat = the old flatter roads (worlds made before December 15th).");
            _canyon = cfg.Bind("World", "CanyonRoads", Core.Landforms.CanyonRoads.Rim,
                "How the main road meets canyons, for NEW games (a save keeps its own): Rim = it stays up on the plateau, " +
                "crossing canyons on short bridges and running beside them along the rim; Ramp = it goes down into the canyons " +
                "it crosses, made shallower and wider there with long gentle walls; Floor = it goes down to the canyon floors " +
                "(worlds made before December 15th).");
            _rivers = cfg.Bind("World", "RiversForNewGames", Core.Water.RiverStyles.Long,
                "The rivers, for NEW games (a save keeps its own): Long = long rivers you can follow into the distance, through " +
                "every land but mountains, mesas, canyons, dunes and salt flats; Repaired = the same rivers, ending at steep " +
                "land and badlands too (Biomes 0.1.0); Classic = the older rivers, which break into pieces " +
                "(worlds made before December 20th); Network = fewer rivers, each one continuous line across the land, " +
                "straight where it passes the road (experimental).");
            MpApi.RegisterSetting(mod, "rivers", () => RiversCurrent.ToString(), v =>
            {
                if (!Enum.TryParse(v, out Core.Water.RiverStyles r) || r == RiversCurrent) return;
                Plugin.Log.LogWarning($"the host's world has {r} rivers, this game made {RiversCurrent}: set Biomes' Rivers to {r} and join again");
            });
            MpApi.RegisterSetting(mod, "canyon", () => Core.Landforms.CanyonRoad.ToString(), v =>
            {
                if (!Enum.TryParse(v, out Core.Landforms.CanyonRoads c) || c == Core.Landforms.CanyonRoad) return;
                Plugin.Log.LogWarning($"the host's world has {c} canyon roads, this game made {Core.Landforms.CanyonRoad}: set Biomes' CanyonRoads to {c} and join again");
            });
            // in a session everyone needs the host's: the land is made from it. It comes once the host's world stands
            // here, too late to make the land again, so a joiner whose own setting differs is told (to set it, rejoin)
            MpApi.RegisterSetting(mod, "roads", () => Current.ToString(), v =>
            {
                if (!Enum.TryParse(v, out Styles s) || s == Current) return;
                Plugin.Log.LogWarning($"the host's world has {s} roads, this game made {Current}: set Biomes' Roads to {s} and join again");
            });
        }

        static System.Reflection.PropertyInfo _hostOptions;

        /// What the running world was made with, for joiners (TerrainSource.WorldOptions, TLD Revamp API 11).
        public static string Options() => "roads=" + Current + " canyon=" + Core.Landforms.CanyonRoad + " rivers=" + RiversCurrent;

        /// Both sides by reflection: Biomes still loads on a TLD Revamp without them (a joiner is then only told, above).
        public static void BindOptions(params TerrainSource[] sources)
        {
            _hostOptions = typeof(TerrainApi).GetProperty("HostOptions");
            var f = typeof(TerrainSource).GetField("WorldOptions");
            if (f != null) foreach (var s in sources) f.SetValue(s, (Func<string>)Options);
        }

        /// Joining: the host's choices in place of this player's own. From another machine: only known names are taken.
        public static void TakeHost(ref Styles roads, ref Core.Landforms.CanyonRoads canyon, ref Core.Water.RiverStyles rivers)
        {
            if (!(_hostOptions?.GetValue(null) is string all)) return;
            foreach (var part in all.Split(' '))
            {
                int i = part.IndexOf('='); if (i < 0) continue;
                string k = part.Substring(0, i), v = part.Substring(i + 1);
                if (k == "roads") Known(v, ref roads); else if (k == "canyon") Known(v, ref canyon); else if (k == "rivers") Known(v, ref rivers);
            }
        }

        static void Known<T>(string v, ref T to) where T : struct { if (Enum.IsDefined(typeof(T), v)) to = (T)Enum.Parse(typeof(T), v); }

        /// Tests (the bridge): set the setting for new games.
        public static string Choose(string s)
        {
            if (_entry == null) return "no";
            // "canyon=Kind" for the canyon roads
            if (s.StartsWith("rivers=")) { if (!Enum.TryParse(s.Substring(7), true, out Core.Water.RiverStyles r)) return "no"; _rivers.Value = r; return "rivers " + r; }
            if (s.StartsWith("canyon=")) { if (!Enum.TryParse(s.Substring(7), true, out Core.Landforms.CanyonRoads c)) return "no"; _canyon.Value = c; return "canyon " + c; }
            if (!TryParse(s, out var st)) return "no";
            _entry.Value = st; return st.ToString();
        }

        public static bool TryParse(string s, out Styles style) => Enum.TryParse(s, true, out style);

        /// How Varied picks its character (tests compare the two).
        public static Core.Landforms.DynamicRoads DynamicMode = Core.Landforms.DynamicRoads.ByNoise;

        /// The style's numbers into Biomes' world (before the world is made).
        public static void Apply(Styles s, Core.Landforms.CanyonRoads canyon, Core.Water.RiverStyles rivers)
        {
            Current = s;
            RiversCurrent = rivers;
            Core.Water.Use(rivers);
            Core.Landforms.CanyonRoad = canyon;
            // the rest of 2026-12-15's road shaping (the peaks' valley bends, the mesa and badlands roads), on in every
            // style but Flat, which keeps the land and roads of the worlds made before
            bool flat = s == Styles.Flat;
            Core.Landforms.MeanderShort = flat ? 0 : 400; Core.Landforms.MoundHeight = flat ? 18 : 22; Core.Landforms.AlongHeight = flat ? 25 : 30;
            Core.Router.PeaksPullReach = flat ? 40 : 10;
            Core.Router.PlanRough = flat ? 0 : 0.4; Core.World.RoughRoadSlope = flat ? 8 : 3.5; Core.Router.PlanMountains = flat ? 0 : 0.5; Core.Router.PlanOther = !flat;
            Core.Landforms.MesaClear = flat ? 60 : 30; Core.Landforms.MesaClearRamp = flat ? 240 : 160; Core.Landforms.BadlandsRoadRough = flat ? 0.55 : 0.8;
            Core.Landforms.Dynamic = Core.Landforms.DynamicRoads.Off; Core.Landforms.DynamicBias = 0;
            switch (s)
            {
                case Styles.Varied:
                case Styles.VariedFlatter:
                case Styles.VariedHillier:
                    Core.Landforms.Dynamic = DynamicMode;
                    Core.Landforms.DynamicBias = s == Styles.VariedFlatter ? -1 : s == Styles.VariedHillier ? 1 : 0;
                    Core.Router.PlanForests = 0.4; Core.Router.ForestClimbCost = 1; Core.Router.ForestSmooth = 15;
                    Core.Landforms.ShortRelief = 28; Core.Landforms.ShortWave = 350;
                    break;
                case Styles.Flat:
                    Core.Router.PlanForests = 0; Core.Landforms.ShortRelief = 0;
                    break;
                case Styles.Rolling:
                    Core.Router.PlanForests = 0.4; Core.Router.ForestClimbCost = 2.5; Core.Router.ForestSmooth = 25;
                    Core.Landforms.ShortRelief = 30; Core.Landforms.ShortWave = 650;
                    break;
                case Styles.Hilly:
                    Core.Router.PlanForests = 0.4; Core.Router.ForestClimbCost = 5; Core.Router.ForestSmooth = 25;
                    Core.Landforms.ShortRelief = 45; Core.Landforms.ShortWave = 800;
                    break;
                default:
                    Core.Router.PlanForests = 0.4; Core.Router.ForestClimbCost = 1; Core.Router.ForestSmooth = 15;
                    Core.Landforms.ShortRelief = 28; Core.Landforms.ShortWave = 350;
                    break;
            }
        }
    }
}
