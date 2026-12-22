using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;

namespace HomebrewRadio.Core
{
    /// One internet radio station's connection, on its own worker thread: fetch the address (HttpWebRequest: the game
    /// refuses plain http:// in UnityWebRequest, M0b), follow .pls/.m3u links, take the ICY metadata out, decode MP3
    /// (NLayer, MIT) into a ring buffer that the stream clip's reader drains; Ogg and AAC go through the optional
    /// converter (ffmpeg) instead (the MIT Ogg decoder needs libraries the game lacks, the one without them is Ms-PL).
    /// Reconnects by itself, waiting longer each time, and tries the station's addresses in turn.
    public sealed class StreamConnection
    {
        public const string UserAgent = "HomebrewRadio";
        public const int MaxRedirectDepth = 3, MaxPlaylistBytes = 64 * 1024;

        public enum State { Connecting, Buffering, Playing, Waiting, Unsupported, Stopped }

        private readonly List<string> _urls;
        private readonly float _bufferSeconds;
        private Thread _thread;
        private volatile bool _stop;
        private volatile HttpWebRequest _request;
        private volatile State _state = State.Connecting;
        private volatile string _detail = "";
        private volatile int _rate, _channels;
        private volatile RingBuffer _buffer;
        private volatile IcyStream _icy;
        private int _underruns;

        public State Status => _state;
        /// For the knob text: why it waits, what it plays.
        public string Detail => _detail;
        public int SampleRate => _rate;
        public int Channels => _channels;
        public RingBuffer Buffer => _buffer;
        public string Title => _icy?.Title;
        public int TitleVersion => _icy?.TitleVersion ?? 0;
        /// Bumped when a new connection starts decoding (a new format: the clip is made again).
        public int Generation { get; private set; }
        public int Underruns => Interlocked.CompareExchange(ref _underruns, 0, 0);
        public double BufferedSeconds { get { var b = _buffer; int r = _rate, c = _channels; return b == null || r == 0 || c == 0 ? 0 : (double)b.Available / (r * c); } }
        public int Connects { get; private set; }
        /// Time to wait before the next attempt (tests make it short).
        public Func<int, TimeSpan> Backoff = attempt => TimeSpan.FromSeconds(Math.Min(60, 2 << Math.Min(attempt, 5)));

        public StreamConnection(IEnumerable<string> urls, float bufferSeconds = 8f)
        {
            _urls = new List<string>(urls);
            _bufferSeconds = Math.Max(1f, bufferSeconds);
        }

        public void Start()
        {
            if (_thread != null) return;
            _thread = new Thread(Run) { IsBackground = true, Name = "HomebrewRadio stream", Priority = ThreadPriority.AboveNormal };
            _thread.Start();
        }

        public void Stop()
        {
            _stop = true;
            _state = State.Stopped;
            try { _request?.Abort(); } catch { }
        }

        /// The stream clip's reader (Unity's audio thread): the next samples, silence where the buffer ran dry.
        public void Read(float[] data)
        {
            var b = _buffer;
            int n = b != null ? b.Read(data, 0, data.Length) : 0;
            if (n < data.Length)
            {
                Array.Clear(data, n, data.Length - n);
                if (_state == State.Playing) { Interlocked.Increment(ref _underruns); }
            }
        }

        private void Run()
        {
            int attempt = 0;
            while (!_stop)
            {
                bool gotAudio = false;
                foreach (var url in _urls)
                {
                    if (_stop) break;
                    try { gotAudio |= Connect(url, 0); }
                    catch (Exception e) when (!_stop) { _detail = Short(e); }
                    if (_state == State.Unsupported && !gotAudio) continue;
                }
                if (_stop) break;
                attempt = gotAudio ? 0 : attempt + 1;
                var wait = Backoff(attempt);
                if (_state != State.Unsupported) _state = State.Waiting;
                var until = DateTime.UtcNow + wait;
                while (!_stop && DateTime.UtcNow < until) Thread.Sleep(100);
            }
            _state = State.Stopped;
        }

