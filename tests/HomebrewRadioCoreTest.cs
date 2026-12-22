// Homebrew Radio's game-free parts (mods/HomebrewRadio/Core): station folders, station files, the dial, the broadcast
// clock, tags and lengths, fingerprints, ICY metadata and the session records. The audio files are made here, tiny and
// silent: no music is needed or shipped.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HomebrewRadio.Core;

static class HomebrewRadioCoreTest
{
    static int checks, fails;
    static void Check(bool value, string message) { checks++; Console.WriteLine((value ? "PASS " : "FAIL ") + message); if (!value) fails++; }
    static bool Near(double? a, double b, double tol) => a.HasValue && Math.Abs(a.Value - b) <= tol;

    static int Main()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "hbr-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            StationTextChecks();
            SegmentRuleChecks();
            Check(Formats.IsTracker("a/b.MOD") && Formats.IsTracker("x.xm") && Formats.IsTracker("x.it") && Formats.IsTracker("x.s3m")
                  && !Formats.IsTracker("x.mp3") && !Formats.IsTracker("x.ogg") && !Formats.IsPlayable("x.mod") && Formats.IsConvertible("x.xm"),
                  "tracker modules play through the converter (Unity reports them 2^32 ms long), and are known as trackers");
            PlaylistChecks(tmp);
            AudioInfoChecks(tmp);
            FingerprintChecks(tmp);
            LibraryChecks(tmp);
            SegmentLibraryChecks(tmp);
            DialChecks();
            BroadcastChecks();
            SegmentScheduleChecks();
            IcyChecks();
            WireChecks();
            DirectoryChecks(tmp);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
        Console.WriteLine($"{checks - fails}/{checks} checks passed");
        return fails == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ station.txt

    static void StationTextChecks()
    {
        var s = StationSettings.Parse("﻿# mine\nname = Night Drive\r\nfrequency = FM 101,3\norder = in order\nvolume = 150%\nlive = no\nbogus\n");
        Check(s.Name == "Night Drive" && s.Band == Band.FM && Near(s.Frequency, 101.3, 1e-4), "station.txt: name, band and a comma frequency");
        Check(s.Order == Order.InOrder && Near(s.Volume, 1.5, 1e-4) && s.Live == false, "station.txt: order, volume in percent, live");
        var a = StationSettings.Parse("band = am\nfrequency = 1080 kHz\norder = repeat one\nvolume = 0.5");
        Check(a.Band == Band.AM && Near(a.Frequency, 1080, 0) && a.Order == Order.RepeatOne && Near(a.Volume, 0.5, 1e-4), "station.txt: AM in kHz, repeat one, volume as a fraction");
        var bad = StationSettings.Parse("frequency = loud\nvolume = 900%\norder = sideways");
        Check(bad.Frequency == null && Near(bad.Volume, 2, 0) && bad.Order == null, "station.txt: nonsense is ignored and volume is capped at 200 %");
        var back = StationSettings.Parse(s.Write());
        Check(back.Name == s.Name && back.Band == s.Band && Near(back.Frequency, 101.3, 1e-4) && back.Order == s.Order && Near(back.Volume, 1.5, 1e-4) && back.Live == false, "station.txt: what we write reads back the same");
        var r = StationSettings.Parse("commercials = every 3 songs\ntalk = every 2 mins\nsegues = between songs\n");
        Check(r.Commercials != null && r.Commercials.Mode == RuleMode.EverySongs && r.Commercials.N == 3
              && r.Talk != null && r.Talk.Mode == RuleMode.EveryMinutes && r.Talk.N == 2
              && r.Segues != null && r.Segues.Mode == RuleMode.BetweenSongs, "station.txt: commercials/talk/segues rules with singular/plural units");
        var alias = StationSettings.Parse("ads = every 5 minutes\ntalk = every 1 song\nsegues = yes\n");
        Check(alias.Commercials != null && alias.Commercials.Mode == RuleMode.EveryMinutes && alias.Commercials.N == 5
              && alias.Talk != null && alias.Talk.Mode == RuleMode.EverySongs && alias.Talk.N == 1
              && alias.Segues != null && alias.Segues.Mode == RuleMode.BetweenSongs, "station.txt: ads alias, minute/song singulars, segues = yes");
        var offs = StationSettings.Parse("commercials = off\nads = no\ntalk = off\nsegues = no\n");
        Check(offs.Commercials != null && offs.Commercials.Mode == RuleMode.Off && offs.Talk != null && offs.Talk.Mode == RuleMode.Off
              && offs.Segues != null && offs.Segues.Mode == RuleMode.Off, "station.txt: off/no rules are explicit off");
        var invalid = StationSettings.Parse("commercials = sometimes\ntalk = every 0 songs\nsegues = every -2 min\n");
        Check(invalid.Commercials == null && invalid.Talk == null && invalid.Segues == null, "station.txt: invalid segment rules are ignored (fall back to default)");
        var backRules = StationSettings.Parse(r.Write());
        Check(backRules.Commercials != null && backRules.Commercials.Equals(r.Commercials) && backRules.Talk != null && backRules.Talk.Equals(r.Talk)
              && backRules.Segues != null && backRules.Segues.Equals(r.Segues), "station.txt: segment rules written back read the same");
    }

    static void SegmentRuleChecks()
    {
        Check(SegmentRule.Parse(" every   3   SONGS ", false).Equals(SegmentRule.EverySongs(3)), "rule parse: spaces and case");
        Check(SegmentRule.Parse("every 2 minute", false).Equals(SegmentRule.EveryMinutes(2)), "rule parse: every N minute");
        Check(SegmentRule.Parse("every 1 mins", false).Equals(SegmentRule.EveryMinutes(1)), "rule parse: every N mins");
        Check(SegmentRule.Parse("between songs", true).Mode == RuleMode.BetweenSongs && SegmentRule.Parse("yes", true).Mode == RuleMode.BetweenSongs, "rule parse: segues between songs/yes");
        Check(SegmentRule.Parse("between songs", false) == null && SegmentRule.Parse("every 0 songs", false) == null && SegmentRule.Parse("", false) == null
              && SegmentRule.Parse("every 4 elephants", false) == null, "rule parse: invalid or empty is null");
        Check(SegmentRule.Off.ToString() == "off" && SegmentRule.EverySongs(3).ToString() == "every 3 songs" && SegmentRule.EveryMinutes(5).ToString() == "every 5 minutes"
              && SegmentRule.EveryMinutes(1).ToString() == "every 1 minute" && SegmentRule.BetweenSongs().ToString() == "between songs", "rule text for station.txt");
    }

    // ------------------------------------------------------------------ playlists

    static void PlaylistChecks(string tmp)
    {
        var pls = Playlists.Parse("x.pls", "[playlist]\nFile2=http://b.example/stream\nFile1=https://a.example/live.mp3\nTitle1=A Radio\nNumberOfEntries=2\n", tmp);
        Check(pls.Count == 2 && pls[0].Location == "https://a.example/live.mp3" && pls[0].Title == "A Radio" && pls[0].IsUrl, ".pls: entries in their number order, with titles");
        var m3u = Playlists.Parse("x.m3u", "#EXTM3U\n#EXTINF:123,Some Song\nmusic\\a.mp3\n\nrtsp://nope\nfile:///tmp/b.ogg\nhttp://c.example/s\n", tmp);
        Check(m3u.Count == 3 && m3u[0].Location == Path.Combine(tmp, "music", "a.mp3") && m3u[0].Title == "Some Song" && !m3u[0].IsUrl, ".m3u: a relative Windows path made absolute, its #EXTINF title");
        Check(m3u[1].Location == "/tmp/b.ogg" && m3u[2].IsUrl, ".m3u: file:// URLs become paths, rtsp is skipped");
        var url = Playlists.Parse("x.url", "[InternetShortcut]\r\nURL=http://radio.example:8000/stream\r\n", tmp);
        Check(url.Count == 1 && url[0].IsUrl && url[0].Location == "http://radio.example:8000/stream", ".url: the shortcut's address");
        Check(!Playlists.IsStreamUrl("ftp://x") && !Playlists.IsStreamUrl("nope") && Playlists.IsStreamUrl("https://x.example/a"), "only http(s) addresses are streams");
    }

    // ------------------------------------------------------------------ made-up audio files

