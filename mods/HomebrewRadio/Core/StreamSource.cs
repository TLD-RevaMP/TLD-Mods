using System;
using System.IO;
using System.Text;

namespace HomebrewRadio.Core
{
    public enum StreamFormat { Unknown, Mp3, Ogg, Aac, Playlist, Html }

    /// What an internet radio address answered with: by its Content-Type, else by its first bytes.
    public static class StreamSniff
    {
        public static StreamFormat ByType(string contentType)
        {
            var t = (contentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
            switch (t)
            {
                case "audio/mpeg": case "audio/mp3": case "audio/mpeg3": case "audio/x-mpeg": return StreamFormat.Mp3;
                case "application/ogg": case "audio/ogg": case "audio/vorbis": case "audio/x-ogg": return StreamFormat.Ogg;
                case "audio/aac": case "audio/aacp": case "audio/x-aac": case "audio/mp4": case "audio/x-m4a": return StreamFormat.Aac;
                case "audio/x-scpls": case "audio/scpls": case "audio/x-mpegurl": case "audio/mpegurl": case "application/x-mpegurl":
                case "application/pls+xml": return StreamFormat.Playlist;
                case "text/html": return StreamFormat.Html;
                default: return StreamFormat.Unknown;
            }
        }

        /// By the first bytes (servers that say application/octet-stream or text/plain).
        public static StreamFormat ByBytes(byte[] b, int n)
        {
            if (n >= 4 && b[0] == 'O' && b[1] == 'g' && b[2] == 'g' && b[3] == 'S') return StreamFormat.Ogg;
            if (n >= 3 && b[0] == 'I' && b[1] == 'D' && b[2] == '3') return StreamFormat.Mp3;
            if (n >= 2 && b[0] == 0xFF && (b[1] & 0xF6) == 0xF0) return StreamFormat.Aac;   // ADTS: layer bits 00
            if (n >= 2 && b[0] == 0xFF && (b[1] & 0xE0) == 0xE0) return StreamFormat.Mp3;
            var head = Encoding.ASCII.GetString(b, 0, Math.Min(n, 64)).TrimStart('﻿', ' ', '\r', '\n', '\t');
            if (head.StartsWith("[playlist]", StringComparison.OrdinalIgnoreCase) || head.StartsWith("#EXTM3U", StringComparison.OrdinalIgnoreCase) ||
                head.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || head.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return StreamFormat.Playlist;
            if (head.StartsWith("<", StringComparison.Ordinal)) return StreamFormat.Html;
            return StreamFormat.Unknown;
        }
    }

    /// The audio of an ICY stream with its metadata blocks taken out, as a plain forward-only Stream for a decoder; the
    /// newest StreamTitle on the side. Also lets the first bytes (read for sniffing) be read again.
    public sealed class IcyStream : Stream
    {
        private readonly Stream _src;
        private readonly IcyDemux _demux;
        private readonly MemoryStream _pending = new MemoryStream();
        private int _pendingPos;
        private readonly byte[] _chunk = new byte[8192];
        private long _read;

        public IcyStream(Stream src, int metaInt) { _src = src; _demux = new IcyDemux(metaInt); }

        public string Title => _demux.Title;
        public int TitleVersion => _demux.TitleVersion;
        public long AudioBytes => _read;

        public override int Read(byte[] buffer, int offset, int count)
        {
            while (_pendingPos >= _pending.Length)
            {
                _pending.SetLength(0); _pendingPos = 0;
                int n = _src.Read(_chunk, 0, _chunk.Length);
                if (n <= 0) return 0;
                _demux.Feed(_chunk, 0, n, _pending);
            }
            int take = (int)Math.Min(count, _pending.Length - _pendingPos);
            Array.Copy(_pending.GetBuffer(), _pendingPos, buffer, offset, take);
            _pendingPos += take;
            _read += take;
            return take;
        }

        /// The next audio bytes without consuming them (for sniffing the format).
        public int Peek(byte[] buffer, int count)
        {
            while (_pending.Length - _pendingPos < count)
            {
                int n = _src.Read(_chunk, 0, _chunk.Length);
                if (n <= 0) break;
                var keep = _pending.ToArray();
                _pending.SetLength(0);
                _pending.Write(keep, _pendingPos, keep.Length - _pendingPos);
                _pendingPos = 0;
                _demux.Feed(_chunk, 0, n, _pending);
            }
            int take = (int)Math.Min(count, _pending.Length - _pendingPos);
            Array.Copy(_pending.GetBuffer(), _pendingPos, buffer, 0, take);
            return take;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _read; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) _src.Dispose(); base.Dispose(disposing); }
    }
}