        /// One address; true when audio played from it (so the next failure starts the waits over).
        private bool Connect(string url, int depth)
        {
            _state = State.Connecting; _detail = "";
            Connects++;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = UserAgent;
            req.Timeout = 10000; req.ReadWriteTimeout = 15000;
            req.AllowAutoRedirect = true;
            req.Headers["Icy-MetaData"] = "1";
            // Mono allows 2 connections per host by default: a third station on the same server (or a playlist fetch
            // while a stream from it plays) would wait forever in "connecting" (seen in game, not in .NET's own runtime)
            try { if (req.ServicePoint.ConnectionLimit < 32) req.ServicePoint.ConnectionLimit = 32; } catch { }
            _request = req;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var icy = new IcyStream(resp.GetResponseStream(), IcyDemux.MetaInt(resp.Headers["icy-metaint"])))
            {
                var format = StreamSniff.ByType(resp.ContentType);
                if (format == StreamFormat.Unknown || format == StreamFormat.Playlist)
                {
                    var head = new byte[64];
                    int n = icy.Peek(head, head.Length);
                    var sniffed = StreamSniff.ByBytes(head, n);
                    if (format == StreamFormat.Unknown || sniffed == StreamFormat.Playlist) format = sniffed;
                }
                switch (format)
                {
                    case StreamFormat.Playlist:
                    {
                        if (depth >= MaxRedirectDepth) { _detail = "playlists inside playlists"; return false; }
                        var text = ReadText(icy);
                        var kind = text.TrimStart().StartsWith("[playlist]", StringComparison.OrdinalIgnoreCase) ? ".pls" : ".m3u";
                        bool any = false;
                        foreach (var e in Playlists.Parse(kind, text, null))
                            if (e.IsUrl && !_stop) { try { any |= Connect(e.Location, depth + 1); } catch (Exception ex) when (!_stop) { _detail = Short(ex); } }
                        return any;
                    }
                    case StreamFormat.Mp3:
                        _icy = icy;
                        return Decode(icy);
                    case StreamFormat.Ogg:
                    case StreamFormat.Aac:
                        if (!Ffmpeg.Available)
                        {
                            _state = State.Unsupported; _detail = (format == StreamFormat.Ogg ? "Ogg" : "AAC") + " stream: needs the converter";
                            return false;
                        }
                        _icy = icy;
                        return DecodePipe(icy);
                    case StreamFormat.Html:
                        _state = State.Unsupported; _detail = "a web page, not a stream";
                        return false;
                    default:
                        _state = State.Unsupported; _detail = "unknown stream type " + (resp.ContentType ?? "");
                        return false;
                }
            }
        }

        private bool Decode(Stream s)
        {
            _state = State.Buffering;
            bool played = false;
            var mp3 = new NLayer.MpegFile(s);
            Func<float[], int, int, int> read = mp3.ReadSamples;
            Func<int> rate = () => mp3.SampleRate, channels = () => mp3.Channels;
            try
            {
                var buf = new float[4096];
                while (!_stop)
                {
                    int n = read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    if (!played)
                    {
                        int r = rate(), c = channels();
                        if (r <= 0 || c <= 0 || c > 8) { _detail = "bad stream format"; break; }
                        if (_buffer == null || _rate != r || _channels != c) { _buffer = new RingBuffer((int)(r * c * _bufferSeconds)); _rate = r; _channels = c; Generation++; }
                        played = true;
                    }
                    int off = 0;
                    while (off < n && !_stop)
                    {
                        int w = _buffer.Write(buf, off, n - off);
                        off += w;
                        if (w == 0) { if (_state == State.Buffering) _state = State.Playing; Thread.Sleep(15); }
                    }
                    if (_state == State.Buffering && BufferedSeconds >= Math.Min(2.0, _bufferSeconds * 0.5)) _state = State.Playing;
                }
                if (!_stop) _detail = "the stream ended";
            }
            finally { mp3.Dispose(); }
            return played;
        }

        /// Ogg or AAC through the converter: the stream into ffmpeg, PCM back (44.1 kHz stereo) into the ring buffer.
        private bool DecodePipe(Stream s)
        {
            _state = State.Buffering;
            bool played = false;
            using (var pipe = Ffmpeg.StartPipe())
            {
                if (pipe == null) { _state = State.Unsupported; _detail = "the converter isn't there"; return false; }
                var feeder = Ffmpeg.Feed(s, pipe, () => _stop);
                var buf = new float[4096];
                while (!_stop)
                {
                    int n = pipe.ReadPcm(buf, buf.Length);
                    if (n <= 0) break;
                    if (!played)
                    {
                        int r = Ffmpeg.PcmRate, c = Ffmpeg.PcmChannels;
                        if (_buffer == null || _rate != r || _channels != c) { _buffer = new RingBuffer((int)(r * c * _bufferSeconds)); _rate = r; _channels = c; Generation++; }
                        played = true;
                    }
                    int off = 0;
                    while (off < n && !_stop)
                    {
                        int w = _buffer.Write(buf, off, n - off);
                        off += w;
                        if (w == 0) { if (_state == State.Buffering) _state = State.Playing; Thread.Sleep(15); }
                    }
                    if (_state == State.Buffering && BufferedSeconds >= Math.Min(2.0, _bufferSeconds * 0.5)) _state = State.Playing;
                }
                if (!_stop) _detail = played ? "the stream ended" : "the converter couldn't read it: " + pipe.LastError;
            }
            return played;
        }

        private static string ReadText(Stream s)
        {
            var ms = new MemoryStream();
            var b = new byte[4096];
            int n;
            while (ms.Length < MaxPlaylistBytes && (n = s.Read(b, 0, b.Length)) > 0) ms.Write(b, 0, n);
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        private static string Short(Exception e)
        {
            if (e is WebException we && we.Response is HttpWebResponse r) return "HTTP " + (int)r.StatusCode;
            if (e is WebException w2) return w2.Status == WebExceptionStatus.Timeout ? "timed out" : w2.Status == WebExceptionStatus.NameResolutionFailure ? "address not found" : "can't connect";
            return e.GetType().Name;
        }
    }
}
