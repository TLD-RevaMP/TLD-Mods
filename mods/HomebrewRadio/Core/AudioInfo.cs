using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace HomebrewRadio.Core
{
    /// A music file's title, artist and length, read from its own headers (no decoding): for the knob's now-playing text
    /// and the live clock of tracks nobody has loaded yet. Also where its audio starts and ends, without tags, for the
    /// fingerprint. Any field may be missing; never throws on a bad file.
    public sealed class AudioInfo
    {
        public string Title, Artist;
        public double? Seconds;
        /// The audio bytes, tags excluded where the format allows (MP3: ID3v2 before, ID3v1/APE after; FLAC: metadata
        /// blocks; WAV/AIFF: the data chunk).
        public long AudioStart, AudioEnd;

        public string Display(string path)
        {
            string t = string.IsNullOrWhiteSpace(Title) ? Path.GetFileNameWithoutExtension(path) : Title.Trim();
            return string.IsNullOrWhiteSpace(Artist) ? t : Artist.Trim() + " - " + t;
        }

        public static AudioInfo Read(string path)
        {
            var info = new AudioInfo();
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    info.AudioEnd = fs.Length;
                    var ext = Path.GetExtension(path).ToLowerInvariant();
                    switch (ext)
                    {
                        case ".mp3": ReadMp3(fs, info); break;
                        case ".flac": ReadFlac(fs, info); break;
                        case ".ogg": case ".oga": case ".opus": ReadOgg(fs, info); break;
                        case ".wav": ReadWav(fs, info); break;
                        case ".aif": case ".aiff": ReadAiff(fs, info); break;
                    }
                }
            }
            catch { }
            if (info.Seconds is double s && (double.IsNaN(s) || double.IsInfinity(s) || s <= 0)) info.Seconds = null;
            return info;
        }

        // ---------------------------------------------------------------- MP3

        static readonly int[,] Mp3Bitrates =   // [version index: 0 = MPEG1, 1 = MPEG2/2.5][layer index: 0 = I, 1 = II, 2 = III] x 16
        {
            { 0,32,64,96,128,160,192,224,256,288,320,352,384,416,448,0 }, { 0,32,48,56,64,80,96,112,128,160,192,224,256,320,384,0 },
            { 0,32,40,48,56,64,80,96,112,128,160,192,224,256,320,0 },
            { 0,32,48,56,64,80,96,112,128,144,160,176,192,224,256,0 }, { 0,8,16,24,32,40,48,56,64,80,96,112,128,144,160,0 },
            { 0,8,16,24,32,40,48,56,64,80,96,112,128,144,160,0 },
        };
        static readonly int[] Mp3Rates = { 44100, 48000, 32000 };

        static void ReadMp3(FileStream fs, AudioInfo info)
        {
            long start = SkipId3v2(fs, info);
            long end = fs.Length;
            // ID3v1 at the end, and an APE tag before it
            if (end - start >= 128)
            {
                var v1 = ReadAt(fs, end - 128, 128);
                if (v1.Length == 128 && v1[0] == 'T' && v1[1] == 'A' && v1[2] == 'G')
                {
                    end -= 128;
                    if (string.IsNullOrWhiteSpace(info.Title)) info.Title = Latin1(v1, 3, 30);
                    if (string.IsNullOrWhiteSpace(info.Artist)) info.Artist = Latin1(v1, 33, 30);
                }
            }
            if (end - start >= 32)
            {
                var ape = ReadAt(fs, end - 32, 32);
                if (ape.Length == 32 && Encoding.ASCII.GetString(ape, 0, 8) == "APETAGEX")
                {
                    long size = BitConverter.ToUInt32(ape, 12);
                    bool header = (ape[23] & 0x80) != 0;
                    if (size + (header ? 32 : 0) <= end - start) end -= size + (header ? 32 : 0);
                }
            }
            info.AudioStart = start; info.AudioEnd = end;

            // the first frame header (within 64 KB of the start: junk before it happens)
            var buf = ReadAt(fs, start, (int)Math.Min(65536 + 200, end - start));
            for (int i = 0; i + 4 <= buf.Length; i++)
            {
                if (buf[i] != 0xFF || (buf[i + 1] & 0xE0) != 0xE0) continue;
                int ver = (buf[i + 1] >> 3) & 3;      // 0 = 2.5, 2 = 2, 3 = 1
                int layer = (buf[i + 1] >> 1) & 3;    // 1 = III, 2 = II, 3 = I
                int bri = (buf[i + 2] >> 4) & 15, sri = (buf[i + 2] >> 2) & 3;
                if (ver == 1 || layer == 0 || bri == 0 || bri == 15 || sri == 3) continue;
                int li = 3 - layer;                    // 0 = I, 1 = II, 2 = III
                int rate = Mp3Rates[sri] / (ver == 3 ? 1 : ver == 2 ? 2 : 4);
                int kbps = Mp3Bitrates[(ver == 3 ? 0 : 3) + li, bri];
                int samplesPerFrame = li == 0 ? 384 : li == 1 ? 1152 : ver == 3 ? 1152 : 576;
                bool mono = ((buf[i + 3] >> 6) & 3) == 3;
                // Xing/Info (VBR) after the side information, or VBRI at a fixed 32 bytes after it
                int side = ver == 3 ? (mono ? 17 : 32) : (mono ? 9 : 17);
                int x = i + 4 + side;
                if (li == 2 && x + 16 <= buf.Length && (Tag(buf, x, "Xing") || Tag(buf, x, "Info")))
                {
                    uint flags = BE32(buf, x + 4);
                    if ((flags & 1) != 0) { uint frames = BE32(buf, x + 8); if (frames > 0) { info.Seconds = (double)frames * samplesPerFrame / rate; return; } }
                }
                int v = i + 4 + 32;
                if (v + 18 <= buf.Length && Tag(buf, v, "VBRI"))
                {
                    uint frames = BE32(buf, v + 14);
                    if (frames > 0) { info.Seconds = (double)frames * samplesPerFrame / rate; return; }
                }
                // constant bit rate
                info.Seconds = (end - start - i) * 8.0 / (kbps * 1000.0);
                return;
            }
        }

        /// Reads an ID3v2 tag at the start (title, artist) and returns where the audio starts.
        static long SkipId3v2(FileStream fs, AudioInfo info)
        {
            long pos = 0;
            // more than one tag in a row happens
            for (int n = 0; n < 4; n++)
            {
                var h = ReadAt(fs, pos, 10);
                if (h.Length < 10 || h[0] != 'I' || h[1] != 'D' || h[2] != '3') break;
                int major = h[3];
                int size = (h[6] & 0x7F) << 21 | (h[7] & 0x7F) << 14 | (h[8] & 0x7F) << 7 | (h[9] & 0x7F);
                bool footer = (h[5] & 0x10) != 0;
                if (size > 0 && size < 16 << 20) ParseId3Frames(ReadAt(fs, pos + 10, size), major, (h[5] & 0x40) != 0, info);
                pos += 10 + size + (footer ? 10 : 0);
            }
            return pos;
        }

        static void ParseId3Frames(byte[] b, int major, bool extended, AudioInfo info)
        {
            int p = 0;
            if (extended && b.Length >= 4)
            {
                int ext = major == 4 ? (b[0] & 0x7F) << 21 | (b[1] & 0x7F) << 14 | (b[2] & 0x7F) << 7 | (b[3] & 0x7F) : (int)BE32(b, 0) + 4;
                p = Math.Max(0, Math.Min(b.Length, ext));
            }
            bool v22 = major == 2;
            int hdr = v22 ? 6 : 10;
            while (p + hdr <= b.Length)
            {
                if (b[p] == 0) break;   // padding
                string id = Encoding.ASCII.GetString(b, p, v22 ? 3 : 4);
                int size = v22 ? b[p + 3] << 16 | b[p + 4] << 8 | b[p + 5]
                         : major == 4 ? (b[p + 4] & 0x7F) << 21 | (b[p + 5] & 0x7F) << 14 | (b[p + 6] & 0x7F) << 7 | (b[p + 7] & 0x7F)
                         : (int)BE32(b, p + 4);
                p += hdr;
                if (size <= 0 || p + size > b.Length) break;
                if (id == "TIT2" || id == "TT2") info.Title = Id3Text(b, p, size);
                else if (id == "TPE1" || id == "TP1") info.Artist = Id3Text(b, p, size);
                p += size;
            }
        }

        static string Id3Text(byte[] b, int p, int size)
        {
            if (size < 1) return null;
            int enc = b[p];
            string s;
            switch (enc)
            {
                case 1: s = Encoding.Unicode.GetString(b, p + 1, size - 1); if (s.Length > 0 && (s[0] == '﻿' || s[0] == '￾')) { if (s[0] == '￾') s = Encoding.BigEndianUnicode.GetString(b, p + 3, size - 3); else s = s.Substring(1); } break;
                case 2: s = Encoding.BigEndianUnicode.GetString(b, p + 1, size - 1); break;
                case 3: s = Encoding.UTF8.GetString(b, p + 1, size - 1); break;
                default: s = Latin1(b, p + 1, size - 1); break;
            }
            int z = s.IndexOf('\0');   // several values: the first
            return (z >= 0 ? s.Substring(0, z) : s).Trim();
        }

        // ---------------------------------------------------------------- FLAC

        static void ReadFlac(FileStream fs, AudioInfo info)
        {
            long p = SkipId3v2(fs, info);
            var magic = ReadAt(fs, p, 4);
            if (magic.Length < 4 || Encoding.ASCII.GetString(magic) != "fLaC") return;
            p += 4;
            for (int n = 0; n < 128; n++)
            {
                var h = ReadAt(fs, p, 4);
                if (h.Length < 4) return;
                bool last = (h[0] & 0x80) != 0;
                int type = h[0] & 0x7F, len = h[1] << 16 | h[2] << 8 | h[3];
                if (type == 0 && len >= 18)
                {
                    var si = ReadAt(fs, p + 4, 18);
                    int rate = si[10] << 12 | si[11] << 4 | si[12] >> 4;
                    long total = (long)(si[13] & 0x0F) << 32 | (long)BE32(si, 14);
                    if (rate > 0 && total > 0) info.Seconds = (double)total / rate;
                }
                else if (type == 4 && len > 8 && len < 1 << 20) VorbisComments(ReadAt(fs, p + 4, len), 0, info);
                p += 4 + len;
                if (last) break;
            }
            info.AudioStart = p;
        }

        // ---------------------------------------------------------------- Ogg (Vorbis, Opus)

        static void ReadOgg(FileStream fs, AudioInfo info)
        {
            // the first packets from the first pages
            var packets = new List<byte[]>();
            var cur = new MemoryStream();
            long p = 0;
            int rate = 0, preSkip = 0;
            long firstAudioPage = -1;
            for (int page = 0; page < 64 && packets.Count < 3; page++)
            {
                var h = ReadAt(fs, p, 27);
                if (h.Length < 27 || Encoding.ASCII.GetString(h, 0, 4) != "OggS") break;
                int segs = h[26];
                var table = ReadAt(fs, p + 27, segs);
                if (table.Length < segs) break;
                long body = p + 27 + segs, len = 0;
                foreach (var s in table) len += s;
                var data = ReadAt(fs, body, (int)len);
                int off = 0;
                foreach (var s in table)
                {
                    cur.Write(data, off, Math.Min(s, data.Length - off)); off += s;
                    if (s < 255) { packets.Add(cur.ToArray()); cur.SetLength(0); if (packets.Count >= 3) break; }
                }
                p = body + len;
            }
            firstAudioPage = p;
            foreach (var pk in packets)
            {
                if (pk.Length >= 16 && pk[0] == 1 && Encoding.ASCII.GetString(pk, 1, 6) == "vorbis") rate = (int)BitConverter.ToUInt32(pk, 12);
                else if (pk.Length >= 19 && Encoding.ASCII.GetString(pk, 0, 8) == "OpusHead") { rate = 48000; preSkip = BitConverter.ToUInt16(pk, 10); }
                else if (pk.Length > 7 && pk[0] == 3 && Encoding.ASCII.GetString(pk, 1, 6) == "vorbis") VorbisComments(pk, 7, info);
                else if (pk.Length > 8 && Encoding.ASCII.GetString(pk, 0, 8) == "OpusTags") VorbisComments(pk, 8, info);
            }
            info.AudioStart = firstAudioPage;
            // the length: the last page's granule position
            if (rate > 0)
            {
                int tail = (int)Math.Min(fs.Length, 65536 + 27);
                var t = ReadAt(fs, fs.Length - tail, tail);
                for (int i = t.Length - 27; i >= 0; i--)
                    if (t[i] == 'O' && t[i + 1] == 'g' && t[i + 2] == 'g' && t[i + 3] == 'S')
                    {
                        long g = BitConverter.ToInt64(t, i + 6);
                        if (g > 0) info.Seconds = (double)(g - preSkip) / rate;
                        break;
                    }
            }
        }

        /// A Vorbis comment block (Ogg Vorbis/Opus, FLAC): little-endian lengths, "KEY=value" entries.
        static void VorbisComments(byte[] b, int p, AudioInfo info)
        {
            if (p + 4 > b.Length) return;
            long vendor = BitConverter.ToUInt32(b, p); p += 4;
            if (vendor < 0 || p + vendor + 4 > b.Length) return;
            p += (int)vendor;
            uint count = BitConverter.ToUInt32(b, p); p += 4;
            for (uint i = 0; i < count && p + 4 <= b.Length; i++)
            {
                long len = BitConverter.ToUInt32(b, p); p += 4;
                if (len < 0 || p + len > b.Length) return;
                var s = Encoding.UTF8.GetString(b, p, (int)len); p += (int)len;
                int eq = s.IndexOf('=');
                if (eq <= 0) continue;
                var key = s.Substring(0, eq).ToUpperInvariant();
                if (key == "TITLE" && info.Title == null) info.Title = s.Substring(eq + 1).Trim();
                else if (key == "ARTIST" && info.Artist == null) info.Artist = s.Substring(eq + 1).Trim();
            }
        }

        // ---------------------------------------------------------------- WAV, AIFF

        static void ReadWav(FileStream fs, AudioInfo info)
        {
            var h = ReadAt(fs, 0, 12);
            if (h.Length < 12 || Encoding.ASCII.GetString(h, 0, 4) != "RIFF" || Encoding.ASCII.GetString(h, 8, 4) != "WAVE") return;
            long p = 12; uint byteRate = 0;
            while (p + 8 <= fs.Length)
            {
                var c = ReadAt(fs, p, 8);
                string id = Encoding.ASCII.GetString(c, 0, 4);
                long len = BitConverter.ToUInt32(c, 4);
                if (id == "fmt " && len >= 16) byteRate = BitConverter.ToUInt32(ReadAt(fs, p + 8, 16), 8);
                else if (id == "data")
                {
                    len = Math.Min(len, fs.Length - p - 8);
                    info.AudioStart = p + 8; info.AudioEnd = p + 8 + len;
                    if (byteRate > 0) info.Seconds = (double)len / byteRate;
                }
                else if (id == "LIST" && len >= 4 && len < 1 << 20)
                {
                    var l = ReadAt(fs, p + 8, (int)len);
                    if (Encoding.ASCII.GetString(l, 0, 4) == "INFO")
                        for (int q = 4; q + 8 <= l.Length;)
                        {
                            string sid = Encoding.ASCII.GetString(l, q, 4); int sl = (int)BitConverter.ToUInt32(l, q + 4);
                            if (sl < 0 || q + 8 + sl > l.Length) break;
                            var v = Encoding.UTF8.GetString(l, q + 8, sl).TrimEnd('\0').Trim();
                            if (sid == "INAM") info.Title = v; else if (sid == "IART") info.Artist = v;
                            q += 8 + sl + (sl & 1);
                        }
                }
                p += 8 + len + (len & 1);
            }
        }

        static void ReadAiff(FileStream fs, AudioInfo info)
        {
            var h = ReadAt(fs, 0, 12);
            if (h.Length < 12 || Encoding.ASCII.GetString(h, 0, 4) != "FORM") return;
            var kind = Encoding.ASCII.GetString(h, 8, 4);
            if (kind != "AIFF" && kind != "AIFC") return;
            long p = 12;
            while (p + 8 <= fs.Length)
            {
                var c = ReadAt(fs, p, 8);
                string id = Encoding.ASCII.GetString(c, 0, 4);
                long len = BE32(c, 4);
                if (id == "COMM" && len >= 18)
                {
                    var m = ReadAt(fs, p + 8, 18);
                    uint frames = BE32(m, 2);
                    double rate = Extended(m, 8);
                    if (rate > 0) info.Seconds = frames / rate;
                }
                else if (id == "SSND") { info.AudioStart = p + 16; info.AudioEnd = Math.Min(fs.Length, p + 8 + len); }
                else if (id == "NAME" && len < 4096) info.Title = Latin1(ReadAt(fs, p + 8, (int)len), 0, (int)len);
                else if (id == "AUTH" && len < 4096) info.Artist = Latin1(ReadAt(fs, p + 8, (int)len), 0, (int)len);
                p += 8 + len + (len & 1);
            }
        }

        /// An 80-bit IEEE extended float, big-endian (AIFF's sample rate).
        static double Extended(byte[] b, int p)
        {
            int exp = ((b[p] & 0x7F) << 8) | b[p + 1];
            ulong mant = 0;
            for (int i = 0; i < 8; i++) mant = (mant << 8) | b[p + 2 + i];
            if (exp == 0 && mant == 0) return 0;
            double v = mant * Math.Pow(2, exp - 16383 - 63);
            return (b[p] & 0x80) != 0 ? -v : v;
        }

        // ---------------------------------------------------------------- helpers

        internal static byte[] ReadAt(Stream s, long pos, int count)
        {
            if (pos < 0 || count <= 0 || pos >= s.Length) return new byte[0];
            count = (int)Math.Min(count, s.Length - pos);
            var b = new byte[count];
            s.Position = pos;
            int got = 0;
            while (got < count) { int n = s.Read(b, got, count - got); if (n <= 0) break; got += n; }
            if (got < count) Array.Resize(ref b, got);
            return b;
        }

        static bool Tag(byte[] b, int p, string t) => p + t.Length <= b.Length && Encoding.ASCII.GetString(b, p, t.Length) == t;
        static uint BE32(byte[] b, int p) => (uint)(b[p] << 24 | b[p + 1] << 16 | b[p + 2] << 8 | b[p + 3]);
        static string Latin1(byte[] b, int p, int n)
        {
            var sb = new StringBuilder(n);
            for (int i = p; i < p + n && i < b.Length; i++) { if (b[i] == 0) break; sb.Append((char)b[i]); }
            return sb.ToString().Trim();
        }
    }
}