    static byte[] Syncsafe(int n) => new[] { (byte)(n >> 21 & 0x7F), (byte)(n >> 14 & 0x7F), (byte)(n >> 7 & 0x7F), (byte)(n & 0x7F) };
    static byte[] BE(uint n) => new[] { (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n };

    static byte[] Id3v23(string title, string artist)
    {
        var frames = new MemoryStream();
        foreach (var (id, v) in new[] { ("TIT2", title), ("TPE1", artist) })
        {
            if (v == null) continue;
            var body = new List<byte> { 1, 0xFF, 0xFE };   // UTF-16 with a BOM
            body.AddRange(Encoding.Unicode.GetBytes(v));
            frames.Write(Encoding.ASCII.GetBytes(id)); frames.Write(BE((uint)body.Count)); frames.Write(new byte[2]); frames.Write(body.ToArray());
        }
        frames.Write(new byte[20]);   // padding
        var tag = new MemoryStream();
        tag.Write(Encoding.ASCII.GetBytes("ID3")); tag.Write(new byte[] { 3, 0, 0 }); tag.Write(Syncsafe((int)frames.Length)); tag.Write(frames.ToArray());
        return tag.ToArray();
    }

    /// MPEG-1 layer III, 128 kbit/s, 44.1 kHz, stereo: 417-byte frames of 1152 samples; `seed` varies the payload.
    static byte[] Mp3Frames(int frames, int seed, bool xing = false)
    {
        var ms = new MemoryStream();
        for (int i = 0; i < frames; i++)
        {
            var f = new byte[417];
            f[0] = 0xFF; f[1] = 0xFB; f[2] = 0x90; f[3] = 0x44;
            for (int k = 4; k < f.Length; k++) f[k] = (byte)((k * 31 + i * 7 + seed * 13) & 0xFF);
            if (i == 0 && xing)
            {
                Encoding.ASCII.GetBytes("Xing").CopyTo(f, 36);
                BE(1).CopyTo(f, 40); BE((uint)(frames - 1)).CopyTo(f, 44);
            }
            else if (i == 0) Array.Clear(f, 36, 8);   // no accidental "Xing"
            ms.Write(f);
        }
        return ms.ToArray();
    }

    static byte[] Id3v1(string title, string artist)
    {
        var b = new byte[128];
        Encoding.ASCII.GetBytes("TAG").CopyTo(b, 0);
        Encoding.ASCII.GetBytes(title).CopyTo(b, 3);
        Encoding.ASCII.GetBytes(artist).CopyTo(b, 33);
        return b;
    }

    static string WriteFile(string dir, string name, params byte[][] parts)
    {
        Directory.CreateDirectory(dir);
        var p = Path.Combine(dir, name);
        using (var fs = File.Create(p)) foreach (var part in parts) fs.Write(part);
        return p;
    }

    static byte[] Wav(int seconds, int rate, string title, int seed = 0)
    {
        var data = new byte[seconds * rate * 2];
        for (int i = 0; i < data.Length; i++) data[i] = (byte)(i * 3 + seed);
        var info = new MemoryStream();
        info.Write(Encoding.ASCII.GetBytes("INFO"));
        var t = Encoding.UTF8.GetBytes(title + "\0"); var tp = t.Length % 2 == 1 ? new byte[1] : new byte[0];
        info.Write(Encoding.ASCII.GetBytes("INAM")); info.Write(BitConverter.GetBytes(t.Length)); info.Write(t); info.Write(tp);
        var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes("RIFF")); ms.Write(BitConverter.GetBytes(4 + 24 + 8 + (int)info.Length + 8 + data.Length)); ms.Write(Encoding.ASCII.GetBytes("WAVE"));
        ms.Write(Encoding.ASCII.GetBytes("fmt ")); ms.Write(BitConverter.GetBytes(16));
        ms.Write(BitConverter.GetBytes((short)1)); ms.Write(BitConverter.GetBytes((short)1)); ms.Write(BitConverter.GetBytes(rate)); ms.Write(BitConverter.GetBytes(rate * 2)); ms.Write(BitConverter.GetBytes((short)2)); ms.Write(BitConverter.GetBytes((short)16));
        ms.Write(Encoding.ASCII.GetBytes("LIST")); ms.Write(BitConverter.GetBytes((int)info.Length)); ms.Write(info.ToArray());
        ms.Write(Encoding.ASCII.GetBytes("data")); ms.Write(BitConverter.GetBytes(data.Length)); ms.Write(data);
        return ms.ToArray();
    }

    static byte[] VorbisCommentBlock(params string[] entries)
    {
        var ms = new MemoryStream();
        var vendor = Encoding.UTF8.GetBytes("test");
        ms.Write(BitConverter.GetBytes(vendor.Length)); ms.Write(vendor);
        ms.Write(BitConverter.GetBytes(entries.Length));
        foreach (var e in entries) { var b = Encoding.UTF8.GetBytes(e); ms.Write(BitConverter.GetBytes(b.Length)); ms.Write(b); }
        return ms.ToArray();
    }

