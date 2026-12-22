using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace HomebrewRadio.Core
{
    /// One band of the radio dial. Frequencies are compared as whole steps from Min, never as floats.
    public sealed class BandSpec
    {
        public Band Band;
        public float Min, Max, Step;
        /// How far apart two stations must be to sound apart: the game's capture width (mainscript.FRTFM / FRTAM, read in
        /// game; until then a safe guess).
        public float Gap;

        public int Steps => (int)Math.Round((Max - Min) / Step);
        public int ToStep(float f) => (int)Math.Round((f - Min) / Step);
        public float ToFreq(int step) => (float)Math.Round(Min + step * Step, Band == Band.FM ? 2 : 0);
        public int GapSteps => Math.Max(1, (int)Math.Ceiling(Gap / Step - 1e-4));
        public bool InRange(float f) => f >= Min - Step * 0.5f && f <= Max + Step * 0.5f;
        public string Format(float f) => (Band == Band.FM ? "FM " : "AM ") + f.ToString(Band == Band.FM ? "0.0" : "0", CultureInfo.InvariantCulture);

        /// The game's capture widths (mainscript.FRTFM 0.4, FRTAM 20, read in game); the band edges are replaced by a radio's own.
        public static BandSpec DefaultFm() => new BandSpec { Band = Band.FM, Min = 88f, Max = 108f, Step = 0.1f, Gap = 0.4f };
        public static BandSpec DefaultAm() => new BandSpec { Band = Band.AM, Min = 530f, Max = 1610f, Step = 10f, Gap = 20f };
    }

    public struct Slot
    {
        public Band Band;
        public float Freq;
        public Slot(Band b, float f) { Band = b; Freq = f; }
        public override string ToString() => (Band == Band.FM ? "FM " : "AM ") + Freq.ToString(CultureInfo.InvariantCulture);
    }

    /// Where stations sit on the dial: ours never on top of the game's or each other (decision 2: every station has its
    /// own frequency). Deterministic: the same inputs give the same dial on every machine.
    public sealed class Dial
    {
        public readonly BandSpec Fm, Am;
        /// Frequencies taken by the game's stations (both bands).
        public readonly List<Slot> GameStations = new List<Slot>();

        public Dial(BandSpec fm = null, BandSpec am = null) { Fm = fm ?? BandSpec.DefaultFm(); Am = am ?? BandSpec.DefaultAm(); }

        public BandSpec Spec(Band b) => b == Band.FM ? Fm : Am;

        /// Snapped to the band's grid and clamped into it.
        public float Snap(Band b, float f)
        {
            var s = Spec(b);
            int st = Math.Max(0, Math.Min(s.Steps, s.ToStep(f)));
            return s.ToFreq(st);
        }

        /// Is f free of the game's stations and of `taken`?
        public bool IsFree(Band b, float f, IEnumerable<Slot> taken)
        {
            var s = Spec(b);
            if (!s.InRange(f)) return false;
            int st = s.ToStep(f), gap = s.GapSteps;
            foreach (var o in GameStations.Concat(taken ?? Enumerable.Empty<Slot>()))
                if (o.Band == b && Math.Abs(s.ToStep(o.Freq) - st) < gap) return false;
            return true;
        }

        /// The free frequency nearest `want` (outwards, the lower one first on a tie), or null when the band is full.
        public float? NearestFree(Band b, float want, IEnumerable<Slot> taken)
        {
            var s = Spec(b);
            var takenList = taken?.ToList() ?? new List<Slot>();
            int start = Math.Max(0, Math.Min(s.Steps, s.ToStep(want)));
            for (int d = 0; d <= s.Steps; d++)
            {
                if (start - d >= 0 && IsFree(b, s.ToFreq(start - d), takenList)) return s.ToFreq(start - d);
                if (d > 0 && start + d <= s.Steps && IsFree(b, s.ToFreq(start + d), takenList)) return s.ToFreq(start + d);
            }
            return null;
        }

        /// Where a new station goes when nothing says: near the middle of FM, spread out from there.
        public float DefaultTarget(Band b) => b == Band.FM ? 99.0f : 1200f;

        public sealed class Request
        {
            public string Id;
            /// From the config (the player's own choice, kept), else null.
            public Slot? Saved;
            /// From station.txt, else null.
            public Slot? Wanted;
        }

        public sealed class Result
        {
            public string Id;
            public Slot Slot;
            /// Why it is not where it was asked to be ("" when it is): for the station's status line.
            public string Note = "";
            public bool Placed = true;
        }

        /// Gives every station a frequency. Order of trust: a saved choice (config), then station.txt, then a default.
        /// Saved choices are placed first (in id order), so a new station can never push an old one off its frequency.
        public List<Result> Assign(IEnumerable<Request> requests)
        {
            var reqs = requests.OrderBy(r => r.Id, StringComparer.OrdinalIgnoreCase).ToList();
            var taken = new List<Slot>();
            var res = new Dictionary<string, Result>(StringComparer.OrdinalIgnoreCase);
            // pass 1: saved choices that are still free
            foreach (var r in reqs)
                if (r.Saved is Slot s && IsFree(s.Band, Snap(s.Band, s.Freq), taken))
                {
                    var slot = new Slot(s.Band, Snap(s.Band, s.Freq));
                    taken.Add(slot); res[r.Id] = new Result { Id = r.Id, Slot = slot };
                }
            // pass 2: the rest, at what they ask for or the nearest free
            foreach (var r in reqs)
            {
                if (res.ContainsKey(r.Id)) continue;
                Slot ask = r.Saved ?? r.Wanted ?? new Slot(Band.FM, DefaultTarget(Band.FM));
                bool asked = r.Saved != null || r.Wanted != null;
                var f = NearestFree(ask.Band, Snap(ask.Band, ask.Freq), taken);
                var band = ask.Band;
                if (f == null) { band = ask.Band == Band.FM ? Band.AM : Band.FM; f = NearestFree(band, DefaultTarget(band), taken); }
                if (f == null) { res[r.Id] = new Result { Id = r.Id, Placed = false, Note = "no free frequency left" }; continue; }
                var slot = new Slot(band, f.Value);
                taken.Add(slot);
                string note = "";
                if (asked && (band != ask.Band || Math.Abs(Spec(band).ToStep(f.Value) - Spec(band).ToStep(Snap(ask.Band, ask.Freq))) > 0))
                    note = Spec(ask.Band).Format(Snap(ask.Band, ask.Freq)) + " is taken; moved to " + Spec(band).Format(f.Value);
                res[r.Id] = new Result { Id = r.Id, Slot = slot, Note = note };
            }
            return reqs.Select(r => res[r.Id]).ToList();
        }

        /// A player's station as published in a session.
        public sealed class Published
        {
            public int Player;
            public string Id, Name;
            public Slot Slot;
            public StationKind Kind;
            public string Url;
        }

        public sealed class SessionStation
        {
            public Published Station;
            public Slot Slot;
            public bool Moved => Slot.Band != Station.Slot.Band || Math.Abs(Slot.Freq - Station.Slot.Freq) > 1e-3f;
        }

        /// Everyone's stations on one dial: the host's first, then by player id, each player's in id order; a clash moves
        /// the later station to the nearest free frequency for this session only. Every machine gets the same dial.
        public List<SessionStation> Merge(IEnumerable<Published> all)
        {
            var ordered = all.Where(p => p != null && p.Kind != StationKind.Empty)
                             .OrderBy(p => p.Player).ThenBy(p => p.Id, StringComparer.Ordinal).ToList();
            var taken = new List<Slot>();
            var outp = new List<SessionStation>();
            foreach (var p in ordered)
            {
                var want = new Slot(p.Slot.Band, Snap(p.Slot.Band, p.Slot.Freq));
                float? f = IsFree(want.Band, want.Freq, taken) ? want.Freq : NearestFree(want.Band, want.Freq, taken);
                if (f == null) continue;   // a full band: the station is left out of the session
                var slot = new Slot(want.Band, f.Value);
                taken.Add(slot);
                outp.Add(new SessionStation { Station = p, Slot = slot });
            }
            return outp;
        }

        /// The station a radio tuned to `f` hears, as the game picks: the nearest by frequency. Returns the index into
        /// `ours` when one of ours is nearer than every game station (ties go to the game's), else -1.
        public int Nearest(Band b, float f, IList<Slot> ours, out float distance)
        {
            distance = float.MaxValue;
            float gameBest = float.MaxValue;
            foreach (var g in GameStations) if (g.Band == b) gameBest = Math.Min(gameBest, Math.Abs(g.Freq - f));
            int best = -1;
            for (int i = 0; i < ours.Count; i++)
            {
                if (ours[i].Band != b) continue;
                float d = Math.Abs(ours[i].Freq - f);
                if (d < distance) { distance = d; best = i; }
            }
            if (best >= 0 && distance < gameBest) return best;
            distance = gameBest;
            return -1;
        }
    }
}
