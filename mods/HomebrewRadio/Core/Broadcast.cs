using System;
using System.Collections.Generic;

namespace HomebrewRadio.Core
{
    /// A station's clock: which item plays and how far in, at any time, whether anyone listens or not ("live", as the
    /// game's own stations) or paused while nobody listens ("resume"). Times are seconds on any monotonic clock (the
    /// game's Time.unscaledTimeAsDouble in single player, the session clock in multiplayer). Not thread-safe: the main
    /// thread owns it.
    ///
    /// Besides music it schedules the station's commercial, talk and segue libraries: after a music track ends (never
    /// mid-track) a due commercial is played, then a due talk, then a due segue, before the next music track. Each
    /// library rotates with its own shuffle bag (every item once before repeats, never the same twice in a row).
    /// Song and minute rules are deterministic from the item lengths and the clock, and a long catch-up plays at most
    /// one of each due segment at a boundary instead of a burst of all the missed ones.
    public sealed class Broadcast
    {
        /// Assumed length of a track whose length isn't known yet (read from its header at scan time, or the loaded clip).
        public const double UnknownSeconds = 210;
        /// The shortest a track counts as (a broken file reporting 0 s must not spin the clock).
        public const double MinSeconds = 1;
        /// Bound on catching up through whole items at once (a week away of short items stays exact).
        private const int CatchUpGuard = 100000;

        private BroadcastSetup _setup;
        public int TrackCount => _setup.MusicCount;
        public Order Order = Order.Shuffle;
        public bool Live = true;

        public int Current => _curIndex;
        public ItemKind CurrentKind => _curKind;
        public int CurrentIndex => _curIndex;
        /// The clock time the current item started (its offset 0).
        public double StartedAt { get; private set; }

        private ItemKind _curKind = ItemKind.Music;
        private int _curIndex = -1, _lastMusicIndex = -1;
        private readonly Random _rng;
        private readonly List<int> _bag = new List<int>();
        private bool _listening = true;
        private double _pausedAt;
        /// Bumped whenever Current or StartedAt jumps (a new item, a skip, a seek): players reload or seek on a change.
        public int Version { get; private set; }

        // Segment rotation: one bag/RNG per library.
        private readonly SegmentBag[] _segBags = new SegmentBag[4];
        private readonly int[] _lastSegIndex = { -1, -1, -1, -1 };
        // Schedule state, in station-clock seconds/items.
        private int _songsSinceCommercial, _songsSinceTalk, _songsSinceSegue;
        private double _nextCommercialAt, _nextTalkAt, _nextSegueAt;
        /// Station-clock seconds when the current item started (advanced by whole item lengths).
        private double _elapsedAtItemStart;

        /// A music station with no segments (the original constructor, kept for callers/tests).
        public Broadcast(int trackCount, Func<int, double?> length, int seed)
            : this(new BroadcastSetup { MusicCount = Math.Max(0, trackCount), MusicLength = length }, seed)
        {
        }

        /// A station with music and optional segment libraries/rules. seed: stable per station (see SeedOf), so the
        /// schedule is deterministic for the same files and seed.
        public Broadcast(BroadcastSetup setup, int seed)
        {
            _setup = setup ?? new BroadcastSetup();
            _setup.MusicCount = Math.Max(0, _setup.MusicCount);
            _rng = new Random(seed);
            for (int k = 1; k <= 3; k++) _segBags[k] = new SegmentBag(MixSeed(seed, k));
            ResetTimers(0);
        }

        /// Stable 32-bit seed for a station id (FNV-1a), independent of the runtime's randomized string hash.
        public static int SeedOf(string id)
        {
            uint h = 2166136261u;
            foreach (char c in id ?? "") { h ^= c; h *= 16777619u; }
            return unchecked((int)h);
        }

        static int MixSeed(int seed, int salt)
        {
            unchecked
            {
                uint x = (uint)seed * 2654435761u + (uint)salt * 2246822519u + 374761393u;
                x ^= x >> 15; x *= 2246822519u; x ^= x >> 13; x *= 3266489917u; x ^= x >> 16;
                return (int)x;
            }
        }

