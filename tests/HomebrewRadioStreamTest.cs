// Homebrew Radio's internet radio side, without the game: the ring buffer between the decoder and Unity's audio thread,
// stream sniffing, ICY metadata stripping, and whole connections against a local HTTP server (MP3 with ICY titles, .pls
// and .m3u links, Ogg, AAC and web pages refused for now, a bare octet-stream, reconnecting after the end).
// The audio is two 3 s tones in fixtures/ (made with ffmpeg's sine generator).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HomebrewRadio.Core;

static class HomebrewRadioStreamTest
{
    static int checks, fails;
    static void Check(bool value, string message) { checks++; Console.WriteLine((value ? "PASS " : "FAIL ") + message); if (!value) fails++; }

    static byte[] Mp3, Ogg, Aac;
    static int Port;
    static readonly Dictionary<string, int> Hits = new Dictionary<string, int>();

    static int Main()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "fixtures");
        Mp3 = File.ReadAllBytes(Path.Combine(dir, "tone3s.mp3"));
        Ogg = File.ReadAllBytes(Path.Combine(dir, "tone3s.ogg"));
        RingChecks();
        SniffChecks();
        IcyStreamChecks();
        var listener = StartServer();
        try { ConnectionChecks(); ConverterChecks(); }
        finally { listener.Stop(); }
        Console.WriteLine($"{checks - fails}/{checks} checks passed");
        return fails == 0 ? 0 : 1;
    }

    static void RingChecks()
    {
        var r = new RingBuffer(10);
        var a = Enumerable.Range(1, 8).Select(i => (float)i).ToArray();
        Check(r.Write(a, 0, 8) == 8 && r.Available == 8 && r.Free == 2, "ring: writes what fits");
        var o = new float[5];
        Check(r.Read(o, 0, 5) == 5 && o.SequenceEqual(new float[] { 1, 2, 3, 4, 5 }), "ring: reads in order");
        Check(r.Write(a, 0, 8) == 7 && r.Available == 10, "ring: a full ring takes only what fits (wrapped)");
        var all = new float[12];
        int n = r.Read(all, 0, 12);
        Check(n == 10 && all.Take(10).SequenceEqual(new float[] { 6, 7, 8, 1, 2, 3, 4, 5, 6, 7 }), "ring: reads across the wrap");
        Check(r.Read(all, 0, 3) == 0, "ring: empty reads nothing");

        // a writer thread and a reader thread: every sample arrives once, in order
        var big = new RingBuffer(1000);
        const int total = 2_000_000;
        var got = new List<float>(total);
        var writer = Task.Run(() =>
        {
            var chunk = new float[333]; int next = 0;
            while (next < total)
            {
                int len = Math.Min(chunk.Length, total - next);
                for (int i = 0; i < len; i++) chunk[i] = next + i;
                int off = 0;
                while (off < len) { int w = big.Write(chunk, off, len - off); off += w; if (w == 0) Thread.Yield(); }
                next += len;
            }
        });
        var rb = new float[257];
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (got.Count < total && sw.Elapsed.TotalSeconds < 20) { int k = big.Read(rb, 0, rb.Length); for (int i = 0; i < k; i++) got.Add(rb[i]); if (k == 0) Thread.Yield(); }
        writer.Wait(5000);
        bool inOrder = got.Count == total;
        for (int i = 0; inOrder && i < total; i++) if (got[i] != i) inOrder = false;
        Check(inOrder, "ring: 2 million samples through two threads, none lost or out of order");
    }

    static void SniffChecks()
    {
        Check(StreamSniff.ByType("audio/mpeg") == StreamFormat.Mp3 && StreamSniff.ByType("Audio/MPEG; charset=x") == StreamFormat.Mp3, "type: audio/mpeg (any case, with parameters)");
        Check(StreamSniff.ByType("application/ogg") == StreamFormat.Ogg && StreamSniff.ByType("audio/aacp") == StreamFormat.Aac && StreamSniff.ByType("audio/x-scpls") == StreamFormat.Playlist
              && StreamSniff.ByType("text/html; charset=utf-8") == StreamFormat.Html && StreamSniff.ByType(null) == StreamFormat.Unknown, "type: ogg, aac, pls, html, none");
        Check(StreamSniff.ByBytes(Mp3, 64) == StreamFormat.Mp3 && StreamSniff.ByBytes(Ogg, 64) == StreamFormat.Ogg, "bytes: an mp3 and an ogg file");
        Check(StreamSniff.ByBytes(new byte[] { 0xFF, 0xF1, 0x50, 0x80 }, 4) == StreamFormat.Aac, "bytes: an ADTS (AAC) header");
        var pls = Encoding.ASCII.GetBytes("\n[playlist]\nFile1=http://x/");
        Check(StreamSniff.ByBytes(pls, pls.Length) == StreamFormat.Playlist && StreamSniff.ByBytes(Encoding.ASCII.GetBytes("<html>"), 6) == StreamFormat.Html, "bytes: a playlist, a web page");
    }

    static byte[] WithIcy(byte[] audio, int metaInt, params string[] titles)
    {
        var ms = new MemoryStream(); int t = 0;
        for (int p = 0; p < audio.Length; p += metaInt)
        {
            int n = Math.Min(metaInt, audio.Length - p);
            ms.Write(audio, p, n);
            if (n < metaInt) break;
            if (t < titles.Length && p / metaInt % 2 == 0)
            {
                var b = Encoding.UTF8.GetBytes("StreamTitle='" + titles[t++] + "';");
                int blocks = (b.Length + 15) / 16; ms.WriteByte((byte)blocks); ms.Write(b); ms.Write(new byte[blocks * 16 - b.Length]);
            }
            else ms.WriteByte(0);
        }
        return ms.ToArray();
    }

    static void IcyStreamChecks()
    {
        var wire = WithIcy(Mp3, 1000, "One", "Two – Ünïcode");
        using var s = new IcyStream(new MemoryStream(wire), 1000);
        var head = new byte[16];
        int pk = s.Peek(head, 16);
        var outp = new MemoryStream(); var b = new byte[777]; int n;
        while ((n = s.Read(b, 0, b.Length)) > 0) outp.Write(b, 0, n);
        Check(pk == 16 && head.SequenceEqual(Mp3.Take(16)), "peek: the first audio bytes, not consumed");
        Check(outp.ToArray().SequenceEqual(Mp3), "the audio comes out whole with the metadata taken out");
        Check(s.Title == "Two – Ünïcode" && s.TitleVersion == 2, "the newest title, UTF-8");
        // NLayer on a forward-only stream (as from the network)
        var mp3 = new NLayer.MpegFile(new IcyStream(new MemoryStream(wire), 1000));
        var buf = new float[44100 * 2]; int total = mp3.ReadSamples(buf, 0, buf.Length);
        int rate = mp3.SampleRate, ch = mp3.Channels;   // NLayer forgets them at the end of the stream
        while ((n = mp3.ReadSamples(buf, 0, buf.Length)) > 0) total += n;
        Check(rate == 44100 && ch == 2 && Math.Abs(total / 2.0 / 44100 - 3.0) < 0.15, $"NLayer decodes a forward-only stream: {total / 2.0 / 44100:F2} s");
    }

    // ------------------------------------------------------------------ a local radio server

    static HttpListener StartServer()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0); probe.Start(); Port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        var l = new HttpListener();
        l.Prefixes.Add($"http://127.0.0.1:{Port}/");
        l.Start();
        Task.Run(() =>
        {
            while (l.IsListening)
            {
                HttpListenerContext c;
                try { c = l.GetContext(); } catch { break; }
                Task.Run(() => Serve(c));
            }
        });
        return l;
    }

    static void Serve(HttpListenerContext c)
    {
        var path = c.Request.Url.AbsolutePath;
        lock (Hits) { Hits.TryGetValue(path, out int h); Hits[path] = h + 1; }
        var r = c.Response;
        try
        {
            bool icy = c.Request.Headers["Icy-MetaData"] == "1";
            byte[] body; string type;
            switch (path)
            {
                case "/mp3": type = "audio/mpeg"; body = icy ? WithIcy(Mp3, 4096, "Artist - First", "Artist - Second") : Mp3; if (icy) r.AddHeader("icy-metaint", "4096"); break;
                case "/ogg": type = "application/ogg"; body = Ogg; break;
                case "/octet": type = "application/octet-stream"; body = Mp3; break;
                case "/list.pls": type = "audio/x-scpls"; body = Encoding.ASCII.GetBytes($"[playlist]\nFile1=http://127.0.0.1:{Port}/missing\nFile2=http://127.0.0.1:{Port}/mp3\n"); break;
                case "/list.m3u": type = "text/plain"; body = Encoding.ASCII.GetBytes($"#EXTM3U\n#EXTINF:-1,Test\nhttp://127.0.0.1:{Port}/mp3\n"); break;
                case "/loop.m3u": type = "audio/x-mpegurl"; body = Encoding.ASCII.GetBytes($"http://127.0.0.1:{Port}/loop.m3u\n"); break;
                case "/aac": type = "audio/aac"; body = Aac ?? new byte[] { 0xFF, 0xF1, 0x50, 0x80, 0, 0, 0 }; break;
                case "/page": type = "text/html"; body = Encoding.ASCII.GetBytes("<html><body>radio</body></html>"); break;
                default: r.StatusCode = 404; r.Close(); return;
            }
            r.ContentType = type;
            r.SendChunked = true;
            // trickle like a live stream: a few KB at a time
            for (int p = 0; p < body.Length; p += 2048) { r.OutputStream.Write(body, p, Math.Min(2048, body.Length - p)); r.OutputStream.Flush(); Thread.Sleep(2); }
            r.Close();
        }
        catch { try { r.Abort(); } catch { } }
    }

    static StreamConnection Run(string path, Func<StreamConnection, bool> until, double seconds, out bool reached)
    {
        var con = new StreamConnection(new[] { $"http://127.0.0.1:{Port}{path}" }, 8f) { Backoff = _ => TimeSpan.FromMilliseconds(200) };
        con.Start();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        reached = false;
        while (sw.Elapsed.TotalSeconds < seconds) { if (until(con)) { reached = true; break; } Thread.Sleep(20); }
        return con;
    }

    /// The converter (ffmpeg) where this machine has one (CI may not: then these checks are skipped, said so).
    static void ConverterChecks()
    {
        string ff = null;
        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            if (d.Length > 0 && File.Exists(Path.Combine(d, "ffmpeg"))) { ff = Path.Combine(d, "ffmpeg"); break; }
        if (ff == null) { Console.WriteLine("SKIP converter checks: no ffmpeg on PATH"); return; }
        string tmp = Path.Combine(Path.GetTempPath(), "hbr-conv-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            // test material made by ffmpeg itself from the mp3 fixture: an m4a (AAC) file, and raw ADTS AAC for a stream
            string mp3 = Path.Combine(tmp, "in.mp3"), m4a = Path.Combine(tmp, "Some Song.m4a"), adts = Path.Combine(tmp, "s.aac");
            File.WriteAllBytes(mp3, Mp3);
            Run(ff, $"-loglevel error -y -i \"{mp3}\" -c:a aac -b:a 96k -metadata title=\"M4A Title\" -metadata artist=\"M4A Band\" \"{m4a}\"");
            Run(ff, $"-loglevel error -y -i \"{mp3}\" -c:a aac -b:a 96k -f adts \"{adts}\"");
            Ffmpeg.Path = ff;
            string ogg = Path.Combine(tmp, "out", "copy.ogg");
            Directory.CreateDirectory(Path.GetDirectoryName(ogg));
            string why = Ffmpeg.ConvertFile(m4a, ogg);
            var info = AudioInfo.Read(ogg);
            Check(why == null && File.Exists(ogg) && !File.Exists(ogg + ".part.ogg"), "converter: an m4a becomes an Ogg Vorbis copy: " + (why ?? "ok"));
            Check(info.Seconds is double sec && Math.Abs(sec - 3.0) < 0.2 && info.Title == "M4A Title" && info.Artist == "M4A Band", $"the copy keeps length and tags: {info.Seconds:F2} s, {info.Artist} - {info.Title}");
            Check(Ffmpeg.ConvertFile(Path.Combine(tmp, "missing.wma"), ogg + "2") != null, "converter: a missing file is an error, not a crash");

            var c = Run("/ogg", x => x.BufferedSeconds > 2.5, 15, out bool ok);
            Check(ok && c.SampleRate == 44100 && c.Channels == 2, $"ogg stream through the converter: {c.BufferedSeconds:F1} s buffered ({c.Detail})");
            c.Stop();
            Aac = File.ReadAllBytes(adts);
            c = Run("/aac", x => x.BufferedSeconds > 2.5, 15, out ok);
            Check(ok, $"AAC stream through the converter: {c.BufferedSeconds:F1} s buffered ({c.Detail})");
            c.Stop();
        }
        finally { Ffmpeg.Path = null; Aac = null; try { Directory.Delete(tmp, true); } catch { } }
    }

    static void Run(string exe, string args)
    {
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardError = true });
        p.StandardError.ReadToEnd(); p.WaitForExit();
    }

    static void ConnectionChecks()
    {
        // MP3 with ICY titles: fills the buffer (no reader drains it here), title arrives
        var c = Run("/mp3", x => x.BufferedSeconds > 2.5 && x.Title != null, 10, out bool ok);
        Check(ok && c.SampleRate == 44100 && c.Channels == 2 && c.Status != StreamConnection.State.Unsupported && c.Status != StreamConnection.State.Stopped, $"mp3 stream: decoded into the buffer ({c.BufferedSeconds:F1} s), {c.SampleRate} Hz {c.Channels} ch");
        Check(c.Title != null && c.Title.StartsWith("Artist - "), "mp3 stream: its ICY title: " + c.Title);
        // drain it like the audio thread: 3 s of tone, then the stream ends and it reconnects by itself
        var drain = new float[4410];
        double drained = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < 6 && c.Connects < 2) { c.Read(drain); drained += drain.Length / 2.0 / 44100; Thread.Sleep(10); }
        Check(c.Connects >= 2, $"after the stream ends it connects again ({c.Connects} connections, {drained:F1} s read)");
        c.Stop();
        Thread.Sleep(300);
        Check(c.Status == StreamConnection.State.Stopped, "stop: the connection ends");

        c = Run("/ogg", x => x.Status == StreamConnection.State.Unsupported, 5, out ok);
        Check(ok && c.Detail.Contains("Ogg") && c.Buffer == null, "ogg stream: refused for now (the converter, later): " + c.Detail);
        c.Stop();

        c = Run("/octet", x => x.BufferedSeconds > 2.5, 10, out ok);
        Check(ok, "application/octet-stream: told by its bytes to be mp3");
        c.Stop();

        c = Run("/list.pls", x => x.BufferedSeconds > 2.5, 10, out ok);
        int missing; lock (Hits) Hits.TryGetValue("/missing", out missing);
        Check(ok && missing >= 1, "a .pls link: its dead first address tried, then the second plays");
        c.Stop();

        c = Run("/list.m3u", x => x.BufferedSeconds > 2.5, 10, out ok);
        Check(ok, "an .m3u served as text/plain: followed by its content");
        c.Stop();

        c = Run("/loop.m3u", x => x.Connects >= 8, 10, out ok);
        int loops; lock (Hits) Hits.TryGetValue("/loop.m3u", out loops);
        Check(c.Buffer == null && loops >= 4, $"a playlist that names itself: stops at the depth limit and tries again later ({loops} fetches)");
        c.Stop();

        c = Run("/aac", x => x.Status == StreamConnection.State.Unsupported, 5, out ok);
        Check(ok && c.Detail.Contains("AAC"), "AAC: refused for now: " + c.Detail);
        c.Stop();

        c = Run("/page", x => x.Status == StreamConnection.State.Unsupported, 5, out ok);
        Check(ok && c.Detail.Contains("web page"), "a web page: refused: " + c.Detail);
        c.Stop();

        c = Run("/nothing-here", x => x.Connects >= 2 && x.Status == StreamConnection.State.Waiting, 5, out ok);
        Check(ok && c.Detail == "HTTP 404", "a dead address: waits and tries again: " + c.Detail);
        c.Stop();

        var silent = new StreamConnection(new[] { "http://127.0.0.1:1/" }) { Backoff = _ => TimeSpan.FromMilliseconds(100) };
        var buf = new float[64]; buf[0] = 1;
        silent.Read(buf);
        Check(buf.All(f => f == 0), "before any audio the reader gets silence");
    }
}
