using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using BepInEx.Configuration;
using HomebrewRadio.Core;

namespace HomebrewRadio
{
    /// BepInEx ConfigurationManager's convention for setting attributes, read by name: RevaMP's settings card shows a
    /// ReadOnly setting as plain text (its newer builds; older ones show a text box).
    internal sealed class ConfigurationManagerAttributes
    {
        public bool? ReadOnly;
    }

    /// The stations as the game sees them: the folder read on a worker thread (Core.Library), each station's settings in
    /// this mod's config (a section per station, shown in RevaMP's mods-list settings card), and their frequencies
    /// (Core.Dial). Main thread except where it says.
    internal static class Stations
    {
        internal sealed class Live
        {
            public StationDef Def;
            public ConfigEntry<bool> Enabled;
            public ConfigEntry<Band> BandEntry;
            public ConfigEntry<float> Frequency;
            public ConfigEntry<Order> OrderEntry;
            public ConfigEntry<float> Volume;
            public ConfigEntry<string> Status;
            public Slot Slot;
            public bool Placed;
            public string Note = "";
        }

        internal static readonly Dial Dial = new Dial();
        internal static readonly List<Live> All = new List<Live>();
        private static readonly Dictionary<string, Live> Bound = new Dictionary<string, Live>(StringComparer.OrdinalIgnoreCase);
        /// Bumped when stations or frequencies change (players re-check what they play).
        internal static int Version;

        internal static int Scans;
        internal static double LastScanMs;
        internal static string LastError = "";

        private static readonly object Lock = new object();
        private static List<StationDef> _scanned;
        private static volatile bool _scanWanted = true;
        private static bool _reassign;
        private static bool _writing;
        private static bool _gameDialRead;

        /// Frequencies of the game's stations as read in the game (beta 16539689, M0b 2026-12-20), used until the world is
        /// loaded and the game's own list can be read.
        private static readonly float[] WikiFm = { 88.8f, 89.2f, 90.5f, 91.3f, 93.0f, 94.1f, 95.0f, 96.6f, 97.5f, 98.4f, 100.5f, 105.0f };
        private static readonly float[] WikiAm = { 630f, 800f, 1080f, 1330f };

        internal static void Start()
        {
            foreach (var f in WikiFm) Dial.GameStations.Add(new Slot(Band.FM, f));
            foreach (var f in WikiAm) Dial.GameStations.Add(new Slot(Band.AM, f));
            var t = new Thread(Worker) { IsBackground = true, Name = "HomebrewRadio folder", Priority = System.Threading.ThreadPriority.BelowNormal };
            t.Start();
        }

        // ---------------------------------------------------------------- worker thread

        private static void Worker()
        {
            var stamps = new Dictionary<string, DateTime>();
            DateTime rootStamp = DateTime.MinValue;
            var lastCheck = DateTime.MinValue;
            while (true)
            {
                try
                {
                    string root = Plugin.Root;
                    if (!_scanWanted && (DateTime.UtcNow - lastCheck).TotalSeconds >= 30)
                    {
                        lastCheck = DateTime.UtcNow;
                        // a new or removed station folder changes the root's time; a changed one its own tree's
                        if (Directory.Exists(root))
                        {
                            var rs = Directory.GetLastWriteTimeUtc(root);
                            if (rs != rootStamp) _scanWanted = true;
                            else foreach (var kv in stamps)
                                    if (Directory.Exists(kv.Key) && Library.Stamp(kv.Key) != kv.Value) { _scanWanted = true; break; }
                        }
                    }
                    if (_scanWanted)
                    {
                        _scanWanted = false;
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        EnsureRoot(root);
                        var list = Library.Scan(root);
                        rootStamp = Directory.Exists(root) ? Directory.GetLastWriteTimeUtc(root) : DateTime.MinValue;
                        stamps.Clear();
                        foreach (var s in list) stamps[s.Folder] = Library.Stamp(s.Folder);
                        LastScanMs = sw.Elapsed.TotalMilliseconds;
                        lock (Lock) _scanned = list;
                        lastCheck = DateTime.UtcNow;
                    }
                }
                catch (Exception e) { LastError = e.Message; }
                Thread.Sleep(500);
            }
        }