    static byte[] Flac(int rate, long totalSamples, string title, string artist)
    {
        var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes("fLaC"));
        var si = new byte[34];
        si[10] = (byte)(rate >> 12); si[11] = (byte)(rate >> 4); si[12] = (byte)((rate & 15) << 4 | (1 << 1));   // 2 channels
        si[13] = (byte)(0xF0 | (totalSamples >> 32) & 0x0F); BE((uint)totalSamples).CopyTo(si, 14);
        ms.Write(new byte[] { 0, 0, 0, 34 }); ms.Write(si);
        var vc = VorbisCommentBlock("TITLE=" + title, "ARTIST=" + artist);
        ms.Write(new byte[] { 0x84, (byte)(vc.Length >> 16), (byte)(vc.Length >> 8), (byte)vc.Length }); ms.Write(vc);
        ms.Write(new byte[] { 0xFF, 0xF8, 1, 2, 3, 4 });   // "audio"
        return ms.ToArray();
    }

    static byte[] OggPage(long granule, int seq, byte[] packet, bool continued = false)
    {
        var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes("OggS")); ms.WriteByte(0); ms.WriteByte((byte)(continued ? 1 : 0));
        ms.Write(BitConverter.GetBytes(granule)); ms.Write(BitConverter.GetBytes(1234)); ms.Write(BitConverter.GetBytes(seq)); ms.Write(new byte[4]);
        var segs = new List<byte>();
        int left = packet.Length;
        while (left >= 255) { segs.Add(255); left -= 255; }
        segs.Add((byte)left);
        ms.WriteByte((byte)segs.Count); ms.Write(segs.ToArray()); ms.Write(packet);
        return ms.ToArray();
    }

    static byte[] OggVorbis(int rate, long totalSamples, string title)
    {
        var id = new MemoryStream();
        id.WriteByte(1); id.Write(Encoding.ASCII.GetBytes("vorbis")); id.Write(new byte[4]); id.WriteByte(2); id.Write(BitConverter.GetBytes(rate)); id.Write(new byte[13]);
        var com = new MemoryStream();
        com.WriteByte(3); com.Write(Encoding.ASCII.GetBytes("vorbis"));
        // a long comment so the packet spans more than one segment (and the reader must join them)
        com.Write(VorbisCommentBlock("TITLE=" + title, "COMMENT=" + new string('x', 600))); com.WriteByte(1);
        var setup = new byte[40]; setup[0] = 5; Encoding.ASCII.GetBytes("vorbis").CopyTo(setup, 1);
        var ms = new MemoryStream();
        ms.Write(OggPage(0, 0, id.ToArray())); ms.Write(OggPage(0, 1, com.ToArray())); ms.Write(OggPage(0, 2, setup));
        ms.Write(OggPage(totalSamples / 2, 3, new byte[300])); ms.Write(OggPage(totalSamples, 4, new byte[300]));
        return ms.ToArray();
    }

    static byte[] Aiff(int rate, uint frames, string name)
    {
        var comm = new MemoryStream();
        comm.Write(new byte[] { 0, 2 }); comm.Write(BE(frames)); comm.Write(new byte[] { 0, 16 });
        // 80-bit extended: rate = mantissa * 2^(exp-16383-63)
        int e = 0; ulong m = (ulong)rate; while ((m & 0x8000000000000000UL) == 0) { m <<= 1; e++; }
        int exp = 16383 + 63 - e;
        comm.Write(new[] { (byte)(exp >> 8), (byte)exp }); for (int i = 7; i >= 0; i--) comm.WriteByte((byte)(m >> (8 * i)));
        var nm = Encoding.ASCII.GetBytes(name);
        var body = new MemoryStream();
        body.Write(Encoding.ASCII.GetBytes("AIFF"));
        body.Write(Encoding.ASCII.GetBytes("COMM")); body.Write(BE((uint)comm.Length)); body.Write(comm.ToArray());
        body.Write(Encoding.ASCII.GetBytes("NAME")); body.Write(BE((uint)nm.Length)); body.Write(nm); if (nm.Length % 2 == 1) body.WriteByte(0);
        body.Write(Encoding.ASCII.GetBytes("SSND")); body.Write(BE(8 + 64)); body.Write(new byte[8 + 64]);
        var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes("FORM")); ms.Write(BE((uint)body.Length)); ms.Write(body.ToArray());
        return ms.ToArray();
    }

    // ------------------------------------------------------------------ AudioInfo

    static void AudioInfoChecks(string tmp)
    {
        string d = Path.Combine(tmp, "info");
        // 100 frames x 1152 / 44100 = 2.612 s; CBR estimate from bytes: 100 x 417 x 8 / 128000 = 2.606 s
        var cbr = AudioInfo.Read(WriteFile(d, "cbr.mp3", Id3v23("Ünïcode Title", "Some Artist"), Mp3Frames(100, 1), Id3v1("old title", "old artist")));
        Check(cbr.Title == "Ünïcode Title" && cbr.Artist == "Some Artist", "mp3: ID3v2.3 UTF-16 title and artist (ID3v1 not used over it)");
        Check(Near(cbr.Seconds, 2.606, 0.02), "mp3: constant bit rate length from the audio bytes, got " + cbr.Seconds);
        Check(cbr.AudioEnd - cbr.AudioStart == 100 * 417, "mp3: audio bytes exclude both tags");
        var vbr = AudioInfo.Read(WriteFile(d, "vbr.mp3", Mp3Frames(1001, 2, xing: true)));
        Check(Near(vbr.Seconds, 1000 * 1152 / 44100.0, 0.001), "mp3: Xing frame count gives the exact length, got " + vbr.Seconds);
        var v1 = AudioInfo.Read(WriteFile(d, "v1.mp3", Mp3Frames(10, 3), Id3v1("Only V1", "Band")));
        Check(v1.Title == "Only V1" && v1.Artist == "Band" && v1.Display("x") == "Band - Only V1", "mp3: ID3v1 when there is no ID3v2");
        var none = AudioInfo.Read(WriteFile(d, "My Song.mp3", Mp3Frames(5, 4)));
        Check(none.Title == null && none.Display(Path.Combine(d, "My Song.mp3")) == "My Song", "no tags: the file name is shown");
        var wav = AudioInfo.Read(WriteFile(d, "a.wav", Wav(3, 8000, "Wave Title")));
        Check(Near(wav.Seconds, 3, 1e-6) && wav.Title == "Wave Title", "wav: length from the data chunk, INFO title");
        var flac = AudioInfo.Read(WriteFile(d, "a.flac", Flac(44100, 44100L * 125, "Flac Song", "Flac Band")));
        Check(Near(flac.Seconds, 125, 1e-6) && flac.Title == "Flac Song" && flac.Artist == "Flac Band", "flac: STREAMINFO length and Vorbis comments");
        var ogg = AudioInfo.Read(WriteFile(d, "a.ogg", OggVorbis(48000, 48000L * 61, "Ogg Song")));
        Check(Near(ogg.Seconds, 61, 1e-6) && ogg.Title == "Ogg Song", "ogg: last granule length, a comment packet over several segments");
        var aiff = AudioInfo.Read(WriteFile(d, "a.aiff", Aiff(44100, 44100 * 7, "Aiff Song")));
        Check(Near(aiff.Seconds, 7, 1e-6) && aiff.Title == "Aiff Song", "aiff: 80-bit sample rate, NAME");
        var junk = AudioInfo.Read(WriteFile(d, "junk.mp3", Encoding.ASCII.GetBytes("ID3\u0004\u0000\u0000\u007f\u007f\u007f\u007f not really")));
        Check(junk.Seconds == null, "a broken file gives no length and no exception");
        var empty = AudioInfo.Read(WriteFile(d, "empty.ogg"));
        Check(empty.Seconds == null && empty.Title == null, "an empty file gives nothing");
    }

    // ------------------------------------------------------------------ fingerprints

    static void FingerprintChecks(string tmp)
    {
        string d = Path.Combine(tmp, "fp");
        var audio = Mp3Frames(400, 9);   // 166 KB: head and tail both hashed
        var a = Fingerprint.Of(WriteFile(d, "a.mp3", Id3v23("Title", "Artist"), audio));
        var b = Fingerprint.Of(WriteFile(d, "b.mp3", Id3v23("Another Title Entirely", "Someone"), audio, Id3v1("x", "y")));
        var c = Fingerprint.Of(WriteFile(d, "c.mp3", Mp3Frames(400, 10)));
        var e = Fingerprint.Of(WriteFile(d, "e.mp3", audio.Take(audio.Length - 417).ToArray()));
        Check(a.Length == Fingerprint.Size && Fingerprint.Same(a, b), "the same audio with other tags has the same fingerprint");
        Check(!Fingerprint.Same(a, c), "other audio has another fingerprint");
        Check(!Fingerprint.Same(a, e), "a copy one frame shorter has another fingerprint");
        Check(Fingerprint.Hex(a).Length == 32, "fingerprint hex: 32 characters");
        var fa = Fingerprint.Of(WriteFile(d, "f1.flac", Flac(44100, 1000, "One", "A")));
        var fb = Fingerprint.Of(WriteFile(d, "f2.flac", Flac(44100, 1000, "Two, longer title", "B")));
        Check(Fingerprint.Same(fa, fb), "flac: tags (metadata blocks) left out of the fingerprint");
    }

    // ------------------------------------------------------------------ the folder

    static void LibraryChecks(string tmp)
    {
        string root = Path.Combine(tmp, "HomebrewRadio");
        Check(Library.Scan(Path.Combine(tmp, "nope")).Count == 0, "a missing root gives no stations");
        WriteFile(Path.Combine(root, "Rock", "Album 1"), "01.mp3", Mp3Frames(3, 1));
        WriteFile(Path.Combine(root, "Rock", "Album 1"), "02.mp3", Mp3Frames(3, 2));
        WriteFile(Path.Combine(root, "Rock"), "loose.ogg", OggVorbis(44100, 44100, "x"));
        WriteFile(Path.Combine(root, "Rock"), "cover.jpg", new byte[] { 1 });
        WriteFile(Path.Combine(root, "Rock"), "phone.m4a", new byte[] { 1 });
        WriteFile(Path.Combine(root, "Rock"), "weird.xyz", new byte[] { 1 });
        WriteFile(Path.Combine(root, "Rock"), "notes.txt", new byte[] { 1 });
        File.WriteAllText(Path.Combine(root, "Rock", "station.txt"), "name = Rock Radio\nfrequency = 101.3\n");
        Directory.CreateDirectory(Path.Combine(root, "Jazz Stream"));
        File.WriteAllText(Path.Combine(root, "Jazz Stream", "jazz.pls"), "[playlist]\nFile1=http://jazz.example/live\n");
        WriteFile(Path.Combine(root, "Jazz Stream"), "jingle.mp3", Mp3Frames(2, 5));
        Directory.CreateDirectory(Path.Combine(root, "Talk Stream"));
        File.WriteAllText(Path.Combine(root, "Talk Stream", "stream.txt"), "https://talk.example/a\nhttps://talk.example/b\n");
        WriteFile(Path.Combine(root, "Ordered"), "a.mp3", Mp3Frames(2, 6));
        WriteFile(Path.Combine(root, "Ordered"), "b.mp3", Mp3Frames(2, 7));
        File.WriteAllText(Path.Combine(root, "Ordered", "list.m3u"), "b.mp3\nmissing.mp3\na.mp3\n");
        Directory.CreateDirectory(Path.Combine(root, "Empty"));
        Directory.CreateDirectory(Path.Combine(root, ".hidden"));
        WriteFile(root, "rootfile.mp3", Mp3Frames(2, 8));
        File.WriteAllText(Path.Combine(root, Library.ReadmeName), Library.Readme);

        var st = Library.Scan(root);
        Check(string.Join(",", st.Select(s => s.Id)) == "Empty,Jazz Stream,Ordered,Rock,Talk Stream", "every visible subfolder is a station, sorted; root files and hidden folders are not");
        var rock = st.First(s => s.Id == "Rock");
        Check(rock.Name == "Rock Radio" && rock.Kind == StationKind.Music && rock.Settings.Frequency == 101.3f, "station.txt names the station and asks for a frequency");
        Check(rock.Tracks.Count == 3 && rock.Tracks.All(File.Exists), "music in subfolders counts");
        Check(rock.Convertible.Count == 1 && rock.Skipped.Count == 1 && rock.Skipped[".xyz"] == 1, "m4a waits for the converter, .xyz is skipped, covers and notes are not counted");
        Check(rock.Status() == "3 tracks, 1 to convert, skipped 1 .xyz", "status line: " + rock.Status());
        var jazz = st.First(s => s.Id == "Jazz Stream");
        Check(jazz.Kind == StationKind.Stream && jazz.Streams.Single() == "http://jazz.example/live", "a .pls naming a stream makes a stream station (music files beside it don't)");
        var talk = st.First(s => s.Id == "Talk Stream");
        Check(talk.Kind == StationKind.Stream && talk.Streams.Count == 2, "stream.txt: one address per line, all tried in order");
        var ord = st.First(s => s.Id == "Ordered");
        Check(ord.Tracks.Select(Path.GetFileName).SequenceEqual(new[] { "b.mp3", "a.mp3" }) && ord.Missing == 1, "a playlist of local files sets the order and counts missing entries");
        Check(st.First(s => s.Id == "Empty").Kind == StationKind.Empty, "an empty folder is an empty station");
        var before = rock.Stamp;
        System.Threading.Thread.Sleep(20);
        WriteFile(Path.Combine(root, "Rock", "Album 1"), "03.mp3", Mp3Frames(3, 3));
        Check(Library.Stamp(rock.Folder) > before || Library.ScanStation(rock.Folder).Stamp > before, "adding a file changes the station's stamp");
    }

    // ------------------------------------------------------------------ segment folders and rules

    static void SegmentLibraryChecks(string tmp)
    {
        string root = Path.Combine(tmp, "hbr-segments");
        // shared root libraries; the names are matched case-insensitively
        WriteFile(Path.Combine(root, "commercials", "sub"), "ad1.mp3", Mp3Frames(3, 101));
        WriteFile(Path.Combine(root, "commercials"), "ad2.mp3", Mp3Frames(3, 102));
        WriteFile(Path.Combine(root, "Talk"), "t1.mp3", Mp3Frames(3, 103));
        WriteFile(Path.Combine(root, "Segues"), "s1.mp3", Mp3Frames(3, 104));
        WriteFile(Path.Combine(root, "Segues"), "s2.mp3", Mp3Frames(3, 105));
        File.WriteAllText(Path.Combine(root, "Segues", "order.m3u"), "#EXTM3U\n#EXTINF:-1,S2\ns2.mp3\nhttp://jingle.example/x\ns1.mp3\n");

        for (int i = 0; i < 12; i++) WriteFile(Path.Combine(root, "Normal"), "m" + i.ToString("00") + ".mp3", Mp3Frames(2, 200 + i));

        WriteFile(Path.Combine(root, "OwnLib"), "m1.mp3", Mp3Frames(2, 301));
        WriteFile(Path.Combine(root, "OwnLib"), "m2.mp3", Mp3Frames(2, 302));
        WriteFile(Path.Combine(root, "OwnLib", "commercials"), "ownad.mp3", Mp3Frames(3, 303));   // overrides the shared folder
        Directory.CreateDirectory(Path.Combine(root, "OwnLib", "Segues"));   // empty: falls back to the shared folder

        WriteFile(Path.Combine(root, "EmptyOverride"), "m1.mp3", Mp3Frames(2, 311));
        WriteFile(Path.Combine(root, "EmptyOverride"), "m2.mp3", Mp3Frames(2, 312));
        Directory.CreateDirectory(Path.Combine(root, "EmptyOverride", "Talk"));
        File.WriteAllText(Path.Combine(root, "EmptyOverride", "Talk", "streams.m3u"), "http://not-an-audio-file.example/x\n");

        WriteFile(Path.Combine(root, "PlaylistStation"), "a.mp3", Mp3Frames(2, 321));
        WriteFile(Path.Combine(root, "PlaylistStation"), "b.mp3", Mp3Frames(2, 322));
        WriteFile(Path.Combine(root, "PlaylistStation"), "c.mp3", Mp3Frames(2, 323));
        WriteFile(Path.Combine(root, "PlaylistStation"), "unlisted.mp3", Mp3Frames(2, 324));
        File.WriteAllText(Path.Combine(root, "PlaylistStation", "list.m3u"), "c.mp3\nhttp://stream.example/live\na.mp3\n");

        WriteFile(Path.Combine(root, "SingleFile"), "long programme.mp3", Mp3Frames(4, 331));

        WriteFile(Path.Combine(root, "ConfiguredPlaylist"), "a.mp3", Mp3Frames(2, 341));
        WriteFile(Path.Combine(root, "ConfiguredPlaylist"), "b.mp3", Mp3Frames(2, 342));
        File.WriteAllText(Path.Combine(root, "ConfiguredPlaylist", "list.m3u"), "b.mp3\na.mp3\n");
        File.WriteAllText(Path.Combine(root, "ConfiguredPlaylist", "station.txt"), "commercials = every 1 song\nsegues = yes\n");

        WriteFile(Path.Combine(root, "ConfiguredSingle"), "long programme.mp3", Mp3Frames(4, 351));
        File.WriteAllText(Path.Combine(root, "ConfiguredSingle", "station.txt"), "talk = every 2 minutes\n");

        var all = Library.Scan(root);
        Check(all.Count == 7 && all.All(s => !s.Id.Equals("Commercials", StringComparison.OrdinalIgnoreCase)
                                            && !s.Id.Equals("Talk", StringComparison.OrdinalIgnoreCase)
                                            && !s.Id.Equals("Segues", StringComparison.OrdinalIgnoreCase)),
              "root Commercials/Talk/Segues folders (any case) are libraries, not stations");

        var normal = all.First(s => s.Id == "Normal");
        Check(normal.Kind == StationKind.Music && normal.Tracks.Count == 12 && normal.Commercials.Count == 2 && normal.Talk.Count == 1 && normal.Segues.Count == 2,
              "normal station gets the shared libraries");
        Check(normal.Segues.Select(Path.GetFileName).SequenceEqual(new[] { "s2.mp3", "s1.mp3" }), "a library's local playlist sets its order, stream URLs skipped");
        Check(normal.Status() == "12 tracks, 2 commercials, 1 talk, 2 segues", "status counts tracks and segment libraries: " + normal.Status());
        Check(normal.RuleFor(ItemKind.Commercial).Equals(SegmentRule.EverySongs(3)) && normal.RuleFor(ItemKind.Talk).Equals(SegmentRule.EverySongs(6))
              && normal.RuleFor(ItemKind.Segue).Mode == RuleMode.BetweenSongs, "normal music folder defaults: ads every 3 songs, talk every 6, segue between songs");

        var sourceFiles = normal.AllSourceAudio().ToList();
        Check(sourceFiles.Count == 17 && sourceFiles.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 17
              && normal.Commercials.All(sourceFiles.Contains) && normal.Talk.All(sourceFiles.Contains) && normal.Segues.All(sourceFiles.Contains),
              "fingerprint source list includes music and every segment library");
        string peerAd = WriteFile(Path.Combine(tmp, "segment-peer"), "copy.mp3", File.ReadAllBytes(normal.Commercials[0]));
        Check(Fingerprint.Same(Fingerprint.Of(normal.Commercials[0]), Fingerprint.Of(peerAd)), "a commercial's fingerprint matches the same file on a peer");
        Check(!Fingerprint.Same(Fingerprint.Of(normal.Commercials[0]), Fingerprint.Of(normal.Commercials[1])), "different commercials have different fingerprints");

        var own = all.First(s => s.Id == "OwnLib");
        Check(own.Tracks.Count == 2 && own.Tracks.All(t => !t.Contains("commercials")) && own.Commercials.Count == 1 && Path.GetFileName(own.Commercials[0]) == "ownad.mp3",
              "a station's own Commercials subfolder overrides the shared one and is not music");
        Check(own.Talk.Count == 1 && own.Segues.Count == 2, "missing/empty station libraries fall back to the shared root folders");
        var emptyOv = all.First(s => s.Id == "EmptyOverride");
        Check(emptyOv.Talk.Count == 1 && Path.GetFileName(emptyOv.Talk[0]) == "t1.mp3", "a library folder with no audio (URLs only) falls back to the shared one");

        var pl = all.First(s => s.Id == "PlaylistStation");
        Check(pl.ExplicitPlaylist && pl.Tracks.Select(Path.GetFileName).SequenceEqual(new[] { "c.mp3", "a.mp3" }) && pl.DefaultOrder == Order.InOrder,
              "a top-level playlist of local files plays exactly its ordered list");
        Check(pl.RuleFor(ItemKind.Commercial).Mode == RuleMode.Off && pl.RuleFor(ItemKind.Talk).Mode == RuleMode.Off && pl.RuleFor(ItemKind.Segue).Mode == RuleMode.Off,
              "explicit playlist stations do not insert segments by default");
        var single = all.First(s => s.Id == "SingleFile");
        Check(single.SingleFileStation && single.Tracks.Count == 1 && single.RuleFor(ItemKind.Commercial).Mode == RuleMode.Off
              && single.RuleFor(ItemKind.Talk).Mode == RuleMode.Off && single.RuleFor(ItemKind.Segue).Mode == RuleMode.Off,
              "single-file stations keep playing one programme and do not insert segments by default");
        var cfgPl = all.First(s => s.Id == "ConfiguredPlaylist");
        Check(cfgPl.ExplicitPlaylist && cfgPl.RuleFor(ItemKind.Commercial).Equals(SegmentRule.EverySongs(1))
              && cfgPl.RuleFor(ItemKind.Segue).Mode == RuleMode.BetweenSongs && cfgPl.RuleFor(ItemKind.Talk).Mode == RuleMode.Off,
              "a playlist station inserts segments only for rules set in station.txt");
        var cfgSingle = all.First(s => s.Id == "ConfiguredSingle");
        Check(cfgSingle.SingleFileStation && cfgSingle.RuleFor(ItemKind.Talk).Equals(SegmentRule.EveryMinutes(2))
              && cfgSingle.RuleFor(ItemKind.Commercial).Mode == RuleMode.Off && cfgSingle.RuleFor(ItemKind.Segue).Mode == RuleMode.Off,
              "a single-file station inserts segments only for rules set in station.txt");

        string noLibRoot = Path.Combine(tmp, "hbr-nolibs");
        for (int i = 0; i < 3; i++) WriteFile(Path.Combine(noLibRoot, "Plain"), "m" + i + ".mp3", Mp3Frames(2, 400 + i));
        var plain = Library.Scan(noLibRoot).Single();
        Check(plain.RuleFor(ItemKind.Commercial).Mode == RuleMode.Off && plain.RuleFor(ItemKind.Talk).Mode == RuleMode.Off && plain.RuleFor(ItemKind.Segue).Mode == RuleMode.Off,
              "without segment libraries the defaults are off");

        Check(Library.Readme.Contains("Commercials, Talk and Segues") && Library.Readme.Contains("commercials = every 3 songs")
              && Library.Readme.Contains("segues = between songs") && Library.Readme.Contains("One file:") && Library.Readme.Contains("Playlist:")
              && Library.Readme.Contains("[ad]"), "generated README explains segment libraries, rules, one-file and playlist stations");
    }

    // ------------------------------------------------------------------ segment scheduling

    static BroadcastSetup SegSetup(int music, int comm, int talk, int segue, double musicLen, SegmentRule cr, SegmentRule tr, SegmentRule sr, double segLen = 5)
    {
        return new BroadcastSetup
        {
            MusicCount = music, CommercialCount = comm, TalkCount = talk, SegueCount = segue,
            MusicLength = i => musicLen,
            SegmentLength = (k, i) => k == ItemKind.Talk ? segLen + 1 : segLen,
            CommercialRule = cr ?? SegmentRule.Off, TalkRule = tr ?? SegmentRule.Off, SegueRule = sr ?? SegmentRule.Off,
        };
    }

    static List<string> PlaySequence(Broadcast b, int items)
    {
        var list = new List<string>();
        b.Start(0);
        double t = 0;
        for (int n = 0; n < items; n++)
        {
            b.Position(t, out double off);
            list.Add(b.CurrentKind + ":" + b.CurrentIndex);
            double len = b.Length(b.CurrentKind, b.CurrentIndex);
            t += len - off + 1e-4;
        }
        return list;
    }

    static void SegmentScheduleChecks()
    {
        var b = new Broadcast(SegSetup(4, 2, 0, 0, 10, SegmentRule.EverySongs(2), null, null), 7) { Order = Order.InOrder };
        var seq = PlaySequence(b, 8);
        Check(string.Join(" ", seq.Select(x => x.Split(':')[0])) == "Music Music Commercial Music Music Commercial Music Music",
              "every 2 songs: one commercial before the next music track: " + string.Join(" ", seq));

        var pri = new Broadcast(SegSetup(3, 1, 1, 1, 10, SegmentRule.EverySongs(1), SegmentRule.EverySongs(1), SegmentRule.EverySongs(1)), 11) { Order = Order.InOrder };
        var pseq = PlaySequence(pri, 5);
        Check(string.Join(" ", pseq.Select(x => x.Split(':')[0])) == "Music Commercial Talk Segue Music",
              "when all are due: commercial, then talk, then segue, before the next music: " + string.Join(" ", pseq));

        var between = new Broadcast(SegSetup(3, 0, 0, 2, 10, null, null, SegmentRule.BetweenSongs()), 5) { Order = Order.InOrder };
        var bseq = PlaySequence(between, 5);
        Check(string.Join(" ", bseq.Select(x => x.Split(':')[0])) == "Music Segue Music Segue Music", "segues = between songs: one after each music track");

        var off = new Broadcast(SegSetup(3, 2, 2, 2, 10, SegmentRule.Off, SegmentRule.Off, SegmentRule.Off), 5) { Order = Order.InOrder };
        Check(PlaySequence(off, 6).All(x => x.StartsWith("Music:")), "off rules play music only");

        var mins = new Broadcast(SegSetup(4, 2, 0, 0, 30, SegmentRule.EveryMinutes(1), null, null), 13) { Order = Order.InOrder };
        var mseq = PlaySequence(mins, 8);
        Check(string.Join(" ", mseq.Select(x => x.Split(':')[0])) == "Music Music Commercial Music Music Commercial Music Music",
              "every N minutes uses elapsed station time: " + string.Join(" ", mseq));

        var longTrack = new Broadcast(SegSetup(1, 2, 0, 0, 3600, SegmentRule.EveryMinutes(1), null, null), 3) { Order = Order.InOrder };
        longTrack.Start(0);
        longTrack.Position(3600, out _);
        Check(longTrack.CurrentKind == ItemKind.Commercial, "after a long track one overdue commercial plays");
        longTrack.Position(3606, out _);
        Check(longTrack.CurrentKind == ItemKind.Music, "a long catch-up does not play all the missed commercials, only one");
        var longBoth = new Broadcast(SegSetup(1, 1, 1, 0, 3600, SegmentRule.EveryMinutes(1), SegmentRule.EveryMinutes(1), SegmentRule.Off), 3) { Order = Order.InOrder };
        longBoth.Start(0);
        longBoth.Position(3600, out _);
        bool orderOk = longBoth.CurrentKind == ItemKind.Commercial;
        longBoth.Position(3605, out _);
        orderOk &= longBoth.CurrentKind == ItemKind.Talk;
        longBoth.Position(3611, out _);
        orderOk &= longBoth.CurrentKind == ItemKind.Music;
        Check(orderOk, "catching up after a long track plays at most one commercial and one talk, in order");

        var rot = new Broadcast(SegSetup(20, 4, 0, 0, 5, SegmentRule.EverySongs(1), null, null), 42) { Order = Order.InOrder };
        var ads = PlaySequence(rot, 36).Where(x => x.StartsWith("Commercial:")).Select(x => int.Parse(x.Split(':')[1])).ToList();
        bool bags = ads.Count >= 8 && ads.Take(4).Distinct().Count() == 4 && ads.Skip(4).Take(4).Distinct().Count() == 4
                    && Enumerable.Range(1, ads.Count - 1).All(i => ads[i] != ads[i - 1]);
        Check(bags, "commercials shuffle without repeats until all played, never the same twice in a row: " + string.Join(",", ads));

        string Run(int seed) => string.Join(" ", PlaySequence(new Broadcast(SegSetup(12, 4, 3, 2, 5, SegmentRule.EverySongs(2), SegmentRule.EveryMinutes(1), SegmentRule.BetweenSongs()), seed) { Order = Order.Shuffle }, 60));
        Check(Run(123) == Run(123), "the same seed and files give the same schedule");
        var single = new Broadcast(SegSetup(1, 2, 0, 0, 100, SegmentRule.Off, SegmentRule.Off, SegmentRule.Off), 1) { Order = Order.RepeatOne };
        var sseq = PlaySequence(single, 4);
        Check(sseq.All(x => x == "Music:0"), "a one-file station plays one programme and restarts it");

        var skip = new Broadcast(SegSetup(4, 2, 0, 1, 10, SegmentRule.EverySongs(1), null, SegmentRule.BetweenSongs()), 9) { Order = Order.InOrder };
        skip.Start(0);
        skip.Skip(1);
        bool skipOk = skip.CurrentKind == ItemKind.Commercial;
        skip.Skip(2);
        skipOk &= skip.CurrentKind == ItemKind.Segue;
        skip.Skip(3);
        skipOk &= skip.CurrentKind == ItemKind.Music && skip.CurrentIndex == 1;
        var skip2 = new Broadcast(SegSetup(3, 1, 0, 0, 10, SegmentRule.EverySongs(1), null, null), 1) { Order = Order.InOrder };
        skip2.Start(0);
        skip2.Skip(1);
        bool segSkip = skip2.CurrentKind == ItemKind.Commercial;
        skip2.Skip(2);
        segSkip &= skip2.CurrentKind == ItemKind.Music && skip2.CurrentIndex == 1;
        Check(skipOk && segSkip, "skip goes from a skipped segment to the next scheduled item, and skips music too");

        var resume = new Broadcast(SegSetup(2, 1, 0, 0, 30, SegmentRule.EveryMinutes(1), null, null), 1) { Order = Order.InOrder, Live = false };
        resume.Start(0);
        resume.Position(30, out _);
        resume.Listening(false, 30);
        resume.Position(500, out _);
        bool pausedOk = resume.CurrentKind == ItemKind.Music;
        resume.Listening(true, 500);
        resume.Position(530, out _);
        pausedOk &= resume.CurrentKind == ItemKind.Commercial;
        Check(pausedOk, "resume stations pause the segment clock while nobody listens");
    }

    // ------------------------------------------------------------------ the dial

    static Dial GameDial()
    {
        // the dial's logic with round widths (0.6 MHz / 30 kHz); the game's own (0.4 / 20) are checked below
        var d = new Dial(new BandSpec { Band = Band.FM, Min = 88f, Max = 108f, Step = 0.1f, Gap = 0.6f }, new BandSpec { Band = Band.AM, Min = 530f, Max = 1610f, Step = 10f, Gap = 30f });
        foreach (var f in new[] { 88.8f, 89.2f, 90.5f, 91.2f, 93.0f, 94.1f, 95.0f, 96.6f, 98.4f, 100.5f, 105.0f }) d.GameStations.Add(new Slot(Band.FM, f));
        foreach (var f in new[] { 630f, 800f, 1080f, 1330f }) d.GameStations.Add(new Slot(Band.AM, f));
        return d;
    }

    static void DialChecks()
    {
        var d = GameDial();
        Check(!d.IsFree(Band.FM, 100.5f, null) && !d.IsFree(Band.FM, 100.9f, null) && d.IsFree(Band.FM, 101.1f, null) && !d.IsFree(Band.FM, 120f, null), "a game station blocks its capture width; out of the band is never free");
        Check(Math.Abs(d.NearestFree(Band.FM, 101.0f, null).Value - 101.1f) < 1e-3, "nearest free: the closer side");
        var one = GameDial(); one.GameStations.Clear(); one.GameStations.Add(new Slot(Band.FM, 100f));
        Check(Math.Abs(one.NearestFree(Band.FM, 100f, null).Value - 99.4f) < 1e-3, "nearest free: the lower one on a tie");
        var res = d.Assign(new[]
        {
            new Dial.Request { Id = "b", Wanted = new Slot(Band.FM, 101.3f) },
            new Dial.Request { Id = "a", Saved = new Slot(Band.FM, 101.5f) },
            new Dial.Request { Id = "c" },
            new Dial.Request { Id = "d", Wanted = new Slot(Band.AM, 1090f) },
            new Dial.Request { Id = "e", Saved = new Slot(Band.FM, 94.2f) },
        }).ToDictionary(r => r.Id);
        Check(Math.Abs(res["a"].Slot.Freq - 101.5f) < 1e-3 && res["a"].Note == "", "a saved choice keeps its frequency");
        Check(Math.Abs(res["b"].Slot.Freq - 102.1f) < 1e-3 && res["b"].Note.Contains("FM 101.3 is taken"), "station.txt's wish next to a saved one moves, with a note: " + res["b"].Note);
        Check(res["c"].Slot.Band == Band.FM && d.IsFree(Band.FM, res["c"].Slot.Freq, new[] { res["a"].Slot, res["b"].Slot }), "a station with no wish gets a free FM frequency");
        Check(res["d"].Slot.Band == Band.AM && Math.Abs(res["d"].Slot.Freq - 1110f) < 1e-3, "AM: 1090 is inside the game's 1080, moved to 1110");
        Check(res["e"].Note != "" && d.IsFree(Band.FM, res["e"].Slot.Freq, new Slot[0]), "a saved choice now on a game station moves");
        var all = res.Values.Select(r => r.Slot).ToList();
        bool apart = true;
        for (int i = 0; i < all.Count; i++) for (int j = i + 1; j < all.Count; j++)
                if (all[i].Band == all[j].Band && Math.Abs(all[i].Freq - all[j].Freq) < (all[i].Band == Band.FM ? 0.6f - 1e-3 : 30f - 1e-3)) apart = false;
        Check(apart, "no two stations closer than the capture width");
        var again = d.Assign(new[] { new Dial.Request { Id = "c" }, new Dial.Request { Id = "b", Wanted = new Slot(Band.FM, 101.3f) }, new Dial.Request { Id = "e", Saved = new Slot(Band.FM, 94.2f) }, new Dial.Request { Id = "d", Wanted = new Slot(Band.AM, 1090f) }, new Dial.Request { Id = "a", Saved = new Slot(Band.FM, 101.5f) } });
        Check(again.All(r => Math.Abs(r.Slot.Freq - res[r.Id].Slot.Freq) < 1e-3), "the same requests in another order give the same dial");

        Check(BandSpec.DefaultFm().Gap == 0.4f && BandSpec.DefaultAm().Gap == 20f, "default capture widths are the game's (FRTFM 0.4, FRTAM 20, read in game)");

        // a full band spills into the other
        var tiny = new Dial(new BandSpec { Band = Band.FM, Min = 100f, Max = 101f, Step = 0.1f, Gap = 0.6f }, BandSpec.DefaultAm());
        var spill = tiny.Assign(Enumerable.Range(0, 3).Select(i => new Dial.Request { Id = "s" + i })).ToList();
        Check(spill.Count(r => r.Slot.Band == Band.FM) == 2 && spill.Count(r => r.Slot.Band == Band.AM) == 1, "FM full: the next station goes to AM");

        // the session dial: host first, then by player id; same answer everywhere
        var pubs = new List<Dial.Published>
        {
            new Dial.Published { Player = 2, Id = "x", Name = "P2 Rock", Slot = new Slot(Band.FM, 101.3f), Kind = StationKind.Music },
            new Dial.Published { Player = 0, Id = "h", Name = "Host Jazz", Slot = new Slot(Band.FM, 101.3f), Kind = StationKind.Stream, Url = "http://j" },
            new Dial.Published { Player = 1, Id = "y", Name = "P1", Slot = new Slot(Band.FM, 101.5f), Kind = StationKind.Music },
            new Dial.Published { Player = 1, Id = "z", Name = "P1 empty", Slot = new Slot(Band.FM, 106f), Kind = StationKind.Empty },
        };
        var m = d.Merge(pubs);
        var m2 = d.Merge(Enumerable.Reverse(pubs));
        Check(m.Count == 3 && m[0].Station.Id == "h" && !m[0].Moved, "the host's station keeps its frequency; empty stations are not published");
        Check(m[1].Station.Player == 1 && m[1].Moved && m[2].Station.Player == 2 && m[2].Moved, "later players' clashing stations move for the session");
        Check(m.Zip(m2, (p, q) => p.Station.Id == q.Station.Id && Math.Abs(p.Slot.Freq - q.Slot.Freq) < 1e-3).All(x => x), "the merge does not depend on arrival order");

        // what a radio hears
        var ours = new List<Slot> { new Slot(Band.FM, 101.5f), new Slot(Band.FM, 102.5f) };
        Check(d.Nearest(Band.FM, 101.6f, ours, out var dist) == 0 && Math.Abs(dist - 0.1f) < 1e-3, "tuned near our station: ours plays");
        Check(d.Nearest(Band.FM, 100.6f, ours, out _) == -1, "tuned near a game station: the game's plays");
        Check(d.Nearest(Band.AM, 1000f, ours, out _) == -1, "another band: never ours");
    }

    // ------------------------------------------------------------------ the broadcast clock

    static void BroadcastChecks()
    {
        var len = new Dictionary<int, double> { { 0, 100 }, { 1, 50 }, { 2, 30 }, { 3, 200 } };
        var b = new Broadcast(4, i => len.TryGetValue(i, out var l) ? l : (double?)null, 42) { Order = Order.InOrder };
        b.Start(1000);
        Check(b.Position(1000, out var off) == 0 && off == 0, "in order: starts at the first track");
        Check(b.Position(1120, out off) == 1 && Math.Abs(off - 20) < 1e-9, "a live station moves on while nobody listens");
        Check(b.Position(1000 + 380 + 5, out off) == 0 && Math.Abs(off - 5) < 1e-9, "in order wraps after the last track");
        int v = b.Version; b.Skip(1400);
        Check(b.Position(1400, out off) == 1 && off == 0 && b.Version > v, "skip: the next track from its start, version bumped");
        var far = b.Position(1400 + 380.0 * 100000 + 10, out off);
        Check(far >= 0 && off >= 0, "a week later it catches up without looping forever");

        var r = new Broadcast(4, i => len[i], 1) { Order = Order.RepeatOne };
        r.Start(0);
        int first = r.Position(0, out _);
        Check(r.Position(len[first] * 3 + 1, out off) == first && Math.Abs(off - 1) < 1e-9, "repeat one plays the same track again");

        var s = new Broadcast(10, _ => 10, 7) { Order = Order.Shuffle };
        s.Start(0);
        var seen = new List<int>();
        for (int i = 0; i < 10; i++) seen.Add(s.Position(i * 10 + 1, out _));
        Check(seen.Distinct().Count() == 10, "shuffle plays every track once before any repeats: " + string.Join(",", seen));
        int last = seen[9];
        Check(s.Position(101, out _) != last, "no track twice in a row across a refill");

        var resume = new Broadcast(4, i => len[i], 3) { Order = Order.InOrder, Live = false };
        resume.Start(0);
        resume.Position(60, out _);
        resume.Listening(false, 60);
        Check(resume.Position(5000, out off) == 0 && Math.Abs(off - 60) < 1e-9, "resume: stands still while nobody listens");
        resume.Listening(true, 5000);
        Check(resume.Position(5010, out off) == 0 && Math.Abs(off - 70) < 1e-9, "resume: goes on from where it was");

        var unknown = new Broadcast(2, _ => null, 5) { Order = Order.InOrder };
        unknown.Start(0);
        Check(unknown.Position(Broadcast.UnknownSeconds - 1, out _) == 0 && unknown.Position(Broadcast.UnknownSeconds + 1, out _) == 1, "a track of unknown length counts as " + Broadcast.UnknownSeconds + " s");
        var zero = new Broadcast(3, _ => 0, 5) { Order = Order.InOrder };
        zero.Start(0);
        Check(zero.Position(10.5, out off) >= 0 && off < 1, "a 0-second track counts as 1 s (no spinning)");

        var f = new Broadcast(4, i => len[i], 9) { Order = Order.InOrder };
        f.Start(0);
        f.Follow(2, -10);
        Check(f.Position(0, out off) == 2 && Math.Abs(off - 10) < 1e-9, "follow: another machine's track and start");
        f.Retrack(3, 1, 0);
        Check(f.Current == 1, "retrack: the playing track keeps playing at its new index");
        f.Retrack(0, -1, 0);
        Check(f.Position(0, out _) == -1, "no tracks: nothing plays");
    }

    // ------------------------------------------------------------------ ICY

    static void IcyChecks()
    {
        Check(IcyDemux.MetaInt(" 16000 ") == 16000 && IcyDemux.MetaInt("x") == 0 && IcyDemux.MetaInt("-5") == 0 && IcyDemux.MetaInt(null) == 0, "icy-metaint header");
        Check(IcyDemux.ParseTitle("StreamTitle='AC/DC - It's a Long Way; Live';StreamUrl='';") == "AC/DC - It's a Long Way; Live", "a title with a quote and a semicolon");
        Check(IcyDemux.ParseTitle("StreamUrl='x';") == null && IcyDemux.ParseTitle("StreamTitle='';") == "", "no title / an empty title");

        // a stream: 10 audio bytes, metadata, 10 audio bytes, empty metadata, 10 audio bytes, metadata
        const int mi = 10;
        var wire = new MemoryStream(); var expect = new MemoryStream();
        void Audio(int n, int s) { for (int i = 0; i < n; i++) { wire.WriteByte((byte)(s + i)); expect.WriteByte((byte)(s + i)); } }
        void Meta(string m) { var b = Encoding.UTF8.GetBytes(m); int blocks = (b.Length + 15) / 16; wire.WriteByte((byte)blocks); wire.Write(b); wire.Write(new byte[blocks * 16 - b.Length]); }
        Audio(mi, 0); Meta("StreamTitle='First Song';"); Audio(mi, 50); wire.WriteByte(0); Audio(mi, 100); Meta("StreamTitle='Zweites Lied – Ünïcode';");
        var bytes = wire.ToArray();
        foreach (int chunk in new[] { 1, 3, 7, bytes.Length })
        {
            var dm = new IcyDemux(mi); var outp = new MemoryStream();
            var titles = new List<string>();
            for (int p = 0; p < bytes.Length; p += chunk)
            {
                dm.Feed(bytes, p, Math.Min(chunk, bytes.Length - p), outp);
                if (titles.Count == 0 || titles[^1] != dm.Title) if (dm.Title != null) titles.Add(dm.Title);
            }
            bool titlesOk = chunk == bytes.Length ? dm.Title == "Zweites Lied – Ünïcode" : titles.SequenceEqual(new[] { "First Song", "Zweites Lied – Ünïcode" });
            Check(outp.ToArray().SequenceEqual(expect.ToArray()) && titlesOk && dm.TitleVersion == 2,
                  "ICY demux in " + chunk + "-byte pieces: audio intact, titles in order (UTF-8)");
        }
        var plain = new IcyDemux(0); var po = new MemoryStream(); plain.Feed(bytes, 0, bytes.Length, po);
        Check(po.Length == bytes.Length && plain.Title == null, "no icy-metaint: everything is audio");
    }

    // ------------------------------------------------------------------ the station browser

    static void DirectoryChecks(string tmp)
    {
        var j = Json.Parse("{\"a\": [1, 2.5, -3e2, true, false, null, \"x\\\"y\\u00e9\\n\"], \"b\": {}}") as Dictionary<string, object>;
        var a = j?["a"] as List<object>;
        Check(a != null && (double)a[0] == 1 && (double)a[1] == 2.5 && (double)a[2] == -300 && (bool)a[3] && !(bool)a[4] && a[5] == null && (string)a[6] == "x\"y\u00e9\n", "json: numbers, true/false/null, escapes");
        Check(Json.Parse("[1,") == null && Json.Parse("{\"a\" 1}") == null && Json.Parse("") == null && Json.Parse("[] x") == null, "json: malformed is null, never a throw");
        var servers = RadioDirectory.Servers("[{\"ip\":\"1.2.3.4\",\"name\":\"de1.api.radio-browser.info\"},{\"name\":\"de1.api.radio-browser.info\"},{\"name\":\"evil.example.com\"},{\"name\":\"fi1.api.radio-browser.info\"}]");
        Check(servers.SequenceEqual(new[] { "de1.api.radio-browser.info", "fi1.api.radio-browser.info" }), "servers: radio-browser.info names only, once each");
        var url = RadioDirectory.SearchUrl("de1.api.radio-browser.info", " jazz & blues ", true);
        Check(url.StartsWith("https://de1.api.radio-browser.info/json/stations/search?name=jazz%20%26%20blues&limit=40") && url.EndsWith("&codec=MP3"), "search address: words escaped, https, MP3 only: " + url);
        var res = RadioDirectory.Results("[{\"name\":\" Night Jazz \",\"url\":\"http://a/x\",\"url_resolved\":\"https://b/live.mp3\",\"codec\":\"MP3\",\"bitrate\":128,\"countrycode\":\"NL\",\"tags\":\"jazz\"}," +
                                         "{\"name\":\"No Address\",\"url\":\"\",\"url_resolved\":\"\"},{\"name\":\"FTP\",\"url_resolved\":\"ftp://x\"},{\"name\":\"AAC One\",\"url_resolved\":\"http://c/aac\",\"codec\":\"AAC+\",\"bitrate\":64}]");
        Check(res.Count == 2 && res[0].Name == "Night Jazz" && res[0].Url == "https://b/live.mp3" && res[0].Mp3 && res[0].Bitrate == 128 && !res[1].Mp3, "results: resolved address, codec, bitrate; stations without an http address left out");
        Check(res[0].Line() == "Night Jazz  ·  NL  ·  MP3 128 kbit/s", "a result's line: " + res[0].Line());
        var taken = new HashSet<string> { "Rock FM" };
        Check(RadioDirectory.FolderName("Rock FM", taken.Contains) == "Rock FM (2)" && RadioDirectory.FolderName("A/B: C?*", _ => false) == "A B C" && RadioDirectory.FolderName("  ...  ", _ => false) == "Station"
              && RadioDirectory.FolderName("CON", _ => false) == "Station" && RadioDirectory.FolderName(new string('x', 80), _ => false).Length == 48, "folder names: Windows-safe, short, never taken");
        string root = Path.Combine(tmp, "browser-root");
        var folder = RadioDirectory.AddStation(root, res[0]);
        var st = Library.ScanStation(folder);
        Check(st.Kind == StationKind.Stream && st.Streams.Single() == "https://b/live.mp3" && st.Name == "Night Jazz", "an added station reads back as a stream station with its name");
        var second = RadioDirectory.AddStation(root, res[0]);
        Check(second != folder && Path.GetFileName(second) == "Night Jazz (2)", "adding it again makes a second folder, not an overwrite");
    }

    // ------------------------------------------------------------------ session records

    static void WireChecks()
    {
        var st = new List<Dial.Published>
        {
            new Dial.Published { Id = "Rock", Name = "Rock Radio", Slot = new Slot(Band.FM, 101.3f), Kind = StationKind.Music, Url = "http://should-not-go" },
            new Dial.Published { Id = "Jazz", Name = new string('é', 100), Slot = new Slot(Band.AM, 1110f), Kind = StationKind.Stream, Url = "https://jazz.example/live" },
        };
        var bytes = Wire.WriteStations(st);
        var back = Wire.ReadStations(bytes, 3);
        Check(back != null && back.Count == 2 && back[0].Player == 3 && back[0].Name == "Rock Radio" && back[0].Url == null && back[0].Slot.Band == Band.FM && Math.Abs(back[0].Slot.Freq - 101.3f) < 1e-4,
              "stations record: read back; a music station's URL never goes out");
        Check(back[1].Url == "https://jazz.example/live" && Encoding.UTF8.GetByteCount(back[1].Name) <= Wire.MaxName && back[1].Name.All(c => c == 'é'), "a long name is cut at a character boundary");
        Check(Wire.ReadStations(bytes.Take(bytes.Length - 1).ToArray(), 1) == null && Wire.ReadStations(bytes.Concat(new byte[] { 0 }).ToArray(), 1) == null && Wire.ReadStations(new byte[] { 9 }, 1) == null && Wire.ReadStations(null, 1) == null,
              "a cut, padded, foreign or missing record is refused");
        var ftp = Wire.WriteStations(new[] { new Dial.Published { Id = "x", Name = "x", Slot = new Slot(Band.FM, 101f), Kind = StationKind.Stream, Url = "file:///etc/passwd" } });
        Check(Wire.ReadStations(ftp, 1) == null, "a stream station whose address is not http(s) is refused");
        var fp = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();
        var np = Wire.ReadNowPlaying(Wire.WriteNowPlaying(new Wire.NowPlaying { StationId = "Rock", Track = fp, StartedAt = 12345.678 }));
        Check(np != null && np.StationId == "Rock" && Fingerprint.Same(np.Track, fp) && np.StartedAt == 12345.678 && np.Title == null, "now playing: fingerprint and start, no title unless shared");
        var np2 = Wire.ReadNowPlaying(Wire.WriteNowPlaying(new Wire.NowPlaying { StationId = "Rock", Track = new byte[0], StartedAt = 1, Title = "Shared Title" }));
        Check(np2 != null && np2.Track.Length == 0 && np2.Title == "Shared Title", "now playing: nothing playing, shared title");
        Check(Wire.ReadNowPlaying(new byte[] { 1, 0, 0, 5 }) == null, "now playing: a bad fingerprint length is refused");

        // a player's whole dial record (the session's shared object): stations and what their music plays
        var nps = new List<Wire.NowPlaying> { new Wire.NowPlaying { StationId = "Rock", Track = fp, StartedAt = 99.5 }, new Wire.NowPlaying { StationId = "Jazz", Track = new byte[0], StartedAt = 3, Title = "t" } };
        var dial = Wire.WriteDial(st, nps);
        Check(Wire.ReadDial(dial, 7, out var ds, out var dn) && ds.Count == 2 && ds.All(x => x.Player == 7) && dn.Count == 2 && Fingerprint.Same(dn[0].Track, fp) && dn[0].StartedAt == 99.5 && dn[1].Title == "t",
              "dial record: stations (with the owner's player id) and now-playing read back");
        Check(!Wire.ReadDial(dial.Take(dial.Length - 2).ToArray(), 1, out ds, out dn) && ds.Count == 0 && dn.Count == 0 && !Wire.ReadDial(new byte[] { 9, 0, 0 }, 1, out _, out _) && !Wire.ReadDial(null, 1, out _, out _),
              "dial record: cut, foreign or missing is refused, and nothing half-read comes out");
        var many = Enumerable.Range(0, Wire.MaxStations).Select(i => new Dial.Published { Id = new string('i', 64), Name = new string('n', 64), Slot = new Slot(Band.FM, 88f + i * 0.3f), Kind = StationKind.Stream, Url = "https://x.example/" + new string('u', 40) }).ToList();
        var manyNp = Enumerable.Range(0, Wire.MaxNowPlaying).Select(i => new Wire.NowPlaying { StationId = new string('i', 64), Track = fp, StartedAt = i }).ToList();
        var big = Wire.WriteDial(many, manyNp);
        Check(big.Length <= Wire.DialBudget && Wire.ReadDial(big, 1, out ds, out dn) && ds.Count > 5 && dn.Count > 5, $"the biggest dial record keeps to RevaMP's 8 KB record: {big.Length} bytes, {ds.Count} stations, {dn.Count} now-playing");
        var longUrl = Wire.WriteDial(new[] { new Dial.Published { Id = "L", Name = "L", Slot = new Slot(Band.FM, 90f), Kind = StationKind.Stream, Url = "https://x.example/" + new string('a', 600) }, st[1] }, null);
        Check(Wire.ReadDial(longUrl, 1, out ds, out _) && ds.Count == 1 && ds[0].Id == "Jazz", "a stream address too long to send is left out, not cut");
    }
}