        sealed class SegmentBag
        {
            private readonly Random _rng;
            private readonly List<int> _bag = new List<int>();
            private int _count = -1;
            public SegmentBag(int seed) { _rng = new Random(seed); }
            public void Reset() { _bag.Clear(); _count = -1; }
            public int Next(int cur, int count)
            {
                if (count <= 0) return -1;
                if (count == 1) return 0;
                if (count != _count) { _bag.Clear(); _count = count; }
                bool refill = _bag.Count == 0;
                if (refill) for (int i = 0; i < count; i++) _bag.Add(i);
                int k = _rng.Next(_bag.Count);
                // never the same twice in a row across a bag refill: swap the first draw with another item
                if (refill && cur >= 0 && _bag[k] == cur)
                {
                    int other = _rng.Next(_bag.Count - 1);
                    if (other >= k) other++;
                    int tmp = _bag[k]; _bag[k] = _bag[other]; _bag[other] = tmp;
                }
                int n = _bag[k];
                _bag.RemoveAt(k);
                return n;
            }
        }

        static double RuleInterval(SegmentRule rule) => rule != null && rule.Mode == RuleMode.EveryMinutes ? rule.N * 60.0 : double.PositiveInfinity;

        void ResetTimers(double elapsed)
        {
            _songsSinceCommercial = _songsSinceTalk = _songsSinceSegue = 0;
            _nextCommercialAt = double.IsInfinity(RuleInterval(_setup.RuleOf(ItemKind.Commercial))) ? double.PositiveInfinity : elapsed + RuleInterval(_setup.RuleOf(ItemKind.Commercial));
            _nextTalkAt = double.IsInfinity(RuleInterval(_setup.RuleOf(ItemKind.Talk))) ? double.PositiveInfinity : elapsed + RuleInterval(_setup.RuleOf(ItemKind.Talk));
            _nextSegueAt = double.IsInfinity(RuleInterval(_setup.RuleOf(ItemKind.Segue))) ? double.PositiveInfinity : elapsed + RuleInterval(_setup.RuleOf(ItemKind.Segue));
            for (int k = 1; k <= 3; k++) { _lastSegIndex[k] = -1; _segBags[k].Reset(); }
        }

        public double Length(int i) => Length(ItemKind.Music, i);

        public double Length(ItemKind kind, int i)
        {
            var l = _setup.RawLength(kind, i);
            return l.HasValue && !double.IsNaN(l.Value) && !double.IsInfinity(l.Value) ? Math.Max(MinSeconds, l.Value) : UnknownSeconds;
        }

        /// Starts the station at `now` (a random track when shuffling, the first otherwise), `offset` seconds into it.
        public void Start(double now, double offset = 0)
        {
            if (_setup.MusicCount == 0) { _curKind = ItemKind.Music; _curIndex = -1; return; }
            int first = Order == Order.Shuffle ? FromBag(-1) : 0;
            _curKind = ItemKind.Music; _curIndex = first; _lastMusicIndex = first;
            StartedAt = now - Math.Max(0, offset);
            _pausedAt = now;
            _elapsedAtItemStart = 0;
            ResetTimers(0);
            Version++;
        }

        /// The item and offset at `now`, moving past items that have ended. Returns the current item's index (for
        /// music, the track index; check CurrentKind for which library). A live station that was not looked at for a
        /// long time catches up without stepping through thousands of items one per frame.
        public int Position(double now, out double offset)
        {
            offset = 0;
            if (_setup.MusicCount == 0) { _curKind = ItemKind.Music; _curIndex = -1; return -1; }
            if (_curIndex < 0 || _curIndex >= _setup.Count(_curKind)) Start(now);
            double clock = _listening || Live ? now : _pausedAt;
            double t = clock - StartedAt;
            if (t < 0) { StartedAt = clock; t = 0; }
            int guard = 0;
            double len;
            while (t >= (len = Length(_curKind, _curIndex)))
            {
                t -= len;
                StartedAt += len;
                _elapsedAtItemStart += len;
                AdvanceAfterCurrent();
                Version++;
                if (++guard > CatchUpGuard)
                {
                    // too far ahead to step every item: keep the current item, jump to its right offset, and let the
                    // next boundary catch up at most one of each due segment (never a burst of old ones)
                    double curLen = Length(_curKind, _curIndex);
                    double rem = curLen > 0 ? t % curLen : 0;
                    _elapsedAtItemStart += t - rem;
                    _songsSinceCommercial = _songsSinceTalk = _songsSinceSegue = 0;
                    t = rem;
                    StartedAt = clock - t;
                    if (_setup.RuleOf(ItemKind.Commercial).Mode == RuleMode.EveryMinutes) _nextCommercialAt = _elapsedAtItemStart;
                    if (_setup.RuleOf(ItemKind.Talk).Mode == RuleMode.EveryMinutes) _nextTalkAt = _elapsedAtItemStart;
                    if (_setup.RuleOf(ItemKind.Segue).Mode == RuleMode.EveryMinutes) _nextSegueAt = _elapsedAtItemStart;
                    break;
                }
            }
            offset = Math.Max(0, t);
            return _curIndex;
        }