        private static void EnsureRoot(string root)
        {
            if (Directory.Exists(root)) return;
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, Library.ReadmeName), Library.Readme.Replace("\n", Environment.NewLine));
        }

        // ---------------------------------------------------------------- main thread

        /// From any thread: converted copies changed (or the converter got ready); the main thread refreshes.
        internal static void Rescanned() => _refresh = true;
        private static volatile bool _refresh;

        internal static void Tick()
        {
            if (_refresh) { _refresh = false; foreach (var l in All) Converter.Want(l.Def.Convertible); Version++; }
            if (Plugin.Rescan.Value) { Plugin.Rescan.Value = false; _scanWanted = true; }
            List<StationDef> got = null;
            lock (Lock) { if (_scanned != null) { got = _scanned; _scanned = null; } }
            if (got != null) Apply(got);
            if (!_gameDialRead && ReadGameDial()) { _gameDialRead = true; _reassign = true; }
            if (mainscript.s == null) _gameDialRead = false;   // a new world may have other stations
            if (_reassign) { _reassign = false; Assign(); }
        }

        private static void Apply(List<StationDef> defs)
        {
            Scans++;
            All.Clear();
            foreach (var d in defs)
            {
                // a station folder that goes away and comes back keeps its settings (and its one set of handlers)
                if (!Bound.TryGetValue(d.Id, out var l)) Bound[d.Id] = l = Bind(d);
                l.Def = d;
                All.Add(l);
            }
            _reassign = true;
            foreach (var l in All) Converter.Want(l.Def.Convertible);
            if (Plugin.Verbose.Value) Plugin.Log.LogInfo($"folder read: {All.Count} stations in {LastScanMs:F0} ms");
        }

        private static Live Bind(StationDef d)
        {
            string sec = "Station: " + d.Id;
            var st = d.Settings;
            var l = new Live
            {
                Def = d,
                Enabled = Plugin.Cfg.Bind(sec, "Enabled", true, "Off: this station is not on the dial."),
                BandEntry = Plugin.Cfg.Bind(sec, "Band", st.Band ?? Band.FM, "FM or AM."),
                Frequency = Plugin.Cfg.Bind(sec, "Frequency", 0f, "Where it is on the dial (FM in MHz, AM in kHz). 0: chosen for you. A frequency too close to another station moves to the nearest free one."),
                OrderEntry = Plugin.Cfg.Bind(sec, "Order", st.Order ?? d.DefaultOrder,
                    "Shuffle (every song once before any repeats), InOrder, or RepeatOne. A playlist of local files starts InOrder."),
                Volume = Plugin.Cfg.Bind(sec, "Volume", st.Volume ?? 1f, new ConfigDescription("This station's loudness on top of the radio's knob.", new AcceptableValueRange<float>(0f, 2f))),
                Status = Plugin.Cfg.Bind(sec, "Status", "", new ConfigDescription("What was found in the folder, and where the station is.", null,
                    new ConfigurationManagerAttributes { ReadOnly = true })),
            };
            l.Enabled.SettingChanged += (_, __) => { if (!_writing) _reassign = true; };
            l.BandEntry.SettingChanged += (_, __) => { if (!_writing) _reassign = true; };
            l.Frequency.SettingChanged += (_, __) => { if (!_writing) _reassign = true; };
            return l;
        }

        /// Gives every enabled station its frequency and writes it back to the settings (so it stays where it is).
        private static void Assign()
        {
            var on = All.Where(l => l.Enabled.Value && l.Def.Kind != StationKind.Empty).ToList();
            LoadFileWishes();
            var reqs = on.Select(l =>
            {
                Slot? wish = l.Def.Settings.Frequency is float f ? new Slot(l.Def.Settings.Band ?? (f > 300f ? Band.AM : Band.FM), f) : (Slot?)null;
                Slot? saved = l.Frequency.Value > 0f ? new Slot(l.BandEntry.Value, l.Frequency.Value) : (Slot?)null;
                // a station.txt frequency that is new or changed since we last read it wins over the saved one (the player
                // just asked for it); an old one doesn't (the settings card may have moved the station since)
                if (wish is Slot w)
                {
                    string key = w.ToString();
                    if (!FileWishes.TryGetValue(l.Def.Id, out var last) || last != key) { saved = w; FileWishes[l.Def.Id] = key; _wishesDirty = true; }
                }
                return new Dial.Request { Id = l.Def.Id, Saved = saved, Wanted = wish };
            }).ToList();
            SaveFileWishes();
            var res = Dial.Assign(reqs).ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);
            _writing = true;
            try
            {
                foreach (var l in All)
                {
                    if (!res.TryGetValue(l.Def.Id, out var r))
                    {
                        l.Placed = false; l.Note = l.Enabled.Value ? "" : "off";
                    }
                    else
                    {
                        l.Placed = r.Placed; l.Slot = r.Slot; l.Note = r.Note;
                        if (r.Placed)
                        {
                            if (l.BandEntry.Value != r.Slot.Band) l.BandEntry.Value = r.Slot.Band;
                            if (Math.Abs(l.Frequency.Value - r.Slot.Freq) > 1e-3f) l.Frequency.Value = r.Slot.Freq;
                        }
                    }
                    string status = l.Def.Status() + (l.Placed ? ", on " + Dial.Spec(l.Slot.Band).Format(l.Slot.Freq) : "") + (l.Note != "" ? " (" + l.Note + ")" : "");
                    if (l.Status.Value != status) l.Status.Value = status;
                }
            }
            finally { _writing = false; }
            Version++;
            if (Plugin.Verbose.Value)
                foreach (var l in All) Plugin.Log.LogInfo($"station '{l.Def.Name}': {l.Status.Value}");
        }

        /// What each station's station.txt asked for when we last read it ("id<TAB>FM 101.3" lines next to the config).
        private static readonly Dictionary<string, string> FileWishes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static bool _wishesLoaded, _wishesDirty;
        private static string WishesPath => Path.Combine(BepInEx.Paths.ConfigPath, "tldrevamp.homebrewradio.files.txt");

        private static void LoadFileWishes()
        {
            if (_wishesLoaded) return;
            _wishesLoaded = true;
            try
            {
                if (!File.Exists(WishesPath)) return;
                foreach (var line in File.ReadAllLines(WishesPath))
                {
                    int t = line.IndexOf('\t');
                    if (t > 0) FileWishes[line.Substring(0, t)] = line.Substring(t + 1).Trim();
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("station file wishes: " + e.Message); }
        }

        private static void SaveFileWishes()
        {
            if (!_wishesDirty) return;
            _wishesDirty = false;
            try { File.WriteAllLines(WishesPath, FileWishes.Select(kv => kv.Key + "\t" + kv.Value)); }
            catch (Exception e) { Plugin.Log.LogWarning("station file wishes: " + e.Message); }
        }

        /// The game's stations and its radios' dial, once a world is loaded (M0b checks these numbers).
        private static bool ReadGameDial()
        {
            var m = mainscript.s;
            if (m == null || m.radioChs == null || m.radioChsAM == null || m.radioChs.Count == 0) return false;
            Dial.GameStations.Clear();
            foreach (var c in m.radioChs) if (c != null) Dial.GameStations.Add(new Slot(Band.FM, c.FR));
            foreach (var c in m.radioChsAM) if (c != null) Dial.GameStations.Add(new Slot(Band.AM, c.FR));
            if (m.FRTFM > 0f) Dial.Fm.Gap = m.FRTFM;
            if (m.FRTAM > 0f) Dial.Am.Gap = m.FRTAM;
            var radio = UnityEngine.Object.FindObjectOfType<radioscript>();
            if (radio != null)
            {
                if (radio.FMmax > radio.FMmin && radio.FMStep > 0f) { Dial.Fm.Min = radio.FMmin; Dial.Fm.Max = radio.FMmax; Dial.Fm.Step = radio.FMStep; }
                if (radio.AMmax > radio.AMmin && radio.AMStep > 0f) { Dial.Am.Min = radio.AMmin; Dial.Am.Max = radio.AMmax; Dial.Am.Step = radio.AMStep; }
            }
            return true;
        }
    }
}
