using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace HomebrewRadio.Core
{
    /// What one player tells the others in a session (decision 3), as bytes: kept small and checked on reading.
    ///  - Stations: each enabled station's id, name, band, frequency, kind and (streams only) URL. No file names or paths.
    ///  - NowPlaying: which track a music station plays, as a fingerprint, and when it started on the session clock.
    ///    The title only when the owner turned "share what's playing" on.
    public static class Wire
    {
        public const byte StationsVersion = 1, NowPlayingVersion = 1;
        public const int MaxStations = 64, MaxName = 64, MaxUrl = 512, MaxTitle = 128;

        public static byte[] WriteStations(IList<Dial.Published> stations)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms, Encoding.UTF8);
            w.Write(StationsVersion);
            // a stream address too long to send is left out, never cut (a cut address doesn't play)
            stations = stations.Where(x => x.Kind != StationKind.Stream || Encoding.UTF8.GetByteCount(x.Url ?? "") <= MaxUrl).ToList();
            int n = Math.Min(stations.Count, MaxStations);
            w.Write((byte)n);
            for (int i = 0; i < n; i++)
            {
                var s = stations[i];
                Str(w, s.Id, MaxName); Str(w, s.Name, MaxName);
                w.Write((byte)s.Slot.Band); w.Write(s.Slot.Freq); w.Write((byte)s.Kind);
                Str(w, s.Kind == StationKind.Stream ? s.Url : "", MaxUrl);
            }
            return ms.ToArray();
        }

        /// null when the bytes are not a stations record this version can read.
        public static List<Dial.Published> ReadStations(byte[] data, int player)
        {
            try
            {
                var r = new BinaryReader(new MemoryStream(data ?? new byte[0]), Encoding.UTF8);
                if (r.ReadByte() != StationsVersion) return null;
                int n = r.ReadByte();
                if (n > MaxStations) return null;
                var list = new List<Dial.Published>(n);
                for (int i = 0; i < n; i++)
                {
                    var p = new Dial.Published { Player = player, Id = Str(r, MaxName), Name = Str(r, MaxName) };
                    byte band = r.ReadByte(); float f = r.ReadSingle(); byte kind = r.ReadByte();
                    p.Url = Str(r, MaxUrl);
                    if (band > 1 || kind > 2 || float.IsNaN(f) || float.IsInfinity(f) || f <= 0) return null;
                    if (kind == (byte)StationKind.Stream && !Playlists.IsStreamUrl(p.Url)) return null;
                    p.Slot = new Slot((Band)band, f); p.Kind = (StationKind)kind;
                    if (p.Kind != StationKind.Stream) p.Url = null;
                    list.Add(p);
                }
                return r.BaseStream.Position == r.BaseStream.Length ? list : null;
            }
            catch (EndOfStreamException) { return null; }
            catch (IOException) { return null; }
            catch (ArgumentException) { return null; }
        }

        public sealed class NowPlaying
        {
            public string StationId;
            public byte[] Track;          // Fingerprint.Size bytes, or empty: nothing plays
            public double StartedAt;      // session clock
            public string Title;          // null unless shared
        }

        public static byte[] WriteNowPlaying(NowPlaying np)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms, Encoding.UTF8);
            w.Write(NowPlayingVersion);
            Str(w, np.StationId, MaxName);
            var t = np.Track ?? new byte[0];
            w.Write((byte)(t.Length == Fingerprint.Size ? t.Length : 0));
            if (t.Length == Fingerprint.Size) w.Write(t);
            w.Write(np.StartedAt);
            w.Write(np.Title != null);
            if (np.Title != null) Str(w, np.Title, MaxTitle);
            return ms.ToArray();
        }

        public static NowPlaying ReadNowPlaying(byte[] data)
        {
            try
            {
                var r = new BinaryReader(new MemoryStream(data ?? new byte[0]), Encoding.UTF8);
                if (r.ReadByte() != NowPlayingVersion) return null;
                var np = new NowPlaying { StationId = Str(r, MaxName) };
                int tl = r.ReadByte();
                if (tl != 0 && tl != Fingerprint.Size) return null;
                np.Track = r.ReadBytes(tl);
                if (np.Track.Length != tl) return null;
                np.StartedAt = r.ReadDouble();
                if (double.IsNaN(np.StartedAt) || double.IsInfinity(np.StartedAt)) return null;
                if (r.ReadBoolean()) np.Title = Str(r, MaxTitle);
                return r.BaseStream.Position == r.BaseStream.Length ? np : null;
            }
            catch (EndOfStreamException) { return null; }
            catch (IOException) { return null; }
            catch (ArgumentException) { return null; }
        }

        public const byte DialVersion = 1;
        public const int MaxNowPlaying = 64;
        /// RevaMP's record limit is 8 KB: the dial keeps to this, stations first (up to StationBudget), then what plays.
        public const int DialBudget = 7900, StationBudget = 5600;

        /// One player's whole dial record (Session.cs): their stations, and what their music stations play.
        public static byte[] WriteDial(IList<Dial.Published> stations, IList<NowPlaying> nows)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms, Encoding.UTF8);
            w.Write(DialVersion);
            // as many stations as fit the budget, in the order given
            var take = new List<Dial.Published>(stations ?? new List<Dial.Published>());
            var st = WriteStations(take);
            while (st.Length > StationBudget && take.Count > 0) { take.RemoveAt(take.Count - 1); st = WriteStations(take); }
            w.Write((ushort)st.Length); w.Write(st);
            var parts = new List<byte[]>();
            int room = DialBudget - (int)ms.Length - 1;
            foreach (var np in (nows ?? new List<NowPlaying>()).Take(MaxNowPlaying))
            {
                var b = WriteNowPlaying(np);
                if (b.Length + 2 > room) break;
                parts.Add(b); room -= b.Length + 2;
            }
            w.Write((byte)parts.Count);
            foreach (var b in parts) { w.Write((ushort)b.Length); w.Write(b); }
            return ms.ToArray();
        }

        /// false when the bytes are not a dial record this version reads (nothing is taken from it then).
        public static bool ReadDial(byte[] data, int player, out List<Dial.Published> stations, out List<NowPlaying> nows)
        {
            stations = new List<Dial.Published>(); nows = new List<NowPlaying>();
            try
            {
                var r = new BinaryReader(new MemoryStream(data ?? new byte[0]), Encoding.UTF8);
                if (r.ReadByte() != DialVersion) return false;
                int sl = r.ReadUInt16();
                var st = ReadStations(r.ReadBytes(sl), player);
                if (st == null) return false;
                int n = r.ReadByte();
                if (n > MaxNowPlaying) return false;
                var list = new List<NowPlaying>(n);
                for (int i = 0; i < n; i++)
                {
                    int l = r.ReadUInt16();
                    var np = ReadNowPlaying(r.ReadBytes(l));
                    if (np == null) return false;
                    list.Add(np);
                }
                if (r.BaseStream.Position != r.BaseStream.Length) return false;
                stations = st; nows = list;
                return true;
            }
            catch (EndOfStreamException) { stations = new List<Dial.Published>(); nows = new List<NowPlaying>(); return false; }
            catch (IOException) { stations = new List<Dial.Published>(); nows = new List<NowPlaying>(); return false; }
        }

        /// A string of at most `max` UTF-8 bytes (cut at a character boundary), its length in a ushort.
        static void Str(BinaryWriter w, string s, int max)
        {
            var b = Encoding.UTF8.GetBytes(s ?? "");
            int n = Math.Min(b.Length, max);
            while (n > 0 && n < b.Length && (b[n] & 0xC0) == 0x80) n--;   // don't split a character
            w.Write((ushort)n);
            w.Write(b, 0, n);
        }

        static string Str(BinaryReader r, int max)
        {
            int n = r.ReadUInt16();
            if (n > max) throw new IOException("string too long");
            var b = r.ReadBytes(n);
            if (b.Length != n) throw new EndOfStreamException();
            return Encoding.UTF8.GetString(b);
        }
    }
}