        /// Next item now (the skip key): skips the current segment or music track to the next scheduled item.
        public void Skip(double now)
        {
            if (_setup.MusicCount == 0) return;
            Position(now, out double off);
            if (_curIndex < 0) return;
            double clock = _listening || Live ? now : _pausedAt;
            _elapsedAtItemStart += Math.Max(0, off);
            StartedAt = clock;
            AdvanceAfterCurrent();
            Version++;
        }

        /// Follow another machine's broadcast (multiplayer, same files): this track started at `startedAt`.
        public void Follow(int track, double startedAt)
        {
            if (track < 0 || track >= _setup.MusicCount) return;
            if (_curKind == ItemKind.Music && track == _curIndex && Math.Abs(startedAt - StartedAt) < 0.25) return;
            _curKind = ItemKind.Music; _curIndex = track; _lastMusicIndex = track;
            StartedAt = startedAt;
            Version++;
        }

        /// A "resume" station stands still while nobody listens; a live one runs on. Call when a radio starts or stops
        /// hearing it.
        public void Listening(bool on, double now)
        {
            if (on == _listening) return;
            if (!Live)
            {
                if (!on) { Position(now, out _); _pausedAt = now; }
                else StartedAt += now - _pausedAt;
            }
            _listening = on;
        }

        /// The folder changed: keep playing what plays when it is still there (its new index), else start over.
        public void Retrack(int trackCount, int newIndexOfCurrent, double now)
        {
            _setup.MusicCount = Math.Max(0, trackCount);
            _bag.Clear();
            if (_setup.MusicCount == 0) { _curIndex = -1; Version++; return; }
            if (newIndexOfCurrent >= 0 && newIndexOfCurrent < _setup.MusicCount)
            {
                if (_curKind != ItemKind.Music || newIndexOfCurrent != _curIndex) { _curKind = ItemKind.Music; _curIndex = newIndexOfCurrent; _lastMusicIndex = newIndexOfCurrent; Version++; }
            }
            else Start(now);
        }

        /// The folder changed with segments: keep the current item when it is still in the new item lists, else restart.
        public void Retrack(BroadcastSetup setup, ItemKind currentKind, int newIndexOfCurrent, double now)
        {
            var old = _setup;
            _setup = setup ?? new BroadcastSetup();
            _setup.MusicCount = Math.Max(0, _setup.MusicCount);
            if (old == null || old.MusicCount != _setup.MusicCount || old.CommercialCount != _setup.CommercialCount || old.TalkCount != _setup.TalkCount || old.SegueCount != _setup.SegueCount)
            {
                _bag.Clear();
                for (int k = 1; k <= 3; k++) { _segBags[k].Reset(); _lastSegIndex[k] = -1; }
            }
            _nextCommercialAt = double.IsInfinity(RuleInterval(_setup.RuleOf(ItemKind.Commercial))) ? double.PositiveInfinity : _elapsedAtItemStart + RuleInterval(_setup.RuleOf(ItemKind.Commercial));
            _nextTalkAt = double.IsInfinity(RuleInterval(_setup.RuleOf(ItemKind.Talk))) ? double.PositiveInfinity : _elapsedAtItemStart + RuleInterval(_setup.RuleOf(ItemKind.Talk));
            _nextSegueAt = double.IsInfinity(RuleInterval(_setup.RuleOf(ItemKind.Segue))) ? double.PositiveInfinity : _elapsedAtItemStart + RuleInterval(_setup.RuleOf(ItemKind.Segue));
            if (_setup.MusicCount == 0) { _curKind = ItemKind.Music; _curIndex = -1; Version++; return; }
            if (newIndexOfCurrent >= 0 && newIndexOfCurrent < _setup.Count(currentKind))
            {
                bool changed = _curKind != currentKind || _curIndex != newIndexOfCurrent;
                _curKind = currentKind; _curIndex = newIndexOfCurrent;
                if (currentKind == ItemKind.Music) _lastMusicIndex = newIndexOfCurrent;
                if (changed) Version++;
            }
            else Start(now);
        }

        // ---------------------------------------------------------------- schedule

        int SongsSince(ItemKind kind) => kind == ItemKind.Commercial ? _songsSinceCommercial : kind == ItemKind.Talk ? _songsSinceTalk : _songsSinceSegue;

        bool Due(ItemKind kind)
        {
            var rule = _setup.RuleOf(kind);
            if (rule == null || !rule.Active || _setup.Count(kind) <= 0) return false;
            switch (rule.Mode)
            {
                case RuleMode.EverySongs: return SongsSince(kind) >= rule.N;
                case RuleMode.BetweenSongs: return kind == ItemKind.Segue && _songsSinceSegue >= 1;
                case RuleMode.EveryMinutes:
                    double next = kind == ItemKind.Commercial ? _nextCommercialAt : kind == ItemKind.Talk ? _nextTalkAt : _nextSegueAt;
                    return _elapsedAtItemStart >= next;
                default: return false;
            }
        }

        int PickSegment(ItemKind kind)
        {
            if (!Due(kind)) return -1;
            var rule = _setup.RuleOf(kind);
            int index = _segBags[(int)kind].Next(_lastSegIndex[(int)kind], _setup.Count(kind));
            if (index < 0) return -1;
            _lastSegIndex[(int)kind] = index;
            if (kind == ItemKind.Commercial) { _songsSinceCommercial = 0; if (rule.Mode == RuleMode.EveryMinutes) _nextCommercialAt = _elapsedAtItemStart + rule.N * 60.0; }
            else if (kind == ItemKind.Talk) { _songsSinceTalk = 0; if (rule.Mode == RuleMode.EveryMinutes) _nextTalkAt = _elapsedAtItemStart + rule.N * 60.0; }
            else { _songsSinceSegue = 0; if (rule.Mode == RuleMode.EveryMinutes) _nextSegueAt = _elapsedAtItemStart + rule.N * 60.0; }
            return index;
        }

        /// Called at a boundary (after an item finished, or on skip). Fixed order: commercial, then talk, then segue,
        /// then the next music track.
        void AdvanceAfterCurrent()
        {
            if (_curKind == ItemKind.Music)
            {
                _songsSinceCommercial++; _songsSinceTalk++; _songsSinceSegue++;
            }
            int index = PickSegment(ItemKind.Commercial);
            if (index >= 0) { _curKind = ItemKind.Commercial; _curIndex = index; return; }
            index = PickSegment(ItemKind.Talk);
            if (index >= 0) { _curKind = ItemKind.Talk; _curIndex = index; return; }
            index = PickSegment(ItemKind.Segue);
            if (index >= 0) { _curKind = ItemKind.Segue; _curIndex = index; return; }
            int next = NextMusic(_lastMusicIndex);
            _lastMusicIndex = next;
            _curKind = ItemKind.Music; _curIndex = next;
        }

        private int NextMusic(int cur)
        {
            if (_setup.MusicCount <= 1) return 0;
            switch (Order)
            {
                case Order.RepeatOne: return cur >= 0 && cur < _setup.MusicCount ? cur : 0;
                case Order.InOrder: return cur >= 0 ? (cur + 1) % _setup.MusicCount : 0;
                default: return FromBag(cur);
            }
        }

        /// No track again until every track was played (as the game's stations), and never the same twice in a row
        /// across a refill.
        private int FromBag(int cur)
        {
            bool refill = _bag.Count == 0;
            if (refill) for (int i = 0; i < _setup.MusicCount; i++) _bag.Add(i);
            int k = _rng.Next(_bag.Count);
            if (refill && cur >= 0 && _bag[k] == cur)
            {
                int other = _rng.Next(_bag.Count - 1);
                if (other >= k) other++;
                int tmp = _bag[k]; _bag[k] = _bag[other]; _bag[other] = tmp;
            }
            int n = _bag[k];
            _bag.RemoveAt(k);
            return n;
        }
    }
}
